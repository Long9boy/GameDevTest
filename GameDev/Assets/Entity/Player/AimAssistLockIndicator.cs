using UnityEngine;
using UnityEngine.Rendering;

namespace Game.Entity.Player
{
    public enum AimAssistIndicatorStyle
    {
        PillarAndArrow = 0,
        LightPillarOnly = 1,
        ArrowOnly = 2
    }

    /// <summary>
    /// Visual lock-on indicator shown on the target currently pinned by PlayerAimAssist:
    /// - Translucent glowing red vertical light pillar rising around the target ("cột sáng mờ").
    /// - Subtle pulsing red target lock ring at the target's base showing lock countdown.
    /// </summary>
    public sealed class AimAssistLockIndicator : MonoBehaviour
    {
        private static readonly int ProgressPropId = Shader.PropertyToID("_Progress");
        private static readonly int InnerRadiusPropId = Shader.PropertyToID("_InnerRadius");
        private static readonly int ColorPropId = Shader.PropertyToID("_Color");

        private AimAssistIndicatorStyle style = AimAssistIndicatorStyle.LightPillarOnly;
        private Color baseColor = new Color(1.35f, 0.18f, 0.12f, 1.0f);
        private float pillarMaxAlpha = 0.42f;
        private float pillarExtraHeight = 0.8f;

        private GameObject pillarObject;
        private Material pillarMaterial;
        private Mesh pillarMesh;

        private GameObject ringObject;
        private Material ringMaterial;
        private Mesh ringMesh;
        private Texture2D ringTexture;
        private bool ringUsesXRayShader;
        private bool ringHasColorProp;

        private bool visualsBuilt;

        public bool IsVisible => gameObject.activeSelf;

        public void Prewarm()
        {
            EnsureVisuals();
            Hide();
        }

        public void Configure(AimAssistIndicatorStyle indicatorStyle, Color color, float maxPillarAlpha)
        {
            style = indicatorStyle;
            baseColor = color;
            pillarMaxAlpha = Mathf.Clamp01(maxPillarAlpha);
            ApplyStyleVisibility();
        }

        public void ShowAndUpdate(
            IAimAssistTarget target,
            Camera activeCamera,
            float normalizedRemaining,
            float deltaTime)
        {
            if (target == null || target.TargetTransform == null)
            {
                Hide();
                return;
            }

            EnsureVisuals();
            if (!gameObject.activeSelf)
            {
                gameObject.SetActive(true);
            }

            target.GetIndicatorExtents(out Vector3 basePos, out float targetHeight, out float targetRadius);
            float safeHeight = Mathf.Max(1.0f, targetHeight);
            float safeRadius = Mathf.Clamp(targetRadius * 1.45f, 0.48f, 2.5f);

            transform.position = basePos;
            transform.rotation = Quaternion.identity;

            float time = Application.isPlaying ? Time.unscaledTime : 0f;
            float pulse = 0.88f + 0.12f * Mathf.Sin(time * 5.0f);
            float fadeOut = Mathf.Clamp01(normalizedRemaining * 4.0f); // smooth fade only in last ~0.25s

            if (pillarObject != null)
            {
                if (!pillarObject.activeSelf)
                    pillarObject.SetActive(true);

                float pillarHeight = safeHeight + pillarExtraHeight;
                pillarObject.transform.localPosition = Vector3.zero;
                pillarObject.transform.localScale = new Vector3(safeRadius, pillarHeight, safeRadius);
                if (Application.isPlaying)
                    pillarObject.transform.Rotate(Vector3.up, 35f * deltaTime, Space.Self);

                if (pillarMaterial != null)
                {
                    Color c = baseColor;
                    c.a = pillarMaxAlpha * pulse * fadeOut;
                    pillarMaterial.color = c;
                }
            }

            if (ringObject != null)
            {
                ringObject.transform.localPosition = new Vector3(0f, 0.06f, 0f);
                float ringSize = safeRadius * 2.15f;
                ringObject.transform.localScale = new Vector3(ringSize, 1f, ringSize);

                if (ringMaterial != null)
                {
                    Color c = baseColor;
                    c.a = 0.85f * pulse * fadeOut;
                    SetMaterialColor(ringMaterial, ringHasColorProp, c);
                    if (ringUsesXRayShader)
                    {
                        ringMaterial.SetFloat(ProgressPropId, Mathf.Clamp01(normalizedRemaining));
                    }
                }
            }
        }

        public void Hide()
        {
            if (gameObject.activeSelf)
            {
                gameObject.SetActive(false);
            }
        }

        private void EnsureVisuals()
        {
            if (visualsBuilt)
                return;
            visualsBuilt = true;

            Shader spriteShader = Shader.Find("Sprites/Default");
            if (spriteShader == null)
                spriteShader = Shader.Find("Unlit/Transparent");

            // 1. Cột sáng đỏ mờ (Translucent vertical red light pillar with vertical alpha gradient)
            pillarObject = new GameObject("AimAssist_LightPillar");
            pillarObject.transform.SetParent(transform, false);
            var pillarMf = pillarObject.AddComponent<MeshFilter>();
            var pillarMr = pillarObject.AddComponent<MeshRenderer>();
            pillarMr.shadowCastingMode = ShadowCastingMode.Off;
            pillarMr.receiveShadows = false;
            pillarMesh = CreateGradientCylinderMesh(24);
            pillarMf.sharedMesh = pillarMesh;
            pillarMaterial = new Material(spriteShader) { name = "AimAssist_LightPillar_Mat" };
            pillarMr.sharedMaterial = pillarMaterial;

            // 2. Vòng tròn ghim đỏ dưới chân (hiển thị đếm ngược 3 giây)
            ringObject = new GameObject("AimAssist_LockRing");
            ringObject.transform.SetParent(transform, false);
            var ringMf = ringObject.AddComponent<MeshFilter>();
            var ringMr = ringObject.AddComponent<MeshRenderer>();
            ringMr.shadowCastingMode = ShadowCastingMode.Off;
            ringMr.receiveShadows = false;
            ringMesh = CreateFlatQuadMesh(1.0f);
            ringMf.sharedMesh = ringMesh;

            Shader xrayRingShader = Game.Wad.WadContentManager.FindShader("Custom/XRayOverlay");
            if (xrayRingShader != null)
            {
                ringUsesXRayShader = true;
                ringMaterial = new Material(xrayRingShader) { name = "AimAssist_LockRing_Mat" };
                ringMaterial.SetFloat(InnerRadiusPropId, 0.78f);
                ringMaterial.SetFloat(ProgressPropId, 1.0f);
            }
            else
            {
                ringUsesXRayShader = false;
                ringMaterial = new Material(spriteShader) { name = "AimAssist_LockRing_Mat" };
                ringTexture = GenerateRingTexture();
                ringMaterial.mainTexture = ringTexture;
            }
            ringHasColorProp = ringMaterial.HasProperty(ColorPropId);
            ringMr.sharedMaterial = ringMaterial;

            ApplyStyleVisibility();
        }

        private void ApplyStyleVisibility()
        {
            if (!visualsBuilt)
                return;

            if (pillarObject != null)
                pillarObject.SetActive(true);
        }

        private static void SetMaterialColor(Material mat, bool hasColorProp, Color c)
        {
            if (hasColorProp)
                mat.SetColor(ColorPropId, c);
            else
                mat.color = c;
        }

        private void OnDestroy()
        {
            DestroySafe(pillarMesh);
            DestroySafe(pillarMaterial);
            DestroySafe(ringMesh);
            DestroySafe(ringMaterial);
            DestroySafe(ringTexture);
        }

        private static void DestroySafe(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        private static Mesh CreateGradientCylinderMesh(int segments)
        {
            var mesh = new Mesh { name = "AimAssistPillarMesh" };
            int ringVerts = segments + 1;
            float[] heights = { 0.0f, 0.22f, 0.65f, 1.0f };
            float[] alphas = { 0.15f, 1.0f, 0.35f, 0.0f };
            float[] radii = { 1.0f, 0.92f, 0.80f, 0.72f };

            int vertCount = heights.Length * ringVerts;
            var verts = new Vector3[vertCount];
            var colors = new Color[vertCount];
            var uvs = new Vector2[vertCount];

            for (int r = 0; r < heights.Length; r++)
            {
                float y = heights[r];
                float a = alphas[r];
                float rad = radii[r];

                for (int s = 0; s <= segments; s++)
                {
                    float u = (float)s / segments;
                    float angle = u * Mathf.PI * 2f;
                    int idx = r * ringVerts + s;
                    verts[idx] = new Vector3(Mathf.Cos(angle) * rad, y, Mathf.Sin(angle) * rad);
                    colors[idx] = new Color(1f, 1f, 1f, a);
                    uvs[idx] = new Vector2(u, y);
                }
            }

            int quadCount = (heights.Length - 1) * segments;
            var tris = new int[quadCount * 6];
            int t = 0;
            for (int r = 0; r < heights.Length - 1; r++)
            {
                for (int s = 0; s < segments; s++)
                {
                    int bl = r * ringVerts + s;
                    int br = bl + 1;
                    int tl = (r + 1) * ringVerts + s;
                    int tr = tl + 1;

                    tris[t++] = bl;
                    tris[t++] = tl;
                    tris[t++] = br;
                    tris[t++] = br;
                    tris[t++] = tl;
                    tris[t++] = tr;
                }
            }

            mesh.vertices = verts;
            mesh.colors = colors;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh CreateFlatQuadMesh(float size)
        {
            var mesh = new Mesh { name = "AimAssistRingQuad" };
            float h = size * 0.5f;
            mesh.vertices = new[]
            {
                new Vector3(-h, 0f, -h),
                new Vector3( h, 0f, -h),
                new Vector3(-h, 0f,  h),
                new Vector3( h, 0f,  h)
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f)
            };
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            mesh.RecalculateNormals();
            return mesh;
        }

        private static Texture2D GenerateRingTexture()
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / (size - 1) * 2f - 1f;
                    float v = (float)y / (size - 1) * 2f - 1f;
                    float dist = Mathf.Sqrt(u * u + v * v);
                    float alpha = Mathf.Clamp01((dist - 0.74f) / 0.06f) * Mathf.Clamp01((1.0f - dist) / 0.06f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }

            tex.Apply();
            return tex;
        }
    }
}
