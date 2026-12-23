using System;
using System.Collections;
using System.Collections.Generic;
using Game.Entity.Player;
using MagicaCloth2;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// Streaming & tối ưu FPS đa tầng cho mọi thực thể (<see cref="PlayerEntity"/>) trong trận (tối ưu đặc biệt khi 10 người đứng gần nhau):
/// 1. Khoảng cách 100m / 50m (có vùng đệm hysteresis & rải 2 frame không giật):
///    - Ngoài 100m: tắt render model (Renderer.forceRenderingOff — không đụng vào renderer.enabled của đổi dạng Người/Cáo).
///    - Ngoài 50m: dừng hoàn toàn mô phỏng MagicaCloth (KeepMesh) + tắt IK/Nước.
/// 2. Active Frustum Culling (1A):
///    - Thực thể nằm ngoài góc nhìn camera (sau thời gian trễ chống nhấp nháy 0.25s, ngoại trừ phạm vi cận chiến 4.5m)
///      sẽ tắt render, tắt đổ bóng, tạm dừng toàn bộ MagicaCloth (0 CPU / 0 WriteMesh) và tắt IK.
///    - Khi xoay camera lại gần, hiện ngay ở đúng frame đó (0 độ trễ).
/// 3. Active Occlusion Culling (1B):
///    - Bắn 4 tia raycast không cấp phát (đầu, ngực, vai trái/phải) từ camera cho thực thể ở xa > 8m, bỏ qua Trigger,
///      nước và collider của người chơi khác. Nếu cả 4 tia đều bị địa hình/tường/đá che khuất > 0.25s thì ẩn model
///      và tạm dừng toàn bộ MagicaCloth; chỉ cần 1 tia thoáng lập tức hiện lại ngay.
/// 4. Ngân sách động gần camera (2A + 2B):
///    - Mesh_Cloth (52k đỉnh/người): chỉ giữ cho người chơi local + tối đa K thực thể hiển thị gần nhất (mặc định 3).
///      Các bot khác vẫn giữ BoneCloth nhẹ (tóc/tai/đuôi) trong 50m, còn Mesh_Cloth tạm dừng và chuyển nhẹ 0GC về
///      originalMesh để váy/áo bám xương tự nhiên mà không tốn 2.1 MB/frame WriteMesh.
///    - Đổ bóng (ShadowCasters): chỉ local + tối đa K bot hiển thị gần nhất đổ bóng.
///    - Tắt skinnedMotionVectors cho toàn bộ bot (chỉ giữ cho local player).
///    - SkinQuality.Bone2 + bỏ pass Outline của lilToon (dùng vật liệu clone dùng chung) + Animation LOD cho bot ở xa.
///    - Thu hẹp bán kính HsinFootIK (mặc định 20m).
/// </summary>
[DisallowMultipleComponent]
public sealed class EntityStreamingManager : MonoBehaviour
{
    public static EntityStreamingManager Instance { get; private set; }

    private static readonly string[] LilToonOutlinePassNames =
    {
        "FORWARD_OUTLINE",
        "DEPTHONLY_OUTLINE",
        "DEPTHONLY_OUTLINEONLY",
        "MOTIONVECTORS_OUTLINE",
        "MOTIONVECTORS_OUTLINEONLY"
    };

    [Header("Bán kính streaming (m)")]
    [Tooltip("Chỉ load/hiển thị model thực thể trong bán kính này (ngoài bán kính không hiển thị model).")]
    public float modelVisibleRadius = 100f;
    [Tooltip("Chỉ load/mô phỏng chuyển động Magica Cloth của thực thể trong bán kính này.")]
    public float clothSimulationRadius = ChampionClothUtility.ClothSimulationRadius;
    [Tooltip("Vùng đệm (m) để thực thể đứng sát ranh giới không bị bật/tắt liên tục.")]
    [Min(0f)] public float hysteresis = 2f;
    [Tooltip("Chu kỳ kiểm tra khoảng cách & phân bổ ngân sách (giây).")]
    [Min(0.05f)] public float updateInterval = 0.2f;

    [Header("1A & 1B: Frustum & Occlusion Culling")]
    public bool enableFrustumCulling = true;
    public bool enableOcclusionCulling = true;
    [Tooltip("Bán kính sát nhân vật luôn giữ hiển thị (tránh biến mất khi xoay camera 180° trong cận chiến).")]
    [Min(0f)] public float alwaysVisibleRadius = 4.5f;
    [Tooltip("Khoảng cách tối thiểu từ camera mới bắn tia kiểm tra che khuất.")]
    [Min(1f)] public float occlusionMinDistance = 8f;
    [Tooltip("Thời gian trễ (giây) trước khi ẩn thực thể ra ngoài góc nhìn hoặc bị tường che (hiện lại luôn tức thì).")]
    [Min(0f)] public float hideGraceSeconds = 0.25f;
    [Tooltip("Chu kỳ kiểm tra raycast che khuất cho mỗi thực thể (giây).")]
    [Min(0.04f)] public float occlusionCheckInterval = 0.12f;
    [Tooltip("Số thực thể tối đa kiểm tra raycast che khuất mỗi frame (rải đều tránh spike).")]
    [Min(1)] public int occlusionChecksPerFrame = 3;
    [Tooltip("Camera ghi đè (chủ yếu dùng trong EditMode test; để trống sẽ tự dùng Camera.main khi chạy game).")]
    public Camera overrideCamera;

    [Header("2A & 2B: Ngân sách gần camera (tự đồng bộ theo GraphicsQuality)")]
    [Tooltip("Bật ở mức Mượt: tắt hoàn toàn đổ bóng cho mọi đối tượng kể cả người chơi local.")]
    public bool disableAllShadows;
    [Tooltip("Bật ở mức Mượt: tắt hoàn toàn mô phỏng Magica Cloth cho mọi nhân vật kể cả người chơi local.")]
    public bool disableAllMagicaCloth;
    [Min(0)] public int maxMeshClothEntities = 3;
    [Min(0f)] public float meshClothMaxDistance = 26f;
    [Min(0)] public int maxBoneClothEntities = 9;
    [Min(0f)] public float boneClothMaxDistance = 50f;
    [Min(0)] public int maxShadowCasters = 3;
    [Min(0f)] public float shadowMaxDistance = 32f;
    [Min(0f)] public float footIkRadius = 20f;
    [Min(0f)] public float noOutlineDistance = 18f;
    [Min(0f)] public float skinBone2Distance = 18f;
    public bool enableAnimationLod = true;
    [Min(1f)] public float animLod1Distance = 18f;
    [Min(1f)] public float animLod2Distance = 40f;

    private enum RevealStage
    {
        None = 0,
        WarmAnimator = 1,
        ShowRenderers = 2
    }

    private sealed class EntityState
    {
        public int slotIndex;
        public Renderer[] renderers;
        public ShadowCastingMode[] origShadowCasting;
        public Material[][] origSharedMaterials;
        public Material[][] noOutlineSharedMaterials;
        public bool hasAnyOutlineMaterial;

        public SkinnedMeshRenderer[] skinnedRenderers;
        public bool[] origUpdateWhenOffscreen;
        public bool[] origSkinnedMotionVectors;
        public SkinQuality[] origSkinQuality;

        public Animator[] animators;
        public AnimatorCullingMode[] visibleCullingModes;
        public float[] animAccumulatedDt;
        public bool animLodThrottled;

        public MagicaCloth[] cloths;
        public MagicaCloth[] humanCloths;
        public MagicaCloth[] foxCloths;
        public Transform partitionedFoxRoot;
        public bool clothsPartitioned;
        public HsinMovement hsinMovement;
        public PlayerEntity ownerEntity;
        public IChampionLifecycleDriver lifecycleDriver;
        public HsinFootIK footIK;
        public HsinHeadLookIK headLookIK;
        public Nakroth15010.NakrothFootIK nakrothFootIK;
        public Nakroth15010.NakrothHeadLookIK nakrothHeadLookIK;
        public HsinFoxFootIK[] foxFootIKs;
        public HsinFoxHeadLookIK[] foxHeadLookIKs;
        public Transform scannedFoxIkRoot;
        public bool foxIkScanned;
        public HsinWaterInteraction waterInteraction;

        public bool applied;
        public bool distanceVisible = true;
        public bool detailNear = true;
        public bool frustumVisible = true;
        public bool occluded;
        public float lastInFrustumTime;
        public float occludedSinceTime = -1f;
        public float nextOcclusionCheckTime;

        public bool modelVisible = true;
        public bool shadowActive = true;
        public bool meshClothActive = true;
        public bool boneClothActive = true;
        public bool outlineDisabled;
        public bool useBone2Skinning;
        public float lastSqrDist;

        public bool clothConfigured;
        public GameObject clothReference;
        public RevealStage revealStage;
    }

    private struct VisibleCandidate
    {
        public PlayerEntity entity;
        public EntityState state;
        public float sqrDist;
    }

    private readonly Dictionary<PlayerEntity, EntityState> states = new Dictionary<PlayerEntity, EntityState>();
    private readonly List<PlayerEntity> removeBuffer = new List<PlayerEntity>();
    private readonly List<VisibleCandidate> visibleCandidates = new List<VisibleCandidate>(16);
    private readonly HashSet<Transform> entityRootSet = new HashSet<Transform>();
    private readonly Dictionary<Material, Material> sharedNoOutlineMaterialCache = new Dictionary<Material, Material>();
    private readonly Dictionary<Material, bool> materialOutlinePassCache = new Dictionary<Material, bool>(32);
    private readonly Plane[] frustumPlanes = new Plane[6];
    private readonly RaycastHit[] raycastHitsBuffer = new RaycastHit[12];

    private int occlusionLayerMask;
    private int occlusionCursor;
    private int nextSlotIndex;
    private float nextTickTime;
    private PlayerEntity cachedLocal;
    private Camera cachedMainCamera;
    private int lastEntityRootVersion = -1;
    private int lastFrustumFrame = -1;
    private Camera lastFrustumCamera;
    private Vector3 lastFrustumPos;
    private Quaternion lastFrustumRot;
    private float lastFrustumFov;
    private float lastFrustumAspect;
    private float lastFrustumNear;
    private float lastFrustumFar;
    private bool lastFrustumOrtho;
    private float lastFrustumOrthoSize;
    private Transform cachedWaterSurfaceRoot;
    private bool waterSurfaceLookupDone;

    /// <summary>Số thực thể đang bị ẩn model (ngoài 100m, ngoài khung hình hoặc bị che khuất).</summary>
    public int HiddenModelCount { get; private set; }
    /// <summary>Số thực thể đang ngoài bán kính mô phỏng Magica Cloth (> 50m).</summary>
    public int ClothCulledCount { get; private set; }
    /// <summary>Số thực thể trong 100m đang bị ẩn do ngoài góc nhìn camera (Frustum Culling).</summary>
    public int FrustumCulledCount { get; private set; }
    /// <summary>Số thực thể trong góc nhìn đang bị ẩn do bị địa hình/vật cản che khuất (Occlusion Culling).</summary>
    public int OccludedCount { get; private set; }
    /// <summary>Số thực thể bot đang chạy Mesh_Cloth (không tính local player).</summary>
    public int ActiveRemoteMeshClothCount { get; private set; }
    /// <summary>Số thực thể bot đang chạy BoneCloth (không tính local player).</summary>
    public int ActiveRemoteBoneClothCount { get; private set; }
    /// <summary>Số thực thể bot đang đổ bóng (không tính local player).</summary>
    public int ActiveRemoteShadowCasterCount { get; private set; }

    public static bool IsEntityModelVisible(PlayerEntity entity)
    {
        return Instance == null || Instance.IsModelVisible(entity);
    }

    public static bool IsEntityWithinClothRadius(PlayerEntity entity)
    {
        return Instance == null || Instance.IsWithinClothRadius(entity);
    }

    public bool IsModelVisible(PlayerEntity entity)
    {
        if (entity == null) return false;
        return !states.TryGetValue(entity, out EntityState state) || state.modelVisible;
    }

    public bool IsWithinClothRadius(PlayerEntity entity)
    {
        if (entity == null) return false;
        return !states.TryGetValue(entity, out EntityState state) || state.detailNear;
    }

    public bool IsFrustumCulled(PlayerEntity entity)
    {
        return entity != null && states.TryGetValue(entity, out EntityState state) && state.distanceVisible && !state.frustumVisible;
    }

    public bool IsOccluded(PlayerEntity entity)
    {
        return entity != null && states.TryGetValue(entity, out EntityState state) && state.distanceVisible && state.occluded;
    }

    public bool IsMeshClothActive(PlayerEntity entity)
    {
        return entity != null && (!states.TryGetValue(entity, out EntityState state) || state.meshClothActive);
    }

    public bool IsBoneClothActive(PlayerEntity entity)
    {
        return entity != null && (!states.TryGetValue(entity, out EntityState state) || state.boneClothActive);
    }

    public bool IsOutlineDisabled(PlayerEntity entity)
    {
        return entity != null && states.TryGetValue(entity, out EntityState state) && state.outlineDisabled;
    }

    /// <summary>Áp dụng trực tiếp ngân sách culling/LOD từ preset chất lượng đồ họa (<see cref="GraphicsQualityController"/>).</summary>
    public void ApplyQualityPreset(GraphicsQualityController.QualityPresetConfig preset)
    {
        disableAllShadows = preset.disableAllShadows;
        disableAllMagicaCloth = preset.disableAllMagicaCloth;
        maxMeshClothEntities = Mathf.Max(0, preset.maxMeshClothEntities);
        meshClothMaxDistance = Mathf.Max(0f, preset.meshClothMaxDistance);
        maxBoneClothEntities = Mathf.Max(0, preset.maxBoneClothEntities);
        boneClothMaxDistance = Mathf.Max(0f, preset.boneClothMaxDistance);
        maxShadowCasters = Mathf.Max(0, preset.maxShadowCasters);
        shadowMaxDistance = Mathf.Max(0f, preset.shadowMaxDistance);
        footIkRadius = Mathf.Max(0f, preset.footIkRadius);
        noOutlineDistance = Mathf.Max(0f, preset.noOutlineDistance);
        skinBone2Distance = Mathf.Max(0f, preset.skinBone2Distance);
        animLod1Distance = Mathf.Max(1f, preset.animLod1Distance);
        animLod2Distance = Mathf.Max(animLod1Distance + 1f, preset.animLod2Distance);
        ForceRefresh();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
        BuildOcclusionLayerMask();

        if (Application.isPlaying)
        {
            ApplyQualityPreset(GraphicsQualityController.GetPresetConfig(GameSettings.GraphicsQuality));
        }
    }

    private void OnDestroy()
    {
        RestoreAll();
        DestroyCachedNoOutlineMaterials();
        if (Instance == this)
            Instance = null;
    }

    private void OnDisable()
    {
        RestoreAll();
    }

    /// <summary>Đồng bộ ngay trạng thái tạm dừng MagicaCloth & visibility cho 1 thực thể (ví dụ ngay khi bật/tắt Hsin-Fox).</summary>
    public void SyncEntityClothState(PlayerEntity entity)
    {
        if (entity == null || !states.TryGetValue(entity, out EntityState state) || !state.applied)
            return;

        Transform currentFoxRoot = state.hsinMovement != null ? state.hsinMovement.FoxVisualRoot : null;
        if (!state.foxIkScanned || state.scannedFoxIkRoot != currentFoxRoot)
        {
            state.foxFootIKs = entity.GetComponentsInChildren<HsinFoxFootIK>(true);
            state.foxHeadLookIKs = entity.GetComponentsInChildren<HsinFoxHeadLookIK>(true);
            state.scannedFoxIkRoot = currentFoxRoot;
            state.foxIkScanned = true;
        }
        EnsureEntityClothsPartitioned(entity, state);

        if (entity == cachedLocal || entity.IsLocalPlayer)
        {
            bool localAllowCloth = !disableAllMagicaCloth;
            ApplyFormAwareClothPause(
                state,
                allowMeshCloth: localAllowCloth,
                allowBoneCloth: localAllowCloth,
                swapMeshClothToOriginalWhenPaused: true);
            return;
        }

        if (!state.modelVisible)
        {
            SetRenderersHidden(state, hidden: true);
            ApplyDetailComponents(state, isLocal: false, allowFootIk: false, allowWater: false);
            ChampionClothUtility.ApplyClothExternalPause(
                state.cloths,
                pauseMeshCloth: true,
                swapMeshClothToOriginal: false,
                pauseBoneCloth: true);
            return;
        }

        bool allowFootIk = state.detailNear && footIkRadius > 0.01f && state.lastSqrDist <= footIkRadius * footIkRadius;
        ApplyDetailComponents(state, isLocal: false, allowFootIk: allowFootIk, allowWater: state.detailNear);

        ApplyFormAwareClothPause(
            state,
            allowMeshCloth: state.meshClothActive,
            allowBoneCloth: state.boneClothActive,
            swapMeshClothToOriginalWhenPaused: true);
    }

    /// <summary>Rải đều việc quét Renderer/Material/Animator/MagicaCloth trong lúc loading để tránh khựng frame đầu vào trận.</summary>
    public IEnumerator PrewarmEntitiesRoutine(IList<GameObject> spawnedCharacters, float budgetMsPerFrame = 8f)
    {
        if (occlusionLayerMask == 0)
            BuildOcclusionLayerMask();

        if (spawnedCharacters == null || spawnedCharacters.Count == 0)
            yield break;

        float budgetSec = Mathf.Max(1f, budgetMsPerFrame) * 0.001f;
        float frameStart = Time.realtimeSinceStartup;

        for (int i = 0; i < spawnedCharacters.Count; i++)
        {
            GameObject go = spawnedCharacters[i];
            if (go == null) continue;

            PlayerEntity entity = go.GetComponent<PlayerEntity>();
            if (entity != null)
            {
                GetOrCreateState(entity);
            }

            if (Time.realtimeSinceStartup - frameStart >= budgetSec && i + 1 < spawnedCharacters.Count)
            {
                yield return null;
                frameStart = Time.realtimeSinceStartup;
            }
        }
    }

    /// <summary>Kiểm tra lại khoảng cách & ngân sách ở lần Update kế tiếp.</summary>
    public void ForceRefresh()
    {
        nextTickTime = 0f;
    }

    /// <summary>Áp dụng ngay lập tức (không rải frame, không trễ grace) toàn bộ culling & ngân sách.</summary>
    public void ForceRefreshImmediate()
    {
        if (occlusionLayerMask == 0)
            BuildOcclusionLayerMask();

        nextTickTime = Time.unscaledTime + Mathf.Max(0.05f, updateInterval);
        Tick(immediate: true);
    }

    private void Update()
    {
        if (MatchManager.IsMatchLoading) return;

        StepPendingTransitions();

        bool cameraVisibilityChanged = UpdateCameraVisibilityAndAnimLod();
        if (cameraVisibilityChanged || Time.unscaledTime >= nextTickTime)
        {
            nextTickTime = Time.unscaledTime + Mathf.Max(0.05f, updateInterval);
            Tick(immediate: false);
        }
    }

    private void BuildOcclusionLayerMask()
    {
        int mask = Physics.DefaultRaycastLayers;
        mask &= ~(1 << 2); // Ignore Raycast
        mask &= ~(1 << 4); // Water
        mask &= ~(1 << 5); // UI
        ExcludeNamedLayer(ref mask, "Suimono_Water");
        ExcludeNamedLayer(ref mask, "Suimono_Depth");
        ExcludeNamedLayer(ref mask, "Suimono_Screen");
        occlusionLayerMask = mask;
    }

    private static void ExcludeNamedLayer(ref int mask, string layerName)
    {
        int layer = LayerMask.NameToLayer(layerName);
        if (layer >= 0 && layer < 32)
            mask &= ~(1 << layer);
    }

    private Camera ResolveActiveCamera()
    {
        if (overrideCamera != null)
            return overrideCamera;
        if (!Application.isPlaying)
            return null;
        if (cachedMainCamera == null || !cachedMainCamera.isActiveAndEnabled)
            cachedMainCamera = Camera.main;
        return cachedMainCamera;
    }

    private void EnsureFrustumPlanesUpToDate(Camera cam)
    {
        if (cam == null)
            return;

        int frame = Time.frameCount;
        if (lastFrustumCamera == cam && lastFrustumFrame == frame)
            return;

        Transform camTr = cam.transform;
        Vector3 pos = camTr.position;
        Quaternion rot = camTr.rotation;
        float fov = cam.fieldOfView;
        float aspect = cam.aspect;
        float nearClip = cam.nearClipPlane;
        float farClip = cam.farClipPlane;
        bool ortho = cam.orthographic;
        float orthoSize = cam.orthographicSize;

        if (lastFrustumCamera == cam
            && (pos - lastFrustumPos).sqrMagnitude <= 1e-8f
            && Mathf.Abs(Quaternion.Dot(rot, lastFrustumRot)) >= 0.9999999f
            && Mathf.Abs(fov - lastFrustumFov) <= 1e-4f
            && Mathf.Abs(aspect - lastFrustumAspect) <= 1e-4f
            && Mathf.Abs(nearClip - lastFrustumNear) <= 1e-4f
            && Mathf.Abs(farClip - lastFrustumFar) <= 1e-3f
            && ortho == lastFrustumOrtho
            && (!ortho || Mathf.Abs(orthoSize - lastFrustumOrthoSize) <= 1e-4f))
        {
            lastFrustumFrame = frame;
            return;
        }

        GeometryUtility.CalculateFrustumPlanes(cam, frustumPlanes);
        lastFrustumCamera = cam;
        lastFrustumFrame = frame;
        lastFrustumPos = pos;
        lastFrustumRot = rot;
        lastFrustumFov = fov;
        lastFrustumAspect = aspect;
        lastFrustumNear = nearClip;
        lastFrustumFar = farClip;
        lastFrustumOrtho = ortho;
        lastFrustumOrthoSize = orthoSize;
    }

    private void EnsureEntityRootSetUpToDate(IReadOnlyList<PlayerEntity> entities)
    {
        int version = PlayerEntity.ActiveEntitiesVersion;
        if (lastEntityRootVersion == version)
            return;

        RefreshEntityRootSet(entities);
        lastEntityRootVersion = version;
    }

    private void StepPendingTransitions()
    {
        if (states.Count == 0) return;

        bool revealedOneThisFrame = false;
        foreach (KeyValuePair<PlayerEntity, EntityState> kv in states)
        {
            PlayerEntity entity = kv.Key;
            EntityState state = kv.Value;
            if (entity == null || !entity.isActiveAndEnabled)
                continue;

            if (!revealedOneThisFrame && state.revealStage != RevealStage.None)
            {
                if (!state.distanceVisible || !state.frustumVisible || state.occluded)
                {
                    state.revealStage = RevealStage.None;
                    continue;
                }

                if (state.revealStage == RevealStage.WarmAnimator)
                {
                    RestoreAnimatorsEnabled(state);
                    SetAnimatorsCulling(state, AnimatorCullingMode.AlwaysAnimate);
                    state.revealStage = RevealStage.ShowRenderers;
                    revealedOneThisFrame = true;
                }
                else if (state.revealStage == RevealStage.ShowRenderers)
                {
                    SetRenderersHidden(state, hidden: false);
                    SetAnimatorsCulling(state, AnimatorCullingMode.CullUpdateTransforms);
                    state.modelVisible = true;
                    state.revealStage = RevealStage.None;
                    revealedOneThisFrame = true;
                }
            }
        }
    }

    private bool UpdateCameraVisibilityAndAnimLod()
    {
        IReadOnlyList<PlayerEntity> entities = PlayerEntity.AllActiveEntities;
        if (entities.Count == 0) return false;

        Camera cam = ResolveActiveCamera();
        PlayerEntity local = ResolveLocalPlayer();
        Vector3 refPos = local != null
            ? local.transform.position
            : (cam != null ? cam.transform.position : Vector3.zero);

        bool useCam = cam != null && (enableFrustumCulling || enableOcclusionCulling);
        bool anyVisibilityChanged = false;
        float now = Time.unscaledTime;
        float alwaysVisSqr = alwaysVisibleRadius * alwaysVisibleRadius;
        float occMinSqr = occlusionMinDistance * occlusionMinDistance;

        if (useCam)
        {
            EnsureFrustumPlanesUpToDate(cam);
            EnsureEntityRootSetUpToDate(entities);
        }

        int occlusionCheckedThisFrame = 0;
        int entityCount = entities.Count;

        for (int idx = 0; idx < entityCount; idx++)
        {
            // Rải thứ tự kiểm tra occlusion bằng cursor xoay vòng.
            int i = (occlusionCursor + idx) % entityCount;
            PlayerEntity entity = entities[i];
            if (entity == null || entity == local || !entity.isActiveAndEnabled || entity.IsSpawnHidden)
                continue;

            if (!states.TryGetValue(entity, out EntityState state) || !state.applied)
                continue;

            if (!state.distanceVisible)
                continue;

            Vector3 pos = entity.transform.position;
            float sqrDistToRef = (pos - refPos).sqrMagnitude;
            state.lastSqrDist = sqrDistToRef;

            if (useCam)
            {
                bool prevVisible = state.frustumVisible && !state.occluded;

                // 1A. Frustum Culling (có vùng cận chiến luôn hiện & độ trễ chống nhấp nháy khi ẩn)
                if (enableFrustumCulling)
                {
                    bool inFrustum = sqrDistToRef <= alwaysVisSqr || IsEntityInFrustum(pos);
                    if (inFrustum)
                    {
                        state.lastInFrustumTime = now;
                        state.frustumVisible = true;
                    }
                    else if (now - state.lastInFrustumTime >= hideGraceSeconds)
                    {
                        state.frustumVisible = false;
                    }
                }
                else
                {
                    state.frustumVisible = true;
                }

                // 1B. Occlusion Culling (chỉ kiểm tra thực thể đang nằm trong góc nhìn và ngoài 8m)
                if (enableOcclusionCulling && state.frustumVisible)
                {
                    float sqrDistToCam = (pos - cam.transform.position).sqrMagnitude;
                    if (sqrDistToCam <= occMinSqr)
                    {
                        state.occluded = false;
                        state.occludedSinceTime = -1f;
                    }
                    else if (now >= state.nextOcclusionCheckTime && occlusionCheckedThisFrame < occlusionChecksPerFrame)
                    {
                        state.nextOcclusionCheckTime = now + occlusionCheckInterval;
                        occlusionCheckedThisFrame++;

                        bool blocked = IsEntityOccludedFromCamera(cam, entity, pos);
                        if (!blocked)
                        {
                            state.occluded = false;
                            state.occludedSinceTime = -1f;
                        }
                        else
                        {
                            if (state.occludedSinceTime < 0f)
                                state.occludedSinceTime = now;
                            if (now - state.occludedSinceTime >= hideGraceSeconds)
                                state.occluded = true;
                        }
                    }
                }
                else if (!enableOcclusionCulling)
                {
                    state.occluded = false;
                    state.occludedSinceTime = -1f;
                }

                bool nowVisible = state.frustumVisible && !state.occluded;
                if (nowVisible != prevVisible)
                {
                    anyVisibilityChanged = true;
                    if (!nowVisible)
                    {
                        ApplyHiddenVisuals(state);
                    }
                    else
                    {
                        // Hiện lại tức thì khi xoay camera hoặc ló ra khỏi tường (không chờ 2 frame)
                        state.revealStage = RevealStage.None;
                        SetRenderersHidden(state, hidden: false);
                        state.modelVisible = true;
                    }
                }
            }

            // 2A. Animation LOD cho thực thể bot ĐANG hiển thị ở xa (> animLod1Distance, nơi FootIK đã tắt)
            if (enableAnimationLod && Application.isPlaying)
            {
                StepEntityAnimationLod(state, sqrDistToRef);
            }
        }

        if (entityCount > 0)
            occlusionCursor = (occlusionCursor + Mathf.Max(1, occlusionCheckedThisFrame)) % entityCount;

        return anyVisibilityChanged;
    }

    private void StepEntityAnimationLod(EntityState state, float sqrDist)
    {
        if (state.animators == null || state.animators.Length == 0)
            return;

        float lod1Sqr = animLod1Distance * animLod1Distance;
        float lod2Sqr = animLod2Distance * animLod2Distance;

        bool canThrottle = state.modelVisible
                           && state.revealStage == RevealStage.None
                           && sqrDist > lod1Sqr
                           && !IsInCombatOrTransformState(state, sqrDist, lod2Sqr);

        if (!canThrottle)
        {
            if (state.animLodThrottled)
                RestoreAnimatorsEnabled(state);
            return;
        }

        int frameStep = sqrDist > lod2Sqr ? 4 : 2;
        bool shouldTickThisFrame = ((Time.frameCount + state.slotIndex) % frameStep) == 0;
        float dt = Time.deltaTime;

        bool isFoxVisual = state.hsinMovement != null && state.hsinMovement.IsFoxVisualActive;
        Animator humanAnim = state.hsinMovement != null ? state.hsinMovement.animator : null;

        state.animLodThrottled = true;
        for (int i = 0; i < state.animators.Length; i++)
        {
            Animator anim = state.animators[i];
            if (anim == null || !anim.gameObject.activeInHierarchy || anim.runtimeAnimatorController == null)
                continue;
            if (isFoxVisual && anim == humanAnim)
            {
                if (anim.enabled) anim.enabled = false;
                continue;
            }

            if (anim.enabled)
                anim.enabled = false;

            state.animAccumulatedDt[i] += dt;
            if (shouldTickThisFrame && state.animAccumulatedDt[i] > 0f)
            {
                anim.Update(state.animAccumulatedDt[i]);
                state.animAccumulatedDt[i] = 0f;
            }
        }
    }

    private static readonly int TagAttackHash = Animator.StringToHash("Attack");
    private static readonly int TagSpellHash = Animator.StringToHash("Spell");
    private static readonly int TagStunHash = Animator.StringToHash("Stun");

    private static bool IsInCombatOrTransformState(EntityState state, float sqrDist, float lod2Sqr)
    {
        // Ngoài 40m (lod2): luôn giữ Animation LOD 20Hz kể cả khi đang giao tranh (anim.Update(accumulatedDt) vẫn tiến độ chuẩn).
        if (sqrDist > lod2Sqr)
            return false;

        if (state.ownerEntity != null && state.ownerEntity.IsStunned)
            return true;

        if (state.hsinMovement != null)
        {
            if (!state.hsinMovement.IsAnimatorReady)
                return true;
            // Không throttle Animation LOD trong lúc đang biến hình vào/ra dạng Cáo.
            if (state.hsinMovement.isFoxForm && !state.hsinMovement.IsFoxVisualActive)
                return true;
            // Chỉ cần 60Hz khi đang vận chiêu đứng yên (Spell3 cần bắt đúng frame 15) hoặc bị choáng.
            if (state.hsinMovement.IsExternallyActionLocked)
                return true;
            if (state.hsinMovement.Entity != null && state.hsinMovement.Entity.IsStunned)
                return true;
        }

        Animator[] anims = state.animators;
        for (int i = 0; i < anims.Length; i++)
        {
            Animator anim = anims[i];
            if (anim == null || !anim.enabled || !anim.gameObject.activeInHierarchy || anim.runtimeAnimatorController == null)
                continue;

            int tagHash = anim.GetCurrentAnimatorStateInfo(0).tagHash;
            if (tagHash == TagSpellHash || tagHash == TagStunHash)
                return true;
        }
        return false;
    }

    private static void RestoreAnimatorsEnabled(EntityState state, bool includeHumanInFox = false)
    {
        state.animLodThrottled = false;
        if (state.animators == null) return;

        bool isFoxVisual = !includeHumanInFox && state.hsinMovement != null && state.hsinMovement.IsFoxVisualActive;
        Animator humanAnim = isFoxVisual ? state.hsinMovement.animator : null;

        for (int i = 0; i < state.animators.Length; i++)
        {
            Animator anim = state.animators[i];
            if (anim != null)
            {
                if (isFoxVisual && anim == humanAnim)
                {
                    if (anim.enabled) anim.enabled = false;
                }
                else if (!anim.enabled)
                {
                    anim.enabled = true;
                }
            }
            if (state.animAccumulatedDt != null && i < state.animAccumulatedDt.Length)
                state.animAccumulatedDt[i] = 0f;
        }
    }

    private void Tick(bool immediate)
    {
        PlayerEntity local = ResolveLocalPlayer();
        Camera activeCam = ResolveActiveCamera();

        Vector3 referencePosition;
        if (local != null)
        {
            referencePosition = local.transform.position;
        }
        else if (activeCam != null)
        {
            referencePosition = activeCam.transform.position;
        }
        else
        {
            Camera fallback = Application.isPlaying ? null : Camera.main;
            if (fallback == null) return;
            referencePosition = fallback.transform.position;
        }

        GameObject clothReference = local != null ? local.gameObject : null;

        float modelHide = Mathf.Max(0f, modelVisibleRadius);
        float modelShow = Mathf.Max(0f, modelHide - hysteresis);
        float clothHide = Mathf.Max(0f, clothSimulationRadius);
        float clothShow = Mathf.Max(0f, clothHide - hysteresis);
        float modelHideSqr = modelHide * modelHide;
        float modelShowSqr = modelShow * modelShow;
        float clothHideSqr = clothHide * clothHide;
        float clothShowSqr = clothShow * clothShow;
        float alwaysVisSqr = alwaysVisibleRadius * alwaysVisibleRadius;
        float occMinSqr = occlusionMinDistance * occlusionMinDistance;

        IReadOnlyList<PlayerEntity> entities = PlayerEntity.AllActiveEntities;
        bool useCam = activeCam != null && (enableFrustumCulling || enableOcclusionCulling);
        if (useCam)
        {
            EnsureFrustumPlanesUpToDate(activeCam);
            EnsureEntityRootSetUpToDate(entities);
        }

        visibleCandidates.Clear();
        int hidden = 0;
        int clothCulled = 0;
        int frustumCulled = 0;
        int occludedCount = 0;
        float now = Time.unscaledTime;

        for (int i = 0; i < entities.Count; i++)
        {
            PlayerEntity entity = entities[i];
            if (entity == null) continue;

            EntityState state = GetOrCreateState(entity);

            // Distance Culling 50m của MagicaCloth (KeepMesh + CameraCulling.Keep).
            if (!state.clothConfigured || state.clothReference != clothReference)
            {
                ChampionClothUtility.ConfigureDistanceCulling(
                    entity.gameObject,
                    clothReference,
                    clothSimulationRadius,
                    enableCulling: true,
                    keepMesh: true);
                state.clothReference = clothReference;
                state.clothConfigured = true;
            }

            if (entity == local)
            {
                ApplyLocalPlayerState(entity, state);
                continue;
            }

            if (entity.IsSpawnHidden)
            {
                ApplyHiddenVisuals(state);
                state.applied = true;
                hidden++;
                continue;
            }

            Vector3 pos = entity.transform.position;
            float sqr = (pos - referencePosition).sqrMagnitude;
            state.lastSqrDist = sqr;

            bool effectivelyDistVisible = state.distanceVisible || state.revealStage != RevealStage.None;
            bool wantDistVisible = effectivelyDistVisible ? sqr <= modelHideSqr : sqr <= modelShowSqr;
            bool wantNear = state.detailNear ? sqr <= clothHideSqr : sqr <= clothShowSqr;
            wantNear &= wantDistVisible;

            bool enteredDistanceFromFar = !state.distanceVisible && wantDistVisible;
            state.distanceVisible = wantDistVisible;
            state.detailNear = wantNear;

            if (!wantDistVisible)
            {
                state.frustumVisible = false;
                state.occluded = false;
                state.occludedSinceTime = -1f;
                ApplyHiddenVisuals(state);
                state.applied = true;
                hidden++;
                clothCulled++;
                continue;
            }

            // Đánh giá Frustum & Occlusion ngay trong Tick khi immediate / lần đầu / vừa vào 100m
            if (useCam)
            {
                if (enableFrustumCulling)
                {
                    bool inFrustum = sqr <= alwaysVisSqr || IsEntityInFrustum(pos);
                    if (inFrustum)
                    {
                        state.lastInFrustumTime = now;
                        state.frustumVisible = true;
                    }
                    else if (immediate || !state.applied || enteredDistanceFromFar || now - state.lastInFrustumTime >= hideGraceSeconds)
                    {
                        state.frustumVisible = false;
                    }
                }
                else
                {
                    state.frustumVisible = true;
                }

                if (enableOcclusionCulling && state.frustumVisible)
                {
                    float sqrDistToCam = (pos - activeCam.transform.position).sqrMagnitude;
                    if (sqrDistToCam <= occMinSqr)
                    {
                        state.occluded = false;
                        state.occludedSinceTime = -1f;
                    }
                    else if (immediate || !state.applied || enteredDistanceFromFar)
                    {
                        bool blocked = IsEntityOccludedFromCamera(activeCam, entity, pos);
                        state.occluded = blocked;
                        state.occludedSinceTime = blocked ? now : -1f;
                        state.nextOcclusionCheckTime = now + occlusionCheckInterval;
                    }
                }
                else if (!enableOcclusionCulling)
                {
                    state.occluded = false;
                    state.occludedSinceTime = -1f;
                }
            }
            else
            {
                state.frustumVisible = true;
                state.occluded = false;
                state.occludedSinceTime = -1f;
            }

            bool wantRendered = state.frustumVisible && !state.occluded;
            if (!wantRendered)
            {
                ApplyHiddenVisuals(state);
                state.applied = true;
                hidden++;
                if (!state.frustumVisible) frustumCulled++;
                else if (state.occluded) occludedCount++;
                if (!wantNear) clothCulled++;
                continue;
            }

            // Thực thể đang trong 100m, trong khung hình và không bị che khuất!
            if (immediate || !state.applied || !enteredDistanceFromFar)
            {
                state.revealStage = RevealStage.None;
                if (!state.applied || !state.modelVisible)
                {
                    SetRenderersHidden(state, hidden: false);
                    state.modelVisible = true;
                }
            }
            else
            {
                // Vừa bước từ ngoài 100m vào: rải 2 frame (Frame 1 dựng Animator, Frame 2 hiện model)
                if (!state.modelVisible && state.revealStage == RevealStage.None)
                {
                    state.revealStage = RevealStage.WarmAnimator;
                }
            }

            SetAnimatorsCulling(state, AnimatorCullingMode.CullUpdateTransforms);
            if (!wantNear) clothCulled++;

            visibleCandidates.Add(new VisibleCandidate
            {
                entity = entity,
                state = state,
                sqrDist = sqr
            });
        }

        // Sắp xếp các thực thể bot đang hiển thị từ gần đến xa (insertion sort: 0 GC, cực nhanh với N <= 10)
        SortVisibleCandidatesByDistance();

        float meshClothMaxSqr = meshClothMaxDistance * meshClothMaxDistance;
        float boneClothMaxSqr = boneClothMaxDistance * boneClothMaxDistance;
        float shadowMaxSqr = shadowMaxDistance * shadowMaxDistance;
        float footIkSqr = footIkRadius * footIkRadius;
        float noOutlineSqr = noOutlineDistance * noOutlineDistance;
        float bone2Sqr = skinBone2Distance * skinBone2Distance;

        int activeMeshCloths = 0;
        int activeBoneCloths = 0;
        int activeShadows = 0;

        for (int rank = 0; rank < visibleCandidates.Count; rank++)
        {
            VisibleCandidate c = visibleCandidates[rank];
            EntityState state = c.state;
            float sqr = c.sqrDist;

            bool allowMeshCloth = !disableAllMagicaCloth
                                  && state.detailNear
                                  && activeMeshCloths < maxMeshClothEntities
                                  && meshClothMaxDistance > 0.01f
                                  && sqr <= meshClothMaxSqr;
            bool allowBoneCloth = !disableAllMagicaCloth
                                  && state.detailNear
                                  && activeBoneCloths < maxBoneClothEntities
                                  && boneClothMaxDistance > 0.01f
                                  && sqr <= boneClothMaxSqr;
            bool allowShadow = !disableAllShadows
                               && state.detailNear
                               && activeShadows < maxShadowCasters
                               && shadowMaxDistance > 0.01f
                               && sqr <= shadowMaxSqr;
            bool disableOutline = noOutlineDistance <= 0.01f || sqr > noOutlineSqr;
            bool useBone2 = !state.detailNear || skinBone2Distance <= 0.01f || sqr > bone2Sqr;
            bool allowFootIk = state.detailNear && footIkRadius > 0.01f && sqr <= footIkSqr;
            bool allowWater = state.detailNear;

            if (allowMeshCloth) activeMeshCloths++;
            if (allowBoneCloth) activeBoneCloths++;
            if (allowShadow) activeShadows++;

            ApplyRemoteVisibleBudget(
                state,
                allowMeshCloth,
                allowBoneCloth,
                allowShadow,
                disableOutline,
                useBone2,
                allowFootIk,
                allowWater);

            state.applied = true;
        }

        HiddenModelCount = hidden;
        ClothCulledCount = clothCulled;
        FrustumCulledCount = frustumCulled;
        OccludedCount = occludedCount;
        ActiveRemoteMeshClothCount = activeMeshCloths;
        ActiveRemoteBoneClothCount = activeBoneCloths;
        ActiveRemoteShadowCasterCount = activeShadows;

        CleanupDestroyedEntities();
    }

    private void SortVisibleCandidatesByDistance()
    {
        for (int i = 1; i < visibleCandidates.Count; i++)
        {
            VisibleCandidate key = visibleCandidates[i];
            int j = i - 1;
            while (j >= 0 && visibleCandidates[j].sqrDist > key.sqrDist)
            {
                visibleCandidates[j + 1] = visibleCandidates[j];
                j--;
            }
            visibleCandidates[j + 1] = key;
        }
    }

    private void RefreshEntityRootSet(IReadOnlyList<PlayerEntity> entities)
    {
        entityRootSet.Clear();
        for (int i = 0; i < entities.Count; i++)
        {
            PlayerEntity e = entities[i];
            if (e != null)
                entityRootSet.Add(e.transform.root);
        }
    }

    private bool IsEntityInFrustum(Vector3 entityPos)
    {
        // Hộp bao mở rộng (2.8 x 3.0 x 2.8m) che trọn tóc, đuôi cáo và động tác chém để không bị cắt mất sớm ở mép màn hình.
        var bounds = new Bounds(entityPos + new Vector3(0f, 1.15f, 0f), new Vector3(2.8f, 3.0f, 2.8f));
        return GeometryUtility.TestPlanesAABB(frustumPlanes, bounds);
    }

    private bool IsEntityOccludedFromCamera(Camera cam, PlayerEntity target, Vector3 entityPos)
    {
        Vector3 camPos = cam.transform.position;
        Vector3 camRight = cam.transform.right;

        // 4 điểm kiểm tra: đầu, ngực, vai trái, vai phải. Chỉ cần 1 tia thoáng -> KHÔNG bị che khuất.
        if (!IsPointBlocked(camPos, entityPos + new Vector3(0f, 1.65f, 0f))) return false;
        if (!IsPointBlocked(camPos, entityPos + new Vector3(0f, 1.00f, 0f))) return false;
        if (!IsPointBlocked(camPos, entityPos + new Vector3(0f, 1.15f, 0f) + camRight * 0.45f)) return false;
        if (!IsPointBlocked(camPos, entityPos + new Vector3(0f, 1.15f, 0f) - camRight * 0.45f)) return false;

        return true;
    }

    private bool IsPointBlocked(Vector3 origin, Vector3 targetPoint)
    {
        Vector3 delta = targetPoint - origin;
        float dist = delta.magnitude;
        if (dist <= 0.6f) return false;

        float maxHitDist = dist - 0.35f;
        int hitCount = Physics.RaycastNonAlloc(
            origin,
            delta / dist,
            raycastHitsBuffer,
            maxHitDist,
            occlusionLayerMask,
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hitCount; i++)
        {
            Collider col = raycastHitsBuffer[i].collider;
            if (col == null || col.isTrigger) continue;

            // Bỏ qua collider của bất kỳ người chơi/bot nào (tránh người đứng trước làm ẩn người đứng sau)
            if (entityRootSet.Contains(col.transform.root))
                continue;

            // Bỏ qua mặt nước nếu vô tình đặt ở layer Default (tránh GetComponent lặp trong vòng raycast)
            if (!waterSurfaceLookupDone)
            {
                waterSurfaceLookupDone = true;
                WaterSurface ws = FindAnyObjectByType<WaterSurface>();
                cachedWaterSurfaceRoot = ws != null ? ws.transform.root : null;
            }
            if (cachedWaterSurfaceRoot != null && col.transform.root == cachedWaterSurfaceRoot)
                continue;

            return true;
        }

        return false;
    }

    private void ApplyLocalPlayerState(PlayerEntity entity, EntityState state)
    {
        state.revealStage = RevealStage.None;
        state.distanceVisible = true;
        state.detailNear = true;
        state.frustumVisible = true;
        state.occluded = false;
        state.occludedSinceTime = -1f;

        bool spawnHidden = entity != null && entity.IsSpawnHidden;
        if (spawnHidden)
        {
            if (!state.applied || state.modelVisible)
            {
                SetRenderersHidden(state, hidden: true);
                state.modelVisible = false;
            }
        }
        else if (!state.applied || !state.modelVisible)
        {
            SetRenderersHidden(state, hidden: false);
            state.modelVisible = true;
        }

        RestoreAnimatorsEnabled(state);
        for (int i = 0; i < state.animators.Length; i++)
        {
            Animator anim = state.animators[i];
            if (anim != null && anim.cullingMode != state.visibleCullingModes[i])
                anim.cullingMode = state.visibleCullingModes[i];
        }

        bool localAllowShadow = !disableAllShadows;
        bool localAllowCloth = !disableAllMagicaCloth;

        ApplyShadowAndSkinning(state, isLocal: true, allowShadow: localAllowShadow, useBone2: false);
        ApplyOutlineMaterialState(state, disableOutline: false);
        ApplyDetailComponents(state, isLocal: true, allowFootIk: true, allowWater: true);

        ApplyFormAwareClothPause(
            state,
            allowMeshCloth: localAllowCloth,
            allowBoneCloth: localAllowCloth,
            swapMeshClothToOriginalWhenPaused: true);
        state.meshClothActive = localAllowCloth;
        state.boneClothActive = localAllowCloth;
        state.applied = true;
    }

    private void ApplyHiddenVisuals(EntityState state)
    {
        state.revealStage = RevealStage.None;
        if (!state.applied || state.modelVisible)
        {
            SetRenderersHidden(state, hidden: true);
            state.modelVisible = false;
        }

        // Trả Animator về enabled + CullUpdateTransforms để engine C++ tự bỏ tính xương nhưng không đóng băng state combat.
        if (state.animLodThrottled)
            RestoreAnimatorsEnabled(state);
        SetAnimatorsCulling(state, AnimatorCullingMode.CullUpdateTransforms);

        ApplyShadowAndSkinning(state, isLocal: false, allowShadow: false, useBone2: true);
        ApplyDetailComponents(state, isLocal: false, allowFootIk: false, allowWater: false);

        // Tạm dừng toàn bộ cloth (0 CPU / 0 WriteMesh), không cần đổi mesh vì renderer đang forceRenderingOff = true.
        ChampionClothUtility.ApplyClothExternalPause(
            state.cloths,
            pauseMeshCloth: true,
            swapMeshClothToOriginal: false,
            pauseBoneCloth: true);
        state.meshClothActive = false;
        state.boneClothActive = false;
    }

    private void ApplyRemoteVisibleBudget(
        EntityState state,
        bool allowMeshCloth,
        bool allowBoneCloth,
        bool allowShadow,
        bool disableOutline,
        bool useBone2,
        bool allowFootIk,
        bool allowWater)
    {
        ApplyShadowAndSkinning(state, isLocal: false, allowShadow: allowShadow, useBone2: useBone2);
        ApplyOutlineMaterialState(state, disableOutline: disableOutline);
        ApplyDetailComponents(state, isLocal: false, allowFootIk: allowFootIk, allowWater: allowWater);

        // Khi thực thể đang HIỂN THỊ mà bị tạm dừng Mesh_Cloth (vượt ngân sách hoặc > 50m),
        // chuyển nhẹ 0GC về originalMesh để váy/áo vẫn bám chuyển động xương tự nhiên!
        ApplyFormAwareClothPause(
            state,
            allowMeshCloth: allowMeshCloth,
            allowBoneCloth: allowBoneCloth,
            swapMeshClothToOriginalWhenPaused: true);
        state.meshClothActive = allowMeshCloth;
        state.boneClothActive = allowBoneCloth;
    }

    private static void EnsureEntityClothsPartitioned(PlayerEntity entity, EntityState state)
    {
        Transform foxRoot = state.hsinMovement != null ? state.hsinMovement.FoxVisualRoot : null;
        if (state.clothsPartitioned && state.partitionedFoxRoot == foxRoot)
            return;

        if (state.cloths == null || state.cloths.Length == 0 || state.partitionedFoxRoot != foxRoot)
            state.cloths = ChampionClothUtility.GetAllCharacterClothsArray(entity.gameObject);

        state.partitionedFoxRoot = foxRoot;
        state.clothsPartitioned = true;

        if (state.cloths == null || state.cloths.Length == 0)
        {
            state.humanCloths = Array.Empty<MagicaCloth>();
            state.foxCloths = Array.Empty<MagicaCloth>();
            return;
        }

        if (foxRoot == null)
        {
            state.humanCloths = state.cloths;
            state.foxCloths = Array.Empty<MagicaCloth>();
            return;
        }

        int foxCount = 0;
        for (int i = 0; i < state.cloths.Length; i++)
        {
            if (state.cloths[i] != null && state.cloths[i].transform.IsChildOf(foxRoot))
                foxCount++;
        }

        if (foxCount == 0)
        {
            state.humanCloths = state.cloths;
            state.foxCloths = Array.Empty<MagicaCloth>();
            return;
        }

        var human = new MagicaCloth[state.cloths.Length - foxCount];
        var fox = new MagicaCloth[foxCount];
        int hIdx = 0;
        int fIdx = 0;
        for (int i = 0; i < state.cloths.Length; i++)
        {
            MagicaCloth c = state.cloths[i];
            if (c != null && c.transform.IsChildOf(foxRoot))
                fox[fIdx++] = c;
            else
                human[hIdx++] = c;
        }

        state.humanCloths = human;
        state.foxCloths = fox;
    }

    private static void ApplyFormAwareClothPause(
        EntityState state,
        bool allowMeshCloth,
        bool allowBoneCloth,
        bool swapMeshClothToOriginalWhenPaused)
    {
        bool isFoxVisual = state.hsinMovement != null && state.hsinMovement.IsFoxVisualActive;
        if (isFoxVisual)
        {
            if (state.humanCloths != null && state.humanCloths.Length > 0)
            {
                ChampionClothUtility.ApplyClothExternalPause(
                    state.humanCloths,
                    pauseMeshCloth: true,
                    swapMeshClothToOriginal: false,
                    pauseBoneCloth: true);
            }

            if (state.foxCloths != null && state.foxCloths.Length > 0)
            {
                ChampionClothUtility.ApplyClothExternalPause(
                    state.foxCloths,
                    pauseMeshCloth: !allowMeshCloth,
                    swapMeshClothToOriginal: swapMeshClothToOriginalWhenPaused && !allowMeshCloth,
                    pauseBoneCloth: !allowBoneCloth);
            }
            return;
        }

        MagicaCloth[] activeCloths = (state.humanCloths != null && state.humanCloths.Length > 0)
            ? state.humanCloths
            : state.cloths;
        ChampionClothUtility.ApplyClothExternalPause(
            activeCloths,
            pauseMeshCloth: !allowMeshCloth,
            swapMeshClothToOriginal: swapMeshClothToOriginalWhenPaused && !allowMeshCloth,
            pauseBoneCloth: !allowBoneCloth);

        if (state.foxCloths != null && state.foxCloths.Length > 0)
        {
            ChampionClothUtility.ApplyClothExternalPause(
                state.foxCloths,
                pauseMeshCloth: true,
                swapMeshClothToOriginal: false,
                pauseBoneCloth: true);
        }
    }

    private PlayerEntity ResolveLocalPlayer()
    {
        if (cachedLocal != null && cachedLocal.IsLocalPlayer && cachedLocal.isActiveAndEnabled)
            return cachedLocal;

        cachedLocal = null;
        IReadOnlyList<PlayerEntity> entities = PlayerEntity.AllActiveEntities;
        for (int i = 0; i < entities.Count; i++)
        {
            PlayerEntity e = entities[i];
            if (e != null && e.IsLocalPlayer && e.isActiveAndEnabled)
            {
                cachedLocal = e;
                break;
            }
        }
        return cachedLocal;
    }

    private EntityState GetOrCreateState(PlayerEntity entity)
    {
        if (states.TryGetValue(entity, out EntityState state))
            return state;

        state = new EntityState
        {
            slotIndex = nextSlotIndex++,
            lastInFrustumTime = Time.unscaledTime
        };

        // Renderer của model (gồm cả model đang tắt như Hsin-Fox). Bỏ qua VFX của pool đang gắn tạm vào nhân vật.
        Renderer[] all = entity.GetComponentsInChildren<Renderer>(true);
        var renderers = new List<Renderer>(all.Length);
        var skinned = new List<SkinnedMeshRenderer>(4);
        for (int i = 0; i < all.Length; i++)
        {
            Renderer r = all[i];
            if (r == null || r.GetComponentInParent<PooledVfx>(true) != null) continue;
            renderers.Add(r);
            if (r is SkinnedMeshRenderer smr) skinned.Add(smr);
        }
        state.renderers = renderers.ToArray();
        state.origShadowCasting = new ShadowCastingMode[state.renderers.Length];
        state.origSharedMaterials = new Material[state.renderers.Length][];
        state.noOutlineSharedMaterials = new Material[state.renderers.Length][];

        for (int i = 0; i < state.renderers.Length; i++)
        {
            Renderer r = state.renderers[i];
            state.origShadowCasting[i] = r.shadowCastingMode;
            Material[] sharedMats = r.sharedMaterials;
            state.origSharedMaterials[i] = sharedMats;

            if (TryBuildNoOutlineMaterialArray(sharedMats, out Material[] noOutlineMats))
            {
                state.noOutlineSharedMaterials[i] = noOutlineMats;
                state.hasAnyOutlineMaterial = true;
            }
        }

        state.skinnedRenderers = skinned.ToArray();
        state.origUpdateWhenOffscreen = new bool[state.skinnedRenderers.Length];
        state.origSkinnedMotionVectors = new bool[state.skinnedRenderers.Length];
        state.origSkinQuality = new SkinQuality[state.skinnedRenderers.Length];
        for (int i = 0; i < state.skinnedRenderers.Length; i++)
        {
            SkinnedMeshRenderer smr = state.skinnedRenderers[i];
            state.origUpdateWhenOffscreen[i] = smr.updateWhenOffscreen;
            state.origSkinnedMotionVectors[i] = smr.skinnedMotionVectors;
            state.origSkinQuality[i] = smr.quality;
        }

        state.animators = entity.GetComponentsInChildren<Animator>(true);
        state.visibleCullingModes = new AnimatorCullingMode[state.animators.Length];
        state.animAccumulatedDt = new float[state.animators.Length];
        for (int i = 0; i < state.animators.Length; i++)
            state.visibleCullingModes[i] = state.animators[i] != null ? state.animators[i].cullingMode : AnimatorCullingMode.AlwaysAnimate;

        state.cloths = ChampionClothUtility.GetAllCharacterClothsArray(entity.gameObject);
        state.ownerEntity = entity;
        state.hsinMovement = entity.GetComponent<HsinMovement>();
        state.lifecycleDriver = entity.GetComponent<IChampionLifecycleDriver>();
        state.footIK = entity.GetComponent<HsinFootIK>();
        state.headLookIK = entity.GetComponent<HsinHeadLookIK>();
        state.nakrothFootIK = entity.GetComponent<Nakroth15010.NakrothFootIK>();
        state.nakrothHeadLookIK = entity.GetComponent<Nakroth15010.NakrothHeadLookIK>();
        state.foxFootIKs = entity.GetComponentsInChildren<HsinFoxFootIK>(true);
        state.foxHeadLookIKs = entity.GetComponentsInChildren<HsinFoxHeadLookIK>(true);
        state.scannedFoxIkRoot = state.hsinMovement != null ? state.hsinMovement.FoxVisualRoot : null;
        state.foxIkScanned = true;
        state.waterInteraction = entity.GetComponent<HsinWaterInteraction>();
        EnsureEntityClothsPartitioned(entity, state);

        states.Add(entity, state);
        return state;
    }

    private bool TryBuildNoOutlineMaterialArray(Material[] origMats, out Material[] result)
    {
        result = null;
        if (origMats == null || origMats.Length == 0)
            return false;

        int firstOutlineIndex = -1;
        for (int i = 0; i < origMats.Length; i++)
        {
            if (HasEnabledOutlinePassCached(origMats[i]))
            {
                firstOutlineIndex = i;
                break;
            }
        }

        if (firstOutlineIndex < 0)
            return false;

        result = new Material[origMats.Length];
        for (int i = 0; i < firstOutlineIndex; i++)
        {
            result[i] = origMats[i];
        }
        result[firstOutlineIndex] = GetOrCreateSharedNoOutlineMaterial(origMats[firstOutlineIndex]);
        for (int i = firstOutlineIndex + 1; i < origMats.Length; i++)
        {
            Material src = origMats[i];
            result[i] = HasEnabledOutlinePassCached(src) ? GetOrCreateSharedNoOutlineMaterial(src) : src;
        }
        return true;
    }

    private bool HasEnabledOutlinePassCached(Material mat)
    {
        if (mat == null) return false;
        if (materialOutlinePassCache.TryGetValue(mat, out bool cached))
            return cached;

        bool hasOutline = HasEnabledOutlinePass(mat);
        materialOutlinePassCache[mat] = hasOutline;
        return hasOutline;
    }

    private static bool HasEnabledOutlinePass(Material mat)
    {
        if (mat == null) return false;
        for (int i = 0; i < LilToonOutlinePassNames.Length; i++)
        {
            string pass = LilToonOutlinePassNames[i];
            if (mat.FindPass(pass) >= 0 && mat.GetShaderPassEnabled(pass))
                return true;
        }
        return false;
    }

    private Material GetOrCreateSharedNoOutlineMaterial(Material src)
    {
        if (sharedNoOutlineMaterialCache.TryGetValue(src, out Material cached) && cached != null)
            return cached;

        var clone = new Material(src)
        {
            name = src.name + " (NoOutline)"
        };
        for (int i = 0; i < LilToonOutlinePassNames.Length; i++)
        {
            string pass = LilToonOutlinePassNames[i];
            if (clone.FindPass(pass) >= 0)
                clone.SetShaderPassEnabled(pass, false);
        }

        sharedNoOutlineMaterialCache[src] = clone;
        return clone;
    }

    private static void SetRenderersHidden(EntityState state, bool hidden)
    {
        Renderer[] renderers = state.renderers;
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null)
                renderers[i].forceRenderingOff = hidden;
        }

        SkinnedMeshRenderer[] skinned = state.skinnedRenderers;
        for (int i = 0; i < skinned.Length; i++)
        {
            if (skinned[i] != null)
                skinned[i].updateWhenOffscreen = !hidden && state.origUpdateWhenOffscreen[i];
        }

        if (state.lifecycleDriver != null)
            state.lifecycleDriver.SetVisualRenderersHidden(hidden);
    }

    private static void ApplyShadowAndSkinning(EntityState state, bool isLocal, bool allowShadow, bool useBone2)
    {
        bool needShadowUpdate = !state.applied || state.shadowActive != allowShadow;
        if (needShadowUpdate)
        {
            state.shadowActive = allowShadow;
            Renderer[] renderers = state.renderers;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null) continue;
                ShadowCastingMode wantedShadow = allowShadow ? state.origShadowCasting[i] : ShadowCastingMode.Off;
                if (renderers[i].shadowCastingMode != wantedShadow)
                    renderers[i].shadowCastingMode = wantedShadow;
            }
        }

        bool needSkinUpdate = !state.applied || state.useBone2Skinning != useBone2;
        if (needSkinUpdate)
        {
            state.useBone2Skinning = useBone2;
            SkinnedMeshRenderer[] skinned = state.skinnedRenderers;
            for (int i = 0; i < skinned.Length; i++)
            {
                SkinnedMeshRenderer smr = skinned[i];
                if (smr == null) continue;

                // Bot luôn tắt skinnedMotionVectors (giảm gấp đôi chi phí skinning + pass MotionVectors cho 9 bot)
                bool wantMotion = isLocal && state.origSkinnedMotionVectors[i];
                if (smr.skinnedMotionVectors != wantMotion)
                    smr.skinnedMotionVectors = wantMotion;

                SkinQuality wantQuality = useBone2 ? SkinQuality.Bone2 : state.origSkinQuality[i];
                if (smr.quality != wantQuality)
                    smr.quality = wantQuality;
            }
        }
    }

    private static void ApplyOutlineMaterialState(EntityState state, bool disableOutline)
    {
        if (!state.hasAnyOutlineMaterial)
            return;

        if (state.applied && state.outlineDisabled == disableOutline)
            return;

        state.outlineDisabled = disableOutline;
        Renderer[] renderers = state.renderers;
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null || state.noOutlineSharedMaterials[i] == null)
                continue;

            Material[] target = disableOutline ? state.noOutlineSharedMaterials[i] : state.origSharedMaterials[i];
            if (target != null)
                r.sharedMaterials = target;
        }
    }

    private static void SetAnimatorsCulling(EntityState state, AnimatorCullingMode mode)
    {
        Animator[] animators = state.animators;
        for (int i = 0; i < animators.Length; i++)
        {
            if (animators[i] != null && animators[i].cullingMode != mode)
                animators[i].cullingMode = mode;
        }
    }

    private static void ApplyDetailComponents(EntityState state, bool isLocal, bool allowFootIk, bool allowWater)
    {
        if (state.footIK != null && state.footIK.enabled != allowFootIk)
            state.footIK.enabled = allowFootIk;

        if (state.headLookIK != null)
        {
            bool wantHeadIK = allowFootIk && (isLocal || state.headLookIK.cameraTransform != null);
            if (state.headLookIK.enabled != wantHeadIK)
                state.headLookIK.enabled = wantHeadIK;
        }

        if (state.nakrothFootIK != null && state.nakrothFootIK.enabled != allowFootIk)
            state.nakrothFootIK.enabled = allowFootIk;

        if (state.nakrothHeadLookIK != null)
        {
            bool wantNakrothHeadIK = allowFootIk && (isLocal || state.nakrothHeadLookIK.cameraTransform != null);
            if (state.nakrothHeadLookIK.enabled != wantNakrothHeadIK)
                state.nakrothHeadLookIK.enabled = wantNakrothHeadIK;
        }

        if (state.foxFootIKs != null)
        {
            for (int i = 0; i < state.foxFootIKs.Length; i++)
            {
                HsinFoxFootIK foxFoot = state.foxFootIKs[i];
                if (foxFoot != null && foxFoot.enabled != allowFootIk)
                    foxFoot.enabled = allowFootIk;
            }
        }

        if (state.foxHeadLookIKs != null)
        {
            for (int i = 0; i < state.foxHeadLookIKs.Length; i++)
            {
                HsinFoxHeadLookIK foxHead = state.foxHeadLookIKs[i];
                if (foxHead == null) continue;
                bool wantFoxHeadIK = allowFootIk && (isLocal || foxHead.cameraTransform != null);
                if (foxHead.enabled != wantFoxHeadIK)
                    foxHead.enabled = wantFoxHeadIK;
            }
        }

        if (state.waterInteraction != null && state.waterInteraction.enabled != allowWater)
            state.waterInteraction.enabled = allowWater;
    }

    private void CleanupDestroyedEntities()
    {
        removeBuffer.Clear();
        foreach (KeyValuePair<PlayerEntity, EntityState> kv in states)
        {
            if (kv.Key == null)
                removeBuffer.Add(kv.Key);
        }
        for (int i = 0; i < removeBuffer.Count; i++)
            states.Remove(removeBuffer[i]);
        removeBuffer.Clear();
    }

    private void RestoreAll()
    {
        foreach (KeyValuePair<PlayerEntity, EntityState> kv in states)
        {
            if (kv.Key == null) continue;
            EntityState state = kv.Value;
            bool isLocal = kv.Key.IsLocalPlayer;

            state.revealStage = RevealStage.None;
            SetRenderersHidden(state, hidden: false);
            state.modelVisible = true;
            RestoreAnimatorsEnabled(state, includeHumanInFox: true);
            for (int i = 0; i < state.animators.Length; i++)
            {
                Animator anim = state.animators[i];
                if (anim != null && anim.cullingMode != state.visibleCullingModes[i])
                    anim.cullingMode = state.visibleCullingModes[i];
            }

            state.applied = false;
            ApplyShadowAndSkinning(state, isLocal: true, allowShadow: true, useBone2: false);
            ApplyOutlineMaterialState(state, disableOutline: false);
            ApplyDetailComponents(state, isLocal: isLocal, allowFootIk: true, allowWater: true);
            ChampionClothUtility.ApplyClothExternalPause(
                state.cloths,
                pauseMeshCloth: false,
                swapMeshClothToOriginal: false,
                pauseBoneCloth: false);
            state.meshClothActive = true;
            state.boneClothActive = true;
        }
    }

    private void DestroyCachedNoOutlineMaterials()
    {
        foreach (KeyValuePair<Material, Material> kv in sharedNoOutlineMaterialCache)
        {
            if (kv.Value == null) continue;
            if (Application.isPlaying)
                Destroy(kv.Value);
            else
                DestroyImmediate(kv.Value);
        }
        sharedNoOutlineMaterialCache.Clear();
        materialOutlinePassCache.Clear();
    }
}
