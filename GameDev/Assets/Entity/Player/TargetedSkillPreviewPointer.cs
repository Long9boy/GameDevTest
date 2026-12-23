using UnityEngine;
using UnityEngine.Rendering;

namespace Game.Entity.Player
{
    /// <summary>
    /// Hiệu ứng con trỏ vàng nổi trên đầu model mục tiêu khi người chơi giữ phím chiêu chỉ định mục tiêu
    /// và đưa mục tiêu vào bán kính trung tâm màn hình.
    /// Dùng chung cho mọi tướng có kỹ năng chỉ định mục tiêu.
    /// </summary>
    public sealed class TargetedSkillPreviewPointer : MonoBehaviour
    {
        private static readonly Color DefaultGoldColor = new Color(1.0f, 0.84f, 0.12f, 1.0f);

        private const float PointerQuadWidth = 1.05f;
        private const float PointerQuadHeight = 2.45f;
        private const float ReferenceCameraDistance = 7.5f;
        private const float MinDistanceScale = 0.95f;
        private const float MaxDistanceScale = 3.80f;

        private static readonly int ColorPropId = Shader.PropertyToID("_Color");
        private static Texture2D cachedGoldenPointerTexture;

        private Color pointerColor = DefaultGoldColor;
        private GameObject pointerObject;
        private Material pointerMaterial;
        private Mesh pointerMesh;
        private Texture2D pointerTexture;
        private bool pointerHasColorProp;
        private bool visualsBuilt;

        public static void PrewarmTexture()
        {
            GetOrCreateGoldenPointerTexture();
        }

        public void Prewarm()
        {
            EnsureVisuals();
            Hide();
        }

        public bool IsVisible => gameObject.activeSelf;
        public Color PointerColor => pointerColor;
        public IAimAssistTarget CurrentTarget { get; private set; }
        public Vector2 PointerMeshSize => new Vector2(PointerQuadWidth, PointerQuadHeight);
        public Vector3 PointerLocalScale => pointerObject != null ? pointerObject.transform.localScale : Vector3.zero;
        public float LastDistanceScale { get; private set; } = 1f;

        public void Configure(Color color)
        {
            pointerColor = color;
        }

        public void ShowAndUpdate(IAimAssistTarget target, Camera activeCamera, float deltaTime)
        {
            if (target == null || target.TargetTransform == null || !target.IsAlive)
            {
                Hide();
                return;
            }

            CurrentTarget = target;
            EnsureVisuals();
            if (!gameObject.activeSelf)
                gameObject.SetActive(true);

            target.GetIndicatorExtents(out Vector3 basePos, out float targetHeight, out float targetRadius);
            float safeHeight = Mathf.Max(1.0f, targetHeight);
            float baseScale = Mathf.Clamp(targetRadius * 1.10f, 0.65f, 1.25f);

            transform.position = basePos;
            transform.rotation = Quaternion.identity;

            float camDist = ReferenceCameraDistance;
            float fovFactor = 1f;
            if (activeCamera != null)
            {
                Vector3 anchorWorld = basePos + Vector3.up * (safeHeight + 0.40f);
                camDist = Vector3.Distance(activeCamera.transform.position, anchorWorld);
                if (!activeCamera.orthographic)
                {
                    float halfFovTan = Mathf.Tan(activeCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
                    float refTan = Mathf.Tan(30f * Mathf.Deg2Rad);
                    fovFactor = Mathf.Clamp(halfFovTan / refTan, 0.75f, 1.45f);
                }
            }

            // Bù kích thước theo khoảng cách camera để mũi tên vẫn dài, to và cực rõ ràng khi nhìn từ xa.
            float distScale = Mathf.Clamp(
                Mathf.Pow(Mathf.Max(camDist, 1f) / ReferenceCameraDistance, 0.80f),
                MinDistanceScale,
                MaxDistanceScale) * fovFactor;
            LastDistanceScale = distScale;

            float time = Application.isPlaying ? Time.unscaledTime : 0f;
            float bobAmp = 0.10f * Mathf.Sqrt(distScale);
            float bob = (0.5f + 0.5f * Mathf.Sin(time * 7.0f)) * (bobAmp * 2f);
            float pulse = 0.94f + 0.06f * Mathf.Sin(time * 8.5f);

            if (pointerObject != null)
            {
                // Neo mũi nhọn ở đáy mesh (y = 0) ngay phía trên đầu model nên khi phóng to theo khoảng cách
                // phần thân mũi tên vươn cao lên trên mà không bị cắm xuống đầu mục tiêu.
                float headClearance = 0.35f + Mathf.Clamp((camDist - 6f) * 0.02f, 0f, 0.35f);
                pointerObject.transform.localPosition = new Vector3(0f, safeHeight + headClearance + bob, 0f);
                pointerObject.transform.localScale = Vector3.one * (baseScale * distScale * pulse);

                if (activeCamera != null)
                {
                    Vector3 toCam = pointerObject.transform.position - activeCamera.transform.position;
                    if (toCam.sqrMagnitude > 0.0001f)
                    {
                        Vector3 dir = toCam.normalized;
                        Vector3 up = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.98f
                            ? activeCamera.transform.up
                            : Vector3.up;
                        pointerObject.transform.rotation = Quaternion.LookRotation(dir, up);
                    }
                }

                if (pointerMaterial != null)
                {
                    float intensity = 1.28f + 0.18f * pulse;
                    Color c = ComputeMaterialTint(pointerColor, intensity);
                    if (pointerHasColorProp)
                        pointerMaterial.SetColor(ColorPropId, c);
                    else
                        pointerMaterial.color = c;
                }
            }
        }

        public void Hide()
        {
            CurrentTarget = null;
            if (gameObject.activeSelf)
                gameObject.SetActive(false);
        }

        private void EnsureVisuals()
        {
            if (visualsBuilt)
                return;
            visualsBuilt = true;

            Shader shader = Game.Wad.WadContentManager.FindShader("Custom/XRayBillboardIcon");
            if (shader == null)
            {
                BannerRuntimeAssets bannerAssets = BannerRuntimeAssets.Load();
                if (bannerAssets != null) shader = bannerAssets.billboardShader;
            }
            if (shader == null)
                shader = Shader.Find("Sprites/Default");
            if (shader == null)
                shader = Shader.Find("Unlit/Transparent");

            pointerObject = new GameObject("TargetedSkill_GoldPointer");
            pointerObject.transform.SetParent(transform, false);

            var mf = pointerObject.AddComponent<MeshFilter>();
            var mr = pointerObject.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            pointerMesh = CreateBottomAnchoredQuadMesh(PointerQuadWidth, PointerQuadHeight);
            mf.sharedMesh = pointerMesh;

            pointerMaterial = new Material(shader) { name = "TargetedSkill_GoldPointer_Mat" };
            pointerHasColorProp = pointerMaterial.HasProperty(ColorPropId);
            pointerTexture = GetOrCreateGoldenPointerTexture();
            pointerMaterial.mainTexture = pointerTexture;
            mr.sharedMaterial = pointerMaterial;
        }

        private static Texture2D GetOrCreateGoldenPointerTexture()
        {
            if (cachedGoldenPointerTexture == null)
            {
                cachedGoldenPointerTexture = GenerateGoldenPointerTexture();
                cachedGoldenPointerTexture.hideFlags = HideFlags.HideAndDontSave;
            }
            return cachedGoldenPointerTexture;
        }

        private void OnDestroy()
        {
            DestroySafe(pointerMesh);
            DestroySafe(pointerMaterial);
            pointerTexture = null;
        }

        private static void DestroySafe(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        private static Color ComputeMaterialTint(Color configuredColor, float intensity)
        {
            // Texture đã vẽ sẵn bảng màu vàng ánh kim có viền tối tương phản cao;
            // khi dùng màu vàng mặc định thì nhân cường độ trung tính để giữ nguyên độ sáng sắc nét mà không bị tối đục.
            bool isNearDefaultGold =
                Mathf.Abs(configuredColor.r - DefaultGoldColor.r) < 0.15f &&
                Mathf.Abs(configuredColor.g - DefaultGoldColor.g) < 0.15f &&
                Mathf.Abs(configuredColor.b - DefaultGoldColor.b) < 0.15f;

            if (isNearDefaultGold)
                return new Color(intensity, intensity, intensity, 1.0f);

            float rRatio = DefaultGoldColor.r > 0.001f ? configuredColor.r / DefaultGoldColor.r : configuredColor.r;
            float gRatio = DefaultGoldColor.g > 0.001f ? configuredColor.g / DefaultGoldColor.g : configuredColor.g;
            float bRatio = DefaultGoldColor.b > 0.001f ? configuredColor.b / DefaultGoldColor.b : configuredColor.b;
            return new Color(
                Mathf.Clamp(rRatio, 0.1f, 2.0f) * intensity,
                Mathf.Clamp(gRatio, 0.1f, 2.0f) * intensity,
                Mathf.Clamp(bRatio, 0.1f, 2.0f) * intensity,
                1.0f);
        }

        private static Mesh CreateBottomAnchoredQuadMesh(float width, float height)
        {
            var mesh = new Mesh { name = "TargetedSkillGoldPointerQuad" };
            float hw = width * 0.5f;
            mesh.vertices = new[]
            {
                new Vector3(-hw, 0f,     0f),
                new Vector3( hw, 0f,     0f),
                new Vector3(-hw, height, 0f),
                new Vector3( hw, height, 0f)
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f)
            };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Tạo texture mũi tên vàng dáng dài chỉ xuống (tỉ lệ 128x256, bật mipmap chống răng cưa từ xa),
        /// có lõi vàng sáng ánh kim, viền sáng bên trong, viền đen dày tương phản mạnh và hào quang vàng bên ngoài.
        /// </summary>
        private static Texture2D GenerateGoldenPointerTexture()
        {
            const int texW = 128;
            const int texH = 256;
            const float aspect = PointerQuadHeight / PointerQuadWidth; // ~2.333
            const float maxY = 2.0f * aspect;                          // ~4.667

            // Đa giác 8 đỉnh đối xứng tạo hình mũi tên dài, đầu nhọn có ngạnh và đuôi chữ V sắc nét.
            Vector2[] arrowPoly =
            {
                new Vector2( 0.00f, 0.28f), // Đỉnh nhọn dưới cùng
                new Vector2( 0.76f, 1.56f), // Cánh phải đầu mũi tên
                new Vector2( 0.29f, 1.38f), // Ngạnh trong phải nối thân
                new Vector2( 0.34f, 4.34f), // Góc trên phải thân mũi tên
                new Vector2( 0.00f, 4.02f), // Khe chữ V đuôi trên
                new Vector2(-0.34f, 4.34f), // Góc trên trái thân mũi tên
                new Vector2(-0.29f, 1.38f), // Ngạnh trong trái nối thân
                new Vector2(-0.76f, 1.56f)  // Cánh trái đầu mũi tên
            };

            const float outlineWidth = 0.105f;
            const float haloWidth = 0.135f;
            const float aa = 0.022f;

            var tex = new Texture2D(texW, texH, TextureFormat.RGBA32, mipChain: true)
            {
                name = "TargetedSkillGoldPointerTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 4
            };

            Color tipGold = new Color(1.0f, 0.94f, 0.38f, 1.0f);
            Color tailGold = new Color(1.0f, 0.76f, 0.06f, 1.0f);
            Color ivoryHighlight = new Color(1.0f, 0.99f, 0.84f, 1.0f);
            Color innerRimGold = new Color(1.0f, 0.98f, 0.76f, 1.0f);
            Color darkOutline = new Color(0.06f, 0.03f, 0.005f, 1.0f);

            var pixels = new Color[texW * texH];
            for (int y = 0; y < texH; y++)
            {
                float py = ((y + 0.5f) / texH) * maxY;
                float vy = Mathf.Clamp01((py - 0.28f) / (4.34f - 0.28f));

                for (int x = 0; x < texW; x++)
                {
                    float px = ((x + 0.5f) / texW - 0.5f) * 2.0f;
                    float sd = SignedDistancePolygon(new Vector2(px, py), arrowPoly);

                    // Lõi vàng ánh kim có sống sáng ở trục giữa và viền sáng ngay sát biên trong
                    Color fillColor = Color.Lerp(tipGold, tailGold, vy);
                    float spine = Mathf.Exp(-Mathf.Abs(px) * 5.8f) * 0.42f;
                    fillColor = Color.Lerp(fillColor, ivoryHighlight, spine);
                    float innerRim = SmoothStep(-0.11f, -0.02f, sd);
                    fillColor = Color.Lerp(fillColor, innerRimGold, innerRim * 0.55f);
                    fillColor.a = 1.0f;

                    // Hào quang vàng bên ngoài viền tối (giữ RGB vàng ngay cả khi alpha = 0 để mipmap không loang viền đen)
                    float haloT = 1.0f - Mathf.Clamp01((sd - outlineWidth) / haloWidth);
                    float haloAlpha = haloT * haloT * 0.58f;
                    Color haloColor = new Color(1.0f, 0.84f, 0.14f, haloAlpha);

                    float outlineBlend = SmoothStep(-aa, aa, sd);
                    Color solidColor = Color.Lerp(fillColor, darkOutline, outlineBlend);

                    float outerBlend = SmoothStep(outlineWidth - aa, outlineWidth + aa, sd);
                    pixels[y * texW + x] = Color.Lerp(solidColor, haloColor, outerBlend);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static float SignedDistancePolygon(Vector2 p, Vector2[] verts)
        {
            int n = verts.Length;
            float d = (p - verts[0]).sqrMagnitude;
            float s = 1f;
            for (int i = 0, j = n - 1; i < n; j = i, i++)
            {
                Vector2 e = verts[j] - verts[i];
                Vector2 w = p - verts[i];
                float denom = Vector2.Dot(e, e);
                float t = denom > 1e-8f ? Mathf.Clamp01(Vector2.Dot(w, e) / denom) : 0f;
                Vector2 b = w - e * t;
                d = Mathf.Min(d, Vector2.Dot(b, b));

                bool c1 = p.y >= verts[i].y;
                bool c2 = p.y < verts[j].y;
                bool c3 = e.x * w.y > e.y * w.x;
                if ((c1 && c2 && c3) || (!c1 && !c2 && !c3))
                    s = -s;
            }
            return s * Mathf.Sqrt(d);
        }
    }
}
