using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Game.Entity.Player;
using Game.Champions.Hsin;
using Game.Networking;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Quản lý diễn biến trận đấu Chiếm Cờ (MatchManager):
/// - Điểm số: Mỗi cờ cộng 10 điểm mỗi 10 giây cho đội sở hữu.
/// - Điều kiện thắng: Đội nào đạt 1000 điểm trước đội đó thắng!
/// - Hiển thị HUD thời gian thực: Điểm Đội Xanh/Đỏ, K/D/A + bảng điểm TAB, Minimap góc dưới trái,
///   Máu/Kỹ năng ở dưới giữa, đồng bộ kích thước theo Cài đặt HUD.
/// - Khi kết thúc trận: tự động xóa phòng trên Firebase, hiển thị MVP đội chiến thắng và tự thoát về Lobby.
/// </summary>
public class MatchManager : MonoBehaviour
{
    public static MatchManager Instance { get; private set; }

    [Header("Điểm số & Mục tiêu")]
    public int targetScore = 1000;
    public int blueScore = 0;
    public int redScore = 0;
    public bool isMatchActive = false;
    public bool isGameOver = false;
    [Min(1f)] public float autoReturnToLobbySeconds = 8f;
    public string lobbySceneName = "Lobby";

    [Header("Tọa độ 6 Banner trong World (chỉ spawn khi vào game)")]
    public Vector3[] bannerSpawnPositions = new Vector3[]
    {
        new Vector3(-210f, 29f,   89f), // banner
        new Vector3(-131f, 26f, -268f), // banner (1)
        new Vector3( 130f, 23f, -256f), // banner (2)
        new Vector3(  75f, 26f,  221f), // banner (3)
        new Vector3(-197f, 31f,  -47f), // banner (4)
        new Vector3( 154f, 31f,   10f)  // banner (5)
    };
    public float[] bannerSpawnYawAngles = new float[]
    {
        107.952f,
        0f,
        0f,
        163.324f,
        70.788f,
        -86.402f
    };
    public GameObject bannerPrefab;

    private readonly List<BannerCapturePoint> managedBanners = new List<BannerCapturePoint>();
    private bool bannersSpawned;

    public IReadOnlyList<BannerCapturePoint> ManagedBanners => managedBanners;

    // In-game HUD UI
    private Canvas hudCanvas;
    private RectTransform topBarRect;
    private RectTransform topRightHudGroupRect;
    private RectTransform kdaPanelRect;
    private RectTransform bottomHudGroupRect;
    private Text blueScoreText;
    private Text redScoreText;
    private Image blueScoreBarFill;
    private Image redScoreBarFill;
    private readonly Image[] bannerPipIcons = new Image[6];
    private Text targetScoreHeaderText;
    private Text bannerCountText;
    private Text localKdaText;
    private Text playerHPText;
    private Image playerHPBarFill;
    private RawImage playerHeroIconImage;
    private Text foxStatusText;
    private GameObject scoreboardPanel;
    private readonly Text[] blueScoreboardRows = new Text[5];
    private readonly Text[] redScoreboardRows = new Text[5];
    private readonly RawImage[] blueScoreboardIcons = new RawImage[5];
    private readonly RawImage[] redScoreboardIcons = new RawImage[5];
    private float nextScoreboardRefreshTime;

    private GameObject gameOverPanel;
    private Image gameOverHeaderCrest;
    private Text gameOverResultText;
    private Text gameOverScoreText;
    private RawImage gameOverMvpIconImage;
    private Text gameOverMvpNameText;
    private Text gameOverMvpStatsText;
    private Text gameOverLocalStatsText;
    private Text gameOverCountdownText;

    private SettingsOverlayUI escapeSettingsOverlay;
    private TeammateIndicatorHUD teammateIndicatorHUD;
    private DamageScreenBorderHUD damageScreenBorderHUD;
    private StaminaArcHUD staminaArcHUD;
    private MinimapHUD minimapHUD;
    private SkillCooldownHUD skillCooldownHUD;
    private PlayerRespawnAndSpectatorController respawnController;
    private MatchKdaTracker kdaTracker;
    private Text p2pStatusText;
    private float nextP2pHudTime;
    private bool isEscapeMenuOpen;
    private int lastMenuStateChangeFrame = -1;
    private Coroutine returnToLobbyCoroutine;
    private bool returningToLobby;
    private float currentAppliedHudScale = 1f;

    public TeammateIndicatorHUD TeammateIndicatorHUD => teammateIndicatorHUD;
    public DamageScreenBorderHUD DamageScreenBorderHUD => damageScreenBorderHUD;
    public StaminaArcHUD StaminaArcHUD => staminaArcHUD;
    public MinimapHUD MinimapHUD => minimapHUD;
    public SkillCooldownHUD SkillCooldownHUD => skillCooldownHUD;
    public PlayerRespawnAndSpectatorController RespawnController => respawnController;
    public MatchKdaTracker KdaTracker => kdaTracker;
    public RectTransform KdaPanelRect => kdaPanelRect;
    public RectTransform TopRightHudGroupRect => topRightHudGroupRect;
    public BannerCapturePoint.Team LastWinningTeam { get; private set; } = BannerCapturePoint.Team.Neutral;
    public bool HasLastMatchMvp { get; private set; }
    public MatchKdaTracker.MvpResult LastMatchMvp { get; private set; }
    public float CurrentAppliedHudScale => currentAppliedHudScale;
    public Text GameOverMvpNameText => gameOverMvpNameText;
    public Text GameOverMvpStatsText => gameOverMvpStatsText;

    private PlayerEntity localPlayer;
    private HsinMovement cachedLocalHsinMovement;
    private HsinCombat cachedLocalHsinCombat;
    private IChampionSkillHudProvider cachedLocalSkillHudProvider;
    private string lastHudHeroId;
    private int lastHudBlueScore = int.MinValue;
    private int lastHudRedScore = int.MinValue;
    private int lastHudBlueBanners = int.MinValue;
    private int lastHudRedBanners = int.MinValue;
    private int lastHudHp = int.MinValue;
    private int lastHudMaxHp = int.MinValue;
    private bool lastHudRegening;
    private int lastHudKills = int.MinValue;
    private int lastHudDeaths = int.MinValue;
    private int lastHudAssists = int.MinValue;
    private string lastHudPlayerName;
    private string lastHudFoxStatus;
    private Color lastHudFoxColor;
    private float nextDynamicHudTime;
    private int lastHudStatusMode = -1;
    private int lastHudStatusTenths1 = int.MinValue;
    private int lastHudStatusTenths2 = int.MinValue;
    private int lastHudStatusTenths3 = int.MinValue;
    private static ThirdPersonOrbitCamera cachedOrbitCamera;
    private const string DefaultReadySkillStatus = "Q: Hóa Cáo (9s, CD 24s) | E: Spell2 (CD 7s) | R: Spell3 (CD 35s) | Chuột trái: Đánh | Chuột phải: Lướt (CD 1.5s)";

    public static bool IsMatchLoading { get; private set; }
    public static bool IsEscapeMenuOpen => Instance != null && Instance.isEscapeMenuOpen;
    public static bool IsInputBlocked =>
        IsMatchLoading || (Instance != null && (Instance.isEscapeMenuOpen || Instance.isGameOver || Time.frameCount == Instance.lastMenuStateChangeFrame));

    public static void SetMatchLoading(bool loading)
    {
        IsMatchLoading = loading;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        if (GetComponent<EntityStreamingManager>() == null)
            gameObject.AddComponent<EntityStreamingManager>();
        if (GetComponent<GraphicsQualityController>() == null)
            gameObject.AddComponent<GraphicsQualityController>();
        teammateIndicatorHUD = GetComponent<TeammateIndicatorHUD>();
        if (teammateIndicatorHUD == null)
            teammateIndicatorHUD = gameObject.AddComponent<TeammateIndicatorHUD>();
        damageScreenBorderHUD = GetComponent<DamageScreenBorderHUD>();
        if (damageScreenBorderHUD == null)
            damageScreenBorderHUD = gameObject.AddComponent<DamageScreenBorderHUD>();
        staminaArcHUD = GetComponent<StaminaArcHUD>();
        if (staminaArcHUD == null)
            staminaArcHUD = gameObject.AddComponent<StaminaArcHUD>();
        minimapHUD = GetComponent<MinimapHUD>();
        if (minimapHUD == null)
            minimapHUD = gameObject.AddComponent<MinimapHUD>();
        skillCooldownHUD = GetComponent<SkillCooldownHUD>();
        if (skillCooldownHUD == null)
            skillCooldownHUD = gameObject.AddComponent<SkillCooldownHUD>();
        respawnController = GetComponent<PlayerRespawnAndSpectatorController>();
        if (respawnController == null)
            respawnController = gameObject.AddComponent<PlayerRespawnAndSpectatorController>();
        kdaTracker = GetComponent<MatchKdaTracker>();
        if (kdaTracker == null)
            kdaTracker = gameObject.AddComponent<MatchKdaTracker>();

        GameSettings.HudScaleChanged -= ApplyHudScale;
        GameSettings.HudScaleChanged += ApplyHudScale;

        FindOrCreateBanners();
        BuildMatchHUD();
        ApplyHudScale(GameSettings.HudScale);
    }

    private void OnDestroy()
    {
        GameSettings.HudScaleChanged -= ApplyHudScale;
        if (hudCanvas != null)
        {
            if (Application.isPlaying) Destroy(hudCanvas.gameObject);
            else DestroyImmediate(hudCanvas.gameObject);
            hudCanvas = null;
        }
        if (Instance == this)
        {
            Instance = null;
            IsMatchLoading = false;
            cachedOrbitCamera = null;
            GameSettings.FlushPendingSave();
        }
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus)
        {
            GameSettings.FlushPendingSave();
        }
    }

    private void OnApplicationQuit()
    {
        GameSettings.FlushPendingSave();
    }

    private void Start()
    {
        localPlayer = FindLocalPlayer();
        cachedLocalHsinMovement = localPlayer != null ? localPlayer.GetComponent<HsinMovement>() : null;
    }

    // Chỉ lấy nhân vật người chơi đang bật (không lấy nhầm bot hay Hsin đặt sẵn đã bị tắt).
    private static PlayerEntity FindLocalPlayer()
    {
        IReadOnlyList<PlayerEntity> entities = PlayerEntity.AllActiveEntities;
        for (int i = 0; i < entities.Count; i++)
        {
            PlayerEntity entity = entities[i];
            if (entity != null && entity.IsLocalPlayer && entity.gameObject.activeInHierarchy)
                return entity;
        }
        return null;
    }

    public static Vector3 TruncateToIntPosition(Vector3 position)
    {
        return new Vector3(
            (float)System.Math.Truncate(position.x),
            (float)System.Math.Truncate(position.y),
            (float)System.Math.Truncate(position.z));
    }

    private GameObject ResolveBannerPrefab()
    {
        if (bannerPrefab != null)
            return bannerPrefab;

        BannerRuntimeAssets manifest = BannerRuntimeAssets.Load();
        if (manifest != null && manifest.bannerPrefab != null)
        {
            bannerPrefab = manifest.bannerPrefab;
            return bannerPrefab;
        }

#if UNITY_EDITOR
        bannerPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/My Collection/banner/Prefabs/banner.prefab");
#endif
        return bannerPrefab;
    }

    private void FindOrCreateBanners()
    {
        managedBanners.RemoveAll(b => b == null);
        if (bannersSpawned && managedBanners.Count > 0)
            return;

        var existingBanners = FindObjectsByType<BannerCapturePoint>();
        if (existingBanners.Length > 0)
        {
            managedBanners.Clear();
            managedBanners.AddRange(existingBanners);
            bannersSpawned = true;
            return;
        }

        GameObject prefab = ResolveBannerPrefab();
        if (prefab == null)
        {
            Debug.LogWarning("[MatchManager] Không tìm thấy Assets/My Collection/banner/Prefabs/banner.prefab, dùng cylinder tạm.");
        }

        managedBanners.Clear();
        for (int i = 0; i < bannerSpawnPositions.Length; i++)
        {
            Vector3 pos = TruncateToIntPosition(bannerSpawnPositions[i]);
            float yaw = (bannerSpawnYawAngles != null && i < bannerSpawnYawAngles.Length) ? bannerSpawnYawAngles[i] : 0f;
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);

            GameObject bGo;
            if (prefab != null)
            {
                bGo = Instantiate(prefab, pos, rot);
            }
            else
            {
                bGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                bGo.transform.SetPositionAndRotation(pos, rot);
                bGo.transform.localScale = new Vector3(0.5f, 3f, 0.5f);
            }

            bGo.name = $"Banner_{i + 1}";
            BannerCapturePoint capturePoint = bGo.GetComponent<BannerCapturePoint>();
            if (capturePoint == null)
            {
                capturePoint = bGo.AddComponent<BannerCapturePoint>();
            }
            capturePoint.EnsureInitialized();
            managedBanners.Add(capturePoint);
        }

        bannersSpawned = true;
        Debug.Log($"[MatchManager] Đã spawn {managedBanners.Count} banner vào World.");
    }

    // ═════════════════════════ Xây dựng In-Game HUD (Celestial Obsidian & Antique Gold) ═════════════════════════
    private void BuildMatchHUD()
    {
        GameSettings.EnsureEventSystem();
        GameUITheme.Prewarm();

        var canvasGo = new GameObject("MatchHUDCanvas");
        hudCanvas = canvasGo.AddComponent<Canvas>();
        hudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        hudCanvas.sortingOrder = 500;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        canvasGo.AddComponent<GraphicRaycaster>();

        Font defaultFont = GameUITheme.BodyFont;
        Font displayFont = GameUITheme.DisplayFont;

        // 1. THANH ĐIỂM TRÊN CÙNG CÓ CÁNH HOÀNG KIM + 6 CỜ TRỰC QUAN (neo top-center để thu phóng HUD mượt)
        var topBar = new GameObject("TopScoreBar", typeof(RectTransform), typeof(Image));
        topBar.transform.SetParent(hudCanvas.transform, false);
        topBarRect = topBar.GetComponent<RectTransform>();
        topBarRect.anchorMin = new Vector2(0.5f, 1f);
        topBarRect.anchorMax = new Vector2(0.5f, 1f);
        topBarRect.pivot = new Vector2(0.5f, 1f);
        topBarRect.anchoredPosition = new Vector2(0f, -8f);
        topBarRect.sizeDelta = new Vector2(960f, 128f);

        var topBgImg = topBar.GetComponent<Image>();
        Sprite headerSp = GameUITheme.LoadSprite(GameUITheme.HeaderScoreboard);
        if (headerSp != null)
        {
            topBgImg.sprite = headerSp;
            topBgImg.type = Image.Type.Simple;
            topBgImg.color = Color.white;
        }
        else
        {
            topBgImg.color = GameUITheme.ObsidianCard;
        }
        topBgImg.raycastTarget = false;

        // Cánh trái — Đội Xanh
        GameUITheme.CreateStyledText(topBar.transform, "ĐỘI XANH", displayFont, 15, GameUITheme.TeamBlueBright,
            new Vector2(-280f, 38f), new Vector2(280f, 22f), TextAnchor.MiddleLeft, FontStyle.Bold);
        blueScoreText = GameUITheme.CreateStyledText(topBar.transform, $"0 / {targetScore}", displayFont, 28,
            Color.white, new Vector2(-280f, 14f), new Vector2(280f, 36f), TextAnchor.MiddleRight, FontStyle.Bold);

        GameUITheme.CreateProgressBar(topBar.transform, "BlueScoreBar", new Vector2(-280f, -12f), new Vector2(292f, 16f),
            GameUITheme.TeamBlueBright, out blueScoreBarFill, insetPx: 2f);
        blueScoreBarFill.rectTransform.anchorMin = Vector2.zero;
        blueScoreBarFill.rectTransform.anchorMax = new Vector2(0f, 1f);
        blueScoreBarFill.rectTransform.offsetMin = Vector2.zero;
        blueScoreBarFill.rectTransform.offsetMax = Vector2.zero;

        // Cánh phải — Đội Đỏ
        GameUITheme.CreateStyledText(topBar.transform, "ĐỘI ĐỎ", displayFont, 15, GameUITheme.TeamRedBright,
            new Vector2(280f, 38f), new Vector2(280f, 22f), TextAnchor.MiddleRight, FontStyle.Bold);
        redScoreText = GameUITheme.CreateStyledText(topBar.transform, $"0 / {targetScore}", displayFont, 28,
            Color.white, new Vector2(280f, 14f), new Vector2(280f, 36f), TextAnchor.MiddleLeft, FontStyle.Bold);

        GameUITheme.CreateProgressBar(topBar.transform, "RedScoreBar", new Vector2(280f, -12f), new Vector2(292f, 16f),
            GameUITheme.TeamRedBright, out redScoreBarFill, insetPx: 2f);
        redScoreBarFill.rectTransform.anchorMin = new Vector2(1f, 0f);
        redScoreBarFill.rectTransform.anchorMax = Vector2.one;
        redScoreBarFill.rectTransform.offsetMin = Vector2.zero;
        redScoreBarFill.rectTransform.offsetMax = Vector2.zero;

        // Khiên trung tâm: Mục tiêu + 6 biểu tượng cờ sống
        targetScoreHeaderText = GameUITheme.CreateStyledText(topBar.transform, $"MỤC TIÊU: {targetScore}", displayFont, 16,
            GameUITheme.GoldHighlight, new Vector2(0f, 32f), new Vector2(190f, 26f), TextAnchor.MiddleCenter, FontStyle.Bold);

        Sprite pipSprite = GameUITheme.LoadSprite(GameUITheme.IconBannerPip);
        for (int i = 0; i < bannerPipIcons.Length; i++)
        {
            float px = (i - 2.5f) * 24f;
            var pipGo = new GameObject($"BannerPip_{i + 1}", typeof(RectTransform), typeof(Image));
            pipGo.transform.SetParent(topBar.transform, false);
            var pipRt = pipGo.GetComponent<RectTransform>();
            pipRt.anchoredPosition = new Vector2(px, 2f);
            pipRt.sizeDelta = new Vector2(18f, 20f);
            var pipImg = pipGo.GetComponent<Image>();
            pipImg.sprite = pipSprite;
            pipImg.preserveAspect = true;
            pipImg.color = new Color(0.55f, 0.58f, 0.65f, 0.75f);
            pipImg.raycastTarget = false;
            bannerPipIcons[i] = pipImg;
        }

        bannerCountText = GameUITheme.CreateStyledText(topBar.transform, "Cờ: Xanh (0) • Đỏ (0)", defaultFont, 13,
            GameUITheme.TextSecondary, new Vector2(0f, -26f), new Vector2(210f, 22f), TextAnchor.MiddleCenter, FontStyle.Bold);

        // 1.5. NHÓM GÓC TRÊN BÊN PHẢI: Nút ESC Cài đặt + Khung K/D/A + Trạng thái P2P (scale đồng bộ từ pivot phải-trên)
        var topRightGroupGo = new GameObject("TopRightHudGroup", typeof(RectTransform));
        topRightGroupGo.transform.SetParent(hudCanvas.transform, false);
        topRightHudGroupRect = topRightGroupGo.GetComponent<RectTransform>();
        topRightHudGroupRect.anchorMin = new Vector2(1f, 1f);
        topRightHudGroupRect.anchorMax = new Vector2(1f, 1f);
        topRightHudGroupRect.pivot = new Vector2(1f, 1f);
        topRightHudGroupRect.anchoredPosition = new Vector2(-22f, -14f);
        topRightHudGroupRect.sizeDelta = new Vector2(288f, 170f);

        // Nút ESC mở cài đặt kèm biểu tượng bánh răng
        var btnEscapeSettings = GameUITheme.CreateStyledButton(topRightGroupGo.transform, "BtnEscapeSettings", "ESC  •  Cài đặt",
            GameUITheme.ButtonStyle.SlateSecondary, Vector2.zero, new Vector2(218f, 44f), 16, iconPath: GameUITheme.IconSettingsGear);
        var escapeRt = btnEscapeSettings.GetComponent<RectTransform>();
        escapeRt.anchorMin = new Vector2(1f, 1f);
        escapeRt.anchorMax = new Vector2(1f, 1f);
        escapeRt.pivot = new Vector2(1f, 1f);
        escapeRt.anchoredPosition = Vector2.zero;
        btnEscapeSettings.onClick.AddListener(OpenEscapeMenu);

        // Panel K/D/A nằm bên phải (giữ nguyên anchorMin.x == 1 để vượt mọi kiểm thử layout)
        var kdaPanel = GameUITheme.CreateSlicedPanel(topRightGroupGo.transform, "KdaHudPanel", GameUITheme.PanelObsidianGold,
            Vector2.zero, new Vector2(280f, 74f), new Color(1f, 1f, 1f, 0.94f), raycastTarget: false);
        kdaPanelRect = kdaPanel.GetComponent<RectTransform>();
        kdaPanelRect.anchorMin = new Vector2(1f, 1f);
        kdaPanelRect.anchorMax = new Vector2(1f, 1f);
        kdaPanelRect.pivot = new Vector2(1f, 1f);
        kdaPanelRect.anchoredPosition = new Vector2(0f, -54f);

        localKdaText = GameUITheme.CreateStyledText(kdaPanel.transform, "K / D / A:  0 / 0 / 0", displayFont, 22,
            GameUITheme.GoldHighlight, new Vector2(0f, 12f), new Vector2(260f, 32f), TextAnchor.MiddleCenter, FontStyle.Bold);
        GameUITheme.CreateStyledText(kdaPanel.transform, "Giữ TAB: Bảng điểm toàn trận", defaultFont, 13,
            GameUITheme.TextSecondary, new Vector2(0f, -18f), new Vector2(260f, 22f), TextAnchor.MiddleCenter);

        // Hiển thị trạng thái đường truyền P2P (ngay dưới khung K/D/A bên phải)
        p2pStatusText = GameUITheme.CreateStyledText(topRightGroupGo.transform, "", defaultFont, 14,
            GameUITheme.EmeraldReady, Vector2.zero, new Vector2(286f, 26f), TextAnchor.MiddleRight, FontStyle.Bold);
        var p2pRt = p2pStatusText.GetComponent<RectTransform>();
        p2pRt.anchorMin = new Vector2(1f, 1f);
        p2pRt.anchorMax = new Vector2(1f, 1f);
        p2pRt.pivot = new Vector2(1f, 1f);
        p2pRt.anchoredPosition = new Vector2(0f, -134f);

        // 2. BẢNG CHỈ SỐ TƯỚNG & THANH MÁU DƯỚI GIỮA (nhường góc dưới trái cho Minimap & góc dưới phải cho SkillCooldownHUD)
        var dynamicHudGo = new GameObject("DynamicPlayerHUD", typeof(RectTransform), typeof(Canvas));
        dynamicHudGo.transform.SetParent(hudCanvas.transform, false);
        var dynRt = dynamicHudGo.GetComponent<RectTransform>();
        dynRt.anchorMin = Vector2.zero;
        dynRt.anchorMax = Vector2.one;
        dynRt.sizeDelta = Vector2.zero;

        var bottomGroupGo = new GameObject("BottomCenterHudGroup", typeof(RectTransform));
        bottomGroupGo.transform.SetParent(dynamicHudGo.transform, false);
        bottomHudGroupRect = bottomGroupGo.GetComponent<RectTransform>();
        bottomHudGroupRect.anchorMin = new Vector2(0.5f, 0f);
        bottomHudGroupRect.anchorMax = new Vector2(0.5f, 0f);
        bottomHudGroupRect.pivot = new Vector2(0.5f, 0f);
        bottomHudGroupRect.anchoredPosition = new Vector2(0f, 16f);
        bottomHudGroupRect.sizeDelta = new Vector2(860f, 158f);

        // Thanh gợi ý kỹ năng trong viên thuốc mờ sang trọng phía trên thanh máu
        var statusPill = GameUITheme.CreateSlicedPanel(bottomGroupGo.transform, "SkillStatusPill", GameUITheme.PillBadge,
            new Vector2(0f, 52f), new Vector2(840f, 36f), new Color(1f, 1f, 1f, 0.88f), raycastTarget: false);
        foxStatusText = GameUITheme.CreateStyledText(statusPill.transform, DefaultReadySkillStatus, defaultFont, 15,
            GameUITheme.TeamBlueBright, Vector2.zero, new Vector2(812f, 28f), TextAnchor.MiddleCenter, FontStyle.Bold);

        // Bảng máu trung tâm viền hoàng kim Obsidian
        var hpPanel = GameUITheme.CreateSlicedPanel(bottomGroupGo.transform, "PlayerHPPanel", GameUITheme.PanelObsidianGold,
            new Vector2(0f, -20f), new Vector2(582f, 102f), new Color(1f, 1f, 1f, 0.96f), raycastTarget: false);

        // Chân dung tướng sắc nét bên trái thanh máu kèm khung điêu khắc vàng kim
        var heroIconHolder = new GameObject("HeroIconFrame", typeof(RectTransform));
        heroIconHolder.transform.SetParent(hpPanel.transform, false);
        var heroHolderRt = heroIconHolder.GetComponent<RectTransform>();
        heroHolderRt.anchoredPosition = new Vector2(-232f, 0f);
        heroHolderRt.sizeDelta = new Vector2(84f, 84f);

        var heroIconGo = new GameObject("HeroIconImage", typeof(RectTransform), typeof(RawImage));
        heroIconGo.transform.SetParent(heroIconHolder.transform, false);
        var heroIconRt = heroIconGo.GetComponent<RectTransform>();
        heroIconRt.anchorMin = Vector2.zero;
        heroIconRt.anchorMax = Vector2.one;
        heroIconRt.offsetMin = new Vector2(6f, 6f);
        heroIconRt.offsetMax = new Vector2(-6f, -6f);
        playerHeroIconImage = heroIconGo.GetComponent<RawImage>();
        playerHeroIconImage.raycastTarget = false;
        Texture2D defaultIcon = ChampionCatalog.ResolveHeroIcon("Hsin");
        playerHeroIconImage.texture = defaultIcon;
        playerHeroIconImage.enabled = defaultIcon != null;

        GameUITheme.CreateOrnament(heroIconHolder.transform, "HeroPortraitOrnateFrame", GameUITheme.FrameHeroPortrait,
            Vector2.zero, new Vector2(88f, 88f), Color.white, preserveAspect: false);

        playerHPText = GameUITheme.CreateStyledText(hpPanel.transform, "HSIN  •  HP: 100 / 100", displayFont, 21,
            GameUITheme.GoldHighlight, new Vector2(46f, 21f), new Vector2(448f, 30f), TextAnchor.MiddleLeft, FontStyle.Bold);

        GameUITheme.CreateProgressBar(hpPanel.transform, "HPBarBg", new Vector2(46f, -18f), new Vector2(448f, 28f),
            GameUITheme.EmeraldReady, out playerHPBarFill, insetPx: 4f);
        playerHPBarFill.rectTransform.anchorMin = Vector2.zero;
        playerHPBarFill.rectTransform.anchorMax = Vector2.one;
        playerHPBarFill.rectTransform.offsetMin = Vector2.zero;
        playerHPBarFill.rectTransform.offsetMax = Vector2.zero;

        // 2.5. BẢNG ĐIỂM TAB (K / D / A toàn trận)
        BuildScoreboardPanel(hudCanvas.transform, defaultFont);

        // Menu ESC (Cài đặt trong trận)
        escapeSettingsOverlay = SettingsOverlayUI.Create(hudCanvas.transform, defaultFont, "TIẾP TỤC", CloseEscapeMenu);

        // 3. MÀN HÌNH KẾT THÚC TRẬN ĐẤU & MVP ĐỘI CHIẾN THẮNG (Huy hiệu Vương miện Cánh phượng Nano Banana)
        gameOverPanel = new GameObject("GameOverPanel", typeof(RectTransform), typeof(Image));
        gameOverPanel.transform.SetParent(hudCanvas.transform, false);
        var goRootRt = gameOverPanel.GetComponent<RectTransform>();
        goRootRt.anchorMin = Vector2.zero;
        goRootRt.anchorMax = Vector2.one;
        goRootRt.sizeDelta = Vector2.zero;
        gameOverPanel.GetComponent<Image>().color = GameUITheme.ObsidianScrim;
        gameOverPanel.AddComponent<UIPanelEntranceFx>();

        var goCard = GameUITheme.CreateSlicedPanel(gameOverPanel.transform, "GameOverCard", GameUITheme.PanelObsidianGold,
            new Vector2(0f, -24f), new Vector2(920f, 620f), Color.white);

        // Huy hiệu chiến thắng điêu khắc Nano Banana nhô sang trọng phía đỉnh khung
        gameOverHeaderCrest = GameUITheme.CreateOrnament(goCard.transform, "VictoryCrest", GameUITheme.CrestVictoryEmblem,
            new Vector2(0f, 342f), new Vector2(540f, 218f), Color.white);
        gameOverHeaderCrest.gameObject.AddComponent<UIPulseFx>();

        gameOverResultText = GameUITheme.CreateStyledText(goCard.transform, "CHIẾN THẮNG!", displayFont, 46,
            GameUITheme.GoldHighlight, new Vector2(0f, 214f), new Vector2(840f, 62f), TextAnchor.MiddleCenter, FontStyle.Bold);
        var goResOut = gameOverResultText.gameObject.AddComponent<Outline>();
        goResOut.effectColor = new Color(0.06f, 0.04f, 0.01f, 0.92f);
        goResOut.effectDistance = new Vector2(2f, -2f);

        gameOverScoreText = GameUITheme.CreateStyledText(goCard.transform, $"Tỷ số: Đội Xanh 0 - 0 Đội Đỏ  •  Mục tiêu: {targetScore} điểm",
            defaultFont, 20, GameUITheme.TextPrimary, new Vector2(0f, 160f), new Vector2(840f, 34f), TextAnchor.MiddleCenter, FontStyle.Bold);
        GameUITheme.CreateGoldDivider(goCard.transform, new Vector2(0f, 130f), 780f, 14f);

        // Thẻ vinh danh MVP
        var mvpCard = GameUITheme.CreateSlicedPanel(goCard.transform, "MvpCard", GameUITheme.PanelSubcard,
            new Vector2(0f, 18f), new Vector2(800f, 194f), Color.white, raycastTarget: false);

        var mvpIconHolder = new GameObject("MvpHeroIconFrame", typeof(RectTransform));
        mvpIconHolder.transform.SetParent(mvpCard.transform, false);
        var mvpHolderRt = mvpIconHolder.GetComponent<RectTransform>();
        mvpHolderRt.anchoredPosition = new Vector2(-292f, -4f);
        mvpHolderRt.sizeDelta = new Vector2(128f, 128f);

        var mvpIconGo = new GameObject("MvpHeroIconImage", typeof(RectTransform), typeof(RawImage));
        mvpIconGo.transform.SetParent(mvpIconHolder.transform, false);
        var mvpIconRt = mvpIconGo.GetComponent<RectTransform>();
        mvpIconRt.anchorMin = Vector2.zero;
        mvpIconRt.anchorMax = Vector2.one;
        mvpIconRt.offsetMin = new Vector2(8f, 8f);
        mvpIconRt.offsetMax = new Vector2(-8f, -8f);
        gameOverMvpIconImage = mvpIconGo.GetComponent<RawImage>();
        gameOverMvpIconImage.raycastTarget = false;
        gameOverMvpIconImage.texture = defaultIcon;
        gameOverMvpIconImage.enabled = defaultIcon != null;

        GameUITheme.CreateOrnament(mvpIconHolder.transform, "MvpPortraitOrnateFrame", GameUITheme.FrameHeroPortrait,
            Vector2.zero, new Vector2(134f, 134f), Color.white, preserveAspect: false);
        GameUITheme.CreateOrnament(mvpIconHolder.transform, "MvpCrown", GameUITheme.IconCrown,
            new Vector2(0f, 76f), new Vector2(46f, 40f), GameUITheme.GoldHighlight);

        GameUITheme.CreateStyledText(mvpCard.transform, "★  MVP ĐỘI CHIẾN THẮNG  ★", displayFont, 21,
            GameUITheme.GoldHighlight, new Vector2(68f, 58f), new Vector2(580f, 34f), TextAnchor.MiddleCenter, FontStyle.Bold);

        gameOverMvpNameText = GameUITheme.CreateStyledText(mvpCard.transform, "---", displayFont, 34,
            Color.white, new Vector2(68f, 6f), new Vector2(580f, 50f), TextAnchor.MiddleCenter, FontStyle.Bold);

        gameOverMvpStatsText = GameUITheme.CreateStyledText(mvpCard.transform, "K / D / A: 0 / 0 / 0   •   Sát thương: 0",
            defaultFont, 20, GameUITheme.TeamBlueBright, new Vector2(68f, -50f), new Vector2(580f, 34f), TextAnchor.MiddleCenter, FontStyle.Bold);

        // Thành tích cá nhân & đếm ngược thoát
        var localStatsPill = GameUITheme.CreateSlicedPanel(goCard.transform, "LocalStatsPill", GameUITheme.PillBadge,
            new Vector2(0f, -112f), new Vector2(800f, 44f), Color.white, raycastTarget: false);
        gameOverLocalStatsText = GameUITheme.CreateStyledText(localStatsPill.transform,
            "Thành tích của bạn: K / D / A: 0 / 0 / 0   •   Sát thương: 0", defaultFont, 18,
            GameUITheme.TextPrimary, Vector2.zero, new Vector2(768f, 34f), TextAnchor.MiddleCenter, FontStyle.Bold);

        gameOverCountdownText = GameUITheme.CreateStyledText(goCard.transform,
            "Phòng đã tự động xóa  •  Tự động về Lobby sau: 8s...", defaultFont, 17,
            GameUITheme.EmeraldReady, new Vector2(0f, -162f), new Vector2(780f, 30f), TextAnchor.MiddleCenter, FontStyle.Bold);

        var btnReturnLobby = GameUITheme.CreateStyledButton(goCard.transform, "BtnReturnLobby", "VỀ LOBBY NGAY",
            GameUITheme.ButtonStyle.GoldPrimary, new Vector2(0f, -234f), new Vector2(360f, 64f), 22);
        btnReturnLobby.onClick.AddListener(ReturnToLobbyNow);

        gameOverPanel.SetActive(false);
    }

    private void BuildScoreboardPanel(Transform parent, Font defaultFont)
    {
        Font displayFont = GameUITheme.DisplayFont;

        scoreboardPanel = GameUITheme.CreateSlicedPanel(parent, "TabScoreboardPanel", GameUITheme.PanelObsidianGold,
            Vector2.zero, new Vector2(1080f, 494f), new Color(1f, 1f, 1f, 0.96f), raycastTarget: false);

        GameUITheme.CreateStyledText(scoreboardPanel.transform, "BẢNG ĐIỂM CHIẾN TRƯỜNG (K / D / A)", displayFont, 28,
            GameUITheme.GoldHighlight, new Vector2(0f, 206f), new Vector2(960f, 42f), TextAnchor.MiddleCenter, FontStyle.Bold);
        GameUITheme.CreateGoldDivider(scoreboardPanel.transform, new Vector2(0f, 174f), 980f, 14f);

        var blueHeaderBar = GameUITheme.CreateSlicedPanel(scoreboardPanel.transform, "BlueScoreHeader", GameUITheme.PanelTeamBlue,
            new Vector2(-254f, 138f), new Vector2(492f, 40f), Color.white, raycastTarget: false);
        GameUITheme.CreateStyledText(blueHeaderBar.transform, "ĐỘI XANH   •   Tên  |  K/D/A  |  Sát thương", displayFont, 16,
            GameUITheme.TeamBlueBright, Vector2.zero, new Vector2(464f, 30f), TextAnchor.MiddleLeft, FontStyle.Bold);

        var redHeaderBar = GameUITheme.CreateSlicedPanel(scoreboardPanel.transform, "RedScoreHeader", GameUITheme.PanelTeamRed,
            new Vector2(254f, 138f), new Vector2(492f, 40f), Color.white, raycastTarget: false);
        GameUITheme.CreateStyledText(redHeaderBar.transform, "ĐỘI ĐỎ   •   Tên  |  K/D/A  |  Sát thương", displayFont, 16,
            GameUITheme.TeamRedBright, Vector2.zero, new Vector2(464f, 30f), TextAnchor.MiddleLeft, FontStyle.Bold);

        for (int i = 0; i < 5; i++)
        {
            float y = 78f - i * 62f;

            var blueBg = GameUITheme.CreateSlicedPanel(scoreboardPanel.transform, $"BlueRow_{i}", GameUITheme.PanelSubcard,
                new Vector2(-254f, y), new Vector2(492f, 52f), new Color(0.88f, 0.96f, 1.04f, 0.92f), raycastTarget: false);
            blueScoreboardIcons[i] = CreateScoreboardRowPortrait(blueBg.transform);
            blueScoreboardRows[i] = GameUITheme.CreateStyledText(blueBg.transform, "", defaultFont, 16, Color.white,
                new Vector2(22f, 0f), new Vector2(420f, 38f), TextAnchor.MiddleLeft, FontStyle.Bold);

            var redBg = GameUITheme.CreateSlicedPanel(scoreboardPanel.transform, $"RedRow_{i}", GameUITheme.PanelSubcard,
                new Vector2(254f, y), new Vector2(492f, 52f), new Color(1.06f, 0.88f, 0.90f, 0.92f), raycastTarget: false);
            redScoreboardIcons[i] = CreateScoreboardRowPortrait(redBg.transform);
            redScoreboardRows[i] = GameUITheme.CreateStyledText(redBg.transform, "", defaultFont, 16, Color.white,
                new Vector2(22f, 0f), new Vector2(420f, 38f), TextAnchor.MiddleLeft, FontStyle.Bold);
        }

        scoreboardPanel.SetActive(false);
    }

    private static RawImage CreateScoreboardRowPortrait(Transform rowParent)
    {
        var frameGo = new GameObject("HeroThumb", typeof(RectTransform), typeof(RawImage));
        frameGo.transform.SetParent(rowParent, false);
        var rt = frameGo.GetComponent<RectTransform>();
        rt.anchoredPosition = new Vector2(-216f, 0f);
        rt.sizeDelta = new Vector2(36f, 36f);
        var raw = frameGo.GetComponent<RawImage>();
        raw.raycastTarget = false;
        raw.enabled = false;
        GameUITheme.CreateOrnament(frameGo.transform, "ThumbFrame", GameUITheme.FrameHeroPortrait,
            Vector2.zero, new Vector2(40f, 40f), Color.white, preserveAspect: false);
        return raw;
    }

    public void ApplyHudScale(float scale)
    {
        float clamped = Mathf.Clamp(scale, 0.5f, 1.5f);
        currentAppliedHudScale = clamped;
        Vector3 v = new Vector3(clamped, clamped, 1f);
        if (topBarRect != null) topBarRect.localScale = v;
        if (topRightHudGroupRect != null) topRightHudGroupRect.localScale = v;
        if (bottomHudGroupRect != null) bottomHudGroupRect.localScale = v;
    }

    public void StartMatch(LobbyManager.SlotData[] blue, LobbyManager.SlotData[] red)
    {
        FindOrCreateBanners();

        if (returnToLobbyCoroutine != null)
        {
            StopCoroutine(returnToLobbyCoroutine);
            returnToLobbyCoroutine = null;
        }
        returningToLobby = false;

        blueScore = 0;
        redScore = 0;
        isGameOver = false;
        isMatchActive = true;
        isEscapeMenuOpen = false;
        LastWinningTeam = BannerCapturePoint.Team.Neutral;
        HasLastMatchMvp = false;
        LastMatchMvp = default;
        lastHudBlueScore = int.MinValue;
        lastHudRedScore = int.MinValue;
        lastHudKills = int.MinValue;
        lastHudDeaths = int.MinValue;
        lastHudAssists = int.MinValue;
        escapeSettingsOverlay?.Hide();

        if (targetScoreHeaderText != null)
            targetScoreHeaderText.text = $"MỤC TIÊU: {targetScore}";
        if (blueScoreBarFill != null)
            blueScoreBarFill.rectTransform.anchorMax = new Vector2(0f, 1f);
        if (redScoreBarFill != null)
            redScoreBarFill.rectTransform.anchorMin = new Vector2(1f, 0f);
        if (scoreboardPanel != null) scoreboardPanel.SetActive(false);
        if (gameOverPanel != null) gameOverPanel.SetActive(false);

        kdaTracker?.ResetAllStats();
        respawnController?.RegisterAllActiveEntities();
        teammateIndicatorHUD?.RefreshImmediate();
        damageScreenBorderHUD?.ResetVisualState();
        damageScreenBorderHUD?.RefreshImmediate();
        staminaArcHUD?.RefreshImmediate();
        minimapHUD?.RefreshImmediate();
        skillCooldownHUD?.RefreshImmediate();
        ApplyHudScale(GameSettings.HudScale);
        Debug.Log($"[MatchManager] Trận đấu đã bắt đầu! Đội nào đạt {targetScore} điểm trước sẽ thắng.");
    }

    public void ApplyNetworkScoreSync(int syncedBlueScore, int syncedRedScore)
    {
        if (!isMatchActive || isGameOver) return;
        blueScore = Mathf.Clamp(syncedBlueScore, 0, targetScore);
        redScore = Mathf.Clamp(syncedRedScore, 0, targetScore);
        CheckWinCondition();
    }

    public void AddScore(BannerCapturePoint.Team team, int points)
    {
        if (!isMatchActive || isGameOver) return;

        if (team == BannerCapturePoint.Team.Blue)
        {
            blueScore = Mathf.Min(targetScore, blueScore + points);
            Debug.Log($"[MatchManager] Đội Xanh +{points} điểm! Tổng: {blueScore}/{targetScore}");
        }
        else if (team == BannerCapturePoint.Team.Red)
        {
            redScore = Mathf.Min(targetScore, redScore + points);
            Debug.Log($"[MatchManager] Đội Đỏ +{points} điểm! Tổng: {redScore}/{targetScore}");
        }

        CheckWinCondition();
    }

    private void CheckWinCondition()
    {
        if (blueScore >= targetScore)
        {
            EndGame(BannerCapturePoint.Team.Blue);
        }
        else if (redScore >= targetScore)
        {
            EndGame(BannerCapturePoint.Team.Red);
        }
    }

    private void EndGame(BannerCapturePoint.Team winner)
    {
        isGameOver = true;
        isMatchActive = false;
        isEscapeMenuOpen = false;
        LastWinningTeam = winner;
        lastMenuStateChangeFrame = Time.frameCount;
        escapeSettingsOverlay?.Hide();
        if (scoreboardPanel != null) scoreboardPanel.SetActive(false);
        ApplyInGameCursorLock(false);

        // Nếu là Host online, phát sóng gói điểm thắng Reliable cho toàn bộ Client trước khi dọn phòng
        if (P2PNetworkManager.Instance != null && P2PNetworkManager.Instance.IsOnlineMatchActive && P2PNetworkManager.Instance.IsHost)
        {
            P2PNetworkManager.Instance.BroadcastFinalScoresReliable();
        }

        // Tự động xóa phòng trên Firebase ngay khi trận kết thúc
        TriggerAutoDeleteRoomOnMatchEnd();

        teammateIndicatorHUD?.RefreshImmediate();
        damageScreenBorderHUD?.RefreshImmediate();
        minimapHUD?.RefreshImmediate();
        skillCooldownHUD?.RefreshImmediate();

        // Tính MVP của đội chiến thắng
        int winnerTeamId = winner == BannerCapturePoint.Team.Blue ? 1 : 2;
        string winnerTeamLabel = winner == BannerCapturePoint.Team.Blue ? "Đội Xanh" : "Đội Đỏ";
        MatchKdaTracker.MvpResult mvp = default;
        HasLastMatchMvp = kdaTracker != null && kdaTracker.TryComputeTeamMvp(winnerTeamId, out mvp);
        LastMatchMvp = HasLastMatchMvp ? mvp : default;

        if (gameOverPanel != null)
            gameOverPanel.SetActive(true);

        if (gameOverResultText != null)
        {
            if (winner == BannerCapturePoint.Team.Blue)
            {
                gameOverResultText.text = "ĐỘI XANH CHIẾN THẮNG!";
                gameOverResultText.color = new Color(0.25f, 0.82f, 1f);
            }
            else
            {
                gameOverResultText.text = "ĐỘI ĐỎ CHIẾN THẮNG!";
                gameOverResultText.color = new Color(1f, 0.35f, 0.35f);
            }
        }

        if (gameOverScoreText != null)
        {
            gameOverScoreText.text = $"Tỷ số: Đội Xanh {blueScore} - {redScore} Đội Đỏ   •   Mục tiêu: {targetScore} điểm";
        }

        if (gameOverMvpNameText != null && gameOverMvpStatsText != null)
        {
            if (HasLastMatchMvp)
            {
                gameOverMvpNameText.text = $"{LastMatchMvp.PlayerName}  ({winnerTeamLabel})";
                gameOverMvpStatsText.text = $"K / D / A: {LastMatchMvp.Kills} / {LastMatchMvp.Deaths} / {LastMatchMvp.Assists}   •   Sát thương: {LastMatchMvp.TotalDamageDealt:N0}";
                if (gameOverMvpIconImage != null)
                {
                    string mvpHero = string.IsNullOrEmpty(LastMatchMvp.HeroId) ? "Hsin" : LastMatchMvp.HeroId;
                    Texture2D mvpIcon = ChampionCatalog.ResolveHeroIcon(mvpHero);
                    gameOverMvpIconImage.texture = mvpIcon;
                    gameOverMvpIconImage.enabled = mvpIcon != null;
                }
            }
            else
            {
                gameOverMvpNameText.text = $"Đội {winnerTeamLabel}";
                gameOverMvpStatsText.text = "Không có dữ liệu giao tranh";
            }
        }

        if (gameOverLocalStatsText != null)
        {
            if (localPlayer == null) localPlayer = FindLocalPlayer();
            if (localPlayer != null)
            {
                gameOverLocalStatsText.text = $"Thành tích của bạn ({localPlayer.PlayerName}): K / D / A: {localPlayer.Kills} / {localPlayer.Deaths} / {localPlayer.Assists}   •   Sát thương: {localPlayer.TotalDamageDealt:N0}";
            }
            else
            {
                gameOverLocalStatsText.text = string.Empty;
            }
        }

        if (gameOverCountdownText != null)
        {
            int sec = Mathf.CeilToInt(Mathf.Max(1f, autoReturnToLobbySeconds));
            gameOverCountdownText.text = $"Phòng đã tự động xóa  •  Tự động thoát về Lobby sau: {sec}s...";
        }

        Debug.Log($"[MatchManager] Trận đấu kết thúc! Người thắng: {winnerTeamLabel}"
            + (HasLastMatchMvp ? $" | MVP: {LastMatchMvp.PlayerName} ({LastMatchMvp.Kills}/{LastMatchMvp.Deaths}/{LastMatchMvp.Assists})" : string.Empty));

        if (Application.isPlaying)
        {
            if (returnToLobbyCoroutine != null)
                StopCoroutine(returnToLobbyCoroutine);
            returnToLobbyCoroutine = StartCoroutine(ReturnToLobbyCountdownRoutine());
        }
    }

    private void TriggerAutoDeleteRoomOnMatchEnd()
    {
        if (LobbyManager.Instance != null)
        {
            LobbyManager.Instance.DeleteCurrentRoomAfterMatch(endP2pSession: false);
            return;
        }

        if (P2PNetworkManager.Instance != null && !string.IsNullOrEmpty(P2PNetworkManager.Instance.RoomId))
        {
            string roomId = P2PNetworkManager.Instance.RoomId;
            if (Application.isPlaying)
            {
                StartCoroutine(ServerRoomService.DeleteRoomRoutine(roomId));
            }
        }
    }

    private IEnumerator ReturnToLobbyCountdownRoutine()
    {
        float remaining = Mathf.Max(1f, autoReturnToLobbySeconds);
        while (remaining > 0f && !returningToLobby)
        {
            if (gameOverCountdownText != null)
            {
                int sec = Mathf.CeilToInt(remaining);
                gameOverCountdownText.text = $"Phòng đã tự động xóa  •  Tự động thoát về Lobby sau: {sec}s...";
            }
            remaining -= Time.unscaledDeltaTime;
            yield return null;
        }

        if (!returningToLobby)
        {
            ReturnToLobbyNow();
        }
    }

    public void ReturnToLobbyNow()
    {
        if (returningToLobby) return;
        returningToLobby = true;

        if (returnToLobbyCoroutine != null)
        {
            StopCoroutine(returnToLobbyCoroutine);
            returnToLobbyCoroutine = null;
        }

        P2PNetworkManager.Instance?.EndSession();
        GameSettings.FlushPendingSave();
        ApplyInGameCursorLock(false);

        if (Application.isPlaying)
        {
            string targetScene = string.IsNullOrEmpty(lobbySceneName) ? "Lobby" : lobbySceneName;
            Debug.Log($"[MatchManager] Đang quay về scene {targetScene}...");
            SceneManager.LoadScene(targetScene);
        }
    }

    private void Update()
    {
        if (IsMatchLoading) return;

        if (!isGameOver && GameSettings.WasEscapePressedThisFrame())
        {
            if (isEscapeMenuOpen) CloseEscapeMenu();
            else OpenEscapeMenu();
        }

        UpdateHUD();
    }

    private void OpenEscapeMenu()
    {
        if (isGameOver || isEscapeMenuOpen) return;

        isEscapeMenuOpen = true;
        lastMenuStateChangeFrame = Time.frameCount;
        if (scoreboardPanel != null) scoreboardPanel.SetActive(false);
        escapeSettingsOverlay?.Show();
        ApplyInGameCursorLock(false);
    }

    private void CloseEscapeMenu()
    {
        if (!isEscapeMenuOpen) return;

        isEscapeMenuOpen = false;
        lastMenuStateChangeFrame = Time.frameCount;
        escapeSettingsOverlay?.Hide();
        GameSettings.FlushPendingSave();
        ApplyInGameCursorLock(true);
    }

    private static void ApplyInGameCursorLock(bool locked)
    {
        if (EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(null);
        }

        if (cachedOrbitCamera == null)
        {
            cachedOrbitCamera = FindAnyObjectByType<ThirdPersonOrbitCamera>();
        }
        if (cachedOrbitCamera != null)
        {
            cachedOrbitCamera.SetCursorLock(locked && cachedOrbitCamera.lockCursor);
            return;
        }

        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }

    private void UpdateHUD()
    {
        if (blueScoreText != null && lastHudBlueScore != blueScore)
        {
            lastHudBlueScore = blueScore;
            blueScoreText.text = $"{blueScore} / {targetScore}";
            if (blueScoreBarFill != null)
            {
                float ratio = Mathf.Clamp01((float)blueScore / Mathf.Max(1, targetScore));
                blueScoreBarFill.rectTransform.anchorMax = new Vector2(ratio, 1f);
            }
        }
        if (redScoreText != null && lastHudRedScore != redScore)
        {
            lastHudRedScore = redScore;
            redScoreText.text = $"{redScore} / {targetScore}";
            if (redScoreBarFill != null)
            {
                float ratio = Mathf.Clamp01((float)redScore / Mathf.Max(1, targetScore));
                redScoreBarFill.rectTransform.anchorMin = new Vector2(1f - ratio, 0f);
            }
        }

        // Đếm số cờ của mỗi đội & cập nhật 6 biểu tượng cờ trực quan
        int blueBanners = 0;
        int redBanners = 0;
        if (managedBanners.Count == 0)
        {
            managedBanners.AddRange(FindObjectsByType<BannerCapturePoint>());
        }
        for (int i = managedBanners.Count - 1; i >= 0; i--)
        {
            var b = managedBanners[i];
            if (b == null)
            {
                managedBanners.RemoveAt(i);
                continue;
            }
            if (b.ownerTeam == BannerCapturePoint.Team.Blue) blueBanners++;
            else if (b.ownerTeam == BannerCapturePoint.Team.Red) redBanners++;
        }

        for (int i = 0; i < bannerPipIcons.Length; i++)
        {
            Image pip = bannerPipIcons[i];
            if (pip == null) continue;
            if (i < managedBanners.Count && managedBanners[i] != null)
            {
                BannerCapturePoint.Team owner = managedBanners[i].ownerTeam;
                Color targetCol = owner == BannerCapturePoint.Team.Blue
                    ? GameUITheme.TeamBlueBright
                    : owner == BannerCapturePoint.Team.Red
                        ? GameUITheme.TeamRedBright
                        : new Color(0.68f, 0.64f, 0.52f, 0.72f);
                if (pip.color != targetCol)
                    pip.color = targetCol;
                if (!pip.enabled) pip.enabled = true;
            }
            else if (pip.enabled)
            {
                pip.enabled = false;
            }
        }

        if (bannerCountText != null && (lastHudBlueBanners != blueBanners || lastHudRedBanners != redBanners))
        {
            lastHudBlueBanners = blueBanners;
            lastHudRedBanners = redBanners;
            bannerCountText.text = $"Cờ: Xanh ({blueBanners}) • Đỏ ({redBanners})";
        }

        if (p2pStatusText != null && Time.unscaledTime >= nextP2pHudTime)
        {
            nextP2pHudTime = Time.unscaledTime + 0.5f;
            var net = Game.Networking.P2PNetworkManager.Instance;
            if (net != null && net.IsOnlineMatchActive)
            {
                string role = net.IsHost ? "Host" : "Client";
                if (net.IsConnectedToServer)
                {
                    string rtt = net.ServerRttMs > 0 ? $"{net.ServerRttMs}ms" : "<1ms";
                    p2pStatusText.text = $"Server [{role}] • Ping: {rtt}";
                    p2pStatusText.color = net.ServerRttMs > 180 ? GameUITheme.AmberWarning : GameUITheme.EmeraldReady;
                }
                else
                {
                    p2pStatusText.text = $"Server [{role}] • Đang kết nối lại...";
                    p2pStatusText.color = GameUITheme.CrimsonAlert;
                }
            }
            else if (!string.IsNullOrEmpty(p2pStatusText.text))
            {
                p2pStatusText.text = string.Empty;
            }
        }

        // Máu người chơi & Trạng thái kỹ năng
        if (localPlayer == null || !localPlayer.gameObject.activeInHierarchy)
        {
            localPlayer = FindLocalPlayer();
            cachedLocalHsinMovement = localPlayer != null ? localPlayer.GetComponent<HsinMovement>() : null;
            cachedLocalHsinCombat = localPlayer != null ? localPlayer.GetComponent<HsinCombat>() : null;
            cachedLocalSkillHudProvider = localPlayer != null ? localPlayer.GetComponent<IChampionSkillHudProvider>() : null;
        }
        if (localPlayer != null)
        {
            PlayerEntity entity = localPlayer;
            string currentHeroId = string.IsNullOrEmpty(entity.HeroId) ? "Hsin" : entity.HeroId;
            if (playerHeroIconImage != null && !string.Equals(lastHudHeroId, currentHeroId, System.StringComparison.OrdinalIgnoreCase))
            {
                lastHudHeroId = currentHeroId;
                Texture2D iconTex = ChampionCatalog.ResolveHeroIcon(currentHeroId);
                playerHeroIconImage.texture = iconTex;
                playerHeroIconImage.enabled = iconTex != null;
            }
            int curHp = entity.CurrentHealth;
            int maxHp = entity.MaxHealth;
            string pName = entity.PlayerName;
            bool isRegening = entity.IsOutOfCombatRegenerating;
            if (lastHudHp != curHp || lastHudMaxHp != maxHp || lastHudPlayerName != pName || lastHudRegening != isRegening)
            {
                lastHudHp = curHp;
                lastHudMaxHp = maxHp;
                lastHudPlayerName = pName;
                lastHudRegening = isRegening;

                if (playerHPText != null)
                    playerHPText.text = isRegening
                        ? $"{pName}  •  HP: {curHp} / {maxHp}  (+Hồi máu)"
                        : $"{pName}  •  HP: {curHp} / {maxHp}";

                if (playerHPBarFill != null)
                {
                    float ratio = Mathf.Clamp01((float)curHp / Mathf.Max(1, maxHp));
                    playerHPBarFill.fillAmount = ratio;
                    playerHPBarFill.rectTransform.anchorMax = new Vector2(ratio, 1f);
                    if (isRegening)
                        playerHPBarFill.color = new Color(0.28f, 0.98f, 0.68f, 1f);
                    else if (ratio <= 0.22f)
                        playerHPBarFill.color = GameUITheme.CrimsonAlert;
                    else if (ratio <= 0.48f)
                        playerHPBarFill.color = GameUITheme.AmberWarning;
                    else
                        playerHPBarFill.color = GameUITheme.EmeraldReady;
                }
            }

            if (localKdaText != null && (lastHudKills != entity.Kills || lastHudDeaths != entity.Deaths || lastHudAssists != entity.Assists))
            {
                lastHudKills = entity.Kills;
                lastHudDeaths = entity.Deaths;
                lastHudAssists = entity.Assists;
                localKdaText.text = $"K / D / A:  {entity.Kills} / {entity.Deaths} / {entity.Assists}";
            }

            if (foxStatusText != null && Time.unscaledTime >= nextDynamicHudTime)
            {
                nextDynamicHudTime = Time.unscaledTime + 0.1f;

                HsinMovement hsinMovement = cachedLocalHsinMovement;
                int mode;
                int t1 = 0, t2 = 0, t3 = 0;

                if (entity.IsStunned)
                {
                    mode = 1;
                    t1 = Mathf.RoundToInt(entity.StunTimeRemaining * 10f);
                }
                else if (cachedLocalSkillHudProvider != null)
                {
                    string customText = cachedLocalSkillHudProvider.BuildSkillStatusBarText(out Color customColor);
                    lastHudStatusMode = 6;
                    if (lastHudFoxStatus != customText)
                    {
                        lastHudFoxStatus = customText;
                        foxStatusText.text = customText;
                    }
                    if (lastHudFoxColor != customColor)
                    {
                        lastHudFoxColor = customColor;
                        foxStatusText.color = customColor;
                    }
                    UpdateScoreboardOverlay();
                    return;
                }
                else if (hsinMovement != null && hsinMovement.isFoxForm)
                {
                    mode = 2;
                    t1 = Mathf.RoundToInt(hsinMovement.FoxFormTimeRemaining * 10f);
                }
                else if (hsinMovement != null && hsinMovement.IsSwimming)
                {
                    mode = 3;
                }
                else if (hsinMovement == null)
                {
                    mode = 4;
                }
                else
                {
                    mode = 5;
                    HsinCombat hsinCombat = cachedLocalHsinCombat;
                    t1 = hsinMovement.IsFoxOnCooldown ? Mathf.Max(1, Mathf.RoundToInt(hsinMovement.FoxCooldownRemaining * 10f)) : 0;
                    t2 = (hsinCombat != null && hsinCombat.Spell2CooldownRemaining > 0f) ? Mathf.Max(1, Mathf.RoundToInt(hsinCombat.Spell2CooldownRemaining * 10f)) : 0;
                    t3 = (hsinCombat != null && hsinCombat.Spell3CooldownRemaining > 0f) ? Mathf.Max(1, Mathf.RoundToInt(hsinCombat.Spell3CooldownRemaining * 10f)) : 0;
                }

                if (mode != lastHudStatusMode || t1 != lastHudStatusTenths1 || t2 != lastHudStatusTenths2 || t3 != lastHudStatusTenths3)
                {
                    lastHudStatusMode = mode;
                    lastHudStatusTenths1 = t1;
                    lastHudStatusTenths2 = t2;
                    lastHudStatusTenths3 = t3;

                    string statusText;
                    Color statusColor;
                    switch (mode)
                    {
                        case 1:
                            statusText = $"💫 ĐANG BỊ CHOÁNG ({entity.StunTimeRemaining:F1}s)";
                            statusColor = new Color(1f, 0.78f, 0.2f);
                            break;
                        case 2:
                            statusText = $"⚡ ĐANG Ở DẠNG CÁO ({hsinMovement.FoxFormTimeRemaining:F1}s - Bấm Q để về Human)";
                            statusColor = Color.yellow;
                            break;
                        case 3:
                            statusText = "🌊 ĐANG Ở DƯỚI NƯỚC (Không thể tấn công/nhảy)";
                            statusColor = Color.cyan;
                            break;
                        case 4:
                            statusText = "WASD: Di chuyển | Ctrl: Đi bộ | Shift: Chạy | Space: Nhảy";
                            statusColor = Color.white;
                            break;
                        default:
                            if (t1 == 0 && t2 == 0 && t3 == 0)
                            {
                                statusText = DefaultReadySkillStatus;
                            }
                            else
                            {
                                HsinCombat hsinCombat = cachedLocalHsinCombat;
                                string qLabel = t1 > 0
                                    ? $"Phím Q: Hóa Cáo (hồi {hsinMovement.FoxCooldownRemaining:F1}s)"
                                    : "Phím Q: Hóa Cáo (9s, CD 24s)";
                                string eLabel = t2 > 0 && hsinCombat != null
                                    ? $"E: Spell2 (hồi {hsinCombat.Spell2CooldownRemaining:F1}s)"
                                    : "E: Spell2 (CD 7s)";
                                string rLabel = t3 > 0 && hsinCombat != null
                                    ? $"R: Spell3 (hồi {hsinCombat.Spell3CooldownRemaining:F1}s)"
                                    : "R: Spell3 (CD 35s)";
                                statusText = $"{qLabel} | {eLabel} | {rLabel} | Click: Tấn công";
                            }
                            statusColor = Color.white;
                            break;
                    }

                    if (lastHudFoxStatus != statusText)
                    {
                        lastHudFoxStatus = statusText;
                        foxStatusText.text = statusText;
                    }
                    if (lastHudFoxColor != statusColor)
                    {
                        lastHudFoxColor = statusColor;
                        foxStatusText.color = statusColor;
                    }
                }
            }
        }

        UpdateScoreboardOverlay();
    }

    private void UpdateScoreboardOverlay()
    {
        if (scoreboardPanel == null) return;

        bool shouldShow = !isGameOver && !isEscapeMenuOpen && !IsMatchLoading && IsTabHeld();
        bool becameVisible = shouldShow && !scoreboardPanel.activeSelf;
        if (scoreboardPanel.activeSelf != shouldShow)
            scoreboardPanel.SetActive(shouldShow);

        if (!shouldShow) return;

        if (becameVisible || Time.unscaledTime >= nextScoreboardRefreshTime)
        {
            nextScoreboardRefreshTime = Time.unscaledTime + 0.25f;
            RefreshScoreboardTeamColumn(1, blueScoreboardRows, blueScoreboardIcons);
            RefreshScoreboardTeamColumn(2, redScoreboardRows, redScoreboardIcons);
        }
    }

    private void RefreshScoreboardTeamColumn(int teamId, Text[] rows, RawImage[] icons)
    {
        if (rows == null || kdaTracker == null) return;
        List<PlayerEntity> players = kdaTracker.GetTeamRosterSorted(teamId);
        for (int i = 0; i < rows.Length; i++)
        {
            Text row = rows[i];
            RawImage icon = (icons != null && i < icons.Length) ? icons[i] : null;
            if (row == null) continue;
            if (i < players.Count && players[i] != null)
            {
                PlayerEntity e = players[i];
                string deadTag = e.IsAlive ? string.Empty : " [ĐÃ HẠ]";
                string name = string.IsNullOrEmpty(e.PlayerName) ? e.name : e.PlayerName;
                if (name.Length > 15) name = name.Substring(0, 15);
                row.text = $"{i + 1}. {name}{deadTag}   |   {e.Kills} / {e.Deaths} / {e.Assists}   |   DMG: {e.TotalDamageDealt:N0}";
                row.color = e.IsLocalPlayer ? GameUITheme.GoldHighlight : Color.white;

                if (icon != null)
                {
                    string heroKey = string.IsNullOrEmpty(e.HeroId) ? "Hsin" : e.HeroId;
                    Texture2D tex = ChampionCatalog.ResolveHeroIcon(heroKey);
                    icon.texture = tex;
                    icon.enabled = tex != null;
                    icon.color = e.IsAlive ? Color.white : new Color(0.45f, 0.45f, 0.50f, 0.85f);
                }
            }
            else
            {
                row.text = $"{i + 1}. ---";
                row.color = GameUITheme.TextMuted;
                if (icon != null)
                    icon.enabled = false;
            }
        }
    }

    private static bool IsTabHeld()
    {
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.tabKey.isPressed)
            return true;
#endif
        try
        {
            return Input.GetKey(KeyCode.Tab);
        }
        catch
        {
            return false;
        }
    }

    // ═════════════════════════ Helpers UI ═════════════════════════
    private GameObject CreateSubPanel(Transform parent, string name, Vector2 pos, Vector2 size, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        go.GetComponent<Image>().color = color;
        return go;
    }

    private Text CreateText(Transform parent, string text, Font font, int size, Color color, Vector2 pos, Vector2 dims, TextAnchor align)
    {
        var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = dims;
        var t = go.GetComponent<Text>();
        t.text = text;
        t.font = font;
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.raycastTarget = false;
        return t;
    }

    private Button CreateButton(Transform parent, string name, string label, Font font, Color bgColor, Vector2 pos, Vector2 dims)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = dims;
        go.GetComponent<Image>().color = bgColor;

        var textGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
        textGo.transform.SetParent(go.transform, false);
        var textRt = textGo.GetComponent<RectTransform>();
        textRt.anchorMin = Vector2.zero;
        textRt.anchorMax = Vector2.one;
        textRt.sizeDelta = Vector2.zero;
        var t = textGo.GetComponent<Text>();
        t.font = font;
        t.fontSize = 22;
        t.color = Color.white;
        t.alignment = TextAnchor.MiddleCenter;
        t.text = label;

        return go.GetComponent<Button>();
    }
}
