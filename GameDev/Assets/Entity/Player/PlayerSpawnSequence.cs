using System;
using UnityEngine;

namespace Game.Entity.Player
{
    /// <summary>
    /// Quản lý hiệu ứng xuất hiện (Spawn / Respawn) của nhân vật:
    /// - Khi vào map (initial match entry):
    ///   + 0.0s .. 1.5s: Ẩn model nhân vật, khóa di chuyển/chiến đấu và bất tử.
    ///   + Đúng 1.5s: Hiện model trên cao (+dropStartHeight), phát animation Jump rơi xuống đất
    ///     đồng thời phát VFX "FX_LootDrop_Blue" (ép toàn bộ ParticleSystem không loop).
    ///   + Đủ 5.0s: Mở khóa hoàn toàn cho player/bot di chuyển và chiến đấu.
    /// - Khi hồi sinh giữa trận (respawn):
    ///   + Xuất hiện trên cao, phát Jump rơi xuống kèm VFX "FX_LootDrop_Blue" không loop và mở khóa ngay khi tiếp đất.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(PlayerEntity))]
    public sealed class PlayerSpawnSequence : MonoBehaviour
    {
        public const float DefaultInitialHiddenDelay = 1.5f;
        public const float DefaultInitialControlUnlockDelay = 5.0f;
        public const float DefaultDropStartHeight = 6.5f;
        public const string SpawnVfxAssetPath = "Assets/Eric VFX Studio/Free Game VFX/Prefab/FX_LootDrop_Blue.prefab";

        [Header("Thông số rơi xuất hiện")]
        [SerializeField, Min(0f)] private float dropStartHeight = DefaultDropStartHeight;
        [SerializeField] private GameObject spawnDropVfxPrefab;

        private PlayerEntity entity;
        private HsinMovement hsinMovement;
        private IChampionLifecycleDriver lifecycleDriver;
        private CharacterController characterController;
        private Transform landingCameraAnchor;
        private ThirdPersonOrbitCamera activeAnchoredCamera;
        private bool cameraAnchoredToLanding;

        private bool sequenceActive;
        private bool isInitialMatchSpawn;
        private bool hasDroppedIn;
        private float elapsed;
        private float hiddenDuration;
        private float controlUnlockDuration;
        private Vector3 targetGroundPos;
        private GameObject lastSpawnedVfx;

        public bool IsSequenceActive => sequenceActive;
        public bool IsModelHidden => entity != null && entity.IsSpawnHidden;
        public bool IsControlLocked => entity != null && entity.IsSpawnControlLocked;
        public bool HasDroppedIn => hasDroppedIn;
        public bool IsCameraAnchoredToLanding => cameraAnchoredToLanding;
        public Transform LandingCameraAnchor => landingCameraAnchor;
        public float ElapsedTime => elapsed;
        public float ControlUnlockRemaining => sequenceActive ? Mathf.Max(0f, controlUnlockDuration - elapsed) : 0f;
        public GameObject LastSpawnedVfx => lastSpawnedVfx;
        public Vector3 TargetGroundPosition => targetGroundPos;

        public event Action<PlayerSpawnSequence, GameObject> SpawnVfxTriggered;
        public event Action<PlayerSpawnSequence> ControlUnlocked;

        private void Awake()
        {
            CacheReferences();
        }

        private void CacheReferences()
        {
            if (entity == null) entity = GetComponent<PlayerEntity>();
            if (hsinMovement == null) hsinMovement = GetComponent<HsinMovement>();
            if (lifecycleDriver == null) lifecycleDriver = GetComponent<IChampionLifecycleDriver>();
            if (characterController == null) characterController = GetComponent<CharacterController>();
        }

        public static GameObject ResolveSpawnDropVfxPrefab(GameObject overridePrefab = null)
        {
            if (overridePrefab != null)
                return overridePrefab;

            GameObject catalogVfx = ChampionCatalog.ResolveSpawnDropVfxPrefab();
            if (catalogVfx != null)
                return catalogVfx;

#if UNITY_EDITOR
            GameObject editorPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(SpawnVfxAssetPath);
            if (editorPrefab != null)
                return editorPrefab;
#endif
            return null;
        }

        /// <summary>
        /// Bắt đầu chuỗi xuất hiện đầu trận: ẩn model 1.5s -> hiện trên cao + Jump xuống + FX_LootDrop_Blue (không loop) -> mở di chuyển sau 5s.
        /// </summary>
        public void BeginInitialMatchSpawn(
            Vector3 groundPosition,
            float modelAppearDelay = DefaultInitialHiddenDelay,
            float controlUnlockDelay = DefaultInitialControlUnlockDelay,
            GameObject vfxOverride = null)
        {
            BeginSequence(groundPosition, modelAppearDelay, controlUnlockDelay, initialMatch: true, vfxOverride: vfxOverride);
        }

        /// <summary>
        /// Bắt đầu chuỗi rơi xuống khi hồi sinh sau khi đếm ngược hồi sinh kết thúc.
        /// </summary>
        public void BeginRespawnDropIn(
            Vector3 groundPosition,
            float modelAppearDelay = 0.25f,
            float controlUnlockDelay = 1.6f,
            GameObject vfxOverride = null)
        {
            BeginSequence(groundPosition, modelAppearDelay, controlUnlockDelay, initialMatch: false, vfxOverride: vfxOverride);
        }

        private void BeginSequence(
            Vector3 groundPosition,
            float modelAppearDelay,
            float controlUnlockDelay,
            bool initialMatch,
            GameObject vfxOverride)
        {
            CacheReferences();
            if (vfxOverride != null)
                spawnDropVfxPrefab = vfxOverride;

            targetGroundPos = groundPosition;
            hiddenDuration = Mathf.Max(0f, modelAppearDelay);
            controlUnlockDuration = Mathf.Max(hiddenDuration, controlUnlockDelay);
            isInitialMatchSpawn = initialMatch;
            elapsed = 0f;
            hasDroppedIn = false;
            sequenceActive = true;
            lastSpawnedVfx = null;

            TeleportTo(groundPosition);

            if (entity != null)
            {
                entity.IsSpawnControlLocked = true;
                entity.SetInvulnerable(true);
                entity.IsSpawnHidden = hiddenDuration > 0.001f;
            }

            SetVisualRenderersHidden(hiddenDuration > 0.001f);

            // Giữ camera của người chơi local cố định tại đúng vị trí đáp đất (không bay lên trời theo model)
            if (entity != null && entity.IsLocalPlayer)
            {
                AnchorCameraToLandingPoint(targetGroundPos);
            }

            if (hiddenDuration <= 0.001f)
            {
                TriggerDropAndVfx();
            }
        }

        private void OnDestroy()
        {
            ReleaseLandingCameraAnchor(restoreToPlayer: false);
            if (landingCameraAnchor != null)
            {
                if (Application.isPlaying) Destroy(landingCameraAnchor.gameObject);
                else DestroyImmediate(landingCameraAnchor.gameObject);
                landingCameraAnchor = null;
            }
        }

        public void SetOrbitCameraOverrideForTest(ThirdPersonOrbitCamera cam)
        {
            activeAnchoredCamera = cam;
        }

        private void AnchorCameraToLandingPoint(Vector3 groundPos)
        {
            if (landingCameraAnchor == null)
            {
                var anchorGo = new GameObject("SpawnLandingCameraAnchor");
                landingCameraAnchor = anchorGo.transform;
            }
            landingCameraAnchor.position = groundPos;

            ThirdPersonOrbitCamera cam = activeAnchoredCamera != null ? activeAnchoredCamera : FindAnyObjectByType<ThirdPersonOrbitCamera>();
            if (cam != null)
            {
                activeAnchoredCamera = cam;
                cam.target = landingCameraAnchor;
                cam.SnapFollowPositionToTarget();
                cameraAnchoredToLanding = true;
            }
        }

        private void ReleaseLandingCameraAnchor(bool restoreToPlayer)
        {
            if (!cameraAnchoredToLanding)
                return;

            cameraAnchoredToLanding = false;
            if (restoreToPlayer && activeAnchoredCamera != null && entity != null && entity.IsLocalPlayer && entity.IsAlive)
            {
                if (activeAnchoredCamera.target == landingCameraAnchor || activeAnchoredCamera.target == null)
                {
                    activeAnchoredCamera.target = transform;
                }
            }
        }

        private void Update()
        {
            if (!sequenceActive)
                return;

            Step(Time.deltaTime);
        }

        /// <summary>Cập nhật chuỗi spawn theo dt (hỗ trợ gọi trực tiếp trong EditMode test).</summary>
        public void Step(float deltaTime)
        {
            if (!sequenceActive)
                return;

            CacheReferences();
            float dt = Mathf.Max(0f, deltaTime);
            elapsed += dt;

            if (!hasDroppedIn && elapsed >= hiddenDuration)
            {
                TriggerDropAndVfx();
            }

            // Sau khi đã thả rơi và tiếp đất (hoặc xuống sát vị trí đáp), trao lại target camera mượt về player
            if (cameraAnchoredToLanding && hasDroppedIn && elapsed >= hiddenDuration + 0.35f)
            {
                bool landed = (characterController != null && characterController.isGrounded)
                    || transform.position.y <= targetGroundPos.y + 0.35f;
                if (landed)
                {
                    ReleaseLandingCameraAnchor(restoreToPlayer: true);
                }
            }

            bool unlockReached = elapsed >= controlUnlockDuration;
            if (!isInitialMatchSpawn && hasDroppedIn && elapsed >= hiddenDuration + 0.45f)
            {
                // Hồi sinh giữa trận: mở điều khiển ngay khi đã tiếp đất (hoặc hết thời gian an toàn)
                if (characterController != null && characterController.isGrounded)
                    unlockReached = true;
            }

            if (unlockReached)
            {
                CompleteSequence();
            }
        }

        private void TriggerDropAndVfx()
        {
            hasDroppedIn = true;

            Vector3 elevatedPos = targetGroundPos + Vector3.up * Mathf.Max(1f, dropStartHeight);
            bool remoteHasLiveNetworkPos = entity != null
                && entity.IsRemoteNetworkPlayer
                && TryGetComponent<Game.Networking.P2PRemotePlayerProxy>(out var remoteProxy)
                && remoteProxy.HasReceivedState;

            if (entity != null && !remoteHasLiveNetworkPos)
                entity.IsSpawnHidden = false;

            if (!remoteHasLiveNetworkPos)
            {
                SetVisualRenderersHidden(false);
                EntityStreamingManager.Instance?.ForceRefresh();

                if (hsinMovement != null)
                {
                    hsinMovement.BeginSpawnDropPose(elevatedPos);
                }
                else if (lifecycleDriver != null)
                {
                    lifecycleDriver.BeginSpawnDropPose(elevatedPos);
                }
                else
                {
                    TeleportTo(elevatedPos);
                    Animator anim = GetComponent<Animator>() ?? GetComponentInChildren<Animator>(true);
                    if (anim != null && anim.runtimeAnimatorController != null)
                    {
                        anim.SetBool("Grounded", false);
                        anim.SetTrigger("Jump");
                    }
                }
            }
            else if (entity != null && !entity.IsSpawnHidden)
            {
                SetVisualRenderersHidden(false);
                EntityStreamingManager.Instance?.ForceRefresh();
            }

            Vector3 vfxGround = remoteHasLiveNetworkPos
                ? new Vector3(transform.position.x, targetGroundPos.y, transform.position.z)
                : targetGroundPos;
            SpawnNonLoopingDropVfx(vfxGround);
        }

        private void SpawnNonLoopingDropVfx(Vector3 groundPosition)
        {
            GameObject prefab = ResolveSpawnDropVfxPrefab(spawnDropVfxPrefab);
            if (prefab == null)
                return;

            Quaternion spawnRot = prefab.transform.localRotation;
            GameObject fx = Application.isPlaying
                ? VfxPool.Spawn(prefab, groundPosition, spawnRot)
                : Instantiate(prefab, groundPosition, spawnRot);

            if (fx == null)
                return;

            // Đảm bảo MỌI ParticleSystem trong FX_LootDrop_Blue đều KHÔNG loop và phát lại từ đầu 1 lần duy nhất
            float lifetime = EnforceNonLoopingOneShot(fx);
            if (Application.isPlaying)
                VfxPool.Release(fx, lifetime);

            lastSpawnedVfx = fx;
            SpawnVfxTriggered?.Invoke(this, fx);
        }

        /// <summary>
        /// Tắt loop trên tất cả ParticleSystem con (FX_LootDrop_Blue mặc định có looping = true)
        /// và trả về tổng thời lượng cần thiết trước khi thu hồi VFX.
        /// </summary>
        public static float EnforceNonLoopingOneShot(GameObject fx)
        {
            if (fx == null) return 2f;

            float longest = 0f;
            ParticleSystem[] systems = fx.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < systems.Length; i++)
            {
                ParticleSystem ps = systems[i];
                if (ps == null) continue;

                ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = ps.main;
                main.loop = false;

                float speed = Mathf.Max(0.01f, main.simulationSpeed);
                float delay = GetCurveMax(main.startDelay);
                float life = GetCurveMax(main.startLifetime);
                float total = (delay + main.duration + life) / speed;
                if (total > longest) longest = total;
            }

            for (int i = 0; i < systems.Length; i++)
            {
                ParticleSystem ps = systems[i];
                if (ps != null)
                    ps.Play(false);
            }

            return Mathf.Clamp(longest + 0.35f, 1.5f, 12f);
        }

        private static float GetCurveMax(ParticleSystem.MinMaxCurve curve)
        {
            switch (curve.mode)
            {
                case ParticleSystemCurveMode.Constant: return curve.constant;
                case ParticleSystemCurveMode.TwoConstants: return curve.constantMax;
                default: return curve.curveMultiplier;
            }
        }

        private void CompleteSequence()
        {
            sequenceActive = false;
            ReleaseLandingCameraAnchor(restoreToPlayer: true);

            if (entity != null)
            {
                entity.IsSpawnHidden = false;
                entity.IsSpawnControlLocked = false;
                if (hsinMovement == null || !hsinMovement.isFoxForm)
                    entity.SetInvulnerable(false);
            }

            SetVisualRenderersHidden(false);
            EntityStreamingManager.Instance?.ForceRefresh();
            ControlUnlocked?.Invoke(this);
        }

        public void CancelSequence()
        {
            if (!sequenceActive) return;
            CompleteSequence();
        }

        private void TeleportTo(Vector3 pos)
        {
            if (characterController != null)
            {
                bool prev = characterController.enabled;
                characterController.enabled = false;
                transform.position = pos;
                characterController.enabled = prev;
            }
            else
            {
                transform.position = pos;
            }

            if (hsinMovement != null)
                hsinMovement.SyncExpectedTransform();
        }

        private void SetVisualRenderersHidden(bool hidden)
        {
            if (hsinMovement != null)
            {
                hsinMovement.SetAllVisualRenderersHidden(hidden);
            }
            else if (lifecycleDriver != null)
            {
                lifecycleDriver.SetVisualRenderersHidden(hidden);
            }
            else
            {
                Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i] != null)
                        renderers[i].forceRenderingOff = hidden;
                }
            }
        }
    }
}
