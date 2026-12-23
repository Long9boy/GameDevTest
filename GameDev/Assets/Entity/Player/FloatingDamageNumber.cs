using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Entity.Player
{
    /// <summary>Creates screen-space damage numbers projected from the damaged entity's impact position.</summary>
    public static class DamageNumberDisplay
    {
        private static Canvas canvas;
        private static RectTransform canvasRect;
        private static Font damageFont;
        private static Sprite criticalIcon;
        private static Camera cachedMainCamera;
        private static readonly Stack<FloatingDamageNumber> Pool = new Stack<FloatingDamageNumber>(24);

        private static readonly Color PhysicalColor = new Color32(255, 76, 76, 255);
        private static readonly Color MagicalColor = new Color32(190, 105, 255, 255);
        private static readonly Color TrueColor = new Color32(255, 255, 255, 255);
        private static readonly Color CriticalIconColor = new Color32(255, 218, 72, 255);

        /// <summary>
        /// Chỉ hiển thị số sát thương nổi trên màn hình local player khi nguồn gây sát thương chính là local player.
        /// Sát thương do bot hoặc nguồn khác gây ra sẽ không bật số nổi.
        /// </summary>
        public static bool ShouldDisplayDamageNumber(PlayerEntity target, PlayerDamage damage, int appliedDamage)
        {
            if (target == null || appliedDamage <= 0)
                return false;

            return damage.Source != null && damage.Source.IsLocalPlayer;
        }

        public static void Show(PlayerEntity target, PlayerDamage damage, int appliedDamage)
        {
            if (!Application.isPlaying || !ShouldDisplayDamageNumber(target, damage, appliedDamage))
                return;

            Camera camera = cachedMainCamera;
            if (camera == null || !camera.isActiveAndEnabled)
            {
                camera = Camera.main;
                cachedMainCamera = camera;
            }
            if (camera == null)
                return;

            Vector3 worldPosition = damage.HasHitPosition ? damage.HitPosition : target.GetAimWorldPosition();
            worldPosition += camera.transform.right * Random.Range(-0.18f, 0.18f)
                + camera.transform.up * Random.Range(-0.06f, 0.22f);
            Vector3 screenPosition = camera.WorldToScreenPoint(worldPosition);
            if (screenPosition.z <= 0f
                || screenPosition.x < -32f || screenPosition.x > Screen.width + 32f
                || screenPosition.y < -32f || screenPosition.y > Screen.height + 32f)
            {
                return;
            }

            EnsureCanvas();
            if (canvasRect == null)
                return;

            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                canvasRect,
                new Vector2(screenPosition.x, screenPosition.y),
                null,
                out Vector2 localPosition);

            Color damageColor = damage.Type == PlayerDamageType.Physical
                ? PhysicalColor
                : damage.Type == PlayerDamageType.Magical ? MagicalColor : TrueColor;

            float damageScale = Mathf.Clamp(0.82f + Mathf.Sqrt(appliedDamage) * 0.028f, 0.82f, 1.60f);
            if (damage.IsCritical)
                damageScale = Mathf.Min(1.68f, damageScale * 1.08f);

            const float fontSize = 48f;
            string damageTextStr = appliedDamage.ToString();
            float textWidth = Mathf.Max(58f, damageTextStr.Length * fontSize * 0.70f + 8f);
            const float iconSize = 30f;
            const float iconGap = 8f;
            float iconSpace = damage.IsCritical ? iconSize + iconGap : 0f;

            FloatingDamageNumber popup = RentPopup();
            popup.ConfigureAndPlay(
                localPosition,
                damageScale,
                textWidth,
                iconSize,
                iconGap,
                iconSpace,
                damageTextStr,
                damageColor,
                damage.IsCritical,
                damage.IsCritical ? GetCriticalIcon() : null);
        }

        /// <summary>Tạo sẵn Canvas, font, icon chí mạng và pool số sát thương trong lúc loading để tránh khựng đòn đánh đầu tiên.</summary>
        public static void Prewarm(int initialPoolCount = 8)
        {
            if (!Application.isPlaying)
                return;

            EnsureCanvas();
            GetDamageFont();
            GetCriticalIcon();
            if (canvasRect == null)
                return;

            int targetCount = Mathf.Max(0, initialPoolCount);
            while (Pool.Count < targetCount)
            {
                FloatingDamageNumber popup = CreatePopup();
                popup.gameObject.SetActive(false);
                Pool.Push(popup);
            }
        }

        private static FloatingDamageNumber RentPopup()
        {
            while (Pool.Count > 0)
            {
                FloatingDamageNumber pooled = Pool.Pop();
                if (pooled != null)
                {
                    pooled.gameObject.SetActive(true);
                    return pooled;
                }
            }

            return CreatePopup();
        }

        private static FloatingDamageNumber CreatePopup()
        {
            var popupObject = new GameObject("Floating Damage Number", typeof(RectTransform), typeof(CanvasGroup));
            RectTransform popupRect = popupObject.GetComponent<RectTransform>();
            popupRect.SetParent(canvasRect, false);
            popupRect.anchorMin = new Vector2(0.5f, 0.5f);
            popupRect.anchorMax = new Vector2(0.5f, 0.5f);
            popupRect.pivot = new Vector2(0.5f, 0.5f);

            var textObject = new GameObject("Damage Amount", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            RectTransform textRect = textObject.GetComponent<RectTransform>();
            textRect.SetParent(popupRect, false);
            textRect.anchorMin = new Vector2(0.5f, 0.5f);
            textRect.anchorMax = new Vector2(0.5f, 0.5f);
            textRect.pivot = new Vector2(0.5f, 0.5f);

            Text amountText = textObject.GetComponent<Text>();
            amountText.font = GetDamageFont();
            amountText.fontSize = 48;
            amountText.fontStyle = FontStyle.Bold;
            amountText.alignment = TextAnchor.MiddleCenter;
            amountText.horizontalOverflow = HorizontalWrapMode.Overflow;
            amountText.verticalOverflow = VerticalWrapMode.Overflow;
            amountText.raycastTarget = false;

            var outline = textObject.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.9f);
            outline.effectDistance = new Vector2(2f, -2f);

            var starObject = new GameObject("Critical Hit Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            RectTransform starRect = starObject.GetComponent<RectTransform>();
            starRect.SetParent(popupRect, false);
            starRect.anchorMin = new Vector2(0.5f, 0.5f);
            starRect.anchorMax = new Vector2(0.5f, 0.5f);
            starRect.pivot = new Vector2(0.5f, 0.5f);

            Image starImage = starObject.GetComponent<Image>();
            starImage.color = CriticalIconColor;
            starImage.raycastTarget = false;

            var starOutline = starObject.AddComponent<Outline>();
            starOutline.effectColor = new Color(0f, 0f, 0f, 0.9f);
            starOutline.effectDistance = new Vector2(1.5f, -1.5f);
            starObject.SetActive(false);

            FloatingDamageNumber popup = popupObject.AddComponent<FloatingDamageNumber>();
            popup.BindComponents(popupRect, popupObject.GetComponent<CanvasGroup>(), textRect, amountText, starObject, starRect, starImage);
            return popup;
        }

        internal static void ReturnToPool(FloatingDamageNumber popup)
        {
            if (popup == null) return;
            if (canvas == null)
            {
                Object.Destroy(popup.gameObject);
                return;
            }
            popup.gameObject.SetActive(false);
            Pool.Push(popup);
        }

        private static void EnsureCanvas()
        {
            if (canvas != null)
                return;

            var canvasObject = new GameObject("Floating Damage Numbers", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            Object.DontDestroyOnLoad(canvasObject);

            canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            canvasRect = canvasObject.GetComponent<RectTransform>();

            CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
        }

        private static Font GetDamageFont()
        {
            if (damageFont == null)
            {
                damageFont = Resources.Load<Font>("UI/Fonts/Raleway-Medium");
                if (damageFont == null)
                    damageFont = Resources.Load<Font>("UI/Fonts/Roboto-Medium");
                if (damageFont == null)
                    damageFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (damageFont == null)
                    damageFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
                if (damageFont == null)
                    damageFont = Font.CreateDynamicFontFromOSFont(new[] { "Arial", "Helvetica", "Liberation Sans", "DejaVu Sans" }, 64);
            }

            return damageFont;
        }

        private static Sprite GetCriticalIcon()
        {
            if (criticalIcon != null)
                return criticalIcon;

            const int textureSize = 48;
            const int pointCount = 10;
            Vector2[] starPoints = new Vector2[pointCount];
            for (int i = 0; i < pointCount; i++)
            {
                float angle = Mathf.PI * 0.5f + i * Mathf.PI / 5f;
                float radius = (i & 1) == 0 ? 0.48f : 0.22f;
                starPoints[i] = new Vector2(0.5f + Mathf.Cos(angle) * radius, 0.5f + Mathf.Sin(angle) * radius);
            }

            var texture = new Texture2D(textureSize, textureSize, TextureFormat.RGBA32, false)
            {
                name = "Critical Hit Star Texture",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color[textureSize * textureSize];
            for (int y = 0; y < textureSize; y++)
            {
                for (int x = 0; x < textureSize; x++)
                {
                    Vector2 point = new Vector2((x + 0.5f) / textureSize, (y + 0.5f) / textureSize);
                    pixels[y * textureSize + x] = IsInsidePolygon(point, starPoints) ? Color.white : Color.clear;
                }
            }

            texture.SetPixels(pixels);
            texture.Apply(false, true);
            criticalIcon = Sprite.Create(texture, new Rect(0f, 0f, textureSize, textureSize), new Vector2(0.5f, 0.5f), 100f);
            criticalIcon.name = "Critical Hit Star";
            criticalIcon.hideFlags = HideFlags.HideAndDontSave;
            return criticalIcon;
        }

        private static bool IsInsidePolygon(Vector2 point, Vector2[] polygon)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            {
                Vector2 current = polygon[i];
                Vector2 previous = polygon[j];
                bool crosses = (current.y > point.y) != (previous.y > point.y)
                    && point.x < (previous.x - current.x) * (point.y - current.y) / (previous.y - current.y) + current.x;
                if (crosses)
                    inside = !inside;
            }

            return inside;
        }
    }

    /// <summary>Animates one floating damage number.</summary>
    public sealed class FloatingDamageNumber : MonoBehaviour
    {
        private const float Lifetime = 0.95f;
        private const float RiseDistance = 84f;
        private RectTransform popupRect;
        private CanvasGroup canvasGroup;
        private RectTransform textRect;
        private Text amountText;
        private GameObject starObject;
        private RectTransform starRect;
        private Image starImage;
        private Vector2 startPosition;
        private Vector2 horizontalDrift;
        private float baseScale;
        private float elapsed;
        private bool isPooled;

        internal void BindComponents(
            RectTransform rect,
            CanvasGroup group,
            RectTransform amountRect,
            Text text,
            GameObject starGo,
            RectTransform starRt,
            Image starImg)
        {
            popupRect = rect;
            canvasGroup = group;
            textRect = amountRect;
            amountText = text;
            starObject = starGo;
            starRect = starRt;
            starImage = starImg;
            isPooled = true;
        }

        internal void ConfigureAndPlay(
            Vector2 localPosition,
            float damageScale,
            float textWidth,
            float iconSize,
            float iconGap,
            float iconSpace,
            string damageTextStr,
            Color damageColor,
            bool isCritical,
            Sprite critSprite)
        {
            popupRect.sizeDelta = new Vector2(textWidth + iconSpace, 68f);
            popupRect.anchoredPosition = localPosition;
            textRect.sizeDelta = new Vector2(textWidth, 68f);
            textRect.anchoredPosition = new Vector2(iconSpace * 0.5f, 0f);
            amountText.text = damageTextStr;
            amountText.color = damageColor;

            if (starObject != null)
            {
                if (isCritical)
                {
                    starRect.sizeDelta = new Vector2(iconSize, iconSize);
                    starRect.anchoredPosition = new Vector2(-textWidth * 0.5f - iconGap * 0.5f, 0f);
                    if (starImage != null && critSprite != null)
                        starImage.sprite = critSprite;
                    if (!starObject.activeSelf)
                        starObject.SetActive(true);
                }
                else if (starObject.activeSelf)
                {
                    starObject.SetActive(false);
                }
            }

            if (canvasGroup != null)
                canvasGroup.alpha = 1f;

            Initialize(popupRect, canvasGroup, localPosition, damageScale);
        }

        public void Initialize(
            RectTransform rect,
            CanvasGroup group,
            Vector2 screenPosition,
            float damageScale)
        {
            popupRect = rect;
            canvasGroup = group;
            startPosition = screenPosition;
            horizontalDrift = new Vector2(Random.Range(-18f, 18f), 0f);
            baseScale = damageScale;
            elapsed = 0f;
            popupRect.localScale = Vector3.one * baseScale * 0.82f;
        }

        private void Update()
        {
            elapsed += Time.deltaTime;
            if (elapsed >= Lifetime)
            {
                if (isPooled)
                    DamageNumberDisplay.ReturnToPool(this);
                else
                    Destroy(gameObject);
                return;
            }

            float progress = Mathf.Clamp01(elapsed / Lifetime);
            popupRect.anchoredPosition = startPosition + horizontalDrift * progress + Vector2.up * (RiseDistance * progress);

            float popIn = Mathf.SmoothStep(0f, 1f, elapsed / 0.12f);
            popupRect.localScale = Vector3.one * baseScale * Mathf.Lerp(0.82f, 1f, popIn);

            float fade = Mathf.InverseLerp(Lifetime * 0.58f, Lifetime, elapsed);
            canvasGroup.alpha = 1f - fade;
        }
    }
}
