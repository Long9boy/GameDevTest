using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Scripting;
using UnityEngine.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Game.AI;
using Game.Champions.Hsin;
using Game.Champions.DrMundo;
using Nakroth15010;
using Game.Entity.Player;
using Game.Networking;
using Game.Patcher;
using Game.Wad;

/// <summary>
/// Quản lý Auto-Update kiểu Liên Minh Huyền Thoại, Đăng nhập/Đăng ký trên Dedicated Server,
/// Phòng chờ Online (10 người), Chọn tướng (5 cột), đồng bộ tải trận (chờ tất cả tải xong hoặc tối đa 60 giây)
/// và truyền tải thời gian thực trong trận hoàn toàn theo mô hình SERVER - CLIENT (WebSocket):
/// 1. Màn hình Patcher Auto-Update: Đối chiếu SHA-256 delta với Server, hot-patch các gói DATA/FINAL/*.wad
///    không cần khởi động lại, hoặc tự cập nhật .exe/DLL và mở lại game.
/// 2. Màn hình Đăng nhập / Đăng ký: Lưu & xác thực tài khoản trên Dedicated Server.
/// 3. Màn hình Sảnh (Menu): Tạo phòng / Nhập ID / Chọn từ danh sách phòng đang chờ trên Server.
/// 4. Phòng chờ & Chọn tướng: Server đẩy snapshot phòng tức thì qua WebSocket (không dùng P2P UDP).
/// 5. Vào trận: Đồng bộ 100% vị trí, chiến đấu, sát thương, hồi sinh, cờ & điểm qua Dedicated Server WebSocket.
/// </summary>
public class LobbyManager : MonoBehaviour
{
    private const string WorldSceneName = "World";
    public const float MaxLoadingWaitSeconds = 60f;
    private const float RoomPollIntervalSeconds = 3.0f;
    private const float HeroPollIntervalSeconds = 2.5f;
    private const float LoadingPollIntervalSeconds = 1.5f;

    public static LobbyManager Instance { get; private set; }

    [System.Serializable]
    public class SlotData
    {
        public bool isOccupied;
        public bool isBot;
        public string uid = "";
        public string playerName = "";
        public int teamId; // 1 = Blue, 2 = Red
        public int hp = 100;
        public int maxHp = 100;
        public string selectedHero = "";
        public bool isLocked;
        public bool isLoaded;
    }

    [Header("Trạng thái Phòng")]
    public string localPlayerName = "Người chơi 1";
    public string currentRoomId = "";
    public SlotData[] blueSlots = new SlotData[5];
    public SlotData[] redSlots = new SlotData[5];

    [Header("Tọa độ Spawn dự phòng (nếu không tìm thấy cờ)")]
    public Vector3[] spawnPoints = new Vector3[]
    {
        new Vector3(-15f, 25f, -10f),
        new Vector3(-25f, 25f, -15f),
        new Vector3( 10f, 25f,  20f),
        new Vector3( 25f, 25f,  15f),
        new Vector3(-40f, 25f,  30f),
        new Vector3( 35f, 25f, -30f),
        new Vector3(-10f, 25f, -40f),
        new Vector3( 20f, 25f, -20f),
        new Vector3(-30f, 25f,  10f),
        new Vector3( 15f, 25f,  35f)
    };

    [Header("Prefabs & Instances")]
    public GameObject botPrefab;

    // UI Canvases & Panels
    private Canvas lobbyCanvas;
    private GameObject patcherPanel;
    private GameObject authPanel;
    private GameObject menuPanel;
    private GameObject roomPanel;
    private GameObject heroSelectPanel;
    private GameObject loadingPanel;
    private Text loadingStatusText;
    private Image loadingProgressFill;
    private Text loadingPercentText;
    private SettingsOverlayUI settingsOverlay;
    private Camera lobbyCamera;

    // Auto-Updater (LoL-style Patcher UI)
    private Text patcherStageText;
    private Text patcherDetailText;
    private Text patcherVersionText;
    private Text patcherReleaseNotesText;
    private Text patcherPercentText;
    private Image patcherProgressFill;
    private InputField patcherServerUrlInput;
    private Button patcherRetryButton;
    private Button patcherSkipButton;
    private bool patcherRunning;
    private Transform heroGridTransform;

    // Auth UI
    private bool authRegisterMode;
    private Text authTitleText;
    private Button authTabLoginBtn;
    private Button authTabRegisterBtn;
    private InputField authUsernameInput;
    private GameObject authDisplayNameGroup;
    private InputField authDisplayNameInput;
    private InputField authPasswordInput;
    private GameObject authConfirmPasswordGroup;
    private InputField authConfirmPasswordInput;
    private Button authSubmitButton;
    private Text authStatusText;
    private bool authRequestBusy;

    // Menu UI
    private Text menuAccountText;
    private InputField roomIdInput;
    private Text menuStatusText;
    private Button btnCreateRoom;
    private Button btnJoinRoom;
    private Button btnRefreshRooms;
    private readonly List<GameObject> roomListRows = new List<GameObject>();
    private Transform roomListContainer;
    private Text roomListEmptyText;
    private Font cachedDefaultFont;

    // Room & Hero UI
    private Text roomInfoText;
    private Text roomP2pStatusText;
    private Button heroSelectButton;
    private Button lockSelectionButton;
    private Text heroSelectHintText;
    private Text heroTimerText;
    private Text heroStatusText;
    private GameObject[] blueSlotRows = new GameObject[5];
    private GameObject[] redSlotRows = new GameObject[5];
    private Text loadingTipText;
    private Image heroTimerBgImage;

    private static readonly string[] LoadingTips =
    {
        "MẸO CHIẾN THUẬT: Mỗi điểm cờ chiếm giữ cộng 10 điểm mỗi 10 giây — kiểm soát từ 4 cờ trở lên để bứt phá!",
        "MẸO DI CHUYỂN: Nhấn Chuột phải để Lướt (Dash) né kỹ năng định hướng; chú ý thanh thể lực vòng cung bên phải!",
        "MẸO GIAO TRANH: Giữ phím TAB trong trận để theo dõi K/D/A và tổng sát thương của cả hai đội.",
        "MẸO HỒI PHỤC: Rời khỏi giao tranh 9 giây để kích hoạt hồi máu tự động về đầy cây.",
        "MẸO TƯỚNG HSIN: Chiêu Q (Hóa Cáo) giúp miễn nhiễm sát thương và lướt vượt địa hình cực nhanh!"
    };

    // Trạng thái mạng & phòng online (Dedicated Server - Client)
    private bool isRoomHost;
    private int localSlotIndex = 0; // 0..4 Blue, 5..9 Red
    private int currentMatchSeed;
    private long currentLoadingStartUtcMs;
    private bool serverRoomSyncActive;
    private Coroutine roomPollCoroutine;
    private bool roomRequestBusy;
    private ServerRoomService.RoomSnapshot latestRoomSnapshot;

    // Cache phục vụ spawn & tải trận
    private Coroutine matchLoadCoroutine;
    private Coroutine idlePreloadCoroutine;
    private bool idlePreloadStarted;
    private WaterSurface cachedWaterSurface;
    private Suimono.Core.SuimonoModule cachedSuimono;
    private ThirdPersonOrbitCamera cachedOrbitCamera;
    private Camera cachedWorldCamera;
    private readonly Dictionary<string, GameObject> championPrefabCache = new Dictionary<string, GameObject>();

    // Trạng thái tăng tốc tải
    private bool loadingTurboActive;
    private ThreadPriority savedBackgroundLoadingPriority = ThreadPriority.BelowNormal;
    private int savedAsyncUploadTimeSlice = 4;
    private int savedAsyncUploadBufferSize = 32;
    private float matchLoadStartTime;
    private float sceneLoadDurationSeconds;

    // Chọn tướng
    private bool matchLoadRequested;
    private bool isLoadingMatch;
    private bool heroSelectionActive;
    private float heroSelectionSecondsRemaining;
    private bool autoLockTriggered;
    private const float HeroSelectionDuration = 30f;
    private const float HeroAutoLockWindow = 3f;
    private static readonly string[] DefaultAvailableHeroes = { "Hsin", "Nakroth", "Dr.Mundo" };
    private string[] resolvedAvailableHeroes;
    private readonly Dictionary<string, GameObject> heroCards = new Dictionary<string, GameObject>();

    private string[] GetAvailableHeroes()
    {
        if (resolvedAvailableHeroes != null && resolvedAvailableHeroes.Length > 0)
            return resolvedAvailableHeroes;

        if (WadContentManager.IsWadModeActive)
        {
            List<string> wadHeroes = WadContentManager.GetAvailableChampionIds();
            if (wadHeroes != null && wadHeroes.Count > 0)
            {
                var ordered = new List<string>(wadHeroes.Count);
                for (int i = 0; i < DefaultAvailableHeroes.Length; i++)
                {
                    string def = DefaultAvailableHeroes[i];
                    for (int j = 0; j < wadHeroes.Count; j++)
                    {
                        if (string.Equals(wadHeroes[j], def, System.StringComparison.OrdinalIgnoreCase))
                        {
                            ordered.Add(wadHeroes[j]);
                            break;
                        }
                    }
                }
                for (int j = 0; j < wadHeroes.Count; j++)
                {
                    bool already = false;
                    for (int k = 0; k < ordered.Count; k++)
                    {
                        if (string.Equals(ordered[k], wadHeroes[j], System.StringComparison.OrdinalIgnoreCase))
                        {
                            already = true;
                            break;
                        }
                    }
                    if (!already) ordered.Add(wadHeroes[j]);
                }
                resolvedAvailableHeroes = ordered.ToArray();
                return resolvedAvailableHeroes;
            }
        }

        resolvedAvailableHeroes = DefaultAvailableHeroes;
        return resolvedAvailableHeroes;
    }

    public int LocalSlotIndex => localSlotIndex;
    public bool IsRoomHost => isRoomHost;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        GameServerConfig.EnsureInitialized();
        InitSlots();
        BuildLobbyUI();

        P2PNetworkManager netMgr = P2PNetworkManager.EnsureInstance();
        netMgr.RoomSnapshotPushed -= HandleServerRoomSnapshotPushed;
        netMgr.RoomSnapshotPushed += HandleServerRoomSnapshotPushed;

        StartAutoUpdateCheck();
    }

    private void StartAutoUpdateCheck()
    {
        if (patcherRunning) return;
        ShowPatcherPanel();
        StartCoroutine(RunAutoUpdateFlowRoutine());
    }

    private IEnumerator RunAutoUpdateFlowRoutine()
    {
        patcherRunning = true;
        if (patcherRetryButton != null) patcherRetryButton.interactable = false;
        if (patcherSkipButton != null) patcherSkipButton.interactable = false;

        GameAutoUpdater.PatchResult finalResult = null;
        yield return GameAutoUpdater.RunAutoUpdateRoutine(
            onProgress: UpdatePatcherProgressUI,
            onCompleted: r => finalResult = r);

        patcherRunning = false;
        if (patcherRetryButton != null) patcherRetryButton.interactable = true;
        if (patcherSkipButton != null) patcherSkipButton.interactable = true;

        if (finalResult != null && finalResult.RestartRequired)
        {
            if (patcherStageText != null)
                patcherStageText.text = "ĐANG ÁP DỤNG CẬP NHẬT & TỰ MỞ LẠI GAME...";
            if (patcherDetailText != null)
                patcherDetailText.text = finalResult.Message;
            yield break;
        }

        if (finalResult != null && finalResult.HotPatchedWads)
        {
            resolvedAvailableHeroes = null;
            championPrefabCache.Clear();
            RebuildHeroSelectCards();
        }

        if (finalResult != null && finalResult.Success)
        {
            if (patcherProgressFill != null)
                patcherProgressFill.rectTransform.anchorMax = new Vector2(1f, 1f);
            if (patcherPercentText != null)
                patcherPercentText.text = "100%";
            yield return new WaitForSecondsRealtime(0.45f);
            ProceedAfterPatcher();
        }
        else
        {
            if (patcherStageText != null)
            {
                patcherStageText.text = "KHÔNG THỂ KẾT NỐI MÁY CHỦ CẬP NHẬT";
                patcherStageText.color = GameUITheme.CrimsonAlert;
            }
            if (patcherDetailText != null)
            {
                patcherDetailText.text = finalResult != null
                    ? finalResult.Message
                    : "Kiểm tra lại địa chỉ Dedicated Server bên dưới rồi bấm 'LƯU & THỬ LẠI'.";
            }
        }
    }

    private void ProceedAfterPatcher()
    {
        if (patcherPanel != null)
            patcherPanel.SetActive(false);

        if (ServerAuthService.CurrentSession != null && ServerAuthService.CurrentSession.isLoggedIn)
        {
            OnAuthSucceeded(ServerAuthService.CurrentSession.displayName);
        }
        else if (ServerAuthService.TryRestoreSavedSessionImmediate())
        {
            OnAuthSucceeded(ServerAuthService.CurrentSession.displayName);
            StartCoroutine(VerifyRestoredSessionInBackground());
        }
        else
        {
            ShowAuthPanel();
        }
    }

    private IEnumerator VerifyRestoredSessionInBackground()
    {
        yield return ServerAuthService.VerifySavedSessionRoutine((verified, invalidated, message) =>
        {
            if (invalidated)
            {
                StopRoomPolling();
                P2PNetworkManager.Instance?.EndSession();
                ShowAuthPanel();
                SetAuthStatus(message, new Color(1f, 0.55f, 0.45f));
                return;
            }

            if (verified && ServerAuthService.CurrentSession != null && ServerAuthService.CurrentSession.isLoggedIn)
            {
                var s = ServerAuthService.CurrentSession;
                localPlayerName = string.IsNullOrWhiteSpace(s.displayName) ? s.username : s.displayName;
                if (menuAccountText != null)
                    menuAccountText.text = $"Tài khoản: {s.displayName} (@{s.username})";
            }
        });
    }

    private void OnDestroy()
    {
        StopRoomPolling();
        SetLoadingTurboMode(false);
        if (P2PNetworkManager.Instance != null)
            P2PNetworkManager.Instance.RoomSnapshotPushed -= HandleServerRoomSnapshotPushed;
        if (Instance == this)
        {
            Instance = null;
            if (isLoadingMatch)
                MatchManager.SetMatchLoading(false);
        }
    }

    private void InitSlots()
    {
        for (int i = 0; i < 5; i++)
        {
            blueSlots[i] = new SlotData { teamId = 1 };
            redSlots[i] = new SlotData { teamId = 2 };
        }
    }

    private SlotData GetSlotByIndex(int idx)
    {
        if (idx < 0 || idx >= 10) return null;
        return idx < 5 ? blueSlots[idx] : redSlots[idx - 5];
    }

    private SlotData LocalHumanSlot => GetSlotByIndex(localSlotIndex);

    private IEnumerable<SlotData> AllSlots()
    {
        foreach (var slot in blueSlots) if (slot != null) yield return slot;
        foreach (var slot in redSlots) if (slot != null) yield return slot;
    }

    // ═════════════════════════ Xây dựng Giao diện (uGUI) ═════════════════════════
    private void BuildLobbyUI()
    {
        var cameraGo = new GameObject("LobbyCamera");
        cameraGo.transform.SetParent(transform, false);
        lobbyCamera = cameraGo.AddComponent<Camera>();
        lobbyCamera.clearFlags = CameraClearFlags.SolidColor;
        lobbyCamera.backgroundColor = new Color(0.025f, 0.035f, 0.05f, 1f);
        lobbyCamera.cullingMask = 0;
        lobbyCamera.useOcclusionCulling = false;
        lobbyCamera.allowHDR = false;
        lobbyCamera.allowMSAA = false;
        lobbyCamera.depth = -100;
        lobbyCamera.targetDisplay = 0;
        lobbyCamera.enabled = true;
        ConfigureUltraLightHdrpCamera(lobbyCamera);

        var canvasGo = new GameObject("LobbyCanvas");
        canvasGo.transform.SetParent(transform, false);
        lobbyCanvas = canvasGo.AddComponent<Canvas>();
        lobbyCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        lobbyCanvas.sortingOrder = 999;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        canvasGo.AddComponent<GraphicRaycaster>();

        var eventSystem = GameSettings.EnsureEventSystem();
        if (eventSystem.transform.parent != transform)
            eventSystem.transform.SetParent(transform, false);

        Font defaultFont = GameUITheme.BodyFont;
        cachedDefaultFont = defaultFont;
        GameUITheme.Prewarm();

        // -1. PATCHER PANEL (Auto-Update kiểu Liên Minh Huyền Thoại — tải delta .wad & core binary)
        patcherPanel = CreateThemedScreen(lobbyCanvas.transform, "PatcherPanel", GameUITheme.BgAuthLobby, new Color(0.03f, 0.05f, 0.09f, 1f));
        CreatePatcherContent(patcherPanel.transform, defaultFont);
        patcherPanel.SetActive(false);

        // 0. AUTH PANEL (Đăng nhập / Đăng ký trên Dedicated Server — Nền Nano Banana + Huy hiệu Hoàng Kim)
        authPanel = CreateThemedScreen(lobbyCanvas.transform, "AuthPanel", GameUITheme.BgAuthLobby, new Color(0.04f, 0.06f, 0.10f, 1f));
        CreateAuthContent(authPanel.transform, defaultFont);
        authPanel.SetActive(false);

        // 1. MENU PANEL (Tạo phòng / Vào phòng / Danh sách phòng trên Dedicated Server)
        menuPanel = CreateThemedScreen(lobbyCanvas.transform, "MenuPanel", GameUITheme.BgAuthLobby, new Color(0.05f, 0.07f, 0.11f, 1f));
        CreateMenuContent(menuPanel.transform, defaultFont);
        menuPanel.SetActive(false);

        // 2. ROOM WAITING PANEL (5v5 Split-Arena + Huy hiệu VS Nano Banana)
        roomPanel = CreateThemedScreen(lobbyCanvas.transform, "RoomPanel", GameUITheme.BgRoomVs, new Color(0.05f, 0.07f, 0.11f, 1f));
        CreateRoomContent(roomPanel.transform, defaultFont);
        roomPanel.SetActive(false);

        // 3. HERO SELECT PANEL (Lưới 5 cột + Thẻ Tướng Viền Hoàng Kim)
        heroSelectPanel = CreateThemedScreen(lobbyCanvas.transform, "HeroSelectPanel", GameUITheme.BgRoomVs, new Color(0.04f, 0.06f, 0.10f, 1f));
        CreateHeroSelectContent(heroSelectPanel.transform, defaultFont);
        heroSelectPanel.SetActive(false);

        // 4. LOADING PANEL (Ảnh Chiến Trường Toàn Cảnh Nano Banana + Thanh Tiến Độ Ánh Kim)
        loadingPanel = CreateThemedScreen(lobbyCanvas.transform, "LoadingPanel", GameUITheme.BgLoadingBattlefield, new Color(0.02f, 0.04f, 0.08f, 1f));
        CreateLoadingContent(loadingPanel.transform, defaultFont);
        loadingPanel.SetActive(false);

        settingsOverlay = SettingsOverlayUI.Create(lobbyCanvas.transform, defaultFont, "ĐÓNG", CloseSettings);
    }

    private GameObject CreateThemedScreen(Transform parent, string name, string bgResourcePath, Color fallbackBg)
    {
        var screen = GameUITheme.CreateFullScreenBackdrop(parent, name, bgResourcePath, fallbackBg, Color.white);
        screen.AddComponent<UIPanelEntranceFx>();
        return screen;
    }

    private void CreateLoadingContent(Transform parent, Font font)
    {
        // Huy hiệu hoàng kim phía trên
        GameUITheme.CreateOrnament(parent, "LoadingCrest", GameUITheme.CrestVictoryEmblem, new Vector2(0f, 430f), new Vector2(360f, 145f), Color.white);

        var title = GameUITheme.CreateStyledText(parent, "CHIẾN TRƯỜNG CHIẾM CỜ", GameUITheme.DisplayFont, 44, GameUITheme.GoldHighlight,
            new Vector2(0f, 326f), new Vector2(960f, 58f), TextAnchor.MiddleCenter, FontStyle.Bold);
        var titleOutline = title.gameObject.AddComponent<Outline>();
        titleOutline.effectColor = new Color(0.08f, 0.05f, 0.01f, 0.92f);
        titleOutline.effectDistance = new Vector2(2f, -2f);

        GameUITheme.CreateGoldDivider(parent, new Vector2(0f, 286f), 540f, 16f);

        // Thanh dock tải trận đặt sát đáy màn hình để khoe trọn bức tranh chiến trường ở giữa
        var dock = GameUITheme.CreateSlicedPanel(parent, "LoadingDock", GameUITheme.PanelObsidianGold,
            new Vector2(0f, -405f), new Vector2(1460f, 176f), new Color(1f, 1f, 1f, 0.94f), raycastTarget: false);

        loadingStatusText = GameUITheme.CreateStyledText(dock.transform, "Đang chuẩn bị chiến trường...", font, 22, GameUITheme.TextPrimary,
            new Vector2(-120f, 44f), new Vector2(1080f, 36f), TextAnchor.MiddleLeft, FontStyle.Bold);

        loadingPercentText = GameUITheme.CreateStyledText(dock.transform, "0%", GameUITheme.DisplayFont, 30, GameUITheme.GoldHighlight,
            new Vector2(560f, 44f), new Vector2(200f, 42f), TextAnchor.MiddleRight, FontStyle.Bold);

        GameUITheme.CreateProgressBar(dock.transform, "LoadingProgressBg", new Vector2(0f, 0f), new Vector2(1340f, 28f),
            new Color(0.24f, 0.80f, 1.00f, 1f), out loadingProgressFill, insetPx: 4f);
        loadingProgressFill.rectTransform.anchorMin = Vector2.zero;
        loadingProgressFill.rectTransform.anchorMax = new Vector2(0f, 1f);
        loadingProgressFill.rectTransform.offsetMin = Vector2.zero;
        loadingProgressFill.rectTransform.offsetMax = Vector2.zero;

        loadingTipText = GameUITheme.CreateStyledText(dock.transform, LoadingTips[0], font, 17, GameUITheme.GoldPrimary,
            new Vector2(0f, -48f), new Vector2(1340f, 34f), TextAnchor.MiddleCenter, FontStyle.Italic);
    }

    private GameObject CreatePanel(Transform parent, string name, Color bgColor)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.sizeDelta = Vector2.zero;
        go.GetComponent<Image>().color = bgColor;
        return go;
    }

    private void CreatePatcherContent(Transform parent, Font font)
    {
        GameUITheme.CreateOrnament(parent, "PatcherCrest", GameUITheme.CrestVictoryEmblem, new Vector2(0f, 415f), new Vector2(360f, 145f), Color.white);

        var title = GameUITheme.CreateStyledText(parent, "CHIẾN TRƯỜNG CHIẾM CỜ", GameUITheme.DisplayFont, 46, GameUITheme.GoldHighlight,
            new Vector2(0f, 326f), new Vector2(960f, 60f), TextAnchor.MiddleCenter, FontStyle.Bold);
        var titleOut = title.gameObject.AddComponent<Outline>();
        titleOut.effectColor = new Color(0.08f, 0.05f, 0.01f, 0.90f);
        titleOut.effectDistance = new Vector2(2f, -2f);

        var subPill = GameUITheme.CreateSlicedPanel(parent, "PatcherSubPill", GameUITheme.PillBadge,
            new Vector2(0f, 274f), new Vector2(760f, 38f), new Color(1f, 1f, 1f, 0.90f), raycastTarget: false);
        patcherVersionText = GameUITheme.CreateStyledText(subPill.transform, "CLIENT LAUNCHER  •  AUTO-UPDATE WAD  •  SERVER - CLIENT", font, 15,
            GameUITheme.TeamBlueBright, Vector2.zero, new Vector2(730f, 28f), TextAnchor.MiddleCenter, FontStyle.Bold);

        // Thẻ trung tâm giống Riot Client Patcher
        var card = GameUITheme.CreateSlicedPanel(parent, "PatcherCard", GameUITheme.PanelObsidianGold,
            new Vector2(0f, -40f), new Vector2(920f, 510f), Color.white);

        patcherStageText = GameUITheme.CreateStyledText(card.transform, "ĐANG KIỂM TRA BẢN CẬP NHẬT...", GameUITheme.DisplayFont, 26,
            GameUITheme.GoldHighlight, new Vector2(-90f, 194f), new Vector2(650f, 40f), TextAnchor.MiddleLeft, FontStyle.Bold);

        patcherPercentText = GameUITheme.CreateStyledText(card.transform, "0%", GameUITheme.DisplayFont, 32,
            GameUITheme.GoldHighlight, new Vector2(345f, 194f), new Vector2(140f, 42f), TextAnchor.MiddleRight, FontStyle.Bold);

        GameUITheme.CreateProgressBar(card.transform, "PatcherProgressBg", new Vector2(0f, 140f), new Vector2(820f, 30f),
            new Color(0.24f, 0.80f, 1.00f, 1f), out patcherProgressFill, insetPx: 4f);
        patcherProgressFill.rectTransform.anchorMin = Vector2.zero;
        patcherProgressFill.rectTransform.anchorMax = new Vector2(0f, 1f);
        patcherProgressFill.rectTransform.offsetMin = Vector2.zero;
        patcherProgressFill.rectTransform.offsetMax = Vector2.zero;

        patcherDetailText = GameUITheme.CreateStyledText(card.transform, "Đang kết nối tới Dedicated Server...", font, 17,
            GameUITheme.TextPrimary, new Vector2(0f, 92f), new Vector2(820f, 32f), TextAnchor.MiddleLeft, FontStyle.Bold);

        GameUITheme.CreateGoldDivider(card.transform, new Vector2(0f, 60f), 800f, 12f);

        // Ghi chú phiên bản
        var notesBox = GameUITheme.CreateSlicedPanel(card.transform, "PatcherNotesBox", GameUITheme.PanelSubcard,
            new Vector2(0f, -12f), new Vector2(820f, 108f), Color.white, raycastTarget: false);
        patcherReleaseNotesText = GameUITheme.CreateStyledText(notesBox.transform,
            "• Tự động tải gói .wad thay đổi (Delta SHA-256) không cần khởi động lại game.\n• Hỗ trợ cập nhật lõi Client (.exe/DLL) tự động khởi động lại.",
            font, 16, GameUITheme.TextSecondary, Vector2.zero, new Vector2(780f, 88f), TextAnchor.MiddleLeft);

        // Địa chỉ Dedicated Server (cho phép đổi tên miền EXP Cloud ngay trong Launcher)
        GameUITheme.CreateStyledText(card.transform, "Địa chỉ Dedicated Server (HTTP / HTTPS):", font, 15,
            GameUITheme.GoldPrimary, new Vector2(0f, -94f), new Vector2(820f, 24f), TextAnchor.MiddleLeft, FontStyle.Bold);
        patcherServerUrlInput = GameUITheme.CreateStyledInputField(card.transform, "PatcherServerUrlInput",
            GameServerConfig.BaseHttpUrl, "https://long9boy.expsolution.io",
            new Vector2(0f, -132f), new Vector2(820f, 46f));

        patcherRetryButton = GameUITheme.CreateStyledButton(card.transform, "BtnPatcherRetry", "LƯU SERVER & KIỂM TRA LẠI",
            GameUITheme.ButtonStyle.GoldPrimary, new Vector2(-195f, -202f), new Vector2(380f, 54f), 18);
        patcherRetryButton.onClick.AddListener(OnPatcherSaveAndRetryClicked);

        patcherSkipButton = GameUITheme.CreateStyledButton(card.transform, "BtnPatcherSkip", "BỎ QUA • VÀO ĐĂNG NHẬP",
            GameUITheme.ButtonStyle.SlateSecondary, new Vector2(215f, -202f), new Vector2(360f, 54f), 18);
        patcherSkipButton.onClick.AddListener(ProceedAfterPatcher);
    }

    private void OnPatcherSaveAndRetryClicked()
    {
        if (patcherRunning) return;
        if (patcherServerUrlInput != null && !string.IsNullOrWhiteSpace(patcherServerUrlInput.text))
        {
            GameServerConfig.SetRuntimeUrl(patcherServerUrlInput.text, persistToPrefs: true);
            patcherServerUrlInput.text = GameServerConfig.BaseHttpUrl;
        }
        StartAutoUpdateCheck();
    }

    private void UpdatePatcherProgressUI(GameAutoUpdater.PatchProgress prog)
    {
        float p = Mathf.Clamp01(prog.Progress01);
        if (patcherStageText != null)
        {
            patcherStageText.text = prog.StageTitle ?? "ĐANG CẬP NHẬT...";
            patcherStageText.color = GameUITheme.GoldHighlight;
        }
        if (patcherDetailText != null)
            patcherDetailText.text = prog.DetailText ?? string.Empty;
        if (patcherPercentText != null)
            patcherPercentText.text = $"{Mathf.RoundToInt(p * 100f)}%";
        if (patcherProgressFill != null)
            patcherProgressFill.rectTransform.anchorMax = new Vector2(p, 1f);
        if (patcherVersionText != null && !string.IsNullOrEmpty(prog.VersionText))
            patcherVersionText.text = $"CLIENT LAUNCHER  •  {prog.VersionText}  •  SERVER: {GameServerConfig.GetShortServerHostLabel()}";
        if (patcherReleaseNotesText != null && !string.IsNullOrEmpty(prog.ReleaseNotes))
            patcherReleaseNotesText.text = $"Ghi chú bản cập nhật ({prog.VersionText}):\n{prog.ReleaseNotes}";
    }

    private void ShowPatcherPanel()
    {
        StopRoomPolling();
        if (patcherPanel != null) patcherPanel.SetActive(true);
        if (authPanel != null) authPanel.SetActive(false);
        if (menuPanel != null) menuPanel.SetActive(false);
        if (roomPanel != null) roomPanel.SetActive(false);
        if (heroSelectPanel != null) heroSelectPanel.SetActive(false);
        if (loadingPanel != null) loadingPanel.SetActive(false);
        if (patcherServerUrlInput != null)
            patcherServerUrlInput.text = GameServerConfig.BaseHttpUrl;
    }

    private void CreateAuthContent(Transform parent, Font font)
    {
        // Huy hiệu hoàng kim vương miện cánh phượng Nano Banana trên đỉnh màn hình đăng nhập
        GameUITheme.CreateOrnament(parent, "AuthHeroCrest", GameUITheme.CrestVictoryEmblem, new Vector2(0f, 445f), new Vector2(360f, 145f), Color.white);

        var mainTitle = GameUITheme.CreateStyledText(parent, "CHIẾN TRƯỜNG CHIẾM CỜ", GameUITheme.DisplayFont, 46, GameUITheme.GoldHighlight,
            new Vector2(0f, 355f), new Vector2(960f, 60f), TextAnchor.MiddleCenter, FontStyle.Bold);
        var titleOut = mainTitle.gameObject.AddComponent<Outline>();
        titleOut.effectColor = new Color(0.08f, 0.05f, 0.01f, 0.90f);
        titleOut.effectDistance = new Vector2(2f, -2f);

        var subPill = GameUITheme.CreateSlicedPanel(parent, "AuthSubtitlePill", GameUITheme.PillBadge,
            new Vector2(0f, 304f), new Vector2(740f, 36f), new Color(1f, 1f, 1f, 0.88f), raycastTarget: false);
        GameUITheme.CreateStyledText(subPill.transform, "ONLINE 5v5 ARENA  •  SERVER - CLIENT WEBSOCKET  •  AUTO-UPDATE WAD", font, 14,
            GameUITheme.TeamBlueBright, Vector2.zero, new Vector2(710f, 28f), TextAnchor.MiddleCenter, FontStyle.Bold);

        // Nút Kiểm tra cập nhật / Đổi Server góc trên bên trái
        var btnAuthUpdater = GameUITheme.CreateStyledButton(parent, "BtnAuthUpdater", "SERVER / CẬP NHẬT",
            GameUITheme.ButtonStyle.AzureAction, new Vector2(-785f, 476f), new Vector2(230f, 48f), 16);
        btnAuthUpdater.onClick.AddListener(StartAutoUpdateCheck);

        // Nút Cài đặt góc trên bên phải
        var btnAuthSettings = GameUITheme.CreateStyledButton(parent, "BtnAuthSettings", "CÀI ĐẶT",
            GameUITheme.ButtonStyle.SlateSecondary, new Vector2(805f, 476f), new Vector2(186f, 48f), 17, iconPath: GameUITheme.IconSettingsGear);
        btnAuthSettings.onClick.AddListener(OpenSettings);

        // Thẻ đăng nhập trung tâm viền vàng kim Obsidian
        var card = GameUITheme.CreateSlicedPanel(parent, "AuthCard", GameUITheme.PanelObsidianGold,
            new Vector2(0f, -45f), new Vector2(640f, 624f), Color.white);

        // Tabs: Đăng nhập | Đăng ký
        authTabLoginBtn = GameUITheme.CreateStyledButton(card.transform, "BtnTabLogin", "ĐĂNG NHẬP",
            GameUITheme.ButtonStyle.GoldPrimary, new Vector2(-146f, 252f), new Vector2(268f, 52f), 19);
        authTabLoginBtn.onClick.AddListener(() => SetAuthMode(registerMode: false));

        authTabRegisterBtn = GameUITheme.CreateStyledButton(card.transform, "BtnTabRegister", "ĐĂNG KÝ",
            GameUITheme.ButtonStyle.SlateSecondary, new Vector2(146f, 252f), new Vector2(268f, 52f), 19);
        authTabRegisterBtn.onClick.AddListener(() => SetAuthMode(registerMode: true));

        authTitleText = GameUITheme.CreateStyledText(card.transform, "ĐĂNG NHẬP TÀI KHOẢN", GameUITheme.DisplayFont, 25,
            GameUITheme.GoldHighlight, new Vector2(0f, 194f), new Vector2(540f, 36f), TextAnchor.MiddleCenter, FontStyle.Bold);
        GameUITheme.CreateGoldDivider(card.transform, new Vector2(0f, 166f), 520f, 14f);

        // Username
        GameUITheme.CreateStyledText(card.transform, "Tên đăng nhập (3-20 ký tự, không dấu)", font, 16, GameUITheme.TextSecondary,
            new Vector2(0f, 134f), new Vector2(536f, 26f), TextAnchor.MiddleLeft, FontStyle.Bold);
        authUsernameInput = GameUITheme.CreateStyledInputField(card.transform, "AuthUsernameInput", ServerAuthService.LastSavedUsername,
            "Nhập tên tài khoản...", new Vector2(0f, 94f), new Vector2(536f, 48f));

        // Display Name (Register only)
        authDisplayNameGroup = new GameObject("DisplayNameGroup", typeof(RectTransform));
        authDisplayNameGroup.transform.SetParent(card.transform, false);
        GameUITheme.CreateStyledText(authDisplayNameGroup.transform, "Tên hiển thị trong chiến trường", font, 16, GameUITheme.TextSecondary,
            new Vector2(0f, 40f), new Vector2(536f, 26f), TextAnchor.MiddleLeft, FontStyle.Bold);
        authDisplayNameInput = GameUITheme.CreateStyledInputField(authDisplayNameGroup.transform, "AuthDisplayNameInput", "",
            "Ví dụ: Chiến Thần Hsin", new Vector2(0f, 0f), new Vector2(536f, 48f));

        // Password
        GameUITheme.CreateStyledText(card.transform, "Mật khẩu (tối thiểu 6 ký tự)", font, 16, GameUITheme.TextSecondary,
            new Vector2(0f, -54f), new Vector2(536f, 26f), TextAnchor.MiddleLeft, FontStyle.Bold);
        authPasswordInput = GameUITheme.CreateStyledInputField(card.transform, "AuthPasswordInput", "",
            "Nhập mật khẩu...", new Vector2(0f, -94f), new Vector2(536f, 48f), isPassword: true);

        // Confirm Password (Register only)
        authConfirmPasswordGroup = new GameObject("ConfirmPasswordGroup", typeof(RectTransform));
        authConfirmPasswordGroup.transform.SetParent(card.transform, false);
        GameUITheme.CreateStyledText(authConfirmPasswordGroup.transform, "Xác nhận mật khẩu", font, 16, GameUITheme.TextSecondary,
            new Vector2(0f, -148f), new Vector2(536f, 26f), TextAnchor.MiddleLeft, FontStyle.Bold);
        authConfirmPasswordInput = GameUITheme.CreateStyledInputField(authConfirmPasswordGroup.transform, "AuthConfirmPasswordInput", "",
            "Nhập lại mật khẩu...", new Vector2(0f, -188f), new Vector2(536f, 48f), isPassword: true);

        // Submit button
        authSubmitButton = GameUITheme.CreateStyledButton(card.transform, "BtnAuthSubmit", "ĐĂNG NHẬP",
            GameUITheme.ButtonStyle.EmeraldConfirm, new Vector2(0f, -254f), new Vector2(536f, 58f), 22);
        authSubmitButton.onClick.AddListener(OnAuthSubmitClicked);

        // Status text
        authStatusText = GameUITheme.CreateStyledText(parent, "", font, 19, GameUITheme.AmberWarning,
            new Vector2(0f, -402f), new Vector2(1020f, 40f), TextAnchor.MiddleCenter, FontStyle.Bold);

        SetAuthMode(registerMode: false);
    }

    private void SetAuthMode(bool registerMode)
    {
        authRegisterMode = registerMode;
        if (authTitleText != null)
            authTitleText.text = registerMode ? "TẠO TÀI KHOẢN MỚI" : "ĐĂNG NHẬP TÀI KHOẢN";
        if (authDisplayNameGroup != null)
            authDisplayNameGroup.SetActive(registerMode);
        if (authConfirmPasswordGroup != null)
            authConfirmPasswordGroup.SetActive(registerMode);
        if (authSubmitButton != null)
        {
            var label = authSubmitButton.GetComponentInChildren<Text>();
            if (label != null) label.text = registerMode ? "ĐĂNG KÝ & VÀO SẢNH" : "ĐĂNG NHẬP";
        }
        GameUITheme.SetButtonStyle(authTabLoginBtn, registerMode ? GameUITheme.ButtonStyle.SlateSecondary : GameUITheme.ButtonStyle.GoldPrimary);
        GameUITheme.SetButtonStyle(authTabRegisterBtn, registerMode ? GameUITheme.ButtonStyle.GoldPrimary : GameUITheme.ButtonStyle.SlateSecondary);
        if (authStatusText != null)
            authStatusText.text = string.Empty;
    }

    private void OnAuthSubmitClicked()
    {
        if (authRequestBusy) return;
        string user = authUsernameInput != null ? authUsernameInput.text : string.Empty;
        string pass = authPasswordInput != null ? authPasswordInput.text : string.Empty;
        string display = authDisplayNameInput != null ? authDisplayNameInput.text : string.Empty;
        string confirm = authConfirmPasswordInput != null ? authConfirmPasswordInput.text : string.Empty;

        authRequestBusy = true;
        if (authSubmitButton != null) authSubmitButton.interactable = false;
        SetAuthStatus(authRegisterMode
            ? $"Đang đăng ký tài khoản lên Server ({GameServerConfig.GetShortServerHostLabel()})..."
            : $"Đang xác thực đăng nhập trên Server ({GameServerConfig.GetShortServerHostLabel()})...", new Color(0.6f, 0.85f, 1f));

        StartCoroutine(authRegisterMode
            ? ServerAuthService.RegisterRoutine(user, display, pass, confirm, HandleAuthResult)
            : ServerAuthService.LoginRoutine(user, pass, HandleAuthResult));
    }

    private void HandleAuthResult(bool success, string message)
    {
        authRequestBusy = false;
        if (authSubmitButton != null) authSubmitButton.interactable = true;

        if (!success)
        {
            SetAuthStatus(message, new Color(1f, 0.42f, 0.38f));
            return;
        }

        SetAuthStatus(message, new Color(0.35f, 0.95f, 0.55f));
        OnAuthSucceeded(ServerAuthService.CurrentSession.displayName);
    }

    private void SetAuthStatus(string msg, Color color)
    {
        if (authStatusText == null) return;
        authStatusText.text = msg ?? string.Empty;
        authStatusText.color = color;
    }

    private void ShowAuthPanel()
    {
        StopRoomPolling();
        if (patcherPanel != null) patcherPanel.SetActive(false);
        authPanel.SetActive(true);
        menuPanel.SetActive(false);
        roomPanel.SetActive(false);
        heroSelectPanel.SetActive(false);
        loadingPanel.SetActive(false);
    }

    private void OnAuthSucceeded(string displayName)
    {
        localPlayerName = string.IsNullOrWhiteSpace(displayName) ? "Người chơi" : displayName.Trim();
        if (patcherPanel != null) patcherPanel.SetActive(false);
        authPanel.SetActive(false);
        menuPanel.SetActive(true);
        roomPanel.SetActive(false);
        heroSelectPanel.SetActive(false);

        if (menuAccountText != null)
        {
            var s = ServerAuthService.CurrentSession;
            menuAccountText.text = $"Tài khoản: {s.displayName} (@{s.username})";
        }
        SetMenuStatus($"Đã kết nối Dedicated Server ({GameServerConfig.GetShortServerHostLabel()}) • v{GameAutoUpdater.LastKnownGameVersion}", new Color(0.55f, 0.9f, 0.65f));
        RefreshActiveRoomsList();
    }

    private void OnLogoutClicked()
    {
        StopRoomPolling();
        P2PNetworkManager.Instance?.EndSession();
        ServerAuthService.Logout();
        if (authPasswordInput != null) authPasswordInput.text = string.Empty;
        if (authConfirmPasswordInput != null) authConfirmPasswordInput.text = string.Empty;
        ShowAuthPanel();
    }

    private void CreateMenuContent(Transform parent, Font font)
    {
        // Thanh tiêu đề đỉnh màn hình
        var topStrip = GameUITheme.CreateSlicedPanel(parent, "MenuTopBar", GameUITheme.PanelObsidianGold,
            new Vector2(0f, 478f), new Vector2(1820f, 88f), new Color(1f, 1f, 1f, 0.94f), raycastTarget: false);

        // Thẻ hồ sơ người chơi góc trái
        var profilePill = GameUITheme.CreateSlicedPanel(topStrip.transform, "ProfilePill", GameUITheme.PillBadge,
            new Vector2(-620f, 0f), new Vector2(520f, 52f), Color.white, raycastTarget: false);
        GameUITheme.CreateOrnament(profilePill.transform, "ProfileCrown", GameUITheme.IconCrown,
            new Vector2(-228f, 1f), new Vector2(26f, 26f), GameUITheme.GoldHighlight);
        menuAccountText = GameUITheme.CreateStyledText(profilePill.transform, "Tài khoản: ---", font, 18,
            GameUITheme.TextPrimary, new Vector2(18f, 0f), new Vector2(440f, 36f), TextAnchor.MiddleLeft, FontStyle.Bold);

        // Tên Sảnh ở giữa
        GameUITheme.CreateStyledText(topStrip.transform, "SẢNH CHIẾN ĐẤU CHIẾM CỜ", GameUITheme.DisplayFont, 32,
            GameUITheme.GoldHighlight, new Vector2(0f, 0f), new Vector2(680f, 48f), TextAnchor.MiddleCenter, FontStyle.Bold);

        var btnLogout = GameUITheme.CreateStyledButton(topStrip.transform, "BtnLogout", "ĐĂNG XUẤT",
            GameUITheme.ButtonStyle.CrimsonDanger, new Vector2(586f, 0f), new Vector2(174f, 48f), 17);
        btnLogout.onClick.AddListener(OnLogoutClicked);

        var btnSettings = GameUITheme.CreateStyledButton(topStrip.transform, "BtnLobbySettings", "CÀI ĐẶT",
            GameUITheme.ButtonStyle.SlateSecondary, new Vector2(780f, 0f), new Vector2(180f, 48f), 17, iconPath: GameUITheme.IconSettingsGear);
        btnSettings.onClick.AddListener(OpenSettings);

        // Cột trái: Tạo phòng / Nhập ID phòng
        var leftCard = GameUITheme.CreateSlicedPanel(parent, "MenuLeftCard", GameUITheme.PanelObsidianGold,
            new Vector2(-395f, -15f), new Vector2(620f, 650f), Color.white);
        GameUITheme.CreateStyledText(leftCard.transform, "KHỞI TẠO TRẬN ĐẤU", GameUITheme.DisplayFont, 28,
            GameUITheme.GoldHighlight, new Vector2(0f, 260f), new Vector2(540f, 42f), TextAnchor.MiddleCenter, FontStyle.Bold);
        GameUITheme.CreateGoldDivider(leftCard.transform, new Vector2(0f, 224f), 490f, 14f);
        GameUITheme.CreateStyledText(leftCard.transform, "Kết nối tập trung Server - Client (WebSocket độ trễ thấp)", font, 15,
            GameUITheme.TeamBlueBright, new Vector2(0f, 192f), new Vector2(540f, 28f), TextAnchor.MiddleCenter, FontStyle.Bold);

        btnCreateRoom = GameUITheme.CreateStyledButton(leftCard.transform, "BtnCreateRoom", "TẠO PHÒNG MỚI (SERVER)",
            GameUITheme.ButtonStyle.GoldPrimary, new Vector2(0f, 108f), new Vector2(516f, 74f), 22);
        btnCreateRoom.onClick.AddListener(OnCreateRoomClicked);

        GameUITheme.CreateGoldDivider(leftCard.transform, new Vector2(0f, 26f), 460f, 14f);
        GameUITheme.CreateStyledText(leftCard.transform, "HOẶC THAM GIA BẰNG MÃ PHÒNG", GameUITheme.DisplayFont, 16,
            GameUITheme.GoldPrimary, new Vector2(0f, -4f), new Vector2(516f, 28f), TextAnchor.MiddleCenter, FontStyle.Bold);

        GameUITheme.CreateStyledText(leftCard.transform, "Nhập ID Phòng (6 chữ số)", font, 17,
            GameUITheme.TextSecondary, new Vector2(0f, -54f), new Vector2(516f, 28f), TextAnchor.MiddleLeft, FontStyle.Bold);
        roomIdInput = GameUITheme.CreateStyledInputField(leftCard.transform, "RoomIdInput", "",
            "Nhập mã 6 số, vd: 482910...", new Vector2(0f, -104f), new Vector2(516f, 56f));

        btnJoinRoom = GameUITheme.CreateStyledButton(leftCard.transform, "BtnJoinRoom", "KIỂM TRA & VÀO PHÒNG",
            GameUITheme.ButtonStyle.EmeraldConfirm, new Vector2(0f, -194f), new Vector2(516f, 66f), 21);
        btnJoinRoom.onClick.AddListener(() => OnJoinRoomClicked(roomIdInput != null ? roomIdInput.text : string.Empty));

        // Cột phải: Danh sách phòng online trên Firebase
        var rightCard = GameUITheme.CreateSlicedPanel(parent, "MenuRightCard", GameUITheme.PanelObsidianGold,
            new Vector2(365f, -15f), new Vector2(780f, 650f), Color.white);
        GameUITheme.CreateStyledText(rightCard.transform, "PHÒNG ĐANG CHỜ TRỰC TUYẾN", GameUITheme.DisplayFont, 26,
            GameUITheme.GoldHighlight, new Vector2(-100f, 262f), new Vector2(500f, 40f), TextAnchor.MiddleLeft, FontStyle.Bold);

        btnRefreshRooms = GameUITheme.CreateStyledButton(rightCard.transform, "BtnRefreshRooms", "LÀM MỚI",
            GameUITheme.ButtonStyle.AzureAction, new Vector2(266f, 262f), new Vector2(158f, 46f), 17);
        btnRefreshRooms.onClick.AddListener(RefreshActiveRoomsList);

        GameUITheme.CreateGoldDivider(rightCard.transform, new Vector2(0f, 224f), 690f, 14f);

        var listHolder = new GameObject("RoomListContainer", typeof(RectTransform));
        listHolder.transform.SetParent(rightCard.transform, false);
        roomListContainer = listHolder.transform;

        roomListEmptyText = GameUITheme.CreateStyledText(rightCard.transform, "Đang tải danh sách phòng từ Server...", font, 19,
            GameUITheme.TextSecondary, new Vector2(0f, -10f), new Vector2(640f, 70f), TextAnchor.MiddleCenter);

        var statusPill = GameUITheme.CreateSlicedPanel(parent, "MenuStatusPill", GameUITheme.PillBadge,
            new Vector2(0f, -408f), new Vector2(1240f, 50f), new Color(1f, 1f, 1f, 0.90f), raycastTarget: false);
        menuStatusText = GameUITheme.CreateStyledText(statusPill.transform, "", font, 18, GameUITheme.EmeraldReady,
            Vector2.zero, new Vector2(1180f, 38f), TextAnchor.MiddleCenter, FontStyle.Bold);
    }

    private void SetMenuStatus(string msg, Color color)
    {
        if (menuStatusText == null) return;
        menuStatusText.text = msg ?? string.Empty;
        menuStatusText.color = color;
    }

    private void RefreshActiveRoomsList()
    {
        if (roomListEmptyText != null)
        {
            roomListEmptyText.gameObject.SetActive(true);
            roomListEmptyText.text = "Đang tải danh sách phòng từ Dedicated Server...";
        }

        StartCoroutine(ServerRoomService.ListActiveRoomsRoutine((ok, rooms, err) =>
        {
            ClearRoomListRows();
            if (!ok)
            {
                if (roomListEmptyText != null)
                {
                    roomListEmptyText.gameObject.SetActive(true);
                    roomListEmptyText.text = $"Không thể tải danh sách phòng: {err}";
                }
                return;
            }

            if (rooms == null || rooms.Count == 0)
            {
                if (roomListEmptyText != null)
                {
                    roomListEmptyText.gameObject.SetActive(true);
                    roomListEmptyText.text = "Chưa có phòng nào đang chờ.\nHãy bấm 'TẠO PHÒNG MỚI' để mở chiến trường ngay!";
                }
                return;
            }

            if (roomListEmptyText != null)
                roomListEmptyText.gameObject.SetActive(false);

            int maxDisplay = Mathf.Min(6, rooms.Count);
            for (int i = 0; i < maxDisplay; i++)
            {
                ServerRoomService.RoomSnapshot snap = rooms[i];
                string rid = snap.state.roomId;
                var row = GameUITheme.CreateSlicedPanel(roomListContainer, $"RoomRow_{rid}", GameUITheme.PanelSubcard,
                    new Vector2(0f, 166f - i * 84f), new Vector2(704f, 74f), Color.white);

                var idBadge = GameUITheme.CreateSlicedPanel(row.transform, "RoomIdBadge", GameUITheme.PillBadge,
                    new Vector2(-262f, 0f), new Vector2(142f, 44f), Color.white, raycastTarget: false);
                GameUITheme.CreateStyledText(idBadge.transform, $"#{rid}", GameUITheme.DisplayFont, 20,
                    GameUITheme.GoldHighlight, Vector2.zero, new Vector2(132f, 34f), TextAnchor.MiddleCenter, FontStyle.Bold);

                GameUITheme.CreateStyledText(row.transform,
                    $"Chủ phòng: {snap.state.hostName}\nNgười chơi: {snap.HumanSlotCount}   •   Tổng ô: {snap.OccupiedSlotCount} / 10",
                    cachedDefaultFont, 17, GameUITheme.TextPrimary, new Vector2(12f, 0f), new Vector2(380f, 58f), TextAnchor.MiddleLeft);

                var btn = GameUITheme.CreateStyledButton(row.transform, "BtnQuickJoin", "VÀO PHÒNG",
                    GameUITheme.ButtonStyle.EmeraldConfirm, new Vector2(268f, 0f), new Vector2(136f, 46f), 16);
                btn.onClick.AddListener(() => OnJoinRoomClicked(rid));
                roomListRows.Add(row);
            }
        }));
    }

    private void ClearRoomListRows()
    {
        for (int i = 0; i < roomListRows.Count; i++)
        {
            if (roomListRows[i] != null)
                Destroy(roomListRows[i]);
        }
        roomListRows.Clear();
    }

    private void CreateRoomContent(Transform parent, Font font)
    {
        // Thanh thông tin đỉnh phòng chờ
        var headerBar = GameUITheme.CreateSlicedPanel(parent, "RoomHeaderBar", GameUITheme.PanelObsidianGold,
            new Vector2(0f, 472f), new Vector2(1820f, 96f), new Color(1f, 1f, 1f, 0.94f), raycastTarget: false);

        var btnLeave = GameUITheme.CreateStyledButton(headerBar.transform, "BtnLeaveRoom", "RỜI PHÒNG",
            GameUITheme.ButtonStyle.CrimsonDanger, new Vector2(-786f, 0f), new Vector2(184f, 50f), 17);
        btnLeave.onClick.AddListener(OnLeaveRoomClicked);

        roomInfoText = GameUITheme.CreateStyledText(headerBar.transform, "PHÒNG CHỜ  •  ID: ------", GameUITheme.DisplayFont, 30,
            GameUITheme.GoldHighlight, new Vector2(0f, 14f), new Vector2(1020f, 42f), TextAnchor.MiddleCenter, FontStyle.Bold);
        roomP2pStatusText = GameUITheme.CreateStyledText(headerBar.transform, "Dedicated Server WebSocket • Đang đồng bộ phòng...", font, 16,
            GameUITheme.EmeraldReady, new Vector2(0f, -22f), new Vector2(1020f, 28f), TextAnchor.MiddleCenter, FontStyle.Bold);

        var btnRoomSettings = GameUITheme.CreateStyledButton(headerBar.transform, "BtnRoomSettings", "CÀI ĐẶT",
            GameUITheme.ButtonStyle.SlateSecondary, new Vector2(786f, 0f), new Vector2(184f, 50f), 17, iconPath: GameUITheme.IconSettingsGear);
        btnRoomSettings.onClick.AddListener(OpenSettings);

        // Đội Xanh (trái)
        var bluePanel = GameUITheme.CreateSlicedPanel(parent, "BlueTeamPanel", GameUITheme.PanelTeamBlue,
            new Vector2(-505f, 10f), new Vector2(640f, 680f), Color.white);
        GameUITheme.CreateStyledText(bluePanel.transform, "ĐỘI XANH  (5v5)", GameUITheme.DisplayFont, 28,
            GameUITheme.TeamBlueBright, new Vector2(0f, 298f), new Vector2(560f, 42f), TextAnchor.MiddleCenter, FontStyle.Bold);
        GameUITheme.CreateGoldDivider(bluePanel.transform, new Vector2(0f, 266f), 540f, 12f);

        // Đội Đỏ (phải)
        var redPanel = GameUITheme.CreateSlicedPanel(parent, "RedTeamPanel", GameUITheme.PanelTeamRed,
            new Vector2(505f, 10f), new Vector2(640f, 680f), Color.white);
        GameUITheme.CreateStyledText(redPanel.transform, "ĐỘI ĐỎ  (5v5)", GameUITheme.DisplayFont, 28,
            GameUITheme.TeamRedBright, new Vector2(0f, 298f), new Vector2(560f, 42f), TextAnchor.MiddleCenter, FontStyle.Bold);
        GameUITheme.CreateGoldDivider(redPanel.transform, new Vector2(0f, 266f), 540f, 12f);

        // Huy hiệu VS điêu khắc hoàng kim từ Nano Banana đặt giữa 2 đội
        var vsCrest = GameUITheme.CreateOrnament(parent, "CenterVsCrest", GameUITheme.CrestVsEmblem,
            new Vector2(0f, 24f), new Vector2(300f, 250f), Color.white);
        vsCrest.gameObject.AddComponent<UIPulseFx>();

        for (int i = 0; i < 5; i++)
        {
            float rowY = 198f - i * 108f;
            blueSlotRows[i] = CreateSlotRow(bluePanel.transform, 1, i, font, new Vector2(0f, rowY));
            redSlotRows[i] = CreateSlotRow(redPanel.transform, 2, i, font, new Vector2(0f, rowY));
        }

        heroSelectButton = GameUITheme.CreateStyledButton(parent, "BtnHeroSelect", "BẮT ĐẦU CHỌN TƯỚNG",
            GameUITheme.ButtonStyle.GoldPrimary, new Vector2(0f, -412f), new Vector2(460f, 74f), 24);
        heroSelectButton.onClick.AddListener(OnEnterHeroSelectClicked);

        var hintPill = GameUITheme.CreateSlicedPanel(parent, "HeroSelectHintPill", GameUITheme.PillBadge,
            new Vector2(0f, -482f), new Vector2(780f, 38f), new Color(1f, 1f, 1f, 0.88f), raycastTarget: false);
        heroSelectHintText = GameUITheme.CreateStyledText(hintPill.transform, "(Cần ít nhất 1 người/máy ở mỗi đội để chọn tướng)", font, 16,
            GameUITheme.TextSecondary, Vector2.zero, new Vector2(750f, 28f), TextAnchor.MiddleCenter, FontStyle.Bold);
    }

    private GameObject CreateSlotRow(Transform parent, int teamId, int index, Font font, Vector2 pos)
    {
        var row = GameUITheme.CreateSlicedPanel(parent, $"Slot_{teamId}_{index}", GameUITheme.PanelSubcard,
            pos, new Vector2(582f, 94f), Color.white);

        // Thanh màu đội mảnh bên mép trái thẻ
        var accentBar = new GameObject("TeamAccentBar", typeof(RectTransform), typeof(Image));
        accentBar.transform.SetParent(row.transform, false);
        var accentRt = accentBar.GetComponent<RectTransform>();
        accentRt.anchorMin = new Vector2(0f, 0.14f);
        accentRt.anchorMax = new Vector2(0f, 0.86f);
        accentRt.pivot = new Vector2(0f, 0.5f);
        accentRt.anchoredPosition = new Vector2(8f, 0f);
        accentRt.sizeDelta = new Vector2(5f, 0f);
        var accentImg = accentBar.GetComponent<Image>();
        accentImg.color = teamId == 1 ? GameUITheme.TeamBlueBright : GameUITheme.TeamRedBright;
        accentImg.raycastTarget = false;

        // Số thứ tự ô
        var indexPill = GameUITheme.CreateSlicedPanel(row.transform, "SlotIndexBadge", GameUITheme.PillBadge,
            new Vector2(-248f, 0f), new Vector2(42f, 42f), Color.white, raycastTarget: false);
        GameUITheme.CreateStyledText(indexPill.transform, (index + 1).ToString(), GameUITheme.DisplayFont, 19,
            GameUITheme.GoldHighlight, Vector2.zero, new Vector2(38f, 34f), TextAnchor.MiddleCenter, FontStyle.Bold);

        var txtInfo = GameUITheme.CreateStyledText(row.transform, "Trống", font, 18, GameUITheme.TextPrimary,
            new Vector2(-56f, 0f), new Vector2(316f, 74f), TextAnchor.MiddleLeft, FontStyle.Bold);
        txtInfo.name = "TxtSlotInfo";

        var btnMove = GameUITheme.CreateStyledButton(row.transform, "BtnSlotMove", "Chuyển ô",
            GameUITheme.ButtonStyle.AzureAction, new Vector2(102f, 0f), new Vector2(114f, 44f), 15);
        btnMove.onClick.AddListener(() => OnMoveToSlotClicked(teamId, index));

        var btnAction = GameUITheme.CreateStyledButton(row.transform, "BtnSlotAction", "+ Máy",
            GameUITheme.ButtonStyle.EmeraldConfirm, new Vector2(224f, 0f), new Vector2(114f, 44f), 16);
        btnAction.onClick.AddListener(() => OnSlotActionClicked(teamId, index));

        return row;
    }

    private void CreateHeroSelectContent(Transform parent, Font font)
    {
        var title = GameUITheme.CreateStyledText(parent, "CHỌN TƯỚNG XUẤT TRẬN", GameUITheme.DisplayFont, 40,
            GameUITheme.GoldHighlight, new Vector2(0f, 462f), new Vector2(860f, 52f), TextAnchor.MiddleCenter, FontStyle.Bold);
        var titleOut = title.gameObject.AddComponent<Outline>();
        titleOut.effectColor = new Color(0.08f, 0.05f, 0.01f, 0.90f);
        titleOut.effectDistance = new Vector2(1.8f, -1.8f);

        var btnHeroSettings = GameUITheme.CreateStyledButton(parent, "BtnHeroSettings", "CÀI ĐẶT",
            GameUITheme.ButtonStyle.SlateSecondary, new Vector2(805f, 472f), new Vector2(186f, 48f), 17, iconPath: GameUITheme.IconSettingsGear);
        btnHeroSettings.onClick.AddListener(OpenSettings);

        GameUITheme.CreateGoldDivider(parent, new Vector2(0f, 424f), 580f, 14f);
        GameUITheme.CreateStyledText(parent, "Chọn vị tướng của bạn rồi khóa lựa chọn trước khi hết thời gian đếm ngược", font, 17,
            GameUITheme.TextSecondary, new Vector2(0f, 396f), new Vector2(880f, 28f), TextAnchor.MiddleCenter);

        // Khung đồng hồ đếm ngược tách biệt phía trên lưới thẻ tướng
        var timerPanel = GameUITheme.CreateSlicedPanel(parent, "HeroTimerPanel", GameUITheme.PillBadge,
            new Vector2(0f, 336f), new Vector2(400f, 54f), Color.white, raycastTarget: false);
        heroTimerBgImage = timerPanel.GetComponent<Image>();
        heroTimerText = GameUITheme.CreateStyledText(timerPanel.transform, "THỜI GIAN CHỌN: 30", GameUITheme.DisplayFont, 26,
            GameUITheme.GoldHighlight, Vector2.zero, new Vector2(376f, 42f), TextAnchor.MiddleCenter, FontStyle.Bold);

        // Lưới 5 thẻ tướng sắc nét đặt thấp hơn rõ rệt so với khung đếm giờ
        var gridGo = new GameObject("HeroGrid", typeof(RectTransform), typeof(GridLayoutGroup));
        gridGo.transform.SetParent(parent, false);
        var rt = gridGo.GetComponent<RectTransform>();
        rt.anchoredPosition = new Vector2(0f, 12f);
        rt.sizeDelta = new Vector2(1370f, 410f);

        var glg = gridGo.GetComponent<GridLayoutGroup>();
        glg.cellSize = new Vector2(252f, 392f);
        glg.spacing = new Vector2(26f, 24f);
        glg.startCorner = GridLayoutGroup.Corner.UpperLeft;
        glg.startAxis = GridLayoutGroup.Axis.Horizontal;
        glg.childAlignment = TextAnchor.MiddleCenter;
        glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        glg.constraintCount = 5;

        heroGridTransform = gridGo.transform;
        RebuildHeroSelectCards();

        // Đảm bảo khung đếm thời gian luôn nằm trên cùng về thứ tự vẽ
        timerPanel.transform.SetAsLastSibling();

        var statusPill = GameUITheme.CreateSlicedPanel(parent, "HeroStatusPill", GameUITheme.PillBadge,
            new Vector2(0f, -262f), new Vector2(820f, 46f), new Color(1f, 1f, 1f, 0.90f), raycastTarget: false);
        heroStatusText = GameUITheme.CreateStyledText(statusPill.transform, "Chưa chọn tướng", font, 20,
            GameUITheme.TextPrimary, Vector2.zero, new Vector2(780f, 36f), TextAnchor.MiddleCenter, FontStyle.Bold);

        lockSelectionButton = GameUITheme.CreateStyledButton(parent, "BtnLockSelection", "KHÓA LỰA CHỌN",
            GameUITheme.ButtonStyle.EmeraldConfirm, new Vector2(0f, -356f), new Vector2(460f, 76f), 24);
        lockSelectionButton.onClick.AddListener(LockLocalSelection);
    }

    private GameObject CreateHeroCard(Transform parent, string heroName, Font font, bool isAvailable)
    {
        var card = GameUITheme.CreateSlicedPanel(parent, "HeroCard_" + heroName,
            isAvailable ? GameUITheme.PanelObsidianGold : GameUITheme.PanelSubcard,
            Vector2.zero, new Vector2(252f, 392f),
            isAvailable ? Color.white : new Color(0.82f, 0.85f, 0.90f, 0.85f));

        var border = card.AddComponent<Outline>();
        border.effectColor = isAvailable ? new Color(0.91f, 0.77f, 0.42f, 0.72f) : new Color(0.26f, 0.30f, 0.38f, 0.55f);
        border.effectDistance = new Vector2(2.5f, -2.5f);

        // Vùng ảnh Splash art chiếm trọn phần thân trên của thẻ (không chèn mô tả/chữ đè lên ảnh)
        var artGo = new GameObject("SplashArt", typeof(RectTransform), typeof(RawImage));
        artGo.transform.SetParent(card.transform, false);
        var artRt = artGo.GetComponent<RectTransform>();
        artRt.anchorMin = new Vector2(0f, 0f);
        artRt.anchorMax = new Vector2(1f, 1f);
        artRt.offsetMin = new Vector2(5f, 62f);
        artRt.offsetMax = new Vector2(-5f, -5f);
        var artImg = artGo.GetComponent<RawImage>();
        artImg.raycastTarget = false;

        Texture2D splashTex = isAvailable
            ? ChampionCatalog.ResolveHeroSplashArt(heroName)
            : GameUITheme.LoadTexture(GameUITheme.CardLockedMystery);
        if (splashTex != null)
        {
            artImg.texture = splashTex;
            artImg.color = isAvailable ? Color.white : new Color(0.86f, 0.88f, 0.95f, 0.88f);
        }
        else
        {
            artImg.color = isAvailable ? new Color(0.14f, 0.22f, 0.36f, 1f) : new Color(0.10f, 0.12f, 0.17f, 0.92f);
        }

        // Thanh tên ở đáy thẻ — chỉ hiển thị tên tướng sắc nét
        var nameStrip = CreateSubPanel(card.transform, "NameStrip", Vector2.zero, Vector2.zero, new Color(0.03f, 0.05f, 0.09f, 0.96f));
        var stripRt = nameStrip.GetComponent<RectTransform>();
        stripRt.anchorMin = new Vector2(0f, 0f);
        stripRt.anchorMax = new Vector2(1f, 0f);
        stripRt.pivot = new Vector2(0.5f, 0f);
        stripRt.anchoredPosition = new Vector2(0f, 4f);
        stripRt.sizeDelta = new Vector2(-8f, 58f);
        nameStrip.GetComponent<Image>().raycastTarget = false;

        GameUITheme.CreateGoldDivider(nameStrip.transform, new Vector2(0f, 27f), 210f, 8f);

        var nameText = GameUITheme.CreateStyledText(nameStrip.transform, heroName.ToUpperInvariant(),
            GameUITheme.DisplayFont, isAvailable ? 24 : 18,
            isAvailable ? GameUITheme.GoldHighlight : GameUITheme.TextMuted,
            new Vector2(0f, -2f), new Vector2(228f, 44f), TextAnchor.MiddleCenter, FontStyle.Bold);
        nameText.name = "HeroNameLabel";

        if (isAvailable)
        {
            var button = card.AddComponent<Button>();
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => SelectHero(heroName));
            var fx = card.AddComponent<UIButtonHoverFx>();
            fx.hoverScale = 1.036f;
            fx.pressedScale = 0.975f;
        }

        return card;
    }

    private void RebuildHeroSelectCards()
    {
        if (heroGridTransform == null) return;
        for (int i = heroGridTransform.childCount - 1; i >= 0; i--)
        {
            Destroy(heroGridTransform.GetChild(i).gameObject);
        }
        heroCards.Clear();

        Font font = cachedDefaultFont != null ? cachedDefaultFont : GameUITheme.BodyFont;
        string[] heroes = GetAvailableHeroes();
        for (int i = 0; i < heroes.Length; i++)
        {
            string hero = heroes[i];
            heroCards[hero] = CreateHeroCard(heroGridTransform, hero, font, true);
        }
        for (int i = heroes.Length + 1; i <= 5; i++)
        {
            CreateHeroCard(heroGridTransform, "Sắp ra mắt", font, false);
        }
    }

    // ═════════════════════════ Xử lý Phòng Online (Dedicated Server - Client) ═════════════════════════

    private void OnCreateRoomClicked()
    {
        if (roomRequestBusy) return;
        if (!ServerAuthService.CurrentSession.isLoggedIn)
        {
            ShowAuthPanel();
            return;
        }
        StartCoroutine(CreateRoomOnlineRoutine());
    }

    private IEnumerator CreateRoomOnlineRoutine()
    {
        roomRequestBusy = true;
        SetMenuButtonsInteractable(false);
        SetMenuStatus($"Đang tạo phòng trên Dedicated Server ({GameServerConfig.GetShortServerHostLabel()})...", new Color(0.6f, 0.88f, 1f));

        string newRoomId = Random.Range(100000, 999999).ToString();
        var session = ServerAuthService.CurrentSession;
        localPlayerName = session.displayName;
        isRoomHost = true;
        localSlotIndex = 0;

        bool ok = false;
        ServerRoomService.RoomSnapshot snap = null;
        string err = string.Empty;

        yield return ServerRoomService.CreateRoomRoutine(newRoomId, session, (success, s, error) =>
        {
            ok = success;
            snap = s;
            err = error;
        });

        roomRequestBusy = false;
        SetMenuButtonsInteractable(true);

        if (!ok || snap == null)
        {
            SetMenuStatus(err, new Color(1f, 0.42f, 0.38f));
            yield break;
        }

        currentRoomId = snap.state.roomId;
        currentMatchSeed = snap.state.matchSeed;
        latestRoomSnapshot = snap;
        ApplySnapshotToLocalSlots(snap);

        P2PNetworkManager net = P2PNetworkManager.EnsureInstance();
        net.BeginRoomSession(currentRoomId, session.uid, isHost: true, localSlotIndex: localSlotIndex);
        net.SyncFromRoomSnapshot(snap);

        menuPanel.SetActive(false);
        roomPanel.SetActive(true);
        RefreshRoomUI();
        StartRoomPolling();
        BeginIdleLobbyPreload();
    }

    private void OnJoinRoomClicked(string rawRoomId)
    {
        if (roomRequestBusy) return;
        if (!ServerAuthService.CurrentSession.isLoggedIn)
        {
            ShowAuthPanel();
            return;
        }

        string cleanId = GameServerConfig.SanitizeKey(rawRoomId);
        if (string.IsNullOrEmpty(cleanId))
        {
            SetMenuStatus("Vui lòng nhập ID phòng hợp lệ!", new Color(1f, 0.45f, 0.4f));
            return;
        }

        StartCoroutine(JoinRoomOnlineRoutine(cleanId));
    }

    private IEnumerator JoinRoomOnlineRoutine(string roomId)
    {
        roomRequestBusy = true;
        SetMenuButtonsInteractable(false);
        SetMenuStatus($"Đang kết nối phòng #{roomId} trên Dedicated Server...", new Color(0.6f, 0.88f, 1f));

        var session = ServerAuthService.CurrentSession;
        localPlayerName = session.displayName;

        bool ok = false;
        ServerRoomService.RoomSnapshot snap = null;
        int assignedSlot = -1;
        string err = string.Empty;

        yield return ServerRoomService.JoinRoomRoutine(roomId, session, (success, s, slotIdx, error) =>
        {
            ok = success;
            snap = s;
            assignedSlot = slotIdx;
            err = error;
        });

        roomRequestBusy = false;
        SetMenuButtonsInteractable(true);

        if (!ok || snap == null || assignedSlot < 0)
        {
            SetMenuStatus(err, new Color(1f, 0.42f, 0.38f));
            yield break;
        }

        currentRoomId = snap.state.roomId;
        isRoomHost = snap.state.hostUid == session.uid;
        localSlotIndex = assignedSlot;
        currentMatchSeed = snap.state.matchSeed;
        latestRoomSnapshot = snap;
        ApplySnapshotToLocalSlots(snap);

        P2PNetworkManager net = P2PNetworkManager.EnsureInstance();
        net.BeginRoomSession(currentRoomId, session.uid, isHost: isRoomHost, localSlotIndex: localSlotIndex);
        net.SyncFromRoomSnapshot(snap);

        menuPanel.SetActive(false);
        roomPanel.SetActive(true);
        RefreshRoomUI();
        StartRoomPolling();
        BeginIdleLobbyPreload();
    }

    private void OnLeaveRoomClicked()
    {
        string roomToLeave = currentRoomId;
        string uid = ServerAuthService.CurrentSession.uid;

        StopRoomPolling();
        P2PNetworkManager.Instance?.EndSession();
        currentRoomId = string.Empty;
        isRoomHost = false;
        localSlotIndex = 0;
        latestRoomSnapshot = null;
        InitSlots();

        roomPanel.SetActive(false);
        heroSelectPanel.SetActive(false);
        menuPanel.SetActive(true);
        heroSelectionActive = false;

        if (!string.IsNullOrEmpty(roomToLeave))
            StartCoroutine(ServerRoomService.LeaveRoomRoutine(roomToLeave, uid));

        RefreshActiveRoomsList();
    }

    /// <summary>
    /// Tự động xóa phòng hiện tại trên Dedicated Server khi trận đấu kết thúc.
    /// </summary>
    public void DeleteCurrentRoomAfterMatch(bool endP2pSession = true)
    {
        string roomToDelete = currentRoomId;
        StopRoomPolling();
        if (endP2pSession)
            P2PNetworkManager.Instance?.EndSession();
        currentRoomId = string.Empty;
        isRoomHost = false;
        localSlotIndex = 0;
        latestRoomSnapshot = null;

        if (!string.IsNullOrEmpty(roomToDelete))
        {
            Debug.Log($"[LobbyManager] Trận đấu kết thúc -> tự động xóa phòng #{roomToDelete} trên Server.");
            StartCoroutine(ServerRoomService.DeleteRoomRoutine(roomToDelete));
        }
    }

    /// <summary>
    /// Khôi phục giao diện Lobby sau khi thoát từ scene World trở về Lobby.
    /// </summary>
    public void OnReturnedToLobbyScene()
    {
        StopRoomPolling();
        SetLoadingTurboMode(false);
        matchLoadRequested = false;
        isLoadingMatch = false;
        heroSelectionActive = false;
        cachedWaterSurface = null;
        cachedSuimono = null;
        cachedOrbitCamera = null;
        cachedWorldCamera = null;
        championPrefabCache.Clear();
        if (WadContentManager.IsWadModeActive)
        {
            WadContentManager.UnloadMatchPackages();
            Resources.UnloadUnusedAssets();
        }
        MatchManager.SetMatchLoading(false);

        if (!string.IsNullOrEmpty(currentRoomId))
            DeleteCurrentRoomAfterMatch(endP2pSession: true);
        else
            P2PNetworkManager.Instance?.EndSession();

        InitSlots();
        GameSettings.EnsureEventSystem();

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (lobbyCamera != null) lobbyCamera.enabled = true;
        if (lobbyCanvas != null) lobbyCanvas.gameObject.SetActive(true);
        if (patcherPanel != null) patcherPanel.SetActive(false);
        if (loadingPanel != null) loadingPanel.SetActive(false);
        if (roomPanel != null) roomPanel.SetActive(false);
        if (heroSelectPanel != null) heroSelectPanel.SetActive(false);
        settingsOverlay?.Hide();

        if ((ServerAuthService.CurrentSession != null && ServerAuthService.CurrentSession.isLoggedIn)
            || ServerAuthService.TryRestoreSavedSessionImmediate())
        {
            OnAuthSucceeded(ServerAuthService.CurrentSession.displayName);
            SetMenuStatus("Trận đấu đã kết thúc và phòng đã được tự động xóa.", new Color(0.55f, 0.92f, 0.70f));
        }
        else
        {
            ShowAuthPanel();
        }
    }

    private void SetMenuButtonsInteractable(bool interactable)
    {
        if (btnCreateRoom != null) btnCreateRoom.interactable = interactable;
        if (btnJoinRoom != null) btnJoinRoom.interactable = interactable;
        if (btnRefreshRooms != null) btnRefreshRooms.interactable = interactable;
    }

    private void StartRoomPolling()
    {
        StopRoomPolling();
        serverRoomSyncActive = true;
        roomPollCoroutine = StartCoroutine(RoomPollingLoop());
    }

    private void StopRoomPolling()
    {
        serverRoomSyncActive = false;
        if (roomPollCoroutine != null)
        {
            StopCoroutine(roomPollCoroutine);
            roomPollCoroutine = null;
        }
    }

    private void HandleServerRoomSnapshotPushed(ServerRoomService.RoomSnapshot snap)
    {
        if (snap?.state == null || string.IsNullOrEmpty(currentRoomId))
            return;
        if (!string.Equals(snap.state.roomId, currentRoomId, System.StringComparison.OrdinalIgnoreCase))
            return;

        ProcessIncomingRoomSnapshot(snap);
    }

    private void ProcessIncomingRoomSnapshot(ServerRoomService.RoomSnapshot snap)
    {
        if (snap?.state == null) return;

        if (string.Equals(snap.state.status, "closed", System.StringComparison.OrdinalIgnoreCase))
        {
            if (!isRoomHost && !isLoadingMatch)
            {
                SetMenuStatus("Chủ phòng đã đóng phòng!", new Color(1f, 0.55f, 0.35f));
                OnLeaveRoomClicked();
            }
            return;
        }

        latestRoomSnapshot = snap;
        P2PNetworkManager.Instance?.SyncFromRoomSnapshot(snap);
        ApplySnapshotToLocalSlots(snap);

        if (isLoadingMatch)
            return;

        string st = snap.state.status;
        if (string.Equals(st, "hero_select", System.StringComparison.OrdinalIgnoreCase) && !heroSelectionActive)
        {
            EnterHeroSelectUIState(isInitiator: false);
        }
        else if (string.Equals(st, "loading", System.StringComparison.OrdinalIgnoreCase)
                 || string.Equals(st, "in_match", System.StringComparison.OrdinalIgnoreCase))
        {
            currentMatchSeed = snap.state.matchSeed;
            currentLoadingStartUtcMs = snap.state.loadingStartUtcMs > 0 ? snap.state.loadingStartUtcMs : GameServerConfig.UtcNowMs();
            heroSelectionActive = false;
            BeginMatchLoad();
            return;
        }

        if (heroSelectionActive)
        {
            RefreshHeroSelectUI();
            if (isRoomHost)
                TryCompleteHeroSelection();
        }
        else if (roomPanel != null && roomPanel.activeSelf)
        {
            RefreshRoomUI();
        }
    }

    private IEnumerator RoomPollingLoop()
    {
        // WebSocket đẩy snapshot tức thì; vòng lặp này chỉ đóng vai trò kiểm tra dự phòng mỗi 2.5-3s
        while (serverRoomSyncActive && !string.IsNullOrEmpty(currentRoomId) && !isLoadingMatch)
        {
            float wait = heroSelectionActive ? HeroPollIntervalSeconds : RoomPollIntervalSeconds;
            yield return new WaitForSecondsRealtime(wait);
            if (!serverRoomSyncActive || isLoadingMatch) break;

            bool ok = false;
            ServerRoomService.RoomSnapshot snap = null;
            yield return ServerRoomService.FetchRoomRoutine(currentRoomId, (success, s, _) =>
            {
                ok = success;
                snap = s;
            });

            if (!serverRoomSyncActive || isLoadingMatch) break;

            if (!ok || snap == null || snap.state == null)
            {
                if (!isRoomHost)
                {
                    SetMenuStatus("Chủ phòng đã đóng phòng!", new Color(1f, 0.55f, 0.35f));
                    OnLeaveRoomClicked();
                    yield break;
                }
                continue;
            }

            ProcessIncomingRoomSnapshot(snap);
        }
    }

    private void ApplySnapshotToLocalSlots(ServerRoomService.RoomSnapshot snap)
    {
        if (snap?.state == null) return;
        ServerRoomService.EnsureSlotArrays(snap.state);

        string myUid = ServerAuthService.CurrentSession.uid;
        for (int i = 0; i < 5; i++)
        {
            CopyRemoteToLocalSlot(snap.state.blueSlots[i], blueSlots[i], 1);
            CopyRemoteToLocalSlot(snap.state.redSlots[i], redSlots[i], 2);
        }

        int foundLocal = ServerRoomService.FindSlotIndexByUid(snap.state, myUid);
        if (foundLocal >= 0)
        {
            localSlotIndex = foundLocal;
            P2PNetworkManager.Instance?.UpdateLocalSlotIndex(localSlotIndex);
        }
        isRoomHost = snap.state.hostUid == myUid;
    }

    private static void CopyRemoteToLocalSlot(ServerRoomService.RemoteSlotData src, SlotData dst, int teamId)
    {
        if (src == null || dst == null) return;
        dst.isOccupied = src.isOccupied;
        dst.isBot = src.isBot;
        dst.uid = src.uid ?? string.Empty;
        dst.playerName = src.playerName ?? string.Empty;
        dst.teamId = teamId;
        dst.selectedHero = src.selectedHero ?? string.Empty;
        dst.isLocked = src.isLocked;
        if (dst.maxHp <= 0) dst.maxHp = 100;
        if (dst.hp <= 0) dst.hp = dst.maxHp;
    }

    private ServerRoomService.RoomStateData BuildRoomStateFromLocalSlots(string statusOverride = null)
    {
        var state = new ServerRoomService.RoomStateData
        {
            roomId = currentRoomId,
            hostUid = latestRoomSnapshot?.state?.hostUid ?? ServerAuthService.CurrentSession.uid,
            hostName = latestRoomSnapshot?.state?.hostName ?? localPlayerName,
            status = statusOverride ?? (latestRoomSnapshot?.state?.status ?? "waiting"),
            createdAt = latestRoomSnapshot?.state?.createdAt ?? GameServerConfig.UtcNowMs(),
            updatedAt = GameServerConfig.UtcNowMs(),
            loadingStartUtcMs = currentLoadingStartUtcMs,
            matchStarted = latestRoomSnapshot?.state?.matchStarted ?? false,
            matchSeed = currentMatchSeed != 0 ? currentMatchSeed : Random.Range(1000, int.MaxValue),
            blueSlots = new ServerRoomService.RemoteSlotData[5],
            redSlots = new ServerRoomService.RemoteSlotData[5]
        };

        for (int i = 0; i < 5; i++)
        {
            state.blueSlots[i] = ToRemoteSlot(blueSlots[i], 1);
            state.redSlots[i] = ToRemoteSlot(redSlots[i], 2);
        }
        return state;
    }

    private static ServerRoomService.RemoteSlotData ToRemoteSlot(SlotData s, int teamId)
    {
        return new ServerRoomService.RemoteSlotData
        {
            isOccupied = s != null && s.isOccupied,
            isBot = s != null && s.isBot,
            uid = s?.uid ?? string.Empty,
            playerName = s?.playerName ?? string.Empty,
            teamId = teamId,
            selectedHero = s?.selectedHero ?? string.Empty,
            isLocked = s != null && s.isLocked
        };
    }

    private void OnMoveToSlotClicked(int targetTeamId, int targetTeamSlot)
    {
        int newIdx = (targetTeamId == 1 ? 0 : 5) + targetTeamSlot;
        SlotData targetSlot = GetSlotByIndex(newIdx);
        SlotData oldSlot = LocalHumanSlot;
        if (targetSlot == null || targetSlot.isOccupied || oldSlot == null || newIdx == localSlotIndex)
            return;

        targetSlot.isOccupied = true;
        targetSlot.isBot = false;
        targetSlot.uid = oldSlot.uid;
        targetSlot.playerName = oldSlot.playerName;
        targetSlot.teamId = targetTeamId;
        targetSlot.selectedHero = "";
        targetSlot.isLocked = false;

        oldSlot.isOccupied = false;
        oldSlot.isBot = false;
        oldSlot.uid = "";
        oldSlot.playerName = "";
        oldSlot.selectedHero = "";
        oldSlot.isLocked = false;

        localSlotIndex = newIdx;
        P2PNetworkManager.Instance?.UpdateLocalSlotIndex(localSlotIndex);
        RefreshRoomUI();

        if (!string.IsNullOrEmpty(currentRoomId))
        {
            StartCoroutine(ServerRoomService.MoveSlotRoutine(currentRoomId, ServerAuthService.CurrentSession.uid, newIdx));
        }
    }

    private void OnSlotActionClicked(int teamId, int index)
    {
        if (!isRoomHost) return; // Chỉ chủ phòng thêm/xóa bot

        SlotData[] slots = (teamId == 1) ? blueSlots : redSlots;
        SlotData slot = slots[index];
        int flatIdx = (teamId == 1 ? 0 : 5) + index;

        if (!slot.isOccupied)
        {
            int botNum = CountBots() + 1;
            slot.isOccupied = true;
            slot.isBot = true;
            slot.uid = $"bot_{flatIdx}_{botNum}";
            slot.playerName = $"Máy {botNum}";
            slot.teamId = teamId;
            slot.hp = 100;
            slot.maxHp = 100;
            slot.selectedHero = "";
            slot.isLocked = false;
        }
        else if (slot.isBot)
        {
            slot.isOccupied = false;
            slot.isBot = false;
            slot.uid = "";
            slot.playerName = "";
            slot.selectedHero = "";
            slot.isLocked = false;
        }
        else
        {
            return;
        }

        RefreshRoomUI();

        if (!string.IsNullOrEmpty(currentRoomId))
        {
            StartCoroutine(ServerRoomService.UpdateSingleSlotRoutine(currentRoomId, flatIdx, ToRemoteSlot(slot, teamId)));
        }
    }

    private int CountBots()
    {
        int count = 0;
        foreach (var s in blueSlots) if (s.isOccupied && s.isBot) count++;
        foreach (var s in redSlots) if (s.isOccupied && s.isBot) count++;
        return count;
    }

    private int CountHumans()
    {
        int count = 0;
        foreach (var s in AllSlots()) if (s.isOccupied && !s.isBot) count++;
        return count;
    }

    private void RefreshRoomUI()
    {
        string roleLabel = isRoomHost ? "Chủ phòng" : "Người chơi";
        roomInfoText.text = $"PHÒNG CHỜ - ID: {currentRoomId} ({roleLabel} • Tối đa 10 người)";

        if (roomP2pStatusText != null)
        {
            var net = P2PNetworkManager.Instance;
            int totalHumans = CountHumans();
            bool wsOk = net != null && net.IsConnectedToServer;
            string pingStr = (net != null && net.ServerRttMs > 0) ? $"{net.ServerRttMs}ms" : "<1ms";
            int connectedTotal = net != null ? net.ConnectedClientTotal : 0;
            roomP2pStatusText.text = wsOk
                ? $"Dedicated Server ({GameServerConfig.GetShortServerHostLabel()})  •  Ping: {pingStr}  •  Online: {connectedTotal}/{Mathf.Max(1, totalHumans)}"
                : $"Đang kết nối WebSocket tới Server ({GameServerConfig.GetShortServerHostLabel()})...";
            roomP2pStatusText.color = wsOk ? GameUITheme.EmeraldReady : GameUITheme.AmberWarning;
        }

        string hostUid = latestRoomSnapshot?.state?.hostUid ?? ServerAuthService.CurrentSession.uid;
        string myUid = ServerAuthService.CurrentSession.uid;

        for (int i = 0; i < 5; i++)
        {
            UpdateSlotRowUI(blueSlotRows[i], blueSlots[i], hostUid, myUid);
            UpdateSlotRowUI(redSlotRows[i], redSlots[i], hostUid, myUid);
        }

        int blueCount = 0;
        int redCount = 0;
        foreach (var s in blueSlots) if (s.isOccupied) blueCount++;
        foreach (var s in redSlots) if (s.isOccupied) redCount++;

        bool canProceed = (blueCount >= 1 && redCount >= 1) && isRoomHost;
        heroSelectButton.interactable = canProceed;

        if (!isRoomHost)
        {
            heroSelectHintText.text = "Đang chờ Chủ phòng bấm 'CHỌN TƯỚNG' để bắt đầu...";
            heroSelectHintText.color = new Color(0.65f, 0.85f, 1f);
        }
        else if (blueCount >= 1 && redCount >= 1)
        {
            heroSelectHintText.text = "✓ Hai bên đã đủ người! Bấm 'CHỌN TƯỚNG' để tiếp tục.";
            heroSelectHintText.color = Color.green;
        }
        else
        {
            heroSelectHintText.text = "(Cần ít nhất 1 người/máy ở mỗi đội để chọn tướng)";
            heroSelectHintText.color = new Color(1f, 0.6f, 0.6f);
        }
    }

    private void UpdateSlotRowUI(GameObject rowGo, SlotData slot, string hostUid, string myUid)
    {
        var txtInfo = rowGo.transform.Find("TxtSlotInfo")?.GetComponent<Text>();
        var btnMove = rowGo.transform.Find("BtnSlotMove")?.GetComponent<Button>();
        var btnAction = rowGo.transform.Find("BtnSlotAction")?.GetComponent<Button>();
        var btnTxt = btnAction?.GetComponentInChildren<Text>();
        var rowImg = rowGo.GetComponent<Image>();

        if (slot.isOccupied)
        {
            bool isHostSlot = !slot.isBot && !string.IsNullOrEmpty(hostUid) && slot.uid == hostUid;
            bool isMe = !slot.isBot && !string.IsNullOrEmpty(myUid) && slot.uid == myUid;
            string role = isHostSlot ? "[Chủ phòng]" : (slot.isBot ? "[Máy AI]" : (isMe ? "[Bạn]" : "[Online]"));
            string hero = string.IsNullOrEmpty(slot.selectedHero) ? "Chưa chọn" : slot.selectedHero;
            string locked = slot.isLocked ? " • Đã khóa" : "";
            txtInfo.text = $"{role} {slot.playerName}\nHP: {slot.hp}/{slot.maxHp}  •  Tướng: {hero}{locked}";
            txtInfo.color = isMe || isHostSlot ? GameUITheme.GoldHighlight : GameUITheme.TextPrimary;
            if (rowImg != null)
                rowImg.color = isMe ? new Color(1.06f, 1.02f, 0.90f, 1f) : Color.white;

            if (btnMove != null) btnMove.gameObject.SetActive(false);

            if (slot.isBot && isRoomHost)
            {
                btnAction.gameObject.SetActive(true);
                btnTxt.text = "Xóa Máy";
                GameUITheme.SetButtonStyle(btnAction, GameUITheme.ButtonStyle.CrimsonDanger);
            }
            else
            {
                btnAction.gameObject.SetActive(false);
            }
        }
        else
        {
            txtInfo.text = "Ô chờ trống — Sẵn sàng tham gia";
            txtInfo.color = GameUITheme.TextMuted;
            if (rowImg != null)
                rowImg.color = new Color(0.84f, 0.88f, 0.94f, 0.82f);
            if (btnMove != null) btnMove.gameObject.SetActive(true);

            if (isRoomHost)
            {
                btnAction.gameObject.SetActive(true);
                btnTxt.text = "+ Thêm Máy";
                GameUITheme.SetButtonStyle(btnAction, GameUITheme.ButtonStyle.EmeraldConfirm);
            }
            else
            {
                btnAction.gameObject.SetActive(false);
            }
        }
    }

    private void OnEnterHeroSelectClicked()
    {
        if (!isRoomHost) return;
        EnterHeroSelectUIState(isInitiator: true);
    }

    private void EnterHeroSelectUIState(bool isInitiator)
    {
        roomPanel.SetActive(false);
        heroSelectPanel.SetActive(true);
        heroSelectionActive = true;
        heroSelectionSecondsRemaining = HeroSelectionDuration;
        autoLockTriggered = false;

        if (isInitiator)
        {
            foreach (var slot in AllSlots())
            {
                if (!slot.isOccupied) continue;
                slot.selectedHero = "";
                slot.isLocked = false;
            }

            if (!string.IsNullOrEmpty(currentRoomId))
            {
                var updatedState = BuildRoomStateFromLocalSlots("hero_select");
                StartCoroutine(ServerRoomService.PublishRoomStateRoutine(updatedState));
            }
        }

        RefreshHeroSelectUI();
        RefreshRoomUI();
    }

    private void Update()
    {
        if (settingsOverlay != null && settingsOverlay.gameObject.activeSelf && GameSettings.WasEscapePressedThisFrame())
        {
            CloseSettings();
        }

        if (!heroSelectionActive) return;

        heroSelectionSecondsRemaining = Mathf.Max(0f, heroSelectionSecondsRemaining - Time.unscaledDeltaTime);
        if (heroTimerText != null)
        {
            int sec = Mathf.CeilToInt(heroSelectionSecondsRemaining);
            heroTimerText.text = $"THỜI GIAN CHỌN: {sec}";
            bool urgent = sec <= 10;
            heroTimerText.color = urgent ? GameUITheme.CrimsonAlert : GameUITheme.GoldHighlight;
            if (heroTimerBgImage != null)
            {
                heroTimerBgImage.color = urgent
                    ? new Color(1.00f, 0.68f, 0.68f, 1f)
                    : Color.white;
            }
        }

        if (!autoLockTriggered && heroSelectionSecondsRemaining <= HeroAutoLockWindow)
        {
            autoLockTriggered = true;
            AutoLockUnconfirmedHumans();
            if (isRoomHost)
                TryCompleteHeroSelection();
        }
    }

    private void SelectHero(string heroName)
    {
        var slot = LocalHumanSlot;
        if (!heroSelectionActive || slot == null || !slot.isOccupied || slot.isBot || slot.isLocked)
            return;
        string[] heroes = GetAvailableHeroes();
        if (System.Array.IndexOf(heroes, heroName) < 0)
            return;

        slot.selectedHero = heroName;
        RefreshHeroSelectUI();
        RefreshRoomUI();

        if (!string.IsNullOrEmpty(currentRoomId))
            StartCoroutine(ServerRoomService.UpdateSingleSlotRoutine(currentRoomId, localSlotIndex, ToRemoteSlot(slot, slot.teamId)));
    }

    private void LockLocalSelection()
    {
        var slot = LocalHumanSlot;
        if (!heroSelectionActive || slot == null || slot.isBot || string.IsNullOrEmpty(slot.selectedHero))
            return;

        slot.isLocked = true;
        RefreshHeroSelectUI();
        RefreshRoomUI();

        if (!string.IsNullOrEmpty(currentRoomId))
            StartCoroutine(ServerRoomService.UpdateSingleSlotRoutine(currentRoomId, localSlotIndex, ToRemoteSlot(slot, slot.teamId)));

        if (isRoomHost)
            TryCompleteHeroSelection();
    }

    private void AutoLockUnconfirmedHumans()
    {
        var localSlot = LocalHumanSlot;
        if (localSlot != null && localSlot.isOccupied && !localSlot.isBot && !localSlot.isLocked)
        {
            if (string.IsNullOrEmpty(localSlot.selectedHero))
                localSlot.selectedHero = PickRandomAvailableHero();
            localSlot.isLocked = !string.IsNullOrEmpty(localSlot.selectedHero);
            if (!string.IsNullOrEmpty(currentRoomId))
                StartCoroutine(ServerRoomService.UpdateSingleSlotRoutine(currentRoomId, localSlotIndex, ToRemoteSlot(localSlot, localSlot.teamId)));
        }

        if (isRoomHost)
        {
            foreach (var slot in AllSlots())
            {
                if (!slot.isOccupied || slot.isBot || slot.isLocked) continue;
                if (string.IsNullOrEmpty(slot.selectedHero))
                    slot.selectedHero = PickRandomAvailableHero();
                slot.isLocked = !string.IsNullOrEmpty(slot.selectedHero);
            }
        }

        RefreshHeroSelectUI();
        RefreshRoomUI();
    }

    private void TryCompleteHeroSelection()
    {
        if (!heroSelectionActive || !isRoomHost) return;

        int humanCount = 0;
        foreach (var slot in AllSlots())
        {
            if (!slot.isOccupied || slot.isBot) continue;
            humanCount++;
            if (!slot.isLocked || string.IsNullOrEmpty(slot.selectedHero)) return;
        }
        if (humanCount == 0) return;

        foreach (var slot in AllSlots())
        {
            if (!slot.isOccupied || !slot.isBot) continue;
            slot.selectedHero = PickRandomAvailableHero();
            slot.isLocked = !string.IsNullOrEmpty(slot.selectedHero);
        }

        heroSelectionActive = false;
        currentLoadingStartUtcMs = GameServerConfig.UtcNowMs();
        if (currentMatchSeed == 0) currentMatchSeed = Random.Range(1000, int.MaxValue);

        if (!string.IsNullOrEmpty(currentRoomId))
        {
            var loadingState = BuildRoomStateFromLocalSlots("loading");
            loadingState.loadingStartUtcMs = currentLoadingStartUtcMs;
            loadingState.matchSeed = currentMatchSeed;
            loadingState.matchStarted = false;
            StartCoroutine(ServerRoomService.PublishRoomStateRoutine(loadingState));
        }

        RefreshRoomUI();
        BeginMatchLoad();
    }

    private string PickRandomAvailableHero()
    {
        string[] heroes = GetAvailableHeroes();
        if (heroes.Length == 0) return "";
        return heroes[Random.Range(0, heroes.Length)];
    }

    private void RefreshHeroSelectUI()
    {
        var slot = LocalHumanSlot;
        int totalHumans = 0;
        int lockedHumans = 0;
        foreach (var s in AllSlots())
        {
            if (!s.isOccupied || s.isBot) continue;
            totalHumans++;
            if (s.isLocked) lockedHumans++;
        }

        string selected = slot == null || string.IsNullOrEmpty(slot.selectedHero) ? "Chưa chọn tướng" : $"Đang chọn: {slot.selectedHero}";
        if (slot != null && slot.isLocked)
            selected = totalHumans > 1 ? $"Đã khóa: {slot.selectedHero} (Đang chờ người chơi khác: {lockedHumans}/{totalHumans})" : $"Đã khóa: {slot.selectedHero}";
        if (heroStatusText != null) heroStatusText.text = selected;

        if (lockSelectionButton != null)
        {
            lockSelectionButton.interactable = heroSelectionActive && slot != null && !slot.isLocked && !string.IsNullOrEmpty(slot.selectedHero);
            var label = lockSelectionButton.GetComponentInChildren<Text>();
            if (label != null) label.text = slot != null && slot.isLocked ? "✓  ĐÃ KHÓA TƯỚNG" : "KHÓA LỰA CHỌN";
            GameUITheme.SetButtonStyle(lockSelectionButton,
                slot != null && slot.isLocked ? GameUITheme.ButtonStyle.GoldPrimary : GameUITheme.ButtonStyle.EmeraldConfirm);
        }

        foreach (var pair in heroCards)
        {
            if (pair.Value == null) continue;
            bool isSelected = slot != null && slot.selectedHero == pair.Key;
            bool locked = slot != null && slot.isLocked && isSelected;

            var nameLabel = pair.Value.transform.Find("NameStrip/HeroNameLabel")?.GetComponent<Text>();
            if (nameLabel != null)
            {
                nameLabel.color = locked
                    ? GameUITheme.EmeraldReady
                    : isSelected ? GameUITheme.GoldHighlight : GameUITheme.TextPrimary;
            }

            var button = pair.Value.GetComponent<Button>();
            if (button != null) button.interactable = heroSelectionActive && (slot == null || !slot.isLocked);
            var outline = pair.Value.GetComponent<Outline>();
            if (outline != null)
            {
                outline.effectColor = locked
                    ? new Color(0.24f, 0.94f, 0.54f, 1f)
                    : isSelected ? new Color(1.00f, 0.86f, 0.30f, 1f) : new Color(0.91f, 0.77f, 0.42f, 0.58f);
                outline.effectDistance = isSelected ? new Vector2(4.5f, -4.5f) : new Vector2(2.5f, -2.5f);
            }
        }
    }

    private void SetLoadingProgress(float progress01, string status)
    {
        float clamped = Mathf.Clamp01(progress01);
        if (loadingStatusText != null && !string.IsNullOrEmpty(status))
            loadingStatusText.text = status;
        if (loadingProgressFill != null)
            loadingProgressFill.rectTransform.anchorMax = new Vector2(clamped, 1f);
        if (loadingPercentText != null)
            loadingPercentText.text = $"{Mathf.RoundToInt(clamped * 100f)}%";
    }

    private static void ConfigureUltraLightHdrpCamera(Camera cam)
    {
        if (cam == null) return;
        HDAdditionalCameraData hdCam = cam.GetComponent<HDAdditionalCameraData>();
        if (hdCam == null) hdCam = cam.gameObject.AddComponent<HDAdditionalCameraData>();

        hdCam.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
        hdCam.backgroundColorHDR = new Color(0.025f, 0.035f, 0.05f, 1f);
        hdCam.volumeLayerMask = 0;
        hdCam.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
        hdCam.customRenderingSettings = true;

        DisableHdrpFrameFeature(hdCam, FrameSettingsField.ShadowMaps);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.ContactShadows);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.ScreenSpaceShadows);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.VolumetricClouds);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.SSGI);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.SSR);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.TransparentSSR);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.SSAO);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.AtmosphericScattering);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.Volumetrics);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.SubsurfaceScattering);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.MotionVectors);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.ObjectMotionVectors);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.Distortion);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.Decals);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.Bloom);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.Postprocess);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.Antialiasing);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.ReflectionProbe);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.Water);
        DisableHdrpFrameFeature(hdCam, FrameSettingsField.WaterDecals);
    }

    private static void DisableHdrpFrameFeature(HDAdditionalCameraData hdCam, FrameSettingsField field)
    {
        hdCam.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
        hdCam.renderingPathCustomFrameSettings.SetEnabled(field, false);
    }

    private void SetLoadingTurboMode(bool active)
    {
        if (active == loadingTurboActive)
            return;

        loadingTurboActive = active;
        if (active)
        {
            savedBackgroundLoadingPriority = Application.backgroundLoadingPriority;
            savedAsyncUploadTimeSlice = QualitySettings.asyncUploadTimeSlice;
            savedAsyncUploadBufferSize = QualitySettings.asyncUploadBufferSize;

            Application.backgroundLoadingPriority = ThreadPriority.High;
            QualitySettings.asyncUploadTimeSlice = 32;
            QualitySettings.asyncUploadBufferSize = 128;
        }
        else
        {
            Application.backgroundLoadingPriority = savedBackgroundLoadingPriority;
            QualitySettings.asyncUploadTimeSlice = savedAsyncUploadTimeSlice;
            QualitySettings.asyncUploadBufferSize = savedAsyncUploadBufferSize;
        }
    }

    private void SetWorldCameraRendering(Camera worldCam, bool renderWorld)
    {
        if (worldCam != null && worldCam.enabled != renderWorld)
            worldCam.enabled = renderWorld;

        if (lobbyCamera != null)
        {
            bool keepLobbyCam = !renderWorld && loadingPanel != null && loadingPanel.activeSelf;
            if (lobbyCamera.enabled != keepLobbyCam)
                lobbyCamera.enabled = keepLobbyCam;
        }
    }

    private void BeginIdleLobbyPreload()
    {
        if (idlePreloadStarted || !isActiveAndEnabled)
            return;
        idlePreloadStarted = true;
        idlePreloadCoroutine = StartCoroutine(IdleLobbyPreloadRoutine());
    }

    private IEnumerator IdleLobbyPreloadRoutine()
    {
        yield return null;

        if (WadContentManager.IsWadModeActive)
        {
            // Chế độ .wad kiểu Liên Minh: chỉ nạp sẵn gói Common.wad nhẹ ở Lobby,
            // còn Map .wad và các Champion .wad chỉ mount khi vào trận để tiết kiệm RAM.
            yield return WadContentManager.MountSharedPackagesAsync();
            idlePreloadCoroutine = null;
            yield break;
        }

        ResourceRequest bannerReq = Resources.LoadAsync<BannerRuntimeAssets>("BannerRuntimeAssets");
        if (bannerReq != null)
            yield return bannerReq;

        ResourceRequest catalogReq = Resources.LoadAsync<ChampionCatalog>(ChampionCatalog.ResourcePath);
        if (catalogReq != null)
        {
            yield return catalogReq;
            if (catalogReq.asset is ChampionCatalog catalog)
            {
                ChampionCatalog.SetCached(catalog);
                if (catalog.entries != null)
                {
                    for (int i = 0; i < catalog.entries.Count; i++)
                    {
                        ChampionCatalog.Entry entry = catalog.entries[i];
                        if (entry != null && !string.IsNullOrEmpty(entry.heroId) && entry.prefab != null)
                            championPrefabCache[entry.heroId] = entry.prefab;
                    }
                }
            }
        }

        string[] heroes = GetAvailableHeroes();
        for (int i = 0; i < heroes.Length; i++)
        {
            string hero = heroes[i];
            if (championPrefabCache.ContainsKey(hero) && championPrefabCache[hero] != null)
                continue;

            ResourceRequest heroReq = Resources.LoadAsync<GameObject>($"Champions/{hero}/{hero}");
            if (heroReq != null)
            {
                yield return heroReq;
                if (heroReq.asset is GameObject loadedPrefab)
                    championPrefabCache[hero] = loadedPrefab;
            }
            yield return null;
        }

        idlePreloadCoroutine = null;
    }

    private void BeginMatchLoad()
    {
        if (isLoadingMatch)
            return;

        StopRoomPolling();
        isLoadingMatch = true;
        matchLoadRequested = true;
        matchLoadStartTime = Time.realtimeSinceStartup;
        sceneLoadDurationSeconds = 0f;
        if (currentLoadingStartUtcMs <= 0)
            currentLoadingStartUtcMs = GameServerConfig.UtcNowMs();

        MatchManager.SetMatchLoading(true);
        settingsOverlay?.Hide();
        if (patcherPanel != null) patcherPanel.SetActive(false);
        authPanel.SetActive(false);
        menuPanel.SetActive(false);
        roomPanel.SetActive(false);
        heroSelectPanel.SetActive(false);
        lobbyCanvas.gameObject.SetActive(true);
        loadingPanel.SetActive(true);
        if (loadingTipText != null && LoadingTips.Length > 0)
            loadingTipText.text = LoadingTips[Random.Range(0, LoadingTips.Length)];
        SetLoadingProgress(0.02f, "Đang tải bản đồ World...");
        SetLoadingTurboMode(true);

        if (matchLoadCoroutine != null)
            StopCoroutine(matchLoadCoroutine);
        matchLoadCoroutine = StartCoroutine(LoadWorldSceneRoutine());
    }

    private IEnumerator LoadWorldSceneRoutine()
    {
        yield return null;

        string targetSceneToLoad = WorldSceneName;
        float sceneProgressStart = 0.02f;

        if (WadContentManager.IsWadModeActive && WadContentManager.HasMapPackage(WorldSceneName))
        {
            bool mapMounted = false;
            string mountedScenePath = null;
            string mountError = null;

            SetLoadingProgress(0.02f, $"Đang mở gói bản đồ {WorldSceneName}.wad...");
            yield return WadContentManager.MountMapAsync(
                WorldSceneName,
                (ok, scenePath, err) =>
                {
                    mapMounted = ok;
                    mountedScenePath = scenePath;
                    mountError = err;
                },
                p => SetLoadingProgress(0.02f + 0.10f * p, $"Đang nạp gói bản đồ {WorldSceneName}.wad..."));

            if (!mapMounted || string.IsNullOrEmpty(mountedScenePath))
            {
                Debug.LogError($"[LobbyManager] Không thể mount gói bản đồ '{WorldSceneName}.wad': {mountError}");
                AbortMatchLoad();
                yield break;
            }

            targetSceneToLoad = mountedScenePath;
            sceneProgressStart = 0.12f;
        }

        AsyncOperation op = null;
        try
        {
            op = SceneManager.LoadSceneAsync(targetSceneToLoad, LoadSceneMode.Single);
        }
        catch (System.Exception exception)
        {
            Debug.LogError($"[LobbyManager] Không thể tải scene '{targetSceneToLoad}': {exception.Message}");
            AbortMatchLoad();
            yield break;
        }

        if (op == null)
        {
            Debug.LogError($"[LobbyManager] LoadSceneAsync trả về null cho scene '{targetSceneToLoad}'.");
            AbortMatchLoad();
            yield break;
        }

        op.priority = 100;
        float sceneProgressSpan = 0.25f - sceneProgressStart;

        while (!op.isDone)
        {
            float sceneRatio = Mathf.Clamp01(op.progress / 0.9f);
            SetLoadingProgress(sceneProgressStart + sceneProgressSpan * sceneRatio, "Đang tải bản đồ World...");
            yield return null;
        }

        sceneLoadDurationSeconds = Time.realtimeSinceStartup - matchLoadStartTime;
        SetLoadingProgress(0.25f, "Đã tải xong bản đồ. Đang chuẩn bị tướng...");
    }

    private void AbortMatchLoad()
    {
        SetLoadingTurboMode(false);
        matchLoadRequested = false;
        isLoadingMatch = false;
        matchLoadCoroutine = null;
        MatchManager.SetMatchLoading(false);
        if (loadingPanel != null) loadingPanel.SetActive(false);
        if (heroSelectPanel != null) heroSelectPanel.SetActive(true);
        if (lobbyCamera != null) lobbyCamera.enabled = true;
        heroSelectionActive = false;
    }

    public void OnWorldSceneLoaded()
    {
        if (!matchLoadRequested)
        {
            if (lobbyCamera != null)
                lobbyCamera.enabled = false;
            return;
        }

        matchLoadRequested = false;
        if (matchLoadCoroutine != null)
            StopCoroutine(matchLoadCoroutine);
        matchLoadCoroutine = StartCoroutine(PrepareMatchAndEnterRoutine());
    }

    private struct SpawnEntry
    {
        public int slotIndex;
        public SlotData slot;
        public bool isLocal;
        public bool isRemoteHuman;
        public string heroName;
    }

    private IEnumerator PrepareMatchAndEnterRoutine()
    {
        float prepStartTime = Time.realtimeSinceStartup;
        if (sceneLoadDurationSeconds <= 0f && matchLoadStartTime > 0f)
            sceneLoadDurationSeconds = prepStartTime - matchLoadStartTime;

        MatchManager.SetMatchLoading(true);
        SetLoadingTurboMode(true);

        cachedOrbitCamera = FindAnyObjectByType<ThirdPersonOrbitCamera>();
        Camera activeCam = Camera.main;
        if (activeCam == null && cachedOrbitCamera != null)
            activeCam = cachedOrbitCamera.GetComponent<Camera>();
        cachedWorldCamera = activeCam;
        SetWorldCameraRendering(activeCam, false);

        yield return null;

        ChampionClothUtility.ClearRuntimePreBuildCache();

        cachedWaterSurface = FindAnyObjectByType<WaterSurface>();
        cachedSuimono = cachedWaterSurface == null ? FindAnyObjectByType<Suimono.Core.SuimonoModule>() : null;

        if (GraphicsQualityController.Instance != null)
        {
            if (activeCam != null) activeCam.enabled = true;
            GraphicsQualityController.Instance.ApplyQuality(GameSettings.GraphicsQuality);
        }
        else
        {
            ChampionClothUtility.ConfigureGlobalPerformance();
        }
        SetWorldCameraRendering(activeCam, false);

        // Tắt Hsin / Nakroth đặt sẵn trong scene World (chỉ lấy tọa độ dự phòng)
        Vector3 fallbackAnchor = Vector3.zero;
        bool hasFallbackAnchor = false;
        foreach (var placed in FindObjectsByType<HsinMovement>())
        {
            if (!hasFallbackAnchor)
            {
                fallbackAnchor = placed.transform.position;
                hasFallbackAnchor = true;
            }
            placed.gameObject.SetActive(false);
        }
        foreach (var placedNakroth in FindObjectsByType<NakrothBattleController>())
        {
            if (!hasFallbackAnchor)
            {
                fallbackAnchor = placedNakroth.transform.position;
                hasFallbackAnchor = true;
            }
            placedNakroth.gameObject.SetActive(false);
        }
        foreach (var placedMundo in FindObjectsByType<DrMundoBattleController>())
        {
            if (!hasFallbackAnchor)
            {
                fallbackAnchor = placedMundo.transform.position;
                hasFallbackAnchor = true;
            }
            placedMundo.gameObject.SetActive(false);
        }

        // Thu thập toàn bộ slot đang có người chơi (local + remote human) và bot (0..9)
        var spawnEntries = new List<SpawnEntry>(10);
        int localIdx = localSlotIndex >= 0 && localSlotIndex < 10 ? localSlotIndex : 0;
        P2PNetworkManager.Instance?.UpdateLocalSlotIndex(localIdx);
        SlotData localSlotData = GetSlotByIndex(localIdx);
        if (localSlotData != null && localSlotData.isOccupied && !localSlotData.isBot)
        {
            string hero = string.IsNullOrEmpty(localSlotData.selectedHero) ? "Hsin" : localSlotData.selectedHero;
            spawnEntries.Add(new SpawnEntry { slotIndex = localIdx, slot = localSlotData, isLocal = true, isRemoteHuman = false, heroName = hero });
        }

        for (int idx = 0; idx < 10; idx++)
        {
            if (idx == localIdx) continue;
            SlotData s = GetSlotByIndex(idx);
            if (s == null || !s.isOccupied) continue;
            string hero = string.IsNullOrEmpty(s.selectedHero) ? "Hsin" : s.selectedHero;
            spawnEntries.Add(new SpawnEntry
            {
                slotIndex = idx,
                slot = s,
                isLocal = false,
                isRemoteHuman = !s.isBot,
                heroName = hero
            });
        }

        // Tách tướng duy nhất đầu tiên để Prebuild MagicaCloth & GPU warmup đúng 1 lần
        var firstOfEachHero = new List<SpawnEntry>(spawnEntries.Count);
        var duplicateHeroEntries = new List<SpawnEntry>(spawnEntries.Count);
        var uniqueHeroCounts = new Dictionary<string, int>(spawnEntries.Count);
        for (int i = 0; i < spawnEntries.Count; i++)
        {
            var e = spawnEntries[i];
            if (!uniqueHeroCounts.TryGetValue(e.heroName, out int existingCount))
            {
                uniqueHeroCounts[e.heroName] = 1;
                firstOfEachHero.Add(e);
            }
            else
            {
                uniqueHeroCounts[e.heroName] = existingCount + 1;
                duplicateHeroEntries.Add(e);
            }
        }

        // Tính trước tọa độ spawn theo đúng thứ tự slot chuẩn 0..9 từ cùng matchSeed
        // để Host và mọi Client luôn tạo ra bộ vị trí spawn giống hệt nhau (không bị tráo vị trí giữa các máy).
        List<Vector3> bannerPositions = SpawnPointFinder.CollectBannerPositions();
        var usedSpawns = new List<Vector3>(spawnEntries.Count);
        var spawnPosBySlot = new Dictionary<int, Vector3>(spawnEntries.Count);
        var deterministicRng = currentMatchSeed != 0 ? new System.Random(currentMatchSeed) : new System.Random();

        for (int slotIdx = 0; slotIdx < 10; slotIdx++)
        {
            SlotData s = GetSlotByIndex(slotIdx);
            if (s == null || !s.isOccupied) continue;

            if (SpawnPointFinder.TryFindRandomSpawnAroundBanner(
                bannerPositions,
                usedSpawns,
                out Vector3 validGround,
                out int chosenBanner,
                cachedWaterSurface,
                cachedSuimono,
                SpawnPointFinder.DefaultBannerSpawnRadius,
                SpawnPointFinder.DefaultMinPlayerSpacing,
                deterministicRng))
            {
                usedSpawns.Add(validGround);
                spawnPosBySlot[slotIdx] = validGround;
            }
            else
            {
                Vector3 fb = hasFallbackAnchor ? fallbackAnchor : Vector3.zero;
                usedSpawns.Add(fb);
                spawnPosBySlot[slotIdx] = fb;
                Debug.LogWarning($"[LobbyManager] Không tìm được điểm cách 100m quanh cờ cho slot {slotIdx}, dùng điểm dự phòng {fb}.");
            }
        }

        Vector3 NextValidBannerOffsetSpawn(int slotIdx)
        {
            if (spawnPosBySlot.TryGetValue(slotIdx, out Vector3 precomputed))
                return precomputed;
            Vector3 fb = hasFallbackAnchor ? fallbackAnchor : Vector3.zero;
            spawnPosBySlot[slotIdx] = fb;
            return fb;
        }

        var spawnedCharacters = new List<GameObject>(spawnEntries.Count);
        var spawnedBySlot = new Dictionary<int, GameObject>(spawnEntries.Count);
        var uniqueHeroRepresentatives = new List<KeyValuePair<GameObject, int>>(firstOfEachHero.Count);
        GameObject localPlayerGo = null;
        bool isOnlineWithRemoteHumans = P2PNetworkManager.Instance != null
            && P2PNetworkManager.Instance.IsOnlineRoomSession
            && CountHumans() > 1;

        // ── Bước 1: Nạp Magica Cloth & Warmup GPU Model ĐÚNG 1 LẦN cho mỗi tướng duy nhất ──
        float heroPhaseStart = Time.realtimeSinceStartup;
        int uniqueCount = Mathf.Max(1, firstOfEachHero.Count);
        for (int u = 0; u < firstOfEachHero.Count; u++)
        {
            var entry = firstOfEachHero[u];
            float sliceStart = 0.25f + 0.33f * u / uniqueCount;
            float sliceWidth = 0.33f / uniqueCount;

            SetLoadingProgress(sliceStart, $"Đang nạp dữ liệu tướng {entry.heroName} ({u + 1}/{firstOfEachHero.Count})...");

            if (WadContentManager.IsWadModeActive && WadContentManager.HasChampionPackage(entry.heroName))
            {
                yield return WadContentManager.MountChampionAsync(
                    entry.heroName,
                    onProgress: p => SetLoadingProgress(
                        sliceStart + sliceWidth * 0.20f * p,
                        $"Đang nạp gói {entry.heroName}.wad ({u + 1}/{firstOfEachHero.Count})..."));
            }

            GameObject heroPrefab = LoadChampionPrefab(entry.heroName);
            if (heroPrefab != null)
            {
                HsinAudio.PrewarmPrefabAudio(heroPrefab);
                ChampionClothUtility.WarmupPreBuildAssets(heroPrefab);
                var hsinMov = heroPrefab.GetComponent<HsinMovement>();
                GameObject secondaryPrefab = hsinMov != null && hsinMov.foxModelPrefab != null
                    ? hsinMov.foxModelPrefab
                    : ChampionCatalog.ResolveHeroSecondaryFormPrefab(entry.heroName);
                if (secondaryPrefab != null)
                    ChampionClothUtility.WarmupPreBuildAssets(secondaryPrefab);
            }

            Vector3 spawnPos = NextValidBannerOffsetSpawn(entry.slotIndex);
            GameObject character = SpawnChampion(entry, spawnPos, isOnlineWithRemoteHumans);
            if (character == null) continue;

            if (entry.isLocal) localPlayerGo = character;

            spawnedCharacters.Add(character);
            spawnedBySlot[entry.slotIndex] = character;
            uniqueHeroRepresentatives.Add(new KeyValuePair<GameObject, int>(character, uniqueHeroCounts[entry.heroName]));

            yield return ChampionClothUtility.PrebuildFirstChampionInstanceRoutine(
                character,
                entry.heroName,
                timeoutSeconds: 20f,
                onProgress: (done, total) =>
                {
                    float frac = total > 0 ? (float)done / total : 1f;
                    SetLoadingProgress(
                        sliceStart + sliceWidth * 0.75f * frac,
                        $"Đang nạp Magica Cloth tướng {entry.heroName} ({u + 1}/{firstOfEachHero.Count}): {done}/{total}");
                });

            SetLoadingProgress(sliceStart + sliceWidth * 0.85f, $"Đang nạp shader & model tướng {entry.heroName}...");
            yield return WarmupChampionModelOnGpuRoutine(character, activeCam);
        }
        float heroPhaseDuration = Time.realtimeSinceStartup - heroPhaseStart;

        // ── Bước 2: Spawn các nhân vật trùng tướng & gắn Magica Cloth dùng chung ──
        float botPhaseStart = Time.realtimeSinceStartup;
        int dupCount = duplicateHeroEntries.Count;
        if (dupCount > 0)
        {
            SetLoadingProgress(0.60f, $"Đang đặt người chơi vào bản đồ (0/{dupCount})...");
            var duplicateByHero = new Dictionary<string, List<GameObject>>(2);
            float sliceStart = Time.realtimeSinceStartup;

            for (int i = 0; i < dupCount; i++)
            {
                var entry = duplicateHeroEntries[i];
                Vector3 spawnPos = NextValidBannerOffsetSpawn(entry.slotIndex);
                GameObject character = SpawnChampion(entry, spawnPos, isOnlineWithRemoteHumans);
                if (character == null) continue;

                if (entry.isLocal) localPlayerGo = character;

                spawnedCharacters.Add(character);
                spawnedBySlot[entry.slotIndex] = character;
                if (!duplicateByHero.TryGetValue(entry.heroName, out List<GameObject> group))
                {
                    group = new List<GameObject>(dupCount);
                    duplicateByHero[entry.heroName] = group;
                }
                group.Add(character);

                if (Time.realtimeSinceStartup - sliceStart >= 0.025f)
                {
                    float p = 0.60f + 0.06f * (i + 1) / dupCount;
                    SetLoadingProgress(p, $"Đang đặt người chơi vào bản đồ ({spawnedCharacters.Count}/{spawnEntries.Count})...");
                    yield return null;
                    sliceStart = Time.realtimeSinceStartup;
                }
            }

            SetLoadingProgress(0.67f, "Đang gắn dữ liệu Magica Cloth dùng chung...");
            foreach (KeyValuePair<string, List<GameObject>> kv in duplicateByHero)
            {
                yield return ChampionClothUtility.AttachSharedClothsBatchRoutine(kv.Value, kv.Key);
            }
        }
        float botPhaseDuration = Time.realtimeSinceStartup - botPhaseStart;

        for (int i = 0; i < spawnedCharacters.Count; i++)
        {
            ChampionClothUtility.ConfigureDistanceCulling(
                spawnedCharacters[i],
                localPlayerGo,
                ChampionClothUtility.ClothSimulationRadius,
                enableCulling: true,
                keepMesh: true);
        }

        // ── Bước 3: Prewarm toàn bộ VFX (bao gồm FX_LootDrop_Blue) vào VfxPool ──
        float vfxPhaseStart = Time.realtimeSinceStartup;
        SetLoadingProgress(0.70f, "Đang nạp & biên dịch toàn bộ VFX...");
        var extraVfx = new List<GameObject>(2);
        GameObject hitVfx = ChampionCatalog.ResolveSharedHitVfxPrefab();
#if UNITY_EDITOR
        if (hitVfx == null)
            hitVfx = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Champions/Hsin/VFX/Hit.prefab");
#endif
        if (hitVfx != null) extraVfx.Add(hitVfx);

        GameObject spawnDropVfx = PlayerSpawnSequence.ResolveSpawnDropVfxPrefab();
        if (spawnDropVfx != null) extraVfx.Add(spawnDropVfx);

        var vfxRequests = VfxPool.BuildPrewarmRequestsByArchetype(uniqueHeroRepresentatives, extraVfx);
        if (activeCam == null) activeCam = Camera.main;

        yield return VfxPool.Instance.PrewarmRoutine(
            vfxRequests,
            activeCam,
            (p, msg) => SetLoadingProgress(0.70f + 0.22f * p, msg),
            setWarmupCameraActive: renderOn => SetWorldCameraRendering(activeCam, renderOn));
        float vfxPhaseDuration = Time.realtimeSinceStartup - vfxPhaseStart;

        // ── Bước 3.5: Prewarm HUD (bao gồm StaminaArcHUD) & EntityStreaming ──
        SetLoadingProgress(0.93f, "Đang khởi tạo giao diện & hiệu ứng chiến đấu...");
        DamageScreenBorderHUD.Prewarm();
        TeammateIndicatorHUD.Prewarm();
        StaminaArcHUD.Prewarm();
        MinimapHUD.Prewarm();
        SkillCooldownHUD.Prewarm();
        DamageNumberDisplay.Prewarm(8);
        TargetedSkillPreviewPointer.PrewarmTexture();
        if (localPlayerGo != null)
        {
            localPlayerGo.GetComponent<PlayerAimAssist>()?.PrewarmVisuals();
            localPlayerGo.GetComponent<HsinWaterInteraction>()?.PrewarmWaterDecal();
        }
        yield return null;

        if (EntityStreamingManager.Instance != null)
        {
            SetLoadingProgress(0.95f, "Đang tối ưu hiển thị nhân vật...");
            yield return EntityStreamingManager.Instance.PrewarmEntitiesRoutine(spawnedCharacters);
        }

        // ── Bước 3.8: Đồng bộ chờ tất cả người chơi load xong HOẶC sau 60 giây người đã load xong vào trước ──
        yield return WaitForAllPlayersLoadedOrTimeoutRoutine(spawnPosBySlot, spawnedBySlot);

        // ── Bước 4: Tắt turbo, kích hoạt P2P trực tiếp trong trận, kích hoạt chuỗi Spawn 1.5s / 5s & mở trận ──
        SetLoadingProgress(0.99f, "Đang mở chiến trường...");
        GarbageCollector.CollectIncremental(15_000_000UL);
        SetLoadingTurboMode(false);
        SetWorldCameraRendering(activeCam, true);
        MatchManager.SetMatchLoading(false);

        if (GraphicsQualityController.Instance != null)
            GraphicsQualityController.Instance.ApplyQuality(GameSettings.GraphicsQuality);

        // Nếu nhận tọa độ spawn chuẩn từ Host qua P2P, đồng bộ lại vị trí trước khi bắt đầu chuỗi rơi 1.5s
        if (P2PNetworkManager.Instance != null && P2PNetworkManager.Instance.ReceivedInitialSpawns.Count > 0)
        {
            foreach (KeyValuePair<int, Vector3> kv in P2PNetworkManager.Instance.ReceivedInitialSpawns)
            {
                spawnPosBySlot[kv.Key] = kv.Value;
            }
        }

        // Bắt đầu chuỗi xuất hiện: ẩn model 1.5s -> hiện trên cao + Jump xuống + VFX FX_LootDrop_Blue (không loop) -> mở di chuyển sau 5s
        foreach (KeyValuePair<int, GameObject> kv in spawnedBySlot)
        {
            GameObject character = kv.Value;
            if (character == null) continue;
            Vector3 targetGround = spawnPosBySlot.TryGetValue(kv.Key, out Vector3 p) ? p : character.transform.position;
            PlayerSpawnSequence seq = character.GetComponent<PlayerSpawnSequence>();
            if (seq == null) seq = character.AddComponent<PlayerSpawnSequence>();
            seq.BeginInitialMatchSpawn(
                targetGround,
                PlayerSpawnSequence.DefaultInitialHiddenDelay,
                PlayerSpawnSequence.DefaultInitialControlUnlockDelay,
                spawnDropVfx);
        }

        if (EntityStreamingManager.Instance != null)
            EntityStreamingManager.Instance.ForceRefreshImmediate();

        // Chuyển hẳn lưu lượng trong trận sang P2P trực tiếp (KHÔNG polling Firebase trong trận!)
        if (P2PNetworkManager.Instance != null && P2PNetworkManager.Instance.IsOnlineRoomSession)
        {
            P2PNetworkManager.Instance.BeginActiveMatchSync();
        }

        if (MatchManager.Instance != null)
        {
            MatchManager.Instance.StartMatch(blueSlots, redSlots);
        }
        else
        {
            Debug.LogError("[LobbyManager] Không tìm thấy MatchManager sau khi tải World.");
        }

        if (UnityEngine.EventSystems.EventSystem.current != null)
            UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(null);

        if (cachedOrbitCamera != null)
            cachedOrbitCamera.SetCursorLock(cachedOrbitCamera.lockCursor);

        SetLoadingProgress(1f, "Sẵn sàng!");
        isLoadingMatch = false;
        matchLoadCoroutine = null;
        loadingPanel.SetActive(false);
        lobbyCanvas.gameObject.SetActive(false);
        if (lobbyCamera != null)
            lobbyCamera.enabled = false;

        float totalTime = matchLoadStartTime > 0f
            ? (Time.realtimeSinceStartup - matchLoadStartTime)
            : (Time.realtimeSinceStartup - prepStartTime);
        Debug.Log($"[LobbyManager] Tải trận hoàn tất trong {totalTime:F2}s (Scene: {sceneLoadDurationSeconds:F2}s | Tướng+Cloth: {heroPhaseDuration:F2}s | Bot: {botPhaseDuration:F2}s | VFX: {vfxPhaseDuration:F2}s).");
    }

    /// <summary>
    /// Chờ tất cả người chơi trong phòng tải xong bản đồ World rồi mới đồng loạt vào trận;
    /// nếu quá 60 giây (1 phút) kể từ lúc bắt đầu tải, những người đã tải xong sẽ vào trận trước.
    /// </summary>
    private IEnumerator WaitForAllPlayersLoadedOrTimeoutRoutine(
        Dictionary<int, Vector3> spawnPosBySlot,
        Dictionary<int, GameObject> spawnedBySlot)
    {
        int totalHumans = CountHumans();
        var net = P2PNetworkManager.Instance;
        string myUid = ServerAuthService.CurrentSession.uid;

        if (net != null && net.IsOnlineRoomSession)
        {
            net.BroadcastLocalLoadedReady();
        }

        if (!string.IsNullOrEmpty(currentRoomId) && !string.IsNullOrEmpty(myUid))
        {
            yield return ServerRoomService.MarkPeerLoadedRoutine(currentRoomId, myUid);
        }

        // Phòng chỉ có 1 người chơi thật (còn lại là máy) -> vào trận ngay không phải chờ ai khác
        if (totalHumans <= 1 || string.IsNullOrEmpty(currentRoomId))
        {
            if (isRoomHost && !string.IsNullOrEmpty(currentRoomId))
                yield return ServerRoomService.MarkMatchStartedRoutine(currentRoomId);
            yield break;
        }

        float localWaitStartRealtime = Time.realtimeSinceStartup;
        float nextPollTime = 0f;

        while (true)
        {
            double elapsedSinceLoadStart = currentLoadingStartUtcMs > 0
                ? (GameServerConfig.UtcNowMs() - currentLoadingStartUtcMs) * 0.001
                : (Time.realtimeSinceStartup - matchLoadStartTime);
            // Dự phòng nếu đồng hồ máy chênh lệch mạnh
            if (elapsedSinceLoadStart < 0 || elapsedSinceLoadStart > 300)
                elapsedSinceLoadStart = Time.realtimeSinceStartup - localWaitStartRealtime;

            float remaining = Mathf.Max(0f, MaxLoadingWaitSeconds - (float)elapsedSinceLoadStart);

            int loadedHumans = CountLoadedHumansCombined(latestRoomSnapshot, net, myUid);
            string pingLabel = (net != null && net.IsConnectedToServer)
                ? (net.ServerRttMs > 0 ? $"Ping {net.ServerRttMs}ms" : "Server OK")
                : "Đang nối Server...";

            SetLoadingProgress(
                0.97f,
                $"Đã tải xong! Đang chờ người chơi khác ({loadedHumans}/{totalHumans}) • Tự vào sau {Mathf.CeilToInt(remaining)}s • {pingLabel}");

            bool allLoaded = loadedHumans >= totalHumans;
            bool timedOut = remaining <= 0f;
            bool matchAlreadyStarted = (latestRoomSnapshot?.state?.matchStarted ?? false)
                || (net != null && net.HasReceivedMatchStartPacket);

            if (allLoaded || timedOut || matchAlreadyStarted)
            {
                if (isRoomHost)
                {
                    net?.BroadcastMatchStartSpawns(spawnPosBySlot);
                    yield return ServerRoomService.MarkMatchStartedRoutine(currentRoomId);
                }
                break;
            }

            if (Time.realtimeSinceStartup >= nextPollTime)
            {
                nextPollTime = Time.realtimeSinceStartup + LoadingPollIntervalSeconds;
                yield return ServerRoomService.FetchRoomRoutine(currentRoomId, (ok, snap, _) =>
                {
                    if (ok && snap != null)
                    {
                        latestRoomSnapshot = snap;
                        net?.SyncFromRoomSnapshot(snap);
                    }
                });
                net?.BroadcastLocalLoadedReady();
            }
            else
            {
                yield return null;
            }
        }
    }

    private int CountLoadedHumansCombined(ServerRoomService.RoomSnapshot snap, P2PNetworkManager net, string localUid)
    {
        int loaded = 0;
        foreach (var slot in AllSlots())
        {
            if (!slot.isOccupied || slot.isBot) continue;
            string uid = slot.uid;
            bool ready = uid == localUid
                || (net != null && net.IsPeerReportedLoadedViaServer(uid))
                || (snap != null && snap.readyPeers.TryGetValue(uid, out bool srvReady) && srvReady)
                || (snap != null && snap.peers.TryGetValue(uid, out var peer) && peer != null && peer.isLoaded);
            if (ready) loaded++;
        }
        return loaded;
    }

    private IEnumerator WarmupChampionModelOnGpuRoutine(GameObject character, Camera cam)
    {
        if (character == null || cam == null)
            yield break;

        bool prevOrbitEnabled = cachedOrbitCamera != null && cachedOrbitCamera.enabled;
        Vector3 prevCamPos = cam.transform.position;
        Quaternion prevCamRot = cam.transform.rotation;

        if (cachedOrbitCamera != null)
            cachedOrbitCamera.enabled = false;

        SetWorldCameraRendering(cam, true);
        try
        {
            Vector3 focus = character.transform.position + Vector3.up * 1.1f;
            Vector3 forward = character.transform.forward;
            if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
            cam.transform.position = focus + forward.normalized * 3.5f + Vector3.up * 0.35f;
            cam.transform.LookAt(focus);

            yield return null;

            HsinMovement hsin = character.GetComponent<HsinMovement>();
            GameObject fox = hsin != null ? hsin.foxModelInstance : null;
            if (fox != null && !fox.activeSelf)
            {
                fox.SetActive(true);
                yield return null;
                fox.SetActive(false);
            }

#if UNITY_EDITOR
            float waitStart = Time.realtimeSinceStartup;
            while (UnityEditor.ShaderUtil.anythingCompiling && Time.realtimeSinceStartup - waitStart < 30f)
                yield return null;
#endif
        }
        finally
        {
            cam.transform.SetPositionAndRotation(prevCamPos, prevCamRot);
            if (cachedOrbitCamera != null)
                cachedOrbitCamera.enabled = prevOrbitEnabled;
            SetWorldCameraRendering(cam, false);
        }
    }

    private GameObject SpawnChampion(SpawnEntry entry, Vector3 pos, bool isOnlineWithRemoteHumans)
    {
        SlotData data = entry.slot;
        bool isLocalPlayer = entry.isLocal;
        string heroName = string.IsNullOrEmpty(entry.heroName) ? "Hsin" : entry.heroName;
        GameObject prefab = LoadChampionPrefab(heroName);
        if (prefab == null)
        {
            Debug.LogError($"[LobbyManager] Không tìm thấy prefab cho tướng '{heroName}'.");
            return null;
        }

        var character = Instantiate(prefab, pos, Quaternion.identity);
        character.name = $"{heroName}_{data.playerName}_Team{data.teamId}";
        character.tag = isLocalPlayer ? "Player" : "Untagged";

        if (ChampionClothUtility.HasCachedChampionCloth(heroName))
            ChampionClothUtility.ApplySharedRuntimePreBuild(character, heroName);

        var playerEntity = character.GetComponent<PlayerEntity>();
        if (playerEntity == null) playerEntity = character.AddComponent<PlayerEntity>();
        playerEntity.HeroId = heroName;
        playerEntity.NetworkSlotIndex = entry.slotIndex;
        playerEntity.NetworkOwnerUid = data.uid ?? string.Empty;
        playerEntity.ManagedRespawnEnabled = true;

        // Nạp config chỉ số & JSON sát thương từ WAD / ChampionCatalog (hoặc Editor fallback) trước khi đọc MaxHealth
        TextAsset heroCfg = ChampionCatalog.ResolveHeroConfigJson(heroName);
        TextAsset heroDmg = ChampionCatalog.ResolveHeroDamageJson(heroName);
#if UNITY_EDITOR
        if (heroCfg == null)
            heroCfg = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>($"Assets/Champions/{heroName}/Data/{heroName}-config.json");
        if (heroDmg == null)
            heroDmg = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>($"Assets/Champions/{heroName}/Data/{heroName}-damage.json");
#endif
        if (heroCfg != null)
            playerEntity.SetChampionConfigJson(heroCfg, resetHealthToMax: true);
        if (heroDmg != null)
            playerEntity.SetChampionDamageJson(heroDmg);

        int championMaxHealth = playerEntity.MaxHealth;
        int startingHealth = data.hp <= 0 || data.maxHp <= 0 || data.hp >= data.maxHp
            ? championMaxHealth
            : Mathf.Min(data.hp, championMaxHealth);
        data.maxHp = championMaxHealth;
        data.hp = startingHealth;

        var characterController = character.GetComponent<CharacterController>();
        if (characterController == null) characterController = character.AddComponent<CharacterController>();
        characterController.height = 1.7f;
        characterController.radius = 0.35f;
        characterController.center = new Vector3(0f, 0.85f, 0f);
        characterController.stepOffset = 0.25f;
        characterController.slopeLimit = 50f;
        characterController.skinWidth = 0.08f;
        characterController.minMoveDistance = 0f;
        characterController.detectCollisions = playerEntity == null || playerEntity.CollisionEnabled;
        characterController.enabled = true;
        playerEntity.RefreshCollisionState();

        if (character.GetComponent<PlayerCollisionPush>() == null)
            character.AddComponent<PlayerCollisionPush>();
        if (character.GetComponent<PlayerStamina>() == null)
            character.AddComponent<PlayerStamina>();
        if (character.GetComponent<PlayerSpawnSequence>() == null)
            character.AddComponent<PlayerSpawnSequence>();

        HsinFootIK footIK = null;
        HsinHeadLookIK headLookIK = null;
        if (heroName == "Hsin")
        {
            footIK = character.GetComponent<HsinFootIK>();
            if (footIK == null) footIK = character.AddComponent<HsinFootIK>();
            footIK.lowerUntilFootTouchesCollider = false;
            footIK.stepUpFromFootContacts = false;
            footIK.disableControllerAutoStep = false;

            headLookIK = character.GetComponent<HsinHeadLookIK>();
            if (headLookIK == null) headLookIK = character.AddComponent<HsinHeadLookIK>();
        }

        var animator = character.GetComponent<Animator>() ?? character.GetComponentInChildren<Animator>(true);
        if (animator == null) animator = character.AddComponent<Animator>();
        animator.applyRootMotion = false;
        animator.cullingMode = isLocalPlayer ? AnimatorCullingMode.AlwaysAnimate : AnimatorCullingMode.CullUpdateTransforms;
        bool needAnimatorRebind = false;
        if (animator.runtimeAnimatorController == null)
        {
            var controller = Resources.Load<RuntimeAnimatorController>($"Champions/{heroName}/{heroName}_AnimatorController");
#if UNITY_EDITOR
            if (controller == null && heroName == "Hsin")
                controller = UnityEditor.AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/Champions/Hsin/Hsin_AnimatorController.controller");
#endif
            if (controller != null)
            {
                animator.runtimeAnimatorController = controller;
                needAnimatorRebind = true;
            }
        }
#if UNITY_EDITOR
        if (animator.avatar == null && heroName == "Hsin")
        {
            foreach (var asset in UnityEditor.AssetDatabase.LoadAllAssetsAtPath("Assets/Champions/Hsin/Hsin.fbx"))
            {
                if (asset is Avatar avatar)
                {
                    animator.avatar = avatar;
                    needAnimatorRebind = true;
                    break;
                }
            }
        }
#endif
        if (needAnimatorRebind)
        {
            animator.Rebind();
            animator.Update(0f);
        }

        bool isRemoteControlled = !isLocalPlayer && (entry.isRemoteHuman || (isOnlineWithRemoteHumans && !isRoomHost));
        playerEntity.IsRemoteNetworkPlayer = isRemoteControlled;

        Camera worldCam = cachedWorldCamera != null
            ? cachedWorldCamera
            : (cachedOrbitCamera != null ? cachedOrbitCamera.GetComponent<Camera>() : Camera.main);

        if (heroName == "Hsin")
        {
            var movement = character.GetComponent<HsinMovement>();
            if (movement == null) movement = character.AddComponent<HsinMovement>();
            movement.enabled = true;
            movement.ConfigureAsPlayer(data.playerName, data.teamId, isLocalPlayer, startingHealth);
            movement.footIK = footIK;
            movement.headLookIK = headLookIK;
            movement.desiredRotation = character.transform.rotation;
            movement.animator = animator;
            Transform worldCamTransform = worldCam != null ? worldCam.transform : (cachedOrbitCamera != null ? cachedOrbitCamera.transform : null);
            movement.cameraTransform = isLocalPlayer && worldCamTransform != null ? worldCamTransform : movement.cameraTransform;
            if (headLookIK != null)
            {
                headLookIK.cameraTransform = isLocalPlayer && worldCamTransform != null ? worldCamTransform : null;
            }

            var hsinCombat = character.GetComponent<HsinCombat>();
            if (hsinCombat == null) hsinCombat = character.AddComponent<HsinCombat>();
            hsinCombat.enabled = true;

            var genericMovement = character.GetComponent<PlayerMovementController>();
            if (genericMovement != null) genericMovement.enabled = false;
        }
        else if (heroName == "Nakroth")
        {
            var hsinMovement = character.GetComponent<HsinMovement>();
            if (hsinMovement != null) hsinMovement.enabled = false;

            var genericMovement = character.GetComponent<PlayerMovementController>();
            if (genericMovement != null) genericMovement.enabled = false;

            playerEntity.Configure(data.playerName, data.teamId, isLocalPlayer, startingHealth);

            var nakrothFootIK = character.GetComponent<NakrothFootIK>();
            if (nakrothFootIK == null) nakrothFootIK = character.AddComponent<NakrothFootIK>();

            var nakrothHeadLookIK = character.GetComponent<NakrothHeadLookIK>();
            if (nakrothHeadLookIK == null) nakrothHeadLookIK = character.AddComponent<NakrothHeadLookIK>();
            Transform worldCamTransform = worldCam != null ? worldCam.transform : (cachedOrbitCamera != null ? cachedOrbitCamera.transform : null);
            nakrothHeadLookIK.cameraTransform = isLocalPlayer && worldCamTransform != null ? worldCamTransform : null;

            if (isLocalPlayer && character.GetComponent<SkillAimController>() == null)
                character.AddComponent<SkillAimController>();

            var nakrothCtrl = character.GetComponent<NakrothBattleController>();
            if (nakrothCtrl == null) nakrothCtrl = character.AddComponent<NakrothBattleController>();
            nakrothCtrl.enabled = true;
            nakrothCtrl.ConfigureForMatch(playerEntity, worldCam, isLocalPlayer, isRemoteControlled);
        }
        else if (heroName == "Dr.Mundo")
        {
            var hsinMovement = character.GetComponent<HsinMovement>();
            if (hsinMovement != null) hsinMovement.enabled = false;

            var genericMovement = character.GetComponent<PlayerMovementController>();
            if (genericMovement != null) genericMovement.enabled = false;

            characterController.height = 2.0f;
            characterController.radius = 0.45f;
            characterController.center = new Vector3(0f, 1.0f, 0f);

            playerEntity.Configure(data.playerName, data.teamId, isLocalPlayer, startingHealth);

            if (isLocalPlayer && character.GetComponent<SkillAimController>() == null)
                character.AddComponent<SkillAimController>();

            var mundoCtrl = character.GetComponent<DrMundoBattleController>();
            if (mundoCtrl == null) mundoCtrl = character.AddComponent<DrMundoBattleController>();
            mundoCtrl.enabled = true;
            mundoCtrl.ConfigureForMatch(playerEntity, worldCam, isLocalPlayer, isRemoteControlled);
        }
        else
        {
            var hsinMovement = character.GetComponent<HsinMovement>();
            if (hsinMovement != null) hsinMovement.enabled = false;

            playerEntity.Configure(data.playerName, data.teamId, isLocalPlayer, startingHealth);
            var movement = character.GetComponent<PlayerMovementController>();
            if (movement == null) movement = character.AddComponent<PlayerMovementController>();
            movement.enabled = true;
        }

        // Xác định quyền điều khiển: Local Player / Bot do Host mô phỏng / Nhân vật đồng bộ từ xa qua P2P
        var botAI = character.GetComponent<BotAIController>();
        if (data.isBot && !isLocalPlayer && !isRemoteControlled)
        {
            if (botAI == null) botAI = character.AddComponent<BotAIController>();
            botAI.enabled = true;
        }
        else if (botAI != null)
        {
            botAI.enabled = false;
        }

        if (P2PNetworkManager.Instance != null && P2PNetworkManager.Instance.IsOnlineRoomSession)
        {
            P2PNetworkManager.Instance.RegisterMatchEntity(entry.slotIndex, playerEntity, isRemoteControlled);
        }

        if (isLocalPlayer)
        {
            var cameraController = cachedOrbitCamera != null ? cachedOrbitCamera : FindAnyObjectByType<ThirdPersonOrbitCamera>();
            if (cameraController != null)
            {
                cachedOrbitCamera = cameraController;
                cameraController.target = character.transform;
            }
        }

        Debug.Log($"[Match] Đã spawn {data.playerName} (slot {entry.slotIndex}, remote={isRemoteControlled}) tướng {heroName} Đội {(data.teamId == 1 ? "Xanh" : "Đỏ")} tại {pos}");
        return character;
    }

    private GameObject LoadChampionPrefab(string heroName)
    {
        if (championPrefabCache.TryGetValue(heroName, out GameObject cached) && cached != null)
            return cached;

        GameObject prefab = ChampionCatalog.ResolveHeroPrefab(heroName);

        if (prefab == null)
            prefab = Resources.Load<GameObject>($"Champions/{heroName}/{heroName}");
#if UNITY_EDITOR
        if (prefab == null && heroName == "Nakroth")
            prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(ChampionCatalog.NakrothPrefabAssetPath);
        if (prefab == null && heroName == "Dr.Mundo")
            prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(ChampionCatalog.DrMundoPrefabAssetPath);
        if (prefab == null)
            prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Champions/{heroName}/{heroName}.prefab");
        if (prefab == null)
            prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Champions/{heroName}/Resources/Champions/{heroName}/{heroName}.prefab");
        if (prefab == null && heroName == "Hsin")
        {
            prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Champions/Hsin/Hsin.fbx");
            if (prefab != null)
                Debug.LogWarning("[LobbyManager] Không thấy Hsin.prefab, đang dùng Hsin.fbx thô làm model.");
        }
#endif
        if (prefab != null)
            championPrefabCache[heroName] = prefab;
        return prefab;
    }

    private void OpenSettings()
    {
        if (!isLoadingMatch)
            settingsOverlay?.Show();
    }

    private void CloseSettings()
    {
        settingsOverlay?.Hide();
        GameSettings.FlushPendingSave();
    }

    // ═════════════════════════ Helpers Tạo UI nhanh ═════════════════════════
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

    private InputField CreateInputField(Transform parent, string name, string defaultText, Font font, Vector2 pos, Vector2 dims)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(InputField));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = dims;
        go.GetComponent<Image>().color = new Color(0.15f, 0.18f, 0.24f);

        var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
        textGo.transform.SetParent(go.transform, false);
        var textRt = textGo.GetComponent<RectTransform>();
        textRt.anchorMin = Vector2.zero;
        textRt.anchorMax = Vector2.one;
        textRt.sizeDelta = new Vector2(-20, -10);
        var t = textGo.GetComponent<Text>();
        t.font = font;
        t.fontSize = 20;
        t.color = Color.white;
        t.alignment = TextAnchor.MiddleLeft;

        var input = go.GetComponent<InputField>();
        input.textComponent = t;
        input.text = defaultText ?? string.Empty;
        return input;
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
        t.fontSize = 20;
        t.color = Color.white;
        t.alignment = TextAnchor.MiddleCenter;
        t.text = label;

        return go.GetComponent<Button>();
    }
}
