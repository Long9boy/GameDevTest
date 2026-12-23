using System.Collections.Generic;
using Game.Entity.Player;
using Game.Networking;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Quản lý vòng đời Chết -> Hồi sinh tăng dần (5s, +2s mỗi lần chết, tối đa 24s)
/// và Camera theo dõi đồng đội khi người chơi local bị hạ gục:
/// - Click chuột để chuyển camera qua đồng đội tiếp theo còn sống.
/// - Nếu không còn đồng đội nào sống, camera giữ nguyên tại vị trí người chơi vừa bị hạ.
/// - Hết thời gian hồi sinh -> tìm điểm spawn ngẫu nhiên cách đúng 100m một cờ ngẫu nhiên (trên đất khô, không kẹt),
///   hồi sinh nhân vật với hiệu ứng rơi Jump + FX_LootDrop_Blue (không loop) và trả camera về người chơi local.
/// - Đồng thời hiển thị đếm ngược 5 giây khóa di chuyển đầu trận và đồng hồ đếm ngược hồi sinh.
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerRespawnAndSpectatorController : MonoBehaviour
{
    public const float BaseRespawnSeconds = 5f;
    public const float RespawnIncrementPerDeath = 2f;
    public const float MaxRespawnSeconds = 24f;

    private sealed class RespawnEntry
    {
        public PlayerEntity entity;
        public float remainingSeconds;
        public float totalSeconds;
    }

    private readonly HashSet<PlayerEntity> trackedEntities = new HashSet<PlayerEntity>();
    private readonly List<RespawnEntry> pendingRespawns = new List<RespawnEntry>(10);
    private readonly List<PlayerEntity> aliveTeammatesBuffer = new List<PlayerEntity>(5);
    private readonly List<Vector3> occupiedPositionsBuffer = new List<Vector3>(12);

    private PlayerEntity localPlayer;
    private ThirdPersonOrbitCamera orbitCamera;
    private Transform spectatorDeathAnchor;
    private PlayerEntity currentSpectatedTeammate;
    private int currentSpectatorIndex = -1;
    private bool isSpectating;
    private Vector3 localDeathPosition;

    // UI overlay cho đếm ngược hồi sinh / theo dõi đồng đội & khóa 5s đầu trận
    private Canvas overlayCanvas;
    private GameObject respawnBannerPanel;
    private Text respawnCountdownText;
    private Text spectatorHintText;
    private GameObject matchStartLockPanel;
    private Text matchStartLockText;

    public bool IsSpectating => isSpectating;
    public PlayerEntity CurrentSpectatedTeammate => currentSpectatedTeammate;
    public Vector3 LocalDeathPosition => localDeathPosition;
    public Transform SpectatorDeathAnchor => spectatorDeathAnchor;

    /// <summary>
    /// Công thức thời gian hồi sinh: lần chết 1 = 5s, mỗi lần chết sau tăng +2s, tối đa 24s.
    /// </summary>
    public static float ComputeRespawnDuration(int deathCount)
    {
        int safeCount = Mathf.Max(1, deathCount);
        return Mathf.Min(MaxRespawnSeconds, BaseRespawnSeconds + (safeCount - 1) * RespawnIncrementPerDeath);
    }

    private void Awake()
    {
        EnsureDeathAnchor();
        BuildOverlayUI();
    }

    private void OnDestroy()
    {
        GameSettings.HudScaleChanged -= ApplyHudScale;
        foreach (PlayerEntity entity in trackedEntities)
        {
            if (entity != null)
                entity.Died -= HandleEntityDied;
        }
        trackedEntities.Clear();
        pendingRespawns.Clear();

        if (spectatorDeathAnchor != null)
        {
            DestroySafe(spectatorDeathAnchor.gameObject);
            spectatorDeathAnchor = null;
        }
        if (overlayCanvas != null)
        {
            DestroySafe(overlayCanvas.gameObject);
            overlayCanvas = null;
        }
    }

    /// <summary>Đăng ký quản lý hồi sinh cho toàn bộ thực thể đang tham gia trận đấu.</summary>
    public void RegisterAllActiveEntities()
    {
        IReadOnlyList<PlayerEntity> all = PlayerEntity.AllActiveEntities;
        for (int i = 0; i < all.Count; i++)
        {
            RegisterEntity(all[i]);
        }
    }

    public void RegisterEntity(PlayerEntity entity)
    {
        if (entity == null) return;
        entity.ManagedRespawnEnabled = true;

        if (trackedEntities.Add(entity))
        {
            entity.Died -= HandleEntityDied;
            entity.Died += HandleEntityDied;
        }

        if (entity.IsLocalPlayer)
            localPlayer = entity;
    }

    public void ResetForMatchRestart()
    {
        pendingRespawns.Clear();
        ExitSpectatorMode();

        foreach (PlayerEntity entity in trackedEntities)
        {
            if (entity == null) continue;
            entity.DeathCount = 0;
        }

        if (respawnBannerPanel != null) respawnBannerPanel.SetActive(false);
    }

    private void Update()
    {
        if (MatchManager.IsMatchLoading)
            return;

        SyncTrackedEntities();
        TickPendingRespawns(Time.deltaTime);
        UpdateSpectatorMode();
        UpdateMatchStartCountdownBanner();
    }

    /// <summary>Hàm cập nhật bước đơn phục vụ kiểm thử tự động trong EditMode.</summary>
    public void StepForTest(float dt, bool simulateMouseClick = false)
    {
        SyncTrackedEntities();
        TickPendingRespawns(dt);
        if (isSpectating)
        {
            RefreshSpectatorTargetIfNeeded();
            if (simulateMouseClick)
                CycleSpectatorTeammate();
        }
    }

    public void SetOrbitCameraForTest(ThirdPersonOrbitCamera cam)
    {
        orbitCamera = cam;
    }

    public float GetPendingRespawnRemaining(PlayerEntity entity)
    {
        for (int i = 0; i < pendingRespawns.Count; i++)
        {
            if (pendingRespawns[i].entity == entity)
                return Mathf.Max(0f, pendingRespawns[i].remainingSeconds);
        }
        return 0f;
    }

    private void SyncTrackedEntities()
    {
        IReadOnlyList<PlayerEntity> all = PlayerEntity.AllActiveEntities;
        for (int i = 0; i < all.Count; i++)
        {
            PlayerEntity e = all[i];
            if (e == null) continue;
            if (!trackedEntities.Contains(e))
                RegisterEntity(e);
            if (e.IsLocalPlayer)
                localPlayer = e;
        }
    }

    private void HandleEntityDied(PlayerEntity victim)
    {
        if (victim == null)
            return;

        // Tránh cộng dồn 2 lần cho cùng 1 cái chết
        for (int i = 0; i < pendingRespawns.Count; i++)
        {
            if (pendingRespawns[i].entity == victim)
                return;
        }

        victim.DeathCount++;
        float respawnDelay = ComputeRespawnDuration(victim.DeathCount);
        pendingRespawns.Add(new RespawnEntry
        {
            entity = victim,
            remainingSeconds = respawnDelay,
            totalSeconds = respawnDelay
        });

        Debug.Log($"[Respawn] {victim.PlayerName} đã bị hạ (lần {victim.DeathCount}) -> hồi sinh sau {respawnDelay:F0}s.");

        if (victim.IsLocalPlayer)
        {
            localPlayer = victim;
            EnterSpectatorMode(victim.transform.position);
        }
        else if (isSpectating && currentSpectatedTeammate == victim)
        {
            RefreshSpectatorTargetIfNeeded();
        }
    }

    private void TickPendingRespawns(float dt)
    {
        float safeDt = Mathf.Max(0f, dt);
        for (int i = pendingRespawns.Count - 1; i >= 0; i--)
        {
            RespawnEntry entry = pendingRespawns[i];
            if (entry.entity == null)
            {
                pendingRespawns.RemoveAt(i);
                continue;
            }

            if (entry.entity.IsAlive)
            {
                pendingRespawns.RemoveAt(i);
                continue;
            }

            entry.remainingSeconds -= safeDt;
            if (entry.remainingSeconds <= 0f)
            {
                pendingRespawns.RemoveAt(i);
                RespawnEntity(entry.entity);
            }
        }
    }

    private void RespawnEntity(PlayerEntity entity)
    {
        if (entity == null) return;
        if (MatchManager.Instance != null && MatchManager.Instance.isGameOver) return;

        // Với nhân vật remote trên client, máy của người chơi đó (hoặc Host) sẽ gửi gói RespawnEvent qua P2P;
        // tuy nhiên nếu mạng mất gói vẫn tự fallback để tránh kẹt chết vĩnh viễn.
        Vector3 spawnPos = ChooseRespawnPosition(entity);
        ExecuteReviveAndDropIn(entity, spawnPos);
    }

    public void ExecuteReviveAndDropIn(PlayerEntity entity, Vector3 spawnPos)
    {
        if (entity == null) return;

        // Xóa khỏi danh sách chờ nếu được gọi đồng bộ từ gói tin P2P
        for (int i = pendingRespawns.Count - 1; i >= 0; i--)
        {
            if (pendingRespawns[i].entity == entity)
                pendingRespawns.RemoveAt(i);
        }

        HsinMovement hsin = entity.GetComponent<HsinMovement>();
        IChampionLifecycleDriver lifecycleDriver = hsin == null ? entity.GetComponent<IChampionLifecycleDriver>() : null;
        if (hsin != null)
        {
            hsin.ReviveAtPosition(spawnPos);
        }
        else if (lifecycleDriver != null)
        {
            lifecycleDriver.ReviveAtPosition(spawnPos);
        }
        else
        {
            CharacterController cc = entity.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            entity.transform.position = spawnPos;
            if (cc != null) cc.enabled = true;

            entity.ClearStun();
            entity.ClearKnockback();
            entity.SetHealth(entity.MaxHealth, allowRevive: true);
            entity.SetCollisionEnabled(true);
            entity.GetComponent<PlayerStamina>()?.ResetFull();

            Renderer[] renderers = entity.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                if (renderers[r] != null)
                    renderers[r].forceRenderingOff = false;
            }
        }

        PlayerSpawnSequence seq = entity.GetComponent<PlayerSpawnSequence>();
        if (seq == null) seq = entity.gameObject.AddComponent<PlayerSpawnSequence>();

        if (entity.IsLocalPlayer)
        {
            ExitSpectatorMode();
            ThirdPersonOrbitCamera cam = ResolveOrbitCamera();
            if (cam != null)
                seq.SetOrbitCameraOverrideForTest(cam);
        }

        // BeginRespawnDropIn sẽ tự ghim camera ở vị trí đáp đất rồi bàn giao mượt về local player khi tiếp đất
        seq.BeginRespawnDropIn(spawnPos, modelAppearDelay: 0.25f, controlUnlockDelay: 1.5f);

        // Thông báo cho P2PNetworkManager nếu đang chơi online
        if (P2PNetworkManager.Instance != null && P2PNetworkManager.Instance.IsOnlineMatchActive)
        {
            P2PNetworkManager.Instance.NotifyEntityRespawned(entity, spawnPos);
        }

        Debug.Log($"[Respawn] {entity.PlayerName} đã hồi sinh tại {spawnPos}.");
    }

    private Vector3 ChooseRespawnPosition(PlayerEntity entity)
    {
        occupiedPositionsBuffer.Clear();
        IReadOnlyList<PlayerEntity> all = PlayerEntity.AllActiveEntities;
        for (int i = 0; i < all.Count; i++)
        {
            PlayerEntity other = all[i];
            if (other != null && other != entity && other.IsAlive)
                occupiedPositionsBuffer.Add(other.transform.position);
        }

        List<Vector3> banners = SpawnPointFinder.CollectBannerPositions();
        if (SpawnPointFinder.TryFindRandomSpawnAroundBanner(banners, occupiedPositionsBuffer, out Vector3 found, out _))
        {
            return found;
        }

        // Fallback an toàn nếu không tìm được cờ trong scene test
        return entity.transform.position + Vector3.up * 0.2f;
    }

    // ═════════════════════════ Spectator Camera ═════════════════════════

    private void EnterSpectatorMode(Vector3 deathPos)
    {
        isSpectating = true;
        localDeathPosition = deathPos;
        currentSpectatedTeammate = null;
        currentSpectatorIndex = -1;

        EnsureDeathAnchor();
        spectatorDeathAnchor.position = localDeathPosition;

        RefreshSpectatorTargetIfNeeded();
        UpdateSpectatorOverlayUI();
    }

    private void ExitSpectatorMode()
    {
        isSpectating = false;
        currentSpectatedTeammate = null;
        currentSpectatorIndex = -1;
        if (respawnBannerPanel != null)
            respawnBannerPanel.SetActive(false);
    }

    private void UpdateSpectatorMode()
    {
        if (!isSpectating)
        {
            if (respawnBannerPanel != null && respawnBannerPanel.activeSelf)
                respawnBannerPanel.SetActive(false);
            return;
        }

        if (localPlayer == null || localPlayer.IsAlive)
        {
            ExitSpectatorMode();
            return;
        }

        RefreshSpectatorTargetIfNeeded();

        // Click chuột khi đang chết để đổi camera sang đồng đội khác (khi không mở ESC và không bấm lên UI)
        if (!MatchManager.IsInputBlocked && WasMouseClickPressedThisFrame() && !IsPointerOverUI())
        {
            CycleSpectatorTeammate();
        }

        UpdateSpectatorOverlayUI();
    }

    private void CollectAliveTeammates()
    {
        aliveTeammatesBuffer.Clear();
        if (localPlayer == null) return;

        IReadOnlyList<PlayerEntity> all = PlayerEntity.AllActiveEntities;
        for (int i = 0; i < all.Count; i++)
        {
            PlayerEntity candidate = all[i];
            if (candidate == null || candidate == localPlayer) continue;
            if (!candidate.gameObject.activeInHierarchy || !candidate.IsAlive) continue;
            if (localPlayer.IsTeammateOf(candidate))
            {
                aliveTeammatesBuffer.Add(candidate);
            }
        }
    }

    private void RefreshSpectatorTargetIfNeeded()
    {
        CollectAliveTeammates();
        ThirdPersonOrbitCamera cam = ResolveOrbitCamera();

        if (aliveTeammatesBuffer.Count == 0)
        {
            // Không còn đồng đội nào sống -> giữ camera ở vị trí bị hạ
            currentSpectatedTeammate = null;
            currentSpectatorIndex = -1;
            EnsureDeathAnchor();
            spectatorDeathAnchor.position = localDeathPosition;
            if (cam != null && cam.target != spectatorDeathAnchor)
            {
                cam.target = spectatorDeathAnchor;
            }
            return;
        }

        if (currentSpectatedTeammate != null && aliveTeammatesBuffer.Contains(currentSpectatedTeammate))
        {
            currentSpectatorIndex = aliveTeammatesBuffer.IndexOf(currentSpectatedTeammate);
            if (cam != null && cam.target != currentSpectatedTeammate.transform)
                cam.target = currentSpectatedTeammate.transform;
            return;
        }

        // Chuyển sang đồng đội còn sống đầu tiên
        currentSpectatorIndex = 0;
        currentSpectatedTeammate = aliveTeammatesBuffer[0];
        if (cam != null)
            cam.target = currentSpectatedTeammate.transform;
    }

    public void CycleSpectatorTeammate()
    {
        CollectAliveTeammates();
        ThirdPersonOrbitCamera cam = ResolveOrbitCamera();

        if (aliveTeammatesBuffer.Count == 0)
        {
            currentSpectatedTeammate = null;
            currentSpectatorIndex = -1;
            EnsureDeathAnchor();
            spectatorDeathAnchor.position = localDeathPosition;
            if (cam != null)
                cam.target = spectatorDeathAnchor;
            return;
        }

        int currentIdx = currentSpectatedTeammate != null ? aliveTeammatesBuffer.IndexOf(currentSpectatedTeammate) : -1;
        currentSpectatorIndex = (currentIdx + 1) % aliveTeammatesBuffer.Count;
        currentSpectatedTeammate = aliveTeammatesBuffer[currentSpectatorIndex];
        if (cam != null)
            cam.target = currentSpectatedTeammate.transform;
    }

    private void EnsureDeathAnchor()
    {
        if (spectatorDeathAnchor != null) return;
        var anchorGo = new GameObject("SpectatorDeathAnchor");
        spectatorDeathAnchor = anchorGo.transform;
    }

    private ThirdPersonOrbitCamera ResolveOrbitCamera()
    {
        if (orbitCamera == null)
            orbitCamera = FindAnyObjectByType<ThirdPersonOrbitCamera>();
        return orbitCamera;
    }

    // ═════════════════════════ UI Overlay ═════════════════════════

    private void BuildOverlayUI()
    {
        if (overlayCanvas != null) return;

        var canvasGo = new GameObject("SpawnRespawnOverlayCanvas");
        canvasGo.transform.SetParent(transform, false);
        overlayCanvas = canvasGo.AddComponent<Canvas>();
        overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        overlayCanvas.sortingOrder = 510;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        Font displayFont = GameUITheme.DisplayFont;
        Font bodyFont = GameUITheme.BodyFont;

        // 1. Panel đếm ngược hồi sinh & tên đồng đội đang theo dõi (khung đỏ thẫm viền vàng)
        respawnBannerPanel = GameUITheme.CreateSlicedPanel(canvasGo.transform, "RespawnSpectatorPanel",
            GameUITheme.PanelTeamRed, new Vector2(0f, -338f), new Vector2(740f, 122f), Color.white, raycastTarget: false);

        respawnCountdownText = GameUITheme.CreateStyledText(respawnBannerPanel.transform, "ĐÃ BỊ HẠ GỤC  •  HỒI SINH SAU: 5.0s",
            displayFont, 27, GameUITheme.TeamRedBright, new Vector2(0f, 24f), new Vector2(690f, 38f), TextAnchor.MiddleCenter, FontStyle.Bold);
        GameUITheme.CreateGoldDivider(respawnBannerPanel.transform, new Vector2(0f, 0f), 520f, 10f);
        spectatorHintText = GameUITheme.CreateStyledText(respawnBannerPanel.transform, "Đang theo dõi đồng đội  •  Click chuột để đổi góc nhìn",
            bodyFont, 18, GameUITheme.TextPrimary, new Vector2(0f, -28f), new Vector2(690f, 32f), TextAnchor.MiddleCenter, FontStyle.Bold);
        respawnBannerPanel.SetActive(false);

        // 2. Panel đếm ngược 5 giây khóa di chuyển đầu trận (khung Obsidian & Hoàng kim)
        matchStartLockPanel = GameUITheme.CreateSlicedPanel(canvasGo.transform, "MatchStartLockPanel",
            GameUITheme.PanelObsidianGold, new Vector2(0f, 248f), new Vector2(620f, 88f), Color.white, raycastTarget: false);
        matchStartLockText = GameUITheme.CreateStyledText(matchStartLockPanel.transform, "CHUẨN BỊ XUẤT TRẬN: 5",
            displayFont, 28, GameUITheme.GoldHighlight, Vector2.zero, new Vector2(580f, 54f), TextAnchor.MiddleCenter, FontStyle.Bold);
        matchStartLockPanel.SetActive(false);
        ApplyHudScale(GameSettings.HudScale);
        GameSettings.HudScaleChanged -= ApplyHudScale;
        GameSettings.HudScaleChanged += ApplyHudScale;
    }

    private void ApplyHudScale(float scale)
    {
        float s = Mathf.Clamp(scale, 0.5f, 1.5f);
        Vector3 v = new Vector3(s, s, 1f);
        if (respawnBannerPanel != null) respawnBannerPanel.transform.localScale = v;
        if (matchStartLockPanel != null) matchStartLockPanel.transform.localScale = v;
    }

    private void UpdateSpectatorOverlayUI()
    {
        if (respawnBannerPanel == null) return;

        bool show = isSpectating && (MatchManager.Instance == null || !MatchManager.Instance.isGameOver);
        if (respawnBannerPanel.activeSelf != show)
            respawnBannerPanel.SetActive(show);

        if (!show) return;

        float remain = GetPendingRespawnRemaining(localPlayer);
        if (respawnCountdownText != null)
            respawnCountdownText.text = $"ĐÃ BỊ HẠ GỤC  •  HỒI SINH SAU: {remain:F1}s";

        if (spectatorHintText != null)
        {
            if (currentSpectatedTeammate != null)
            {
                string multiHint = aliveTeammatesBuffer.Count > 1
                    ? "  |  Click chuột để đổi đồng đội"
                    : "  |  (Đồng đội duy nhất còn sống)";
                spectatorHintText.text = $"Đang theo dõi: {currentSpectatedTeammate.PlayerName}{multiHint}";
            }
            else
            {
                spectatorHintText.text = "Không còn đồng đội nào còn sống - Camera giữ tại vị trí bị hạ";
            }
        }
    }

    private void UpdateMatchStartCountdownBanner()
    {
        if (matchStartLockPanel == null) return;

        PlayerSpawnSequence seq = localPlayer != null ? localPlayer.GetComponent<PlayerSpawnSequence>() : null;
        bool show = seq != null && seq.IsSequenceActive && seq.IsControlLocked && seq.ControlUnlockRemaining > 0.05f && !isSpectating;
        if (matchStartLockPanel.activeSelf != show)
            matchStartLockPanel.SetActive(show);

        if (show && matchStartLockText != null)
        {
            int sec = Mathf.CeilToInt(seq.ControlUnlockRemaining);
            matchStartLockText.text = seq.IsModelHidden
                ? $"ĐANG ĐỔ BỘ CHIẾN TRƯỜNG... ({sec}s)"
                : $"MỞ KHÓA DI CHUYỂN SAU: {sec}s";
        }
    }

    private static GameObject CreatePanel(Transform parent, string name, Vector2 pos, Vector2 size, Color bgColor)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var img = go.GetComponent<Image>();
        img.color = bgColor;
        img.raycastTarget = false;
        return go;
    }

    private static Text CreateText(Transform parent, string text, Font font, int fontSize, Color color, Vector2 pos, Vector2 size)
    {
        var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var t = go.GetComponent<Text>();
        t.font = font;
        t.fontSize = fontSize;
        t.fontStyle = FontStyle.Bold;
        t.color = color;
        t.alignment = TextAnchor.MiddleCenter;
        t.text = text;
        t.raycastTarget = false;
        return t;
    }

    private static bool WasMouseClickPressedThisFrame()
    {
#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null && (Mouse.current.leftButton.wasPressedThisFrame || Mouse.current.rightButton.wasPressedThisFrame))
            return true;
#endif
        try
        {
            return Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsPointerOverUI()
    {
        return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
    }

    private static void DestroySafe(Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }
}
