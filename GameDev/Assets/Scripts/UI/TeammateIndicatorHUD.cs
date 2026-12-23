using System.Collections.Generic;
using Game.Entity.Player;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Hiển thị tên đồng đội và khoảng cách (m) từ người chơi local đến từng đồng đội khi vào trận:
/// - Tên đồng đội hiển thị ở phía trên đầu nhân vật đồng đội.
/// - Ngay bên dưới tên là khoảng cách thực tế (tính bằng mét) từ người chơi local tới đồng đội đó.
/// - Dùng Canvas ScreenSpaceOverlay riêng (sortingOrder 450, nằm dưới MatchHUDCanvas 500 và LobbyCanvas 999)
///   để chữ luôn sắc nét 100% kể cả khi bật HDRP Dynamic Resolution, không bị mờ/lóa bởi exposure,
///   và vẫn hiển thị xuyên vật cản / vượt ngoài bán kính 100m culling model của EntityStreamingManager.
/// - Chạy ở DefaultExecutionOrder(260) (sau ThirdPersonOrbitCamera [200] và BannerCapturePoint [250])
///   để bám vị trí nhân vật mượt mà, không trễ khung hình.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(260)]
public sealed class TeammateIndicatorHUD : MonoBehaviour
{
    public static TeammateIndicatorHUD Instance { get; private set; }

    private const int IndicatorCanvasSortingOrder = 450;
    private static readonly Vector2 ReferenceResolution = new Vector2(1920f, 1080f);

    private static readonly Color BlueTeamNameColor = Color.white;
    private static readonly Color RedTeamNameColor = Color.white;
    private static readonly Color DefaultNameColor = Color.white;
    private static readonly Color DistanceTextColor = new Color(0.95f, 0.98f, 1.00f, 0.96f);
    private static readonly Color TextOutlineColor = new Color(0.00f, 0.00f, 0.00f, 0.92f);
    private static readonly Color TextShadowColor = new Color(0.00f, 0.00f, 0.00f, 0.68f);

    private const int CachedDistanceLabelLimit = 1000;
    private static string[] cachedDistanceLabels;
    private static Camera[] cameraScratchBuffer = new Camera[8];

    [Header("Hiển thị tên & khoảng cách đồng đội")]
    [Tooltip("Độ cao cộng thêm phía trên đỉnh đầu nhân vật đồng đội (m).")]
    [Min(0f)] public float headVerticalOffset = 0.38f;

    [Tooltip("Chiều cao tham chiếu của nhân vật khi ở dạng cáo Hsin-Fox (m).")]
    [Min(0.2f)] public float foxFormIndicatorHeight = 1.05f;

    [Tooltip("Nâng thêm theo trục Y trên màn hình (pixel ở độ phân giải tham chiếu 1080p).")]
    public float screenVerticalLiftPx = 6f;

    [Tooltip("Biên độ ngoài viewport cho phép để nhãn ra/vào mép màn hình mượt mà.")]
    [Range(0f, 0.25f)] public float viewportEdgeMargin = 0.05f;

    [Tooltip("Khoảng cách bắt đầu thu nhỏ nhẹ nhãn khi đồng đội ở xa (m).")]
    [Min(1f)] public float scaleFalloffStartDistance = 25f;

    [Tooltip("Khoảng cách đạt tỷ lệ thu nhỏ tối thiểu (m).")]
    [Min(5f)] public float scaleFalloffEndDistance = 180f;

    [Tooltip("Tỷ lệ kích thước tối thiểu của nhãn ở khoảng cách rất xa.")]
    [Range(0.5f, 1f)] public float minFarScale = 0.82f;

    [Tooltip("Camera ghi đè (dùng cho EditMode test; để trống sẽ tự dùng Camera.main khi chạy game).")]
    public Camera overrideCamera;

    private sealed class MarkerView
    {
        public GameObject root;
        public RectTransform rootRect;
        public Text nameText;
        public Text distanceText;
        public HsinMovement hsinMovement;

        public bool seenThisFrame;
        public bool isVisible;
        public string lastDisplayedName;
        public int lastDisplayedMeters = int.MinValue;
        public int lastTeamId = int.MinValue;
        public Vector2 lastAnchoredPosition = new Vector2(float.NaN, float.NaN);
        public float lastScale = -1f;
        public float lastCameraDistance;

        public void ResetCachedState()
        {
            hsinMovement = null;
            seenThisFrame = false;
            lastDisplayedName = null;
            lastDisplayedMeters = int.MinValue;
            lastTeamId = int.MinValue;
            lastAnchoredPosition = new Vector2(float.NaN, float.NaN);
            lastScale = -1f;
            lastCameraDistance = 0f;
            SetVisible(false);
        }

        public void SetVisible(bool visible)
        {
            if (root == null) return;
            if (isVisible == visible && root.activeSelf == visible)
                return;
            isVisible = visible;
            root.SetActive(visible);
        }
    }

    private Canvas indicatorCanvas;
    private RectTransform indicatorCanvasRect;
    private Font uiFont;

    private readonly Dictionary<PlayerEntity, MarkerView> activeMarkers = new Dictionary<PlayerEntity, MarkerView>(8);
    private readonly Stack<MarkerView> markerPool = new Stack<MarkerView>(8);
    private readonly List<PlayerEntity> staleEntities = new List<PlayerEntity>(8);
    private readonly List<MarkerView> visibleDepthOrder = new List<MarkerView>(8);
    private readonly List<MarkerView> lastAppliedDepthOrder = new List<MarkerView>(8);

    private PlayerEntity cachedLocalPlayer;
    private Camera cachedActiveCamera;

    public Canvas IndicatorCanvas => indicatorCanvas;
    public int VisibleMarkerCount { get; private set; }
    public int ActiveMarkerPoolCount => activeMarkers.Count + markerPool.Count;

    /// <summary>Định dạng khoảng cách sang chuỗi mét nguyên (vd: 0m, 18m, 145m).</summary>
    public static string FormatDistanceMeters(float distanceMeters)
    {
        if (float.IsNaN(distanceMeters) || float.IsInfinity(distanceMeters) || distanceMeters <= 0f)
            return GetCachedDistanceLabel(0);

        int rounded = Mathf.RoundToInt(distanceMeters);
        if (rounded < 0) rounded = 0;
        return GetCachedDistanceLabel(rounded);
    }

    private static string GetCachedDistanceLabel(int meters)
    {
        if (cachedDistanceLabels == null)
        {
            cachedDistanceLabels = new string[CachedDistanceLabelLimit];
            for (int i = 0; i < CachedDistanceLabelLimit; i++)
            {
                cachedDistanceLabels[i] = string.Concat(i.ToString(), "m");
            }
        }

        if (meters >= 0 && meters < CachedDistanceLabelLimit)
            return cachedDistanceLabels[meters];

        return $"{meters}m";
    }

    /// <summary>Tạo trước Canvas, font, bảng nhãn khoảng cách và pool marker trong giai đoạn loading để tránh khựng frame đầu.</summary>
    public static void Prewarm()
    {
        GetCachedDistanceLabel(0);
        TeammateIndicatorHUD hud = Instance;
        if (hud == null)
        {
            hud = FindAnyObjectByType<TeammateIndicatorHUD>();
            if (hud != null)
                Instance = hud;
        }
        if (hud == null)
        {
            var go = new GameObject("TeammateIndicatorHUD");
            hud = go.AddComponent<TeammateIndicatorHUD>();
        }
        if (hud == null)
            return;

        hud.EnsureCanvasBuilt();
        while (hud.ActiveMarkerPoolCount < 4)
        {
            hud.markerPool.Push(hud.CreateMarkerView());
        }
        hud.HideAllMarkers();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            DestroySafe(this);
            return;
        }
        Instance = this;
        EnsureCanvasBuilt();
    }

    private void OnDisable()
    {
        HideAllMarkers();
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        activeMarkers.Clear();
        markerPool.Clear();
        staleEntities.Clear();
        visibleDepthOrder.Clear();
        lastAppliedDepthOrder.Clear();
        VisibleMarkerCount = 0;

        if (indicatorCanvas != null)
        {
            DestroySafe(indicatorCanvas.gameObject);
            indicatorCanvas = null;
            indicatorCanvasRect = null;
        }
    }

    private void LateUpdate()
    {
        RefreshMarkers();
    }

    /// <summary>Cập nhật ngay lập tức toàn bộ nhãn tên & khoảng cách đồng đội (hữu ích khi vào trận hoặc trong EditMode test).</summary>
    public void RefreshImmediate()
    {
        EnsureCanvasBuilt();
        RefreshMarkers();
    }

    /// <summary>Đọc trạng thái nhãn hiện tại của một thực thể (phục vụ kiểm thử tự động).</summary>
    public bool TryGetMarkerState(
        PlayerEntity entity,
        out bool isVisible,
        out string nameLabel,
        out string distanceLabel,
        out Vector2 anchoredPosition,
        out Vector2 nameLocalPos,
        out Vector2 distanceLocalPos)
    {
        if (entity != null && activeMarkers.TryGetValue(entity, out MarkerView marker) && marker != null && marker.root != null)
        {
            isVisible = marker.isVisible && marker.root.activeSelf;
            nameLabel = marker.nameText != null ? marker.nameText.text : string.Empty;
            distanceLabel = marker.distanceText != null ? marker.distanceText.text : string.Empty;
            anchoredPosition = marker.rootRect != null ? marker.rootRect.anchoredPosition : Vector2.zero;
            nameLocalPos = marker.nameText != null ? marker.nameText.rectTransform.anchoredPosition : Vector2.zero;
            distanceLocalPos = marker.distanceText != null ? marker.distanceText.rectTransform.anchoredPosition : Vector2.zero;
            return true;
        }

        isVisible = false;
        nameLabel = string.Empty;
        distanceLabel = string.Empty;
        anchoredPosition = Vector2.zero;
        nameLocalPos = Vector2.zero;
        distanceLocalPos = Vector2.zero;
        return false;
    }

    private void EnsureCanvasBuilt()
    {
        if (indicatorCanvas != null && indicatorCanvasRect != null)
            return;

        uiFont = GameUITheme.BodyFont;

        var canvasGo = new GameObject("TeammateIndicatorCanvas");
        canvasGo.transform.SetParent(transform, false);

        indicatorCanvas = canvasGo.AddComponent<Canvas>();
        indicatorCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        indicatorCanvas.sortingOrder = IndicatorCanvasSortingOrder;
        indicatorCanvas.pixelPerfect = false;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = ReferenceResolution;
        scaler.matchWidthOrHeight = 0.5f;

        indicatorCanvasRect = canvasGo.GetComponent<RectTransform>();
    }

    private void RefreshMarkers()
    {
        if (ShouldSuppressAllMarkers())
        {
            if (activeMarkers.Count > 0 || VisibleMarkerCount > 0)
                HideAllMarkers();
            return;
        }

        EnsureCanvasBuilt();

        PlayerEntity localPlayer = ResolveLocalPlayer();
        Camera activeCamera = ResolveActiveCamera();
        if (localPlayer == null || activeCamera == null)
        {
            HideAllMarkers();
            return;
        }

        foreach (KeyValuePair<PlayerEntity, MarkerView> kv in activeMarkers)
        {
            kv.Value.seenThisFrame = false;
        }

        visibleDepthOrder.Clear();

        Rect canvasRect = indicatorCanvasRect.rect;
        float canvasWidth = canvasRect.width > 1f ? canvasRect.width : ReferenceResolution.x;
        float canvasHeight = canvasRect.height > 1f ? canvasRect.height : ReferenceResolution.y;
        Rect camRect = activeCamera.rect;
        float nearClipThreshold = Mathf.Max(0.05f, activeCamera.nearClipPlane);
        Vector3 localPlayerPos = localPlayer.transform.position;

        IReadOnlyList<PlayerEntity> entities = PlayerEntity.AllActiveEntities;
        for (int i = 0; i < entities.Count; i++)
        {
            PlayerEntity entity = entities[i];
            if (!IsEligibleTeammate(localPlayer, entity))
                continue;

            MarkerView marker = GetOrCreateMarker(entity);
            marker.seenThisFrame = true;

            Vector3 anchorWorldPos = GetTeammateAnchorWorldPosition(entity, marker);
            Vector3 viewportPos = activeCamera.WorldToViewportPoint(anchorWorldPos);

            bool inFront = viewportPos.z > nearClipThreshold;
            bool inViewport = inFront
                              && viewportPos.x >= -viewportEdgeMargin
                              && viewportPos.x <= 1f + viewportEdgeMargin
                              && viewportPos.y >= -viewportEdgeMargin
                              && viewportPos.y <= 1f + viewportEdgeMargin;

            if (!inViewport)
            {
                marker.SetVisible(false);
                continue;
            }

            // Khoảng cách thực tế từ player local đến đồng đội (không phải từ camera).
            float distanceMeters = Vector3.Distance(localPlayerPos, entity.transform.position);
            int roundedMeters = Mathf.Max(0, Mathf.RoundToInt(distanceMeters));

            UpdateMarkerContent(marker, entity, roundedMeters);

            float normX = camRect.x + viewportPos.x * camRect.width;
            float normY = camRect.y + viewportPos.y * camRect.height;
            Vector2 anchoredPos = new Vector2(
                normX * canvasWidth,
                normY * canvasHeight + screenVerticalLiftPx);

            if (float.IsNaN(marker.lastAnchoredPosition.x)
                || (anchoredPos - marker.lastAnchoredPosition).sqrMagnitude > 0.25f)
            {
                marker.lastAnchoredPosition = anchoredPos;
                marker.rootRect.anchoredPosition = anchoredPos;
            }

            float scaleT = Mathf.InverseLerp(scaleFalloffStartDistance, scaleFalloffEndDistance, distanceMeters);
            float targetScale = Mathf.Lerp(1f, minFarScale, scaleT);
            if (Mathf.Abs(targetScale - marker.lastScale) > 0.001f)
            {
                marker.lastScale = targetScale;
                marker.rootRect.localScale = new Vector3(targetScale, targetScale, 1f);
            }

            marker.lastCameraDistance = viewportPos.z;
            marker.SetVisible(true);
            visibleDepthOrder.Add(marker);
        }

        RecycleUnseenMarkers();
        ApplyDepthOrder();
        VisibleMarkerCount = visibleDepthOrder.Count;
    }

    private static bool ShouldSuppressAllMarkers()
    {
        if (MatchManager.IsMatchLoading)
            return true;

        if (MatchManager.Instance != null && MatchManager.Instance.isGameOver)
            return true;

        return false;
    }

    private static bool IsEligibleTeammate(PlayerEntity localPlayer, PlayerEntity candidate)
    {
        if (candidate == null || candidate == localPlayer || candidate.IsLocalPlayer)
            return false;
        if (!candidate.isActiveAndEnabled || !candidate.gameObject.activeInHierarchy)
            return false;
        if (!candidate.IsAlive)
            return false;
        return localPlayer.IsTeammateOf(candidate);
    }

    private Vector3 GetTeammateAnchorWorldPosition(PlayerEntity teammate, MarkerView marker)
    {
        teammate.GetIndicatorExtents(out Vector3 basePos, out float height, out float _);
        if (marker.hsinMovement != null && marker.hsinMovement.isFoxForm)
        {
            height = Mathf.Min(height, foxFormIndicatorHeight);
        }
        return basePos + Vector3.up * (height + headVerticalOffset);
    }

    private static void UpdateMarkerContent(MarkerView marker, PlayerEntity teammate, int roundedMeters)
    {
        string displayName = string.IsNullOrWhiteSpace(teammate.PlayerName) ? teammate.name : teammate.PlayerName;
        if (!string.Equals(marker.lastDisplayedName, displayName, System.StringComparison.Ordinal))
        {
            marker.lastDisplayedName = displayName;
            marker.nameText.text = displayName;
        }

        if (marker.lastTeamId != teammate.TeamId)
        {
            marker.lastTeamId = teammate.TeamId;
            marker.nameText.color = ResolveTeamNameColor(teammate.TeamId);
        }

        if (marker.lastDisplayedMeters != roundedMeters)
        {
            marker.lastDisplayedMeters = roundedMeters;
            marker.distanceText.text = GetCachedDistanceLabel(roundedMeters);
        }
    }

    private static Color ResolveTeamNameColor(int teamId)
    {
        if (teamId == 1) return BlueTeamNameColor;
        if (teamId == 2) return RedTeamNameColor;
        return DefaultNameColor;
    }

    private MarkerView GetOrCreateMarker(PlayerEntity entity)
    {
        if (activeMarkers.TryGetValue(entity, out MarkerView existing) && existing != null && existing.root != null)
        {
            return existing;
        }

        MarkerView marker = markerPool.Count > 0 ? markerPool.Pop() : CreateMarkerView();
        marker.ResetCachedState();
        marker.hsinMovement = entity.GetComponent<HsinMovement>();
        activeMarkers[entity] = marker;
        return marker;
    }

    private MarkerView CreateMarkerView()
    {
        var rootGo = new GameObject("TeammateMarker", typeof(RectTransform));
        rootGo.transform.SetParent(indicatorCanvas.transform, false);
        var rootRt = rootGo.GetComponent<RectTransform>();
        rootRt.anchorMin = Vector2.zero;
        rootRt.anchorMax = Vector2.zero;
        rootRt.pivot = new Vector2(0.5f, 0f);
        rootRt.sizeDelta = new Vector2(260f, 54f);

        // Nền thẻ mờ tinh tế giúp chữ tên đồng đội và mét luôn sắc nét trên mọi nền trời/nước
        var pillBg = GameUITheme.CreateSlicedPanel(rootGo.transform, "BackdropPill", GameUITheme.PillBadge,
            new Vector2(0f, 25f), new Vector2(182f, 48f), new Color(0.85f, 0.90f, 1.00f, 0.56f), raycastTarget: false);
        var pillRt = pillBg.GetComponent<RectTransform>();
        pillRt.anchorMin = new Vector2(0.5f, 0f);
        pillRt.anchorMax = new Vector2(0.5f, 0f);
        pillRt.pivot = new Vector2(0.5f, 0.5f);
        pillRt.anchoredPosition = new Vector2(0f, 25f);

        // Dòng trên: Tên đồng đội (giữ nguyên Color.white và là con trực tiếp NameText theo kiểm thử)
        Text nameText = CreateStyledText(
            rootGo.transform,
            "NameText",
            uiFont,
            fontSize: 19,
            fontStyle: FontStyle.Bold,
            color: BlueTeamNameColor,
            anchoredPosition: new Vector2(0f, 36f),
            sizeDelta: new Vector2(260f, 28f),
            outlineDistance: new Vector2(1.2f, -1.2f),
            shadowDistance: new Vector2(0f, -1.8f));

        // Dòng dưới (ngay dưới tên): Khoảng cách từ player đến đồng đội
        Text distanceText = CreateStyledText(
            rootGo.transform,
            "DistanceText",
            uiFont,
            fontSize: 15,
            fontStyle: FontStyle.Bold,
            color: GameUITheme.GoldHighlight,
            anchoredPosition: new Vector2(0f, 14f),
            sizeDelta: new Vector2(180f, 22f),
            outlineDistance: new Vector2(1.1f, -1.1f),
            shadowDistance: new Vector2(0f, -1.5f));

        rootGo.SetActive(false);

        return new MarkerView
        {
            root = rootGo,
            rootRect = rootRt,
            nameText = nameText,
            distanceText = distanceText,
            isVisible = false
        };
    }

    private static Text CreateStyledText(
        Transform parent,
        string objectName,
        Font font,
        int fontSize,
        FontStyle fontStyle,
        Color color,
        Vector2 anchoredPosition,
        Vector2 sizeDelta,
        Vector2 outlineDistance,
        Vector2 shadowDistance)
    {
        var go = new GameObject(objectName, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);

        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0f);
        rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = anchoredPosition;
        rt.sizeDelta = sizeDelta;

        var text = go.GetComponent<Text>();
        text.font = font;
        text.fontSize = fontSize;
        text.fontStyle = fontStyle;
        text.color = color;
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;

        var outline = go.AddComponent<Outline>();
        outline.effectColor = TextOutlineColor;
        outline.effectDistance = outlineDistance;

        var shadow = go.AddComponent<Shadow>();
        shadow.effectColor = TextShadowColor;
        shadow.effectDistance = shadowDistance;

        return text;
    }

    private void RecycleUnseenMarkers()
    {
        staleEntities.Clear();
        foreach (KeyValuePair<PlayerEntity, MarkerView> kv in activeMarkers)
        {
            if (!kv.Value.seenThisFrame)
            {
                staleEntities.Add(kv.Key);
            }
        }

        for (int i = 0; i < staleEntities.Count; i++)
        {
            PlayerEntity key = staleEntities[i];
            if (!activeMarkers.TryGetValue(key, out MarkerView marker))
                continue;

            activeMarkers.Remove(key);
            if (marker != null && marker.root != null)
            {
                marker.ResetCachedState();
                markerPool.Push(marker);
            }
        }
        staleEntities.Clear();
    }

    private void ApplyDepthOrder()
    {
        int count = visibleDepthOrder.Count;
        if (count <= 1)
        {
            lastAppliedDepthOrder.Clear();
            return;
        }

        // Sắp xếp xa -> gần (insertion sort, 0 GC): đồng đội đứng gần luôn vẽ đè lên đồng đội đứng xa.
        for (int i = 1; i < count; i++)
        {
            MarkerView key = visibleDepthOrder[i];
            int j = i - 1;
            while (j >= 0 && visibleDepthOrder[j].lastCameraDistance < key.lastCameraDistance)
            {
                visibleDepthOrder[j + 1] = visibleDepthOrder[j];
                j--;
            }
            visibleDepthOrder[j + 1] = key;
        }

        bool orderMatches = lastAppliedDepthOrder.Count == count;
        if (orderMatches)
        {
            for (int i = 0; i < count; i++)
            {
                if (!ReferenceEquals(lastAppliedDepthOrder[i], visibleDepthOrder[i]))
                {
                    orderMatches = false;
                    break;
                }
            }
        }
        if (orderMatches)
            return;

        lastAppliedDepthOrder.Clear();
        for (int i = 0; i < count; i++)
        {
            MarkerView mv = visibleDepthOrder[i];
            lastAppliedDepthOrder.Add(mv);
            Transform tr = mv.rootRect;
            if (tr != null && tr.GetSiblingIndex() != i)
            {
                tr.SetSiblingIndex(i);
            }
        }
    }

    private void HideAllMarkers()
    {
        foreach (KeyValuePair<PlayerEntity, MarkerView> kv in activeMarkers)
        {
            kv.Value?.SetVisible(false);
        }
        lastAppliedDepthOrder.Clear();
        VisibleMarkerCount = 0;
    }

    private PlayerEntity ResolveLocalPlayer()
    {
        if (cachedLocalPlayer != null
            && cachedLocalPlayer.IsLocalPlayer
            && cachedLocalPlayer.isActiveAndEnabled
            && cachedLocalPlayer.gameObject.activeInHierarchy)
        {
            return cachedLocalPlayer;
        }

        cachedLocalPlayer = null;
        IReadOnlyList<PlayerEntity> entities = PlayerEntity.AllActiveEntities;
        for (int i = 0; i < entities.Count; i++)
        {
            PlayerEntity entity = entities[i];
            if (entity != null
                && entity.IsLocalPlayer
                && entity.isActiveAndEnabled
                && entity.gameObject.activeInHierarchy)
            {
                cachedLocalPlayer = entity;
                return cachedLocalPlayer;
            }
        }

        return null;
    }

    private Camera ResolveActiveCamera()
    {
        if (overrideCamera != null)
            return overrideCamera;

        if (cachedActiveCamera != null && cachedActiveCamera.isActiveAndEnabled)
            return cachedActiveCamera;

        Camera cam = Camera.main;
        if (cam != null && cam.isActiveAndEnabled)
        {
            cachedActiveCamera = cam;
            return cam;
        }

        int camCount = Camera.allCamerasCount;
        if (camCount > 0)
        {
            if (cameraScratchBuffer == null || cameraScratchBuffer.Length < camCount)
            {
                cameraScratchBuffer = new Camera[Mathf.Max(camCount, 8)];
            }

            int filled = Camera.GetAllCameras(cameraScratchBuffer);
            Camera found = null;
            for (int i = 0; i < filled; i++)
            {
                Camera candidate = cameraScratchBuffer[i];
                cameraScratchBuffer[i] = null;
                if (found == null && candidate != null && candidate.isActiveAndEnabled)
                {
                    found = candidate;
                }
            }

            if (found != null)
            {
                cachedActiveCamera = found;
                return found;
            }
        }

        cachedActiveCamera = null;
        return null;
    }

    private static void DestroySafe(Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }
}
