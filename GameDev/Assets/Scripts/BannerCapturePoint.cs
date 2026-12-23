using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Game.Entity.Player;

/// <summary>
/// Điểm chiếm cờ (Banner Capture Point) trong World:
/// - Material vải banner (lambert2SG trên tất cả LOD) cập nhật theo quyền sở hữu:
///   Neutral (lambert2SG_BaseColor_Lightyellow), Red (lambert2SG_BaseColor_Red), Blue (lambert2SG_BaseColor_Blue).
/// - Vòng sáng trên mặt đất bán kính 5m + hào quang mờ bốc lên từ vòng theo màu, mặc định màu vàng (Neutral):
///   + Đội đông hơn: chuyển dần theo chiều kim đồng hồ sang màu đội đó.
///   + Hai đội bằng nhau: giữ nguyên tiến trình.
///   + Đang mang màu đội đối địch: chuyển ngược về vàng trước rồi mới chuyển sang màu đội mình.
///   + Chuyển hoàn toàn sang màu đội nào thì banner thuộc đội đó.
/// - Billboard hiển thị flag_yellow / flag_red / flag_blue phía trên banner,
///   luôn hướng về camera, xuyên vật cản, thu nhỏ dần và biến mất khi player đến gần <= 15m; hiển thị lại khi đi xa > 15m.
/// - Cộng 10 điểm mỗi 10 giây cho đội sở hữu. Đội nào 1000 điểm trước thắng trận.
/// </summary>
[DefaultExecutionOrder(250)] // Chạy LateUpdate sau ThirdPersonOrbitCamera (200) để billboard không bị trễ khung hình
public class BannerCapturePoint : MonoBehaviour
{
    public enum Team { Neutral = 0, Blue = 1, Red = 2 }

    private struct ClothMaterialSlot
    {
        public Renderer renderer;
        public int materialIndex;
    }

    private struct SharedClothMaterialKey : IEquatable<SharedClothMaterialKey>
    {
        public Material templateMat;
        public Texture2D texture;
        public Color32 fallbackTint;

        public bool Equals(SharedClothMaterialKey other)
        {
            return templateMat == other.templateMat
                && texture == other.texture
                && fallbackTint.r == other.fallbackTint.r
                && fallbackTint.g == other.fallbackTint.g
                && fallbackTint.b == other.fallbackTint.b
                && fallbackTint.a == other.fallbackTint.a;
        }

        public override bool Equals(object obj) => obj is SharedClothMaterialKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = templateMat != null ? templateMat.GetHashCode() : 0;
                hash = (hash * 397) ^ (texture != null ? texture.GetHashCode() : 0);
                hash = (hash * 397) ^ (fallbackTint.r | (fallbackTint.g << 8) | (fallbackTint.b << 16) | (fallbackTint.a << 24));
                return hash;
            }
        }
    }

    private static readonly Dictionary<SharedClothMaterialKey, Material> SharedClothMaterials = new Dictionary<SharedClothMaterialKey, Material>(4);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticClothMaterials()
    {
        SharedClothMaterials.Clear();
    }

    private const string ClothTextureDir = "Assets/My Collection/banner/Textures";
    private const string NeutralClothTexName = "lambert2SG_BaseColor_Lightyellow";
    private const string RedClothTexName = "lambert2SG_BaseColor_Red";
    private const string BlueClothTexName = "lambert2SG_BaseColor_Blue";
    private const string NeutralFlagTexName = "flag_yellow";
    private const string RedFlagTexName = "flag_red";
    private const string BlueFlagTexName = "flag_blue";

    private static readonly int BaseColorMapId = Shader.PropertyToID("_BaseColorMap");
    private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int FillColorId = Shader.PropertyToID("_FillColor");
    private static readonly int ProgressId = Shader.PropertyToID("_Progress");
    private static readonly int InnerRadiusId = Shader.PropertyToID("_InnerRadius");
    private static readonly int AuraInnerRadiusId = Shader.PropertyToID("_AuraInnerRadius");
    private static readonly int AuraAlphaId = Shader.PropertyToID("_AuraAlpha");
    private static readonly int AuraOpacityId = Shader.PropertyToID("_AuraOpacity");
    private static readonly int RiseSpeedId = Shader.PropertyToID("_RiseSpeed");

    // Màu vòng sáng trên mặt đất (HDR để phát sáng rõ trong HDRP)
    private static readonly Color ColorRingNeutral = new Color(1.35f, 1.02f, 0.12f, 0.94f);
    private static readonly Color ColorRingBlue    = new Color(0.15f, 0.65f, 1.65f, 0.98f);
    private static readonly Color ColorRingRed     = new Color(1.65f, 0.18f, 0.14f, 0.98f);

    [Header("Trạng thái Cờ")]
    public Team ownerTeam = Team.Neutral;
    [Min(0.1f)] public float captureRadius = 5.0f;
    [Min(0.1f)] public float captureTime = 6.0f; // Thời gian chuyển đầy một pha (vàng -> màu đội, hoặc màu địch -> vàng)
    [Range(0f, 1f)] public float captureProgress = 0f; // 0..1 độ phủ của màu đội hiện tại trên vòng sáng
    public Team capturingTeam = Team.Neutral; // Màu đội đang hiện trên vòng sáng (Neutral khi progress == 0)
    [Min(0.5f)] public float verticalCaptureTolerance = 3.5f;

    [Header("Tùy chỉnh Điểm số")]
    public int pointsPerTick = 10;
    public float tickInterval = 10.0f;
    private float nextTickTime;

    [Header("Renderers & Materials (Banner Cloth)")]
    public Renderer bannerClothRenderer;
    public Texture2D neutralClothTexture;
    public Texture2D redClothTexture;
    public Texture2D blueClothTexture;
    public Material neutralMat;
    public Material blueMat;
    public Material redMat;

    [Header("VFX Vòng tròn trên mặt đất & Hào quang bốc lên (Bán kính 5m)")]
    public GameObject ringObject;
    public Material ringMaterial;
    public GameObject auraObject;
    public Material auraMaterial;
    [SerializeField] private float ringGroundOffset = 0.06f;
    [SerializeField] private int ringAngularSegments = 80;
    [SerializeField] private int ringRadialSegments = 6;
    [SerializeField] private float auraHeight = 2.8f;
    [SerializeField] private int auraVerticalSegments = 4;
    [SerializeField] private float auraOpacity = 0.44f;
    [SerializeField] private float auraRiseSpeed = 0.85f;
    private MeshFilter ringMeshFilter;
    private Mesh runtimeRingMesh;
    private MeshFilter auraMeshFilter;
    private Mesh runtimeAuraMesh;
    private float groundCenterY;

    [Header("Billboard Lá cờ trên cao")]
    public GameObject overheadFlagObject;
    public Renderer overheadFlagRenderer;
    public Material flagIconMaterial;
    public Texture2D neutralFlagTexture;
    public Texture2D redFlagTexture;
    public Texture2D blueFlagTexture;
    public float iconHeight = 6.8f;
    public float billboardSize = 1.4f;
    public float billboardHideDistance = 15.0f;
    public float billboardScaleSpeed = 3.0f;
    private Mesh runtimeBillboardMesh;
    private Texture2D runtimeFallbackFlagTex;
    private float baseBillboardLocalHeight;

    // Tiến trình có dấu: -1 = 100% Đỏ, 0 = 100% Vàng (Neutral), +1 = 100% Xanh
    private float signedCaptureValue;
    private float billboardScaleFactor = 1f;
    private bool billboardInitialized;
    private bool billboardInitializedWithPlayer;
    private PlayerEntity cachedLocalPlayer;
    private Camera cachedActiveCamera;
    private bool ringVisualsApplied;
    private Team lastRingTeam;
    private float lastRingProgress = -1f;

    private readonly List<ClothMaterialSlot> clothSlots = new List<ClothMaterialSlot>();
    private readonly List<Material> ownedRuntimeMaterials = new List<Material>();
    private bool initialized;

    public float SignedCaptureValue => signedCaptureValue;
    public float BillboardScaleFactor => billboardScaleFactor;
    public bool IsBillboardVisible => overheadFlagRenderer != null && overheadFlagRenderer.enabled;
    public int ClothSlotCount => clothSlots.Count;

    public event Action<BannerCapturePoint, Team, Team> OwnershipChanged;

    private static readonly List<BannerCapturePoint> ActiveBanners = new List<BannerCapturePoint>(8);
    public static IReadOnlyList<BannerCapturePoint> AllActiveBanners
    {
        get
        {
            for (int i = ActiveBanners.Count - 1; i >= 0; i--)
            {
                if (ActiveBanners[i] == null)
                    ActiveBanners.RemoveAt(i);
            }
            return ActiveBanners;
        }
    }

    public static Team TeamFromId(int teamId)
    {
        if (teamId == 1) return Team.Blue;
        if (teamId == 2) return Team.Red;
        return Team.Neutral;
    }

    /// <summary>Trả về true nếu cờ chưa bị chiếm (Neutral) hoặc đang thuộc đội đối địch với teamId.</summary>
    public bool IsCapturableByTeam(int teamId)
    {
        Team team = TeamFromId(teamId);
        if (team == Team.Neutral) return false;
        return ownerTeam != team;
    }

    private static readonly RaycastHit[] GroundRaycastBuffer = new RaycastHit[16];
    private static readonly Collider[] GroundOverlapBuffer = new Collider[32];
    private float[] cachedOuterRingHeights;
    private int cachedOuterRingAngularSegments;
    private float cachedOuterRingRadius;

    private void OnEnable()
    {
        if (!ActiveBanners.Contains(this))
            ActiveBanners.Add(this);
    }

    private void OnDisable()
    {
        ActiveBanners.Remove(this);
    }

    private void Awake()
    {
        EnsureInitialized();
    }

    private void Start()
    {
        // Chỉ rebuild lại nếu mặt đất/terrain mới xuất hiện giữa Awake và Start (tránh lặp lại ~648 raycast/cờ khi vào World)
        float sampledCenterY = SampleLocalGroundY(transform.position.x, transform.position.z);
        if (runtimeRingMesh == null || runtimeAuraMesh == null || Mathf.Abs(sampledCenterY - groundCenterY) > 0.005f)
        {
            RebuildGroundRingMesh();
            RebuildRisingAuraMesh();
        }
    }

    public void EnsureInitialized()
    {
        if (initialized) return;
        initialized = true;

        ResolveRuntimeAssets();
        CollectClothMaterialSlots();
        CreateClothMaterialsIfNeeded();
        CreateCaptureRing();
        CreateOverheadFlag();

        signedCaptureValue = ownerTeam == Team.Blue ? 1f : (ownerTeam == Team.Red ? -1f : 0f);
        SyncProgressFieldsFromSignedValue();

        nextTickTime = Time.time + tickInterval;
        UpdateVisualsInstant();

        if (isActiveAndEnabled && !ActiveBanners.Contains(this))
            ActiveBanners.Add(this);
    }

    private void ResolveRuntimeAssets()
    {
        BannerRuntimeAssets manifest = BannerRuntimeAssets.Load();
        if (manifest != null)
        {
            if (neutralClothTexture == null) neutralClothTexture = manifest.neutralClothTexture;
            if (redClothTexture == null) redClothTexture = manifest.redClothTexture;
            if (blueClothTexture == null) blueClothTexture = manifest.blueClothTexture;
            if (neutralFlagTexture == null) neutralFlagTexture = manifest.neutralFlagTexture;
            if (redFlagTexture == null) redFlagTexture = manifest.redFlagTexture;
            if (blueFlagTexture == null) blueFlagTexture = manifest.blueFlagTexture;
        }

#if UNITY_EDITOR
        if (neutralClothTexture == null)
            neutralClothTexture = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>($"{ClothTextureDir}/{NeutralClothTexName}.png");
        if (redClothTexture == null)
            redClothTexture = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>($"{ClothTextureDir}/{RedClothTexName}.png");
        if (blueClothTexture == null)
            blueClothTexture = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>($"{ClothTextureDir}/{BlueClothTexName}.png");
        if (neutralFlagTexture == null)
            neutralFlagTexture = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>($"{ClothTextureDir}/{NeutralFlagTexName}.png");
        if (redFlagTexture == null)
            redFlagTexture = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>($"{ClothTextureDir}/{RedFlagTexName}.png");
        if (blueFlagTexture == null)
            blueFlagTexture = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>($"{ClothTextureDir}/{BlueFlagTexName}.png");
#endif
    }

    private void CollectClothMaterialSlots()
    {
        clothSlots.Clear();

        Renderer[] allRenderers = GetComponentsInChildren<Renderer>(true);
        Renderer firstBannerRenderer = null;

        foreach (Renderer r in allRenderers)
        {
            if (r == null) continue;
            if (ringObject != null && (r.gameObject == ringObject || r.transform.IsChildOf(ringObject.transform)))
                continue;
            if (auraObject != null && (r.gameObject == auraObject || r.transform.IsChildOf(auraObject.transform)))
                continue;
            if (overheadFlagObject != null && (r.gameObject == overheadFlagObject || r.transform.IsChildOf(overheadFlagObject.transform)))
                continue;

            if (firstBannerRenderer == null)
                firstBannerRenderer = r;

            Material[] sharedMats = r.sharedMaterials;
            for (int i = 0; i < sharedMats.Length; i++)
            {
                Material mat = sharedMats[i];
                if (mat != null && mat.name.IndexOf("lambert2SG", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    clothSlots.Add(new ClothMaterialSlot { renderer = r, materialIndex = i });
                    if (bannerClothRenderer == null)
                        bannerClothRenderer = r;
                }
            }
        }

        // Fallback nếu là object primitive (không có lambert2SG)
        if (clothSlots.Count == 0)
        {
            if (bannerClothRenderer == null)
                bannerClothRenderer = firstBannerRenderer;

            if (bannerClothRenderer != null)
            {
                clothSlots.Add(new ClothMaterialSlot { renderer = bannerClothRenderer, materialIndex = 0 });
            }
        }
    }

    private void CreateClothMaterialsIfNeeded()
    {
        Material templateMat = null;
        if (clothSlots.Count > 0)
        {
            ClothMaterialSlot firstSlot = clothSlots[0];
            if (firstSlot.renderer != null)
            {
                Material[] sharedMats = firstSlot.renderer.sharedMaterials;
                if (firstSlot.materialIndex >= 0 && firstSlot.materialIndex < sharedMats.Length)
                    templateMat = sharedMats[firstSlot.materialIndex];
            }
        }

        if (neutralMat == null)
        {
            neutralMat = CreateClothMaterialVariant(templateMat, "Banner_Neutral_Cloth", neutralClothTexture, new Color(0.95f, 0.88f, 0.55f, 1f));
        }
        else if (neutralClothTexture != null)
        {
            ApplyClothTexture(neutralMat, neutralClothTexture, Color.white);
        }

        if (blueMat == null)
        {
            blueMat = CreateClothMaterialVariant(templateMat, "Banner_Blue_Cloth", blueClothTexture, new Color(0.12f, 0.45f, 0.95f, 1f));
        }
        else if (blueClothTexture != null)
        {
            ApplyClothTexture(blueMat, blueClothTexture, Color.white);
        }

        if (redMat == null)
        {
            redMat = CreateClothMaterialVariant(templateMat, "Banner_Red_Cloth", redClothTexture, new Color(0.92f, 0.15f, 0.15f, 1f));
        }
        else if (redClothTexture != null)
        {
            ApplyClothTexture(redMat, redClothTexture, Color.white);
        }
    }

    private Material CreateClothMaterialVariant(Material templateMat, string matName, Texture2D texture, Color fallbackTint)
    {
        // Dùng chung 3 cloth Material tĩnh (Neutral / Blue / Red) giữa tất cả 6 banner thay vì clone 18 bản riêng lẻ.
        Color32 tintKey = texture != null ? (Color32)Color.white : (Color32)fallbackTint;
        var cacheKey = new SharedClothMaterialKey
        {
            templateMat = templateMat,
            texture = texture,
            fallbackTint = tintKey
        };

        if (SharedClothMaterials.TryGetValue(cacheKey, out Material shared) && shared != null)
            return shared;

        Material mat;
        if (templateMat != null)
        {
            // Clone trực tiếp từ lambert2SG để giữ nguyên HDRP AlphaCutout, DoubleSided và MaskMap
            mat = new Material(templateMat);
        }
        else
        {
            Shader litShader = Shader.Find("HDRP/Lit");
            if (litShader == null) litShader = Shader.Find("Universal Render Pipeline/Lit");
            if (litShader == null) litShader = Shader.Find("Standard");
            mat = new Material(litShader);
        }

        mat.name = matName;
        mat.hideFlags = HideFlags.HideAndDontSave;
        ApplyClothTexture(mat, texture, texture != null ? Color.white : fallbackTint);
        SharedClothMaterials[cacheKey] = mat;
        return mat;
    }

    private static void ApplyClothTexture(Material mat, Texture2D texture, Color tint)
    {
        if (mat == null) return;

        if (texture != null)
        {
            if (mat.HasProperty(BaseColorMapId)) mat.SetTexture(BaseColorMapId, texture);
            if (mat.HasProperty(MainTexId)) mat.SetTexture(MainTexId, texture);
        }

        if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, tint);
        if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, tint);
    }

    private void CreateCaptureRing()
    {
        if (ringObject == null)
        {
            ringObject = new GameObject("CaptureRing_VFX");
            ringObject.transform.SetParent(transform, false);
            ringObject.transform.localPosition = Vector3.zero;
            ringObject.transform.rotation = Quaternion.identity;

            ringMeshFilter = ringObject.AddComponent<MeshFilter>();
            MeshRenderer mr = ringObject.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;

            RebuildGroundRingMesh();

            Shader ringShader = ResolveCaptureRingShader();
            ringMaterial = new Material(ringShader) { name = "BannerCaptureRing_Mat" };
            ownedRuntimeMaterials.Add(ringMaterial);

            if (ringMaterial.HasProperty(InnerRadiusId)) ringMaterial.SetFloat(InnerRadiusId, 0.92f);
            if (ringMaterial.HasProperty(AuraInnerRadiusId)) ringMaterial.SetFloat(AuraInnerRadiusId, 0.78f);
            if (ringMaterial.HasProperty(AuraAlphaId)) ringMaterial.SetFloat(AuraAlphaId, 0.24f);
            if (ringMaterial.HasProperty(ProgressId)) ringMaterial.SetFloat(ProgressId, 0f);
            if (ringMaterial.HasProperty(BaseColorId)) ringMaterial.SetColor(BaseColorId, ColorRingNeutral);
            if (ringMaterial.HasProperty(FillColorId)) ringMaterial.SetColor(FillColorId, ColorRingNeutral);
            if (ringMaterial.HasProperty(ColorId)) ringMaterial.SetColor(ColorId, ColorRingNeutral);

            mr.sharedMaterial = ringMaterial;
        }
        else
        {
            ringMeshFilter = ringObject.GetComponent<MeshFilter>();
            groundCenterY = SampleLocalGroundY(transform.position.x, transform.position.z);
        }

        CreateRisingAura();
    }

    private void CreateRisingAura()
    {
        if (auraObject != null)
        {
            auraMeshFilter = auraObject.GetComponent<MeshFilter>();
            return;
        }

        auraObject = new GameObject("CaptureRingAura_VFX");
        auraObject.transform.SetParent(transform, false);
        auraObject.transform.localPosition = Vector3.zero;
        auraObject.transform.rotation = Quaternion.identity;

        auraMeshFilter = auraObject.AddComponent<MeshFilter>();
        MeshRenderer mr = auraObject.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = LightProbeUsage.Off;
        mr.reflectionProbeUsage = ReflectionProbeUsage.Off;

        RebuildRisingAuraMesh();

        Shader auraShader = ResolveCaptureAuraShader();
        auraMaterial = new Material(auraShader) { name = "BannerCaptureAura_Mat" };
        ownedRuntimeMaterials.Add(auraMaterial);

        if (auraMaterial.HasProperty(ProgressId)) auraMaterial.SetFloat(ProgressId, 0f);
        if (auraMaterial.HasProperty(BaseColorId)) auraMaterial.SetColor(BaseColorId, ColorRingNeutral);
        if (auraMaterial.HasProperty(FillColorId)) auraMaterial.SetColor(FillColorId, ColorRingNeutral);
        if (auraMaterial.HasProperty(AuraOpacityId)) auraMaterial.SetFloat(AuraOpacityId, auraOpacity);
        if (auraMaterial.HasProperty(RiseSpeedId)) auraMaterial.SetFloat(RiseSpeedId, auraRiseSpeed);
        if (auraMaterial.HasProperty(ColorId)) auraMaterial.SetColor(ColorId, ColorRingNeutral);

        mr.sharedMaterial = auraMaterial;
    }

    private static Shader ResolveCaptureRingShader()
    {
        BannerRuntimeAssets manifest = BannerRuntimeAssets.Load();
        Shader s = manifest != null ? manifest.captureRingShader : null;
        if (s == null) s = Shader.Find("Custom/BannerCaptureRing");
#if UNITY_EDITOR
        if (s == null) s = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/BannerCaptureRing.shader");
#endif
        if (s == null) s = Shader.Find("Custom/XRayOverlay");
        if (s == null) s = Shader.Find("Sprites/Default");
        if (s == null) s = Shader.Find("Unlit/Transparent");
        return s;
    }

    private static Shader ResolveCaptureAuraShader()
    {
        BannerRuntimeAssets manifest = BannerRuntimeAssets.Load();
        Shader s = manifest != null ? manifest.captureAuraShader : null;
        if (s == null) s = Shader.Find("Custom/BannerCaptureAura");
#if UNITY_EDITOR
        if (s == null) s = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/BannerCaptureAura.shader");
#endif
        if (s == null) s = Shader.Find("Sprites/Default");
        if (s == null) s = Shader.Find("Unlit/Transparent");
        return s;
    }

    private static Shader ResolveBillboardShader()
    {
        BannerRuntimeAssets manifest = BannerRuntimeAssets.Load();
        Shader s = manifest != null ? manifest.billboardShader : null;
        if (s == null) s = Shader.Find("Custom/XRayBillboardIcon");
#if UNITY_EDITOR
        if (s == null) s = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/XRayBillboardIcon.shader");
#endif
        if (s == null) s = Shader.Find("Sprites/Default");
        if (s == null) s = Shader.Find("Unlit/Transparent");
        return s;
    }

    /// <summary>
    /// Tạo/cập nhật lưới vòng sáng ôm sát mặt đất xung quanh banner với đúng bán kính captureRadius (2m).
    /// </summary>
    public void RebuildGroundRingMesh()
    {
        if (ringObject == null || ringMeshFilter == null)
            return;

        // Giữ vòng sáng theo trục thế giới để chiều kim đồng hồ luôn đồng nhất (bắt đầu từ hướng Bắc +Z)
        ringObject.transform.localPosition = Vector3.zero;
        ringObject.transform.rotation = Quaternion.identity;

        Vector3 center = transform.position;
        Terrain fastTerrain = ResolveTerrainOnlyFastPath(center, Mathf.Max(0.1f, captureRadius) + 0.75f);
        groundCenterY = SampleGroundFastOrRaycast(center.x, center.z, fastTerrain);

        int angSegs = Mathf.Max(16, ringAngularSegments);
        int radSegs = Mathf.Max(2, ringRadialSegments);
        float outerR = Mathf.Max(0.1f, captureRadius);
        float innerR = outerR * 0.74f; // Phủ toàn bộ vùng aura trong + viền vòng sáng 5m

        int ringVertCount = angSegs + 1;
        int vertCount = (radSegs + 1) * ringVertCount;
        var vertices = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        var triangles = new int[radSegs * angSegs * 6];

        if (cachedOuterRingHeights == null || cachedOuterRingHeights.Length != ringVertCount)
            cachedOuterRingHeights = new float[ringVertCount];
        cachedOuterRingAngularSegments = angSegs;
        cachedOuterRingRadius = outerR;
        int auraTargetRing = Mathf.Clamp(Mathf.RoundToInt(((outerR * 0.96f) - innerR) / Mathf.Max(0.001f, outerR - innerR) * radSegs), 0, radSegs);

        Transform ringTransform = ringObject.transform;
        for (int r = 0; r <= radSegs; r++)
        {
            float rT = (float)r / radSegs;
            float radius = Mathf.Lerp(innerR, outerR, rT);
            bool cacheForAura = (r == auraTargetRing);

            float firstWorldY = 0f;
            for (int a = 0; a <= angSegs; a++)
            {
                float aT = (float)a / angSegs;
                float rad = aT * Mathf.PI * 2f;
                float dx = Mathf.Sin(rad) * radius;
                float dz = Mathf.Cos(rad) * radius;

                float worldX = center.x + dx;
                float worldZ = center.z + dz;
                float worldY;
                if (a == angSegs)
                {
                    worldY = firstWorldY;
                }
                else
                {
                    worldY = SampleGroundFastOrRaycast(worldX, worldZ, fastTerrain) + ringGroundOffset;
                    if (a == 0) firstWorldY = worldY;
                }

                if (cacheForAura)
                    cachedOuterRingHeights[a] = worldY;

                int idx = r * ringVertCount + a;
                vertices[idx] = ringTransform.InverseTransformPoint(new Vector3(worldX, worldY, worldZ));
                uvs[idx] = new Vector2(0.5f + dx / (2f * outerR), 0.5f + dz / (2f * outerR));
            }
        }

        int t = 0;
        for (int r = 0; r < radSegs; r++)
        {
            for (int a = 0; a < angSegs; a++)
            {
                int i0 = r * ringVertCount + a;
                int i1 = i0 + 1;
                int i2 = (r + 1) * ringVertCount + a;
                int i3 = i2 + 1;

                triangles[t++] = i0;
                triangles[t++] = i2;
                triangles[t++] = i1;
                triangles[t++] = i1;
                triangles[t++] = i2;
                triangles[t++] = i3;
            }
        }

        if (runtimeRingMesh == null)
        {
            runtimeRingMesh = new Mesh { name = "BannerCaptureRingMesh" };
        }
        else
        {
            runtimeRingMesh.Clear();
        }

        runtimeRingMesh.vertices = vertices;
        runtimeRingMesh.uv = uvs;
        runtimeRingMesh.triangles = triangles;
        runtimeRingMesh.RecalculateNormals();
        runtimeRingMesh.RecalculateBounds();
        ringMeshFilter.sharedMesh = runtimeRingMesh;
    }

    /// <summary>
    /// Tạo/cập nhật lưới hào quang mờ hình trụ đứng ôm sát viền vòng sáng trên mặt đất và bốc dần lên trên.
    /// </summary>
    public void RebuildRisingAuraMesh()
    {
        if (auraObject == null || auraMeshFilter == null)
            return;

        auraObject.transform.localPosition = Vector3.zero;
        auraObject.transform.rotation = Quaternion.identity;

        Vector3 center = transform.position;
        int angSegs = Mathf.Max(16, ringAngularSegments);
        int vSegs = Mathf.Max(1, auraVerticalSegments);
        float radius = Mathf.Max(0.1f, captureRadius * 0.96f); // Đúng tâm dải vòng sáng
        float height = Mathf.Max(0.2f, auraHeight);

        int ringVertCount = angSegs + 1;
        int vertCount = (vSegs + 1) * ringVertCount;
        var vertices = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        var triangles = new int[vSegs * angSegs * 6];

        // Lấy mẫu độ cao mặt đất theo từng góc chu vi (tái sử dụng cache từ RebuildGroundRingMesh để tránh 80 raycast dư thừa)
        var baseHeights = new float[ringVertCount];
        var dirX = new float[ringVertCount];
        var dirZ = new float[ringVertCount];
        bool canReuseRingHeights = cachedOuterRingHeights != null
            && cachedOuterRingAngularSegments == angSegs
            && cachedOuterRingHeights.Length == ringVertCount
            && Mathf.Approximately(cachedOuterRingRadius, Mathf.Max(0.1f, captureRadius));
        Terrain fastTerrain = canReuseRingHeights ? null : ResolveTerrainOnlyFastPath(center, radius + 0.75f);

        for (int a = 0; a <= angSegs; a++)
        {
            float aT = (float)a / angSegs;
            float rad = aT * Mathf.PI * 2f;
            float dx = Mathf.Sin(rad) * radius;
            float dz = Mathf.Cos(rad) * radius;
            dirX[a] = dx;
            dirZ[a] = dz;
            if (canReuseRingHeights)
            {
                baseHeights[a] = cachedOuterRingHeights[a];
            }
            else
            {
                baseHeights[a] = (a == angSegs)
                    ? baseHeights[0]
                    : SampleGroundFastOrRaycast(center.x + dx, center.z + dz, fastTerrain) + ringGroundOffset;
            }
        }

        Transform auraTransform = auraObject.transform;
        for (int vIdx = 0; vIdx <= vSegs; vIdx++)
        {
            float vT = (float)vIdx / vSegs;
            float yOffset = vT * height;

            for (int a = 0; a <= angSegs; a++)
            {
                float aT = (float)a / angSegs;
                float worldX = center.x + dirX[a];
                float worldZ = center.z + dirZ[a];
                float worldY = baseHeights[a] + yOffset;

                int idx = vIdx * ringVertCount + a;
                vertices[idx] = auraTransform.InverseTransformPoint(new Vector3(worldX, worldY, worldZ));
                uvs[idx] = new Vector2(aT, vT);
            }
        }

        int t = 0;
        for (int vIdx = 0; vIdx < vSegs; vIdx++)
        {
            for (int a = 0; a < angSegs; a++)
            {
                int i0 = vIdx * ringVertCount + a;
                int i1 = i0 + 1;
                int i2 = (vIdx + 1) * ringVertCount + a;
                int i3 = i2 + 1;

                triangles[t++] = i0;
                triangles[t++] = i2;
                triangles[t++] = i1;
                triangles[t++] = i1;
                triangles[t++] = i2;
                triangles[t++] = i3;
            }
        }

        if (runtimeAuraMesh == null)
        {
            runtimeAuraMesh = new Mesh { name = "BannerCaptureAuraMesh" };
        }
        else
        {
            runtimeAuraMesh.Clear();
        }

        runtimeAuraMesh.vertices = vertices;
        runtimeAuraMesh.uv = uvs;
        runtimeAuraMesh.triangles = triangles;
        runtimeAuraMesh.RecalculateNormals();
        runtimeAuraMesh.RecalculateBounds();
        auraMeshFilter.sharedMesh = runtimeAuraMesh;
    }

    /// <summary>
    /// Kiểm tra nhanh bằng 1 OverlapSphere: nếu quanh banner không có collider vật cản nào khác ngoài Terrain
    /// thì có thể lấy độ cao trực tiếp qua Terrain.SampleHeight (nhanh hơn ~100 lần so với 560 PhysX raycast).
    /// </summary>
    private Terrain ResolveTerrainOnlyFastPath(Vector3 center, float radius)
    {
        Terrain terrain = Terrain.activeTerrain;
        if (terrain == null || !terrain.isActiveAndEnabled)
            return null;

        // Xác nhận center nằm trong phạm vi Terrain
        Vector3 tPos = terrain.transform.position;
        Vector3 tSize = terrain.terrainData != null ? terrain.terrainData.size : Vector3.zero;
        if (center.x - radius < tPos.x || center.x + radius > tPos.x + tSize.x
            || center.z - radius < tPos.z || center.z + radius > tPos.z + tSize.z)
        {
            return null;
        }

        int overlapCount = Physics.OverlapSphereNonAlloc(center, radius, GroundOverlapBuffer, ~0, QueryTriggerInteraction.Ignore);
        if (overlapCount >= GroundOverlapBuffer.Length)
            return null;

        for (int i = 0; i < overlapCount; i++)
        {
            Collider col = GroundOverlapBuffer[i];
            if (col == null || col is TerrainCollider) continue;
            if (col.transform == transform || col.transform.IsChildOf(transform)) continue;
            if (col.GetComponentInParent<WaterSurface>() != null) continue;
            // Có vật cản không phải Terrain trong bán kính vòng sáng -> dùng Raycast chuẩn để ôm đúng bề mặt.
            return null;
        }

        float sampledCenter = terrain.SampleHeight(new Vector3(center.x, 0f, center.z)) + tPos.y;
        return Mathf.Abs(sampledCenter - center.y) <= 3.5f ? terrain : null;
    }

    private float SampleGroundFastOrRaycast(float worldX, float worldZ, Terrain fastTerrain)
    {
        if (fastTerrain != null)
            return fastTerrain.SampleHeight(new Vector3(worldX, 0f, worldZ)) + fastTerrain.transform.position.y;
        return SampleLocalGroundY(worldX, worldZ);
    }

    private float SampleLocalGroundY(float worldX, float worldZ)
    {
        float refY = transform.position.y;
        Vector3 rayOrigin = new Vector3(worldX, refY + 3.0f, worldZ);
        int hitCount = Physics.RaycastNonAlloc(rayOrigin, Vector3.down, GroundRaycastBuffer, 6.5f, ~0, QueryTriggerInteraction.Ignore);

        bool foundTerrain = false;
        float bestTerrainDist = float.MaxValue;
        float terrainY = refY;

        bool foundWalkable = false;
        float bestWalkableDist = float.MaxValue;
        float walkableY = refY;

        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = GroundRaycastBuffer[i];
            if (hit.collider == null) continue;
            if (hit.normal.y < 0.45f) continue;

            if (hit.collider is TerrainCollider)
            {
                if (hit.distance < bestTerrainDist)
                {
                    bestTerrainDist = hit.distance;
                    terrainY = hit.point.y;
                    foundTerrain = true;
                }
                continue;
            }

            if (hit.transform == transform || hit.transform.IsChildOf(transform)) continue;
            if (hit.collider.GetComponentInParent<WaterSurface>() != null) continue;

            if (hit.distance < bestWalkableDist)
            {
                bestWalkableDist = hit.distance;
                walkableY = hit.point.y;
                foundWalkable = true;
            }
        }

        if (foundTerrain) return terrainY;
        if (foundWalkable) return walkableY;

        Terrain terrain = Terrain.activeTerrain;
        if (terrain != null)
        {
            float sampled = terrain.SampleHeight(new Vector3(worldX, 0f, worldZ)) + terrain.transform.position.y;
            if (Mathf.Abs(sampled - refY) <= 3.5f)
                return sampled;
        }

        return refY;
    }

    private void CreateOverheadFlag()
    {
        if (overheadFlagObject != null)
        {
            if (overheadFlagRenderer == null)
                overheadFlagRenderer = overheadFlagObject.GetComponent<Renderer>();
            return;
        }

        overheadFlagObject = new GameObject("OverheadFlag_Icon");
        overheadFlagObject.transform.SetParent(transform, false);
        baseBillboardLocalHeight = ComputeBillboardLocalHeight();
        overheadFlagObject.transform.localPosition = new Vector3(0f, baseBillboardLocalHeight, 0f);
        overheadFlagObject.transform.localScale = Vector3.one;

        MeshFilter mf = overheadFlagObject.AddComponent<MeshFilter>();
        overheadFlagRenderer = overheadFlagObject.AddComponent<MeshRenderer>();
        overheadFlagRenderer.shadowCastingMode = ShadowCastingMode.Off;
        overheadFlagRenderer.receiveShadows = false;
        overheadFlagRenderer.lightProbeUsage = LightProbeUsage.Off;
        overheadFlagRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

        runtimeBillboardMesh = CreateVerticalQuadMesh(billboardSize, billboardSize);
        mf.sharedMesh = runtimeBillboardMesh;

        Shader billboardShader = ResolveBillboardShader();
        flagIconMaterial = new Material(billboardShader) { name = "BannerBillboardFlag_Mat" };
        ownedRuntimeMaterials.Add(flagIconMaterial);

        // Giữ màu trắng thuần để giữ nguyên màu gốc của flag_red / flag_blue / flag_yellow
        if (flagIconMaterial.HasProperty(ColorId))
            flagIconMaterial.SetColor(ColorId, Color.white);
        else
            flagIconMaterial.color = Color.white;

        overheadFlagRenderer.sharedMaterial = flagIconMaterial;
    }

    private float ComputeBillboardLocalHeight()
    {
        float maxTopLocalY = -1f;
        foreach (ClothMaterialSlot slot in clothSlots)
        {
            if (slot.renderer == null) continue;
            Bounds b = slot.renderer.bounds;
            if (b.size.sqrMagnitude > 0.001f)
            {
                float topLocal = b.max.y - transform.position.y;
                if (topLocal > maxTopLocalY)
                    maxTopLocalY = topLocal;
            }
        }

        if (maxTopLocalY > 0.5f)
            return Mathf.Max(iconHeight, maxTopLocalY + 1.0f);

        return iconHeight;
    }

    private static Mesh CreateVerticalQuadMesh(float width, float height)
    {
        var m = new Mesh { name = "BannerBillboardQuad" };
        float hw = width * 0.5f;
        float hh = height * 0.5f;
        m.vertices = new[]
        {
            new Vector3(-hw, -hh, 0f),
            new Vector3( hw, -hh, 0f),
            new Vector3(-hw,  hh, 0f),
            new Vector3( hw,  hh, 0f)
        };
        m.uv = new[]
        {
            new Vector2(0f, 0f),
            new Vector2(1f, 0f),
            new Vector2(0f, 1f),
            new Vector2(1f, 1f)
        };
        m.triangles = new[] { 0, 2, 1, 2, 3, 1 };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    private Texture2D GetFallbackFlagTexture()
    {
        if (runtimeFallbackFlagTex != null) return runtimeFallbackFlagTex;

        const int w = 64;
        const int h = 64;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            name = "FallbackFlagTex",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                bool pole = x >= 8 && x <= 13 && y >= 6 && y <= 58;
                bool flag = x >= 14 && x <= 54 && y >= 34 && y <= 56 && (x - 14) <= (56 - y) * 2 + 36;
                if (pole) tex.SetPixel(x, y, new Color(0.9f, 0.9f, 0.9f, 1f));
                else if (flag) tex.SetPixel(x, y, Color.white);
                else tex.SetPixel(x, y, Color.clear);
            }
        }
        tex.Apply();
        runtimeFallbackFlagTex = tex;
        return tex;
    }

    private void Update()
    {
        if (MatchManager.IsMatchLoading) return;
        // Trong trận P2P online, Host là bên tính toán tiến trình chiếm cờ và đồng bộ xuống Client qua P2P.
        if (Game.Networking.P2PNetworkManager.Instance != null
            && Game.Networking.P2PNetworkManager.Instance.IsOnlineMatchActive
            && !Game.Networking.P2PNetworkManager.Instance.IsHost)
        {
            return;
        }
        HandleCaptureProgress();
        HandleScoring();
    }

    /// <summary>Áp dụng trạng thái cờ nhận từ Host qua P2P UDP trên máy Client.</summary>
    public void ApplyNetworkState(Team syncedOwner, float syncedSignedValue)
    {
        EnsureInitialized();
        signedCaptureValue = Mathf.Clamp(syncedSignedValue, -1f, 1f);
        if (ownerTeam != syncedOwner)
        {
            Team prev = ownerTeam;
            ownerTeam = syncedOwner;
            UpdateOwnershipVisuals();
            OwnershipChanged?.Invoke(this, prev, ownerTeam);
        }
        SyncProgressFieldsFromSignedValue();
        UpdateRingVisuals();
    }

    private void LateUpdate()
    {
        if (MatchManager.IsMatchLoading) return;
        HandleOverheadBillboard();
    }

    public Vector3 GetGroundCenterPosition()
    {
        Vector3 pos = transform.position;
        return new Vector3(pos.x, groundCenterY, pos.z);
    }

    private void HandleCaptureProgress()
    {
        CountPlayersInZone(out int blueCount, out int redCount);
        StepCapture(blueCount, redCount, Time.deltaTime);
    }

    public void CountPlayersInZone(out int blueCount, out int redCount)
    {
        blueCount = 0;
        redCount = 0;

        Vector3 center = transform.position;
        float radiusSqr = captureRadius * captureRadius;
        IReadOnlyList<PlayerEntity> entities = PlayerEntity.AllActiveEntities;

        for (int i = 0; i < entities.Count; i++)
        {
            PlayerEntity p = entities[i];
            if (p == null || !p.isActiveAndEnabled || !p.gameObject.activeInHierarchy || !p.IsAlive)
                continue;

            Vector3 playerPos = p.transform.position;
            float dx = playerPos.x - center.x;
            float dz = playerPos.z - center.z;
            if (dx * dx + dz * dz > radiusSqr)
                continue;

            if (Mathf.Abs(playerPos.y - groundCenterY) > verticalCaptureTolerance)
                continue;

            if (p.TeamId == 1) blueCount++;
            else if (p.TeamId == 2) redCount++;
        }
    }

    /// <summary>
    /// Cập nhật trạng thái chiếm cờ theo số lượng player 2 đội trong bán kính 2m.
    /// Có thể gọi trực tiếp trong EditMode/PlayMode unit tests.
    /// </summary>
    public void StepCapture(int blueCount, int redCount, float deltaTime)
    {
        EnsureInitialized();

        if (deltaTime > 0f && blueCount != redCount)
        {
            float direction = blueCount > redCount ? 1f : -1f;
            float step = deltaTime / Mathf.Max(0.01f, captureTime);
            signedCaptureValue = Mathf.Clamp(signedCaptureValue + direction * step, -1f, 1f);

            // Nếu đang mang màu đội đối địch và đã chuyển ngược về vàng hoàn toàn (vượt qua 0) -> mất quyền sở hữu về Neutral trước
            if (ownerTeam == Team.Red && signedCaptureValue >= 0f)
            {
                ApplyOwnershipChange(Team.Neutral);
            }
            else if (ownerTeam == Team.Blue && signedCaptureValue <= 0f)
            {
                ApplyOwnershipChange(Team.Neutral);
            }

            // Khi vòng sáng chuyển hoàn toàn sang màu đội nào -> banner thuộc đội đó
            if (signedCaptureValue >= 1f - 1e-5f)
            {
                signedCaptureValue = 1f;
                if (ownerTeam != Team.Blue)
                {
                    ApplyOwnershipChange(Team.Blue);
                }
            }
            else if (signedCaptureValue <= -1f + 1e-5f)
            {
                signedCaptureValue = -1f;
                if (ownerTeam != Team.Red)
                {
                    ApplyOwnershipChange(Team.Red);
                }
            }
        }
        // Hai đội bằng số lượng (blueCount == redCount): giữ nguyên tiến trình capture

        SyncProgressFieldsFromSignedValue();
        UpdateRingVisuals();
    }

    /// <summary>Đặt trực tiếp quyền sở hữu và đồng bộ tức thời giữa VFX, material và billboard.</summary>
    public void SetOwnershipImmediate(Team newOwner)
    {
        EnsureInitialized();

        Team previous = ownerTeam;
        ownerTeam = newOwner;
        signedCaptureValue = newOwner == Team.Blue ? 1f : (newOwner == Team.Red ? -1f : 0f);
        SyncProgressFieldsFromSignedValue();
        nextTickTime = Time.time + tickInterval;
        UpdateVisualsInstant();

        if (previous != newOwner)
        {
            OwnershipChanged?.Invoke(this, previous, newOwner);
        }
    }

    /// <summary>Reset banner về trạng thái Neutral mặc định (dùng khi bắt đầu lại trận).</summary>
    public void ResetBanner()
    {
        SetOwnershipImmediate(Team.Neutral);
    }

    private void ApplyOwnershipChange(Team newOwner)
    {
        Team previous = ownerTeam;
        if (previous == newOwner) return;

        ownerTeam = newOwner;
        nextTickTime = Time.time + tickInterval;
        UpdateOwnershipVisuals();

        if (newOwner == Team.Neutral)
        {
            Debug.Log($"[Banner] Cờ tại {transform.position} đã trở về trạng thái Trung lập (Neutral)!");
        }
        else
        {
            Debug.Log($"[Banner] Cờ tại {transform.position} đã thuộc về: {(newOwner == Team.Blue ? "Đội Xanh" : "Đội Đỏ")}!");
        }

        OwnershipChanged?.Invoke(this, previous, newOwner);
    }

    private void SyncProgressFieldsFromSignedValue()
    {
        if (Mathf.Abs(signedCaptureValue) <= 1e-5f)
        {
            signedCaptureValue = 0f;
            capturingTeam = Team.Neutral;
            captureProgress = 0f;
        }
        else if (signedCaptureValue > 0f)
        {
            capturingTeam = Team.Blue;
            captureProgress = Mathf.Clamp01(signedCaptureValue);
        }
        else
        {
            capturingTeam = Team.Red;
            captureProgress = Mathf.Clamp01(-signedCaptureValue);
        }
    }

    private void HandleScoring()
    {
        if (ownerTeam == Team.Neutral) return;

        if (Time.time >= nextTickTime)
        {
            nextTickTime = Time.time + tickInterval;

            if (MatchManager.Instance != null)
            {
                MatchManager.Instance.AddScore(ownerTeam, pointsPerTick);
            }
        }
    }

    private void HandleOverheadBillboard()
    {
        if (overheadFlagObject == null) return;

        Camera cam = ResolveActiveCamera();
        PlayerEntity localPlayer = ResolveLocalPlayer();

        bool hasPlayer = localPlayer != null;
        Vector3 referencePos;
        if (hasPlayer)
        {
            referencePos = localPlayer.transform.position;
        }
        else if (cam != null)
        {
            referencePos = cam.transform.position;
        }
        else
        {
            return;
        }

        bool snapInstant = !billboardInitialized || (hasPlayer && !billboardInitializedWithPlayer);
        UpdateBillboardVisual(referencePos, cam, Time.deltaTime, snapInstant);
        billboardInitialized = true;
        if (hasPlayer)
            billboardInitializedWithPlayer = true;
    }

    /// <summary>
    /// Xoay billboard hướng về camera; khi player đến gần (<= 15m) billboard thu nhỏ dần và biến mất,
    /// khi đi xa hơn 15m hiển thị lại và tự bù tỉ lệ theo khoảng cách để luôn rõ từ xa.
    /// </summary>
    public void UpdateBillboardVisual(Vector3 playerPosition, Camera activeCamera, float deltaTime, bool instant = false)
    {
        EnsureInitialized();
        if (overheadFlagObject == null) return;

        // Luôn hướng trực diện về camera từ mọi góc nhìn (kể cả nhìn từ trên cao xuống)
        if (activeCamera != null)
        {
            overheadFlagObject.transform.rotation = activeCamera.transform.rotation;
        }

        float dist = Vector3.Distance(playerPosition, GetGroundCenterPosition());
        // Trong bán kính <= 15m: thu nhỏ dần và ẩn đi; xa hơn 15m: hiển thị lại
        float targetFactor = dist > billboardHideDistance ? 1f : 0f;

        if (instant || deltaTime <= 0f)
        {
            billboardScaleFactor = targetFactor;
        }
        else
        {
            billboardScaleFactor = Mathf.MoveTowards(billboardScaleFactor, targetFactor, deltaTime * Mathf.Max(0.1f, billboardScaleSpeed));
        }

        float eased = billboardScaleFactor * billboardScaleFactor * (3f - 2f * billboardScaleFactor);
        bool shouldRender = eased > 0.001f;

        if (!shouldRender)
        {
            if (overheadFlagRenderer != null && overheadFlagRenderer.enabled)
                overheadFlagRenderer.enabled = false;
            if (overheadFlagObject.transform.localScale != Vector3.zero)
                overheadFlagObject.transform.localScale = Vector3.zero;
            return;
        }

        if (baseBillboardLocalHeight <= 0.01f)
            baseBillboardLocalHeight = ComputeBillboardLocalHeight();

        // Bù tỉ lệ nhẹ theo khoảng cách camera khi ở xa để icon luôn dễ quan sát xuyên bản đồ
        Vector3 anchorWorldPos = transform.TransformPoint(new Vector3(0f, baseBillboardLocalHeight, 0f));
        float camDist = activeCamera != null
            ? Vector3.Distance(activeCamera.transform.position, anchorWorldPos)
            : dist;
        float distScale = Mathf.Clamp(camDist * 0.045f, 1.0f, 14.0f);

        overheadFlagObject.transform.localPosition = new Vector3(0f, baseBillboardLocalHeight + (distScale - 1f) * billboardSize * 0.35f, 0f);
        overheadFlagObject.transform.localScale = Vector3.one * (distScale * eased);

        if (overheadFlagRenderer != null && !overheadFlagRenderer.enabled)
        {
            overheadFlagRenderer.enabled = true;
        }
    }

    private Camera ResolveActiveCamera()
    {
        if (cachedActiveCamera != null && cachedActiveCamera.isActiveAndEnabled)
            return cachedActiveCamera;

        Camera cam = Camera.main;
        if (cam != null && cam.isActiveAndEnabled)
        {
            cachedActiveCamera = cam;
            return cam;
        }

        if (Camera.allCamerasCount > 0)
        {
            Camera[] cams = Camera.allCameras;
            for (int i = 0; i < cams.Length; i++)
            {
                if (cams[i] != null && cams[i].isActiveAndEnabled)
                {
                    cachedActiveCamera = cams[i];
                    return cams[i];
                }
            }
        }
        cachedActiveCamera = null;
        return null;
    }

    private PlayerEntity ResolveLocalPlayer()
    {
        if (cachedLocalPlayer != null && cachedLocalPlayer.IsLocalPlayer &&
            cachedLocalPlayer.isActiveAndEnabled && cachedLocalPlayer.gameObject.activeInHierarchy)
        {
            return cachedLocalPlayer;
        }

        cachedLocalPlayer = null;
        IReadOnlyList<PlayerEntity> entities = PlayerEntity.AllActiveEntities;
        for (int i = 0; i < entities.Count; i++)
        {
            PlayerEntity e = entities[i];
            if (e != null && e.IsLocalPlayer && e.isActiveAndEnabled && e.gameObject.activeInHierarchy)
            {
                cachedLocalPlayer = e;
                return cachedLocalPlayer;
            }
        }

        return null;
    }

    private void UpdateRingVisuals(bool force = false)
    {
        if (!force && ringVisualsApplied && lastRingTeam == capturingTeam && Mathf.Approximately(lastRingProgress, captureProgress))
            return;

        ringVisualsApplied = true;
        lastRingTeam = capturingTeam;
        lastRingProgress = captureProgress;

        Color fillColor = ColorRingNeutral;
        if (capturingTeam == Team.Blue) fillColor = ColorRingBlue;
        else if (capturingTeam == Team.Red) fillColor = ColorRingRed;

        ApplyRingProgressToMaterial(ringMaterial, fillColor);
        ApplyRingProgressToMaterial(auraMaterial, fillColor);
    }

    private void ApplyRingProgressToMaterial(Material mat, Color fillColor)
    {
        if (mat == null) return;

        if (mat.HasProperty(BaseColorId))
            mat.SetColor(BaseColorId, ColorRingNeutral);
        if (mat.HasProperty(FillColorId))
            mat.SetColor(FillColorId, fillColor);
        if (mat.HasProperty(ProgressId))
            mat.SetFloat(ProgressId, captureProgress);

        // Fallback cho shader cũ chỉ có _Color
        if (!mat.HasProperty(FillColorId) && mat.HasProperty(ColorId))
        {
            mat.SetColor(ColorId, captureProgress > 0f ? fillColor : ColorRingNeutral);
        }
    }

    private void UpdateOwnershipVisuals()
    {
        // 1. Cập nhật material vải banner (lambert2SG) trên TẤT CẢ các LOD
        Material targetMat = neutralMat;
        if (ownerTeam == Team.Blue) targetMat = blueMat;
        else if (ownerTeam == Team.Red) targetMat = redMat;

        if (targetMat != null)
        {
            for (int i = 0; i < clothSlots.Count; i++)
            {
                ClothMaterialSlot slot = clothSlots[i];
                if (slot.renderer == null) continue;

                Material[] mats = slot.renderer.sharedMaterials;
                if (slot.materialIndex < 0 || slot.materialIndex >= mats.Length) continue;

                if (mats[slot.materialIndex] != targetMat)
                {
                    mats[slot.materialIndex] = targetMat;
                    slot.renderer.sharedMaterials = mats;
                }
            }
        }

        // 2. Cập nhật texture billboard (flag_yellow / flag_red / flag_blue)
        if (flagIconMaterial != null)
        {
            Texture2D targetFlagTex = neutralFlagTexture;
            if (ownerTeam == Team.Blue) targetFlagTex = blueFlagTexture;
            else if (ownerTeam == Team.Red) targetFlagTex = redFlagTexture;

            if (targetFlagTex != null)
            {
                flagIconMaterial.mainTexture = targetFlagTex;
                if (flagIconMaterial.HasProperty(ColorId))
                    flagIconMaterial.SetColor(ColorId, Color.white);
            }
            else
            {
                flagIconMaterial.mainTexture = GetFallbackFlagTexture();
                Color fallbackColor = ownerTeam == Team.Blue ? ColorRingBlue : (ownerTeam == Team.Red ? ColorRingRed : ColorRingNeutral);
                if (flagIconMaterial.HasProperty(ColorId))
                    flagIconMaterial.SetColor(ColorId, fallbackColor);
            }
        }
    }

    private void UpdateVisualsInstant()
    {
        UpdateOwnershipVisuals();
        UpdateRingVisuals(force: true);
    }

    private void OnDestroy()
    {
        ActiveBanners.Remove(this);
        for (int i = 0; i < ownedRuntimeMaterials.Count; i++)
        {
            DestroySafe(ownedRuntimeMaterials[i]);
        }
        ownedRuntimeMaterials.Clear();

        DestroySafe(runtimeRingMesh);
        DestroySafe(runtimeAuraMesh);
        DestroySafe(runtimeBillboardMesh);
        DestroySafe(runtimeFallbackFlagTex);
    }

    private static void DestroySafe(UnityEngine.Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }
}
