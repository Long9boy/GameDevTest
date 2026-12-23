using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

/// <summary>
/// Áp dụng trực tiếp 4 preset chất lượng đồ họa HDRP (<see cref="GraphicsQualityLevel"/>: Mượt / Thấp / Trung bình / Cao)
/// hoàn toàn ở runtime (tự lưu trạng thái gốc và khôi phục khi hủy, không làm bẩn scene hay asset):
/// - Ghi đè FrameSettings trên Camera chính (<see cref="HDAdditionalCameraData"/>): bóng đổ, VolumetricClouds,
///   SSGI/SSR/SSAO/Volumetrics/Bloom/MotionVectors/MaterialQuality/LODBias và HDRP Software Dynamic Resolution (render scale).
/// - Tạo Global Volume runtime ưu tiên cao nhất (priority 9999) để hạ số cascade bóng, khoảng cách bóng,
///   số bước raymarch mây, tắt bóng mây, hạ SSGI/SSR xuống nửa phân giải ở mức Cao.
/// - Điều chỉnh trực tiếp độ phân giải shadow map của Directional Light, mật độ/LOD của Terrain, WaterSurface và LocalVolumetricFog.
/// - Đồng bộ ngân sách MagicaCloth (Mesh_Cloth + BoneCloth hoặc tắt hoàn toàn ở mức Mượt), đổ bóng, Outline, FootIK và Animation LOD
///   sang <see cref="EntityStreamingManager"/>.
/// </summary>
[DisallowMultipleComponent]
public sealed class GraphicsQualityController : MonoBehaviour
{
    public static GraphicsQualityController Instance { get; private set; }

    public struct QualityPresetConfig
    {
        public GraphicsQualityLevel level;

        // HDRP FrameSettings overrides
        public bool overrideHdrpFrameSettings;
        public bool enableShadowMaps;
        public bool enableVolumetricClouds;
        public bool enableFullResCloudsForSky;
        public bool enableSSGI;
        public bool enableSSR;
        public bool enableTransparentSSR;
        public bool enableSSAO;
        public bool enableAtmosphericScattering;
        public bool enableVolumetrics;
        public bool enableSubsurfaceScattering;
        public bool enableTransparentPrepass;
        public bool enableTransparentPostpass;
        public bool enableContactShadows;
        public bool enableMotionVectors;
        public bool enableObjectMotionVectors;
        public bool enableDistortion;
        public bool enableDecals;
        public bool enableBloom;
        public bool enableAntialiasing;
        public bool enableReflectionProbe;
        public bool enableWaterDecals;
        public MaterialQuality materialQuality;
        public float lodBias;

        // Render scale (Software Dynamic Resolution %: 65..100; 100 = native)
        public float renderScalePercent;
        public int textureMipmapLimit;
        public float cameraFarClipPlane;

        // Runtime Volume & Directional Light shadows/clouds/fog
        public float shadowDistance;
        public int shadowCascadeCount;
        public int directionalShadowResolution;
        public bool disableAllShadows;
        public bool disableAllClouds;
        public int cloudPrimarySteps;
        public int cloudLightSteps;
        public bool cloudShadows;
        public bool enableFogVolume;
        public bool enableVolumetricFogVolume;
        public bool enableLocalVolumetricFog;
        public bool useOptimizedHalfResSSGI;

        // Terrain runtime tuning
        public float terrainPixelError;
        public float terrainTreeBillboardDistance;
        public int terrainMaxFullTrees;
        public float terrainTreeDistance;
        public float terrainDetailDistance;
        public float terrainDetailDensity;
        public float terrainBasemapDistance;
        public ShadowCastingMode terrainShadowCasting;

        // WaterSurface & HDRP Volume runtime tuning
        public bool waterTessellation;
        public float waterMaxTessellationFactor;
        public bool waterDeformation;
        public bool waterFoam;
        public bool waterRipples;
        public bool waterUnderWaterRefraction;
        public float waterTriangleSize;
        public bool enableMicroShadowing;
        public float vramStreamingBudgetMB;

        // MagicaCloth2 global tuning
        public bool disableAllMagicaCloth;
        public int magicaSimulationFrequency;
        public int magicaMaxStepsPerFrame;

        // EntityStreamingManager close-range budgets
        public int maxMeshClothEntities;
        public float meshClothMaxDistance;
        public int maxBoneClothEntities;
        public float boneClothMaxDistance;
        public int maxShadowCasters;
        public float shadowMaxDistance;
        public float footIkRadius;
        public float noOutlineDistance;
        public float skinBone2Distance;
        public float animLod1Distance;
        public float animLod2Distance;
    }

    private sealed class SavedLightState
    {
        public Light light;
        public HDAdditionalLightData hdLight;
        public LightShadows origShadows;
        public bool origResUseOverride;
        public int origResOverride;
        public bool origContactUseOverride;
        public bool origContactOverride;
    }

    private sealed class SavedTerrainState
    {
        public Terrain terrain;
        public float pixelError;
        public float treeBillboardDistance;
        public int treeMaximumFullLODCount;
        public float treeDistance;
        public float detailObjectDistance;
        public float detailObjectDensity;
        public float basemapDistance;
        public ShadowCastingMode shadowCastingMode;
    }

    private sealed class SavedWaterState
    {
        public WaterSurface water;
        public bool tessellation;
        public float maxTessellationFactor;
        public bool deformation;
        public bool foam;
        public bool ripples;
        public bool caustics;
        public bool underWaterRefraction;
    }

    private sealed class SavedFogState
    {
        public LocalVolumetricFog fog;
        public bool enabled;
    }

    private static float activeRenderScalePercent = 100f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        Instance = null;
        activeRenderScalePercent = 100f;
    }

    private Camera lastAppliedCamera;
    private HDAdditionalCameraData savedCameraData;
    private bool hasSavedCameraBaseline;
    private bool origCustomRenderingSettings;
    private bool origAllowDynamicResolution;
    private bool origCamAllowDynamicResolution;
    private float origFarClipPlane;
    private FrameSettingsOverrideMask origOverrideMask;
    private FrameSettings origFrameSettings;
    private int origTextureMipmapLimit;
    private bool origStreamingMipmapsActive;
    private float origStreamingBudgetMB;
    private int origStreamingMaxLevelReduction;
    private bool hasSavedGlobalBaseline;

    private GameObject runtimeVolumeGo;
    private Volume runtimeVolume;
    private VolumeProfile runtimeVolumeProfile;
    private HDShadowSettings volShadowSettings;
    private VolumetricClouds volClouds;
    private CloudLayer volCloudLayer;
    private GlobalIllumination volGI;
    private ScreenSpaceReflection volSSR;
    private ScreenSpaceAmbientOcclusion volSSAO;
    private Bloom volBloom;
    private MicroShadowing volMicroShadow;
    private WaterRendering volWaterRendering;
    private Fog volFog;

    private readonly List<SavedLightState> savedLights = new List<SavedLightState>(4);
    private readonly List<SavedTerrainState> savedTerrains = new List<SavedTerrainState>(2);
    private readonly List<SavedWaterState> savedWaters = new List<SavedWaterState>(2);
    private readonly List<SavedFogState> savedLocalFogs = new List<SavedFogState>(4);
    private bool sceneObjectsCached;
    private float nextSceneCheckTime;

    public static float ActiveRenderScalePercent => activeRenderScalePercent;

    /// <summary>
    /// Quy đổi tùy chỉnh Độ phân giải (<see cref="ResolutionQualityLevel"/>) sang tỷ lệ render 3D HDRP (%).
    /// Hoạt động mượt ngay lập tức trên cả Unity Editor và bản build Standalone mà vẫn giữ UI 100% sắc nét.
    /// </summary>
    public static float GetResolutionScalePercent(ResolutionQualityLevel resolution)
    {
        switch (resolution)
        {
            case ResolutionQualityLevel.Low:
                return 65f;
            case ResolutionQualityLevel.High:
                return 100f;
            default:
                return 82f;
        }
    }

    public static QualityPresetConfig GetPresetConfig(GraphicsQualityLevel level)
    {
        switch (level)
        {
            case GraphicsQualityLevel.Smooth:
                return new QualityPresetConfig
                {
                    level = GraphicsQualityLevel.Smooth,
                    overrideHdrpFrameSettings = true,
                    enableShadowMaps = false,
                    enableVolumetricClouds = false,
                    enableFullResCloudsForSky = false,
                    enableSSGI = false,
                    enableSSR = false,
                    enableTransparentSSR = false,
                    enableSSAO = false,
                    enableAtmosphericScattering = false,
                    enableVolumetrics = false,
                    enableSubsurfaceScattering = false,
                    enableTransparentPrepass = false,
                    enableTransparentPostpass = false,
                    enableContactShadows = false,
                    enableMotionVectors = false,
                    enableObjectMotionVectors = false,
                    enableDistortion = false,
                    enableDecals = false,
                    enableBloom = false,
                    enableAntialiasing = false,
                    enableReflectionProbe = false,
                    enableWaterDecals = false,
                    materialQuality = MaterialQuality.Low,
                    lodBias = 0.65f,
                    renderScalePercent = 72f,
                    textureMipmapLimit = 1,
                    cameraFarClipPlane = 250f,
                    shadowDistance = 0f,
                    shadowCascadeCount = 1,
                    directionalShadowResolution = 256,
                    disableAllShadows = true,
                    disableAllClouds = true,
                    cloudPrimarySteps = 32,
                    cloudLightSteps = 1,
                    cloudShadows = false,
                    enableFogVolume = false,
                    enableVolumetricFogVolume = false,
                    enableLocalVolumetricFog = false,
                    useOptimizedHalfResSSGI = false,
                    terrainPixelError = 24f,
                    terrainTreeBillboardDistance = 45f,
                    terrainMaxFullTrees = 20,
                    terrainTreeDistance = 180f,
                    terrainDetailDistance = 18f,
                    terrainDetailDensity = 0.12f,
                    terrainBasemapDistance = 120f,
                    terrainShadowCasting = ShadowCastingMode.Off,
                    waterTessellation = false,
                    waterMaxTessellationFactor = 1f,
                    waterDeformation = false,
                    waterFoam = false,
                    waterRipples = false,
                    waterUnderWaterRefraction = false,
                    waterTriangleSize = 80f,
                    enableMicroShadowing = false,
                    vramStreamingBudgetMB = 384f,
                    disableAllMagicaCloth = true,
                    magicaSimulationFrequency = 30,
                    magicaMaxStepsPerFrame = 1,
                    maxMeshClothEntities = 0,
                    meshClothMaxDistance = 0f,
                    maxBoneClothEntities = 0,
                    boneClothMaxDistance = 0f,
                    maxShadowCasters = 0,
                    shadowMaxDistance = 0f,
                    footIkRadius = 0f,
                    noOutlineDistance = 0f,
                    skinBone2Distance = 0f,
                    animLod1Distance = 8f,
                    animLod2Distance = 20f
                };

            case GraphicsQualityLevel.Low:
                return new QualityPresetConfig
                {
                    level = GraphicsQualityLevel.Low,
                    overrideHdrpFrameSettings = true,
                    enableShadowMaps = true,
                    enableVolumetricClouds = true,
                    enableFullResCloudsForSky = false,
                    enableSSGI = false,
                    enableSSR = false,
                    enableTransparentSSR = false,
                    enableSSAO = false,
                    enableAtmosphericScattering = true,
                    enableVolumetrics = false,
                    enableSubsurfaceScattering = false,
                    enableTransparentPrepass = false,
                    enableTransparentPostpass = false,
                    enableContactShadows = false,
                    enableMotionVectors = false,
                    enableObjectMotionVectors = false,
                    enableDistortion = false,
                    enableDecals = false,
                    enableBloom = false,
                    enableAntialiasing = false,
                    enableReflectionProbe = true,
                    enableWaterDecals = false,
                    materialQuality = MaterialQuality.Low,
                    lodBias = 0.72f,
                    renderScalePercent = 80f,
                    textureMipmapLimit = 1,
                    cameraFarClipPlane = 360f,
                    shadowDistance = 25f,
                    shadowCascadeCount = 1,
                    directionalShadowResolution = 512,
                    disableAllShadows = false,
                    disableAllClouds = false,
                    cloudPrimarySteps = 32,
                    cloudLightSteps = 1,
                    cloudShadows = false,
                    enableFogVolume = true,
                    enableVolumetricFogVolume = false,
                    enableLocalVolumetricFog = false,
                    useOptimizedHalfResSSGI = false,
                    terrainPixelError = 18f,
                    terrainTreeBillboardDistance = 65f,
                    terrainMaxFullTrees = 40,
                    terrainTreeDistance = 280f,
                    terrainDetailDistance = 28f,
                    terrainDetailDensity = 0.25f,
                    terrainBasemapDistance = 180f,
                    terrainShadowCasting = ShadowCastingMode.Off,
                    waterTessellation = false,
                    waterMaxTessellationFactor = 1f,
                    waterDeformation = false,
                    waterFoam = true,
                    waterRipples = false,
                    waterUnderWaterRefraction = false,
                    waterTriangleSize = 65f,
                    enableMicroShadowing = false,
                    vramStreamingBudgetMB = 512f,
                    disableAllMagicaCloth = false,
                    magicaSimulationFrequency = 35,
                    magicaMaxStepsPerFrame = 1,
                    maxMeshClothEntities = 0,
                    meshClothMaxDistance = 10f,
                    maxBoneClothEntities = 3,
                    boneClothMaxDistance = 18f,
                    maxShadowCasters = 1,
                    shadowMaxDistance = 18f,
                    footIkRadius = 8f,
                    noOutlineDistance = 4f,
                    skinBone2Distance = 6f,
                    animLod1Distance = 10f,
                    animLod2Distance = 24f
                };

            case GraphicsQualityLevel.High:
                return new QualityPresetConfig
                {
                    level = GraphicsQualityLevel.High,
                    overrideHdrpFrameSettings = true,
                    enableShadowMaps = true,
                    enableVolumetricClouds = true,
                    enableFullResCloudsForSky = false,
                    enableSSGI = true,
                    enableSSR = true,
                    enableTransparentSSR = false,
                    enableSSAO = true,
                    enableAtmosphericScattering = true,
                    enableVolumetrics = true,
                    enableSubsurfaceScattering = false,
                    enableTransparentPrepass = false,
                    enableTransparentPostpass = false,
                    enableContactShadows = false,
                    enableMotionVectors = true,
                    enableObjectMotionVectors = false,
                    enableDistortion = false,
                    enableDecals = true,
                    enableBloom = true,
                    enableAntialiasing = true,
                    enableReflectionProbe = true,
                    enableWaterDecals = true,
                    materialQuality = MaterialQuality.High,
                    lodBias = 0.92f,
                    renderScalePercent = 100f,
                    textureMipmapLimit = 0,
                    cameraFarClipPlane = 680f,
                    shadowDistance = 55f,
                    shadowCascadeCount = 3,
                    directionalShadowResolution = 1024,
                    disableAllShadows = false,
                    disableAllClouds = false,
                    cloudPrimarySteps = 32,
                    cloudLightSteps = 2,
                    cloudShadows = false,
                    enableFogVolume = true,
                    enableVolumetricFogVolume = true,
                    enableLocalVolumetricFog = false,
                    useOptimizedHalfResSSGI = true,
                    terrainPixelError = 9f,
                    terrainTreeBillboardDistance = 130f,
                    terrainMaxFullTrees = 140,
                    terrainTreeDistance = 700f,
                    terrainDetailDistance = 50f,
                    terrainDetailDensity = 0.65f,
                    terrainBasemapDistance = 380f,
                    terrainShadowCasting = ShadowCastingMode.Off,
                    waterTessellation = false,
                    waterMaxTessellationFactor = 1f,
                    waterDeformation = false,
                    waterFoam = true,
                    waterRipples = true,
                    waterUnderWaterRefraction = false,
                    waterTriangleSize = 40f,
                    enableMicroShadowing = true,
                    vramStreamingBudgetMB = 900f,
                    disableAllMagicaCloth = false,
                    magicaSimulationFrequency = 50,
                    magicaMaxStepsPerFrame = 1,
                    maxMeshClothEntities = 3,
                    meshClothMaxDistance = 16f,
                    maxBoneClothEntities = 9,
                    boneClothMaxDistance = 35f,
                    maxShadowCasters = 4,
                    shadowMaxDistance = 28f,
                    footIkRadius = 16f,
                    noOutlineDistance = 14f,
                    skinBone2Distance = 14f,
                    animLod1Distance = 16f,
                    animLod2Distance = 34f
                };

            default: // GraphicsQualityLevel.Medium (Mặc định)
                return new QualityPresetConfig
                {
                    level = GraphicsQualityLevel.Medium,
                    overrideHdrpFrameSettings = true,
                    enableShadowMaps = true,
                    enableVolumetricClouds = true,
                    enableFullResCloudsForSky = false,
                    enableSSGI = false,
                    enableSSR = false,
                    enableTransparentSSR = false,
                    enableSSAO = true,
                    enableAtmosphericScattering = true,
                    enableVolumetrics = false,
                    enableSubsurfaceScattering = false,
                    enableTransparentPrepass = false,
                    enableTransparentPostpass = false,
                    enableContactShadows = false,
                    enableMotionVectors = false,
                    enableObjectMotionVectors = false,
                    enableDistortion = false,
                    enableDecals = false,
                    enableBloom = true,
                    enableAntialiasing = true,
                    enableReflectionProbe = true,
                    enableWaterDecals = false,
                    materialQuality = MaterialQuality.Medium,
                    lodBias = 0.80f,
                    renderScalePercent = 88f,
                    textureMipmapLimit = 0,
                    cameraFarClipPlane = 500f,
                    shadowDistance = 38f,
                    shadowCascadeCount = 2,
                    directionalShadowResolution = 1024,
                    disableAllShadows = false,
                    disableAllClouds = false,
                    cloudPrimarySteps = 32,
                    cloudLightSteps = 2,
                    cloudShadows = false,
                    enableFogVolume = true,
                    enableVolumetricFogVolume = false,
                    enableLocalVolumetricFog = false,
                    useOptimizedHalfResSSGI = false,
                    terrainPixelError = 14f,
                    terrainTreeBillboardDistance = 90f,
                    terrainMaxFullTrees = 80,
                    terrainTreeDistance = 420f,
                    terrainDetailDistance = 35f,
                    terrainDetailDensity = 0.45f,
                    terrainBasemapDistance = 250f,
                    terrainShadowCasting = ShadowCastingMode.Off,
                    waterTessellation = false,
                    waterMaxTessellationFactor = 1f,
                    waterDeformation = false,
                    waterFoam = true,
                    waterRipples = false,
                    waterUnderWaterRefraction = false,
                    waterTriangleSize = 50f,
                    enableMicroShadowing = false,
                    vramStreamingBudgetMB = 768f,
                    disableAllMagicaCloth = false,
                    magicaSimulationFrequency = 45,
                    magicaMaxStepsPerFrame = 1,
                    maxMeshClothEntities = 1,
                    meshClothMaxDistance = 12f,
                    maxBoneClothEntities = 5,
                    boneClothMaxDistance = 28f,
                    maxShadowCasters = 2,
                    shadowMaxDistance = 24f,
                    footIkRadius = 12f,
                    noOutlineDistance = 10f,
                    skinBone2Distance = 10f,
                    animLod1Distance = 12f,
                    animLod2Distance = 28f
                };
        }
    }

    private bool hasPendingLoadingApply;
    private bool hasAppliedSnapshot;
    private GraphicsQualityLevel lastAppliedLevel;
    private ResolutionQualityLevel lastAppliedResolution;
    private Scene lastAppliedScene;
    private EntityStreamingManager lastAppliedStreamingManager;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
        EnsureDynamicResScalerRegistered();
    }

    private void OnEnable()
    {
        GameSettings.GraphicsQualityChanged -= HandleGraphicsQualityChanged;
        GameSettings.GraphicsQualityChanged += HandleGraphicsQualityChanged;
        GameSettings.ResolutionQualityChanged -= HandleResolutionQualityChanged;
        GameSettings.ResolutionQualityChanged += HandleResolutionQualityChanged;
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        SceneManager.sceneLoaded += HandleSceneLoaded;
        if (Application.isPlaying && MatchManager.IsMatchLoading)
        {
            hasPendingLoadingApply = true;
        }
        else
        {
            ApplyQuality(GameSettings.GraphicsQuality);
        }
    }

    private void OnDisable()
    {
        GameSettings.GraphicsQualityChanged -= HandleGraphicsQualityChanged;
        GameSettings.ResolutionQualityChanged -= HandleResolutionQualityChanged;
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        hasAppliedSnapshot = false;
        hasPendingLoadingApply = false;
    }

    private void OnDestroy()
    {
        GameSettings.GraphicsQualityChanged -= HandleGraphicsQualityChanged;
        GameSettings.ResolutionQualityChanged -= HandleResolutionQualityChanged;
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        hasAppliedSnapshot = false;
        hasPendingLoadingApply = false;
        RestoreSavedCameraBaseline();
        RestoreSceneObjects();
        RestoreGlobalBaseline();
        DestroyRuntimeVolume();
        if (Instance == this)
            Instance = null;
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        PruneDestroyedSceneCaches();
        sceneObjectsCached = false;
        hasAppliedSnapshot = false;
        if (Application.isPlaying && MatchManager.IsMatchLoading)
        {
            hasPendingLoadingApply = true;
        }
        else
        {
            ApplyQuality(GameSettings.GraphicsQuality);
        }
    }

    private void PruneDestroyedSceneCaches()
    {
        for (int i = savedLights.Count - 1; i >= 0; i--)
            if (savedLights[i].light == null) savedLights.RemoveAt(i);
        for (int i = savedTerrains.Count - 1; i >= 0; i--)
            if (savedTerrains[i].terrain == null) savedTerrains.RemoveAt(i);
        for (int i = savedWaters.Count - 1; i >= 0; i--)
            if (savedWaters[i].water == null) savedWaters.RemoveAt(i);
        for (int i = savedLocalFogs.Count - 1; i >= 0; i--)
            if (savedLocalFogs[i].fog == null) savedLocalFogs.RemoveAt(i);
    }

    private void Update()
    {
        if (MatchManager.IsMatchLoading)
            return;

        if (hasPendingLoadingApply)
        {
            hasPendingLoadingApply = false;
            sceneObjectsCached = false;
            hasAppliedSnapshot = false;
            ApplyQuality(GameSettings.GraphicsQuality);
            return;
        }

        if (Time.unscaledTime < nextSceneCheckTime)
            return;

        nextSceneCheckTime = Time.unscaledTime + 0.5f;
        Camera cam = Camera.main;
        if (cam != null && cam != lastAppliedCamera)
        {
            sceneObjectsCached = false;
            hasAppliedSnapshot = false;
            ApplyQuality(GameSettings.GraphicsQuality);
        }
    }

    private void HandleGraphicsQualityChanged(GraphicsQualityLevel level)
    {
        ApplyQuality(level);
    }

    private void HandleResolutionQualityChanged(ResolutionQualityLevel resolution)
    {
        ApplyResolution(resolution);
    }

    private static void EnsureDynamicResScalerRegistered()
    {
        // Luôn đăng ký lại thay vì dùng cờ static 1 lần, vì khi tắt Reload Domain trong Unity Editor,
        // DynamicResolutionHandler.ResetStaticsOnLoad() sẽ xóa scaler về mặc định (100%) mỗi lần bấm Play.
        DynamicResolutionHandler.SetDynamicResScaler(
            GetActiveRenderScalePercent,
            DynamicResScalePolicyType.ReturnsPercentage);
    }

    private static float GetActiveRenderScalePercent()
    {
        return Mathf.Clamp(activeRenderScalePercent, 65f, 100f);
    }

    /// <summary>Áp dụng ngay lập tức tùy chỉnh Độ phân giải (Thấp 65% / Trung 82% / Cao 100%) mà không đổi cài đặt đồ họa khác.</summary>
    public void ApplyResolution(ResolutionQualityLevel resolution)
    {
        float scalePercent = GetResolutionScalePercent(resolution);
        activeRenderScalePercent = Mathf.Clamp(scalePercent, 65f, 100f);
        EnsureDynamicResScalerRegistered();

        bool enableDynamicRes = activeRenderScalePercent < 99.5f;
        Camera cam = Camera.main;
        if (cam == null && savedCameraData != null)
            cam = savedCameraData.GetComponent<Camera>();

        if (cam != null)
        {
            cam.allowDynamicResolution = enableDynamicRes;
            HDAdditionalCameraData hdCam = cam.GetComponent<HDAdditionalCameraData>();
            if (hdCam != null)
            {
                hdCam.allowDynamicResolution = enableDynamicRes;
            }
        }
        lastAppliedResolution = resolution;
    }

    /// <summary>Tính ngân sách bộ nhớ Texture Streaming an toàn theo dung lượng VRAM thực tế của GPU (đặc biệt bảo vệ GPU 4GB).</summary>
    public static float ComputeSafeVramStreamingBudgetMB(float presetBudgetMB, int gpuVramMB)
    {
        float clampedPreset = Mathf.Clamp(presetBudgetMB, 256f, 2048f);
        if (gpuVramMB <= 0)
            return clampedPreset;

        // GPU 4GB VRAM chạy Unity + HDRP tiêu thụ ~1.8-2.2GB cho khung hình & pipeline -> giữ streaming textures gọn để tránh tràn sang RAM PCIe.
        if (gpuVramMB <= 4200)
            return Mathf.Min(clampedPreset, 768f);
        if (gpuVramMB <= 6200)
            return Mathf.Min(clampedPreset, 1024f);

        return clampedPreset;
    }

    public void ApplyQuality(GraphicsQualityLevel level)
    {
        hasPendingLoadingApply = false;
        ResolutionQualityLevel currentRes = GameSettings.ResolutionQuality;
        Scene currentScene = SceneManager.GetActiveScene();
        Camera currentMainCam = Camera.main;
        EntityStreamingManager currentStreaming = EntityStreamingManager.Instance;

        if (Application.isPlaying
            && hasAppliedSnapshot
            && sceneObjectsCached
            && lastAppliedLevel == level
            && lastAppliedResolution == currentRes
            && lastAppliedScene == currentScene
            && lastAppliedCamera == currentMainCam
            && lastAppliedStreamingManager == currentStreaming)
        {
            return;
        }

        QualityPresetConfig preset = GetPresetConfig(level);

        if (!hasSavedGlobalBaseline)
        {
            origTextureMipmapLimit = QualitySettings.globalTextureMipmapLimit;
            origStreamingMipmapsActive = QualitySettings.streamingMipmapsActive;
            origStreamingBudgetMB = QualitySettings.streamingMipmapsMemoryBudget;
            origStreamingMaxLevelReduction = QualitySettings.streamingMipmapsMaxLevelReduction;
            hasSavedGlobalBaseline = true;
        }

        // Độ phân giải ưu tiên theo tùy chỉnh riêng của người chơi (Thấp / Trung / Cao).
        float resolutionScale = GetResolutionScalePercent(currentRes);
        preset.renderScalePercent = resolutionScale;
        activeRenderScalePercent = Mathf.Clamp(resolutionScale, 65f, 100f);
        EnsureDynamicResScalerRegistered();

        QualitySettings.shadowDistance = preset.shadowDistance;
        if (QualitySettings.globalTextureMipmapLimit != preset.textureMipmapLimit)
            QualitySettings.globalTextureMipmapLimit = preset.textureMipmapLimit;

        QualitySettings.streamingMipmapsActive = true;
        QualitySettings.streamingMipmapsMaxLevelReduction = 3;
        float safeBudget = ComputeSafeVramStreamingBudgetMB(preset.vramStreamingBudgetMB, SystemInfo.graphicsMemorySize);
        if (!Mathf.Approximately(QualitySettings.streamingMipmapsMemoryBudget, safeBudget))
            QualitySettings.streamingMipmapsMemoryBudget = safeBudget;

        ChampionClothUtility.ConfigureGlobalPerformance(
            preset.magicaSimulationFrequency,
            preset.magicaMaxStepsPerFrame);

        if (currentStreaming != null)
        {
            currentStreaming.ApplyQualityPreset(preset);
        }

        ApplyRuntimeVolumeOverrides(preset);
        CacheSceneObjectsIfNeeded();
        ApplySceneObjectOverrides(preset);

        Camera cam = currentMainCam != null ? currentMainCam : Camera.main;
        if (cam != null)
        {
            ApplyToCamera(cam, preset);
            lastAppliedCamera = cam;
        }
        else
        {
            lastAppliedCamera = null;
        }

        hasAppliedSnapshot = true;
        lastAppliedLevel = level;
        lastAppliedResolution = currentRes;
        lastAppliedScene = currentScene;
        lastAppliedStreamingManager = currentStreaming;
    }

    private void EnsureRuntimeVolume()
    {
        if (runtimeVolume != null && runtimeVolumeProfile != null)
            return;

        runtimeVolumeGo = new GameObject("[GraphicsQuality_VolumeOverride]");
        runtimeVolumeGo.transform.SetParent(transform, false);
        runtimeVolume = runtimeVolumeGo.AddComponent<Volume>();
        runtimeVolume.isGlobal = true;
        runtimeVolume.priority = 9999f;
        runtimeVolume.weight = 1f;

        runtimeVolumeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        runtimeVolumeProfile.name = "RuntimeGraphicsQualityProfile";
        runtimeVolume.sharedProfile = runtimeVolumeProfile;

        volShadowSettings = runtimeVolumeProfile.Add<HDShadowSettings>(overrides: false);
        volClouds = runtimeVolumeProfile.Add<VolumetricClouds>(overrides: false);
        volCloudLayer = runtimeVolumeProfile.Add<CloudLayer>(overrides: false);
        volGI = runtimeVolumeProfile.Add<GlobalIllumination>(overrides: false);
        volSSR = runtimeVolumeProfile.Add<ScreenSpaceReflection>(overrides: false);
        volSSAO = runtimeVolumeProfile.Add<ScreenSpaceAmbientOcclusion>(overrides: false);
        volBloom = runtimeVolumeProfile.Add<Bloom>(overrides: false);
        volMicroShadow = runtimeVolumeProfile.Add<MicroShadowing>(overrides: false);
        volWaterRendering = runtimeVolumeProfile.Add<WaterRendering>(overrides: false);
        volFog = runtimeVolumeProfile.Add<Fog>(overrides: false);
    }

    private void DestroyRuntimeVolume()
    {
        if (runtimeVolumeGo != null)
        {
            if (Application.isPlaying) Destroy(runtimeVolumeGo);
            else DestroyImmediate(runtimeVolumeGo);
            runtimeVolumeGo = null;
            runtimeVolume = null;
        }
        if (runtimeVolumeProfile != null)
        {
            if (Application.isPlaying) Destroy(runtimeVolumeProfile);
            else DestroyImmediate(runtimeVolumeProfile);
            runtimeVolumeProfile = null;
        }
        volShadowSettings = null;
        volClouds = null;
        volCloudLayer = null;
        volGI = null;
        volSSR = null;
        volSSAO = null;
        volBloom = null;
        volMicroShadow = null;
        volWaterRendering = null;
        volFog = null;
    }

    private void ApplyRuntimeVolumeOverrides(QualityPresetConfig preset)
    {
        EnsureRuntimeVolume();

        // 1. Bóng đổ (khoảng cách bóng + số cascade: 1/2/3 thay vì 4 cascade nặng mặc định)
        volShadowSettings.active = true;
        volShadowSettings.maxShadowDistance.Override(preset.shadowDistance);
        volShadowSettings.cascadeShadowSplitCount.Override(Mathf.Clamp(preset.shadowCascadeCount, 1, 4));

        // 2. Mây (VolumetricClouds + CloudLayer)
        volClouds.active = true;
        if (preset.disableAllClouds)
        {
            volClouds.enable.Override(false);
            volClouds.shadows.Override(false);
            volCloudLayer.active = true;
            volCloudLayer.opacity.Override(0f);
        }
        else
        {
            volClouds.enable.Override(true);
            volClouds.numPrimarySteps.Override(Mathf.Clamp(preset.cloudPrimarySteps, 32, 1024));
            volClouds.numLightSteps.Override(Mathf.Clamp(preset.cloudLightSteps, 1, 32));
            volClouds.shadows.Override(preset.cloudShadows);
            volCloudLayer.active = false;
            volCloudLayer.opacity.overrideState = false;
        }

        // 3. SSGI (tắt ở Mượt/Thấp/Trung bình; ở Cao tối ưu sang nửa phân giải + mức Low 16 bước không chạy pass khử nhiễu thứ 2)
        volGI.active = true;
        if (!preset.enableSSGI)
        {
            volGI.enable.Override(false);
        }
        else if (preset.useOptimizedHalfResSSGI)
        {
            volGI.enable.Override(true);
            volGI.quality.Override((int)ScalableSettingLevelParameter.Level.Low);
            volGI.fullResolutionSS.Override(false);
        }
        else
        {
            volGI.active = false;
        }

        // 4. SSR (tắt ở Mượt/Thấp/Trung bình; ở Cao dùng mức Low 16 bước và bỏ transparent SSR)
        volSSR.active = true;
        if (!preset.enableSSR)
        {
            volSSR.enabled.Override(false);
            volSSR.enabledTransparent.Override(false);
        }
        else
        {
            volSSR.enabled.Override(true);
            volSSR.enabledTransparent.Override(preset.enableTransparentSSR);
            volSSR.quality.Override((int)ScalableSettingLevelParameter.Level.Low);
        }

        // 5. SSAO (chạy mức Low nửa phân giải 4 bước; tắt temporal accumulation khi không có MotionVectors)
        volSSAO.active = preset.enableSSAO;
        if (preset.enableSSAO)
        {
            volSSAO.quality.Override((int)ScalableSettingLevelParameter.Level.Low);
            volSSAO.temporalAccumulation.Override(preset.enableMotionVectors);
        }

        // 6. Bloom (hạ về mức Low 1/4 phân giải thay vì lọc HighQuality nửa phân giải từ Global Volume scene)
        volBloom.active = preset.enableBloom;
        if (preset.enableBloom)
        {
            volBloom.quality.Override((int)ScalableSettingLevelParameter.Level.Low);
        }

        // 7. MicroShadowing (tắt ở Mượt/Thấp/Trung bình để giảm chi phí đánh giá bóng chi tiết trên mỗi pixel địa hình)
        volMicroShadow.active = true;
        volMicroShadow.enable.Override(preset.enableMicroShadowing);

        // 8. WaterRendering (tăng kích thước tam giác lưới mặt biển để giảm 2x-7x số đỉnh Ocean trên GPU)
        volWaterRendering.active = true;
        volWaterRendering.triangleSize.Override(Mathf.Clamp(preset.waterTriangleSize, 15f, 100f));

        // 9. Fog / VolumetricFog (ở Cao hạ chất lượng VolumetricFog xuống Low + 1 pass Reprojection thay vì Reprojection+Gaussian)
        volFog.active = true;
        volFog.enabled.Override(preset.enableFogVolume);
        volFog.enableVolumetricFog.Override(preset.enableVolumetricFogVolume);
        if (preset.enableVolumetricFogVolume)
        {
            volFog.quality.Override((int)ScalableSettingLevelParameter.Level.Low);
            volFog.denoisingMode.Override(FogDenoisingMode.Reprojection);
        }
    }

    private void CacheSceneObjectsIfNeeded()
    {
        if (sceneObjectsCached) return;
        sceneObjectsCached = true;

        // Lights
        Light[] lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude);
        for (int i = 0; i < lights.Length; i++)
        {
            Light l = lights[i];
            if (l == null || ContainsLight(l)) continue;
            HDAdditionalLightData hd = l.GetComponent<HDAdditionalLightData>();
            savedLights.Add(new SavedLightState
            {
                light = l,
                hdLight = hd,
                origShadows = l.shadows,
                origResUseOverride = hd != null && hd.shadowResolution.useOverride,
                origResOverride = hd != null ? hd.shadowResolution.@override : 1024,
                origContactUseOverride = hd != null && hd.useContactShadow.useOverride,
                origContactOverride = hd != null && hd.useContactShadow.@override
            });
        }

        // Terrains
        Terrain[] terrains = Terrain.activeTerrains;
        for (int i = 0; i < terrains.Length; i++)
        {
            Terrain t = terrains[i];
            if (t == null || ContainsTerrain(t)) continue;
            savedTerrains.Add(new SavedTerrainState
            {
                terrain = t,
                pixelError = t.heightmapPixelError,
                treeBillboardDistance = t.treeBillboardDistance,
                treeMaximumFullLODCount = t.treeMaximumFullLODCount,
                treeDistance = t.treeDistance,
                detailObjectDistance = t.detailObjectDistance,
                detailObjectDensity = t.detailObjectDensity,
                basemapDistance = t.basemapDistance,
                shadowCastingMode = t.shadowCastingMode
            });
        }

        // WaterSurfaces
        WaterSurface[] waters = Object.FindObjectsByType<WaterSurface>(FindObjectsInactive.Exclude);
        for (int i = 0; i < waters.Length; i++)
        {
            WaterSurface w = waters[i];
            if (w == null || ContainsWater(w)) continue;
            savedWaters.Add(new SavedWaterState
            {
                water = w,
                tessellation = w.tessellation,
                maxTessellationFactor = w.maxTessellationFactor,
                deformation = w.deformation,
                foam = w.foam,
                ripples = w.ripples,
                caustics = w.caustics,
                underWaterRefraction = w.underWaterRefraction
            });
        }

        // LocalVolumetricFogs
        LocalVolumetricFog[] fogs = Object.FindObjectsByType<LocalVolumetricFog>(FindObjectsInactive.Exclude);
        for (int i = 0; i < fogs.Length; i++)
        {
            LocalVolumetricFog f = fogs[i];
            if (f == null || ContainsFog(f)) continue;
            savedLocalFogs.Add(new SavedFogState
            {
                fog = f,
                enabled = f.enabled
            });
        }
    }

    private void ApplySceneObjectOverrides(QualityPresetConfig preset)
    {
        // 1. Lights (tắt hẳn bóng ở Mượt, hoặc hạ shadow resolution 512/1024 thay vì 2048)
        for (int i = 0; i < savedLights.Count; i++)
        {
            SavedLightState s = savedLights[i];
            if (s.light == null) continue;

            if (preset.disableAllShadows)
            {
                if (s.hdLight != null)
                {
                    s.hdLight.EnableShadows(false);
                    s.hdLight.useContactShadow.useOverride = true;
                    s.hdLight.useContactShadow.@override = false;
                }
                else
                {
                    s.light.shadows = LightShadows.None;
                }
            }
            else
            {
                if (s.light.shadows != s.origShadows)
                    s.light.shadows = s.origShadows;

                if (s.hdLight != null)
                {
                    s.hdLight.shadowResolution.useOverride = true;
                    s.hdLight.shadowResolution.@override = preset.directionalShadowResolution;
                    s.hdLight.useContactShadow.useOverride = true;
                    s.hdLight.useContactShadow.@override = preset.enableContactShadows;
                }
            }
        }

        // 2. Terrain (cắt mạnh 500 cây 3D + bóng 2 mặt + cỏ dày ở mức thấp/mượt)
        for (int i = 0; i < savedTerrains.Count; i++)
        {
            SavedTerrainState s = savedTerrains[i];
            if (s.terrain == null) continue;

            s.terrain.heightmapPixelError = preset.terrainPixelError;
            s.terrain.treeBillboardDistance = preset.terrainTreeBillboardDistance;
            s.terrain.treeMaximumFullLODCount = preset.terrainMaxFullTrees;
            s.terrain.treeDistance = preset.terrainTreeDistance;
            s.terrain.detailObjectDistance = preset.terrainDetailDistance;
            s.terrain.detailObjectDensity = preset.terrainDetailDensity;
            if (preset.terrainBasemapDistance > 0f)
                s.terrain.basemapDistance = preset.terrainBasemapDistance;
            s.terrain.shadowCastingMode = preset.disableAllShadows
                ? ShadowCastingMode.Off
                : preset.terrainShadowCasting;
        }

        // 3. WaterSurface (tắt tessellation / deformation / ripples nặng trên laptop GPU)
        for (int i = 0; i < savedWaters.Count; i++)
        {
            SavedWaterState s = savedWaters[i];
            if (s.water == null) continue;

            s.water.tessellation = preset.waterTessellation;
            s.water.maxTessellationFactor = preset.waterMaxTessellationFactor;
            s.water.deformation = preset.waterDeformation;
            s.water.foam = preset.waterFoam;
            s.water.ripples = preset.waterRipples;
            s.water.caustics = false;
            s.water.underWaterRefraction = preset.waterUnderWaterRefraction;
        }

        // 4. LocalVolumetricFog
        for (int i = 0; i < savedLocalFogs.Count; i++)
        {
            SavedFogState s = savedLocalFogs[i];
            if (s.fog == null) continue;
            s.fog.enabled = preset.enableLocalVolumetricFog && s.enabled;
        }
    }

    private void ApplyToCamera(Camera cam, QualityPresetConfig preset)
    {
        if (cam == null) return;

        HDAdditionalCameraData hdCam = cam.GetComponent<HDAdditionalCameraData>();
        if (hdCam == null) return;

        if (!hasSavedCameraBaseline || savedCameraData != hdCam)
        {
            RestoreSavedCameraBaseline();
            savedCameraData = hdCam;
            origCustomRenderingSettings = hdCam.customRenderingSettings;
            origAllowDynamicResolution = hdCam.allowDynamicResolution;
            origCamAllowDynamicResolution = cam.allowDynamicResolution;
            origFarClipPlane = cam.farClipPlane;
            origOverrideMask = hdCam.renderingPathCustomFrameSettingsOverrideMask;
            origFrameSettings = hdCam.renderingPathCustomFrameSettings;
            hasSavedCameraBaseline = true;
        }

        cam.farClipPlane = Mathf.Min(origFarClipPlane, preset.cameraFarClipPlane);
        bool enableDrs = preset.renderScalePercent < 99.5f;
        cam.allowDynamicResolution = enableDrs;
        hdCam.allowDynamicResolution = enableDrs;

        if (!preset.overrideHdrpFrameSettings)
        {
            hdCam.customRenderingSettings = origCustomRenderingSettings;
            hdCam.renderingPathCustomFrameSettingsOverrideMask = origOverrideMask;
            hdCam.renderingPathCustomFrameSettings = origFrameSettings;
            return;
        }

        hdCam.customRenderingSettings = true;
        hdCam.renderingPathCustomFrameSettingsOverrideMask = origOverrideMask;
        hdCam.renderingPathCustomFrameSettings = origFrameSettings;

        SetFrameOverride(hdCam, FrameSettingsField.ShadowMaps, preset.enableShadowMaps);
        SetFrameOverride(hdCam, FrameSettingsField.ContactShadows, preset.enableContactShadows);
        SetFrameOverride(hdCam, FrameSettingsField.ScreenSpaceShadows, false);
        SetFrameOverride(hdCam, FrameSettingsField.VolumetricClouds, preset.enableVolumetricClouds);
        SetFrameOverride(hdCam, FrameSettingsField.FullResolutionCloudsForSky, preset.enableFullResCloudsForSky);
        SetFrameOverride(hdCam, FrameSettingsField.SSGI, preset.enableSSGI);
        SetFrameOverride(hdCam, FrameSettingsField.SSR, preset.enableSSR);
        SetFrameOverride(hdCam, FrameSettingsField.TransparentSSR, preset.enableTransparentSSR);
        SetFrameOverride(hdCam, FrameSettingsField.SSAO, preset.enableSSAO);
        SetFrameOverride(hdCam, FrameSettingsField.AtmosphericScattering, preset.enableAtmosphericScattering);
        SetFrameOverride(hdCam, FrameSettingsField.Volumetrics, preset.enableVolumetrics);
        SetFrameOverride(hdCam, FrameSettingsField.SubsurfaceScattering, preset.enableSubsurfaceScattering);
        SetFrameOverride(hdCam, FrameSettingsField.TransparentPrepass, preset.enableTransparentPrepass);
        SetFrameOverride(hdCam, FrameSettingsField.TransparentPostpass, preset.enableTransparentPostpass);
        SetFrameOverride(hdCam, FrameSettingsField.MotionVectors, preset.enableMotionVectors);
        SetFrameOverride(hdCam, FrameSettingsField.ObjectMotionVectors, preset.enableObjectMotionVectors);
        SetFrameOverride(hdCam, FrameSettingsField.Distortion, preset.enableDistortion);
        SetFrameOverride(hdCam, FrameSettingsField.Decals, preset.enableDecals);
        SetFrameOverride(hdCam, FrameSettingsField.Bloom, preset.enableBloom);
        SetFrameOverride(hdCam, FrameSettingsField.Antialiasing, preset.enableAntialiasing);
        SetFrameOverride(hdCam, FrameSettingsField.ReflectionProbe, preset.enableReflectionProbe);
        SetFrameOverride(hdCam, FrameSettingsField.WaterDecals, preset.enableWaterDecals);

        // MaterialQuality & LODBias override
        hdCam.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.MaterialQualityLevel] = true;
        hdCam.renderingPathCustomFrameSettings.materialQuality = preset.materialQuality;

        hdCam.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.LODBiasMode] = true;
        hdCam.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.LODBias] = true;
        hdCam.renderingPathCustomFrameSettings.lodBiasMode = LODBiasMode.OverrideQualitySettings;
        hdCam.renderingPathCustomFrameSettings.lodBias = preset.lodBias;
    }

    private static void SetFrameOverride(HDAdditionalCameraData hdCam, FrameSettingsField field, bool enabled)
    {
        hdCam.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
        hdCam.renderingPathCustomFrameSettings.SetEnabled(field, enabled);
    }

    private void RestoreSavedCameraBaseline()
    {
        if (!hasSavedCameraBaseline)
            return;

        if (savedCameraData != null)
        {
            savedCameraData.customRenderingSettings = origCustomRenderingSettings;
            savedCameraData.allowDynamicResolution = origAllowDynamicResolution;
            savedCameraData.renderingPathCustomFrameSettingsOverrideMask = origOverrideMask;
            savedCameraData.renderingPathCustomFrameSettings = origFrameSettings;

            Camera cam = savedCameraData.GetComponent<Camera>();
            if (cam != null)
            {
                cam.farClipPlane = origFarClipPlane;
                cam.allowDynamicResolution = origCamAllowDynamicResolution;
            }
        }

        savedCameraData = null;
        hasSavedCameraBaseline = false;
    }

    private void RestoreSceneObjects()
    {
        for (int i = 0; i < savedLights.Count; i++)
        {
            SavedLightState s = savedLights[i];
            if (s.light == null) continue;
            s.light.shadows = s.origShadows;
            if (s.hdLight != null)
            {
                s.hdLight.shadowResolution.useOverride = s.origResUseOverride;
                s.hdLight.shadowResolution.@override = s.origResOverride;
                s.hdLight.useContactShadow.useOverride = s.origContactUseOverride;
                s.hdLight.useContactShadow.@override = s.origContactOverride;
            }
        }
        savedLights.Clear();

        for (int i = 0; i < savedTerrains.Count; i++)
        {
            SavedTerrainState s = savedTerrains[i];
            if (s.terrain == null) continue;
            s.terrain.heightmapPixelError = s.pixelError;
            s.terrain.treeBillboardDistance = s.treeBillboardDistance;
            s.terrain.treeMaximumFullLODCount = s.treeMaximumFullLODCount;
            s.terrain.treeDistance = s.treeDistance;
            s.terrain.detailObjectDistance = s.detailObjectDistance;
            s.terrain.detailObjectDensity = s.detailObjectDensity;
            s.terrain.basemapDistance = s.basemapDistance;
            s.terrain.shadowCastingMode = s.shadowCastingMode;
        }
        savedTerrains.Clear();

        for (int i = 0; i < savedWaters.Count; i++)
        {
            SavedWaterState s = savedWaters[i];
            if (s.water == null) continue;
            s.water.tessellation = s.tessellation;
            s.water.maxTessellationFactor = s.maxTessellationFactor;
            s.water.deformation = s.deformation;
            s.water.foam = s.foam;
            s.water.ripples = s.ripples;
            s.water.caustics = s.caustics;
            s.water.underWaterRefraction = s.underWaterRefraction;
        }
        savedWaters.Clear();

        for (int i = 0; i < savedLocalFogs.Count; i++)
        {
            SavedFogState s = savedLocalFogs[i];
            if (s.fog == null) continue;
            s.fog.enabled = s.enabled;
        }
        savedLocalFogs.Clear();
        sceneObjectsCached = false;
    }

    private void RestoreGlobalBaseline()
    {
        if (!hasSavedGlobalBaseline) return;
        activeRenderScalePercent = 100f;
        if (QualitySettings.globalTextureMipmapLimit != origTextureMipmapLimit)
            QualitySettings.globalTextureMipmapLimit = origTextureMipmapLimit;
        QualitySettings.streamingMipmapsActive = origStreamingMipmapsActive;
        QualitySettings.streamingMipmapsMemoryBudget = origStreamingBudgetMB;
        QualitySettings.streamingMipmapsMaxLevelReduction = origStreamingMaxLevelReduction;
        hasSavedGlobalBaseline = false;
    }

    private bool ContainsLight(Light l)
    {
        for (int i = 0; i < savedLights.Count; i++)
            if (savedLights[i].light == l) return true;
        return false;
    }

    private bool ContainsTerrain(Terrain t)
    {
        for (int i = 0; i < savedTerrains.Count; i++)
            if (savedTerrains[i].terrain == t) return true;
        return false;
    }

    private bool ContainsWater(WaterSurface w)
    {
        for (int i = 0; i < savedWaters.Count; i++)
            if (savedWaters[i].water == w) return true;
        return false;
    }

    private bool ContainsFog(LocalVolumetricFog f)
    {
        for (int i = 0; i < savedLocalFogs.Count; i++)
            if (savedLocalFogs[i].fog == f) return true;
        return false;
    }
}
