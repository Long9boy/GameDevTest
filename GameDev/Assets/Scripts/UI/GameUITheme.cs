using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Hệ thống giao diện thống nhất ("Celestial Obsidian & Antique Gold") dùng chung cho toàn bộ game:
/// - Nạp ảnh UI tạo bởi Nano Banana & bộ 9-slice sprite từ Assets/Resources/UI/
/// - Font tiếng Việt sắc nét (Raleway Display + Roboto Body) đóng gói sẵn trong Resources
/// - Bộ helper dựng panel, nút bấm, thanh máu/tiến độ, input field, huy hiệu và hiệu ứng tương tác mượt
/// </summary>
public static class GameUITheme
{
    public enum ButtonStyle
    {
        GoldPrimary,
        AzureAction,
        EmeraldConfirm,
        CrimsonDanger,
        SlateSecondary
    }

    // ── Bảng màu thương hiệu Celestial Obsidian & Antique Gold ──
    public static readonly Color GoldHighlight = new Color(1.00f, 0.91f, 0.62f, 1f);
    public static readonly Color GoldPrimary   = new Color(0.91f, 0.77f, 0.42f, 1f);
    public static readonly Color GoldMuted     = new Color(0.76f, 0.62f, 0.34f, 1f);
    public static readonly Color GoldDark      = new Color(0.48f, 0.35f, 0.14f, 1f);

    public static readonly Color ObsidianDeep    = new Color(0.03f, 0.05f, 0.09f, 0.96f);
    public static readonly Color ObsidianCard    = new Color(0.06f, 0.09f, 0.15f, 0.94f);
    public static readonly Color ObsidianSubcard = new Color(0.09f, 0.13f, 0.21f, 0.90f);
    public static readonly Color ObsidianScrim   = new Color(0.02f, 0.03f, 0.06f, 0.84f);

    public static readonly Color TeamBlueBright  = new Color(0.32f, 0.80f, 1.00f, 1f);
    public static readonly Color TeamBlueMid     = new Color(0.16f, 0.56f, 0.96f, 1f);
    public static readonly Color TeamBlueSoftBg  = new Color(0.07f, 0.16f, 0.30f, 0.88f);

    public static readonly Color TeamRedBright   = new Color(1.00f, 0.40f, 0.42f, 1f);
    public static readonly Color TeamRedMid      = new Color(0.88f, 0.22f, 0.28f, 1f);
    public static readonly Color TeamRedSoftBg   = new Color(0.28f, 0.08f, 0.12f, 0.88f);

    public static readonly Color EmeraldReady    = new Color(0.24f, 0.92f, 0.58f, 1f);
    public static readonly Color AmberWarning    = new Color(1.00f, 0.80f, 0.26f, 1f);
    public static readonly Color CrimsonAlert    = new Color(1.00f, 0.36f, 0.36f, 1f);

    public static readonly Color TextPrimary     = new Color(0.96f, 0.97f, 0.99f, 1f);
    public static readonly Color TextSecondary   = new Color(0.76f, 0.84f, 0.94f, 1f);
    public static readonly Color TextMuted       = new Color(0.55f, 0.63f, 0.74f, 1f);
    public static readonly Color ShadowColor     = new Color(0.00f, 0.00f, 0.00f, 0.85f);

    // ── Đường dẫn tài nguyên trong Assets/Resources/UI/ ──
    public const string BgAuthLobby          = "UI/Backgrounds/bg_auth_lobby";
    public const string BgRoomVs             = "UI/Backgrounds/bg_room_vs";
    public const string BgLoadingBattlefield = "UI/Backgrounds/bg_loading_battlefield";
    public const string CardLockedMystery    = "UI/Backgrounds/card_locked_mystery";

    public const string CrestVsEmblem        = "UI/Crests/crest_vs_emblem";
    public const string CrestVictoryEmblem   = "UI/Crests/crest_victory_emblem";

    public const string FrameMinimapOrnate   = "UI/Frames/frame_minimap_ornate";
    public const string FrameHeroPortrait    = "UI/Frames/frame_hero_portrait";
    public const string FrameSkillSlot       = "UI/Frames/frame_skill_slot";
    public const string HeaderScoreboard     = "UI/Frames/header_scoreboard_frame";

    public const string PanelObsidianGold    = "UI/Sprites/panel_obsidian_gold";
    public const string PanelSubcard         = "UI/Sprites/panel_subcard";
    public const string PanelTeamBlue        = "UI/Sprites/panel_team_blue";
    public const string PanelTeamRed         = "UI/Sprites/panel_team_red";
    public const string BtnGoldPrimary       = "UI/Sprites/btn_gold_primary";
    public const string BtnAzureAction       = "UI/Sprites/btn_azure_action";
    public const string BtnEmeraldConfirm    = "UI/Sprites/btn_emerald_confirm";
    public const string BtnCrimsonDanger     = "UI/Sprites/btn_crimson_danger";
    public const string BtnSlateSecondary    = "UI/Sprites/btn_slate_secondary";
    public const string InputRecessed        = "UI/Sprites/input_recessed";
    public const string BarTrack             = "UI/Sprites/bar_track";
    public const string BarFillGloss         = "UI/Sprites/bar_fill_gloss";
    public const string PillBadge            = "UI/Sprites/pill_badge";
    public const string ToggleTrack          = "UI/Sprites/toggle_track";
    public const string ToggleKnob           = "UI/Sprites/toggle_knob";
    public const string SliderHandleDiamond  = "UI/Sprites/slider_handle_diamond";
    public const string DividerGold          = "UI/Sprites/divider_gold";

    public const string IconBannerPip        = "UI/Icons/icon_banner_pip";
    public const string IconSettingsGear     = "UI/Icons/icon_settings_gear";
    public const string IconCrown            = "UI/Icons/icon_crown";

    private static Font cachedDisplayFont;
    private static Font cachedBodyFont;
    private static readonly Dictionary<string, Sprite> SpriteCache = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Texture2D> TextureCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        cachedDisplayFont = null;
        cachedBodyFont = null;
        SpriteCache.Clear();
        TextureCache.Clear();
    }

    public static Font DisplayFont
    {
        get
        {
            if (cachedDisplayFont == null)
            {
                cachedDisplayFont = Resources.Load<Font>("UI/Fonts/Raleway-Medium");
                if (cachedDisplayFont == null)
                    cachedDisplayFont = BodyFont;
            }
            return cachedDisplayFont;
        }
    }

    public static Font BodyFont
    {
        get
        {
            if (cachedBodyFont == null)
            {
                cachedBodyFont = Resources.Load<Font>("UI/Fonts/Roboto-Medium");
                if (cachedBodyFont == null)
                    cachedBodyFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (cachedBodyFont == null)
                    cachedBodyFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
            }
            return cachedBodyFont;
        }
    }

    public static void Prewarm()
    {
        _ = DisplayFont;
        _ = BodyFont;
        LoadSprite(HeaderScoreboard);
        LoadSprite(FrameMinimapOrnate);
        LoadSprite(FrameHeroPortrait);
        LoadSprite(FrameSkillSlot);
        LoadSprite(PanelObsidianGold);
        LoadSprite(PanelSubcard);
        LoadSprite(BarTrack);
        LoadSprite(BarFillGloss);
        LoadSprite(PillBadge);
        LoadSprite(CrestVictoryEmblem);
        LoadSprite(IconBannerPip);
        LoadSprite(IconSettingsGear);
        LoadSprite(IconCrown);
    }

    public static Texture2D LoadTexture(string resourcePath)
    {
        if (string.IsNullOrEmpty(resourcePath))
            return null;

        if (TextureCache.TryGetValue(resourcePath, out Texture2D cached) && cached != null)
            return cached;

        Texture2D tex = Resources.Load<Texture2D>(resourcePath);
        if (tex != null)
            TextureCache[resourcePath] = tex;
        return tex;
    }

    public static Sprite LoadSprite(string resourcePath)
    {
        if (string.IsNullOrEmpty(resourcePath))
            return null;

        if (SpriteCache.TryGetValue(resourcePath, out Sprite cached) && cached != null)
            return cached;

        Sprite sprite = Resources.Load<Sprite>(resourcePath);
        if (sprite == null)
        {
            Texture2D tex = LoadTexture(resourcePath);
            if (tex != null)
            {
                Vector4 border = GetExpectedNineSliceBorder(resourcePath);
                sprite = Sprite.Create(
                    tex,
                    new Rect(0f, 0f, tex.width, tex.height),
                    new Vector2(0.5f, 0.5f),
                    100f,
                    0u,
                    SpriteMeshType.FullRect,
                    border);
                sprite.name = tex.name + "_RuntimeSprite";
                sprite.hideFlags = HideFlags.HideAndDontSave;
            }
        }

        if (sprite != null)
            SpriteCache[resourcePath] = sprite;
        return sprite;
    }

    public static Sprite LoadChampionSkillIcon(string heroId, int slotIndex)
    {
        if (slotIndex < 0 || slotIndex > 2)
            return null;

        string normalizedHero = string.IsNullOrWhiteSpace(heroId) ? "hsin" : heroId.Trim().ToLowerInvariant();
        string suffix = slotIndex == 0 ? "q" : (slotIndex == 1 ? "e" : "r");
        return LoadSprite($"UI/Skills/skill_{normalizedHero}_{suffix}");
    }

    public static string GetButtonSpritePath(ButtonStyle style)
    {
        switch (style)
        {
            case ButtonStyle.GoldPrimary:    return BtnGoldPrimary;
            case ButtonStyle.AzureAction:    return BtnAzureAction;
            case ButtonStyle.EmeraldConfirm: return BtnEmeraldConfirm;
            case ButtonStyle.CrimsonDanger:  return BtnCrimsonDanger;
            default:                         return BtnSlateSecondary;
        }
    }

    private static Vector4 GetExpectedNineSliceBorder(string resourcePath)
    {
        if (string.IsNullOrEmpty(resourcePath)) return Vector4.zero;
        int slash = resourcePath.LastIndexOf('/');
        string file = (slash >= 0 ? resourcePath.Substring(slash + 1) : resourcePath).ToLowerInvariant();
        switch (file)
        {
            case "panel_obsidian_gold": return new Vector4(48f, 48f, 48f, 48f);
            case "panel_subcard":       return new Vector4(32f, 32f, 32f, 32f);
            case "panel_team_blue":
            case "panel_team_red":      return new Vector4(44f, 44f, 44f, 44f);
            case "btn_gold_primary":
            case "btn_azure_action":
            case "btn_emerald_confirm":
            case "btn_crimson_danger":
            case "btn_slate_secondary": return new Vector4(32f, 20f, 32f, 20f);
            case "input_recessed":      return new Vector4(24f, 16f, 24f, 16f);
            case "bar_track":           return new Vector4(16f, 10f, 16f, 10f);
            case "bar_fill_gloss":      return new Vector4(12f, 8f, 12f, 8f);
            case "pill_badge":          return new Vector4(28f, 16f, 28f, 16f);
            case "toggle_track":        return new Vector4(28f, 28f, 28f, 28f);
            default:                    return Vector4.zero;
        }
    }

    public static void ApplySlicedSprite(Image image, string resourcePath, Color fallbackColor)
    {
        if (image == null) return;
        Sprite sp = LoadSprite(resourcePath);
        if (sp != null)
        {
            image.sprite = sp;
            image.type = sp.border.sqrMagnitude > 0.01f ? Image.Type.Sliced : Image.Type.Simple;
            image.color = Color.white;
        }
        else
        {
            image.color = fallbackColor;
        }
    }

    public static GameObject CreateFullScreenBackdrop(Transform parent, string name, string bgResourcePath, Color fallbackColor, Color tint)
    {
        var root = new GameObject(name, typeof(RectTransform), typeof(Image));
        root.transform.SetParent(parent, false);
        var rt = root.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        var img = root.GetComponent<Image>();
        Sprite sp = LoadSprite(bgResourcePath);
        if (sp != null)
        {
            img.sprite = sp;
            img.type = Image.Type.Simple;
            img.preserveAspect = false;
            img.color = tint;
        }
        else
        {
            img.color = fallbackColor;
        }
        return root;
    }

    public static GameObject CreateSlicedPanel(Transform parent, string name, string spritePath, Vector2 pos, Vector2 size, Color tint, bool raycastTarget = true)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        var img = go.GetComponent<Image>();
        Sprite sp = LoadSprite(spritePath);
        if (sp != null)
        {
            img.sprite = sp;
            img.type = sp.border.sqrMagnitude > 0.01f ? Image.Type.Sliced : Image.Type.Simple;
            img.color = tint;
        }
        else
        {
            img.color = tint == Color.white ? ObsidianCard : tint;
        }
        img.raycastTarget = raycastTarget;
        return go;
    }

    public static Image CreateOrnament(Transform parent, string name, string spritePath, Vector2 pos, Vector2 size, Color tint, bool preserveAspect = true)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        var img = go.GetComponent<Image>();
        Sprite sp = LoadSprite(spritePath);
        img.sprite = sp;
        img.preserveAspect = preserveAspect;
        img.color = sp != null ? tint : new Color(tint.r, tint.g, tint.b, 0f);
        img.raycastTarget = false;
        return img;
    }

    public static Image CreateGoldDivider(Transform parent, Vector2 pos, float width, float height = 16f)
    {
        return CreateOrnament(parent, "GoldDivider", DividerGold, pos, new Vector2(width, height), Color.white, preserveAspect: false);
    }

    public static Text CreateStyledText(
        Transform parent,
        string text,
        Font font,
        int fontSize,
        Color color,
        Vector2 pos,
        Vector2 size,
        TextAnchor align,
        FontStyle style = FontStyle.Normal,
        bool withShadow = true)
    {
        var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        var t = go.GetComponent<Text>();
        t.font = font != null ? font : BodyFont;
        t.fontSize = fontSize;
        t.fontStyle = style;
        t.color = color;
        t.alignment = align;
        t.text = text;
        t.raycastTarget = false;

        if (withShadow)
        {
            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = ShadowColor;
            shadow.effectDistance = new Vector2(1.2f, -1.6f);
        }
        return t;
    }

    public static Button CreateStyledButton(
        Transform parent,
        string name,
        string label,
        ButtonStyle style,
        Vector2 pos,
        Vector2 size,
        int fontSize = 20,
        Font fontOverride = null,
        string iconPath = null,
        bool addHoverFx = true)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        var img = go.GetComponent<Image>();
        string spritePath = GetButtonSpritePath(style);
        ApplySlicedSprite(img, spritePath, FallbackButtonColor(style));

        var btn = go.GetComponent<Button>();
        btn.navigation = new Navigation { mode = Navigation.Mode.None };
        btn.targetGraphic = img;
        btn.transition = Selectable.Transition.ColorTint;
        btn.colors = new ColorBlock
        {
            normalColor = Color.white,
            highlightedColor = new Color(1.08f, 1.08f, 1.08f, 1f),
            pressedColor = new Color(0.84f, 0.84f, 0.86f, 1f),
            selectedColor = Color.white,
            disabledColor = new Color(0.46f, 0.48f, 0.54f, 0.72f),
            colorMultiplier = 1f,
            fadeDuration = 0.08f
        };

        float textOffsetX = 0f;
        if (!string.IsNullOrEmpty(iconPath))
        {
            Sprite iconSp = LoadSprite(iconPath);
            if (iconSp != null)
            {
                float iconDim = Mathf.Clamp(size.y * 0.46f, 16f, 26f);
                var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(go.transform, false);
                var iconRt = iconGo.GetComponent<RectTransform>();
                iconRt.anchorMin = new Vector2(0f, 0.5f);
                iconRt.anchorMax = new Vector2(0f, 0.5f);
                iconRt.pivot = new Vector2(0.5f, 0.5f);
                iconRt.anchoredPosition = new Vector2(22f, 0f);
                iconRt.sizeDelta = new Vector2(iconDim, iconDim);
                var iconImg = iconGo.GetComponent<Image>();
                iconImg.sprite = iconSp;
                iconImg.preserveAspect = true;
                iconImg.color = style == ButtonStyle.GoldPrimary ? new Color(0.14f, 0.09f, 0.02f, 0.95f) : GoldHighlight;
                iconImg.raycastTarget = false;
                textOffsetX = 12f;
            }
        }

        var textGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
        textGo.transform.SetParent(go.transform, false);
        var textRt = textGo.GetComponent<RectTransform>();
        textRt.anchorMin = Vector2.zero;
        textRt.anchorMax = Vector2.one;
        textRt.offsetMin = new Vector2(10f + textOffsetX, 2f);
        textRt.offsetMax = new Vector2(-10f, -2f);

        var t = textGo.GetComponent<Text>();
        t.font = fontOverride != null ? fontOverride : DisplayFont;
        t.fontSize = fontSize;
        t.fontStyle = FontStyle.Bold;
        t.color = style == ButtonStyle.GoldPrimary ? new Color(0.12f, 0.08f, 0.02f, 1f) : TextPrimary;
        t.alignment = TextAnchor.MiddleCenter;
        t.text = label;
        t.raycastTarget = false;

        var shadow = textGo.AddComponent<Shadow>();
        shadow.effectColor = style == ButtonStyle.GoldPrimary
            ? new Color(1f, 0.94f, 0.72f, 0.55f)
            : new Color(0f, 0f, 0f, 0.85f);
        shadow.effectDistance = style == ButtonStyle.GoldPrimary
            ? new Vector2(0f, 1f)
            : new Vector2(1f, -1.5f);

        if (addHoverFx)
            go.AddComponent<UIButtonHoverFx>();

        return btn;
    }

    public static void SetButtonStyle(Button button, ButtonStyle style)
    {
        if (button == null) return;
        var img = button.GetComponent<Image>();
        if (img != null)
            ApplySlicedSprite(img, GetButtonSpritePath(style), FallbackButtonColor(style));

        var label = button.GetComponentInChildren<Text>();
        if (label != null)
        {
            label.color = style == ButtonStyle.GoldPrimary ? new Color(0.12f, 0.08f, 0.02f, 1f) : TextPrimary;
            var shadow = label.GetComponent<Shadow>();
            if (shadow != null)
            {
                shadow.effectColor = style == ButtonStyle.GoldPrimary
                    ? new Color(1f, 0.94f, 0.72f, 0.55f)
                    : new Color(0f, 0f, 0f, 0.85f);
                shadow.effectDistance = style == ButtonStyle.GoldPrimary
                    ? new Vector2(0f, 1f)
                    : new Vector2(1f, -1.5f);
            }
        }
    }

    public static InputField CreateStyledInputField(
        Transform parent,
        string name,
        string defaultText,
        string placeholderText,
        Vector2 pos,
        Vector2 size,
        bool isPassword = false)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(InputField));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        var img = go.GetComponent<Image>();
        ApplySlicedSprite(img, InputRecessed, new Color(0.06f, 0.09f, 0.14f, 0.96f));

        // Placeholder text
        var phGo = new GameObject("Placeholder", typeof(RectTransform), typeof(Text));
        phGo.transform.SetParent(go.transform, false);
        var phRt = phGo.GetComponent<RectTransform>();
        phRt.anchorMin = Vector2.zero;
        phRt.anchorMax = Vector2.one;
        phRt.offsetMin = new Vector2(18f, 6f);
        phRt.offsetMax = new Vector2(-18f, -6f);
        var phText = phGo.GetComponent<Text>();
        phText.font = BodyFont;
        phText.fontSize = 19;
        phText.fontStyle = FontStyle.Italic;
        phText.color = new Color(0.48f, 0.56f, 0.68f, 0.78f);
        phText.alignment = TextAnchor.MiddleLeft;
        phText.text = placeholderText ?? string.Empty;
        phText.raycastTarget = false;

        // Input value text
        var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
        textGo.transform.SetParent(go.transform, false);
        var textRt = textGo.GetComponent<RectTransform>();
        textRt.anchorMin = Vector2.zero;
        textRt.anchorMax = Vector2.one;
        textRt.offsetMin = new Vector2(18f, 6f);
        textRt.offsetMax = new Vector2(-18f, -6f);
        var t = textGo.GetComponent<Text>();
        t.font = BodyFont;
        t.fontSize = 20;
        t.color = TextPrimary;
        t.alignment = TextAnchor.MiddleLeft;
        t.supportRichText = false;

        var input = go.GetComponent<InputField>();
        input.textComponent = t;
        input.placeholder = phText;
        input.caretColor = GoldHighlight;
        input.customCaretColor = true;
        input.selectionColor = new Color(0.28f, 0.62f, 0.96f, 0.42f);
        if (isPassword)
            input.contentType = InputField.ContentType.Password;
        input.text = defaultText ?? string.Empty;
        input.ForceLabelUpdate();
        return input;
    }

    public static GameObject CreateProgressBar(
        Transform parent,
        string name,
        Vector2 pos,
        Vector2 size,
        Color fillColor,
        out Image fillImage,
        float insetPx = 4f)
    {
        var track = CreateSlicedPanel(parent, name, BarTrack, pos, size, Color.white, raycastTarget: false);

        var clipGo = new GameObject("FillContainer", typeof(RectTransform));
        clipGo.transform.SetParent(track.transform, false);
        var clipRt = clipGo.GetComponent<RectTransform>();
        clipRt.anchorMin = Vector2.zero;
        clipRt.anchorMax = Vector2.one;
        clipRt.offsetMin = new Vector2(insetPx, insetPx);
        clipRt.offsetMax = new Vector2(-insetPx, -insetPx);

        var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fillGo.transform.SetParent(clipGo.transform, false);
        var fillRt = fillGo.GetComponent<RectTransform>();
        fillRt.anchorMin = Vector2.zero;
        fillRt.anchorMax = Vector2.one;
        fillRt.offsetMin = Vector2.zero;
        fillRt.offsetMax = Vector2.zero;

        fillImage = fillGo.GetComponent<Image>();
        Sprite fillSp = LoadSprite(BarFillGloss);
        if (fillSp != null)
        {
            fillImage.sprite = fillSp;
            fillImage.type = Image.Type.Sliced;
        }
        fillImage.color = fillColor;
        fillImage.raycastTarget = false;
        return track;
    }

    private static Color FallbackButtonColor(ButtonStyle style)
    {
        switch (style)
        {
            case ButtonStyle.GoldPrimary:    return new Color(0.84f, 0.62f, 0.18f, 1f);
            case ButtonStyle.AzureAction:    return new Color(0.16f, 0.52f, 0.90f, 1f);
            case ButtonStyle.EmeraldConfirm: return new Color(0.14f, 0.68f, 0.44f, 1f);
            case ButtonStyle.CrimsonDanger:  return new Color(0.72f, 0.22f, 0.24f, 1f);
            default:                         return new Color(0.16f, 0.21f, 0.30f, 0.96f);
        }
    }
}

/// <summary>
/// Hiệu ứng thu phóng nhẹ khi di chuột / nhấn nút bấm giúp giao diện phản hồi sống động (0 GC).
/// </summary>
public sealed class UIButtonHoverFx : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
{
    public float hoverScale = 1.032f;
    public float pressedScale = 0.972f;
    public float lerpSpeed = 16f;

    private Button cachedButton;
    private bool isHovered;
    private bool isPressed;
    private float currentScale = 1f;

    private void Awake()
    {
        cachedButton = GetComponent<Button>();
    }

    private void OnDisable()
    {
        isHovered = false;
        isPressed = false;
        currentScale = 1f;
        transform.localScale = Vector3.one;
    }

    private void Update()
    {
        bool interactive = cachedButton == null || cachedButton.interactable;
        float target = !interactive ? 1f : (isPressed ? pressedScale : (isHovered ? hoverScale : 1f));
        if (Mathf.Abs(currentScale - target) > 0.0008f)
        {
            currentScale = Mathf.Lerp(currentScale, target, 1f - Mathf.Exp(-lerpSpeed * Time.unscaledDeltaTime));
            transform.localScale = new Vector3(currentScale, currentScale, 1f);
        }
    }

    public void OnPointerEnter(PointerEventData eventData) => isHovered = true;
    public void OnPointerExit(PointerEventData eventData) { isHovered = false; isPressed = false; }
    public void OnPointerDown(PointerEventData eventData) => isPressed = true;
    public void OnPointerUp(PointerEventData eventData) => isPressed = false;
}

/// <summary>
/// Hiệu ứng mờ dần vào mượt mà mỗi khi mở panel / hộp thoại.
/// </summary>
public sealed class UIPanelEntranceFx : MonoBehaviour
{
    public float fadeDuration = 0.18f;
    private CanvasGroup canvasGroup;
    private float elapsed;
    private bool animating;

    private void EnsureGroup()
    {
        if (canvasGroup == null)
            canvasGroup = GetComponent<CanvasGroup>();
        if (canvasGroup == null)
            canvasGroup = gameObject.AddComponent<CanvasGroup>();
    }

    private void OnEnable()
    {
        EnsureGroup();
        if (!Application.isPlaying)
        {
            canvasGroup.alpha = 1f;
            animating = false;
            return;
        }
        elapsed = 0f;
        animating = true;
        canvasGroup.alpha = 0f;
    }

    private void Update()
    {
        if (!animating || canvasGroup == null) return;
        elapsed += Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(elapsed / Mathf.Max(0.02f, fadeDuration));
        canvasGroup.alpha = t * t * (3f - 2f * t);
        if (t >= 1f)
            animating = false;
    }
}

/// <summary>
/// Hiệu ứng nhịp sáng nhẹ cho huy hiệu MVP, vương miện và đồng hồ đếm ngược.
/// </summary>
public sealed class UIPulseFx : MonoBehaviour
{
    public float speed = 2.4f;
    public float minScale = 0.985f;
    public float maxScale = 1.03f;

    private void OnDisable()
    {
        transform.localScale = Vector3.one;
    }

    private void Update()
    {
        if (!Application.isPlaying) return;
        float wave = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * speed);
        float s = Mathf.Lerp(minScale, maxScale, wave);
        transform.localScale = new Vector3(s, s, 1f);
    }
}
