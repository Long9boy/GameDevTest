using System.Collections.Generic;
using Game.Entity.Player;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Hiển thị hiệu ứng viền màn hình màu đỏ cho người chơi local khi chịu sát thương hoặc còn ít máu:
/// - Khi người chơi local nhận sát thương, viền màn hình lập tức chớp đỏ nổi bật rồi dịu dần.
/// - Máu càng thấp, viền đỏ càng lan rộng vào trong màn hình (điều chỉnh độ dày 9-slice mượt theo % máu mất).
/// - Khi máu còn dưới 20% (và nhân vật vẫn còn sống), viền đỏ sẽ nhấp nháy liên tục để cảnh báo nguy hiểm.
/// - Dùng Canvas ScreenSpaceOverlay riêng (sortingOrder 460: trên TeammateIndicatorHUD 450, dưới MatchHUDCanvas 500
///   và LobbyCanvas 999), không chặn raycast, không dùng custom shader nên đảm bảo hoạt động ổn định cả HDRP & bản build.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(265)]
public sealed class DamageScreenBorderHUD : MonoBehaviour
{
    public static DamageScreenBorderHUD Instance { get; private set; }

    private const int BorderCanvasSortingOrder = 460;
    private static readonly Vector2 ReferenceResolution = new Vector2(1920f, 1080f);

    private const int VignetteTextureSize = 256;
    private const float VignetteSpriteBorder = 124f;
    private const float VignetteEffectiveBorder = 122f;
    private const float VignetteEdgePeakAlpha = 0.40f;
    private const float VignetteFalloffExponent = 2.5f;

    private static Texture2D cachedVignetteTexture;
    private static Sprite cachedVignetteSprite;

    [Header("Màu sắc viền sát thương")]
    [Tooltip("Màu đỏ nền của viền màn hình khi bị thương hoặc máu thấp.")]
    public Color damageBorderColor = new Color(0.88f, 0.04f, 0.05f, 1f);

    [Tooltip("Màu đỏ rực nhấn mạnh tại khoảnh khắc nhận sát thương và đỉnh nhịp nhấp nháy.")]
    public Color hitFlashBorderColor = new Color(1.00f, 0.12f, 0.08f, 1f);

    [Header("Độ rộng viền đỏ theo lượng máu (pixel ở 1080p)")]
    [Tooltip("Độ rộng tối thiểu của viền đỏ khi máu còn gần đầy.")]
    [Min(24f)] public float minBorderWidthPx = 72f;

    [Tooltip("Độ rộng tối đa của viền đỏ khi máu tụt sát 0% (bao gồm vùng mờ dần vào trong).")]
    [Min(60f)] public float maxBorderWidthPx = 250f;

    [Tooltip("Độ cong mở rộng viền theo % máu đã mất.")]
    [Range(0.4f, 2f)] public float borderWidthCurveExponent = 0.98f;

    [Tooltip("Độ rộng cộng thêm tức thời khi vừa trúng đòn để tạo cảm giác va chạm.")]
    [Min(0f)] public float hitFlashWidthBonusPx = 26f;

    [Tooltip("Độ rộng phồng nhẹ theo nhịp nhấp nháy khi máu dưới ngưỡng nguy hiểm.")]
    [Min(0f)] public float criticalBlinkWidthBonusPx = 22f;

    [Tooltip("Tốc độ mở rộng viền khi máu giảm.")]
    [Min(1f)] public float borderExpandSpeed = 14f;

    [Tooltip("Tốc độ thu hẹp viền khi được hồi máu.")]
    [Min(1f)] public float borderShrinkSpeed = 6f;

    [Header("Chớp đỏ khi nhận sát thương")]
    [Tooltip("Thời gian dịu dần của cú chớp đỏ sau mỗi lần nhận sát thương (giây).")]
    [Min(0.05f)] public float hitFlashDuration = 0.55f;

    [Tooltip("Độ đậm chớp đỏ tối thiểu khi trúng đòn ở mức máu cao.")]
    [Range(0.1f, 1f)] public float minHitFlashAlpha = 0.38f;

    [Tooltip("Độ đậm chớp đỏ tối đa khi trúng đòn ở mức máu thấp.")]
    [Range(0.2f, 1f)] public float maxHitFlashAlpha = 0.58f;

    [Header("Viền duy trì theo lượng máu mất")]
    [Tooltip("Độ đậm viền đỏ duy trì tối đa (trước khi vào ngưỡng nhấp nháy dưới 20%).")]
    [Range(0f, 1f)] public float maxPersistentAlpha = 0.38f;

    [Tooltip("Độ cong tăng độ đậm viền duy trì theo % máu đã mất.")]
    [Range(0.4f, 2f)] public float persistentAlphaExponent = 0.85f;

    [Header("Nhấp nháy khi máu dưới 20%")]
    [Tooltip("Ngưỡng phần trăm máu kích hoạt hiệu ứng viền đỏ nhấp nháy (0.20 = dưới 20%).")]
    [Range(0.01f, 0.5f)] public float criticalHealthThreshold = 0.20f;

    [Tooltip("Tần số nhấp nháy của viền đỏ khi máu dưới ngưỡng nguy hiểm (chu kỳ / giây).")]
    [Range(0.5f, 5f)] public float criticalBlinkFrequency = 2.25f;

    [Tooltip("Độ đậm thấp nhất trong mỗi nhịp nhấp nháy (0 = tắt hẳn giữa các nhịp để thấy rõ trong không gian màu Linear HDRP).")]
    [Range(0f, 0.5f)] public float criticalBlinkMinAlpha = 0.0f;

    [Tooltip("Độ đậm cao nhất trong mỗi nhịp nhấp nháy.")]
    [Range(0.2f, 1f)] public float criticalBlinkMaxAlpha = 0.58f;

    [Header("Ghi đè (Test)")]
    [Tooltip("PlayerEntity ghi đè phục vụ kiểm thử tự động; để trống sẽ tự theo dõi local player đang hoạt động.")]
    public PlayerEntity overrideLocalPlayer;

    private Canvas borderCanvas;
    private Image borderImage;
    private PlayerEntity cachedLocalPlayer;
    private PlayerEntity lastEvaluatedPlayer;

    private float hitFlash;
    private float smoothedMissingHealth;
    private float blinkPhase;
    private bool wasCriticalLowHealth;

    private float lastAppliedWidthPx = -1f;
    private Color lastAppliedColor = new Color(-1f, -1f, -1f, -1f);
    private bool isSubscribed;

    public Canvas BorderCanvas => borderCanvas;
    public Image BorderImage => borderImage;
    public PlayerEntity TrackedLocalPlayer => cachedLocalPlayer;
    public float CurrentHealthPercent { get; private set; } = 1f;
    public float CurrentHitFlash => hitFlash;
    public float CurrentBorderWidthPx { get; private set; }
    public float CurrentAlpha { get; private set; }
    public bool IsCriticalLowHealth { get; private set; }
    public float CurrentBlinkWave { get; private set; }
    public bool IsBorderVisible => borderImage != null && borderImage.enabled && CurrentAlpha > 0.001f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        Instance = null;
    }

    /// <summary>Đảm bảo luôn có một instance DamageScreenBorderHUD hoạt động trong scene hiện tại.</summary>
    public static DamageScreenBorderHUD EnsureInstance()
    {
        if (Instance != null)
            return Instance;

        DamageScreenBorderHUD existing = FindAnyObjectByType<DamageScreenBorderHUD>();
        if (existing != null)
        {
            Instance = existing;
            return existing;
        }

        var go = new GameObject("DamageScreenBorderHUD");
        return go.AddComponent<DamageScreenBorderHUD>();
    }

    /// <summary>Tạo trước vignette texture/sprite và Canvas trong giai đoạn loading để tránh khựng frame đầu vào trận.</summary>
    public static void Prewarm()
    {
        GetOrCreateVignetteSprite();
        DamageScreenBorderHUD hud = EnsureInstance();
        if (hud != null)
        {
            hud.EnsureCanvasBuilt();
            hud.HideBorderVisual();
        }
    }

    /// <summary>Tính độ rộng cơ bản (pixel ở độ phân giải tham chiếu 1080p) của viền đỏ tương ứng với % máu.</summary>
    public float EvaluateBaseBorderWidthPx(float healthPercent)
    {
        float clampedHp = Mathf.Clamp01(healthPercent);
        float missing = 1f - clampedHp;
        float exp = Mathf.Max(0.05f, borderWidthCurveExponent);
        float minW = Mathf.Max(16f, minBorderWidthPx);
        float maxW = Mathf.Max(minW, maxBorderWidthPx);
        float widthT = missing > 0f ? Mathf.Pow(missing, exp) : 0f;
        return Mathf.Lerp(minW, maxW, widthT);
    }

    /// <summary>
    /// Tính màu và độ mờ của một texel trong texture 9-slice vignette thủ tục.
    /// Đậm nhất sát mép màn hình rồi mờ dần mượt (gradient mũ cao tối ưu cho không gian Linear HDRP)
    /// về trong suốt hoàn toàn ở phía trong, C1 liên tục qua đường cắt 9-slice và không tạo khối dày ở 4 góc.
    /// </summary>
    public static Color EvaluateVignetteTexel(int x, int y, int textureSize = VignetteTextureSize)
    {
        float size = Mathf.Max(8, textureSize);
        float effectiveBorder = VignetteEffectiveBorder * (size / VignetteTextureSize);

        float px = x + 0.5f;
        float py = y + 0.5f;
        float distX = Mathf.Min(px, size - px);
        float distY = Mathf.Min(py, size - py);

        float fx = Mathf.Clamp01(1f - distX / effectiveBorder);
        float fy = Mathf.Clamp01(1f - distY / effectiveBorder);

        // Mờ dần mượt từ sát mép vào trong theo từng trục (tránh góc bị đặc dày) rồi hòa trộn screen-blend.
        float ax = fx > 0f ? VignetteEdgePeakAlpha * Mathf.Pow(fx, VignetteFalloffExponent) : 0f;
        float ay = fy > 0f ? VignetteEdgePeakAlpha * Mathf.Pow(fy, VignetteFalloffExponent) : 0f;
        float alpha = Mathf.Clamp01(ax + ay - ax * ay);

        // Giữ kênh RGB luôn sáng ở vùng mờ trong (không premultiply về đen) để bilinear filtering không bị viền xám.
        float shadeT = alpha;
        float r = Mathf.Lerp(1.00f, 0.82f, shadeT * shadeT);
        float g = Mathf.Lerp(1.00f, 0.62f, shadeT);
        float b = Mathf.Lerp(1.00f, 0.62f, shadeT);

        return new Color(r, g, b, alpha);
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            DestroySafe(this);
            return;
        }
        Instance = this;
        EnsureSubscribed();
        EnsureCanvasBuilt();
        HideBorderVisual();
    }

    private void OnEnable()
    {
        EnsureSubscribed();
        EnsureCanvasBuilt();
    }

    private void OnDisable()
    {
        if (isSubscribed)
        {
            PlayerEntity.AnyDamaged -= HandleAnyEntityDamaged;
            isSubscribed = false;
        }
        HideBorderVisual();
    }

    private void OnDestroy()
    {
        if (isSubscribed)
        {
            PlayerEntity.AnyDamaged -= HandleAnyEntityDamaged;
            isSubscribed = false;
        }

        if (Instance == this)
            Instance = null;

        if (borderCanvas != null)
        {
            DestroySafe(borderCanvas.gameObject);
            borderCanvas = null;
            borderImage = null;
        }
    }

    private void EnsureSubscribed()
    {
        if (isSubscribed)
            return;
        PlayerEntity.AnyDamaged -= HandleAnyEntityDamaged;
        PlayerEntity.AnyDamaged += HandleAnyEntityDamaged;
        isSubscribed = true;
    }

    /// <summary>Gỡ đăng ký sự kiện thủ công (hữu ích khi dọn dẹp đối tượng trong EditMode test).</summary>
    public void DetachListeners()
    {
        PlayerEntity.AnyDamaged -= HandleAnyEntityDamaged;
        isSubscribed = false;
    }

    private void LateUpdate()
    {
        StepSimulation(Mathf.Min(Time.deltaTime, 0.1f));
    }

    /// <summary>Đặt lại toàn bộ trạng thái chớp đỏ & nhấp nháy (dùng khi bắt đầu hoặc chơi lại trận).</summary>
    public void ResetVisualState()
    {
        hitFlash = 0f;
        blinkPhase = 0f;
        wasCriticalLowHealth = false;
        IsCriticalLowHealth = false;
        CurrentBlinkWave = 0f;
        CurrentAlpha = 0f;
        cachedLocalPlayer = null;
        lastEvaluatedPlayer = null;
        smoothedMissingHealth = 0f;
        HideBorderVisual();
    }

    /// <summary>Cập nhật ngay lập tức trạng thái viền theo máu hiện tại (bỏ qua làm mượt theo thời gian).</summary>
    public void RefreshImmediate()
    {
        EnsureSubscribed();
        EnsureCanvasBuilt();
        EvaluateInternal(0f, snapMissingHealth: true);
    }

    /// <summary>Tiến hóa mô phỏng hiệu ứng theo deltaTime (gọi mỗi frame hoặc gọi trực tiếp trong EditMode test).</summary>
    public void StepSimulation(float deltaTime)
    {
        EnsureSubscribed();
        EnsureCanvasBuilt();
        EvaluateInternal(Mathf.Max(0f, deltaTime), snapMissingHealth: false);
    }

    private void HandleAnyEntityDamaged(PlayerEntity entity, PlayerDamage damage, int appliedDamage)
    {
        if (this == null)
        {
            PlayerEntity.AnyDamaged -= HandleAnyEntityDamaged;
            isSubscribed = false;
            return;
        }

        if (!isActiveAndEnabled || entity == null || appliedDamage <= 0)
            return;

        if (ShouldSuppressOverlay())
            return;

        if (!IsTrackedLocalPlayer(entity))
            return;

        EnsureCanvasBuilt();

        bool switchedEntity = lastEvaluatedPlayer != entity;
        cachedLocalPlayer = entity;
        lastEvaluatedPlayer = entity;

        float hpPercent = Mathf.Clamp01(entity.HealthPercent);
        float missing = 1f - hpPercent;

        // Mở rộng độ rộng viền ngay lập tức khi trúng đòn để phản hồi tức thời.
        smoothedMissingHealth = switchedEntity ? missing : Mathf.Max(smoothedMissingHealth, missing);
        if (switchedEntity)
        {
            blinkPhase = 0f;
            wasCriticalLowHealth = false;
        }

        hitFlash = 1f;
        EvaluateForEntity(entity, 0f, snapMissingHealth: false);
    }

    private void EvaluateInternal(float dt, bool snapMissingHealth)
    {
        if (ShouldSuppressOverlay())
        {
            ResetRuntimeReadouts();
            HideBorderVisual();
            return;
        }

        PlayerEntity localPlayer = ResolveLocalPlayer();
        if (localPlayer == null)
        {
            lastEvaluatedPlayer = null;
            hitFlash = 0f;
            smoothedMissingHealth = 0f;
            blinkPhase = 0f;
            wasCriticalLowHealth = false;
            ResetRuntimeReadouts();
            HideBorderVisual();
            return;
        }

        if (localPlayer != lastEvaluatedPlayer)
        {
            lastEvaluatedPlayer = localPlayer;
            hitFlash = 0f;
            blinkPhase = 0f;
            wasCriticalLowHealth = false;
            smoothedMissingHealth = 1f - Mathf.Clamp01(localPlayer.HealthPercent);
            snapMissingHealth = true;
        }

        EvaluateForEntity(localPlayer, dt, snapMissingHealth);
    }

    private void EvaluateForEntity(PlayerEntity localPlayer, float dt, bool snapMissingHealth)
    {
        if (dt > 0f && hitFlash > 0f)
        {
            float duration = Mathf.Max(0.05f, hitFlashDuration);
            hitFlash = Mathf.Max(0f, hitFlash - dt / duration);
        }

        float healthPercent = Mathf.Clamp01(localPlayer.HealthPercent);
        bool isAlive = localPlayer.IsAlive;
        float targetMissing = 1f - healthPercent;

        if (snapMissingHealth || dt <= 0f)
        {
            smoothedMissingHealth = targetMissing;
        }
        else
        {
            float speed = targetMissing >= smoothedMissingHealth
                ? Mathf.Max(1f, borderExpandSpeed)
                : Mathf.Max(1f, borderShrinkSpeed);
            float t = 1f - Mathf.Exp(-speed * dt);
            smoothedMissingHealth = Mathf.Lerp(smoothedMissingHealth, targetMissing, t);
            if (Mathf.Abs(smoothedMissingHealth - targetMissing) < 0.0005f)
                smoothedMissingHealth = targetMissing;
        }

        // Dưới 20% máu (strictly < criticalHealthThreshold) và còn sống => nhấp nháy liên tục.
        bool isCritical = isAlive && healthPercent < criticalHealthThreshold;
        float blinkWave = 0f;
        if (isCritical)
        {
            if (!wasCriticalLowHealth)
            {
                // Bắt đầu ngay tại đỉnh sáng (cos(0) = 1) để người chơi nhận biết ngay khoảnh khắc tụt dưới 20%.
                blinkPhase = 0f;
            }
            else if (dt > 0f)
            {
                blinkPhase += dt * Mathf.Max(0.1f, criticalBlinkFrequency);
                if (blinkPhase >= 1000f)
                    blinkPhase -= 1000f;
            }

            float rawCos = 0.5f + 0.5f * Mathf.Cos(blinkPhase * Mathf.PI * 2f);
            // Tạo nhịp bật/tắt (nhấp nháy) có độ tương phản rõ ràng trong không gian màu Linear HDRP.
            blinkWave = Mathf.Pow(SmoothStep01(rawCos), 1.65f);
        }
        else
        {
            blinkPhase = 0f;
        }
        wasCriticalLowHealth = isCritical;

        float hitCurve = hitFlash > 0f ? Mathf.Pow(hitFlash, 1.35f) : 0f;
        float baseWidthPx = EvaluateBaseBorderWidthPx(1f - smoothedMissingHealth);
        float widthPx = baseWidthPx
                        + hitCurve * Mathf.Max(0f, hitFlashWidthBonusPx)
                        + (isCritical ? blinkWave * Mathf.Max(0f, criticalBlinkWidthBonusPx) : 0f);
        float maxWidthCap = Mathf.Max(minBorderWidthPx, maxBorderWidthPx)
                            + Mathf.Max(0f, hitFlashWidthBonusPx)
                            + Mathf.Max(0f, criticalBlinkWidthBonusPx);
        widthPx = Mathf.Clamp(widthPx, 16f, Mathf.Max(16f, maxWidthCap));

        float persistentAlpha = 0f;
        if (isAlive && smoothedMissingHealth > 0.0005f)
        {
            persistentAlpha = Mathf.Pow(smoothedMissingHealth, Mathf.Max(0.1f, persistentAlphaExponent))
                              * Mathf.Clamp01(maxPersistentAlpha);
        }

        float hitAlpha = hitCurve * Mathf.Lerp(
            Mathf.Clamp01(minHitFlashAlpha),
            Mathf.Clamp01(maxHitFlashAlpha),
            smoothedMissingHealth);

        float finalAlpha;
        if (isCritical)
        {
            // Khi dưới 20% máu: giữ nhịp nhấp nháy bật/tắt rõ rệt, không để hitFlash liên tiếp đè mất đáy tối
            // khi đang giao tranh với nhiều đòn liên hoàn. Cú trúng đòn vẫn tăng độ rực đỉnh và bung rộng viền.
            float minA = Mathf.Clamp01(criticalBlinkMinAlpha);
            float maxA = Mathf.Clamp(criticalBlinkMaxAlpha, minA, 1f);
            float peakA = Mathf.Clamp01(maxA + hitCurve * 0.06f);
            finalAlpha = Mathf.Clamp01(Mathf.Lerp(minA, peakA, blinkWave));
        }
        else
        {
            finalAlpha = Mathf.Clamp01(Mathf.Max(persistentAlpha, hitAlpha));
        }

        CurrentHealthPercent = healthPercent;
        CurrentBorderWidthPx = widthPx;
        CurrentAlpha = finalAlpha;
        IsCriticalLowHealth = isCritical;
        CurrentBlinkWave = blinkWave;

        if (!isCritical && finalAlpha <= 0.001f)
        {
            CurrentAlpha = 0f;
            HideBorderVisual();
            return;
        }

        float highlightT = Mathf.Clamp01(Mathf.Max(hitCurve, isCritical ? blinkWave * 0.75f : 0f));
        Color appliedColor = Color.Lerp(damageBorderColor, hitFlashBorderColor, highlightT);
        appliedColor.a = finalAlpha <= 0.001f ? 0f : finalAlpha;
        CurrentAlpha = appliedColor.a;

        ApplyBorderVisual(widthPx, appliedColor);
    }

    private void ApplyBorderVisual(float widthPx, Color color)
    {
        if (borderImage == null)
            return;

        bool wasDisabled = !borderImage.enabled;
        if (wasDisabled)
            borderImage.enabled = true;

        if (color.a > 0.001f && (wasDisabled || lastAppliedWidthPx < 0f || Mathf.Abs(widthPx - lastAppliedWidthPx) > 0.5f))
        {
            lastAppliedWidthPx = widthPx;
            borderImage.pixelsPerUnitMultiplier = VignetteSpriteBorder / Mathf.Max(16f, widthPx);
        }

        if (wasDisabled
            || Mathf.Abs(color.r - lastAppliedColor.r) > 0.0005f
            || Mathf.Abs(color.g - lastAppliedColor.g) > 0.0005f
            || Mathf.Abs(color.b - lastAppliedColor.b) > 0.0005f
            || Mathf.Abs(color.a - lastAppliedColor.a) > 0.0005f)
        {
            lastAppliedColor = color;
            borderImage.color = color;
        }
    }

    private void HideBorderVisual()
    {
        if (borderImage != null && borderImage.enabled)
        {
            borderImage.enabled = false;
        }
    }

    private void ResetRuntimeReadouts()
    {
        CurrentHealthPercent = 1f;
        CurrentBorderWidthPx = EvaluateBaseBorderWidthPx(1f);
        CurrentAlpha = 0f;
        IsCriticalLowHealth = false;
        CurrentBlinkWave = 0f;
    }

    private void EnsureCanvasBuilt()
    {
        if (borderCanvas != null && borderImage != null)
            return;

        var canvasGo = new GameObject("DamageScreenBorderCanvas");
        canvasGo.transform.SetParent(transform, false);

        borderCanvas = canvasGo.AddComponent<Canvas>();
        borderCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        borderCanvas.sortingOrder = BorderCanvasSortingOrder;
        borderCanvas.pixelPerfect = false;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = ReferenceResolution;
        scaler.matchWidthOrHeight = 0.5f;

        var imageGo = new GameObject("DamageBorderVignette", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        imageGo.transform.SetParent(canvasGo.transform, false);

        var rt = imageGo.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        borderImage = imageGo.GetComponent<Image>();
        borderImage.sprite = GetOrCreateVignetteSprite();
        borderImage.type = Image.Type.Sliced;
        borderImage.fillCenter = false;
        borderImage.raycastTarget = false;
        borderImage.maskable = false;
        borderImage.color = new Color(damageBorderColor.r, damageBorderColor.g, damageBorderColor.b, 0f);
        borderImage.pixelsPerUnitMultiplier = VignetteSpriteBorder / Mathf.Max(16f, minBorderWidthPx);
        borderImage.enabled = false;

        lastAppliedWidthPx = -1f;
        lastAppliedColor = new Color(-1f, -1f, -1f, -1f);
    }

    private static Sprite GetOrCreateVignetteSprite()
    {
        if (cachedVignetteSprite != null && cachedVignetteTexture != null)
            return cachedVignetteSprite;

        var tex = new Texture2D(VignetteTextureSize, VignetteTextureSize, TextureFormat.RGBA32, false)
        {
            name = "DamageScreenBorderVignetteTex",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };

        var pixels = new Color[VignetteTextureSize * VignetteTextureSize];
        for (int y = 0; y < VignetteTextureSize; y++)
        {
            int rowOffset = y * VignetteTextureSize;
            for (int x = 0; x < VignetteTextureSize; x++)
            {
                pixels[rowOffset + x] = EvaluateVignetteTexel(x, y, VignetteTextureSize);
            }
        }

        tex.SetPixels(pixels);
        tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        cachedVignetteTexture = tex;

        cachedVignetteSprite = Sprite.Create(
            tex,
            new Rect(0f, 0f, VignetteTextureSize, VignetteTextureSize),
            new Vector2(0.5f, 0.5f),
            100f,
            0u,
            SpriteMeshType.FullRect,
            new Vector4(VignetteSpriteBorder, VignetteSpriteBorder, VignetteSpriteBorder, VignetteSpriteBorder));
        cachedVignetteSprite.name = "DamageScreenBorderVignetteSprite";
        cachedVignetteSprite.hideFlags = HideFlags.HideAndDontSave;

        return cachedVignetteSprite;
    }

    private static bool ShouldSuppressOverlay()
    {
        if (MatchManager.IsMatchLoading)
            return true;

        if (MatchManager.Instance != null && MatchManager.Instance.isGameOver)
            return true;

        return false;
    }

    private bool IsTrackedLocalPlayer(PlayerEntity candidate)
    {
        if (candidate == null || !candidate.isActiveAndEnabled || !candidate.gameObject.activeInHierarchy)
            return false;

        if (overrideLocalPlayer != null)
            return candidate == overrideLocalPlayer;

        return candidate.IsLocalPlayer;
    }

    private PlayerEntity ResolveLocalPlayer()
    {
        if (overrideLocalPlayer != null)
        {
            if (overrideLocalPlayer.isActiveAndEnabled && overrideLocalPlayer.gameObject.activeInHierarchy)
            {
                cachedLocalPlayer = overrideLocalPlayer;
                return overrideLocalPlayer;
            }
            cachedLocalPlayer = null;
            return null;
        }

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

    private static float SmoothStep01(float x)
    {
        float t = Mathf.Clamp01(x);
        return t * t * (3f - 2f * t);
    }

    private static void DestroySafe(Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }
}
