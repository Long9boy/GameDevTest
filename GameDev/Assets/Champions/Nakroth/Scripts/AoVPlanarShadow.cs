using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Nakroth15010
{
    /// <summary>
    /// Renders authentic Arena of Valor (Lien Quan Mobile) flat 2D Planar Projected Shadows
    /// with Stencil anti-double-blending and automatic Terrain/Ground height tracking.
    /// Creates lightweight GPU-skinned shadow proxy renderers (HideAndDontSave) without altering
    /// any URP Lit character materials, and optionally disables jagged 3D shadow-map casting.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class AoVPlanarShadow : MonoBehaviour
    {
        [Header("2D Shadow Material")]
        public Material planarShadowMaterial;

        [Header("AoV 2D Shadow Appearance")]
        public Color shadowColor = new Color(0.03f, 0.05f, 0.11f, 0.46f);
        [Tooltip("Fixed AoV MOBA light direction (upper-left -> lower-right shadow). Ignored if Follow Main Light is enabled.")]
        public Vector3 fixedLightDirection = new Vector3(0.50f, -1.0f, -0.32f);
        [Tooltip("If enabled, uses RenderSettings.sun (Directional Light) forward direction instead of fixed AoV angle.")]
        public bool useMainLightDirection = false;
        [Range(0.002f, 0.08f)] public float groundBias = 0.015f;
        [Range(0f, 0.25f)] public float falloffStrength = 0.045f;

        [Header("Ground Tracking")]
        [Tooltip("Raycast downward to keep 2D shadow flat on the Terrain/Floor even during high jumps (Skill Q).")]
        public bool raycastGround = true;
        [Tooltip("Conform flat shadow plane slightly to terrain slopes (clamped to max 25 deg).")]
        public bool conformToSlope = false;
        public LayerMask groundLayers = ~0;
        public float manualGroundOffset = 0f;

        [Header("3D Shadow Map Control")]
        [Tooltip("Turn off Unity's real-time 3D shadow map casting on hero meshes so only crisp AoV 2D planar shadow renders.")]
        public bool disable3DShadowCasting = true;

        private struct ShadowProxyPair
        {
            public Renderer source;
            public Renderer proxy;
            public ShadowCastingMode originalCastMode;
            public bool originalReceiveShadows;
        }

        private static readonly int PropShadowColor = Shader.PropertyToID("_ShadowColor");
        private static readonly int PropShadowPlane = Shader.PropertyToID("_ShadowPlane");
        private static readonly int PropShadowLightDir = Shader.PropertyToID("_ShadowLightDir");
        private static readonly int PropShadowOriginWS = Shader.PropertyToID("_ShadowOriginWS");
        private static readonly int PropGroundBias = Shader.PropertyToID("_GroundBias");
        private static readonly int PropFalloffStrength = Shader.PropertyToID("_FalloffStrength");

        private readonly List<ShadowProxyPair> _proxies = new List<ShadowProxyPair>();
        private GameObject _proxyContainer;
        private Material _runtimeMat;
        private MaterialPropertyBlock _mpb;
        private RaycastHit[] _hitBuffer = new RaycastHit[16];

        private Vector3 _currentPlaneNormal = Vector3.up;
        private float _currentPlaneY;
        private bool _hasGroundSample;

        private bool IsEditorHiddenClone()
        {
            if (!gameObject.scene.IsValid()) return true;
            if ((gameObject.hideFlags & (HideFlags.HideInHierarchy | HideFlags.DontSaveInEditor)) != 0) return true;
            return false;
        }

        private void OnEnable()
        {
            if (IsEditorHiddenClone()) return;
            _mpb = new MaterialPropertyBlock();
            _hasGroundSample = false;
            RebuildProxies();
            UpdateShadowVisuals();
        }

        private void OnDisable()
        {
            CleanupProxies();
        }

        private void OnDestroy()
        {
            CleanupProxies();
            if (_runtimeMat != null)
            {
                if (Application.isPlaying) Destroy(_runtimeMat);
                else DestroyImmediate(_runtimeMat);
                _runtimeMat = null;
            }
        }

        [ContextMenu("Rebuild 2D Planar Shadow Proxies")]
        public void RebuildProxies()
        {
            CleanupProxies();
            if (IsEditorHiddenClone()) return;

            Material mat = ResolveShadowMaterial();
            if (mat == null) return;

            // Keep proxy container at scene root (parent = null, HideAndDontSave) so this character's
            // Transform hierarchy stays 100% unmodified for UMotion and other rigging tools!
            _proxyContainer = new GameObject("__AoV_2DPlanarShadowProxies");
            _proxyContainer.hideFlags = HideFlags.HideAndDontSave;
#if UNITY_EDITOR
            SceneVisibilityManager.instance.DisablePicking(_proxyContainer, true);
#endif

            // Collect solid hero/weapon SkinnedMeshRenderers from this character AND decoupled Show visual if present
            List<SkinnedMeshRenderer> smrList = new List<SkinnedMeshRenderer>(GetComponentsInChildren<SkinnedMeshRenderer>(true));
            AoVShowBattleModelDriver showDriver = GetComponent<AoVShowBattleModelDriver>();
            if (showDriver != null && showDriver.ShowVisualInstance != null)
            {
                smrList.AddRange(showDriver.ShowVisualInstance.GetComponentsInChildren<SkinnedMeshRenderer>(true));
            }

            for (int i = 0; i < smrList.Count; i++)
            {
                SkinnedMeshRenderer src = smrList[i];
                if (!ShouldCastPlanarShadow(src)) continue;

                GameObject proxyGo = new GameObject("Shadow2D_" + src.name);
                proxyGo.hideFlags = HideFlags.HideAndDontSave;
                proxyGo.layer = src.gameObject.layer;
                proxyGo.transform.SetParent(_proxyContainer.transform, false);
                proxyGo.transform.SetPositionAndRotation(src.transform.position, src.transform.rotation);

                SkinnedMeshRenderer proxy = proxyGo.AddComponent<SkinnedMeshRenderer>();
                proxy.sharedMesh = src.sharedMesh;
                proxy.bones = src.bones;
                proxy.rootBone = src.rootBone;
                proxy.quality = src.quality;
                proxy.updateWhenOffscreen = true;
                proxy.shadowCastingMode = ShadowCastingMode.Off;
                proxy.receiveShadows = false;
                proxy.lightProbeUsage = LightProbeUsage.Off;
                proxy.reflectionProbeUsage = ReflectionProbeUsage.Off;
                proxy.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

                int subCount = src.sharedMesh != null ? Mathf.Max(1, src.sharedMesh.subMeshCount) : 1;
                Material[] mats = new Material[subCount];
                for (int s = 0; s < subCount; s++) mats[s] = mat;
                proxy.sharedMaterials = mats;

                ShadowProxyPair pair = new ShadowProxyPair
                {
                    source = src,
                    proxy = proxy,
                    originalCastMode = src.shadowCastingMode,
                    originalReceiveShadows = src.receiveShadows
                };

                if (disable3DShadowCasting)
                {
                    src.shadowCastingMode = ShadowCastingMode.Off;
                    src.receiveShadows = false;
                }

                proxy.enabled = src.enabled && src.gameObject.activeInHierarchy;
                _proxies.Add(pair);
            }
        }

        private bool ShouldCastPlanarShadow(SkinnedMeshRenderer smr)
        {
            if (smr == null || smr.sharedMesh == null) return false;

            string n = smr.gameObject.name.ToLowerInvariant();
            // Skip shadow proxies themselves, VFX overlays, flame meshes, cyber wireframe/base/line layers, and ghost stand (Tishen) VFX
            if (n.StartsWith("shadow2d_") || n.Contains("shadow2d")
                || n.StartsWith("ef_") || n.EndsWith("_ef") || n.Contains("weapon_ef") || n.Contains("tishen")
                || n == "line" || n == "base" || n == "weapon_base" || n == "weapon_line")
            {
                return false;
            }
            // Skip disabled Show cutscene motorcycle when Show visual is embedded inside Battle Hero
            if (!smr.gameObject.activeInHierarchy && (n == "dissolve" || n.Contains("motuo")))
                return false;

            Material firstMat = smr.sharedMaterial;
            if (firstMat == null) return false;
            if (firstMat.name == "Default-Material") return false;

            // Skip transparent/VFX shaders (queue >= 2500 or AoV VFX shaders)
            if (firstMat.renderQueue >= 2500) return false;
            if (firstMat.shader != null && firstMat.shader.name.Contains("VFX")) return false;

            return true;
        }

        private Material ResolveShadowMaterial()
        {
            if (planarShadowMaterial != null)
                return planarShadowMaterial;

            if (_runtimeMat == null)
            {
                Shader sh = Shader.Find("AoV/HDRP PlanarShadow") ?? Shader.Find("AoV/URP PlanarShadow");
                if (sh != null)
                {
                    _runtimeMat = new Material(sh);
                    _runtimeMat.hideFlags = HideFlags.HideAndDontSave;
                }
            }
            return _runtimeMat;
        }

        private bool _forceHidden;

        public void SetShadowHidden(bool hidden)
        {
            _forceHidden = hidden;
            for (int i = 0; i < _proxies.Count; i++)
            {
                if (_proxies[i].proxy != null)
                {
                    if (hidden)
                        _proxies[i].proxy.enabled = false;
                }
            }
        }

        private void LateUpdate()
        {
            if (IsEditorHiddenClone()) return;
            if (_forceHidden)
            {
                for (int i = 0; i < _proxies.Count; i++)
                {
                    if (_proxies[i].proxy != null && _proxies[i].proxy.enabled)
                        _proxies[i].proxy.enabled = false;
                }
                return;
            }
            if (_proxies.Count == 0 && ResolveShadowMaterial() != null)
            {
                RebuildProxies();
            }
            UpdateShadowVisuals();
        }

        private void UpdateShadowVisuals()
        {
            if (_proxies.Count == 0) return;

            SampleGroundPlane(out Vector3 planeNormal, out float planeY);
            Vector3 groundOrigin = new Vector3(transform.position.x, planeY, transform.position.z);
            float planeD = Vector3.Dot(planeNormal, groundOrigin);

            Vector3 lightDir = fixedLightDirection;
            if (useMainLightDirection && RenderSettings.sun != null)
            {
                lightDir = RenderSettings.sun.transform.forward;
            }
            if (lightDir.y > -0.25f)
            {
                lightDir.y = -0.25f;
            }
            lightDir.Normalize();

            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            _mpb.SetColor(PropShadowColor, shadowColor);
            _mpb.SetVector(PropShadowPlane, new Vector4(planeNormal.x, planeNormal.y, planeNormal.z, planeD));
            _mpb.SetVector(PropShadowLightDir, new Vector4(lightDir.x, lightDir.y, lightDir.z, 0f));
            _mpb.SetVector(PropShadowOriginWS, new Vector4(groundOrigin.x, groundOrigin.y, groundOrigin.z, 0f));
            _mpb.SetFloat(PropGroundBias, groundBias);
            _mpb.SetFloat(PropFalloffStrength, falloffStrength);

#if UNITY_EDITOR
            bool ownerHidden = !Application.isPlaying && SceneVisibilityManager.instance.IsHidden(gameObject);
#else
            bool ownerHidden = false;
#endif

            for (int i = 0; i < _proxies.Count; i++)
            {
                ShadowProxyPair pair = _proxies[i];
                if (pair.source == null || pair.proxy == null) continue;

                bool visible = !ownerHidden && pair.source.enabled && pair.source.gameObject.activeInHierarchy;
                pair.proxy.enabled = visible;

                if (disable3DShadowCasting && pair.source.shadowCastingMode != ShadowCastingMode.Off)
                {
                    pair.source.shadowCastingMode = ShadowCastingMode.Off;
                    pair.source.receiveShadows = false;
                }

                if (visible)
                {
                    pair.proxy.transform.SetPositionAndRotation(pair.source.transform.position, pair.source.transform.rotation);
                    pair.proxy.SetPropertyBlock(_mpb);
                }
            }
        }

        private void SampleGroundPlane(out Vector3 planeNormal, out float planeY)
        {
            planeNormal = Vector3.up;
            planeY = transform.position.y + manualGroundOffset;

            if (!raycastGround)
                return;

            Vector3 rayOrigin = transform.position + Vector3.up * 2.5f;
            int hitCount = Physics.RaycastNonAlloc(rayOrigin, Vector3.down, _hitBuffer, 25f, groundLayers, QueryTriggerInteraction.Ignore);

            float bestY = float.NegativeInfinity;
            Vector3 bestNormal = Vector3.up;
            bool found = false;

            for (int i = 0; i < hitCount; i++)
            {
                Collider col = _hitBuffer[i].collider;
                if (col == null) continue;
                // Ignore any collider belonging to this hero hierarchy (CharacterController, bone colliders, etc.)
                if (col.transform == transform || col.transform.IsChildOf(transform) || transform.IsChildOf(col.transform))
                    continue;

                float hy = _hitBuffer[i].point.y;
                if (hy <= transform.position.y + 0.6f && hy > bestY)
                {
                    bestY = hy;
                    bestNormal = _hitBuffer[i].normal;
                    found = true;
                }
            }

            if (found)
            {
                planeY = bestY + manualGroundOffset;
                if (conformToSlope)
                {
                    // Clamp slope normal within 25 degrees of vertical so shadow stays clean
                    float angle = Vector3.Angle(Vector3.up, bestNormal);
                    if (angle > 25f)
                        bestNormal = Vector3.Slerp(Vector3.up, bestNormal, 25f / angle);
                    planeNormal = bestNormal.normalized;
                }
                _currentPlaneY = planeY;
                _currentPlaneNormal = planeNormal;
                _hasGroundSample = true;
            }
            else if (_hasGroundSample)
            {
                planeY = _currentPlaneY;
                planeNormal = _currentPlaneNormal;
            }
        }

        private void CleanupProxies()
        {
            for (int i = 0; i < _proxies.Count; i++)
            {
                ShadowProxyPair pair = _proxies[i];
                if (pair.source != null && disable3DShadowCasting)
                {
                    pair.source.shadowCastingMode = pair.originalCastMode;
                    pair.source.receiveShadows = pair.originalReceiveShadows;
                }
                if (pair.proxy != null)
                {
                    if (Application.isPlaying) Destroy(pair.proxy.gameObject);
                    else DestroyImmediate(pair.proxy.gameObject);
                }
            }
            _proxies.Clear();

            if (_proxyContainer != null)
            {
                if (Application.isPlaying) Destroy(_proxyContainer);
                else DestroyImmediate(_proxyContainer);
                _proxyContainer = null;
            }

            // Sweep any legacy child shadow proxies left under transform from earlier versions
            Transform[] children = GetComponentsInChildren<Transform>(true);
            for (int i = children.Length - 1; i >= 0; i--)
            {
                Transform c = children[i];
                if (c == null || c == transform) continue;
                if (c.name == "__AoV_2DPlanarShadowProxies" || c.name.StartsWith("Shadow2D_"))
                {
                    if (Application.isPlaying) Destroy(c.gameObject);
                    else DestroyImmediate(c.gameObject);
                }
            }
        }
    }
}
