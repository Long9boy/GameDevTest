using System.Collections.Generic;
using Game.Entity.Player;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.UI;

/// <summary>
/// Minimap ở góc dưới bên trái màn hình:
/// - Tự vẽ nền địa hình / mặt nước thực tế từ Terrain & WaterSurface (0 asset ngoài).
/// - Hiển thị TOÀN BỘ thực thể đang sống trong trận (local player, đồng đội, đối địch — kể cả ngoài 100m culling)
///   và tất cả 6 điểm chiếm cờ (Banner) đổi màu trực tiếp theo đội sở hữu.
/// - Tự động thay đổi kích thước theo thiết lập Kích thước HUD trong Cài đặt (GameSettings.HudScale).
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(275)]
public sealed class MinimapHUD : MonoBehaviour
{
    public static MinimapHUD Instance { get; private set; }

    private const int MinimapCanvasSortingOrder = 480;
    private static readonly Vector2 ReferenceResolution = new Vector2(1920f, 1080f);
    private const int MapTextureResolution = 160;

    private static readonly Color LocalPlayerColor = new Color(1.00f, 0.92f, 0.32f, 1f);
    private static readonly Color BlueTeamColor = new Color(0.24f, 0.74f, 1.00f, 1f);
    private static readonly Color RedTeamColor = new Color(1.00f, 0.30f, 0.28f, 1f);
    private static readonly Color NeutralBannerColor = new Color(1.00f, 0.86f, 0.22f, 1f);

    [Header("Kích thước & vị trí góc dưới trái")]
    public float baseMapSizePx = 240f;
    public Vector2 bottomLeftMarginPx = new Vector2(24f, 24f);
    [Min(50f)] public float fallbackHalfExtentMeters = 360f;

    [Header("Vùng hình nón tầm nhìn màu trắng")]
    [Min(24f)] public float visionConeLengthPx = 82f;
    [Range(25f, 120f)] public float visionConeAngleDegrees = 70f;
    [Range(0.08f, 0.65f)] public float visionConeMaxAlpha = 0.34f;
    public Camera overrideCamera;

    [Header("Icon tướng hình tròn trên Minimap")]
    [Min(14f)] public float localChampionIconSizePx = 26f;
    [Min(12f)] public float entityChampionIconSizePx = 22f;

    private sealed class ChampionMarkerVisual
    {
        public GameObject root;
        public RectTransform rootRect;
        public Image ringImage;
        public Image portraitImage;
    }

    private Canvas minimapCanvas;
    private RectTransform frameRect;
    private RectTransform mapAreaRect;
    private RawImage mapTerrainImage;
    private Texture2D terrainTexture;
    private Sprite circleSprite;
    private Sprite diamondSprite;
    private Sprite visionConeSprite;
    private Sprite defaultCircularChampionSprite;
    private readonly Dictionary<string, Sprite> circularChampionSprites = new Dictionary<string, Sprite>(System.StringComparer.OrdinalIgnoreCase);

    private Vector2 mapMinXZ = new Vector2(-360f, -360f);
    private Vector2 mapMaxXZ = new Vector2(360f, 360f);
    private bool boundsInitialized;
    private bool terrainBaked;
    private float lastAppliedHudScale = -1f;

    private readonly List<Image> bannerIcons = new List<Image>(8);
    private readonly List<ChampionMarkerVisual> entityMarkers = new List<ChampionMarkerVisual>(12);
    private Image visionConeIcon;
    private ChampionMarkerVisual localMarker;

    public Canvas MinimapCanvas => minimapCanvas;
    public int DisplayedEntityCount { get; private set; }
    public int DisplayedBannerCount { get; private set; }
    public Vector2 MapMinXZ => mapMinXZ;
    public Vector2 MapMaxXZ => mapMaxXZ;
    public float CurrentAppliedScale => lastAppliedHudScale;
    public Image VisionConeIcon => visionConeIcon;
    public bool IsVisionConeVisible => visionConeIcon != null && visionConeIcon.enabled;
    public bool HasCircularChampionIcon => defaultCircularChampionSprite != null;
    public Image LocalChampionPortraitIcon => localMarker != null ? localMarker.portraitImage : null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        Instance = null;
    }

    public static MinimapHUD EnsureInstance()
    {
        if (Instance != null) return Instance;
        MinimapHUD existing = FindAnyObjectByType<MinimapHUD>();
        if (existing != null)
        {
            Instance = existing;
            return existing;
        }
        var go = new GameObject("MinimapHUD");
        return go.AddComponent<MinimapHUD>();
    }

    public static void Prewarm()
    {
        MinimapHUD hud = EnsureInstance();
        if (hud != null)
        {
            hud.EnsureBuilt();
            hud.ComputeWorldBounds();
            hud.BakeTerrainTexture();
        }
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            DestroySafe(this);
            return;
        }
        Instance = this;
        EnsureBuilt();
        GameSettings.HudScaleChanged -= HandleHudScaleChanged;
        GameSettings.HudScaleChanged += HandleHudScaleChanged;
    }

    private void OnDestroy()
    {
        GameSettings.HudScaleChanged -= HandleHudScaleChanged;
        if (Instance == this) Instance = null;

        if (minimapCanvas != null)
        {
            DestroySafe(minimapCanvas.gameObject);
            minimapCanvas = null;
        }
        if (terrainTexture != null) { DestroySafe(terrainTexture); terrainTexture = null; }
        if (circleSprite != null) { DestroySafe(circleSprite.texture); DestroySafe(circleSprite); circleSprite = null; }
        if (diamondSprite != null) { DestroySafe(diamondSprite.texture); DestroySafe(diamondSprite); diamondSprite = null; }
        if (visionConeSprite != null) { DestroySafe(visionConeSprite.texture); DestroySafe(visionConeSprite); visionConeSprite = null; }
        foreach (KeyValuePair<string, Sprite> kv in circularChampionSprites)
        {
            if (kv.Value != null)
            {
                if (kv.Value != defaultCircularChampionSprite)
                {
                    DestroySafe(kv.Value.texture);
                    DestroySafe(kv.Value);
                }
            }
        }
        circularChampionSprites.Clear();
        if (defaultCircularChampionSprite != null) { DestroySafe(defaultCircularChampionSprite.texture); DestroySafe(defaultCircularChampionSprite); defaultCircularChampionSprite = null; }
    }

    private void HandleHudScaleChanged(float scale)
    {
        ApplyHudScale(scale);
    }

    private void LateUpdate()
    {
        RefreshMinimap();
    }

    public void RefreshImmediate()
    {
        EnsureBuilt();
        ComputeWorldBounds();
        BakeTerrainTexture();
        ApplyHudScale(GameSettings.HudScale);
        RefreshMinimap();
    }

    private void RefreshMinimap()
    {
        EnsureBuilt();

        bool shouldShow = !MatchManager.IsMatchLoading
            && (MatchManager.Instance == null || !MatchManager.Instance.isGameOver);

        if (minimapCanvas != null && minimapCanvas.enabled != shouldShow)
            minimapCanvas.enabled = shouldShow;

        if (!shouldShow)
            return;

        if (!boundsInitialized)
            ComputeWorldBounds();
        if (!terrainBaked)
            BakeTerrainTexture();

        ApplyHudScale(GameSettings.HudScale);
        UpdateBannerMarkers();
        UpdateEntityMarkers();
    }

    private void ApplyHudScale(float scale)
    {
        float clamped = Mathf.Clamp(scale, 0.5f, 1.5f);
        if (frameRect == null) return;
        if (Mathf.Abs(lastAppliedHudScale - clamped) <= 0.001f) return;
        lastAppliedHudScale = clamped;
        frameRect.localScale = new Vector3(clamped, clamped, 1f);
    }

    private void UpdateBannerMarkers()
    {
        IReadOnlyList<BannerCapturePoint> banners = BannerCapturePoint.AllActiveBanners;
        int count = banners.Count;
        DisplayedBannerCount = 0;

        while (bannerIcons.Count < count)
        {
            Sprite bannerSp = GameUITheme.LoadSprite(GameUITheme.IconBannerPip) ?? diamondSprite;
            bannerIcons.Add(CreateMarkerIcon("BannerMarker", bannerSp, 16f));
        }

        for (int i = 0; i < bannerIcons.Count; i++)
        {
            Image icon = bannerIcons[i];
            if (i >= count || banners[i] == null)
            {
                icon.enabled = false;
                continue;
            }

            BannerCapturePoint b = banners[i];
            icon.enabled = true;
            icon.rectTransform.anchoredPosition = WorldToMinimapPosition(b.transform.position);
            icon.color = b.ownerTeam == BannerCapturePoint.Team.Blue
                ? BlueTeamColor
                : b.ownerTeam == BannerCapturePoint.Team.Red ? RedTeamColor : NeutralBannerColor;
            DisplayedBannerCount++;
        }
    }

    private void UpdateEntityMarkers()
    {
        IReadOnlyList<PlayerEntity> entities = PlayerEntity.AllActiveEntities;
        int entityCount = entities.Count;
        int usedMarkers = 0;
        DisplayedEntityCount = 0;
        bool hasLocal = false;

        EnsureCircularChampionSprite();

        for (int i = 0; i < entityCount; i++)
        {
            PlayerEntity e = entities[i];
            if (e == null || !e.gameObject.activeInHierarchy || !e.IsAlive)
                continue;

            Vector2 pos = WorldToMinimapPosition(e.transform.position);
            DisplayedEntityCount++;

            if (e.IsLocalPlayer)
            {
                hasLocal = true;
                float entityYaw = e.transform.eulerAngles.y;
                if (localMarker != null)
                {
                    SetChampionMarkerVisible(localMarker, true);
                    localMarker.rootRect.anchoredPosition = pos;
                    localMarker.ringImage.color = LocalPlayerColor;
                    Sprite localSprite = GetCircularChampionSprite(e.HeroId);
                    if (localMarker.portraitImage != null && localSprite != null)
                    {
                        if (localMarker.portraitImage.sprite != localSprite)
                            localMarker.portraitImage.sprite = localSprite;
                        localMarker.portraitImage.enabled = true;
                    }
                }
                if (visionConeIcon != null)
                {
                    float viewYaw = ResolveVisionConeYaw(entityYaw);
                    visionConeIcon.enabled = true;
                    visionConeIcon.color = Color.white;
                    visionConeIcon.rectTransform.anchoredPosition = pos;
                    visionConeIcon.rectTransform.localEulerAngles = new Vector3(0f, 0f, -viewYaw);
                }
                continue;
            }

            while (entityMarkers.Count <= usedMarkers)
            {
                entityMarkers.Add(CreateChampionMarker($"EntityChampionMarker_{entityMarkers.Count}", entityChampionIconSizePx));
            }

            ChampionMarkerVisual marker = entityMarkers[usedMarkers++];
            SetChampionMarkerVisible(marker, true);
            marker.rootRect.anchoredPosition = pos;
            marker.ringImage.color = e.TeamId == 1 ? BlueTeamColor : (e.TeamId == 2 ? RedTeamColor : Color.white);
            Sprite entitySprite = GetCircularChampionSprite(e.HeroId);
            if (marker.portraitImage != null && entitySprite != null)
            {
                if (marker.portraitImage.sprite != entitySprite)
                    marker.portraitImage.sprite = entitySprite;
                marker.portraitImage.enabled = true;
            }
        }

        for (int i = usedMarkers; i < entityMarkers.Count; i++)
            SetChampionMarkerVisible(entityMarkers[i], false);

        if (visionConeIcon != null)
        {
            visionConeIcon.enabled = hasLocal;
            if (hasLocal) visionConeIcon.transform.SetAsFirstSibling();
        }

        if (localMarker != null)
        {
            SetChampionMarkerVisible(localMarker, hasLocal);
            if (hasLocal) localMarker.root.transform.SetAsLastSibling();
        }
    }

    private static void SetChampionMarkerVisible(ChampionMarkerVisual marker, bool visible)
    {
        if (marker == null || marker.root == null) return;
        if (marker.root.activeSelf != visible)
            marker.root.SetActive(visible);
    }

    private void EnsureCircularChampionSprite()
    {
        if (defaultCircularChampionSprite != null) return;
        Texture2D heroIcon = ChampionCatalog.ResolveHeroIcon("Hsin");
        if (heroIcon != null)
        {
            defaultCircularChampionSprite = CreateCircularPortraitSprite(heroIcon, 64);
            circularChampionSprites["Hsin"] = defaultCircularChampionSprite;
        }
    }

    private Sprite GetCircularChampionSprite(string heroId)
    {
        EnsureCircularChampionSprite();
        string key = string.IsNullOrEmpty(heroId) ? "Hsin" : heroId;
        if (circularChampionSprites.TryGetValue(key, out Sprite cached) && cached != null)
            return cached;

        Texture2D heroIcon = ChampionCatalog.ResolveHeroIcon(key);
        if (heroIcon != null)
        {
            Sprite created = CreateCircularPortraitSprite(heroIcon, 64);
            circularChampionSprites[key] = created;
            return created;
        }
        return defaultCircularChampionSprite;
    }

    private float ResolveVisionConeYaw(float fallbackEntityYaw)
    {
        Camera cam = overrideCamera != null ? overrideCamera : Camera.main;
        if (cam != null && cam.isActiveAndEnabled)
        {
            Vector3 fwd = cam.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude > 0.0001f)
            {
                return Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            }
        }
        return fallbackEntityYaw;
    }

    public Vector2 WorldToMinimapPosition(Vector3 worldPos)
    {
        float u = Mathf.InverseLerp(mapMinXZ.x, mapMaxXZ.x, worldPos.x);
        float v = Mathf.InverseLerp(mapMinXZ.y, mapMaxXZ.y, worldPos.z);
        float size = mapAreaRect != null ? mapAreaRect.rect.width : baseMapSizePx;
        if (size <= 1f) size = baseMapSizePx;
        return new Vector2((u - 0.5f) * size, (v - 0.5f) * size);
    }

    private void ComputeWorldBounds()
    {
        boundsInitialized = true;
        List<Vector3> banners = SpawnPointFinder.CollectBannerPositions();
        Terrain terrain = Terrain.activeTerrain;

        if (banners.Count > 0)
        {
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
            for (int i = 0; i < banners.Count; i++)
            {
                minX = Mathf.Min(minX, banners[i].x);
                maxX = Mathf.Max(maxX, banners[i].x);
                minZ = Mathf.Min(minZ, banners[i].z);
                maxZ = Mathf.Max(maxZ, banners[i].z);
            }

            // Đủ bao trọn vòng spawn 100m quanh mọi cờ + vùng đệm
            const float pad = 155f;
            float cx = (minX + maxX) * 0.5f;
            float cz = (minZ + maxZ) * 0.5f;
            float halfSpan = Mathf.Max((maxX - minX) * 0.5f + pad, (maxZ - minZ) * 0.5f + pad, 240f);
            mapMinXZ = new Vector2(cx - halfSpan, cz - halfSpan);
            mapMaxXZ = new Vector2(cx + halfSpan, cz + halfSpan);
            return;
        }

        if (terrain != null && terrain.terrainData != null)
        {
            Vector3 tPos = terrain.transform.position;
            Vector3 tSize = terrain.terrainData.size;
            float span = Mathf.Max(tSize.x, tSize.z);
            Vector2 center = new Vector2(tPos.x + tSize.x * 0.5f, tPos.z + tSize.z * 0.5f);
            mapMinXZ = center - Vector2.one * (span * 0.5f);
            mapMaxXZ = center + Vector2.one * (span * 0.5f);
            return;
        }

        mapMinXZ = new Vector2(-fallbackHalfExtentMeters, -fallbackHalfExtentMeters);
        mapMaxXZ = new Vector2(fallbackHalfExtentMeters, fallbackHalfExtentMeters);
    }

    private void BakeTerrainTexture()
    {
        if (mapTerrainImage == null) return;
        terrainBaked = true;

        if (terrainTexture == null)
        {
            terrainTexture = new Texture2D(MapTextureResolution, MapTextureResolution, TextureFormat.RGBA32, false)
            {
                name = "MinimapTerrainBakedTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
        }

        Terrain terrain = Terrain.activeTerrain;
        WaterSurface water = FindAnyObjectByType<WaterSurface>();
        float waterY = water != null ? water.transform.position.y : 15f;
        float terrainBaseY = terrain != null ? terrain.transform.position.y : 0f;
        bool hasTerrain = terrain != null && terrain.terrainData != null;

        Color32[] pixels = new Color32[MapTextureResolution * MapTextureResolution];
        Color deepWater = new Color(0.04f, 0.12f, 0.24f, 0.94f);
        Color shallowWater = new Color(0.08f, 0.28f, 0.44f, 0.94f);
        Color shoreSand = new Color(0.46f, 0.42f, 0.30f, 0.95f);
        Color lowLand = new Color(0.16f, 0.35f, 0.24f, 0.96f);
        Color highLand = new Color(0.38f, 0.46f, 0.36f, 0.98f);

        for (int py = 0; py < MapTextureResolution; py++)
        {
            float v = (py + 0.5f) / MapTextureResolution;
            float wz = Mathf.Lerp(mapMinXZ.y, mapMaxXZ.y, v);
            for (int px = 0; px < MapTextureResolution; px++)
            {
                float u = (px + 0.5f) / MapTextureResolution;
                float wx = Mathf.Lerp(mapMinXZ.x, mapMaxXZ.x, u);

                Color c;
                if (hasTerrain)
                {
                    float h = terrain.SampleHeight(new Vector3(wx, 0f, wz)) + terrainBaseY;
                    float aboveWater = h - waterY;
                    if (aboveWater < -2.5f)
                        c = deepWater;
                    else if (aboveWater < 0.2f)
                        c = Color.Lerp(deepWater, shallowWater, Mathf.InverseLerp(-2.5f, 0.2f, aboveWater));
                    else if (aboveWater < 2.2f)
                        c = Color.Lerp(shoreSand, lowLand, Mathf.InverseLerp(0.2f, 2.2f, aboveWater));
                    else
                        c = Color.Lerp(lowLand, highLand, Mathf.Clamp01((aboveWater - 2.2f) / 38f));
                }
                else
                {
                    c = new Color(0.08f, 0.12f, 0.18f, 0.88f);
                }

                // Lưới tọa độ mờ giúp dễ ước lượng khoảng cách
                bool gridLine = (px % 40 == 0) || (py % 40 == 0);
                if (gridLine)
                    c = Color.Lerp(c, new Color(0.75f, 0.88f, 1f, 0.92f), 0.08f);

                pixels[py * MapTextureResolution + px] = c;
            }
        }

        terrainTexture.SetPixels32(pixels);
        terrainTexture.Apply(false, false);
        mapTerrainImage.texture = terrainTexture;
    }

    private void EnsureBuilt()
    {
        if (minimapCanvas != null) return;

        circleSprite = CreateCircleSprite(48);
        diamondSprite = CreateDiamondSprite(24);
        visionConeSprite = CreateVisionConeSprite(96, visionConeAngleDegrees, visionConeMaxAlpha);
        EnsureCircularChampionSprite();

        var canvasGo = new GameObject("MinimapCanvas");
        canvasGo.transform.SetParent(transform, false);
        minimapCanvas = canvasGo.AddComponent<Canvas>();
        minimapCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        minimapCanvas.sortingOrder = MinimapCanvasSortingOrder;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = ReferenceResolution;
        scaler.matchWidthOrHeight = 0.5f;

        // Khung ngoài neo góc dưới bên trái màn hình (scale từ góc dưới-trái để không bị lệch khỏi mép)
        var frameGo = new GameObject("MinimapFrame", typeof(RectTransform), typeof(Image));
        frameGo.transform.SetParent(canvasGo.transform, false);
        frameRect = frameGo.GetComponent<RectTransform>();
        frameRect.anchorMin = Vector2.zero;
        frameRect.anchorMax = Vector2.zero;
        frameRect.pivot = Vector2.zero;
        frameRect.anchoredPosition = bottomLeftMarginPx;
        frameRect.sizeDelta = new Vector2(baseMapSizePx + 24f, baseMapSizePx + 24f);
        var frameImg = frameGo.GetComponent<Image>();
        frameImg.color = new Color(0.03f, 0.05f, 0.09f, 0.92f);
        frameImg.raycastTarget = false;

        // Vùng bản đồ bên trong (Mask cắt gọn mọi icon sát biên)
        var mapGo = new GameObject("MinimapArea", typeof(RectTransform), typeof(RawImage), typeof(RectMask2D));
        mapGo.transform.SetParent(frameGo.transform, false);
        mapAreaRect = mapGo.GetComponent<RectTransform>();
        mapAreaRect.anchorMin = new Vector2(0.5f, 0.5f);
        mapAreaRect.anchorMax = new Vector2(0.5f, 0.5f);
        mapAreaRect.sizeDelta = new Vector2(baseMapSizePx, baseMapSizePx);
        mapTerrainImage = mapGo.GetComponent<RawImage>();
        mapTerrainImage.color = Color.white;
        mapTerrainImage.raycastTarget = false;

        // Viền điêu khắc vàng kim & ngọc lam phủ đè mượt quanh mép bản đồ
        var ornateBezel = GameUITheme.CreateOrnament(frameGo.transform, "MinimapOrnateBezel",
            GameUITheme.FrameMinimapOrnate, Vector2.zero, new Vector2(baseMapSizePx + 36f, baseMapSizePx + 36f),
            Color.white, preserveAspect: false);
        if (ornateBezel.sprite == null)
        {
            var fallbackOutline = frameGo.AddComponent<Outline>();
            fallbackOutline.effectColor = new Color(0.91f, 0.77f, 0.42f, 0.85f);
            fallbackOutline.effectDistance = new Vector2(2f, -2f);
        }

        // Ký hiệu hướng Bắc (N) đặt gọn bên trong viên kim cương la bàn trên đỉnh khung vàng
        Font font = GameUITheme.DisplayFont;
        var northGo = new GameObject("NorthLabel", typeof(RectTransform), typeof(Text));
        northGo.transform.SetParent(frameGo.transform, false);
        var northRt = northGo.GetComponent<RectTransform>();
        northRt.anchorMin = new Vector2(0.5f, 1f);
        northRt.anchorMax = new Vector2(0.5f, 1f);
        northRt.anchoredPosition = new Vector2(0f, -6f);
        northRt.sizeDelta = new Vector2(28f, 22f);
        var nt = northGo.GetComponent<Text>();
        nt.font = font;
        nt.fontSize = 13;
        nt.fontStyle = FontStyle.Bold;
        nt.color = GameUITheme.GoldHighlight;
        nt.alignment = TextAnchor.MiddleCenter;
        nt.text = "N";
        nt.raycastTarget = false;

        // Vùng hình nón màu trắng biểu thị tầm nhìn của entity (đỉnh nón bám đúng vị trí entity)
        var coneGo = new GameObject("EntityVisionCone", typeof(RectTransform), typeof(Image));
        coneGo.transform.SetParent(mapAreaRect, false);
        var coneRt = coneGo.GetComponent<RectTransform>();
        coneRt.anchorMin = new Vector2(0.5f, 0.5f);
        coneRt.anchorMax = new Vector2(0.5f, 0.5f);
        coneRt.pivot = new Vector2(0.5f, 0f);
        coneRt.sizeDelta = new Vector2(visionConeLengthPx * 2f, visionConeLengthPx);
        visionConeIcon = coneGo.GetComponent<Image>();
        visionConeIcon.sprite = visionConeSprite;
        visionConeIcon.color = Color.white;
        visionConeIcon.raycastTarget = false;
        visionConeIcon.enabled = false;

        localMarker = CreateChampionMarker("LocalChampionMarker", localChampionIconSizePx);
        SetChampionMarkerVisible(localMarker, false);

        ApplyHudScale(GameSettings.HudScale);
    }

    private ChampionMarkerVisual CreateChampionMarker(string name, float sizePx)
    {
        var root = new GameObject(name, typeof(RectTransform), typeof(Image));
        root.transform.SetParent(mapAreaRect, false);
        var rt = root.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(sizePx, sizePx);

        // Vòng tròn viền màu đội (Vàng cho local, Xanh đội Xanh, Đỏ đội Đỏ)
        var ringImg = root.GetComponent<Image>();
        ringImg.sprite = circleSprite;
        ringImg.color = Color.white;
        ringImg.raycastTarget = false;

        // Icon tướng cắt tròn nằm gọn bên trong vòng màu đội
        var portraitGo = new GameObject("Portrait", typeof(RectTransform), typeof(Image));
        portraitGo.transform.SetParent(root.transform, false);
        var pRt = portraitGo.GetComponent<RectTransform>();
        pRt.anchorMin = Vector2.zero;
        pRt.anchorMax = Vector2.one;
        float inset = Mathf.Max(2f, sizePx * 0.11f);
        pRt.offsetMin = new Vector2(inset, inset);
        pRt.offsetMax = new Vector2(-inset, -inset);

        var portraitImg = portraitGo.GetComponent<Image>();
        portraitImg.sprite = defaultCircularChampionSprite;
        portraitImg.color = Color.white;
        portraitImg.raycastTarget = false;
        portraitImg.enabled = defaultCircularChampionSprite != null;

        root.SetActive(false);
        return new ChampionMarkerVisual
        {
            root = root,
            rootRect = rt,
            ringImage = ringImg,
            portraitImage = portraitImg
        };
    }

    private Image CreateMarkerIcon(string name, Sprite sprite, float sizePx)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(mapAreaRect, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(sizePx, sizePx);

        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.raycastTarget = false;
        img.enabled = false;
        return img;
    }

    private static Sprite CreateCircleSprite(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), new Vector2(half, half)) / half;
                if (d >= 1f)
                {
                    tex.SetPixel(x, y, Color.clear);
                }
                else
                {
                    float edgeAlpha = Mathf.Clamp01((1f - d) / 0.08f);
                    if (d > 0.88f)
                        tex.SetPixel(x, y, new Color(0.05f, 0.06f, 0.09f, 0.96f * edgeAlpha)); // viền tối mảnh bao ngoài vòng màu đội
                    else
                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, edgeAlpha));
                }
            }
        }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    private static Sprite CreateDiamondSprite(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = (Mathf.Abs(x - half) + Mathf.Abs(y - half)) / half;
                if (d > 1f) tex.SetPixel(x, y, Color.clear);
                else if (d > 0.76f) tex.SetPixel(x, y, new Color(0.04f, 0.04f, 0.06f, 0.95f));
                else tex.SetPixel(x, y, Color.white);
            }
        }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    private static Sprite CreateCircularPortraitSprite(Texture2D source, int size)
    {
        if (source == null) return null;
        int dim = Mathf.Max(24, size);

        var outTex = new Texture2D(dim, dim, TextureFormat.RGBA32, false)
        {
            name = $"MinimapCircular_{source.name}",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        Color[] sampled = null;
        if (source.isReadable)
        {
            sampled = new Color[dim * dim];
            for (int y = 0; y < dim; y++)
            {
                float v = (y + 0.5f) / dim;
                for (int x = 0; x < dim; x++)
                {
                    float u = (x + 0.5f) / dim;
                    sampled[y * dim + x] = source.GetPixelBilinear(u, v);
                }
            }
        }
        else
        {
            RenderTexture prevActive = RenderTexture.active;
            RenderTexture rt = RenderTexture.GetTemporary(dim, dim, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            try
            {
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                outTex.ReadPixels(new Rect(0, 0, dim, dim), 0, 0, false);
                sampled = outTex.GetPixels();
            }
            catch
            {
                sampled = null;
            }
            finally
            {
                RenderTexture.active = prevActive;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        if (sampled == null || sampled.Length != dim * dim)
        {
            DestroySafe(outTex);
            return null;
        }

        float half = (dim - 1) * 0.5f;
        Color32[] pixels = new Color32[dim * dim];
        for (int y = 0; y < dim; y++)
        {
            for (int x = 0; x < dim; x++)
            {
                float dist = Vector2.Distance(new Vector2(x, y), new Vector2(half, half)) / half;
                Color c = sampled[y * dim + x];
                if (dist >= 1f)
                {
                    c.a = 0f;
                }
                else
                {
                    float feather = Mathf.Clamp01((1f - dist) / 0.08f);
                    c.a *= feather;
                }
                pixels[y * dim + x] = c;
            }
        }

        outTex.SetPixels32(pixels);
        outTex.Apply(false, false);
        return Sprite.Create(outTex, new Rect(0, 0, dim, dim), new Vector2(0.5f, 0.5f));
    }

    private static Sprite CreateVisionConeSprite(int radiusPx, float coneAngleDeg, float maxAlpha)
    {
        int height = Mathf.Max(32, radiusPx);
        int width = height * 2;
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = "MinimapVisionConeTex",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        float halfAngleRad = Mathf.Clamp(coneAngleDeg, 15f, 150f) * 0.5f * Mathf.Deg2Rad;
        float featherRad = 4.5f * Mathf.Deg2Rad;
        float centerX = (width - 1) * 0.5f;
        Color32[] pixels = new Color32[width * height];

        for (int y = 0; y < height; y++)
        {
            float dy = y + 0.5f;
            for (int x = 0; x < width; x++)
            {
                float dx = x - centerX;
                float dist = Mathf.Sqrt(dx * dx + dy * dy) / height;
                if (dist > 1f)
                {
                    pixels[y * width + x] = new Color32(255, 255, 255, 0);
                    continue;
                }

                float angle = Mathf.Atan2(Mathf.Abs(dx), dy);
                if (angle > halfAngleRad)
                {
                    pixels[y * width + x] = new Color32(255, 255, 255, 0);
                    continue;
                }

                // Mờ dần mềm mại ở 2 cạnh biên nón & nhạt dần về phía xa
                float edgeMask = Mathf.Clamp01((halfAngleRad - angle) / featherRad);
                edgeMask = edgeMask * edgeMask * (3f - 2f * edgeMask);

                float radialFalloff = Mathf.Pow(1f - dist, 1.25f);
                // Sáng nhẹ ở viền sát tâm đỉnh nón
                float alpha = Mathf.Clamp01(maxAlpha * edgeMask * radialFalloff);
                byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                pixels[y * width + x] = new Color32(255, 255, 255, a);
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, false);
        return Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0f));
    }

    private static void DestroySafe(Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }
}
