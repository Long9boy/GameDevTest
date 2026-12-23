using System;
using UnityEngine;
using UnityEngine.Rendering;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Game.Entity.Player
{
    public enum SkillAimMode
    {
        None = 0,
        GroundCircle = 1,
        DirectionArrow = 2
    }

    public enum SkillAimPollResult
    {
        Inactive = 0,
        Aiming = 1,
        ReleasedCast = 2,
        Cancelled = 3
    }

    /// <summary>
    /// Hệ thống ngắm kỹ năng định hướng / chọn vị trí dùng chung cho mọi tướng:
    /// - GroundCircle: giữ phím hiện vòng tròn mặt đất đúng bán kính chiêu + vòng tầm tối đa; di chuột di chuyển vòng trên mặt đất (không quay camera).
    /// - DirectionArrow: giữ phím hiện mũi tên chỉ hướng kiểu AoV trên mặt đất; di chuột xoay hướng mũi tên 360° (không quay camera).
    /// - Hỗ trợ ghim mục tiêu ban đầu theo PlayerAimAssist và cho phép người chơi di chuột tự do ra chỗ khác.
    /// - Bấm chuột phải (RMB) để hủy ngay lập tức, sau đó thả phím kỹ năng sẽ không tung chiêu.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SkillAimController : MonoBehaviour
    {
        [Header("Shader & Colors")]
        [SerializeField] private Shader indicatorShader;
        [SerializeField] private Color primaryCyanColor = new Color(0.14f, 1.52f, 2.25f, 0.96f);
        [SerializeField] private Color fillCyanColor = new Color(0.06f, 0.85f, 1.50f, 0.28f);
        [SerializeField] private Color rangeRingColor = new Color(0.18f, 1.25f, 1.95f, 0.72f);
        [SerializeField] private Color rangeFillColor = new Color(0.05f, 0.65f, 1.25f, 0.14f);

        [Header("Aim Controls")]
        [Tooltip("Độ nhạy di chuyển vòng tròn mục tiêu theo delta chuột (mét / pixel trước khi nhân nhạy chuột).")]
        [SerializeField, Min(0.002f)] private float groundMoveSensitivity = 0.022f;

        [Tooltip("Độ nhạy xoay mũi tên chỉ hướng bằng vector con trỏ ảo (mét / pixel).")]
        [SerializeField, Min(0.002f)] private float arrowSteerSensitivity = 0.018f;

        [Tooltip("Ngưỡng di chuyển chuột tích lũy (pixel) để tách khỏi ghim AimAssist sang điều khiển tự do.")]
        [SerializeField, Min(1f)] private float manualOverridePixelThreshold = 14f;

        [Tooltip("Khoảng cộng thêm vào tầm tối đa khi tìm mục tiêu ghim AimAssist ban đầu.")]
        [SerializeField, Min(0f)] private float aimAssistSnapRangeBonus = 2.5f;

        [Header("Ground Conformance")]
        [SerializeField] private LayerMask groundLayerMask = ~0;
        [SerializeField, Range(0.03f, 0.35f)] private float groundHeightOffset = 0.10f;
        [SerializeField, Range(0.5f, 8f)] private float groundProbeUpHeight = 3.5f;
        [SerializeField, Range(2f, 20f)] private float groundProbeDownDistance = 12f;

        private static readonly int PropColor = Shader.PropertyToID("_Color");
        private static readonly int PropFillColor = Shader.PropertyToID("_FillColor");
        private static readonly int PropShapeMode = Shader.PropertyToID("_ShapeMode");
        private static readonly int PropOpacity = Shader.PropertyToID("_Opacity");
        private static readonly int PropAspect = Shader.PropertyToID("_Aspect");

        private static readonly RaycastHit[] GroundHitBuffer = new RaycastHit[12];

        private SkillAimMode _mode = SkillAimMode.None;
        private KeyCode _activeKey = KeyCode.None;
        private KeyCode _cancelledKeyWaitingRelease = KeyCode.None;
        private int _wasCancelledFrame = -100;

        private Camera _aimCamera;
        private ThirdPersonOrbitCamera _lockedOrbitCamera;
        private PlayerAimAssist _aimAssist;

        private float _maxRange = 5f;
        private float _impactRadius = 2.5f;
        private float _arrowWidth = 2.0f;
        private float _arrowLength = 5.0f;

        private Vector3 _localOffsetXZ; // For GroundCircle: offset from caster on XZ plane
        private Vector3 _aimDirectionXZ = Vector3.forward; // For DirectionArrow: unit XZ vector
        private Vector3 _virtualArrowStickXZ = Vector3.forward; // Virtual cursor vector for natural 360 steering
        private IAimAssistTarget _snappedTarget;
        private bool _manualOverrideActive;
        private float _accumulatedMousePixels;

        private GameObject _visualRoot;
        private MeshFilter _circleFilter;
        private MeshRenderer _circleRenderer;
        private Mesh _circleMesh;
        private Material _circleMaterial;
        private Vector3[] _circleVerts;

        private MeshFilter _rangeFilter;
        private MeshRenderer _rangeRenderer;
        private Mesh _rangeMesh;
        private Material _rangeMaterial;
        private Vector3[] _rangeVerts;

        private MeshFilter _arrowFilter;
        private MeshRenderer _arrowRenderer;
        private Mesh _arrowMesh;
        private Material _arrowMaterial;
        private Vector3[] _arrowVerts;

        private const int CircleGridRes = 10;
        private const int RangeGridRes = 12;
        private const int ArrowGridX = 6;
        private const int ArrowGridZ = 12;

        public bool IsAiming => _mode != SkillAimMode.None;
        public SkillAimMode CurrentMode => _mode;
        public KeyCode ActiveKey => _activeKey;
        public bool WasCancelledThisFrame => _wasCancelledFrame == Time.frameCount;
        public Vector3 CurrentTargetWorldPosition => ComputeCurrentTargetWorldPosition();
        public Vector3 CurrentAimDirection => _aimDirectionXZ.sqrMagnitude > 0.0001f ? _aimDirectionXZ.normalized : PlanarForward();

        private void Awake()
        {
            if (_aimAssist == null)
                _aimAssist = GetComponent<PlayerAimAssist>();
        }

        private void OnDisable()
        {
            CancelAim(markCancelledKeyWaitRelease: false);
            _cancelledKeyWaitingRelease = KeyCode.None;
        }

        private void OnDestroy()
        {
            ReleaseCameraLock();
            DestroyVisuals();
        }

        /// <summary>Kiểm tra xem phím này có đang bị hủy bởi chuột phải và chờ người chơi thả tay hay không.</summary>
        public bool IsKeyAwaitingReleaseAfterCancel(KeyCode key)
        {
            if (_cancelledKeyWaitingRelease == KeyCode.None || _cancelledKeyWaitingRelease != key)
                return false;

            if (!IsKeyHeld(key))
            {
                _cancelledKeyWaitingRelease = KeyCode.None;
                return false;
            }

            return true;
        }

        /// <summary>Xóa trạng thái chờ thả phím sau khi hủy (khi phím đã được thả).</summary>
        public void TickCancelledKeyRelease()
        {
            if (_cancelledKeyWaitingRelease != KeyCode.None && !IsKeyHeld(_cancelledKeyWaitingRelease))
            {
                _cancelledKeyWaitingRelease = KeyCode.None;
            }
        }

        /// <summary>Bắt đầu giữ phím ngắm chiêu chọn vị trí hình tròn (GroundCircle).</summary>
        public void BeginGroundCircleAim(
            KeyCode key,
            float maxRange,
            float impactRadius,
            Camera cam,
            PlayerAimAssist aimAssist = null)
        {
            BeginAimInternal(
                key,
                SkillAimMode.GroundCircle,
                maxRange,
                impactRadius,
                arrowWidth: impactRadius * 2f,
                arrowLength: maxRange,
                cam,
                aimAssist);
        }

        /// <summary>Bắt đầu giữ phím ngắm chiêu định hướng mũi tên (DirectionArrow).</summary>
        public void BeginDirectionArrowAim(
            KeyCode key,
            float arrowLength,
            float arrowWidth,
            Camera cam,
            PlayerAimAssist aimAssist = null)
        {
            BeginAimInternal(
                key,
                SkillAimMode.DirectionArrow,
                maxRange: arrowLength,
                impactRadius: arrowWidth * 0.5f,
                arrowWidth: arrowWidth,
                arrowLength: arrowLength,
                cam,
                aimAssist);
        }

        private void BeginAimInternal(
            KeyCode key,
            SkillAimMode mode,
            float maxRange,
            float impactRadius,
            float arrowWidth,
            float arrowLength,
            Camera cam,
            PlayerAimAssist aimAssist)
        {
            CancelAim(markCancelledKeyWaitRelease: false);
            _cancelledKeyWaitingRelease = KeyCode.None;

            _mode = mode;
            _activeKey = key;
            _maxRange = Mathf.Max(0.5f, maxRange);
            _impactRadius = Mathf.Max(0.4f, impactRadius);
            _arrowWidth = Mathf.Max(0.5f, arrowWidth);
            _arrowLength = Mathf.Max(0.8f, arrowLength);
            _aimCamera = cam != null ? cam : Camera.main;
            _aimAssist = aimAssist != null ? aimAssist : GetComponent<PlayerAimAssist>();

            _manualOverrideActive = false;
            _accumulatedMousePixels = 0f;
            _snappedTarget = null;

            Vector3 defaultDir = GetCameraPlanarForward(_aimCamera);
            _aimDirectionXZ = defaultDir;
            _virtualArrowStickXZ = defaultDir * 1.6f;
            _localOffsetXZ = defaultDir * Mathf.Min(_maxRange * 0.65f, _maxRange);

            if (_aimAssist != null
                && _aimAssist.TryResolveSkillAimSnapTarget(_maxRange + aimAssistSnapRangeBonus, _aimCamera, out IAimAssistTarget snap)
                && snap != null && snap.TargetTransform != null)
            {
                _snappedTarget = snap;
                ApplySnapTarget();
            }

            AcquireCameraLock();
            EnsureVisuals();
            ShowVisualsForCurrentMode();
            UpdateVisualGeometry();
        }

        /// <summary>
        /// Cập nhật trạng thái ngắm chiêu mỗi frame:
        /// - Trả về Aiming khi đang giữ phím ngắm.
        /// - Trả về ReleasedCast khi người chơi thả phím (kèm tọa độ và hướng ngắm cuối cùng).
        /// - Trả về Cancelled khi người chơi bấm chuột phải để hủy.
        /// </summary>
        public SkillAimPollResult UpdateAim(float dt, out Vector3 targetWorldPosition, out Vector3 aimDirection)
        {
            targetWorldPosition = ComputeCurrentTargetWorldPosition();
            aimDirection = CurrentAimDirection;

            if (_mode == SkillAimMode.None)
            {
                TickCancelledKeyRelease();
                return SkillAimPollResult.Inactive;
            }

            // Chuột phải (RMB) hủy ngắm chiêu ngay lập tức
            if (WasRightMousePressedThisFrame())
            {
                CancelAim(markCancelledKeyWaitRelease: true);
                targetWorldPosition = transform.position;
                aimDirection = PlanarForward();
                return SkillAimPollResult.Cancelled;
            }

            // Kiểm tra phím có được thả trong frame này không
            bool keyStillHeld = IsKeyHeld(_activeKey);
            bool keyReleased = WasKeyReleasedThisFrame(_activeKey) || !keyStillHeld;

            // Đọc delta chuột để điều khiển vòng tròn hoặc xoay mũi tên
            Vector2 mouseDelta = ReadMouseDelta();
            float deltaMag = mouseDelta.magnitude;
            if (deltaMag > 0.01f)
            {
                _accumulatedMousePixels += deltaMag;
                if (!_manualOverrideActive && _accumulatedMousePixels >= manualOverridePixelThreshold)
                {
                    _manualOverrideActive = true;
                    _snappedTarget = null;
                }
            }

            if (!_manualOverrideActive && IsTargetAlive(_snappedTarget))
            {
                ApplySnapTarget();
            }
            else if (deltaMag > 0.001f)
            {
                ApplyMouseSteering(mouseDelta);
            }

            targetWorldPosition = ComputeCurrentTargetWorldPosition();
            aimDirection = CurrentAimDirection;

            if (keyReleased)
            {
                StopVisualsAndUnlock();
                _mode = SkillAimMode.None;
                _activeKey = KeyCode.None;
                _snappedTarget = null;
                return SkillAimPollResult.ReleasedCast;
            }

            UpdateVisualGeometry();
            return SkillAimPollResult.Aiming;
        }

        /// <summary>Hủy ngắm chiêu (ví dụ khi bị choáng, chết, xuống nước, hoặc bấm chuột phải).</summary>
        public void CancelAim(bool markCancelledKeyWaitRelease = false)
        {
            if (_mode == SkillAimMode.None)
                return;

            if (markCancelledKeyWaitRelease && _activeKey != KeyCode.None)
            {
                _cancelledKeyWaitingRelease = _activeKey;
                _wasCancelledFrame = Time.frameCount;
            }

            StopVisualsAndUnlock();
            _mode = SkillAimMode.None;
            _activeKey = KeyCode.None;
            _snappedTarget = null;
            _manualOverrideActive = false;
            _accumulatedMousePixels = 0f;
        }

        private void ApplySnapTarget()
        {
            if (!IsTargetAlive(_snappedTarget) || _snappedTarget.TargetTransform == null)
            {
                _snappedTarget = null;
                return;
            }

            Vector3 delta = _snappedTarget.TargetTransform.position - transform.position;
            delta.y = 0f;
            float dist = delta.magnitude;

            if (_mode == SkillAimMode.GroundCircle)
            {
                if (dist > 0.001f)
                {
                    float clampedDist = Mathf.Min(dist, _maxRange);
                    _localOffsetXZ = (delta / dist) * clampedDist;
                    _aimDirectionXZ = delta / dist;
                }
                else
                {
                    _localOffsetXZ = Vector3.zero;
                }
            }
            else if (_mode == SkillAimMode.DirectionArrow)
            {
                if (dist > 0.05f)
                {
                    _aimDirectionXZ = delta / dist;
                    _virtualArrowStickXZ = _aimDirectionXZ * 1.6f;
                }
            }
        }

        private void ApplyMouseSteering(Vector2 mouseDelta)
        {
            GetCameraPlanarAxes(_aimCamera, out Vector3 camRight, out Vector3 camForward);

            if (_mode == SkillAimMode.GroundCircle)
            {
                float rangeScale = Mathf.Lerp(1f, Mathf.Max(1f, _maxRange / 5f), 0.7f);
                Vector3 move = (camRight * mouseDelta.x + camForward * mouseDelta.y) * (groundMoveSensitivity * rangeScale);
                _localOffsetXZ += move;
                _localOffsetXZ.y = 0f;

                float sqrMag = _localOffsetXZ.sqrMagnitude;
                float maxSqr = _maxRange * _maxRange;
                if (sqrMag > maxSqr)
                {
                    _localOffsetXZ = _localOffsetXZ.normalized * _maxRange;
                }

                if (_localOffsetXZ.sqrMagnitude > 0.0025f)
                {
                    _aimDirectionXZ = _localOffsetXZ.normalized;
                }
            }
            else if (_mode == SkillAimMode.DirectionArrow)
            {
                _virtualArrowStickXZ += (camRight * mouseDelta.x + camForward * mouseDelta.y) * arrowSteerSensitivity;
                _virtualArrowStickXZ.y = 0f;

                float stickLen = _virtualArrowStickXZ.magnitude;
                const float maxStickRadius = 2.0f;
                if (stickLen > maxStickRadius)
                {
                    _virtualArrowStickXZ *= (maxStickRadius / stickLen);
                }

                if (stickLen > 0.06f)
                {
                    _aimDirectionXZ = _virtualArrowStickXZ / Mathf.Min(stickLen, maxStickRadius);
                    _aimDirectionXZ.Normalize();
                }
            }
        }

        private Vector3 ComputeCurrentTargetWorldPosition()
        {
            Vector3 origin = transform.position;
            if (_mode == SkillAimMode.GroundCircle)
            {
                Vector3 pos = origin + _localOffsetXZ;
                pos.y = SampleGroundHeight(pos.x, pos.z, origin.y);
                return pos;
            }

            if (_mode == SkillAimMode.DirectionArrow)
            {
                Vector3 pos = origin + CurrentAimDirection * _arrowLength;
                pos.y = SampleGroundHeight(pos.x, pos.z, origin.y);
                return pos;
            }

            return origin;
        }

        private void AcquireCameraLock()
        {
            ThirdPersonOrbitCamera orbit = ResolveOrbitCamera();
            if (orbit != null)
            {
                _lockedOrbitCamera = orbit;
                _lockedOrbitCamera.SetSkillAimCameraLock(true);
            }
        }

        private void ReleaseCameraLock()
        {
            if (_lockedOrbitCamera != null)
            {
                _lockedOrbitCamera.SetSkillAimCameraLock(false);
                _lockedOrbitCamera = null;
            }
        }

        private void StopVisualsAndUnlock()
        {
            ReleaseCameraLock();
            if (_visualRoot != null)
                _visualRoot.SetActive(false);
        }

        private ThirdPersonOrbitCamera ResolveOrbitCamera()
        {
            if (_aimCamera != null)
            {
                var orbit = _aimCamera.GetComponent<ThirdPersonOrbitCamera>();
                if (orbit != null) return orbit;
            }
            Camera main = Camera.main;
            if (main != null)
            {
                var orbit = main.GetComponent<ThirdPersonOrbitCamera>();
                if (orbit != null) return orbit;
            }
            return FindAnyObjectByType<ThirdPersonOrbitCamera>();
        }

        private void EnsureVisuals()
        {
            if (_visualRoot != null)
                return;

            Shader shader = ResolveShader();

            _visualRoot = new GameObject($"SkillAimVisuals_{name}");
            _visualRoot.SetActive(false);

            // 1. Ground impact circle
            CreateIndicatorChild(
                "GroundCircle",
                shader,
                shapeMode: 0f,
                primaryCyanColor,
                fillCyanColor,
                CircleGridRes,
                CircleGridRes,
                out _circleFilter,
                out _circleRenderer,
                out _circleMesh,
                out _circleMaterial,
                out _circleVerts);

            // 2. Max range ring around caster
            CreateIndicatorChild(
                "RangeRing",
                shader,
                shapeMode: 1f,
                rangeRingColor,
                rangeFillColor,
                RangeGridRes,
                RangeGridRes,
                out _rangeFilter,
                out _rangeRenderer,
                out _rangeMesh,
                out _rangeMaterial,
                out _rangeVerts);

            // 3. Directional AoV arrow
            CreateIndicatorChild(
                "DirectionArrow",
                shader,
                shapeMode: 2f,
                primaryCyanColor,
                fillCyanColor,
                ArrowGridX,
                ArrowGridZ,
                out _arrowFilter,
                out _arrowRenderer,
                out _arrowMesh,
                out _arrowMaterial,
                out _arrowVerts);
        }

        private void CreateIndicatorChild(
            string childName,
            Shader shader,
            float shapeMode,
            Color primaryColor,
            Color fillColor,
            int segX,
            int segZ,
            out MeshFilter mf,
            out MeshRenderer mr,
            out Mesh mesh,
            out Material mat,
            out Vector3[] verts)
        {
            var go = new GameObject(childName);
            go.transform.SetParent(_visualRoot.transform, false);

            mf = go.AddComponent<MeshFilter>();
            mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

            mesh = BuildGridMesh(segX, segZ, out verts);
            mf.sharedMesh = mesh;

            mat = new Material(shader);
            mat.SetColor(PropColor, primaryColor);
            mat.SetColor(PropFillColor, fillColor);
            mat.SetFloat(PropShapeMode, shapeMode);
            mat.SetFloat(PropOpacity, 1f);
            mat.SetFloat(PropAspect, 2.5f);
            mr.sharedMaterial = mat;
        }

        private static Mesh BuildGridMesh(int segX, int segZ, out Vector3[] verts)
        {
            int cols = segX + 1;
            int rows = segZ + 1;
            verts = new Vector3[cols * rows];
            var uvs = new Vector2[verts.Length];
            var tris = new int[segX * segZ * 6];

            int vi = 0;
            for (int z = 0; z < rows; z++)
            {
                float v = (float)z / segZ;
                for (int x = 0; x < cols; x++)
                {
                    float u = (float)x / segX;
                    verts[vi] = new Vector3(u - 0.5f, 0f, v - 0.5f);
                    uvs[vi] = new Vector2(u, v);
                    vi++;
                }
            }

            int ti = 0;
            for (int z = 0; z < segZ; z++)
            {
                for (int x = 0; x < segX; x++)
                {
                    int i00 = z * cols + x;
                    int i10 = i00 + 1;
                    int i01 = i00 + cols;
                    int i11 = i01 + 1;

                    tris[ti++] = i00;
                    tris[ti++] = i01;
                    tris[ti++] = i11;
                    tris[ti++] = i00;
                    tris[ti++] = i11;
                    tris[ti++] = i10;
                }
            }

            var mesh = new Mesh
            {
                name = $"SkillAimGrid_{segX}x{segZ}"
            };
            mesh.MarkDynamic();
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            return mesh;
        }

        private void ShowVisualsForCurrentMode()
        {
            if (_visualRoot == null)
                return;

            _visualRoot.SetActive(true);
            bool isCircle = _mode == SkillAimMode.GroundCircle;
            bool isArrow = _mode == SkillAimMode.DirectionArrow;

            if (_circleRenderer != null) _circleRenderer.gameObject.SetActive(isCircle);
            if (_rangeRenderer != null) _rangeRenderer.gameObject.SetActive(isCircle || isArrow);
            if (_arrowRenderer != null) _arrowRenderer.gameObject.SetActive(isArrow);
        }

        private void UpdateVisualGeometry()
        {
            if (_visualRoot == null || !_visualRoot.activeSelf)
                return;

            Vector3 casterPos = transform.position;
            float baseY = casterPos.y;
            _visualRoot.transform.position = Vector3.zero;
            _visualRoot.transform.rotation = Quaternion.identity;

            // Update range ring around caster
            if (_rangeRenderer != null && _rangeRenderer.gameObject.activeSelf && _rangeMesh != null)
            {
                float ringRadius = _mode == SkillAimMode.GroundCircle
                    ? _maxRange
                    : _arrowLength;
                UpdateCenteredDiscMesh(_rangeMesh, _rangeVerts, RangeGridRes, casterPos.x, casterPos.z, ringRadius, baseY);
            }

            if (_mode == SkillAimMode.GroundCircle && _circleMesh != null)
            {
                float cx = casterPos.x + _localOffsetXZ.x;
                float cz = casterPos.z + _localOffsetXZ.z;
                UpdateCenteredDiscMesh(_circleMesh, _circleVerts, CircleGridRes, cx, cz, _impactRadius, baseY);
            }
            else if (_mode == SkillAimMode.DirectionArrow && _arrowMesh != null)
            {
                Vector3 fwd = CurrentAimDirection;
                Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
                float halfW = _arrowWidth * 0.5f;
                float len = _arrowLength;

                if (_arrowMaterial != null)
                {
                    _arrowMaterial.SetFloat(PropAspect, Mathf.Max(1.0f, len / Mathf.Max(0.4f, _arrowWidth)));
                }

                int cols = ArrowGridX + 1;
                int rows = ArrowGridZ + 1;
                int vi = 0;
                for (int z = 0; z < rows; z++)
                {
                    float vz = ((float)z / ArrowGridZ) * len;
                    for (int x = 0; x < cols; x++)
                    {
                        float ux = (((float)x / ArrowGridX) - 0.5f) * 2f * halfW;
                        float wx = casterPos.x + right.x * ux + fwd.x * vz;
                        float wz = casterPos.z + right.z * ux + fwd.z * vz;
                        float wy = SampleGroundHeight(wx, wz, baseY) + groundHeightOffset;
                        _arrowVerts[vi++] = new Vector3(wx, wy, wz);
                    }
                }

                _arrowMesh.vertices = _arrowVerts;
                _arrowMesh.RecalculateBounds();
            }
        }

        private void UpdateCenteredDiscMesh(
            Mesh mesh,
            Vector3[] verts,
            int gridRes,
            float centerX,
            float centerZ,
            float radius,
            float fallbackY)
        {
            int cols = gridRes + 1;
            int rows = gridRes + 1;
            int vi = 0;
            for (int z = 0; z < rows; z++)
            {
                float dz = (((float)z / gridRes) - 0.5f) * 2f * radius;
                for (int x = 0; x < cols; x++)
                {
                    float dx = (((float)x / gridRes) - 0.5f) * 2f * radius;
                    float wx = centerX + dx;
                    float wz = centerZ + dz;
                    float wy = SampleGroundHeight(wx, wz, fallbackY) + groundHeightOffset;
                    verts[vi++] = new Vector3(wx, wy, wz);
                }
            }

            mesh.vertices = verts;
            mesh.RecalculateBounds();
        }

        private float SampleGroundHeight(float x, float z, float fallbackY)
        {
            Vector3 origin = new Vector3(x, fallbackY + groundProbeUpHeight, z);
            int hits = Physics.RaycastNonAlloc(
                origin,
                Vector3.down,
                GroundHitBuffer,
                groundProbeUpHeight + groundProbeDownDistance,
                groundLayerMask,
                QueryTriggerInteraction.Ignore);

            float bestY = fallbackY;
            float bestDiff = float.MaxValue;
            bool found = false;
            float maxReasonableY = fallbackY + 2.2f;
            for (int i = 0; i < hits; i++)
            {
                Collider col = GroundHitBuffer[i].collider;
                if (col == null) continue;
                if (col is CharacterController) continue;
                if (col.transform.IsChildOf(transform)) continue;
                if (col.GetComponentInParent<PlayerEntity>() != null) continue;

                float hy = GroundHitBuffer[i].point.y;
                if (hy > maxReasonableY) continue;

                float diff = Mathf.Abs(hy - fallbackY);
                if (!found || diff < bestDiff)
                {
                    bestDiff = diff;
                    bestY = hy;
                    found = true;
                }
            }

            if (found)
                return bestY;

            Terrain terrain = Terrain.activeTerrain;
            if (terrain != null)
            {
                return terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
            }

            return fallbackY;
        }

        private Shader ResolveShader()
        {
            if (indicatorShader != null)
                return indicatorShader;

            Shader found = Shader.Find("Custom/SkillAimIndicator");
            if (found != null)
            {
                indicatorShader = found;
                return found;
            }

            Material resMat = Resources.Load<Material>("SkillAimIndicator");
            if (resMat != null && resMat.shader != null)
            {
                indicatorShader = resMat.shader;
                return indicatorShader;
            }

            return Shader.Find("HDRP/Unlit") ?? Shader.Find("Sprites/Default");
        }

        private void DestroyVisuals()
        {
            if (_circleMesh != null) Destroy(_circleMesh);
            if (_rangeMesh != null) Destroy(_rangeMesh);
            if (_arrowMesh != null) Destroy(_arrowMesh);
            if (_circleMaterial != null) Destroy(_circleMaterial);
            if (_rangeMaterial != null) Destroy(_rangeMaterial);
            if (_arrowMaterial != null) Destroy(_arrowMaterial);
            if (_visualRoot != null) Destroy(_visualRoot);
            _visualRoot = null;
        }

        private Vector3 PlanarForward()
        {
            Vector3 fwd = transform.forward;
            fwd.y = 0f;
            return fwd.sqrMagnitude > 0.0001f ? fwd.normalized : Vector3.forward;
        }

        private Vector3 GetCameraPlanarForward(Camera cam)
        {
            if (cam != null)
            {
                Vector3 fwd = cam.transform.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude > 0.0001f)
                    return fwd.normalized;
            }
            return PlanarForward();
        }

        private void GetCameraPlanarAxes(Camera cam, out Vector3 right, out Vector3 forward)
        {
            forward = GetCameraPlanarForward(cam);
            right = new Vector3(forward.z, 0f, -forward.x);
            if (right.sqrMagnitude < 0.0001f)
                right = Vector3.right;
            else
                right.Normalize();
        }

        private static bool IsTargetAlive(IAimAssistTarget target)
        {
            if (target == null) return false;
            if (target is UnityEngine.Object uo && uo == null) return false;
            return target.TargetTransform != null && target.CurrentHealth > 0;
        }

        private static Vector2 ReadMouseDelta()
        {
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null)
            {
                return Mouse.current.delta.ReadValue();
            }
#endif
            try
            {
                return new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 16f;
            }
            catch
            {
                return Vector2.zero;
            }
        }

        private static bool WasRightMousePressedThisFrame()
        {
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame)
                return true;
#endif
            try
            {
                return Input.GetMouseButtonDown(1);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsKeyHeld(KeyCode keyCode)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null && TryGetInputSystemKey(keyCode, out Key inputKey))
            {
                if (kb[inputKey].isPressed)
                    return true;
            }
#endif
            try
            {
                return Input.GetKey(keyCode);
            }
            catch
            {
                return false;
            }
        }

        private static bool WasKeyReleasedThisFrame(KeyCode keyCode)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null && TryGetInputSystemKey(keyCode, out Key inputKey))
            {
                if (kb[inputKey].wasReleasedThisFrame)
                    return true;
            }
#endif
            try
            {
                return Input.GetKeyUp(keyCode);
            }
            catch
            {
                return false;
            }
        }

#if ENABLE_INPUT_SYSTEM
        private static bool TryGetInputSystemKey(KeyCode code, out Key key)
        {
            switch (code)
            {
                case KeyCode.Q: key = Key.Q; return true;
                case KeyCode.E: key = Key.E; return true;
                case KeyCode.R: key = Key.R; return true;
                case KeyCode.F: key = Key.F; return true;
                case KeyCode.T: key = Key.T; return true;
                case KeyCode.C: key = Key.C; return true;
                case KeyCode.V: key = Key.V; return true;
                default:
                    return Enum.TryParse(code.ToString(), true, out key);
            }
        }
#endif
    }
}
