using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Hộp thoại Cài đặt hệ thống (Celestial Obsidian & Antique Gold) dùng chung cho Lobby và menu ESC trong trận.
/// Bố cục 2 cột rộng rãi, rõ ràng: Điều khiển & Aim Assist (trái) | Đồ họa & HUD (phải).
/// </summary>
public sealed class SettingsOverlayUI : MonoBehaviour
{
    private static readonly Color TrackOnColor  = new Color(0.16f, 0.76f, 0.48f, 1f);
    private static readonly Color TrackOffColor = new Color(0.24f, 0.29f, 0.38f, 1f);

    private Toggle cameraControlToggle;
    private Image trackImage;
    private RectTransform knobRect;
    private Text stateLabel;
    private Text descriptionLabel;

    private Text aimAssistDescriptionLabel;
    private readonly Button[] aimAssistOptionButtons = new Button[3];

    private Slider aimAssistStrengthSlider;
    private Text aimAssistStrengthValueLabel;
    private Text aimAssistStrengthDescriptionLabel;

    private Text graphicsQualityDescriptionLabel;
    private static readonly GraphicsQualityLevel[] GraphicsQualityDisplayOrder =
    {
        GraphicsQualityLevel.Smooth,
        GraphicsQualityLevel.Low,
        GraphicsQualityLevel.Medium,
        GraphicsQualityLevel.High
    };
    private readonly Button[] graphicsQualityOptionButtons = new Button[4];

    private Text resolutionDescriptionLabel;
    private readonly Button[] resolutionOptionButtons = new Button[3];

    private Slider hudScaleSlider;
    private Text hudScaleValueLabel;
    private Text hudScaleDescriptionLabel;

    public GameObject Root => gameObject;

    public static SettingsOverlayUI Create(Transform canvasParent, Font font, string closeButtonLabel, Action onClose)
    {
        Font bodyFont = GameUITheme.BodyFont;
        if (bodyFont == null) bodyFont = font;

        var overlayGo = new GameObject("SettingsOverlayPanel", typeof(RectTransform), typeof(Image), typeof(SettingsOverlayUI));
        overlayGo.transform.SetParent(canvasParent, false);
        var overlayRt = overlayGo.GetComponent<RectTransform>();
        overlayRt.anchorMin = Vector2.zero;
        overlayRt.anchorMax = Vector2.one;
        overlayRt.sizeDelta = Vector2.zero;
        overlayGo.GetComponent<Image>().color = GameUITheme.ObsidianScrim;
        overlayGo.AddComponent<UIPanelEntranceFx>();

        var ui = overlayGo.GetComponent<SettingsOverlayUI>();
        ui.BuildContent(bodyFont, closeButtonLabel, onClose);
        overlayGo.SetActive(false);
        return ui;
    }

    private void OnEnable()
    {
        GameSettings.LegacyCameraControlChanged -= HandleExternalSettingChanged;
        GameSettings.LegacyCameraControlChanged += HandleExternalSettingChanged;
        GameSettings.AimAssistTargetPriorityChanged -= HandleExternalAimAssistPriorityChanged;
        GameSettings.AimAssistTargetPriorityChanged += HandleExternalAimAssistPriorityChanged;
        GameSettings.AimAssistStrengthChanged -= HandleExternalAimAssistStrengthChanged;
        GameSettings.AimAssistStrengthChanged += HandleExternalAimAssistStrengthChanged;
        GameSettings.GraphicsQualityChanged -= HandleExternalGraphicsQualityChanged;
        GameSettings.GraphicsQualityChanged += HandleExternalGraphicsQualityChanged;
        GameSettings.ResolutionQualityChanged -= HandleExternalResolutionQualityChanged;
        GameSettings.ResolutionQualityChanged += HandleExternalResolutionQualityChanged;
        GameSettings.HudScaleChanged -= HandleExternalHudScaleChanged;
        GameSettings.HudScaleChanged += HandleExternalHudScaleChanged;
        SyncFromSettings();
    }

    private void OnDisable()
    {
        GameSettings.LegacyCameraControlChanged -= HandleExternalSettingChanged;
        GameSettings.AimAssistTargetPriorityChanged -= HandleExternalAimAssistPriorityChanged;
        GameSettings.AimAssistStrengthChanged -= HandleExternalAimAssistStrengthChanged;
        GameSettings.GraphicsQualityChanged -= HandleExternalGraphicsQualityChanged;
        GameSettings.ResolutionQualityChanged -= HandleExternalResolutionQualityChanged;
        GameSettings.HudScaleChanged -= HandleExternalHudScaleChanged;
    }

    private void OnDestroy()
    {
        GameSettings.LegacyCameraControlChanged -= HandleExternalSettingChanged;
        GameSettings.AimAssistTargetPriorityChanged -= HandleExternalAimAssistPriorityChanged;
        GameSettings.AimAssistStrengthChanged -= HandleExternalAimAssistStrengthChanged;
        GameSettings.GraphicsQualityChanged -= HandleExternalGraphicsQualityChanged;
        GameSettings.ResolutionQualityChanged -= HandleExternalResolutionQualityChanged;
        GameSettings.HudScaleChanged -= HandleExternalHudScaleChanged;
    }

    public void Show()
    {
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        SyncFromSettings();
    }

    public void Hide()
    {
        gameObject.SetActive(false);
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(null);
    }

    public void SyncFromSettings()
    {
        bool value = GameSettings.UseLegacyCameraControl;
        if (cameraControlToggle != null)
            cameraControlToggle.SetIsOnWithoutNotify(value);
        UpdateToggleVisuals(value);

        float strength = GameSettings.AimAssistStrength;
        if (aimAssistStrengthSlider != null)
            aimAssistStrengthSlider.SetValueWithoutNotify(strength);
        UpdateAimAssistStrengthVisuals(strength);
        UpdateAimAssistPriorityVisuals(GameSettings.AimAssistPriority);
        UpdateGraphicsQualityVisuals(GameSettings.GraphicsQuality);
        UpdateResolutionQualityVisuals(GameSettings.ResolutionQuality);

        float hudPct = GameSettings.HudScalePercent;
        if (hudScaleSlider != null)
            hudScaleSlider.SetValueWithoutNotify(hudPct);
        UpdateHudScaleVisuals(hudPct);
    }

    private void BuildContent(Font font, string closeButtonLabel, Action onClose)
    {
        // Khung Cài đặt 2 cột rộng rãi (1240 x 776) viền vàng kim Obsidian
        var card = GameUITheme.CreateSlicedPanel(transform, "SettingsCard", GameUITheme.PanelObsidianGold,
            Vector2.zero, new Vector2(1240f, 776f), Color.white);

        // Tiêu đề + biểu tượng bánh răng
        GameUITheme.CreateOrnament(card.transform, "SettingsIcon", GameUITheme.IconSettingsGear,
            new Vector2(-178f, 338f), new Vector2(30f, 30f), GameUITheme.GoldHighlight);
        GameUITheme.CreateStyledText(card.transform, "CÀI ĐẶT HỆ THỐNG", GameUITheme.DisplayFont, 32,
            GameUITheme.GoldHighlight, new Vector2(18f, 338f), new Vector2(460f, 44f), TextAnchor.MiddleCenter, FontStyle.Bold);
        GameUITheme.CreateGoldDivider(card.transform, new Vector2(0f, 302f), 1120f, 16f);

        // Nhãn 2 cột
        GameUITheme.CreateStyledText(card.transform, "ĐIỀU KHIỂN & AIM ASSIST", GameUITheme.DisplayFont, 18,
            GameUITheme.TeamBlueBright, new Vector2(-292f, 272f), new Vector2(548f, 26f), TextAnchor.MiddleLeft, FontStyle.Bold);
        GameUITheme.CreateStyledText(card.transform, "ĐỒ HỌA & GIAO DIỆN HUD", GameUITheme.DisplayFont, 18,
            GameUITheme.GoldPrimary, new Vector2(292f, 272f), new Vector2(548f, 26f), TextAnchor.MiddleLeft, FontStyle.Bold);

        const float leftX = -292f;
        const float rightX = 292f;
        const float colWidth = 548f;

        // ═══════════════ CỘT TRÁI: ĐIỀU KHIỂN & AIM ASSIST ═══════════════

        // 1. Điều khiển quay camera
        var camRow = GameUITheme.CreateSlicedPanel(card.transform, "CameraControlRow", GameUITheme.PanelSubcard,
            new Vector2(leftX, 194f), new Vector2(colWidth, 114f), Color.white);
        GameUITheme.CreateStyledText(camRow.transform, "Điều khiển quay camera", font, 20, GameUITheme.TextPrimary,
            new Vector2(-72f, 22f), new Vector2(360f, 30f), TextAnchor.MiddleLeft, FontStyle.Bold);
        descriptionLabel = GameUITheme.CreateStyledText(camRow.transform, "", font, 14, GameUITheme.TextSecondary,
            new Vector2(-72f, -18f), new Vector2(360f, 40f), TextAnchor.MiddleLeft);
        BuildToggleSwitch(camRow.transform, font);

        // 2. Thanh kéo Aim Assist (0 - 100)
        var strengthRow = GameUITheme.CreateSlicedPanel(card.transform, "AimAssistStrengthRow", GameUITheme.PanelSubcard,
            new Vector2(leftX, 46f), new Vector2(colWidth, 148f), Color.white);
        GameUITheme.CreateStyledText(strengthRow.transform, "Tốc độ ghim camera Aim Assist", font, 20, GameUITheme.TextPrimary,
            new Vector2(-56f, 44f), new Vector2(396f, 30f), TextAnchor.MiddleLeft, FontStyle.Bold);
        aimAssistStrengthValueLabel = GameUITheme.CreateStyledText(strengthRow.transform, "100", GameUITheme.DisplayFont, 22,
            GameUITheme.GoldHighlight, new Vector2(204f, 44f), new Vector2(100f, 30f), TextAnchor.MiddleRight, FontStyle.Bold);
        aimAssistStrengthDescriptionLabel = GameUITheme.CreateStyledText(strengthRow.transform, "", font, 14, GameUITheme.TextSecondary,
            new Vector2(0f, 8f), new Vector2(506f, 34f), TextAnchor.MiddleLeft);
        BuildAimAssistStrengthSlider(strengthRow.transform);

        // 3. Ưu tiên mục tiêu Aim Assist (3 lựa chọn)
        var aimRow = GameUITheme.CreateSlicedPanel(card.transform, "AimAssistPriorityRow", GameUITheme.PanelSubcard,
            new Vector2(leftX, -134f), new Vector2(colWidth, 178f), Color.white);
        GameUITheme.CreateStyledText(aimRow.transform, "Ưu tiên mục tiêu Aim Assist", font, 20, GameUITheme.TextPrimary,
            new Vector2(0f, 58f), new Vector2(506f, 30f), TextAnchor.MiddleLeft, FontStyle.Bold);
        aimAssistDescriptionLabel = GameUITheme.CreateStyledText(aimRow.transform, "", font, 14, GameUITheme.TextSecondary,
            new Vector2(0f, 22f), new Vector2(506f, 36f), TextAnchor.MiddleLeft);
        BuildAimAssistPriorityButtons(aimRow.transform, font);

        // ═══════════════ CỘT PHẢI: ĐỒ HỌA & GIAO DIỆN HUD ═══════════════

        // 4. Chất lượng đồ họa (4 lựa chọn)
        var qualityRow = GameUITheme.CreateSlicedPanel(card.transform, "GraphicsQualityRow", GameUITheme.PanelSubcard,
            new Vector2(rightX, 174f), new Vector2(colWidth, 154f), Color.white);
        GameUITheme.CreateStyledText(qualityRow.transform, "Chất lượng đồ họa (FPS đông người)", font, 20, GameUITheme.TextPrimary,
            new Vector2(0f, 48f), new Vector2(506f, 30f), TextAnchor.MiddleLeft, FontStyle.Bold);
        graphicsQualityDescriptionLabel = GameUITheme.CreateStyledText(qualityRow.transform, "", font, 13, GameUITheme.TextSecondary,
            new Vector2(0f, 12f), new Vector2(506f, 38f), TextAnchor.MiddleLeft);
        BuildGraphicsQualityButtons(qualityRow.transform, font);

        // 5. Độ phân giải (3 lựa chọn)
        var resolutionRow = GameUITheme.CreateSlicedPanel(card.transform, "ResolutionQualityRow", GameUITheme.PanelSubcard,
            new Vector2(rightX, 4f), new Vector2(colWidth, 154f), Color.white);
        GameUITheme.CreateStyledText(resolutionRow.transform, "Độ phân giải Render 3D", font, 20, GameUITheme.TextPrimary,
            new Vector2(0f, 48f), new Vector2(506f, 30f), TextAnchor.MiddleLeft, FontStyle.Bold);
        resolutionDescriptionLabel = GameUITheme.CreateStyledText(resolutionRow.transform, "", font, 13, GameUITheme.TextSecondary,
            new Vector2(0f, 12f), new Vector2(506f, 38f), TextAnchor.MiddleLeft);
        BuildResolutionQualityButtons(resolutionRow.transform, font);

        // 6. Kích thước HUD (50% - 150%)
        var hudRow = GameUITheme.CreateSlicedPanel(card.transform, "HudScaleRow", GameUITheme.PanelSubcard,
            new Vector2(rightX, -152f), new Vector2(colWidth, 142f), Color.white);
        GameUITheme.CreateStyledText(hudRow.transform, "Kích thước HUD trong trận", font, 20, GameUITheme.TextPrimary,
            new Vector2(-56f, 42f), new Vector2(396f, 30f), TextAnchor.MiddleLeft, FontStyle.Bold);
        hudScaleValueLabel = GameUITheme.CreateStyledText(hudRow.transform, "100%", GameUITheme.DisplayFont, 22,
            GameUITheme.GoldHighlight, new Vector2(204f, 42f), new Vector2(100f, 30f), TextAnchor.MiddleRight, FontStyle.Bold);
        hudScaleDescriptionLabel = GameUITheme.CreateStyledText(hudRow.transform, "", font, 13, GameUITheme.TextSecondary,
            new Vector2(0f, 8f), new Vector2(506f, 32f), TextAnchor.MiddleLeft);
        BuildHudScaleSlider(hudRow.transform);

        // Footer Divider & Close Button
        GameUITheme.CreateGoldDivider(card.transform, new Vector2(0f, -264f), 1120f, 14f);

        var closeBtn = GameUITheme.CreateStyledButton(card.transform, "BtnCloseSettings", closeButtonLabel,
            GameUITheme.ButtonStyle.GoldPrimary, new Vector2(0f, -322f), new Vector2(320f, 58f), 22);
        closeBtn.onClick.AddListener(() => onClose?.Invoke());
    }

    private Slider CreateStyledSlider(Transform parent, string name, Vector2 pos, float width, float minVal, float maxVal, Color fillColor)
    {
        var sliderGo = new GameObject(name, typeof(RectTransform), typeof(Slider));
        sliderGo.transform.SetParent(parent, false);
        var sliderRt = sliderGo.GetComponent<RectTransform>();
        sliderRt.anchoredPosition = pos;
        sliderRt.sizeDelta = new Vector2(width, 32f);

        var bgGo = new GameObject("Background", typeof(RectTransform), typeof(Image));
        bgGo.transform.SetParent(sliderGo.transform, false);
        var bgRt = bgGo.GetComponent<RectTransform>();
        bgRt.anchorMin = new Vector2(0f, 0.25f);
        bgRt.anchorMax = new Vector2(1f, 0.75f);
        bgRt.sizeDelta = Vector2.zero;
        GameUITheme.ApplySlicedSprite(bgGo.GetComponent<Image>(), GameUITheme.BarTrack, new Color(0.12f, 0.16f, 0.24f, 1f));

        var fillAreaGo = new GameObject("Fill Area", typeof(RectTransform));
        fillAreaGo.transform.SetParent(sliderGo.transform, false);
        var fillAreaRt = fillAreaGo.GetComponent<RectTransform>();
        fillAreaRt.anchorMin = new Vector2(0f, 0.28f);
        fillAreaRt.anchorMax = new Vector2(1f, 0.72f);
        fillAreaRt.offsetMin = new Vector2(6f, 0f);
        fillAreaRt.offsetMax = new Vector2(-6f, 0f);

        var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fillGo.transform.SetParent(fillAreaGo.transform, false);
        var fillRt = fillGo.GetComponent<RectTransform>();
        fillRt.anchorMin = new Vector2(0f, 0f);
        fillRt.anchorMax = new Vector2(0f, 1f);
        fillRt.sizeDelta = Vector2.zero;
        var fillImg = fillGo.GetComponent<Image>();
        GameUITheme.ApplySlicedSprite(fillImg, GameUITheme.BarFillGloss, fillColor);
        fillImg.color = fillColor;

        var handleAreaGo = new GameObject("Handle Slide Area", typeof(RectTransform));
        handleAreaGo.transform.SetParent(sliderGo.transform, false);
        var handleAreaRt = handleAreaGo.GetComponent<RectTransform>();
        handleAreaRt.anchorMin = Vector2.zero;
        handleAreaRt.anchorMax = Vector2.one;
        handleAreaRt.offsetMin = new Vector2(14f, 0f);
        handleAreaRt.offsetMax = new Vector2(-14f, 0f);

        var handleGo = new GameObject("Handle", typeof(RectTransform), typeof(Image));
        handleGo.transform.SetParent(handleAreaGo.transform, false);
        var handleRt = handleGo.GetComponent<RectTransform>();
        handleRt.anchorMin = new Vector2(0f, 0.5f);
        handleRt.anchorMax = new Vector2(0f, 0.5f);
        handleRt.sizeDelta = new Vector2(28f, 28f);
        var handleImg = handleGo.GetComponent<Image>();
        Sprite diamondSp = GameUITheme.LoadSprite(GameUITheme.SliderHandleDiamond);
        if (diamondSp != null)
        {
            handleImg.sprite = diamondSp;
            handleImg.preserveAspect = true;
            handleImg.color = Color.white;
        }
        else
        {
            handleImg.color = GameUITheme.GoldHighlight;
        }

        var slider = sliderGo.GetComponent<Slider>();
        slider.navigation = new Navigation { mode = Navigation.Mode.None };
        slider.direction = Slider.Direction.LeftToRight;
        slider.fillRect = fillRt;
        slider.handleRect = handleRt;
        slider.targetGraphic = handleImg;
        slider.minValue = minVal;
        slider.maxValue = maxVal;
        slider.wholeNumbers = true;
        return slider;
    }

    private void BuildHudScaleSlider(Transform rowParent)
    {
        hudScaleSlider = CreateStyledSlider(rowParent, "Slider_HudScale", new Vector2(0f, -38f), 506f, 50f, 150f, GameUITheme.GoldPrimary);
        float currentPct = GameSettings.HudScalePercent;
        hudScaleSlider.SetValueWithoutNotify(currentPct);
        hudScaleSlider.onValueChanged.AddListener(OnHudScaleSliderChanged);
        UpdateHudScaleVisuals(currentPct);
    }

    private void OnHudScaleSliderChanged(float value)
    {
        GameSettings.HudScalePercent = value;
        UpdateHudScaleVisuals(GameSettings.HudScalePercent);
    }

    private void HandleExternalHudScaleChanged(float scale)
    {
        float pct = Mathf.Round(scale * 100f);
        if (hudScaleSlider != null)
            hudScaleSlider.SetValueWithoutNotify(pct);
        UpdateHudScaleVisuals(pct);
    }

    private void UpdateHudScaleVisuals(float percent)
    {
        int intPct = Mathf.RoundToInt(Mathf.Clamp(percent, 50f, 150f));
        if (hudScaleValueLabel != null)
            hudScaleValueLabel.text = $"{intPct}%";
        if (hudScaleDescriptionLabel != null)
            hudScaleDescriptionLabel.text = $"Thu phóng Minimap, Thanh điểm, Thanh máu, K/D/A & Thể lực ({intPct}% — Mặc định 100%).";
    }

    private void BuildAimAssistStrengthSlider(Transform rowParent)
    {
        aimAssistStrengthSlider = CreateStyledSlider(rowParent, "Slider_AimAssistStrength", new Vector2(0f, -40f), 506f, 0f, 100f, GameUITheme.TeamBlueBright);
        float currentStrength = GameSettings.AimAssistStrength;
        aimAssistStrengthSlider.SetValueWithoutNotify(currentStrength);
        aimAssistStrengthSlider.onValueChanged.AddListener(OnAimAssistStrengthSliderChanged);
        UpdateAimAssistStrengthVisuals(currentStrength);
    }

    private void OnAimAssistStrengthSliderChanged(float value)
    {
        GameSettings.AimAssistStrength = value;
        UpdateAimAssistStrengthVisuals(GameSettings.AimAssistStrength);
    }

    private void HandleExternalAimAssistStrengthChanged(float value)
    {
        if (aimAssistStrengthSlider != null)
            aimAssistStrengthSlider.SetValueWithoutNotify(value);
        UpdateAimAssistStrengthVisuals(value);
    }

    private void UpdateAimAssistStrengthVisuals(float value)
    {
        int intValue = Mathf.RoundToInt(Mathf.Clamp(value, 0f, 100f));
        if (aimAssistStrengthValueLabel != null)
        {
            aimAssistStrengthValueLabel.text = $"{intValue}";
            aimAssistStrengthValueLabel.color = intValue == 0 ? GameUITheme.TextMuted : GameUITheme.TeamBlueBright;
        }

        if (aimAssistStrengthDescriptionLabel != null)
        {
            if (intValue == 0)
                aimAssistStrengthDescriptionLabel.text = "0: Chỉ đánh dấu mục tiêu, không tự xoay camera.";
            else if (intValue == 100)
                aimAssistStrengthDescriptionLabel.text = "100: Ghim camera vào mục tiêu nhanh tối đa (Mặc định).";
            else
                aimAssistStrengthDescriptionLabel.text = $"{intValue}: Ghim camera ở tốc độ {intValue}% (thấp hơn -> xoay chậm hơn).";
        }
    }

    private void BuildToggleSwitch(Transform rowParent, Font font)
    {
        var toggleGo = new GameObject("Toggle_CameraControl", typeof(RectTransform), typeof(Image), typeof(Toggle));
        toggleGo.transform.SetParent(rowParent, false);
        var toggleRt = toggleGo.GetComponent<RectTransform>();
        toggleRt.anchoredPosition = new Vector2(188f, 0f);
        toggleRt.sizeDelta = new Vector2(130f, 46f);

        trackImage = toggleGo.GetComponent<Image>();
        GameUITheme.ApplySlicedSprite(trackImage, GameUITheme.ToggleTrack, TrackOnColor);
        trackImage.color = TrackOnColor;

        var knobGo = new GameObject("Knob", typeof(RectTransform), typeof(Image));
        knobGo.transform.SetParent(toggleGo.transform, false);
        knobRect = knobGo.GetComponent<RectTransform>();
        knobRect.anchoredPosition = new Vector2(40f, 0f);
        knobRect.sizeDelta = new Vector2(38f, 38f);
        var knobImg = knobGo.GetComponent<Image>();
        Sprite knobSp = GameUITheme.LoadSprite(GameUITheme.ToggleKnob);
        if (knobSp != null)
        {
            knobImg.sprite = knobSp;
            knobImg.preserveAspect = true;
        }
        knobImg.color = Color.white;
        knobImg.raycastTarget = false;

        stateLabel = GameUITheme.CreateStyledText(toggleGo.transform, "BẬT", GameUITheme.DisplayFont, 16, Color.white,
            new Vector2(-18f, 0f), new Vector2(74f, 36f), TextAnchor.MiddleCenter, FontStyle.Bold);

        cameraControlToggle = toggleGo.GetComponent<Toggle>();
        cameraControlToggle.navigation = new Navigation { mode = Navigation.Mode.None };
        cameraControlToggle.targetGraphic = trackImage;
        cameraControlToggle.graphic = null;
        cameraControlToggle.SetIsOnWithoutNotify(GameSettings.UseLegacyCameraControl);
        cameraControlToggle.onValueChanged.AddListener(OnToggleValueChanged);

        UpdateToggleVisuals(GameSettings.UseLegacyCameraControl);
    }

    private void BuildAimAssistPriorityButtons(Transform rowParent, Font font)
    {
        string[] labels =
        {
            "Gần nhất",
            "Máu thấp nhất",
            "% Máu thấp nhất"
        };
        float[] xPositions = { -172f, 0f, 172f };

        for (int i = 0; i < 3; i++)
        {
            AimAssistTargetPriority priority = (AimAssistTargetPriority)i;
            var btn = GameUITheme.CreateStyledButton(rowParent, $"BtnAimPriority_{priority}", labels[i],
                GameUITheme.ButtonStyle.SlateSecondary, new Vector2(xPositions[i], -42f), new Vector2(162f, 48f), 15);
            btn.onClick.AddListener(() => OnAimAssistPriorityClicked(priority));
            aimAssistOptionButtons[i] = btn;
        }

        UpdateAimAssistPriorityVisuals(GameSettings.AimAssistPriority);
    }

    private void OnAimAssistPriorityClicked(AimAssistTargetPriority priority)
    {
        GameSettings.AimAssistPriority = priority;
        UpdateAimAssistPriorityVisuals(priority);
    }

    private void HandleExternalAimAssistPriorityChanged(AimAssistTargetPriority priority)
    {
        UpdateAimAssistPriorityVisuals(priority);
    }

    private void UpdateAimAssistPriorityVisuals(AimAssistTargetPriority activePriority)
    {
        int activeIndex = (int)activePriority;
        for (int i = 0; i < aimAssistOptionButtons.Length; i++)
        {
            bool isSelected = i == activeIndex;
            GameUITheme.SetButtonStyle(aimAssistOptionButtons[i],
                isSelected ? GameUITheme.ButtonStyle.AzureAction : GameUITheme.ButtonStyle.SlateSecondary);
        }

        if (aimAssistDescriptionLabel != null)
        {
            switch (activePriority)
            {
                case AimAssistTargetPriority.LowestHealth:
                    aimAssistDescriptionLabel.text = "Đang chọn: Ưu tiên mục tiêu có lượng máu (HP) thấp nhất.";
                    break;
                case AimAssistTargetPriority.LowestHealthPercent:
                    aimAssistDescriptionLabel.text = "Đang chọn: Ưu tiên mục tiêu có phần trăm máu (% HP) thấp nhất.";
                    break;
                default:
                    aimAssistDescriptionLabel.text = "Đang chọn: Ưu tiên mục tiêu đứng gần người chơi nhất.";
                    break;
            }
        }
    }

    private void BuildGraphicsQualityButtons(Transform rowParent, Font font)
    {
        string[] labels = { "Mượt", "Thấp", "Trung bình", "Cao" };
        float[] xPositions = { -192f, -64f, 64f, 192f };

        for (int i = 0; i < GraphicsQualityDisplayOrder.Length; i++)
        {
            GraphicsQualityLevel level = GraphicsQualityDisplayOrder[i];
            var btn = GameUITheme.CreateStyledButton(rowParent, $"BtnGraphicsQuality_{level}", labels[i],
                GameUITheme.ButtonStyle.SlateSecondary, new Vector2(xPositions[i], -38f), new Vector2(120f, 44f), 15);
            btn.onClick.AddListener(() => OnGraphicsQualityClicked(level));
            graphicsQualityOptionButtons[i] = btn;
        }

        UpdateGraphicsQualityVisuals(GameSettings.GraphicsQuality);
    }

    private void OnGraphicsQualityClicked(GraphicsQualityLevel level)
    {
        GameSettings.GraphicsQuality = level;
        UpdateGraphicsQualityVisuals(level);
    }

    private void HandleExternalGraphicsQualityChanged(GraphicsQualityLevel level)
    {
        UpdateGraphicsQualityVisuals(level);
    }

    private void UpdateGraphicsQualityVisuals(GraphicsQualityLevel activeLevel)
    {
        for (int i = 0; i < GraphicsQualityDisplayOrder.Length; i++)
        {
            bool isSelected = GraphicsQualityDisplayOrder[i] == activeLevel;
            GameUITheme.SetButtonStyle(graphicsQualityOptionButtons[i],
                isSelected ? GameUITheme.ButtonStyle.GoldPrimary : GameUITheme.ButtonStyle.SlateSecondary);
        }

        if (graphicsQualityDescriptionLabel != null)
        {
            switch (activeLevel)
            {
                case GraphicsQualityLevel.Smooth:
                    graphicsQualityDescriptionLabel.text = "Mượt: Tắt bóng đổ, mây & Magica Cloth (FPS cao nhất).";
                    break;
                case GraphicsQualityLevel.Low:
                    graphicsQualityDescriptionLabel.text = "Thấp: 1 tầng bóng 512px, mây nhẹ, giữ 3 BoneCloth gần nhất.";
                    break;
                case GraphicsQualityLevel.High:
                    graphicsQualityDescriptionLabel.text = "Cao: 3 tầng bóng 1024px, SSGI, mây đẹp & tối đa 3 MeshCloth bot.";
                    break;
                default:
                    graphicsQualityDescriptionLabel.text = "Trung bình: 2 tầng bóng 1024px, giữ SSAO & tối đa 5 BoneCloth.";
                    break;
            }
        }
    }

    private void BuildResolutionQualityButtons(Transform rowParent, Font font)
    {
        string[] labels = { "Thấp (65%)", "Trung (82%)", "Cao (100%)" };
        float[] xPositions = { -172f, 0f, 172f };

        for (int i = 0; i < 3; i++)
        {
            ResolutionQualityLevel level = (ResolutionQualityLevel)i;
            var btn = GameUITheme.CreateStyledButton(rowParent, $"BtnResolutionQuality_{level}", labels[i],
                GameUITheme.ButtonStyle.SlateSecondary, new Vector2(xPositions[i], -38f), new Vector2(162f, 44f), 15);
            btn.onClick.AddListener(() => OnResolutionQualityClicked(level));
            resolutionOptionButtons[i] = btn;
        }

        UpdateResolutionQualityVisuals(GameSettings.ResolutionQuality);
    }

    private void OnResolutionQualityClicked(ResolutionQualityLevel level)
    {
        GameSettings.ResolutionQuality = level;
        UpdateResolutionQualityVisuals(level);
    }

    private void HandleExternalResolutionQualityChanged(ResolutionQualityLevel level)
    {
        UpdateResolutionQualityVisuals(level);
    }

    private void UpdateResolutionQualityVisuals(ResolutionQualityLevel activeLevel)
    {
        int activeIndex = (int)activeLevel;
        for (int i = 0; i < resolutionOptionButtons.Length; i++)
        {
            bool isSelected = i == activeIndex;
            GameUITheme.SetButtonStyle(resolutionOptionButtons[i],
                isSelected ? GameUITheme.ButtonStyle.GoldPrimary : GameUITheme.ButtonStyle.SlateSecondary);
        }

        if (resolutionDescriptionLabel != null)
        {
            switch (activeLevel)
            {
                case ResolutionQualityLevel.Low:
                    resolutionDescriptionLabel.text = "Thấp (65%): Giảm ~58% điểm ảnh 3D (~720p), tăng FPS mạnh, giữ HUD sắc nét 100%.";
                    break;
                case ResolutionQualityLevel.High:
                    resolutionDescriptionLabel.text = "Cao (100%): Render 3D đúng độ phân giải gốc, độ nét tối đa.";
                    break;
                default:
                    resolutionDescriptionLabel.text = "Trung (82%): Cân bằng độ nét (~900p) và FPS, giữ chữ/HUD sắc nét 100%.";
                    break;
            }
        }
    }

    private void OnToggleValueChanged(bool isOn)
    {
        GameSettings.UseLegacyCameraControl = isOn;
        UpdateToggleVisuals(isOn);
    }

    private void HandleExternalSettingChanged(bool isOn)
    {
        if (cameraControlToggle != null)
            cameraControlToggle.SetIsOnWithoutNotify(isOn);
        UpdateToggleVisuals(isOn);
    }

    private void UpdateToggleVisuals(bool isOn)
    {
        if (trackImage != null)
            trackImage.color = isOn ? TrackOnColor : TrackOffColor;

        if (knobRect != null)
            knobRect.anchoredPosition = new Vector2(isOn ? 40f : -40f, 0f);

        if (stateLabel != null)
        {
            stateLabel.text = isOn ? "BẬT" : "TẮT";
            stateLabel.rectTransform.anchoredPosition = new Vector2(isOn ? -18f : 18f, 0f);
            stateLabel.color = isOn ? Color.white : new Color(0.86f, 0.90f, 0.95f);
        }

        if (descriptionLabel != null)
        {
            descriptionLabel.text = isOn
                ? "Bật: Di chuột lên -> camera nhìn xuống (Mặc định)"
                : "Tắt: Di chuột lên -> camera quay lên";
        }
    }
}
