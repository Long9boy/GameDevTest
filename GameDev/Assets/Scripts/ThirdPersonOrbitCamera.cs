using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using Game.Entity.Player;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Camera góc nhìn thứ 3 (Third-Person Orbit Camera).
/// - Quay xung quanh nhân vật 360 độ (Yaw).
/// - Quay lên xuống (Pitch) giới hạn trong khoảng 1 độ đến 179 độ.
/// - Lăn con lăn chuột để Zoom In / Zoom Out mượt mà.
/// - Chống xuyên địa hình (tự động bỏ qua collider của chính nhân vật).
/// - Khóa/nhả con trỏ chuột bằng phím Escape.
/// </summary>
[DefaultExecutionOrder(200)] // chạy sau HsinMovement/Animator để theo đúng vị trí nhân vật
public class ThirdPersonOrbitCamera : MonoBehaviour
{
    [Header("Target Settings")]
    [Tooltip("Mục tiêu camera theo dõi (object Hsin). Nếu trống sẽ tự tìm object Hsin trong Scene")]
    public Transform target;

    [Tooltip("Độ lệch tâm điểm ngắm so với gốc nhân vật (hướng tới phần ngực/mặt)")]
    public Vector3 targetOffset = new Vector3(0f, 1.35f, 0f);

    [Header("Distance & Zoom (Lăn chuột)")]
    [Tooltip("Khoảng cách mặc định từ camera đến nhân vật")]
    public float distance = 3.5f;

    [Tooltip("Khoảng cách zoom gần nhất (Zoom In)")]
    public float minDistance = 0.6f;

    [Tooltip("Khoảng cách zoom xa nhất (Zoom Out)")]
    public float maxDistance = 6.0f;

    [Tooltip("Khoảng cách zoom thay đổi mỗi nấc lăn chuột")]
    public float zoomStep = 0.6f;

    [Tooltip("Tốc độ mượt mà khi zoom")]
    public float zoomSmoothSpeed = 15f;

    [Header("Rotation Settings")]
    [Tooltip("Độ nhạy xoay ngang (Yaw)")]
    public float sensitivityX = 2.5f;

    [Tooltip("Độ nhạy xoay dọc (Pitch)")]
    public float sensitivityY = 2.0f;

    [Tooltip("Đảo ngược trục Y")]
    public bool invertY = false;

    [Header("Angle Constraints (1° đến 179°)")]
    [Tooltip("Góc ngẩng lên cao nhất (tối thiểu 1 độ)")]
    [Range(1f, 179f)]
    public float minPitch = 1.0f;

    [Tooltip("Góc chúc xuống thấp nhất (tối đa 179 độ)")]
    [Range(1f, 179f)]
    public float maxPitch = 179.0f;

    [Header("Smoothing")]
    [Tooltip("Độ mượt khi camera bám theo chuyển động của nhân vật")]
    public float followSmoothSpeed = 15f;

    [Tooltip("Độ mượt khi xoay camera")]
    public float rotationSmoothSpeed = 20f;

    [Header("Collision / Obstacle Check")]
    [Tooltip("Bật kiểm tra chống camera xuyên vật cản/địa hình")]
    public bool enableCollision = true;

    [Tooltip("Bán kính hình cầu kiểm tra va chạm của camera")]
    public float collisionRadius = 0.2f;

    [Tooltip("Các layer coi là chướng ngại vật (Terrain, Default, etc.)")]
    public LayerMask collisionLayers = ~0;

    [Header("Cursor Settings")]
    [Tooltip("Tự động khóa con trỏ chuột vào giữa màn hình khi đang chơi (nhấn Esc để nhả chuột)")]
    public bool lockCursor = true;

    [Header("Aim Assist")]
    [Tooltip("Bật/tắt hỗ trợ xoay camera ghim mục tiêu.")]
    public bool enableAimAssist = true;

    [Tooltip("Tốc độ xoay tối thiểu khi camera gần sát tâm mục tiêu (chậm dần mượt mà).")]
    [Min(0.2f)]
    public float aimAssistEngageMinSpeed = 4.5f;

    [Tooltip("Tốc độ xoay tối đa ban đầu khi camera lệch xa mục tiêu (nhanh lúc đầu).")]
    [Min(0.5f)]
    public float aimAssistEngageMaxSpeed = 18.0f;

    [Tooltip("Tốc độ lia về tối thiểu sau khi người chơi tự lia chuột.")]
    [Min(0.2f)]
    public float aimAssistReturnMinSpeed = 1.6f;

    [Tooltip("Tốc độ lia về tối đa lúc mới bắt đầu quay lại mục tiêu.")]
    [Min(0.2f)]
    public float aimAssistReturnMaxSpeed = 5.0f;

    [Tooltip("Góc lệch tham chiếu (độ) để đạt tốc độ xoay tối đa rồi chậm dần khi tiến gần 0°.")]
    [Min(1f)]
    public float aimAssistEaseAngleThreshold = 35.0f;

    [Tooltip("Thời gian chờ sau khi người chơi ngừng lia chuột trước khi camera từ từ lia về mục tiêu.")]
    [Min(0f)]
    public float manualPanReturnDelay = 0.35f;

    [Tooltip("Độ dịch chuột tối thiểu để tính là người chơi chủ động lia camera.")]
    [Min(0.001f)]
    public float manualPanMouseThreshold = 0.35f;

    [Tooltip("Giới hạn góc ngẩng tối thiểu khi Aim Assist ghim mục tiêu.")]
    [Range(1f, 89f)]
    public float aimAssistMinPitch = 25.0f;

    [Tooltip("Giới hạn góc chúc tối đa khi Aim Assist ghim mục tiêu.")]
    [Range(91f, 179f)]
    public float aimAssistMaxPitch = 145.0f;

    [SerializeField]
    private float currentYaw = 0.0f;

    [SerializeField]
    [Range(1f, 179f)]
    private float currentPitch = 75.0f;

    private float targetYaw = 0.0f;
    private float targetPitch = 75.0f;
    private float currentDistance;
    private float desiredDistance;
    private float temporaryDistanceOffset;
    private float targetTemporaryDistanceOffset;
    private float temporaryDistanceBlendSpeed = 12f;
    private bool skillAimCameraLocked;
    private Vector3 smoothedTargetPos;
    private bool hasSmoothedTargetPos;
    private bool hasInitializedDistance;

    private PlayerAimAssist cachedAimAssist;
    private Transform cachedAimAssistTarget;
    private int cachedAimAssistVersion = -1;
    private PlayerEntity cachedTargetEntity;
    private Transform cachedTargetEntityTarget;
    private Camera cachedCamera;
    private float aimAssistManualPanTimer;
    private bool aimAssistHasPanned;
    private int aimAssistTriggerFrame = -1;

    public readonly struct CameraShakeEvent
    {
        public readonly ThirdPersonOrbitCamera Camera;
        public readonly Vector3 SourceWorldPosition;
        public readonly bool HasWorldSource;
        public readonly float Distance;
        public readonly float DistanceFactor;
        public readonly float PositionAmplitude;
        public readonly float RotationAmplitude;
        public readonly float Duration;
        public readonly float Frequency;

        public CameraShakeEvent(
            ThirdPersonOrbitCamera camera,
            Vector3 sourceWorldPosition,
            bool hasWorldSource,
            float distance,
            float distanceFactor,
            float positionAmplitude,
            float rotationAmplitude,
            float duration,
            float frequency)
        {
            Camera = camera;
            SourceWorldPosition = sourceWorldPosition;
            HasWorldSource = hasWorldSource;
            Distance = distance;
            DistanceFactor = distanceFactor;
            PositionAmplitude = positionAmplitude;
            RotationAmplitude = rotationAmplitude;
            Duration = duration;
            Frequency = frequency;
        }
    }

    private struct ActiveCameraShake
    {
        public float positionAmplitude;
        public float rotationAmplitude;
        public float duration;
        public float frequency;
        public float elapsed;
        public float seed;
    }

    private static readonly List<ThirdPersonOrbitCamera> ActiveCameras = new List<ThirdPersonOrbitCamera>(4);
    private static readonly List<ThirdPersonOrbitCamera> CandidateCameraScratch = new List<ThirdPersonOrbitCamera>(8);
    private static float nextShakeSeed = 11.37f;

    private readonly List<ActiveCameraShake> activeShakes = new List<ActiveCameraShake>(4);

    public static event Action<CameraShakeEvent> AnyCameraShakeTriggered;
    public event Action<CameraShakeEvent> ShakeTriggered;

    public float CurrentYaw => currentYaw;
    public float CurrentPitch => currentPitch;
    public float TargetYaw => targetYaw;
    public float TargetPitch => targetPitch;
    public bool IsAimAssistManualPanActive => aimAssistManualPanTimer > 0f;
    public bool IsAimAssistReturningFromPan => aimAssistHasPanned && aimAssistManualPanTimer <= 0f;
    public bool IsShaking => activeShakes.Count > 0;
    public bool IsSkillAimCameraLocked => skillAimCameraLocked;
    public float DesiredDistance => desiredDistance;
    public float CurrentTemporaryDistanceOffset => temporaryDistanceOffset;
    public Vector3 LastShakeLocalPositionOffset { get; private set; }
    public Vector3 LastShakeLocalEulerOffset { get; private set; }
    public CameraShakeEvent LastShakeEvent { get; private set; }
    public int ShakeTriggerCount { get; private set; }

    public float CurrentShakeAmplitude
    {
        get
        {
            float total = 0f;
            for (int i = 0; i < activeShakes.Count; i++)
            {
                ActiveCameraShake s = activeShakes[i];
                if (s.duration <= 0f) continue;
                float t = Mathf.Clamp01(s.elapsed / s.duration);
                float decay = Mathf.Pow(1f - t, 1.35f);
                total += s.positionAmplitude * decay;
            }
            return total;
        }
    }

    private void Awake()
    {
        EnsureDistanceInitialized();
        targetYaw = currentYaw;
        targetPitch = Mathf.Clamp(currentPitch, minPitch, maxPitch);
        cachedCamera = GetComponent<Camera>();
    }

    private void OnEnable()
    {
        if (!ActiveCameras.Contains(this))
            ActiveCameras.Add(this);
    }

    private void OnDisable()
    {
        ActiveCameras.Remove(this);
        ClearShakes();
    }

    private void OnDestroy()
    {
        ActiveCameras.Remove(this);
        ClearShakes();
    }

    private void EnsureDistanceInitialized()
    {
        if (hasInitializedDistance)
            return;
        hasInitializedDistance = true;
        currentDistance = distance;
        desiredDistance = distance;
    }

    private void Start()
    {
        if (target == null)
        {
            GameObject hsinObj = GameObject.Find("Hsin");
            if (hsinObj != null)
            {
                target = hsinObj.transform;
            }
            else
            {
                GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
                if (playerObj != null)
                {
                    target = playerObj.transform;
                }
            }
        }

        if (target != null)
        {
            smoothedTargetPos = target.position + targetOffset;
            hasSmoothedTargetPos = true;
        }

        if (lockCursor && !MatchManager.IsMatchLoading)
        {
            SetCursorLock(true);
        }
    }

    private void Update()
    {
        if (MatchManager.IsInputBlocked)
        {
            return;
        }

        HandleCursorLockToggle();
        ReadMouseInput();
    }

    private void LateUpdate()
    {
        if (target == null) return;

        UpdateCameraPosition();
    }

    /// <summary>
    /// Đọc di chuyển chuột và con lăn để xoay 360°, ngẩng 1°-179°, và Zoom In / Zoom Out.
    /// </summary>
    private void ReadMouseInput()
    {
        Vector2 mouseDelta = Vector2.zero;
        float scroll = 0f;

#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null)
        {
            mouseDelta = Mouse.current.delta.ReadValue() * 0.1f;

            float rawScroll = Mouse.current.scroll.ReadValue().y;
            if (Mathf.Abs(rawScroll) > 0.01f)
            {
                scroll = rawScroll > 0 ? 1f : -1f;
            }
        }
#endif

        if (Mathf.Abs(scroll) < 0.01f)
        {
            try
            {
                float legacyScroll = Input.mouseScrollDelta.y;
                if (Mathf.Abs(legacyScroll) > 0.01f)
                {
                    scroll = legacyScroll > 0 ? 1f : -1f;
                }
                else
                {
                    float axisScroll = Input.GetAxis("Mouse ScrollWheel");
                    if (Mathf.Abs(axisScroll) > 0.01f)
                    {
                        scroll = axisScroll > 0 ? 1f : -1f;
                    }
                }
            }
            catch { }
        }

        if (!skillAimCameraLocked)
        {
            // 1. Xoay ngang 360 độ (Yaw)
            targetYaw += mouseDelta.x * sensitivityX;
            targetYaw = Mathf.Repeat(targetYaw, 360f);

            // 2. Xoay dọc trong khoảng 1 độ đến 179 độ (Pitch)
            // Bật (mặc định): cách quay cũ (di chuột lên giảm pitch -> nhìn xuống).
            // Tắt: cách quay mới (di chuột lên tăng pitch -> quay lên).
            float controlSign = GameSettings.UseLegacyCameraControl ? -1f : 1f;
            float pitchInput = mouseDelta.y * sensitivityY * (invertY ? -1f : 1f) * controlSign;
            targetPitch += pitchInput;
            targetPitch = Mathf.Clamp(targetPitch, minPitch, maxPitch);

            UpdateManualPanTimer(mouseDelta, Time.deltaTime, fromLiveMouseInput: true);
        }

        // 3. Lăn con lăn chuột để Zoom In (gần lại) / Zoom Out (xa ra)
        if (Mathf.Abs(scroll) > 0.01f)
        {
            desiredDistance -= scroll * zoomStep;
            desiredDistance = Mathf.Clamp(desiredDistance, minDistance, maxDistance);
        }
    }

    private readonly RaycastHit[] cameraCollisionHits = new RaycastHit[16];

    /// <summary>
    /// Tính toán vị trí và góc quay của camera theo tọa độ cầu.
    /// </summary>
    private void UpdateCameraPosition()
    {
        // Làm mượt vị trí tâm ngắm nhân vật trước để tính hướng Aim Assist chính xác
        Vector3 realTargetPos = target.position + targetOffset;
        if (!hasSmoothedTargetPos)
        {
            smoothedTargetPos = realTargetPos;
            hasSmoothedTargetPos = true;
        }
        else
        {
            smoothedTargetPos = Vector3.Lerp(smoothedTargetPos, realTargetPos, Time.deltaTime * followSmoothSpeed);
        }

        bool aimAssistSteered = StepAimAssistSteering(Time.deltaTime);

        if (!aimAssistSteered)
        {
            // Làm mượt góc xoay
            currentYaw = Mathf.LerpAngle(currentYaw, targetYaw, Time.deltaTime * rotationSmoothSpeed);
            currentPitch = Mathf.Lerp(currentPitch, targetPitch, Time.deltaTime * rotationSmoothSpeed);
            currentPitch = Mathf.Clamp(currentPitch, minPitch, maxPitch);
        }

        // Đổi góc Pitch và Yaw sang Radian
        float pitchRad = currentPitch * Mathf.Deg2Rad;
        float yawRad = currentYaw * Mathf.Deg2Rad;

        // Công thức tọa độ cầu:
        // - pitch = 1°: từ trên đỉnh đầu nhìn xuống (zenith)
        // - pitch = 90°: ngang tầm mắt
        // - pitch = 179°: từ dưới đất nhìn ngước lên (nadir)
        // - yaw: quay tròn 360 độ quanh trục Y
        Vector3 directionFromTarget = new Vector3(
            Mathf.Sin(pitchRad) * Mathf.Sin(yawRad),
            Mathf.Cos(pitchRad),
            Mathf.Sin(pitchRad) * Mathf.Cos(yawRad)
        );

        // Làm mượt độ giãn khoảng cách tạm thời (ví dụ: phóng xa nhanh khi tung chiêu R rồi thu về như cũ)
        float tempBlend = 1f - Mathf.Exp(-Mathf.Max(0.5f, temporaryDistanceBlendSpeed) * Time.deltaTime);
        temporaryDistanceOffset = Mathf.Lerp(temporaryDistanceOffset, targetTemporaryDistanceOffset, tempBlend);
        if (Mathf.Abs(temporaryDistanceOffset - targetTemporaryDistanceOffset) < 0.002f)
            temporaryDistanceOffset = targetTemporaryDistanceOffset;

        float effectiveDesiredDist = Mathf.Max(minDistance, desiredDistance + temporaryDistanceOffset);
        float targetDist = effectiveDesiredDist;

        // Chống camera xuyên qua địa hình hoặc vật cản (bỏ qua chính nhân vật)
        if (enableCollision)
        {
            float safeStartOffset = 0.4f;
            Vector3 castOrigin = smoothedTargetPos + (directionFromTarget.normalized * safeStartOffset);
            float castLength = Mathf.Max(0f, effectiveDesiredDist - safeStartOffset);

            if (castLength > 0.01f)
            {
                int hitCount = Physics.SphereCastNonAlloc(castOrigin, collisionRadius, directionFromTarget.normalized, cameraCollisionHits, castLength, collisionLayers, QueryTriggerInteraction.Ignore);
                float nearestObstacle = effectiveDesiredDist;

                for (int i = 0; i < hitCount; i++)
                {
                    RaycastHit hit = cameraCollisionHits[i];
                    // Tuyệt đối không va chạm với chính nhân vật
                    if (hit.transform == null || (target != null && (hit.transform == target || hit.transform.IsChildOf(target))))
                    {
                        continue;
                    }

                    float obstacleDist = hit.distance + safeStartOffset;
                    if (obstacleDist < nearestObstacle)
                    {
                        nearestObstacle = obstacleDist;
                    }
                }

                targetDist = Mathf.Clamp(nearestObstacle - collisionRadius, minDistance, effectiveDesiredDist);
            }
        }

        // Làm mượt khoảng cách zoom
        float activeZoomSpeed = Mathf.Abs(temporaryDistanceOffset - targetTemporaryDistanceOffset) > 0.05f
            ? Mathf.Max(zoomSmoothSpeed, temporaryDistanceBlendSpeed)
            : zoomSmoothSpeed;
        currentDistance = Mathf.Lerp(currentDistance, targetDist, Time.deltaTime * activeZoomSpeed);

        // Đặt vị trí camera
        Vector3 finalCamPos = smoothedTargetPos + (directionFromTarget.normalized * currentDistance);
        transform.position = finalCamPos;

        // Luôn nhìn về phía tâm mục tiêu
        Vector3 lookDir = smoothedTargetPos - transform.position;
        if (lookDir.sqrMagnitude > 0.0001f)
        {
            transform.rotation = Quaternion.LookRotation(lookDir, Vector3.up);
        }

        // Áp dụng rung màn hình sau khi tính xong vị trí/góc nhìn gốc (không làm lệch yaw/pitch gốc)
        ApplyShakeOffset(Time.deltaTime);
    }

    private void HandleCursorLockToggle()
    {
        if (!lockCursor) return;

        bool canUseStandaloneEscape = MatchManager.Instance == null;
        bool pointerOverUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

#if ENABLE_INPUT_SYSTEM
        if (canUseStandaloneEscape && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            SetCursorLock(false);
        }
        if (Cursor.lockState != CursorLockMode.Locked && !pointerOverUI && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
        {
            SetCursorLock(true);
        }
#else
        if (canUseStandaloneEscape && Input.GetKeyDown(KeyCode.Escape))
        {
            SetCursorLock(false);
        }
        if (Cursor.lockState != CursorLockMode.Locked && !pointerOverUI && Input.GetMouseButtonDown(0))
        {
            SetCursorLock(true);
        }
#endif
    }

    public void SetCursorLock(bool locked)
    {
        if (locked)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
        else
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }

    public void SetRotationInstant(float yaw, float pitch)
    {
        EnsureDistanceInitialized();
        currentYaw = Mathf.Repeat(yaw, 360f);
        targetYaw = currentYaw;
        currentPitch = Mathf.Clamp(pitch, minPitch, maxPitch);
        targetPitch = currentPitch;
        if (target != null)
        {
            smoothedTargetPos = target.position + targetOffset;
            hasSmoothedTargetPos = true;
        }
        ApplyTransformImmediate();
    }

    public void SnapFollowPositionToTarget()
    {
        if (target == null) return;
        EnsureDistanceInitialized();
        smoothedTargetPos = target.position + targetOffset;
        hasSmoothedTargetPos = true;
        ApplyTransformImmediate();
    }

    public void NotifyAimAssistTriggered()
    {
        aimAssistManualPanTimer = 0f;
        aimAssistHasPanned = false;
        aimAssistTriggerFrame = Time.frameCount;
    }

    public void SetSkillAimCameraLock(bool locked)
    {
        skillAimCameraLocked = locked;
    }

    public void SetTemporaryDistanceOffset(float extraDistance, float blendSpeed = 12f)
    {
        targetTemporaryDistanceOffset = Mathf.Max(-minDistance, extraDistance);
        temporaryDistanceBlendSpeed = Mathf.Max(0.5f, blendSpeed);
    }

    public void ClearTemporaryDistanceOffset(float blendSpeed = 6f)
    {
        targetTemporaryDistanceOffset = 0f;
        temporaryDistanceBlendSpeed = Mathf.Max(0.5f, blendSpeed);
    }

    public void ResetAimAssistState()
    {
        aimAssistManualPanTimer = 0f;
        aimAssistHasPanned = false;
        aimAssistTriggerFrame = -1;
    }

    public void ApplyManualMouseDelta(Vector2 mouseDelta, float deltaTime)
    {
        targetYaw += mouseDelta.x * sensitivityX;
        targetYaw = Mathf.Repeat(targetYaw, 360f);

        float controlSign = GameSettings.UseLegacyCameraControl ? -1f : 1f;
        float pitchInput = mouseDelta.y * sensitivityY * (invertY ? -1f : 1f) * controlSign;
        targetPitch = Mathf.Clamp(targetPitch + pitchInput, minPitch, maxPitch);

        UpdateManualPanTimer(mouseDelta, deltaTime, fromLiveMouseInput: false);
    }

    public bool ComputeAimAssistAngles(Vector3 pivotPos, Vector3 lockWorldPos, out float desiredYaw, out float desiredPitch)
    {
        Vector3 dirFromTarget = pivotPos - lockWorldPos;
        if (dirFromTarget.sqrMagnitude < 0.0001f)
        {
            desiredYaw = targetYaw;
            desiredPitch = targetPitch;
            return false;
        }

        dirFromTarget.Normalize();
        desiredPitch = Mathf.Acos(Mathf.Clamp(dirFromTarget.y, -1f, 1f)) * Mathf.Rad2Deg;
        float clampedMin = Mathf.Max(minPitch, aimAssistMinPitch);
        float clampedMax = Mathf.Min(maxPitch, aimAssistMaxPitch);
        if (clampedMin > clampedMax)
        {
            clampedMin = minPitch;
            clampedMax = maxPitch;
        }

        desiredPitch = Mathf.Clamp(desiredPitch, clampedMin, clampedMax);
        desiredYaw = Mathf.Repeat(Mathf.Atan2(dirFromTarget.x, dirFromTarget.z) * Mathf.Rad2Deg, 360f);
        return true;
    }

    public bool StepAimAssistSteering(float deltaTime)
    {
        if (skillAimCameraLocked)
            return false;

        float strengthScale = GameSettings.AimAssistCameraSpeedScale;
        if (!enableAimAssist || deltaTime <= 0f || strengthScale <= 0f)
        {
            if (strengthScale <= 0f)
            {
                aimAssistHasPanned = false;
                aimAssistManualPanTimer = 0f;
            }
            return false;
        }

        PlayerAimAssist aimAssist = ResolveTargetAimAssist();
        if (aimAssist == null || !aimAssist.TryGetDesiredLockWorldPosition(out Vector3 lockWorldPos))
        {
            aimAssistHasPanned = false;
            aimAssistManualPanTimer = 0f;
            return false;
        }

        // Không ghim Aim Assist khi camera đang theo dõi đồng đội (chế độ spectator sau khi chết)
        PlayerEntity targetEnt = target != null ? target.GetComponent<PlayerEntity>() : null;
        if (targetEnt == null || !targetEnt.IsLocalPlayer || !targetEnt.IsAlive)
        {
            aimAssistHasPanned = false;
            aimAssistManualPanTimer = 0f;
            return false;
        }

        if (aimAssistManualPanTimer > 0f)
            return false;

        Vector3 pivot = hasSmoothedTargetPos
            ? smoothedTargetPos
            : (target != null ? target.position + targetOffset : transform.position);

        if (!ComputeAimAssistAngles(pivot, lockWorldPos, out float desiredYaw, out float desiredPitch))
            return false;

        float yawDiff = Mathf.DeltaAngle(currentYaw, desiredYaw);
        float pitchDiff = desiredPitch - currentPitch;
        float angleError = Mathf.Sqrt(yawDiff * yawDiff + pitchDiff * pitchDiff);

        // Quỹ đạo phi tuyến (ease-out): góc lệch lớn -> xoay nhanh, càng tiến sát mục tiêu -> chậm dần đều.
        // Nhân theo hệ số thanh kéo Aim Assist (0..100): 100 = tốc độ chuẩn tối đa, nhỏ hơn = quay chậm dần.
        float errorRatio = Mathf.Clamp01(angleError / Mathf.Max(1f, aimAssistEaseAngleThreshold));
        float easeFactor = Mathf.Pow(errorRatio, 0.65f);
        float minRate = aimAssistHasPanned ? aimAssistReturnMinSpeed : aimAssistEngageMinSpeed;
        float maxRate = aimAssistHasPanned ? aimAssistReturnMaxSpeed : aimAssistEngageMaxSpeed;
        float angularRate = Mathf.Lerp(minRate, maxRate, easeFactor) * strengthScale;

        float t = 1f - Mathf.Exp(-Mathf.Max(0.001f, angularRate) * deltaTime);
        currentYaw = Mathf.Repeat(currentYaw + yawDiff * t, 360f);
        currentPitch = Mathf.Clamp(currentPitch + pitchDiff * t, minPitch, maxPitch);
        targetYaw = currentYaw;
        targetPitch = currentPitch;

        if (aimAssistHasPanned && angleError < 1.5f)
        {
            aimAssistHasPanned = false;
        }

        return true;
    }

    public void StepCameraImmediateForTest(float deltaTime)
    {
        if (target == null) return;
        EnsureDistanceInitialized();
        Vector3 realTargetPos = target.position + targetOffset;
        if (!hasSmoothedTargetPos)
        {
            smoothedTargetPos = realTargetPos;
            hasSmoothedTargetPos = true;
        }
        else
        {
            smoothedTargetPos = Vector3.Lerp(smoothedTargetPos, realTargetPos, deltaTime * followSmoothSpeed);
        }

        if (!StepAimAssistSteering(deltaTime))
        {
            currentYaw = Mathf.LerpAngle(currentYaw, targetYaw, deltaTime * rotationSmoothSpeed);
            currentPitch = Mathf.Clamp(Mathf.Lerp(currentPitch, targetPitch, deltaTime * rotationSmoothSpeed), minPitch, maxPitch);
        }
        ApplyTransformImmediate();
        ApplyShakeOffset(deltaTime);
    }

    private void ApplyTransformImmediate()
    {
        float pitchRad = currentPitch * Mathf.Deg2Rad;
        float yawRad = currentYaw * Mathf.Deg2Rad;
        Vector3 directionFromTarget = new Vector3(
            Mathf.Sin(pitchRad) * Mathf.Sin(yawRad),
            Mathf.Cos(pitchRad),
            Mathf.Sin(pitchRad) * Mathf.Cos(yawRad)
        );
        Vector3 pivot = hasSmoothedTargetPos
            ? smoothedTargetPos
            : (target != null ? target.position + targetOffset : Vector3.zero);
        transform.position = pivot + directionFromTarget.normalized * currentDistance;
        Vector3 lookDir = pivot - transform.position;
        if (lookDir.sqrMagnitude > 0.0001f)
            transform.rotation = Quaternion.LookRotation(lookDir, Vector3.up);
    }

    private void UpdateManualPanTimer(Vector2 mouseDelta, float deltaTime, bool fromLiveMouseInput)
    {
        if (GameSettings.AimAssistCameraSpeedScale <= 0f)
        {
            aimAssistManualPanTimer = 0f;
            aimAssistHasPanned = false;
            return;
        }

        float activeThreshold = (fromLiveMouseInput && Time.frameCount == aimAssistTriggerFrame)
            ? Mathf.Max(manualPanMouseThreshold, 1.2f)
            : manualPanMouseThreshold;

        if (mouseDelta.sqrMagnitude >= activeThreshold * activeThreshold)
        {
            PlayerAimAssist aimAssist = ResolveTargetAimAssist();
            if (aimAssist != null && aimAssist.IsLocked)
            {
                aimAssistManualPanTimer = manualPanReturnDelay;
                aimAssistHasPanned = true;
            }
        }
        else if (aimAssistManualPanTimer > 0f)
        {
            aimAssistManualPanTimer = Mathf.Max(0f, aimAssistManualPanTimer - Mathf.Max(0f, deltaTime));
        }
    }

    private PlayerAimAssist ResolveTargetAimAssist()
    {
        if (target == null)
        {
            cachedAimAssist = null;
            cachedAimAssistTarget = null;
            return null;
        }

        if (cachedAimAssistTarget != target)
        {
            cachedAimAssistTarget = target;
            cachedAimAssist = target.GetComponent<PlayerAimAssist>();
            cachedAimAssistVersion = PlayerAimAssist.ComponentVersion;
        }
        else if (cachedAimAssist == null && cachedAimAssistVersion != PlayerAimAssist.ComponentVersion)
        {
            cachedAimAssist = target.GetComponent<PlayerAimAssist>();
            cachedAimAssistVersion = PlayerAimAssist.ComponentVersion;
        }

        return cachedAimAssist;
    }

    // ═════════════════════════ Screen Shake (Rung màn hình) ═════════════════════════

    /// <summary>Kích hoạt hiệu ứng rung màn hình trực tiếp trên camera này.</summary>
    public void AddShake(float positionAmplitude, float duration, float frequency = 26f, float rotationAmplitude = 0f)
    {
        AddShakeInternal(
            positionAmplitude,
            duration,
            frequency,
            rotationAmplitude,
            sourceWorldPosition: Vector3.zero,
            hasWorldSource: false,
            distance: 0f,
            distanceFactor: 1f);
    }

    /// <summary>Xóa toàn bộ hiệu ứng rung đang chạy trên camera này.</summary>
    public void ClearShakes()
    {
        activeShakes.Clear();
        LastShakeLocalPositionOffset = Vector3.zero;
        LastShakeLocalEulerOffset = Vector3.zero;
    }

    /// <summary>
    /// Kích hoạt hiệu ứng rung màn hình cho tất cả camera đang theo dõi một nhân vật cụ thể
    /// (ví dụ: rung nhẹ màn hình của player khi Jump-Attack đáp xuống đất).
    /// </summary>
    public static int TriggerShakeForTarget(
        Transform playerTarget,
        float positionAmplitude,
        float duration,
        float frequency = 28f,
        float rotationAmplitude = 0.8f)
    {
        if (playerTarget == null || duration <= 0f || (positionAmplitude <= 0f && rotationAmplitude <= 0f))
            return 0;

        CollectCandidateCameras(CandidateCameraScratch);
        int count = 0;
        for (int i = 0; i < CandidateCameraScratch.Count; i++)
        {
            ThirdPersonOrbitCamera cam = CandidateCameraScratch[i];
            if (cam == null || cam.target == null)
                continue;

            bool matches = cam.target == playerTarget || cam.target.IsChildOf(playerTarget);
            if (!matches)
                continue;

            cam.AddShake(positionAmplitude, duration, frequency, rotationAmplitude);
            count++;
        }

        CandidateCameraScratch.Clear();
        return count;
    }

    /// <summary>
    /// Phát hiệu ứng rung màn hình từ một vị trí trong thế giới tới TẤT CẢ player nằm trong bán kính maxRadius
    /// (tùy chọn yêu cầu camera đang nhìn vào vị trí đó), với cường độ rung giảm tỷ lệ tuyến tính theo khoảng cách.
    /// </summary>
    public static int BroadcastWorldShake(
        Vector3 worldOrigin,
        float maxRadius,
        float maxPositionAmplitude,
        float duration,
        float frequency = 24f,
        float maxRotationAmplitude = 2.4f,
        bool requireLookingAt = true)
    {
        if (maxRadius <= 0f || duration <= 0f || (maxPositionAmplitude <= 0f && maxRotationAmplitude <= 0f))
            return 0;

        CollectCandidateCameras(CandidateCameraScratch);
        int count = 0;

        for (int i = 0; i < CandidateCameraScratch.Count; i++)
        {
            ThirdPersonOrbitCamera cam = CandidateCameraScratch[i];
            if (cam == null)
                continue;

            Vector3 observerPos = cam.GetObserverWorldPosition();
            float distance = Vector3.Distance(observerPos, worldOrigin);
            if (distance >= maxRadius)
                continue;

            if (requireLookingAt && !cam.IsLookingAtWorldPosition(worldOrigin))
                continue;

            float distanceFactor = Mathf.Clamp01(1f - (distance / maxRadius));
            if (distanceFactor <= 0.0001f)
                continue;

            float scaledPosAmp = maxPositionAmplitude * distanceFactor;
            float scaledRotAmp = maxRotationAmplitude * distanceFactor;
            cam.AddShakeInternal(
                scaledPosAmp,
                duration,
                frequency,
                scaledRotAmp,
                worldOrigin,
                hasWorldSource: true,
                distance: distance,
                distanceFactor: distanceFactor);
            count++;
        }

        CandidateCameraScratch.Clear();
        return count;
    }

    /// <summary>Vị trí đại diện của player đang được camera theo dõi (dùng để đo khoảng cách tới nguồn rung).</summary>
    public Vector3 GetObserverWorldPosition()
    {
        if (target != null)
        {
            if (cachedTargetEntityTarget != target)
            {
                cachedTargetEntityTarget = target;
                cachedTargetEntity = target.GetComponent<PlayerEntity>();
            }
            if (cachedTargetEntity != null)
                return cachedTargetEntity.GetAimWorldPosition();

            return target.position + targetOffset;
        }

        return transform.position;
    }

    /// <summary>Kiểm tra camera có đang nhìn vào vị trí worldPosition hay không (nằm trong khung nhìn phía trước camera).</summary>
    public bool IsLookingAtWorldPosition(Vector3 worldPosition)
    {
        Vector3 toPoint = worldPosition - transform.position;
        if (toPoint.sqrMagnitude <= 0.0001f)
            return true;

        if (cachedCamera == null)
            cachedCamera = GetComponent<Camera>();

        if (cachedCamera != null)
        {
            Vector3 vp = cachedCamera.WorldToViewportPoint(worldPosition);
            return vp.z > 0f && vp.x >= 0f && vp.x <= 1f && vp.y >= 0f && vp.y <= 1f;
        }

        float cosLimit = Mathf.Cos(35f * Mathf.Deg2Rad);
        return Vector3.Dot(transform.forward, toPoint.normalized) >= cosLimit;
    }

    private void AddShakeInternal(
        float positionAmplitude,
        float duration,
        float frequency,
        float rotationAmplitude,
        Vector3 sourceWorldPosition,
        bool hasWorldSource,
        float distance,
        float distanceFactor)
    {
        if (duration <= 0f || (positionAmplitude <= 0f && rotationAmplitude <= 0f))
            return;

        nextShakeSeed += 17.43f;
        if (nextShakeSeed > 10000f)
            nextShakeSeed = 11.37f;

        activeShakes.Add(new ActiveCameraShake
        {
            positionAmplitude = Mathf.Max(0f, positionAmplitude),
            rotationAmplitude = Mathf.Max(0f, rotationAmplitude),
            duration = Mathf.Max(0.02f, duration),
            frequency = Mathf.Max(1f, frequency),
            elapsed = 0f,
            seed = nextShakeSeed
        });

        var evt = new CameraShakeEvent(
            this,
            sourceWorldPosition,
            hasWorldSource,
            distance,
            distanceFactor,
            Mathf.Max(0f, positionAmplitude),
            Mathf.Max(0f, rotationAmplitude),
            Mathf.Max(0.02f, duration),
            Mathf.Max(1f, frequency));

        LastShakeEvent = evt;
        ShakeTriggerCount++;
        ShakeTriggered?.Invoke(evt);
        AnyCameraShakeTriggered?.Invoke(evt);
    }

    private void ApplyShakeOffset(float deltaTime)
    {
        if (activeShakes.Count == 0)
        {
            LastShakeLocalPositionOffset = Vector3.zero;
            LastShakeLocalEulerOffset = Vector3.zero;
            return;
        }

        float dt = Mathf.Max(0f, deltaTime);
        Vector3 localPos = Vector3.zero;
        Vector3 localEuler = Vector3.zero;

        for (int i = activeShakes.Count - 1; i >= 0; i--)
        {
            ActiveCameraShake s = activeShakes[i];
            s.elapsed += dt;
            if (s.elapsed >= s.duration)
            {
                activeShakes.RemoveAt(i);
                continue;
            }

            float t = Mathf.Clamp01(s.elapsed / s.duration);
            float decay = Mathf.Pow(1f - t, 1.35f);
            float phase = s.elapsed * s.frequency;
            float w = phase * 6.2831853f;

            // Kết hợp dao động mạnh tức thì ở pha chạm đầu + Perlin noise tự nhiên cho cả dịch chuyển và xoay (pitch/yaw/roll)
            float nx = Mathf.Sin(w * 1.07f + s.seed) * 0.65f
                + (Mathf.PerlinNoise(s.seed, phase) * 2f - 1f) * 0.55f;
            float ny = -Mathf.Cos(w * 0.93f) * 0.65f
                + (Mathf.PerlinNoise(s.seed + 37.13f, phase) * 2f - 1f) * 0.55f;
            float nr = Mathf.Sin(w * 1.23f + s.seed * 0.5f) * 0.65f
                + (Mathf.PerlinNoise(s.seed + 73.91f, phase) * 2f - 1f) * 0.55f;

            float posStrength = s.positionAmplitude * decay;
            float rotStrength = s.rotationAmplitude * decay;

            localPos.x += nx * posStrength;
            localPos.y += ny * posStrength;
            localEuler.x += ny * rotStrength * 0.85f;
            localEuler.y += nx * rotStrength * 0.65f;
            localEuler.z += nr * rotStrength;

            activeShakes[i] = s;
        }

        localPos = Vector3.ClampMagnitude(localPos, 1.8f);
        localEuler.x = Mathf.Clamp(localEuler.x, -12f, 12f);
        localEuler.y = Mathf.Clamp(localEuler.y, -10f, 10f);
        localEuler.z = Mathf.Clamp(localEuler.z, -14f, 14f);

        LastShakeLocalPositionOffset = localPos;
        LastShakeLocalEulerOffset = localEuler;

        if (localPos.sqrMagnitude > 0f || localEuler.sqrMagnitude > 0f)
        {
            Quaternion baseRot = transform.rotation;
            transform.position += baseRot * localPos;
            transform.rotation = baseRot * Quaternion.Euler(localEuler);
        }
    }

    private static void CollectCandidateCameras(List<ThirdPersonOrbitCamera> results)
    {
        results.Clear();
        for (int i = ActiveCameras.Count - 1; i >= 0; i--)
        {
            ThirdPersonOrbitCamera cam = ActiveCameras[i];
            if (cam == null)
            {
                ActiveCameras.RemoveAt(i);
                continue;
            }
            if (cam.isActiveAndEnabled && cam.gameObject.activeInHierarchy)
                results.Add(cam);
        }

        if (!Application.isPlaying)
        {
            ThirdPersonOrbitCamera[] sceneCams = FindObjectsByType<ThirdPersonOrbitCamera>();
            for (int i = 0; i < sceneCams.Length; i++)
            {
                ThirdPersonOrbitCamera cam = sceneCams[i];
                if (cam != null && cam.isActiveAndEnabled && cam.gameObject.activeInHierarchy && !results.Contains(cam))
                    results.Add(cam);
            }
        }
    }
}
