using System.Collections.Generic;
using UnityEngine;

namespace Nakroth15010
{
    /// <summary>
    /// Tracks real-time world-space swing velocity & rotational whip of a dual-ended weapon blade
    /// using 3 child anchor nodes (Tip_Left, Tip_Right, Edge_Center) with 2nd-order spring-damper physics,
    /// and drives vertex tail/edge deformation + UV flame turbulence in AoV/URP VFX WeaponFire.
    /// Attach under Bone_Weapon_L01 (EF_weap_swing_L) and Bone_Weapon_R01 (EF_weap_swing_R).
    /// </summary>
    [DisallowMultipleComponent]
    public class AoVWeaponFireSwingDeform : MonoBehaviour
    {
        [Header("Anchor Nodes (Left Tail, Right Tail, Outer Cutting Edge)")]
        public Transform tipLeftNode;
        public Transform tipRightNode;
        public Transform edgeCenterNode;
        [Tooltip("Auto-align anchor nodes to the exact Unity-imported mesh tip vertices on Awake.")]
        public bool autoSyncTipNodes = true;

        [Header("Target Fire Renderers (Auto-collected from parent bone if empty)")]
        public List<Renderer> fireRenderers = new List<Renderer>();

        [Header("Spring-Damper Whip Physics (Tail & Edge Deformation)")]
        [Range(30f, 300f)] public float springStiffness = 120f;
        [Range(4f, 40f)] public float springDamping = 14.5f;
        [Range(0.2f, 3.0f)] public float tipLagMultiplier = 1.45f;
        [Range(0.1f, 2.0f)] public float edgeLagMultiplier = 0.70f;
        [Tooltip("Maximum world-space bend of both outer tails as a fraction of blade radius.")]
        [Range(0.1f, 1.2f)] public float maxTipLagRatio = 0.48f;
        [Tooltip("Maximum world-space bend of the middle cutting edge as a fraction of blade radius.")]
        [Range(0.05f, 0.5f)] public float maxEdgeLagRatio = 0.12f;

        [Header("Dynamic Edge Flutter & Flame Flow Surge")]
        [Range(0f, 0.05f)] public float idleFlutterRatio = 0.013f;
        [Range(0f, 0.16f)] public float swingFlutterRatio = 0.068f;
        [Tooltip("Blade-radii per second needed to reach full swing intensity (1.0).")]
        [Range(1f, 20f)] public float swingSpeedReference = 5.0f;
        [Tooltip("Extra UV flame scroll multiplier during fast slashes.")]
        [Range(0f, 5f)] public float uvFlowSpeedBoost = 2.6f;

        private static readonly int PropSwingLagLeftWS = Shader.PropertyToID("_SwingLagLeftWS");
        private static readonly int PropSwingLagRightWS = Shader.PropertyToID("_SwingLagRightWS");
        private static readonly int PropSwingLagEdgeWS = Shader.PropertyToID("_SwingLagEdgeWS");
        private static readonly int PropSwingFlow = Shader.PropertyToID("_SwingFlow");

        private MaterialPropertyBlock _mpb;

        private Vector3 _springLeftPos;
        private Vector3 _springLeftVel;
        private Vector3 _springRightPos;
        private Vector3 _springRightVel;
        private Vector3 _springEdgePos;
        private Vector3 _springEdgeVel;

        private Vector3 _prevLeftTarget;
        private Vector3 _prevRightTarget;
        private Vector3 _prevEdgeTarget;

        private float _smoothedLeftSpeed;
        private float _smoothedRightSpeed;
        private float _smoothedIntensity;
        private float _accumulatedFlowTime;
        private bool _initialized;

        private void Awake()
        {
            _mpb = new MaterialPropertyBlock();
            CollectFireRenderers();
            EnsureAnchorNodes();
            if (autoSyncTipNodes)
                SyncAnchorNodesToMesh();
            ResetSprings();
        }

        private void OnEnable()
        {
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            if (fireRenderers == null || fireRenderers.Count == 0)
                CollectFireRenderers();
            EnsureAnchorNodes();
            ResetSprings();
        }

        private void OnDisable()
        {
            ClearPropertyBlocks();
        }

        private void CollectFireRenderers()
        {
            if (fireRenderers == null)
                fireRenderers = new List<Renderer>();

            // Keep any manually assigned valid renderers, then auto-find sibling weapon fire renderers under the weapon bone
            fireRenderers.RemoveAll(r => r == null);
            Transform boneRoot = transform.parent != null ? transform.parent : transform;
            MeshRenderer[] allRenderers = boneRoot.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < allRenderers.Length; i++)
            {
                MeshRenderer mr = allRenderers[i];
                if (mr == null || fireRenderers.Contains(mr)) continue;
                Material mat = mr.sharedMaterial;
                if (mat != null && mat.shader != null && mat.shader.name.Contains("WeaponFire"))
                {
                    fireRenderers.Add(mr);
                }
            }
        }

        private void EnsureAnchorNodes()
        {
            if (tipLeftNode == null)
            {
                Transform existing = transform.Find("Tip_Left");
                if (existing != null) tipLeftNode = existing;
                else
                {
                    GameObject go = new GameObject("Tip_Left");
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = new Vector3(-1.45f, 0f, 1.15f);
                    tipLeftNode = go.transform;
                }
            }
            if (tipRightNode == null)
            {
                Transform existing = transform.Find("Tip_Right");
                if (existing != null) tipRightNode = existing;
                else
                {
                    GameObject go = new GameObject("Tip_Right");
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = new Vector3(1.85f, 0f, 1.61f);
                    tipRightNode = go.transform;
                }
            }
            if (edgeCenterNode == null)
            {
                Transform existing = transform.Find("Edge_Center");
                if (existing != null) edgeCenterNode = existing;
                else
                {
                    GameObject go = new GameObject("Edge_Center");
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = new Vector3(0f, 0f, -0.10f);
                    edgeCenterNode = go.transform;
                }
            }
        }

        /// <summary>
        /// Aligns Tip_Left (U &lt; 0.5 max V), Tip_Right (U &gt;= 0.5 max V), and Edge_Center (low V)
        /// directly to the actual imported Unity weapon fire mesh vertices so left/right UV sides match 100%.
        /// </summary>
        [ContextMenu("Sync Anchor Nodes To Weapon Fire Mesh")]
        public void SyncAnchorNodesToMesh()
        {
            if (fireRenderers == null || fireRenderers.Count == 0)
                CollectFireRenderers();

            MeshFilter mf = null;
            for (int i = 0; i < fireRenderers.Count; i++)
            {
                if (fireRenderers[i] == null) continue;
                mf = fireRenderers[i].GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null) break;
            }

            if (mf == null || mf.sharedMesh == null) return;

            Mesh mesh = mf.sharedMesh;
            Vector3[] verts = mesh.vertices;
            Vector2[] uvs = mesh.uv;
            if (verts == null || uvs == null || verts.Length == 0 || uvs.Length != verts.Length)
                return;

            float bestLeftV = -1f;
            float bestRightV = -1f;
            Vector3 leftVert = Vector3.zero;
            Vector3 rightVert = Vector3.zero;
            Vector3 edgeAccum = Vector3.zero;
            int edgeCount = 0;

            for (int i = 0; i < verts.Length; i++)
            {
                Vector2 uv = uvs[i];
                if (uv.x < 0.5f)
                {
                    if (uv.y > bestLeftV)
                    {
                        bestLeftV = uv.y;
                        leftVert = verts[i];
                    }
                }
                else
                {
                    if (uv.y > bestRightV)
                    {
                        bestRightV = uv.y;
                        rightVert = verts[i];
                    }
                }

                if (uv.y >= 0.08f && uv.y <= 0.30f)
                {
                    edgeAccum += verts[i];
                    edgeCount++;
                }
            }

            Transform meshTf = mf.transform;
            if (bestLeftV > 0f && tipLeftNode != null)
            {
                Vector3 ws = meshTf.TransformPoint(leftVert);
                tipLeftNode.localPosition = transform.InverseTransformPoint(ws);
            }
            if (bestRightV > 0f && tipRightNode != null)
            {
                Vector3 ws = meshTf.TransformPoint(rightVert);
                tipRightNode.localPosition = transform.InverseTransformPoint(ws);
            }
            if (edgeCount > 0 && edgeCenterNode != null)
            {
                Vector3 ws = meshTf.TransformPoint(edgeAccum / edgeCount);
                edgeCenterNode.localPosition = transform.InverseTransformPoint(ws);
            }
        }

        public void ResetSprings()
        {
            if (tipLeftNode == null || tipRightNode == null || edgeCenterNode == null) return;
            _springLeftPos = _prevLeftTarget = tipLeftNode.position;
            _springRightPos = _prevRightTarget = tipRightNode.position;
            _springEdgePos = _prevEdgeTarget = edgeCenterNode.position;
            _springLeftVel = Vector3.zero;
            _springRightVel = Vector3.zero;
            _springEdgeVel = Vector3.zero;
            _smoothedLeftSpeed = 0f;
            _smoothedRightSpeed = 0f;
            _smoothedIntensity = 0f;
            _accumulatedFlowTime = Time.time;
            _initialized = true;
        }

        private void LateUpdate()
        {
            if (tipLeftNode == null || tipRightNode == null || edgeCenterNode == null)
                return;
            if (!_initialized)
                ResetSprings();

            float dt = Time.deltaTime;
            if (dt <= 0.00001f) return;
            dt = Mathf.Min(dt, 0.05f);

            Vector3 targetLeft = tipLeftNode.position;
            Vector3 targetRight = tipRightNode.position;
            Vector3 targetEdge = edgeCenterNode.position;

            // Scale-invariant weapon radius measured directly in world space
            float leftSpan = Vector3.Distance(targetEdge, targetLeft);
            float rightSpan = Vector3.Distance(targetEdge, targetRight);
            float bladeRadius = Mathf.Max(0.15f, (leftSpan + rightSpan) * 0.5f);

            // Detect teleport / huge discontinuity (> 5x blade radius in a single frame) and snap cleanly
            float edgeJump = Vector3.Distance(targetEdge, _prevEdgeTarget);
            if (edgeJump > bladeRadius * 5.0f)
            {
                ResetSprings();
                return;
            }

            // Compute instantaneous tip speeds (in blade-radii per second) for swing intensity & edge flutter
            float instLeftSpeed = Vector3.Distance(targetLeft, _prevLeftTarget) / (dt * bladeRadius);
            float instRightSpeed = Vector3.Distance(targetRight, _prevRightTarget) / (dt * bladeRadius);
            float instEdgeSpeed = edgeJump / (dt * bladeRadius);

            _prevLeftTarget = targetLeft;
            _prevRightTarget = targetRight;
            _prevEdgeTarget = targetEdge;

            // Step 2nd-order critically/under-damped spring-damper for juicy trailing follow-through & whip-back
            StepSpring(ref _springLeftPos, ref _springLeftVel, targetLeft, springStiffness, springDamping, dt);
            StepSpring(ref _springRightPos, ref _springRightVel, targetRight, springStiffness, springDamping, dt);
            StepSpring(ref _springEdgePos, ref _springEdgeVel, targetEdge, springStiffness * 1.45f, springDamping * 1.25f, dt);

            // Raw trailing displacement vectors (point from current blade target back to lagging spring)
            Vector3 rawLagLeft = (_springLeftPos - targetLeft) * tipLagMultiplier;
            Vector3 rawLagRight = (_springRightPos - targetRight) * tipLagMultiplier;
            Vector3 rawLagEdge = (_springEdgePos - targetEdge) * edgeLagMultiplier;

            // Soft hyperbolic saturation so fast dashes/slashes stretch dramatically without ever exploding or detaching
            float maxTipLag = bladeRadius * maxTipLagRatio;
            float maxEdgeLag = bladeRadius * maxEdgeLagRatio;
            Vector3 lagLeft = SoftClampVector(rawLagLeft, maxTipLag);
            Vector3 lagRight = SoftClampVector(rawLagRight, maxTipLag);
            Vector3 lagEdge = SoftClampVector(rawLagEdge, maxEdgeLag);

            // Keep spring positions within soft outer tether so recovery after a massive dash is snappy
            float tether = bladeRadius * 1.6f;
            if ((_springLeftPos - targetLeft).sqrMagnitude > tether * tether)
                _springLeftPos = targetLeft + (_springLeftPos - targetLeft).normalized * tether;
            if ((_springRightPos - targetRight).sqrMagnitude > tether * tether)
                _springRightPos = targetRight + (_springRightPos - targetRight).normalized * tether;
            if ((_springEdgePos - targetEdge).sqrMagnitude > tether * tether * 0.5f)
                _springEdgePos = targetEdge + (_springEdgePos - targetEdge).normalized * (tether * 0.7f);

            // Smooth normalized swing speeds (fast attack rise, smooth fluid decay)
            float normLeft = Mathf.Clamp01(instLeftSpeed / Mathf.Max(0.5f, swingSpeedReference));
            float normRight = Mathf.Clamp01(instRightSpeed / Mathf.Max(0.5f, swingSpeedReference));
            float normPeak = Mathf.Max(Mathf.Max(normLeft, normRight), Mathf.Clamp01(instEdgeSpeed / Mathf.Max(0.5f, swingSpeedReference)));

            // Include residual spring-lag energy so whip-back bounce keeps fluttering even right after slash stops
            float lagEnergyLeft = Mathf.Clamp01(lagLeft.magnitude / Mathf.Max(0.01f, maxTipLag * 0.65f));
            float lagEnergyRight = Mathf.Clamp01(lagRight.magnitude / Mathf.Max(0.01f, maxTipLag * 0.65f));

            float targetLeft01 = Mathf.Max(normLeft, lagEnergyLeft * 0.85f);
            float targetRight01 = Mathf.Max(normRight, lagEnergyRight * 0.85f);
            float targetPeak01 = Mathf.Max(normPeak, Mathf.Max(lagEnergyLeft, lagEnergyRight) * 0.85f);

            float riseRate = 18f;
            float decayRate = 6.5f;
            _smoothedLeftSpeed = Mathf.Lerp(_smoothedLeftSpeed, targetLeft01, 1f - Mathf.Exp(-(targetLeft01 > _smoothedLeftSpeed ? riseRate : decayRate) * dt));
            _smoothedRightSpeed = Mathf.Lerp(_smoothedRightSpeed, targetRight01, 1f - Mathf.Exp(-(targetRight01 > _smoothedRightSpeed ? riseRate : decayRate) * dt));
            _smoothedIntensity = Mathf.Lerp(_smoothedIntensity, targetPeak01, 1f - Mathf.Exp(-(targetPeak01 > _smoothedIntensity ? riseRate : decayRate) * dt));

            // Monotonically integrated flow phase so UV fire speeds up during swings without ever reversing when slowing down
            _accumulatedFlowTime += dt * (1.0f + _smoothedIntensity * uvFlowSpeedBoost);

            float flutterAmpWS = bladeRadius * Mathf.Lerp(idleFlutterRatio, swingFlutterRatio, _smoothedIntensity);

            // Apply MaterialPropertyBlock to all blade fire renderers (Form 1 Blue & Form 2 Empowered Red)
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            _mpb.SetVector(PropSwingLagLeftWS, new Vector4(lagLeft.x, lagLeft.y, lagLeft.z, _smoothedLeftSpeed));
            _mpb.SetVector(PropSwingLagRightWS, new Vector4(lagRight.x, lagRight.y, lagRight.z, _smoothedRightSpeed));
            _mpb.SetVector(PropSwingLagEdgeWS, new Vector4(lagEdge.x, lagEdge.y, lagEdge.z, _smoothedIntensity));
            _mpb.SetVector(PropSwingFlow, new Vector4(_smoothedIntensity, _accumulatedFlowTime, flutterAmpWS, 1.0f));

            for (int i = 0; i < fireRenderers.Count; i++)
            {
                Renderer r = fireRenderers[i];
                if (r != null)
                {
                    r.SetPropertyBlock(_mpb);
                }
            }
        }

        private static void StepSpring(ref Vector3 pos, ref Vector3 vel, Vector3 target, float stiffness, float damping, float dt)
        {
            // Semi-implicit Euler sub-stepped twice for unconditional stability at any framerate
            float halfDt = dt * 0.5f;
            for (int s = 0; s < 2; s++)
            {
                Vector3 force = (target - pos) * stiffness - vel * damping;
                vel += force * halfDt;
                pos += vel * halfDt;
            }
        }

        private static Vector3 SoftClampVector(Vector3 v, float maxLength)
        {
            float mag = v.magnitude;
            if (mag <= 0.00001f || maxLength <= 0.00001f) return Vector3.zero;
            float clamped = maxLength * (mag / (mag + maxLength));
            return v * (clamped / mag);
        }

        private void ClearPropertyBlocks()
        {
            if (fireRenderers == null) return;
            for (int i = 0; i < fireRenderers.Count; i++)
            {
                if (fireRenderers[i] != null)
                    fireRenderers[i].SetPropertyBlock(null);
            }
        }

        private void OnDrawGizmosSelected()
        {
            if (tipLeftNode != null)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawWireSphere(tipLeftNode.position, 0.06f);
                if (Application.isPlaying && _initialized)
                {
                    Gizmos.color = Color.blue;
                    Gizmos.DrawLine(tipLeftNode.position, _springLeftPos);
                    Gizmos.DrawSphere(_springLeftPos, 0.045f);
                }
            }
            if (tipRightNode != null)
            {
                Gizmos.color = Color.magenta;
                Gizmos.DrawWireSphere(tipRightNode.position, 0.06f);
                if (Application.isPlaying && _initialized)
                {
                    Gizmos.color = Color.red;
                    Gizmos.DrawLine(tipRightNode.position, _springRightPos);
                    Gizmos.DrawSphere(_springRightPos, 0.045f);
                }
            }
            if (edgeCenterNode != null)
            {
                Gizmos.color = Color.yellow;
                Gizmos.DrawWireSphere(edgeCenterNode.position, 0.05f);
            }
        }
    }
}
