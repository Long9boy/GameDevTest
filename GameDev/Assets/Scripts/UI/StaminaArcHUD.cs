using System.Collections.Generic;
using Game.Entity.Player;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Thanh thể lực hình vòng cung bên phải màn hình cho người chơi local:
/// - Tự động hiện mượt khi thể lực tụt, đang chạy nhanh, đang lướt (Dash) hoặc kiệt sức.
/// - Khi thể lực đầy và không có tương tác sau một khoảng ngắn (idleHideDelay), thanh vòng cung mờ dần và ẩn hoàn toàn.
/// - Đổi màu trực quan: xanh ngọc/vàng sáng (đầy) -> cam (thấp <= 30%) -> đỏ nhấp nháy (kiệt sức 3s Walk).
/// - Kèm dải vòng cung mảnh hiển thị hồi chiêu Dash (1.5s) khi đang hồi.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(270)]
public sealed class StaminaArcHUD : MonoBehaviour
{
    public static StaminaArcHUD Instance { get; private set; }

    private const int ArcCanvasSortingOrder = 470;
    private static readonly Vector2 ReferenceResolution = new Vector2(1920f, 1080f);

    private static readonly Color TrackColor = new Color(0.04f, 0.06f, 0.11f, 0.42f);
    private static readonly Color TrackBorderColor = new Color(0.91f, 0.77f, 0.42f, 0.28f);
    private static readonly Color FullStaminaColor = new Color(0.24f, 0.94f, 0.66f, 0.86f);
    private static readonly Color MidStaminaColor = new Color(0.96f, 0.80f, 0.30f, 0.86f);
    private static readonly Color LowStaminaColor = new Color(1.00f, 0.36f, 0.18f, 0.90f);
    private static readonly Color RecoveryLockColor = new Color(1.00f, 0.48f, 0.18f, 0.90f);
    private static readonly Color ExhaustedColor = new Color(1.00f, 0.20f, 0.22f, 0.92f);
    private static readonly Color DashCdColor = new Color(0.32f, 0.84f, 1.00f, 0.72f);

    [Header("Vị trí & hình dáng vòng cung bên phải màn hình")]
    [Tooltip("Tọa độ neo của tâm vòng cung trên canvas 1920x1080 (nằm gọn phía phải màn hình, không che tầm nhìn).")]
    public Vector2 arcCenterOffset = new Vector2(440f, -20f);
    [Min(40f)] public float arcRadius = 132f;
    [Min(4f)] public float arcThickness = 10f;
    [Range(10f, 80f)] public float arcHalfSpanDegrees = 32f;
    [Range(0.15f, 1f)] public float maxDisplayAlpha = 0.54f;

    [Header("Tự ẩn khi không tương tác")]
    [Min(0.1f)] public float idleHideDelay = 1.4f;
    [Min(1f)] public float fadeInSpeed = 12f;
    [Min(0.5f)] public float fadeOutSpeed = 3.2f;

    [Header("Ghi đè (Test)")]
    public PlayerEntity overrideLocalPlayer;

    private Canvas arcCanvas;
    private CanvasGroup canvasGroup;
    private RectTransform containerRect;
    private float lastAppliedHudScale = -1f;
    private CurvedArcGraphic borderArc;
    private CurvedArcGraphic trackArc;
    private CurvedArcGraphic fillArc;
    private CurvedArcGraphic dashCdArc;
    private Text statusLabel;
    private PlayerEntity cachedLocalPlayer;
    private PlayerStamina cachedStamina;
    private float currentAlpha;
    private float displayedFill = 1f;
    private string lastStatusText = string.Empty;

    public Canvas ArcCanvas => arcCanvas;
    public float CurrentAlpha => currentAlpha;
    public bool IsArcVisible => currentAlpha > 0.01f;
    public float DisplayedFill => displayedFill;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        Instance = null;
    }

    public static StaminaArcHUD EnsureInstance()
    {
        if (Instance != null)
            return Instance;

        StaminaArcHUD existing = FindAnyObjectByType<StaminaArcHUD>();
        if (existing != null)
        {
            Instance = existing;
            return existing;
        }

        var go = new GameObject("StaminaArcHUD");
        return go.AddComponent<StaminaArcHUD>();
    }

    public static void Prewarm()
    {
        StaminaArcHUD hud = EnsureInstance();
        if (hud != null)
        {
            hud.EnsureCanvasBuilt();
            hud.SetAlphaImmediate(0f);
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
        EnsureCanvasBuilt();
        SetAlphaImmediate(0f);
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        if (arcCanvas != null)
        {
            DestroySafe(arcCanvas.gameObject);
            arcCanvas = null;
        }
    }

    private void LateUpdate()
    {
        StepVisual(Time.unscaledDeltaTime);
    }

    public void RefreshImmediate()
    {
        EnsureCanvasBuilt();
        StepVisual(0.016f);
    }

    public void StepVisual(float dt)
    {
        EnsureCanvasBuilt();

        if (ShouldHideCompletely())
        {
            SetAlphaImmediate(0f);
            return;
        }

        PlayerStamina stamina = ResolveLocalStamina();
        if (stamina == null)
        {
            SetAlphaImmediate(0f);
            return;
        }

        float percent = stamina.StaminaPercent;
        bool isFull = percent >= 0.999f;
        bool hasInteraction = !isFull
            || stamina.IsExhausted
            || stamina.IsWaitingForFullRecovery
            || stamina.IsDashing
            || stamina.DashCooldownRemaining > 0.01f
            || stamina.TimeSinceLastInteraction < idleHideDelay;

        float targetAlpha = hasInteraction ? Mathf.Clamp(maxDisplayAlpha, 0.15f, 1f) : 0f;
        float fadeRate = targetAlpha > currentAlpha ? fadeInSpeed : fadeOutSpeed;
        currentAlpha = Mathf.MoveTowards(currentAlpha, targetAlpha, fadeRate * Mathf.Max(0.001f, dt));

        if (canvasGroup != null)
            canvasGroup.alpha = currentAlpha;

        if (containerRect != null)
        {
            float hudScale = GameSettings.HudScale;
            if (Mathf.Abs(lastAppliedHudScale - hudScale) > 0.001f)
            {
                lastAppliedHudScale = hudScale;
                containerRect.localScale = new Vector3(hudScale, hudScale, 1f);
            }
        }

        bool active = currentAlpha > 0.002f;
        if (arcCanvas != null && arcCanvas.enabled != active)
            arcCanvas.enabled = active;

        if (!active)
            return;

        displayedFill = Mathf.MoveTowards(displayedFill, percent, 6.5f * Mathf.Max(0.001f, dt));
        if (Mathf.Abs(displayedFill - percent) < 0.001f)
            displayedFill = percent;

        if (fillArc != null)
        {
            fillArc.FillAmount = displayedFill;
            Color targetColor;
            if (stamina.IsExhausted)
            {
                float blink = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 14f);
                targetColor = Color.Lerp(LowStaminaColor, ExhaustedColor, blink);
            }
            else if (stamina.IsWaitingForFullRecovery)
            {
                // Đang khóa Shift/Chuột phải cho đến khi hồi đầy 100%
                targetColor = Color.Lerp(ExhaustedColor, RecoveryLockColor, percent);
            }
            else if (percent <= 0.30f)
            {
                targetColor = Color.Lerp(LowStaminaColor, MidStaminaColor, percent / 0.30f);
            }
            else
            {
                targetColor = Color.Lerp(MidStaminaColor, FullStaminaColor, (percent - 0.30f) / 0.70f);
            }
            fillArc.color = targetColor;
        }

        if (dashCdArc != null)
        {
            bool showDashCd = stamina.DashCooldownRemaining > 0.01f;
            dashCdArc.enabled = showDashCd;
            if (showDashCd)
            {
                dashCdArc.FillAmount = stamina.DashCooldownProgress;
                dashCdArc.color = DashCdColor;
            }
        }

        if (statusLabel != null)
        {
            string nextText;
            if (stamina.IsExhausted)
            {
                nextText = $"KIỆT SỨC\n{stamina.ExhaustedTimeRemaining:F1}s";
            }
            else if (stamina.IsWaitingForFullRecovery)
            {
                nextText = $"HỒI ĐẦY\n{Mathf.RoundToInt(percent * 100f)}%";
            }
            else
            {
                nextText = string.Empty;
            }
            if (nextText != lastStatusText)
            {
                lastStatusText = nextText;
                statusLabel.text = nextText;
                statusLabel.enabled = !string.IsNullOrEmpty(nextText);
            }
        }
    }

    private void SetAlphaImmediate(float alpha)
    {
        currentAlpha = Mathf.Clamp01(alpha);
        if (canvasGroup != null)
            canvasGroup.alpha = currentAlpha;
        if (arcCanvas != null)
            arcCanvas.enabled = currentAlpha > 0.002f;
    }

    private bool ShouldHideCompletely()
    {
        if (MatchManager.IsMatchLoading)
            return true;
        if (MatchManager.Instance != null && MatchManager.Instance.isGameOver)
            return true;

        PlayerEntity observed = ResolveObservedEntity();
        if (observed == null || !observed.IsAlive || observed.IsSpawnHidden)
            return true;

        return false;
    }

    private PlayerEntity ResolveObservedEntity()
    {
        if (overrideLocalPlayer != null)
            return overrideLocalPlayer;

        // Nếu người chơi local đang chết và theo dõi đồng đội (kể cả bot), hiển thị thanh thể lực của đồng đội đang xem
        var respawn = MatchManager.Instance != null ? MatchManager.Instance.RespawnController : null;
        if (respawn != null && respawn.IsSpectating && respawn.CurrentSpectatedTeammate != null)
            return respawn.CurrentSpectatedTeammate;

        return ResolveLocalPlayer();
    }

    private PlayerEntity ResolveLocalPlayer()
    {
        if (overrideLocalPlayer != null)
            return overrideLocalPlayer;

        if (cachedLocalPlayer != null && cachedLocalPlayer.IsLocalPlayer && cachedLocalPlayer.gameObject.activeInHierarchy)
            return cachedLocalPlayer;

        cachedLocalPlayer = null;
        IReadOnlyList<PlayerEntity> entities = PlayerEntity.AllActiveEntities;
        for (int i = 0; i < entities.Count; i++)
        {
            PlayerEntity e = entities[i];
            if (e != null && e.IsLocalPlayer && e.gameObject.activeInHierarchy)
            {
                cachedLocalPlayer = e;
                cachedStamina = e.GetComponent<PlayerStamina>();
                return cachedLocalPlayer;
            }
        }

        return null;
    }

    private PlayerStamina ResolveLocalStamina()
    {
        PlayerEntity observed = ResolveObservedEntity();
        if (observed == null)
            return null;

        if (cachedStamina == null || cachedStamina.gameObject != observed.gameObject)
            cachedStamina = observed.GetComponent<PlayerStamina>();
        return cachedStamina;
    }

    private void EnsureCanvasBuilt()
    {
        if (arcCanvas != null)
            return;

        var canvasGo = new GameObject("StaminaArcCanvas");
        canvasGo.transform.SetParent(transform, false);

        arcCanvas = canvasGo.AddComponent<Canvas>();
        arcCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        arcCanvas.sortingOrder = ArcCanvasSortingOrder;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = ReferenceResolution;
        scaler.matchWidthOrHeight = 0.5f;

        canvasGroup = canvasGo.AddComponent<CanvasGroup>();
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;
        canvasGroup.alpha = 0f;

        var containerGo = new GameObject("StaminaArcGroup", typeof(RectTransform));
        containerGo.transform.SetParent(canvasGo.transform, false);
        var containerRt = containerGo.GetComponent<RectTransform>();
        containerRect = containerRt;
        containerRt.anchorMin = new Vector2(0.5f, 0.5f);
        containerRt.anchorMax = new Vector2(0.5f, 0.5f);
        containerRt.anchoredPosition = arcCenterOffset;
        containerRt.sizeDelta = new Vector2((arcRadius + arcThickness + 40f) * 2f, (arcRadius + arcThickness + 40f) * 2f);

        float startDeg = -arcHalfSpanDegrees;
        float endDeg = arcHalfSpanDegrees;

        borderArc = CreateArc(containerGo.transform, "ArcBorder", arcRadius, arcThickness + 5f, startDeg - 1.5f, endDeg + 1.5f, 1f, TrackBorderColor);
        trackArc = CreateArc(containerGo.transform, "ArcTrack", arcRadius, arcThickness, startDeg, endDeg, 1f, TrackColor);
        fillArc = CreateArc(containerGo.transform, "ArcFill", arcRadius, arcThickness - 3f, startDeg, endDeg, 1f, FullStaminaColor);
        dashCdArc = CreateArc(containerGo.transform, "DashCdArc", arcRadius + arcThickness * 0.85f + 4f, 4.5f, startDeg, endDeg, 1f, DashCdColor);
        dashCdArc.enabled = false;

        Font font = GameUITheme.DisplayFont;
        var labelGo = new GameObject("ExhaustedLabel", typeof(RectTransform), typeof(Text));
        labelGo.transform.SetParent(containerGo.transform, false);
        var labelRt = labelGo.GetComponent<RectTransform>();
        labelRt.anchoredPosition = new Vector2(arcRadius + 64f, 0f);
        labelRt.sizeDelta = new Vector2(120f, 52f);
        statusLabel = labelGo.GetComponent<Text>();
        statusLabel.font = font;
        statusLabel.fontSize = 15;
        statusLabel.fontStyle = FontStyle.Bold;
        statusLabel.color = new Color(1f, 0.42f, 0.38f, 1f);
        statusLabel.alignment = TextAnchor.MiddleLeft;
        statusLabel.raycastTarget = false;
        statusLabel.enabled = false;

        var outline = labelGo.AddComponent<Outline>();
        outline.effectColor = new Color(0f, 0f, 0f, 0.9f);
        outline.effectDistance = new Vector2(1.2f, -1.2f);
    }

    private static CurvedArcGraphic CreateArc(
        Transform parent,
        string name,
        float radius,
        float thickness,
        float startAngleDeg,
        float endAngleDeg,
        float fillAmount,
        Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(CurvedArcGraphic));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        var arc = go.GetComponent<CurvedArcGraphic>();
        arc.raycastTarget = false;
        arc.Radius = radius;
        arc.Thickness = thickness;
        arc.StartAngleDeg = startAngleDeg;
        arc.EndAngleDeg = endAngleDeg;
        arc.FillAmount = fillAmount;
        arc.color = color;
        return arc;
    }

    private static void DestroySafe(Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }

    /// <summary>
    /// Mesh UI vẽ vòng cung trơn mịn (0 texture, độ nét vector ở mọi độ phân giải)
    /// dọc cung tròn từ góc StartAngleDeg đến EndAngleDeg (0° = bên phải màn hình).
    /// </summary>
    public sealed class CurvedArcGraphic : MaskableGraphic
    {
        [SerializeField] private float radius = 155f;
        [SerializeField] private float thickness = 14f;
        [SerializeField] private float startAngleDeg = -42f;
        [SerializeField] private float endAngleDeg = 42f;
        [SerializeField, Range(0f, 1f)] private float fillAmount = 1f;
        [SerializeField, Range(8, 96)] private int segments = 44;

        public float Radius
        {
            get => radius;
            set { if (!Mathf.Approximately(radius, value)) { radius = value; SetVerticesDirty(); } }
        }

        public float Thickness
        {
            get => thickness;
            set { if (!Mathf.Approximately(thickness, value)) { thickness = value; SetVerticesDirty(); } }
        }

        public float StartAngleDeg
        {
            get => startAngleDeg;
            set { if (!Mathf.Approximately(startAngleDeg, value)) { startAngleDeg = value; SetVerticesDirty(); } }
        }

        public float EndAngleDeg
        {
            get => endAngleDeg;
            set { if (!Mathf.Approximately(endAngleDeg, value)) { endAngleDeg = value; SetVerticesDirty(); } }
        }

        public float FillAmount
        {
            get => fillAmount;
            set
            {
                float clamped = Mathf.Clamp01(value);
                if (Mathf.Abs(fillAmount - clamped) > 0.0005f)
                {
                    fillAmount = clamped;
                    SetVerticesDirty();
                }
            }
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (fillAmount <= 0.0005f || thickness <= 0.1f || radius <= 1f)
                return;

            float span = (endAngleDeg - startAngleDeg) * fillAmount;
            if (Mathf.Abs(span) <= 0.01f)
                return;

            int segCount = Mathf.Max(4, Mathf.CeilToInt(segments * fillAmount));
            float innerR = Mathf.Max(1f, radius - thickness * 0.5f);
            float outerR = radius + thickness * 0.5f;
            Color32 col = color;

            for (int i = 0; i <= segCount; i++)
            {
                float t = (float)i / segCount;
                float angleRad = (startAngleDeg + span * t) * Mathf.Deg2Rad;
                float cos = Mathf.Cos(angleRad);
                float sin = Mathf.Sin(angleRad);

                UIVertex vInner = UIVertex.simpleVert;
                vInner.color = col;
                vInner.position = new Vector3(cos * innerR, sin * innerR, 0f);
                vInner.uv0 = new Vector2(0f, t);

                UIVertex vOuter = UIVertex.simpleVert;
                vOuter.color = col;
                vOuter.position = new Vector3(cos * outerR, sin * outerR, 0f);
                vOuter.uv0 = new Vector2(1f, t);

                vh.AddVert(vInner);
                vh.AddVert(vOuter);
            }

            for (int i = 0; i < segCount; i++)
            {
                int baseIdx = i * 2;
                vh.AddTriangle(baseIdx, baseIdx + 1, baseIdx + 3);
                vh.AddTriangle(baseIdx, baseIdx + 3, baseIdx + 2);
            }
        }
    }
}
