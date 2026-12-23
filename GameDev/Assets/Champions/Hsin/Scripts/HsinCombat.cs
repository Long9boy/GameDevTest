using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using Game.Entity.Player;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Game.Champions.Hsin
{
    /// <summary>
    /// Hsin-specific bridge for attacks and skills (E = Spell2, R = Spell3).
    /// Tích hợp hệ thống chọn mục tiêu nhấn/giữ (con trỏ vàng trên đầu mục tiêu) của PlayerAimAssist.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HsinCombat : MonoBehaviour, IChampionTargetedAbilityController, IVfxPrewarmProvider, IBotCombatController
    {
        private const string VfxFolder = "Assets/Champions/Hsin/VFX/";
        private const string Spell2PrefabPath = "Assets/Champions/Hsin/spell2.prefab";

        [Header("References")]
        [SerializeField] private PlayerEntity owner;
        [SerializeField] private HsinMovement hsinMovement;
        [SerializeField] private HsinAudio hsinAudio;

        [Header("Spell 2 (E) - Nhảy lùi & 5 đạn vật lý Bezier")]
        [SerializeField, Min(1f)] private float spell2Range = 10.0f;
        [SerializeField, Min(0f)] private float spell2Cooldown = 7.0f;
        [SerializeField, Min(0f)] private float spell2BackstepDistance = 5.5f;
        [SerializeField, Min(0.05f)] private float spell2BackstepDuration = 0.45f;
        [SerializeField, Min(0f)] private float spell2BackstepJumpHeight = 0.9f;
        [SerializeField, Min(1)] private int spell2ProjectileCount = 5;
        [SerializeField, Min(0.01f)] private float spell2SpawnInterval = 0.08f;
        [SerializeField, Min(1f)] private float spell2ProjectileSpeed = 14.0f;
        [SerializeField, Min(0f)] private float spell2AdRatio = 0.35f;
        [SerializeField] private float spell2SpawnBackOffset = 0.95f;
        [SerializeField] private GameObject spell2ProjectilePrefab;
        [SerializeField] private GameObject spell2VFXPrefab;
        [SerializeField] private GameObject spell2FlashVFXPrefab;
        [SerializeField] private GameObject spell2HitVFXPrefab;

        [Header("Spell 3 (R) - Thi triển đứng yên, đạn phép choáng & AoE")]
        [SerializeField, Min(1f)] private float spell3Range = 12.0f;
        [SerializeField, Min(0f)] private float spell3Cooldown = 35.0f;
        [SerializeField] private string spell3WeaponBoneName = "ORG-WeaponProp016";
        [SerializeField, Min(0)] private int spell3LaunchFrame = 15;
        [SerializeField, Min(1f)] private float spell3ClipFallbackFrameRate = 60f;
        [SerializeField, Min(0.05f)] private float spell3FallbackLaunchDelay = 1.0f;
        [SerializeField, Min(2f)] private float spell3ProjectileSpeed = 24.0f;
        [SerializeField, Min(0.1f)] private float spell3HitRadius = 1.5f;
        [SerializeField, Min(0f)] private float spell3StunDuration = 1.25f;
        [SerializeField, Min(0f)] private float spell3AdRatio = 2.25f;
        [SerializeField] private GameObject spell3TrailsVFXPrefab;
        [SerializeField] private GameObject spell3VFXPrefab;
        [SerializeField] private GameObject spell3HitVFXPrefab;
        [SerializeField, Min(0f)] private float spell3ShakeRadius = 25.0f;
        [SerializeField, Min(0f)] private float spell3ShakeAmplitude = 0.85f;
        [SerializeField, Min(0f)] private float spell3ShakeRotationAmplitude = 6.5f;
        [SerializeField, Min(0f)] private float spell3ShakeDuration = 0.60f;
        [SerializeField, Min(1f)] private float spell3ShakeFrequency = 22.0f;

        [Header("Bot AI - Logic dùng toàn bộ kỹ năng của Hsin (Q/E/R/Đánh thường)")]
        [SerializeField, Range(0.5f, 1.0f)] private float botMeleeHoldRangeRatio = 0.82f;
        [SerializeField, Min(0.5f)] private float botChaseSprintMinDistance = 4.5f;
        [SerializeField, Range(0.05f, 0.95f)] private float botFoxDefensiveHealthPercent = 0.55f;
        [SerializeField, Min(0.2f)] private float botFoxMinCombatHoldSeconds = 1.8f;
        [SerializeField, Min(0.2f)] private float botFoxLowHpMinHoldSeconds = 3.0f;
        [SerializeField, Min(0.5f)] private float botFoxMaxCombatHoldSeconds = 4.5f;
        [SerializeField, Min(0)] private int botFoxWeaveMinBasicAttacks = 2;

        private float botFoxFormCombatElapsed;
        private int botAttackCountAtTargetAcquire;

        private enum TargetedSlot
        {
            None = 0,
            Spell2 = 1,
            Spell3 = 2
        }

        private TargetedSlot heldSlot = TargetedSlot.None;
        private float heldDuration;
        private bool holdPreviewActive;

        private float spell2CooldownRemaining;
        private float spell3CooldownRemaining;
        private bool isCastingSpell2;
        private bool isCastingSpell3;
        private bool spell3ExternalLockHeld;

        private Coroutine spell2Coroutine;
        private Coroutine spell3Coroutine;
        private Transform cachedWeaponPropTransform;

        private readonly List<HsinSpell2MagicProjectile> activeSpell2Projectiles = new List<HsinSpell2MagicProjectile>(8);
        private readonly List<HsinSpell3Projectile> activeSpell3Projectiles = new List<HsinSpell3Projectile>(4);

        private static readonly Dictionary<GameObject, Stack<HsinSpell2MagicProjectile>> Spell2ProjectilePool = new Dictionary<GameObject, Stack<HsinSpell2MagicProjectile>>(2);
        private static readonly Stack<HsinSpell2MagicProjectile> Spell2FallbackPool = new Stack<HsinSpell2MagicProjectile>(8);
        private static readonly Stack<HsinSpell3Projectile> Spell3ProjectilePool = new Stack<HsinSpell3Projectile>(8);
        private static readonly List<PlayerEntity> Spell3VictimsScratch = new List<PlayerEntity>(12);
        private static readonly List<AnimatorClipInfo> ClipInfoScratch = new List<AnimatorClipInfo>(4);
        private static readonly Action<HsinSpell2MagicProjectile> ReturnSpell2ToPoolDelegate = ReturnSpell2ProjectileByKey;
        private static readonly Action<HsinSpell3Projectile> ReturnSpell3ToPoolDelegate = ReturnSpell3ProjectileToPool;
        private const int MaxPooledSpell2Projectiles = 32;
        private const int MaxPooledSpell3Projectiles = 12;

        private bool referencesSearched;
        private bool audioSearched;
        private Action<HsinSpell2MagicProjectile, Vector3, int> cachedSpell2ImpactHandler;
        private Action<Vector3, HsinSpell3Projectile> cachedSpell3ImpactHandler;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetProjectilePools()
        {
            Spell2ProjectilePool.Clear();
            Spell2FallbackPool.Clear();
            Spell3ProjectilePool.Clear();
            Spell3VictimsScratch.Clear();
        }

        public PlayerEntity Owner => owner;
        public HsinAudio Audio => ResolveAudio();
        public bool HandlesTargetedSkillInput => isActiveAndEnabled;
        public float Spell2Range => spell2Range;
        public float Spell2Cooldown => spell2Cooldown;
        public float Spell2BackstepDistance => spell2BackstepDistance;
        public float Spell2BackstepJumpHeight => spell2BackstepJumpHeight;
        public GameObject Spell2ProjectilePrefab => spell2ProjectilePrefab;
        public GameObject Spell2HitVfxPrefab => spell2HitVFXPrefab;
        public float Spell3Range => spell3Range;
        public float Spell3Cooldown => spell3Cooldown;
        public int Spell3LaunchFrame => spell3LaunchFrame;
        public float Spell2AdRatio => spell2AdRatio;
        public float Spell3AdRatio => spell3AdRatio;
        public float Spell3HitRadius => spell3HitRadius;
        public float Spell3StunDuration => spell3StunDuration;
        public float Spell3ShakeRadius => spell3ShakeRadius;
        public float Spell3ShakeAmplitude => spell3ShakeAmplitude;
        public float Spell3ShakeRotationAmplitude => spell3ShakeRotationAmplitude;
        public float Spell3ShakeDuration => spell3ShakeDuration;
        public float Spell3ShakeFrequency => spell3ShakeFrequency;
        public string Spell3WeaponBoneName => spell3WeaponBoneName;
        public float Spell2CooldownRemaining => Mathf.Max(0f, spell2CooldownRemaining);
        public float Spell3CooldownRemaining => Mathf.Max(0f, spell3CooldownRemaining);
        public bool IsCastingSpell2 => isCastingSpell2;
        public bool IsCastingSpell3 => isCastingSpell3;
        public bool IsHoldingTargetedSkillPreview => heldSlot != TargetedSlot.None;
        public bool WasPreviewCancelledThisFrame => previewCancelledFrame == Time.frameCount;
        private int previewCancelledFrame = -1;

        public void TickCooldownsForTest(float dt)
        {
            if (dt <= 0f) return;
            if (spell2CooldownRemaining > 0f)
                spell2CooldownRemaining = Mathf.Max(0f, spell2CooldownRemaining - dt);
            if (spell3CooldownRemaining > 0f)
                spell3CooldownRemaining = Mathf.Max(0f, spell3CooldownRemaining - dt);
        }

        public void ResetCooldownsForTest()
        {
            spell2CooldownRemaining = 0f;
            spell3CooldownRemaining = 0f;
        }

        public event Action<HsinSpell2MagicProjectile> Spell2MagicSpawned;
        public event Action<GameObject> Spell2FlashSpawned;
        public event Action<GameObject, Vector3> Spell2HitVfxSpawned;
        public event Action<GameObject, Transform> Spell3TrailsSpawned;
        public event Action<HsinSpell3Projectile> Spell3ProjectileSpawned;
        public event Action<GameObject, Vector3> Spell3HitVfxSpawned;

        private void Awake()
        {
            cachedSpell2ImpactHandler = OnSpell2ProjectileImpacted;
            cachedSpell3ImpactHandler = HandleSpell3Impact;
            EnsureReferences();
            ResolveWeaponPropTransform();
            EnsureVfxPrefabsInEditor();
            if (TryGetComponent<PlayerAimAssist>(out PlayerAimAssist aimAssist))
                aimAssist.RefreshChampionComponents();
        }

        public void CollectVfxPrefabs(List<GameObject> prefabs)
        {
            if (prefabs == null) return;
            EnsureVfxPrefabsInEditor();

            int burst = Mathf.Clamp(spell2ProjectileCount, 1, 5);
            for (int i = 0; i < burst; i++)
            {
                if (spell2FlashVFXPrefab != null) prefabs.Add(spell2FlashVFXPrefab);
                if (spell2VFXPrefab != null) prefabs.Add(spell2VFXPrefab);
                if (spell2HitVFXPrefab != null) prefabs.Add(spell2HitVFXPrefab);
            }
            if (spell3TrailsVFXPrefab != null) prefabs.Add(spell3TrailsVFXPrefab);
            if (spell3VFXPrefab != null) prefabs.Add(spell3VFXPrefab);
            if (spell3HitVFXPrefab != null) prefabs.Add(spell3HitVFXPrefab);
        }

        private void OnDisable()
        {
            CancelHeldSkillPreview();
            StopAllSkillRoutines();
        }

        /// <summary>Hủy toàn bộ chiêu và preview đang giữ khi Hsin bị hạ gục.</summary>
        public void CancelAllSkillsOnDeath()
        {
            CancelHeldSkillPreview();
            StopAllSkillRoutines();
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (spell2CooldownRemaining > 0f)
                spell2CooldownRemaining = Mathf.Max(0f, spell2CooldownRemaining - dt);
            if (spell3CooldownRemaining > 0f)
                spell3CooldownRemaining = Mathf.Max(0f, spell3CooldownRemaining - dt);

            EnsureReferences();
            if (owner == null || !owner.IsLocalPlayer)
                return;

            if (!owner.IsAlive || owner.IsSpawnControlLocked || MatchManager.IsInputBlocked || owner.IsStunned
                || (hsinMovement != null && (hsinMovement.IsSwimming || hsinMovement.isFoxForm || hsinMovement.IsJumpAttackLocked)))
            {
                CancelHeldSkillPreview();
                return;
            }

            HandleTargetedSkillInputs(dt);
        }

        public int ApplyAbilityDamage(PlayerEntity target, int damage, string abilityId)
        {
            if (target == null || owner == null || damage <= 0)
                return 0;

            return target.ApplyDamage(damage, owner, abilityId);
        }

        public int ApplyScaledAbilityDamage(PlayerEntity target, int baseDamage, float statRatio, PlayerDamageType type, string abilityId)
        {
            if (target == null || owner == null)
                return 0;

            int scalingStat = type == PlayerDamageType.Magical
                ? owner.Stats.ap
                : type == PlayerDamageType.Physical ? owner.Stats.ad : 0;
            int rawDamage = Mathf.Max(0, Mathf.RoundToInt(baseDamage + scalingStat * statRatio));
            return target.ApplyDamage(rawDamage, owner, abilityId, type);
        }

        public float ScaleAttackDuration(float baseDuration)
        {
            if (owner == null) return baseDuration;
            return baseDuration / Mathf.Max(0.01f, owner.Stats.attackSpeed);
        }

        /// <summary>
        /// Kích hoạt Aim Assist cho các chiêu chỉ định mục tiêu của Hsin.
        /// Nếu mục tiêu đã khóa chưa đủ tầm chiêu/tầm đánh, nhân vật sẽ tự chạy đến tầm rồi mới thực thi.
        /// </summary>
        public bool TriggerTargetedAbilityAimAssist(string abilityId = "")
        {
            EnsureReferences();
            if (owner == null || !owner.IsLocalPlayer)
                return false;

            return owner.EnsureAimAssist().NotifyTargetedAbilityPerformed(abilityId);
        }

        /// <summary>
        /// Kích hoạt Aim Assist có truyền tầm chiêu và callback thực thi khi đã vào đủ tầm.
        /// </summary>
        public AimAssistActionResult RequestTargetedAbilityAimAssist(
            string abilityId,
            float abilityRange = -1f,
            Action<IAimAssistTarget> onReadyToExecute = null,
            Camera overrideCamera = null)
        {
            EnsureReferences();
            if (owner == null || !owner.IsLocalPlayer)
                return AimAssistActionResult.Blocked;

            return owner.EnsureAimAssist().RequestTargetedAbility(abilityId, abilityRange, onReadyToExecute, overrideCamera);
        }

        /// <summary>Tìm transform xương vũ khí "ORG-WeaponProp016" trên model của Hsin.</summary>
        public Transform ResolveWeaponPropTransform()
        {
            if (cachedWeaponPropTransform != null)
                return cachedWeaponPropTransform;

            if (!string.IsNullOrEmpty(spell3WeaponBoneName))
            {
                cachedWeaponPropTransform = FindDescendantByName(transform, spell3WeaponBoneName);
            }
            return cachedWeaponPropTransform;
        }

        // ═════════════════════════ Input Tap / Hold cho E & R ═════════════════════════
        private void HandleTargetedSkillInputs(float dt)
        {
            if (IsPointerOverUI())
                return;

            // Chuột phải hủy chế độ giữ chọn mục tiêu bằng con trỏ vàng
            if (heldSlot != TargetedSlot.None && WasRightMousePressedThisFrame())
            {
                previewCancelledFrame = Time.frameCount;
                CancelHeldSkillPreview();
                return;
            }

            if (heldSlot == TargetedSlot.Spell2)
            {
                ProcessHeldSlot(TargetedSlot.Spell2, KeyCode.E, "Spell2", spell2Range, dt, CanCastSpell2, CastSpell2);
                return;
            }
            if (heldSlot == TargetedSlot.Spell3)
            {
                ProcessHeldSlot(TargetedSlot.Spell3, KeyCode.R, "Spell3", spell3Range, dt, CanCastSpell3, CastSpell3);
                return;
            }

            if (WasKeyPressedThisFrame(KeyCode.E) && CanCastSpell2())
            {
                heldSlot = TargetedSlot.Spell2;
                heldDuration = 0f;
                holdPreviewActive = false;
                return;
            }

            if (WasKeyPressedThisFrame(KeyCode.R) && CanCastSpell3())
            {
                heldSlot = TargetedSlot.Spell3;
                heldDuration = 0f;
                holdPreviewActive = false;
            }
        }

        private void ProcessHeldSlot(
            TargetedSlot slot,
            KeyCode key,
            string abilityId,
            float range,
            float dt,
            Func<bool> canCast,
            Action<IAimAssistTarget> onExecute)
        {
            if (!canCast())
            {
                CancelHeldSkillPreview();
                return;
            }

            PlayerAimAssist aimAssist = owner.EnsureAimAssist();
            bool stillHeld = IsKeyHeld(key);
            bool released = WasKeyReleasedThisFrame(key) || !stillHeld;

            if (stillHeld && !released)
            {
                heldDuration += dt;
                if (!holdPreviewActive && heldDuration >= aimAssist.TargetedSkillHoldThreshold)
                {
                    holdPreviewActive = true;
                    aimAssist.BeginTargetedSkillPreview(abilityId, range);
                }
                else if (holdPreviewActive)
                {
                    aimAssist.UpdateTargetedSkillPreview(range, dt);
                }
                return;
            }

            bool fromPreview = holdPreviewActive;
            heldSlot = TargetedSlot.None;
            heldDuration = 0f;
            holdPreviewActive = false;

            aimAssist.CommitTargetedSkill(
                abilityId,
                range,
                onReadyToExecute: target =>
                {
                    if (canCast())
                        onExecute(target);
                },
                fromHoldPreview: fromPreview,
                allowAutoApproach: true);
        }

        private void CancelHeldSkillPreview()
        {
            heldSlot = TargetedSlot.None;
            heldDuration = 0f;
            holdPreviewActive = false;
            if (owner != null && owner.AimAssist != null)
                owner.AimAssist.CancelTargetedSkillPreview();
        }

        // ═════════════════════════ Chiêu E (Spell2) ═════════════════════════
        public bool CanCastSpell2()
        {
            EnsureReferences();
            if (owner == null || !owner.IsAlive || owner.IsStunned) return false;
            if (spell2CooldownRemaining > 0f || isCastingSpell2 || isCastingSpell3) return false;
            if (hsinMovement != null && (hsinMovement.IsSwimming || hsinMovement.isFoxForm || hsinMovement.IsExternallyActionLocked || hsinMovement.IsJumpAttackLocked))
                return false;
            return true;
        }

        public void CastSpell2(IAimAssistTarget target)
        {
            if (!CanCastSpell2() || !IsTargetAlive(target))
                return;

            EnsureVfxPrefabsInEditor();
            FaceTarget(target);
            spell2CooldownRemaining = Mathf.Max(0f, spell2Cooldown);
            if (owner != null && owner.IsLocalPlayer && Game.Networking.P2PNetworkManager.Instance != null && Game.Networking.P2PNetworkManager.Instance.IsOnlineMatchActive)
                Game.Networking.P2PNetworkManager.Instance.BroadcastCombatEvent(owner.NetworkSlotIndex, 3, 0);
            if (spell2Coroutine != null)
                StopCoroutine(spell2Coroutine);
            spell2Coroutine = StartCoroutine(Spell2CastRoutine(target));
        }

        /// <summary>Coroutine chiêu E (cũng dùng trực tiếp trong EditMode test).</summary>
        public IEnumerator CreateSpell2RoutineForTest(IAimAssistTarget target) => Spell2CastRoutine(target);

        private IEnumerator Spell2CastRoutine(IAimAssistTarget target)
        {
            isCastingSpell2 = true;
            try
            {
                FaceTarget(target);
                hsinMovement?.TriggerSpell2Animation();
                ResolveAudio()?.PlaySpell2Cast();

                // 1. Nhảy lùi về đằng sau xa hơn trong khi vẫn hướng mặt về phía mục tiêu
                Vector3 toTarget = GetPlanarDirectionToTarget(target);
                Vector3 backDir = toTarget.sqrMagnitude > 0.001f ? -toTarget : -transform.forward;
                hsinMovement?.StartBackstepDash(backDir, spell2BackstepDistance, spell2BackstepDuration, spell2BackstepJumpHeight);

                float waitBackstep = 0f;
                while (waitBackstep < spell2BackstepDuration)
                {
                    if (owner == null || !owner.IsAlive || owner.IsStunned
                        || (hsinMovement != null && (hsinMovement.IsSwimming || hsinMovement.isFoxForm)))
                    {
                        yield break;
                    }
                    FaceTarget(target);
                    yield return null;
                    waitBackstep += GetRoutineDeltaTime();
                }

                // 2. Bắn lần lượt 5 prefab spell2 từ phía sau Hsin bay theo đường cong Bezier ngẫu nhiên tới mục tiêu
                int count = Mathf.Max(1, spell2ProjectileCount);
                for (int i = 0; i < count; i++)
                {
                    if (owner == null || !owner.IsAlive || owner.IsStunned
                        || (hsinMovement != null && (hsinMovement.IsSwimming || hsinMovement.isFoxForm)))
                    {
                        yield break;
                    }

                    FaceTarget(target);
                    SpawnSingleSpell2Magic(target, i, count);

                    if (i < count - 1 && spell2SpawnInterval > 0f)
                    {
                        float waited = 0f;
                        while (waited < spell2SpawnInterval)
                        {
                            yield return null;
                            waited += GetRoutineDeltaTime();
                        }
                    }
                }
            }
            finally
            {
                isCastingSpell2 = false;
                spell2Coroutine = null;
            }
        }

        private HsinSpell2MagicProjectile SpawnSingleSpell2Magic(IAimAssistTarget target, int index, int totalCount)
        {
            EnsureVfxPrefabsInEditor();
            Vector3 spawnPos = ComputeSpell2SpawnPosition(index, totalCount);

            // Phát VFX Spell2-Flash tại vị trí xuất hiện của đạn (có giới hạn ngân sách & tắt đèn động cho bot)
            if (spell2FlashVFXPrefab != null)
            {
                GameObject flashFx = VfxPool.SpawnForEntity(
                    spell2FlashVFXPrefab,
                    spawnPos,
                    Quaternion.LookRotation(transform.forward, Vector3.up) * spell2FlashVFXPrefab.transform.localRotation,
                    owner,
                    maxConcurrentRemote: 6,
                    allowLightsForRemote: false);
                if (flashFx != null)
                {
                    float flashLifetime = VfxPool.PrepareOneShot(flashFx);
                    if (Application.isPlaying)
                        VfxPool.Release(flashFx, flashLifetime);
                    Spell2FlashSpawned?.Invoke(flashFx);
                }
            }

            // Lấy đạn từ pool (PlayMode) thay vì Instantiate/Destroy liên tục khi nhiều bot dùng E cùng lúc
            Quaternion baseRot = Quaternion.LookRotation(transform.forward, Vector3.up);
            Quaternion spawnRot = spell2ProjectilePrefab != null
                ? baseRot * spell2ProjectilePrefab.transform.localRotation
                : baseRot;
            HsinSpell2MagicProjectile projectile = AcquireSpell2Projectile(spawnPos, spawnRot, out Action<HsinSpell2MagicProjectile> poolReturn);
            GameObject magicGo = projectile.gameObject;

            // Gắn âm thanh spell2-chackram bám theo tia (bot chỉ gắn 1 tia gần camera để tránh 45 AudioSource chồng nhau)
            HsinAudio audio = ResolveAudio();
            audio?.AttachSpell2ChakramAudio(magicGo, index, totalCount);

            // Gắn VFX Spell2 loop và đi theo đạn (bot có giới hạn số VFX đồng thời để tránh tụt FPS)
            if (spell2VFXPrefab != null)
            {
                GameObject loopFx = VfxPool.SpawnAttachedForEntity(
                    spell2VFXPrefab,
                    magicGo.transform,
                    owner,
                    maxConcurrentRemote: 10,
                    allowLightsForRemote: false);
                if (loopFx != null)
                {
                    loopFx.transform.localPosition = Vector3.zero;
                    VfxPool.ConfigureLooping(loopFx);
                    if (audio != null && audio.Spell2ChakramClip != null)
                    {
                        VfxPool.MuteNonMatchingAudio(loopFx, audio.Spell2ChakramClip);
                    }
                }
            }

            Vector3 targetPos = IsTargetAlive(target) ? target.AimWorldPosition : (spawnPos + transform.forward * 6f);
            float dist = Mathf.Max(1f, Vector3.Distance(spawnPos, targetPos));
            float flightDuration = Mathf.Clamp(dist / Mathf.Max(1f, spell2ProjectileSpeed), 0.42f, 1.35f);

            // Đường uốn lượn Bezier ngẫu nhiên (đổi bên trái/phải ngẫu nhiên + độ cong mềm mại)
            float sideSign = (index % 2 == 0 ? 1f : -1f) * (UnityEngine.Random.value < 0.25f ? -1f : 1f);
            float lateral1 = sideSign * UnityEngine.Random.Range(1.0f, 2.6f);
            float lateral2 = -sideSign * UnityEngine.Random.Range(0.7f, 2.2f);
            float vertical1 = UnityEngine.Random.Range(0.55f, 1.95f);
            float vertical2 = UnityEngine.Random.Range(-0.25f, 1.35f);
            float f1 = UnityEngine.Random.Range(0.24f, 0.42f);
            float f2 = UnityEngine.Random.Range(0.58f, 0.78f);

            projectile.Initialize(
                owner,
                target,
                spawnPos,
                flightDuration,
                spell2AdRatio,
                new Vector3(lateral1, vertical1, f1),
                new Vector3(lateral2, vertical2, f2),
                poolReturn);

            activeSpell2Projectiles.Add(projectile);
            if (cachedSpell2ImpactHandler == null)
                cachedSpell2ImpactHandler = OnSpell2ProjectileImpacted;
            projectile.Impacted += cachedSpell2ImpactHandler;
            Spell2MagicSpawned?.Invoke(projectile);
            return projectile;
        }

        private HsinSpell2MagicProjectile AcquireSpell2Projectile(
            Vector3 spawnPos,
            Quaternion spawnRot,
            out Action<HsinSpell2MagicProjectile> returnCallback)
        {
            GameObject prefabKey = spell2ProjectilePrefab;
            if (Application.isPlaying)
            {
                Stack<HsinSpell2MagicProjectile> stack;
                if (prefabKey != null)
                {
                    if (!Spell2ProjectilePool.TryGetValue(prefabKey, out stack))
                    {
                        stack = new Stack<HsinSpell2MagicProjectile>(10);
                        Spell2ProjectilePool[prefabKey] = stack;
                    }
                }
                else
                {
                    stack = Spell2FallbackPool;
                }

                returnCallback = ReturnSpell2ToPoolDelegate;

                while (stack.Count > 0)
                {
                    HsinSpell2MagicProjectile pooled = stack.Pop();
                    if (pooled == null) continue;
                    pooled.PoolPrefabKey = prefabKey;
                    pooled.transform.SetParent(null, false);
                    pooled.transform.SetPositionAndRotation(spawnPos, spawnRot);
                    if (prefabKey != null)
                        pooled.transform.localScale = prefabKey.transform.localScale;
                    pooled.gameObject.SetActive(true);
                    return pooled;
                }
            }
            else
            {
                returnCallback = null;
            }

            GameObject magicGo;
            if (prefabKey != null)
            {
                magicGo = Instantiate(prefabKey, spawnPos, spawnRot);
                magicGo.name = "Spell2-magic";
            }
            else
            {
                magicGo = new GameObject("Spell2-magic");
                magicGo.transform.position = spawnPos;
                magicGo.transform.rotation = spawnRot;
            }

            HsinSpell2MagicProjectile created = magicGo.GetComponent<HsinSpell2MagicProjectile>();
            if (created == null)
                created = magicGo.AddComponent<HsinSpell2MagicProjectile>();
            created.PoolPrefabKey = prefabKey;
            return created;
        }

        private static void ReturnSpell2ProjectileByKey(HsinSpell2MagicProjectile proj)
        {
            if (proj == null) return;
            ReturnSpell2ProjectileToPool(proj.PoolPrefabKey, proj);
        }

        private static void ReturnSpell2ProjectileToPool(GameObject prefabKey, HsinSpell2MagicProjectile proj)
        {
            if (proj == null) return;

            Stack<HsinSpell2MagicProjectile> stack;
            if (prefabKey != null)
            {
                if (!Spell2ProjectilePool.TryGetValue(prefabKey, out stack))
                {
                    stack = new Stack<HsinSpell2MagicProjectile>(10);
                    Spell2ProjectilePool[prefabKey] = stack;
                }
            }
            else
            {
                stack = Spell2FallbackPool;
            }

            if (stack.Count >= MaxPooledSpell2Projectiles)
            {
                Destroy(proj.gameObject);
                return;
            }

            proj.gameObject.SetActive(false);
            stack.Push(proj);
        }

        private Vector3 ComputeSpell2SpawnPosition(int index, int totalCount)
        {
            float normalized = totalCount > 1 ? ((float)index / (totalCount - 1)) * 2f - 1f : 0f; // -1 .. +1
            float lateral = normalized * 1.15f;
            float height = 1.45f + (1f - Mathf.Abs(normalized)) * 0.40f;
            Vector3 back = -transform.forward * Mathf.Max(0.4f, spell2SpawnBackOffset);
            return transform.position + back + transform.right * lateral + Vector3.up * height;
        }

        private void OnSpell2ProjectileImpacted(HsinSpell2MagicProjectile proj, Vector3 impactPos, int appliedDamage)
        {
            activeSpell2Projectiles.Remove(proj);

            EnsureVfxPrefabsInEditor();
            if (spell2HitVFXPrefab != null)
            {
                GameObject hitFx = VfxPool.SpawnForEntity(
                    spell2HitVFXPrefab,
                    impactPos,
                    spell2HitVFXPrefab.transform.localRotation,
                    owner,
                    maxConcurrentRemote: 6,
                    allowLightsForRemote: false);
                if (hitFx != null)
                {
                    float lifetime = VfxPool.PrepareOneShot(hitFx);
                    if (Application.isPlaying)
                        VfxPool.Release(hitFx, lifetime);
                    Spell2HitVfxSpawned?.Invoke(hitFx, impactPos);
                }
            }

            Transform hitFollowTarget = (proj != null && proj.Target != null) ? proj.Target.TargetTransform : null;
            ResolveAudio()?.PlaySpell2Hit(impactPos, hitFollowTarget);
        }

        // ═════════════════════════ Chiêu R (Spell3) ═════════════════════════
        public bool CanCastSpell3()
        {
            EnsureReferences();
            if (owner == null || !owner.IsAlive || owner.IsStunned) return false;
            if (spell3CooldownRemaining > 0f || isCastingSpell3 || isCastingSpell2) return false;
            if (hsinMovement != null && (hsinMovement.IsSwimming || hsinMovement.isFoxForm || hsinMovement.IsExternallyActionLocked || hsinMovement.IsJumpAttackLocked))
                return false;
            return true;
        }

        public void CastSpell3(IAimAssistTarget target)
        {
            if (!CanCastSpell3() || !IsTargetAlive(target))
                return;

            EnsureVfxPrefabsInEditor();
            FaceTarget(target);
            spell3CooldownRemaining = Mathf.Max(0f, spell3Cooldown);
            if (owner != null && owner.IsLocalPlayer && Game.Networking.P2PNetworkManager.Instance != null && Game.Networking.P2PNetworkManager.Instance.IsOnlineMatchActive)
                Game.Networking.P2PNetworkManager.Instance.BroadcastCombatEvent(owner.NetworkSlotIndex, 4, 0);
            if (spell3Coroutine != null)
                StopCoroutine(spell3Coroutine);
            spell3Coroutine = StartCoroutine(Spell3CastRoutine(target));
        }

        /// <summary>Coroutine chiêu R (cũng dùng trực tiếp trong EditMode test).</summary>
        public IEnumerator CreateSpell3RoutineForTest(IAimAssistTarget target) => Spell3CastRoutine(target);

        private IEnumerator Spell3CastRoutine(IAimAssistTarget target)
        {
            isCastingSpell3 = true;
            spell3ExternalLockHeld = false;
            try
            {
                FaceTarget(target);
                if (hsinMovement != null)
                {
                    hsinMovement.BeginExternalActionLock();
                    spell3ExternalLockHeld = true;
                    hsinMovement.TriggerSpell3Animation();
                }

                // Frame 1: phát VFX Spell3-Trails tại vị trí xương "ORG-WeaponProp016" của model (giữ đúng scale mặc định của prefab)
                SpawnSpell3TrailsAtWeaponProp();
                ResolveAudio()?.PlaySpell3Cast(ResolveWeaponPropTransform());

                // Đứng yên hoàn toàn trong quá trình vận chiêu rồi chỉ bắn VFX Spell3 tại đúng frame 15 của animation Spell3
                float elapsed = 0f;
                bool launched = false;
                bool enteredSpell3 = false;
                Animator anim = hsinMovement != null ? hsinMovement.animator : null;
                int spell3Hash = Animator.StringToHash("Spell3");
                bool useAnim = anim != null && hsinMovement != null && hsinMovement.IsAnimatorReady && anim.HasState(0, spell3Hash);
                float maxSafetyWait = Mathf.Max(3.5f, spell3FallbackLaunchDelay);

                while (!launched)
                {
                    if (owner == null || !owner.IsAlive || owner.IsStunned
                        || (hsinMovement != null && (hsinMovement.IsSwimming || hsinMovement.isFoxForm)))
                    {
                        yield break;
                    }

                    FaceTarget(target);

                    if (useAnim)
                    {
                        AnimatorStateInfo cur = anim.GetCurrentAnimatorStateInfo(0);
                        bool inTrans = anim.IsInTransition(0);
                        AnimatorStateInfo next = inTrans ? anim.GetNextAnimatorStateInfo(0) : cur;
                        bool curIsSpell3 = cur.shortNameHash == spell3Hash;
                        bool nextIsSpell3 = inTrans && next.shortNameHash == spell3Hash;

                        if (curIsSpell3 || nextIsSpell3)
                            enteredSpell3 = true;

                        if (curIsSpell3)
                        {
                            float currentFrame = GetStateCurrentFrame(anim, cur, isNextState: false);
                            if (currentFrame >= spell3LaunchFrame)
                            {
                                launched = true;
                                break;
                            }

                            if (inTrans && next.shortNameHash != spell3Hash)
                            {
                                launched = true;
                                break;
                            }
                        }
                        else if (nextIsSpell3)
                        {
                            float nextFrame = GetStateCurrentFrame(anim, next, isNextState: true);
                            if (nextFrame >= spell3LaunchFrame)
                            {
                                launched = true;
                                break;
                            }
                        }
                        else if (enteredSpell3)
                        {
                            launched = true;
                            break;
                        }

                        if (elapsed >= maxSafetyWait)
                        {
                            launched = true;
                            break;
                        }
                    }
                    else if (elapsed >= spell3FallbackLaunchDelay)
                    {
                        launched = true;
                        break;
                    }

                    yield return null;
                    elapsed += GetRoutineDeltaTime();
                }

                FaceTarget(target);
                SpawnSpell3Projectile(target);

                // Tiếp tục đứng yên và hướng về mục tiêu cho tới khi animation Spell3 phát hết
                if (hsinMovement != null && hsinMovement.IsAnimatorReady)
                {
                    var waitEnd = hsinMovement.WaitForSpell3AnimationToFinish(enterTimeout: 0.2f, maxDuration: 2.0f);
                    while (waitEnd.MoveNext())
                    {
                        if (owner == null || !owner.IsAlive || owner.IsStunned
                            || hsinMovement.IsSwimming || hsinMovement.isFoxForm)
                        {
                            yield break;
                        }
                        FaceTarget(target);
                        yield return waitEnd.Current;
                    }
                }
            }
            finally
            {
                if (spell3ExternalLockHeld && hsinMovement != null)
                {
                    hsinMovement.EndExternalActionLock();
                    spell3ExternalLockHeld = false;
                }
                isCastingSpell3 = false;
                spell3Coroutine = null;
            }
        }

        private float GetStateCurrentFrame(Animator anim, AnimatorStateInfo stateInfo, bool isNextState)
        {
            ClipInfoScratch.Clear();
            if (isNextState)
                anim.GetNextAnimatorClipInfo(0, ClipInfoScratch);
            else
                anim.GetCurrentAnimatorClipInfo(0, ClipInfoScratch);

            float clipLength = 0f;
            float clipFrameRate = Mathf.Max(1f, spell3ClipFallbackFrameRate);

            if (ClipInfoScratch.Count > 0 && ClipInfoScratch[0].clip != null)
            {
                AnimationClip clip = ClipInfoScratch[0].clip;
                clipLength = clip.length;
                if (clip.frameRate > 0f)
                    clipFrameRate = clip.frameRate;
            }
            ClipInfoScratch.Clear();

            if (clipLength <= 0.0001f)
            {
                clipLength = stateInfo.length * Mathf.Abs(stateInfo.speed * stateInfo.speedMultiplier);
            }

            if (clipLength <= 0.0001f)
                return 0f;

            return stateInfo.normalizedTime * clipLength * clipFrameRate;
        }

        private GameObject SpawnSpell3TrailsAtWeaponProp()
        {
            EnsureVfxPrefabsInEditor();
            Transform weaponProp = ResolveWeaponPropTransform();
            Vector3 spawnPos = weaponProp != null ? weaponProp.position : (transform.position + Vector3.up * 1.4f);

            if (spell3TrailsVFXPrefab == null)
                return null;

            // Spawn ở world space (không parent trực tiếp vào xương rig bị scale 100x từ FBX)
            // để giữ nguyên kích thước mặc định của prefab Spell3-Trails và bám theo vị trí xương ORG-WeaponProp016.
            Quaternion spawnRot = transform.rotation * spell3TrailsVFXPrefab.transform.localRotation;
            GameObject trailsFx = VfxPool.SpawnForEntity(
                spell3TrailsVFXPrefab,
                spawnPos,
                spawnRot,
                owner,
                maxConcurrentRemote: 4,
                allowLightsForRemote: false);
            if (trailsFx == null)
                return null;
            trailsFx.transform.localScale = spell3TrailsVFXPrefab.transform.localScale;

            if (weaponProp != null)
            {
                var follower = trailsFx.GetComponent<HsinTransformFollower>();
                if (follower == null)
                    follower = trailsFx.AddComponent<HsinTransformFollower>();
                follower.Follow(weaponProp, followRotation: false);
            }

            float lifetime = VfxPool.PrepareOneShot(trailsFx);
            if (Application.isPlaying)
                VfxPool.Release(trailsFx, lifetime);

            Spell3TrailsSpawned?.Invoke(trailsFx, weaponProp);
            return trailsFx;
        }

        private HsinSpell3Projectile SpawnSpell3Projectile(IAimAssistTarget target)
        {
            EnsureVfxPrefabsInEditor();
            Transform weaponProp = ResolveWeaponPropTransform();
            Vector3 spawnPos = weaponProp != null ? weaponProp.position : (transform.position + Vector3.up * 1.4f);

            HsinSpell3Projectile proj = AcquireSpell3Projectile(spawnPos, transform.rotation, out Action<HsinSpell3Projectile> poolReturn);
            GameObject projGo = proj.gameObject;

            if (spell3VFXPrefab != null)
            {
                GameObject fx = VfxPool.SpawnAttachedForEntity(
                    spell3VFXPrefab,
                    projGo.transform,
                    owner,
                    maxConcurrentRemote: 4,
                    allowLightsForRemote: false);
                if (fx != null)
                {
                    fx.transform.localPosition = Vector3.zero;
                    VfxPool.ConfigureLooping(fx);
                }
            }

            if (cachedSpell3ImpactHandler == null)
                cachedSpell3ImpactHandler = HandleSpell3Impact;
            proj.InitializeWithSelfCallback(
                owner,
                target,
                spawnPos,
                spell3ProjectileSpeed,
                cachedSpell3ImpactHandler,
                poolReturn);

            activeSpell3Projectiles.Add(proj);
            ResolveAudio()?.PlaySpell3Launch(spawnPos);
            Spell3ProjectileSpawned?.Invoke(proj);
            return proj;
        }

        private static HsinSpell3Projectile AcquireSpell3Projectile(
            Vector3 spawnPos,
            Quaternion spawnRot,
            out Action<HsinSpell3Projectile> returnCallback)
        {
            if (Application.isPlaying)
            {
                returnCallback = ReturnSpell3ToPoolDelegate;
                while (Spell3ProjectilePool.Count > 0)
                {
                    HsinSpell3Projectile pooled = Spell3ProjectilePool.Pop();
                    if (pooled == null) continue;
                    pooled.transform.SetParent(null, false);
                    pooled.transform.SetPositionAndRotation(spawnPos, spawnRot);
                    pooled.gameObject.SetActive(true);
                    return pooled;
                }
            }
            else
            {
                returnCallback = null;
            }

            var projGo = new GameObject("Spell3-Projectile");
            projGo.transform.SetPositionAndRotation(spawnPos, spawnRot);
            return projGo.AddComponent<HsinSpell3Projectile>();
        }

        private static void ReturnSpell3ProjectileToPool(HsinSpell3Projectile proj)
        {
            if (proj == null) return;
            if (Spell3ProjectilePool.Count >= MaxPooledSpell3Projectiles)
            {
                Destroy(proj.gameObject);
                return;
            }
            proj.gameObject.SetActive(false);
            Spell3ProjectilePool.Push(proj);
        }

        private void HandleSpell3Impact(Vector3 hitPosition, HsinSpell3Projectile proj)
        {
            activeSpell3Projectiles.Remove(proj);

            // 1. Phát VFX Spell3-Hit tại vị trí trúng mục tiêu (có lọc khoảng cách & tắt đèn động cho bot)
            EnsureVfxPrefabsInEditor();
            if (spell3HitVFXPrefab != null)
            {
                GameObject hitFx = VfxPool.SpawnForEntity(
                    spell3HitVFXPrefab,
                    hitPosition,
                    spell3HitVFXPrefab.transform.localRotation,
                    owner,
                    maxConcurrentRemote: 4,
                    allowLightsForRemote: false);
                if (hitFx != null)
                {
                    float lifetime = VfxPool.PrepareOneShot(hitFx);
                    if (Application.isPlaying)
                        VfxPool.Release(hitFx, lifetime);
                    Spell3HitVfxSpawned?.Invoke(hitFx, hitPosition);
                }
            }

            ResolveAudio()?.PlaySpell3Hit(hitPosition);

            // 1b. Tạo hiệu ứng rung màn hình cho tất cả player nằm trong bán kính 25m đang nhìn vào vị trí R trúng mục tiêu (giảm tỷ lệ theo khoảng cách)
            ThirdPersonOrbitCamera.BroadcastWorldShake(
                hitPosition,
                spell3ShakeRadius,
                spell3ShakeAmplitude,
                spell3ShakeDuration,
                spell3ShakeFrequency,
                spell3ShakeRotationAmplitude,
                requireLookingAt: true);

            if (owner == null)
                return;

            // 2. Làm choáng 1.25s và gây sát thương phép theo JSON sát thương của tướng (mặc định 225% AD) cho mọi mục tiêu địch trong bán kính 1.5m quanh vị trí trúng.
            int fallbackRawDamage = Mathf.Max(0, Mathf.RoundToInt(owner.Stats.ad * spell3AdRatio));
            int rawDamage = owner.CalculateAbilityDamage("spell3", out PlayerDamageType spell3DamageType, PlayerDamageType.Magical, fallbackRawDamage);
            float radius = Mathf.Max(0.05f, spell3HitRadius);
            float radiusSqr = radius * radius;

            IReadOnlyList<PlayerEntity> allEntities = PlayerEntity.AllActiveEntities;
            // Snapshot tránh thay đổi danh sách nếu có mục tiêu bị hạ gục và OnDisable ngay khi nhận sát thương
            Spell3VictimsScratch.Clear();
            for (int i = 0; i < allEntities.Count; i++)
            {
                PlayerEntity candidate = allEntities[i];
                if (candidate == null || !candidate.CanBeTargetedBy(owner, ignoreInvulnerable: true))
                    continue;

                Vector3 aimPos = candidate.GetAimWorldPosition();
                bool hit3D = (aimPos - hitPosition).sqrMagnitude <= radiusSqr;
                Vector3 planarDelta = candidate.transform.position - hitPosition;
                float verticalGap = Mathf.Abs(planarDelta.y);
                planarDelta.y = 0f;
                bool hitPlanar = planarDelta.sqrMagnitude <= radiusSqr && verticalGap <= 2.2f;

                if (hit3D || hitPlanar)
                {
                    Spell3VictimsScratch.Add(candidate);
                }
            }

            for (int i = 0; i < Spell3VictimsScratch.Count; i++)
            {
                PlayerEntity victim = Spell3VictimsScratch[i];
                if (victim == null || !victim.IsAlive)
                    continue;

                victim.ApplyStun(spell3StunDuration, owner, "Spell3");
                if (rawDamage > 0)
                {
                    victim.ApplyDamage(rawDamage, owner, "Spell3", spell3DamageType, hitPosition: hitPosition);
                }
            }
            Spell3VictimsScratch.Clear();
        }

        // ═════════════════════════ IBotCombatController (Chiến đấu tự động riêng của Hsin) ═════════════════════════
        public void OnBotTargetChanged(PlayerEntity newTarget)
        {
            EnsureReferences();
            botAttackCountAtTargetAcquire = hsinMovement != null ? hsinMovement.ExecutedAttackCount : 0;
        }

        public void OnBotCombatReset()
        {
            botFoxFormCombatElapsed = 0f;
            botAttackCountAtTargetAcquire = hsinMovement != null ? hsinMovement.ExecutedAttackCount : 0;
        }

        public bool UpdateBotCombat(
            PlayerEntity target,
            float deltaTime,
            float combatTimeOnTarget,
            out BotCombatDirective directive)
        {
            EnsureReferences();
            directive = default;

            if (owner == null || target == null || !owner.IsAlive || !target.IsAlive)
                return false;

            float dt = Mathf.Max(0f, deltaTime);
            Vector3 myPos = transform.position;
            Vector3 targetPos = target.transform.position;
            Vector3 delta3D = targetPos - myPos;
            float dist3D = delta3D.magnitude;
            float verticalGap = Mathf.Abs(delta3D.y);

            Vector3 planarDelta = new Vector3(delta3D.x, 0f, delta3D.z);
            float planarDist = planarDelta.magnitude;
            Vector3 dirToTarget = planarDist > 0.001f ? (planarDelta / planarDist) : transform.forward;

            bool targetVulnerable = !target.IsInvulnerable;
            bool isSwimming = hsinMovement != null && hsinMovement.IsSwimming;
            bool isFoxForm = hsinMovement != null && hsinMovement.isFoxForm;
            bool isCastingSpell = isCastingSpell2 || isCastingSpell3;
            bool isBackstepping = hsinMovement != null && hsinMovement.IsBackstepping;
            bool isActionLocked = hsinMovement != null && (hsinMovement.IsExternallyActionLocked || hsinMovement.IsJumpAttackLocked);
            bool isAttackMovePaused = hsinMovement != null && hsinMovement.IsAttackMovePaused;

            // Đang bơi: ưu tiên bơi nhanh lên bờ/áp sát địch (không thể đánh hay dùng chiêu dưới nước).
            if (isSwimming)
            {
                botFoxFormCombatElapsed = isFoxForm ? botFoxFormCombatElapsed + dt : 0f;
                directive.WantsMoveToTarget = true;
                directive.PreferSprint = true;
                return false;
            }

            // Đang trong dạng Cáo (Q - Spell1): tận dụng bất tử để áp sát, rồi chủ động hóa người khi sẵn sàng tung chiêu.
            if (isFoxForm)
            {
                botFoxFormCombatElapsed += dt;

                if (planarDist > Mathf.Max(2.2f, owner.AttackRange))
                {
                    directive.WantsMoveToTarget = true;
                    directive.PreferSprint = planarDist > botChaseSprintMinDistance;
                }
                else
                {
                    directive.PauseStuckDetection = true;
                    directive.HasFacingOverride = true;
                    directive.FacingDirection = dirToTarget;
                }

                if (ShouldBotExitFoxFormEarly(dist3D, planarDist, targetVulnerable))
                {
                    hsinMovement.RequestBotSpell1();
                    directive.HasFacingOverride = true;
                    directive.FacingDirection = dirToTarget;
                    return true;
                }

                return false;
            }

            botFoxFormCombatElapsed = 0f;

            // Đang thi triển E / R / Jump-Attack / Backstep: giữ hướng nhìn mục tiêu và chờ kết thúc kỹ năng.
            if (isCastingSpell || isBackstepping || isActionLocked)
            {
                directive.PauseStuckDetection = true;
                directive.HasFacingOverride = true;
                directive.FacingDirection = dirToTarget;
                return true;
            }

            // 1. Ưu tiên cao nhất: Chiêu R (Spell3 - làm choáng 1.25s + 225% AD sát thương phép diện rộng, tầm 12m).
            if (targetVulnerable && CanCastSpell3() && dist3D <= spell3Range)
            {
                CastSpell3(target);
                directive.PauseStuckDetection = true;
                directive.HasFacingOverride = true;
                directive.FacingDirection = dirToTarget;
                return true;
            }

            // 2. Chiêu E (Spell2 - nhảy lùi + bắn 5 tia Chakram Bezier, tầm 10m).
            if (targetVulnerable && CanCastSpell2() && dist3D <= spell2Range)
            {
                CastSpell2(target);
                directive.PauseStuckDetection = true;
                directive.HasFacingOverride = true;
                directive.FacingDirection = dirToTarget;
                return true;
            }

            // 3. Chiêu Q (Spell1 - Hóa Cáo bất tử): kích hoạt khi máu thấp hoặc khi cả E & R đều đang hồi chiêu.
            if (ShouldBotTriggerFoxForm(dist3D, target))
            {
                hsinMovement.RequestBotSpell1();
                directive.PauseStuckDetection = true;
                directive.HasFacingOverride = true;
                directive.FacingDirection = dirToTarget;
                return true;
            }

            // 4. Đánh thường (Attack 1 -> 2 -> 3 -> 4 combo) khi đã vào tầm đánh cận chiến.
            float attackRange = Mathf.Max(1.0f, owner.AttackRange);
            bool withinMeleeHitbox = planarDist <= attackRange && verticalGap <= 2.2f;

            if (targetVulnerable && withinMeleeHitbox)
            {
                directive.HasFacingOverride = true;
                directive.FacingDirection = dirToTarget;

                if (hsinMovement != null)
                {
                    if (!hsinMovement.IsAttackLocked
                        && !hsinMovement.IsAttackCooldownActive
                        && !hsinMovement.HasBufferedAttack)
                    {
                        hsinMovement.RequestBotBasicAttack();
                    }

                    if (planarDist <= attackRange * botMeleeHoldRangeRatio || isAttackMovePaused)
                    {
                        directive.PauseStuckDetection = true;
                    }
                    else
                    {
                        directive.WantsMoveToTarget = true;
                    }
                }

                return true;
            }

            // 5. Chưa đủ tầm đánh (hoặc mục tiêu đang bất tử): áp sát hoặc bám mặt chờ hết bất tử.
            if (!targetVulnerable && planarDist <= Mathf.Max(2.2f, attackRange))
            {
                directive.PauseStuckDetection = true;
                directive.HasFacingOverride = true;
                directive.FacingDirection = dirToTarget;
                return false;
            }

            directive.WantsMoveToTarget = true;
            directive.PreferSprint = planarDist > botChaseSprintMinDistance;
            return false;
        }

        private bool ShouldBotTriggerFoxForm(float dist3D, PlayerEntity target)
        {
            if (hsinMovement == null || hsinMovement.isFoxForm || hsinMovement.IsFoxOnCooldown)
                return false;
            if (hsinMovement.IsAttackLocked || hsinMovement.IsExternallyActionLocked || hsinMovement.IsJumpAttackLocked || hsinMovement.IsBackstepping)
                return false;
            if (target != null && target.IsStunned)
                return false;

            if (owner.HealthPercent <= botFoxDefensiveHealthPercent && dist3D <= 20f)
                return true;

            int attacksOnTarget = hsinMovement.ExecutedAttackCount - botAttackCountAtTargetAcquire;
            if (spell2CooldownRemaining > 1.2f
                && spell3CooldownRemaining > 1.2f
                && dist3D <= 12f
                && (owner.HealthPercent < 0.90f || attacksOnTarget >= botFoxWeaveMinBasicAttacks))
            {
                return true;
            }

            return false;
        }

        private bool ShouldBotExitFoxFormEarly(float dist3D, float planarDist, bool targetVulnerable)
        {
            if (hsinMovement == null || !hsinMovement.CanRecastFoxExit || !targetVulnerable)
                return false;

            float minHold = owner.HealthPercent <= 0.35f ? botFoxLowHpMinHoldSeconds : botFoxMinCombatHoldSeconds;
            if (botFoxFormCombatElapsed < minHold)
                return false;

            if (spell3CooldownRemaining <= 0f && dist3D <= spell3Range)
                return true;
            if (spell2CooldownRemaining <= 0f && dist3D <= spell2Range)
                return true;

            return botFoxFormCombatElapsed >= botFoxMaxCombatHoldSeconds && planarDist <= owner.AttackRange + 2.5f;
        }

        // ═════════════════════════ Helpers ═════════════════════════
        private void EnsureReferences()
        {
            if (referencesSearched && Application.isPlaying)
                return;

            referencesSearched = true;
            if (owner == null)
                owner = GetComponent<PlayerEntity>();
            if (hsinMovement == null)
                hsinMovement = GetComponent<HsinMovement>();
            if (hsinAudio == null)
            {
                hsinAudio = GetComponent<HsinAudio>();
                audioSearched = true;
            }
        }

        private HsinAudio ResolveAudio()
        {
            if (hsinAudio == null && (!audioSearched || !Application.isPlaying))
            {
                audioSearched = true;
                hsinAudio = GetComponent<HsinAudio>();
            }
            return hsinAudio;
        }

        private void StopAllSkillRoutines()
        {
            if (spell2Coroutine != null)
            {
                StopCoroutine(spell2Coroutine);
                spell2Coroutine = null;
            }
            if (spell3Coroutine != null)
            {
                StopCoroutine(spell3Coroutine);
                spell3Coroutine = null;
            }
            if (spell3ExternalLockHeld && hsinMovement != null)
            {
                hsinMovement.EndExternalActionLock();
                spell3ExternalLockHeld = false;
            }
            isCastingSpell2 = false;
            isCastingSpell3 = false;
        }

        private void EnsureVfxPrefabsInEditor()
        {
#if UNITY_EDITOR
            if (spell2ProjectilePrefab == null)
                spell2ProjectilePrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(Spell2PrefabPath);
            if (spell2VFXPrefab == null)
                spell2VFXPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + "Spell2.prefab");
            if (spell2FlashVFXPrefab == null)
                spell2FlashVFXPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + "Spell2-Flash.prefab");
            if (spell2HitVFXPrefab == null)
                spell2HitVFXPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + "Spell2-Hit.prefab");
            if (spell3TrailsVFXPrefab == null)
                spell3TrailsVFXPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + "Spell3-Trails.prefab");
            if (spell3VFXPrefab == null)
                spell3VFXPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + "Spell3.prefab");
            if (spell3HitVFXPrefab == null)
                spell3HitVFXPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + "Spell3-Hit.prefab");
#endif
        }

        private void FaceTarget(IAimAssistTarget target)
        {
            Vector3 dir = GetPlanarDirectionToTarget(target);
            if (dir.sqrMagnitude < 0.0001f)
                return;

            if (hsinMovement != null)
                hsinMovement.SetAimAssistFacing(dir);
            else
                transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        }

        private Vector3 GetPlanarDirectionToTarget(IAimAssistTarget target)
        {
            if (!IsTargetAlive(target))
                return transform.forward;

            Vector3 delta = target.AimWorldPosition - transform.position;
            delta.y = 0f;
            return delta.sqrMagnitude > 0.0001f ? delta.normalized : transform.forward;
        }

        private static bool IsTargetAlive(IAimAssistTarget target)
        {
            if (target == null) return false;
            if (target is UnityEngine.Object uo && uo == null) return false;
            return target.TargetTransform != null && target.IsAlive;
        }

        private static Transform FindDescendantByName(Transform root, string targetName)
        {
            if (root == null || string.IsNullOrEmpty(targetName))
                return null;

            if (root.name == targetName)
                return root;

            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDescendantByName(root.GetChild(i), targetName);
                if (found != null)
                    return found;
            }
            return null;
        }

        private static void ConfigureLoopingVFX(GameObject fx)
        {
            if (fx == null) return;
            foreach (ParticleSystem ps in fx.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = ps.main;
                main.loop = true;
            }
            foreach (TrailRenderer tr in fx.GetComponentsInChildren<TrailRenderer>(true))
            {
                tr.emitting = true;
                tr.Clear();
            }
            foreach (AudioSource audio in fx.GetComponentsInChildren<AudioSource>(true))
            {
                audio.loop = true;
            }
        }

        private static float PrepareOneShotVFX(GameObject fx)
        {
            if (fx == null) return 1f;
            float longest = 0f;
            foreach (ParticleSystem ps in fx.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = ps.main;
                main.loop = false;
                float speed = Mathf.Max(0.01f, main.simulationSpeed);
                float total = (MaxCurve(main.startDelay) + main.duration + MaxCurve(main.startLifetime)) / speed;
                if (total > longest) longest = total;
            }
            return Mathf.Clamp(longest + 0.25f, 1f, 10f);
        }

        private static float MaxCurve(ParticleSystem.MinMaxCurve curve)
        {
            switch (curve.mode)
            {
                case ParticleSystemCurveMode.Constant:     return curve.constant;
                case ParticleSystemCurveMode.TwoConstants: return curve.constantMax;
                default:                                   return curve.curveMultiplier;
            }
        }

        private static float GetRoutineDeltaTime()
        {
            return Application.isPlaying ? Time.deltaTime : (1f / 60f);
        }

        private static bool IsPointerOverUI()
        {
            return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        }

        private static bool WasRightMousePressedThisFrame()
        {
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame)
                return true;
#endif
            try { return Input.GetMouseButtonDown(1); } catch { return false; }
        }

        private static bool WasKeyPressedThisFrame(KeyCode code)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null && TryMapKey(code, out Key k) && kb[k].wasPressedThisFrame)
                return true;
#endif
            try { return Input.GetKeyDown(code); } catch { return false; }
        }

        private static bool IsKeyHeld(KeyCode code)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null && TryMapKey(code, out Key k) && kb[k].isPressed)
                return true;
#endif
            try { return Input.GetKey(code); } catch { return false; }
        }

        private static bool WasKeyReleasedThisFrame(KeyCode code)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null && TryMapKey(code, out Key k) && kb[k].wasReleasedThisFrame)
                return true;
#endif
            try { return Input.GetKeyUp(code); } catch { return false; }
        }

#if ENABLE_INPUT_SYSTEM
        private static bool TryMapKey(KeyCode code, out Key key)
        {
            switch (code)
            {
                case KeyCode.E: key = Key.E; return true;
                case KeyCode.R: key = Key.R; return true;
                default: return Enum.TryParse(code.ToString(), true, out key);
            }
        }
#endif
    }
}
