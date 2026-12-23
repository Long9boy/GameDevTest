using System.Collections.Generic;
using Game.Champions.Hsin;
using Game.Entity.Player;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Khung kỹ năng & hồi chiêu ở góc dưới bên phải màn hình:
/// - Hiển thị 3 ô kỹ năng (Q, E, R); khi chưa có icon sẽ hiển thị khung trống sắc nét kèm phím tắt.
/// - Khi chiêu đang hồi: lớp nền tối phủ Radial360 quay ngược (từ 1 -> 0) và hiện số giây đếm ngược ngay bên trong.
/// - Tự động thay đổi kích thước theo cài đặt Kích thước HUD (GameSettings.HudScale).
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(278)]
public sealed class SkillCooldownHUD : MonoBehaviour
{
    public static SkillCooldownHUD Instance { get; private set; }

    private const int SkillCanvasSortingOrder = 485;
    private static readonly Vector2 ReferenceResolution = new Vector2(1920f, 1080f);

    private static readonly Color ReadyFrameTint = new Color(0.95f, 0.82f, 0.46f, 1f);
    private static readonly Color CooldownFrameTint = new Color(0.42f, 0.48f, 0.58f, 0.90f);
    private static readonly Color ActiveFrameTint = new Color(1.00f, 0.90f, 0.34f, 1f);
    private static readonly Color CooldownSweepColor = new Color(0.02f, 0.03f, 0.06f, 0.78f);
    private static readonly Color ActiveSweepColor = new Color(0.98f, 0.80f, 0.22f, 0.30f);

    private static readonly string[] DefaultHotkeys = { "Q", "E", "R" };
    private static readonly string[] DefaultPlaceholders = { "Chiêu 1", "Chiêu 2", "Chiêu 3" };

    private sealed class SkillSlotUI
    {
        public Image ornateFrameImage;
        public Outline borderOutline;
        public Image iconImage;
        public Text placeholderLabel;
        public Image cooldownOverlay;
        public Text cooldownNumberText;
        public Text hotkeyText;
        public int lastDisplayedTenths = int.MinValue;
        public bool lastWasActive;
        public bool lastWasOnCooldown;
        public bool hasCustomIconOverride;
    }

    [Header("Vị trí & kích thước góc dưới bên phải")]
    public Vector2 bottomRightMarginPx = new Vector2(24f, 24f);
    [Min(44f)] public float slotSizePx = 82f;
    [Min(4f)] public float slotSpacingPx = 14f;

    [Header("Icon kỹ năng tùy chọn (để trống sẽ tự nạp theo tướng hiện tại)")]
    public Sprite[] skillIcons = new Sprite[3];

    [Header("Ghi đè (Test)")]
    public PlayerEntity overrideLocalPlayer;

    private Canvas skillCanvas;
    private RectTransform containerRect;
    private Sprite solidSquareSprite;
    private readonly SkillSlotUI[] slots = new SkillSlotUI[3];
    private PlayerEntity cachedLocalPlayer;
    private HsinMovement cachedHsinMovement;
    private HsinCombat cachedHsinCombat;
    private IChampionSkillHudProvider cachedSkillHudProvider;
    private string lastLoadedIconsHeroId;
    private float lastAppliedHudScale = -1f;

    public Canvas SkillCanvas => skillCanvas;
    public RectTransform ContainerRect => containerRect;
    public int SlotCount => slots.Length;
    public float CurrentAppliedScale => lastAppliedHudScale;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        Instance = null;
    }

    public static SkillCooldownHUD EnsureInstance()
    {
        if (Instance != null) return Instance;
        SkillCooldownHUD existing = FindAnyObjectByType<SkillCooldownHUD>();
        if (existing != null)
        {
            Instance = existing;
            return existing;
        }
        var go = new GameObject("SkillCooldownHUD");
        return go.AddComponent<SkillCooldownHUD>();
    }

    public static void Prewarm()
    {
        SkillCooldownHUD hud = EnsureInstance();
        if (hud != null)
        {
            hud.EnsureBuilt();
            hud.ApplyHudScale(GameSettings.HudScale);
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

        if (skillCanvas != null)
        {
            DestroySafe(skillCanvas.gameObject);
            skillCanvas = null;
        }
        if (solidSquareSprite != null)
        {
            DestroySafe(solidSquareSprite.texture);
            DestroySafe(solidSquareSprite);
            solidSquareSprite = null;
        }
    }

    private void HandleHudScaleChanged(float scale)
    {
        ApplyHudScale(scale);
    }

    private void LateUpdate()
    {
        RefreshSkills();
    }

    public void RefreshImmediate()
    {
        EnsureBuilt();
        ApplyHudScale(GameSettings.HudScale);
        RefreshSkills();
    }

    public void SetSlotIcon(int index, Sprite icon)
    {
        if (index < 0 || index >= slots.Length) return;
        if (skillIcons == null || skillIcons.Length < slots.Length)
            skillIcons = new Sprite[slots.Length];
        skillIcons[index] = icon;

        EnsureBuilt();
        if (slots[index] != null)
            slots[index].hasCustomIconOverride = icon != null;
        ApplySlotSprite(index, icon);
    }

    public float GetSlotCooldownFill(int index)
    {
        if (index < 0 || index >= slots.Length || slots[index] == null || slots[index].cooldownOverlay == null)
            return 0f;
        return slots[index].cooldownOverlay.enabled ? slots[index].cooldownOverlay.fillAmount : 0f;
    }

    public string GetSlotCooldownText(int index)
    {
        if (index < 0 || index >= slots.Length || slots[index] == null || slots[index].cooldownNumberText == null)
            return string.Empty;
        return slots[index].cooldownNumberText.enabled ? slots[index].cooldownNumberText.text : string.Empty;
    }

    public Image GetSlotCooldownOverlay(int index)
    {
        if (index < 0 || index >= slots.Length || slots[index] == null)
            return null;
        return slots[index].cooldownOverlay;
    }

    private void RefreshSkills()
    {
        EnsureBuilt();

        bool shouldShow = !MatchManager.IsMatchLoading
            && (MatchManager.Instance == null || !MatchManager.Instance.isGameOver);

        if (skillCanvas != null && skillCanvas.enabled != shouldShow)
            skillCanvas.enabled = shouldShow;

        if (!shouldShow)
            return;

        ApplyHudScale(GameSettings.HudScale);
        ResolveLocalPlayer();

        if (cachedSkillHudProvider != null)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                cachedSkillHudProvider.GetSkillSlotState(i, out float rem, out float total, out bool active);
                UpdateSlotState(i, rem, total, active);
            }
            return;
        }

        // Slot 0: Q (Hóa Cáo - Spell 1)
        if (cachedHsinMovement != null)
        {
            if (cachedHsinMovement.isFoxForm)
            {
                UpdateSlotState(0, cachedHsinMovement.FoxFormTimeRemaining, cachedHsinMovement.foxDuration, isActiveState: true);
            }
            else
            {
                UpdateSlotState(0, cachedHsinMovement.FoxCooldownRemaining, cachedHsinMovement.foxCooldown, isActiveState: false);
            }
        }
        else
        {
            UpdateSlotState(0, 0f, 1f, isActiveState: false);
        }

        // Slot 1: E (Spell 2)
        if (cachedHsinCombat != null)
            UpdateSlotState(1, cachedHsinCombat.Spell2CooldownRemaining, cachedHsinCombat.Spell2Cooldown, isActiveState: cachedHsinCombat.IsCastingSpell2);
        else
            UpdateSlotState(1, 0f, 1f, isActiveState: false);

        // Slot 2: R (Spell 3)
        if (cachedHsinCombat != null)
            UpdateSlotState(2, cachedHsinCombat.Spell3CooldownRemaining, cachedHsinCombat.Spell3Cooldown, isActiveState: cachedHsinCombat.IsCastingSpell3);
        else
            UpdateSlotState(2, 0f, 1f, isActiveState: false);
    }

    private void UpdateSlotState(int index, float remaining, float totalDuration, bool isActiveState)
    {
        SkillSlotUI ui = slots[index];
        if (ui == null) return;

        bool onCooldown = !isActiveState && remaining > 0.01f;
        bool showActiveTimer = isActiveState && remaining > 0.01f;
        float safeTotal = Mathf.Max(0.05f, totalDuration);

        if (ui.cooldownOverlay != null)
        {
            if (onCooldown)
            {
                ui.cooldownOverlay.enabled = true;
                ui.cooldownOverlay.color = CooldownSweepColor;
                ui.cooldownOverlay.fillAmount = Mathf.Clamp01(remaining / safeTotal);
            }
            else if (showActiveTimer)
            {
                ui.cooldownOverlay.enabled = true;
                ui.cooldownOverlay.color = ActiveSweepColor;
                ui.cooldownOverlay.fillAmount = Mathf.Clamp01(remaining / safeTotal);
            }
            else
            {
                ui.cooldownOverlay.enabled = false;
                ui.cooldownOverlay.fillAmount = 0f;
            }
        }

        if (ui.cooldownNumberText != null)
        {
            if (onCooldown || showActiveTimer)
            {
                int tenths = remaining >= 10f
                    ? Mathf.CeilToInt(remaining) * 10
                    : Mathf.Max(1, Mathf.CeilToInt(remaining * 10f));

                if (ui.lastDisplayedTenths != tenths || !ui.cooldownNumberText.enabled || ui.lastWasActive != showActiveTimer)
                {
                    ui.lastDisplayedTenths = tenths;
                    ui.cooldownNumberText.text = remaining >= 10f
                        ? Mathf.CeilToInt(remaining).ToString()
                        : (tenths * 0.1f).ToString("F1");
                    ui.cooldownNumberText.color = showActiveTimer ? new Color(1f, 0.92f, 0.35f) : Color.white;
                }
                ui.cooldownNumberText.enabled = true;
            }
            else
            {
                if (ui.cooldownNumberText.enabled)
                {
                    ui.cooldownNumberText.enabled = false;
                    ui.cooldownNumberText.text = string.Empty;
                    ui.lastDisplayedTenths = int.MinValue;
                }
            }
        }

        if (ui.placeholderLabel != null)
        {
            bool hasIcon = ui.iconImage != null && ui.iconImage.sprite != null;
            ui.placeholderLabel.enabled = !hasIcon && !onCooldown && !showActiveTimer;
        }

        if (ui.ornateFrameImage != null && (ui.lastWasActive != isActiveState || ui.lastWasOnCooldown != onCooldown))
        {
            ui.ornateFrameImage.color = isActiveState
                ? ActiveFrameTint
                : onCooldown ? CooldownFrameTint : ReadyFrameTint;
        }
        if (ui.borderOutline != null && (ui.lastWasActive != isActiveState || ui.lastWasOnCooldown != onCooldown))
        {
            ui.borderOutline.effectColor = isActiveState
                ? ActiveFrameTint
                : onCooldown ? CooldownFrameTint : ReadyFrameTint;
        }

        ui.lastWasActive = isActiveState;
        ui.lastWasOnCooldown = onCooldown;
    }

    private void SyncChampionSkillIconsIfNeeded(PlayerEntity target)
    {
        string heroId = (target != null && !string.IsNullOrWhiteSpace(target.HeroId)) ? target.HeroId : "Hsin";
        if (string.Equals(lastLoadedIconsHeroId, heroId, System.StringComparison.OrdinalIgnoreCase))
            return;

        lastLoadedIconsHeroId = heroId;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] == null || slots[i].hasCustomIconOverride) continue;
            Sprite custom = (skillIcons != null && i < skillIcons.Length) ? skillIcons[i] : null;
            Sprite resolved = custom != null ? custom : GameUITheme.LoadChampionSkillIcon(heroId, i);
            ApplySlotSprite(i, resolved);
        }
    }

    private void ResolveLocalPlayer()
    {
        PlayerEntity target = overrideLocalPlayer;
        if (target == null)
        {
            if (cachedLocalPlayer != null && cachedLocalPlayer.gameObject.activeInHierarchy && cachedLocalPlayer.IsLocalPlayer)
            {
                target = cachedLocalPlayer;
            }
            else
            {
                IReadOnlyList<PlayerEntity> all = PlayerEntity.AllActiveEntities;
                for (int i = 0; i < all.Count; i++)
                {
                    PlayerEntity e = all[i];
                    if (e != null && e.IsLocalPlayer && e.gameObject.activeInHierarchy)
                    {
                        target = e;
                        break;
                    }
                }
            }
        }

        if (target != cachedLocalPlayer)
        {
            cachedLocalPlayer = target;
            cachedHsinMovement = target != null ? target.GetComponent<HsinMovement>() : null;
            cachedHsinCombat = target != null ? target.GetComponent<HsinCombat>() : null;
            cachedSkillHudProvider = target != null ? target.GetComponent<IChampionSkillHudProvider>() : null;
        }
        else if (target != null)
        {
            if (cachedHsinMovement == null) cachedHsinMovement = target.GetComponent<HsinMovement>();
            if (cachedHsinCombat == null) cachedHsinCombat = target.GetComponent<HsinCombat>();
            if (cachedSkillHudProvider == null) cachedSkillHudProvider = target.GetComponent<IChampionSkillHudProvider>();
        }

        SyncChampionSkillIconsIfNeeded(target);
    }

    private void ApplyHudScale(float scale)
    {
        float clamped = Mathf.Clamp(scale, 0.5f, 1.5f);
        if (containerRect == null) return;
        if (Mathf.Abs(lastAppliedHudScale - clamped) <= 0.001f) return;
        lastAppliedHudScale = clamped;
        containerRect.localScale = new Vector3(clamped, clamped, 1f);
    }

    private void EnsureBuilt()
    {
        if (skillCanvas != null) return;

        solidSquareSprite = CreateSolidWhiteSprite();

        var canvasGo = new GameObject("SkillCooldownCanvas");
        canvasGo.transform.SetParent(transform, false);
        skillCanvas = canvasGo.AddComponent<Canvas>();
        skillCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        skillCanvas.sortingOrder = SkillCanvasSortingOrder;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = ReferenceResolution;
        scaler.matchWidthOrHeight = 0.5f;

        Font font = GameUITheme.DisplayFont;

        float padX = 16f;
        float padY = 14f;
        float totalWidth = padX * 2f + slots.Length * slotSizePx + (slots.Length - 1) * slotSpacingPx;
        float totalHeight = padY * 2f + slotSizePx;

        // Khung chứa neo góc dưới bên phải viền vàng kim Obsidian (scale từ pivot (1, 0) bám sát mép phải-dưới)
        var barGo = GameUITheme.CreateSlicedPanel(canvasGo.transform, "SkillBarContainer", GameUITheme.PanelObsidianGold,
            Vector2.zero, new Vector2(totalWidth, totalHeight), new Color(1f, 1f, 1f, 0.94f), raycastTarget: false);
        containerRect = barGo.GetComponent<RectTransform>();
        containerRect.anchorMin = new Vector2(1f, 0f);
        containerRect.anchorMax = new Vector2(1f, 0f);
        containerRect.pivot = new Vector2(1f, 0f);
        containerRect.anchoredPosition = new Vector2(-bottomRightMarginPx.x, bottomRightMarginPx.y);
        containerRect.sizeDelta = new Vector2(totalWidth, totalHeight);

        for (int i = 0; i < slots.Length; i++)
        {
            float x = padX + i * (slotSizePx + slotSpacingPx) + slotSizePx * 0.5f - totalWidth * 0.5f;
            slots[i] = BuildSingleSlot(barGo.transform, i, x, font);
            Sprite assigned = (skillIcons != null && i < skillIcons.Length && skillIcons[i] != null)
                ? skillIcons[i]
                : GameUITheme.LoadChampionSkillIcon("Hsin", i);
            ApplySlotSprite(i, assigned);
        }

        ApplyHudScale(GameSettings.HudScale);
    }

    private SkillSlotUI BuildSingleSlot(Transform parent, int index, float xOffset, Font font)
    {
        var ui = new SkillSlotUI();

        var slotGo = new GameObject($"SkillSlot_{DefaultHotkeys[index]}", typeof(RectTransform), typeof(Image));
        slotGo.transform.SetParent(parent, false);
        var slotRt = slotGo.GetComponent<RectTransform>();
        slotRt.anchorMin = new Vector2(0.5f, 0.5f);
        slotRt.anchorMax = new Vector2(0.5f, 0.5f);
        slotRt.anchoredPosition = new Vector2(xOffset, 0f);
        slotRt.sizeDelta = new Vector2(slotSizePx, slotSizePx);

        var slotBg = slotGo.GetComponent<Image>();
        slotBg.color = new Color(0.05f, 0.08f, 0.13f, 0.96f);
        slotBg.raycastTarget = false;

        // Vùng icon bên trong ô kỹ năng
        float innerSize = slotSizePx - 10f;
        var innerGo = new GameObject("InnerIconFrame", typeof(RectTransform), typeof(Image));
        innerGo.transform.SetParent(slotGo.transform, false);
        var innerRt = innerGo.GetComponent<RectTransform>();
        innerRt.anchorMin = new Vector2(0.5f, 0.5f);
        innerRt.anchorMax = new Vector2(0.5f, 0.5f);
        innerRt.sizeDelta = new Vector2(innerSize, innerSize);
        var innerImg = innerGo.GetComponent<Image>();
        innerImg.color = new Color(0.08f, 0.11f, 0.17f, 0.92f);
        innerImg.raycastTarget = false;

        // Ảnh icon kỹ năng
        var iconGo = new GameObject("SkillIcon", typeof(RectTransform), typeof(Image));
        iconGo.transform.SetParent(innerGo.transform, false);
        var iconRt = iconGo.GetComponent<RectTransform>();
        iconRt.anchorMin = Vector2.zero;
        iconRt.anchorMax = Vector2.one;
        iconRt.offsetMin = Vector2.zero;
        iconRt.offsetMax = Vector2.zero;
        ui.iconImage = iconGo.GetComponent<Image>();
        ui.iconImage.preserveAspect = true;
        ui.iconImage.raycastTarget = false;
        ui.iconImage.enabled = false;

        // Nhãn gợi ý nhỏ trong khung trống khi chưa có icon
        var placeholderGo = new GameObject("PlaceholderLabel", typeof(RectTransform), typeof(Text));
        placeholderGo.transform.SetParent(innerGo.transform, false);
        var phRt = placeholderGo.GetComponent<RectTransform>();
        phRt.anchorMin = Vector2.zero;
        phRt.anchorMax = Vector2.one;
        phRt.offsetMin = Vector2.zero;
        phRt.offsetMax = Vector2.zero;
        ui.placeholderLabel = placeholderGo.GetComponent<Text>();
        ui.placeholderLabel.font = font;
        ui.placeholderLabel.fontSize = 14;
        ui.placeholderLabel.fontStyle = FontStyle.Bold;
        ui.placeholderLabel.color = new Color(0.75f, 0.84f, 0.94f, 0.72f);
        ui.placeholderLabel.alignment = TextAnchor.MiddleCenter;
        ui.placeholderLabel.text = DefaultPlaceholders[index];
        ui.placeholderLabel.raycastTarget = false;

        // Lớp nền tối hồi chiêu quay ngược (Radial360 Top, fillClockwise = true -> quét ngược chiều kim đồng hồ 1 -> 0)
        var cdGo = new GameObject("CooldownRadialOverlay", typeof(RectTransform), typeof(Image));
        cdGo.transform.SetParent(innerGo.transform, false);
        var cdRt = cdGo.GetComponent<RectTransform>();
        cdRt.anchorMin = Vector2.zero;
        cdRt.anchorMax = Vector2.one;
        cdRt.offsetMin = Vector2.zero;
        cdRt.offsetMax = Vector2.zero;
        ui.cooldownOverlay = cdGo.GetComponent<Image>();
        ui.cooldownOverlay.sprite = solidSquareSprite;
        ui.cooldownOverlay.type = Image.Type.Filled;
        ui.cooldownOverlay.fillMethod = Image.FillMethod.Radial360;
        ui.cooldownOverlay.fillOrigin = (int)Image.Origin360.Top;
        ui.cooldownOverlay.fillClockwise = true;
        ui.cooldownOverlay.fillAmount = 0f;
        ui.cooldownOverlay.color = CooldownSweepColor;
        ui.cooldownOverlay.raycastTarget = false;
        ui.cooldownOverlay.enabled = false;

        // Khung điêu khắc kim loại rỗng bao bên ngoài icon & radial overlay
        ui.ornateFrameImage = GameUITheme.CreateOrnament(slotGo.transform, "SkillOrnateFrame", GameUITheme.FrameSkillSlot,
            Vector2.zero, new Vector2(slotSizePx + 4f, slotSizePx + 4f), ReadyFrameTint, preserveAspect: false);

        // Số giây hồi chiêu ngay giữa khung
        var numGo = new GameObject("CooldownNumber", typeof(RectTransform), typeof(Text));
        numGo.transform.SetParent(slotGo.transform, false);
        var numRt = numGo.GetComponent<RectTransform>();
        numRt.anchorMin = Vector2.zero;
        numRt.anchorMax = Vector2.one;
        numRt.offsetMin = Vector2.zero;
        numRt.offsetMax = Vector2.zero;
        ui.cooldownNumberText = numGo.GetComponent<Text>();
        ui.cooldownNumberText.font = font;
        ui.cooldownNumberText.fontSize = 27;
        ui.cooldownNumberText.fontStyle = FontStyle.Bold;
        ui.cooldownNumberText.color = Color.white;
        ui.cooldownNumberText.alignment = TextAnchor.MiddleCenter;
        ui.cooldownNumberText.text = string.Empty;
        ui.cooldownNumberText.raycastTarget = false;
        ui.cooldownNumberText.enabled = false;
        var numOutline = numGo.AddComponent<Outline>();
        numOutline.effectColor = new Color(0f, 0f, 0f, 0.96f);
        numOutline.effectDistance = new Vector2(1.6f, -1.6f);

        // Huy hiệu phím tắt góc trên-trái mỗi khung (Q / E / R)
        var badgeGo = GameUITheme.CreateSlicedPanel(slotGo.transform, "HotkeyBadge", GameUITheme.PillBadge,
            Vector2.zero, new Vector2(26f, 22f), Color.white, raycastTarget: false);
        var badgeRt = badgeGo.GetComponent<RectTransform>();
        badgeRt.anchorMin = new Vector2(0f, 1f);
        badgeRt.anchorMax = new Vector2(0f, 1f);
        badgeRt.pivot = new Vector2(0f, 1f);
        badgeRt.anchoredPosition = new Vector2(-2f, 2f);
        float badgeWidth = DefaultHotkeys[index].Length > 1 ? 38f : 26f;
        badgeRt.sizeDelta = new Vector2(badgeWidth, 22f);

        var keyGo = new GameObject("KeyText", typeof(RectTransform), typeof(Text));
        keyGo.transform.SetParent(badgeGo.transform, false);
        var keyRt = keyGo.GetComponent<RectTransform>();
        keyRt.anchorMin = Vector2.zero;
        keyRt.anchorMax = Vector2.one;
        keyRt.offsetMin = Vector2.zero;
        keyRt.offsetMax = Vector2.zero;
        ui.hotkeyText = keyGo.GetComponent<Text>();
        ui.hotkeyText.font = font;
        ui.hotkeyText.fontSize = 13;
        ui.hotkeyText.fontStyle = FontStyle.Bold;
        ui.hotkeyText.color = GameUITheme.GoldHighlight;
        ui.hotkeyText.alignment = TextAnchor.MiddleCenter;
        ui.hotkeyText.text = DefaultHotkeys[index];
        ui.hotkeyText.raycastTarget = false;

        return ui;
    }

    private void ApplySlotSprite(int index, Sprite sprite)
    {
        SkillSlotUI ui = slots[index];
        if (ui == null || ui.iconImage == null) return;
        ui.iconImage.sprite = sprite;
        ui.iconImage.enabled = sprite != null;
        if (ui.placeholderLabel != null)
            ui.placeholderLabel.enabled = sprite == null && !ui.lastWasOnCooldown && !ui.lastWasActive;
    }

    private static Sprite CreateSolidWhiteSprite()
    {
        var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false)
        {
            name = "SkillCooldownSolidWhite",
            filterMode = FilterMode.Point
        };
        var pixels = new Color32[16];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = new Color32(255, 255, 255, 255);
        tex.SetPixels32(pixels);
        tex.Apply(false, false);
        return Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
    }

    private static void DestroySafe(Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }
}
