using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Camera-driven Head &amp; Neck look-at IK controller for Hsin-Fox.
///
/// Targets Hsin-Fox.fbx metarig neck/head chain:
/// - spine.009 (lower neck) -> spine.010 (upper neck) -> spine.011 (head/snout)
///
/// Behavior:
/// - Active during Idle, Walk, Run, Swim-Idle, and Swim (with Walk &lt; Idle and Run &lt; Walk scaling).
/// - Disabled cleanly during Jump and Fox/Human morph transitions (Spell1-Fox-Transform, Spell1-Human-Transform).
/// - Tracks the camera directly in the front 180-degree hemisphere and aligns with camera forward in the rear 180-degree hemisphere.
/// - Distributes yaw &amp; pitch progressively across lower neck, upper neck, and head (head carries the largest share).
/// - Runs after HsinMovement (-100), HsinFoxFootIK (0), and camera (200), before MagicaCloth2.
/// </summary>
[DefaultExecutionOrder(250)]
public class HsinFoxHeadLookIK : MonoBehaviour
{
    [Header("Camera & Enable")]
    [Tooltip("Camera transform to track. Auto-resolved from parent HsinMovement or Camera.main when unassigned.")]
    public Transform cameraTransform;

    [Tooltip("Master toggle for fox head/neck look-at.")]
    public bool lookEnabled = true;

    [Tooltip("Only auto-resolve Camera.main when owning player is local (prevents AI bots tracking player camera).")]
    public bool onlyAutoResolveCameraForLocalPlayer = true;

    [HideInInspector]
    public bool suspend;

    [Range(0f, 1f)]
    [Tooltip("Overall blend weight for fox head/neck look-at.")]
    public float lookWeight = 1f;

    [Header("Rig References (Auto-Resolved to Hsin-Fox metarig)")]
    [Tooltip("Lower neck bone (spine.009).")]
    public Transform neckLowerBone;

    [Tooltip("Upper neck bone (spine.010).")]
    public Transform neckUpperBone;

    [Tooltip("Head/snout bone (spine.011).")]
    public Transform headBone;

    [Tooltip("Chest reference bone (spine.008).")]
    public Transform chestBone;

    [Tooltip("Upward offset from head bone pivot to eye level (scaled).")]
    public float fallbackEyeHeightOffset = 0.03f;

    [Header("Angle Limits (Combined Neck + Head)")]
    [Tooltip("Maximum combined horizontal (left/right) look angle in degrees.")]
    [Range(0f, 120f)]
    public float maxYawAngle = 70f;

    [Tooltip("Maximum combined upward pitch angle in degrees.")]
    [Range(0f, 60f)]
    public float maxPitchUpAngle = 25f;

    [Tooltip("Maximum combined downward pitch angle in degrees.")]
    [Range(0f, 60f)]
    public float maxPitchDownAngle = 20f;

    [Header("Neck / Head Rotation Distribution (Head Carries Largest Share)")]
    [Tooltip("Fraction of total angle carried by lower neck (spine.009).")]
    [Range(0f, 0.35f)]
    public float lowerNeckShare = 0.14f;

    [Tooltip("Fraction of total angle carried by upper neck (spine.010).")]
    [Range(0f, 0.40f)]
    public float upperNeckShare = 0.24f;

    [Header("Smoothing & Hemisphere Transitions")]
    [Tooltip("Smooth time (seconds) for normal horizontal yaw tracking.")]
    [Min(0f)]
    public float yawSmoothTime = 0.16f;

    [Tooltip("Smooth time (seconds) for vertical pitch tracking.")]
    [Min(0f)]
    public float pitchSmoothTime = 0.14f;

    [Tooltip("Maximum angular speed (deg/s) during same-hemisphere tracking.")]
    [Min(30f)]
    public float maxAngularSpeed = 240f;

    [Tooltip("Smooth time (seconds) used when crossing between front and rear hemispheres or resuming after actions.")]
    [Min(0.05f)]
    public float hemisphereTransitionSmoothTime = 0.45f;

    [Tooltip("Maximum angular speed (deg/s) during hemisphere crossings or post-action resume turns.")]
    [Min(15f)]
    public float hemisphereTransitionMaxSpeed = 105f;

    [Tooltip("Angular deadband (degrees) around +/-90 deg side crossing to prevent rapid flipping.")]
    [Range(0f, 10f)]
    public float hemisphereHysteresisAngle = 2.0f;

    [Header("State Strength Scaling & Blending")]
    [Range(0f, 1f)]
    public float idleLookWeight = 1f;

    [Range(0f, 1f)]
    public float walkLookWeight = 0.55f;

    [Range(0f, 1f)]
    public float runLookWeight = 0.35f;

    [Min(0.05f)]
    public float weightBlendInSmoothTime = 0.42f;

    [Min(0.2f)]
    public float weightBlendInMaxSpeed = 2.2f;

    [Min(0.05f)]
    public float moveWeightRelaxSmoothTime = 0.28f;

    [Min(0.5f)]
    public float weightBlendOutSpeed = 7.5f;

    [Tooltip("Compensate for the animated head direction so total world gaze hits clamped limits accurately.")]
    public bool compensateAnimatedHeadPose = true;

    [Header("Debug")]
    public bool drawDebugGizmos = false;

    private static readonly Dictionary<string, Transform> BoneLookupCache =
        new Dictionary<string, Transform>(128);

    private Animator _animator;
    private HsinMovement _movement;

    private bool _rigResolved;
    private bool _headAxesCalibrated;
    private Vector3 _headLocalForward = Vector3.forward;
    private Vector3 _headLocalUp = Vector3.up;
    private Camera _cachedMainCamera;

    private float _masterWeight;
    private float _targetStateWeight;
    private float _weightVelocity;

    private float _currentYaw;
    private float _currentPitch;
    private float _targetYaw;
    private float _targetPitch;
    private float _yawVelocity;
    private float _pitchVelocity;
    private bool _hasInitializedAngles;

    private bool _hasHemisphereState;
    private bool _isCameraInFrontHemisphere;
    private float _hemisphereTransitionBlend;

    private float _lastAppliedTotalYaw;
    private float _lastAppliedTotalPitch;
    private float _lastAppliedLowerNeckYaw;
    private float _lastAppliedLowerNeckPitch;
    private float _lastAppliedUpperNeckYaw;
    private float _lastAppliedUpperNeckPitch;
    private float _lastAppliedHeadYaw;
    private float _lastAppliedHeadPitch;

    private Vector3 _lastHeadOrigin;
    private Vector3 _lastDesiredWorldDirection = Vector3.forward;

    public bool IsRigResolved => _rigResolved;
    public bool IsCameraInFrontHemisphere => _isCameraInFrontHemisphere;
    public float MasterWeight => _masterWeight;
    public float TargetStateWeight => _targetStateWeight;
    public float CurrentYaw => _currentYaw;
    public float CurrentPitch => _currentPitch;
    public float TargetYaw => _targetYaw;
    public float TargetPitch => _targetPitch;
    public float LastAppliedTotalYaw => _lastAppliedTotalYaw;
    public float LastAppliedTotalPitch => _lastAppliedTotalPitch;
    public float LastAppliedLowerNeckYaw => _lastAppliedLowerNeckYaw;
    public float LastAppliedLowerNeckPitch => _lastAppliedLowerNeckPitch;
    public float LastAppliedUpperNeckYaw => _lastAppliedUpperNeckYaw;
    public float LastAppliedUpperNeckPitch => _lastAppliedUpperNeckPitch;
    public float LastAppliedHeadYaw => _lastAppliedHeadYaw;
    public float LastAppliedHeadPitch => _lastAppliedHeadPitch;
    public Vector3 HeadLocalForward => _headLocalForward;
    public Vector3 HeadLocalUp => _headLocalUp;
    public Vector3 HeadWorldForward => headBone != null
        ? headBone.TransformDirection(_headLocalForward).normalized
        : transform.forward;

    private float SafeTotalNeckShare => Mathf.Clamp(lowerNeckShare + upperNeckShare, 0f, 0.49f);

    private void Reset()
    {
        ResolveRig();
    }

    private void Awake()
    {
        Initialize();
    }

    private void OnEnable()
    {
        if (!_rigResolved)
            ResolveRig();
    }

    /// <summary>
    /// Initializes references and resolves Hsin-Fox's neck and head bone chain.
    /// </summary>
    public void Initialize()
    {
        if (_animator == null)
        {
            _animator = GetComponent<Animator>();
            if (_animator == null) _animator = GetComponentInChildren<Animator>(true);
        }

        if (_movement == null)
            _movement = GetComponentInParent<HsinMovement>();

        if (!_rigResolved || headBone == null)
            ResolveRig();
    }

    /// <summary>
    /// Resolves spine.008 (chest), spine.009 (lower neck), spine.010 (upper neck), and spine.011 (head).
    /// </summary>
    public void ResolveRig()
    {
        Transform skeletonRoot = FindDescendantByName(transform, "metarig") ?? transform;
        BuildBoneLookup(skeletonRoot);

        if (chestBone == null)
            chestBone = LookupBone("spine.008");

        if (neckLowerBone == null)
            neckLowerBone = LookupBone("spine.009");

        if (neckUpperBone == null)
            neckUpperBone = LookupBone("spine.010");

        if (headBone == null)
            headBone = LookupBone("spine.011");

        BoneLookupCache.Clear();

        _rigResolved = headBone != null && (neckLowerBone != null || neckUpperBone != null);
        if (_rigResolved && !_headAxesCalibrated)
            CalibrateHeadAxesFromCurrentPose();
    }

    /// <summary>
    /// Captures head bone forward and up vectors in local space relative to character root.
    /// </summary>
    public void CalibrateHeadAxesFromCurrentPose()
    {
        if (headBone == null) return;

        Vector3 charUp = transform.up.sqrMagnitude > 0.0001f ? transform.up.normalized : Vector3.up;
        Vector3 charForward = Vector3.ProjectOnPlane(transform.forward, charUp);
        if (charForward.sqrMagnitude < 0.0001f)
            charForward = transform.forward.normalized;
        else
            charForward.Normalize();

        Vector3 localFwd = headBone.InverseTransformDirection(charForward);
        Vector3 localUp = headBone.InverseTransformDirection(charUp);

        _headLocalForward = localFwd.sqrMagnitude > 0.0001f ? localFwd.normalized : Vector3.forward;
        _headLocalUp = localUp.sqrMagnitude > 0.0001f ? localUp.normalized : Vector3.up;
        _headAxesCalibrated = true;
    }

    /// <summary>
    /// Resets smoothed runtime angular and hemisphere tracking state.
    /// </summary>
    public void ResetRuntimeState()
    {
        _currentYaw = 0f;
        _currentPitch = 0f;
        _targetYaw = 0f;
        _targetPitch = 0f;
        _yawVelocity = 0f;
        _pitchVelocity = 0f;
        _lastAppliedTotalYaw = 0f;
        _lastAppliedTotalPitch = 0f;
        _lastAppliedLowerNeckYaw = 0f;
        _lastAppliedLowerNeckPitch = 0f;
        _lastAppliedUpperNeckYaw = 0f;
        _lastAppliedUpperNeckPitch = 0f;
        _lastAppliedHeadYaw = 0f;
        _lastAppliedHeadPitch = 0f;
        _hasHemisphereState = false;
        _hemisphereTransitionBlend = 0f;
        _weightVelocity = 0f;
        _hasInitializedAngles = false;
    }

    private void LateUpdate()
    {
        EvaluateStep(Time.deltaTime);
    }

    /// <summary>
    /// Evaluates one deterministic step of fox head/neck look-at IK against the current animated pose.
    /// Pass dt &lt;= 0 for instantaneous evaluation (no smoothing lag).
    /// </summary>
    public void EvaluateStep(float dt)
    {
        if (!_rigResolved || headBone == null)
        {
            Initialize();
            if (!_rigResolved || headBone == null)
                return;
        }

        Transform activeCam = ResolveCameraTransform();
        if (activeCam == null && _masterWeight <= 0.0005f)
        {
            _targetStateWeight = 0f;
            return;
        }

        float prevMasterWeight = _masterWeight;
        _targetStateWeight = EvaluateTargetStateWeight(activeCam);
        UpdateMasterWeight(_targetStateWeight, dt);

        if (_masterWeight <= 0.0005f || lookWeight <= 0.0005f || activeCam == null)
        {
            ClearAppliedDeltas();
            if (_targetStateWeight <= 0.0005f && _masterWeight <= 0.0005f)
                ResetRuntimeState();
            return;
        }

        Vector3 refUp = transform.up.sqrMagnitude > 0.0001f ? transform.up.normalized : Vector3.up;
        Vector3 refForward = Vector3.ProjectOnPlane(transform.forward, refUp);
        if (refForward.sqrMagnitude < 0.0001f)
            refForward = transform.forward.normalized;
        else
            refForward.Normalize();
        Vector3 refRight = Vector3.Cross(refUp, refForward).normalized;

        float animYaw = 0f;
        float animPitch = 0f;
        if (compensateAnimatedHeadPose)
        {
            Vector3 animHeadFwd = headBone.TransformDirection(_headLocalForward);
            if (animHeadFwd.sqrMagnitude > 0.0001f)
            {
                animHeadFwd.Normalize();
                float ax = Vector3.Dot(animHeadFwd, refRight);
                float ay = Vector3.Dot(animHeadFwd, refUp);
                float az = Vector3.Dot(animHeadFwd, refForward);
                animPitch = Mathf.Asin(Mathf.Clamp(ay, -1f, 1f)) * Mathf.Rad2Deg;
                if (ax * ax + az * az > 0.0025f)
                    animYaw = Mathf.Atan2(ax, az) * Mathf.Rad2Deg;
            }
        }

        Vector3 headOrigin = GetHeadLookOrigin(refUp);
        _lastHeadOrigin = headOrigin;

        Vector3 toCameraWorld = activeCam.position - headOrigin;
        Vector3 toCameraFlat = Vector3.ProjectOnPlane(activeCam.position - transform.position, refUp);
        if (toCameraFlat.sqrMagnitude < 1e-6f)
            toCameraFlat = Vector3.ProjectOnPlane(-activeCam.forward, refUp);

        float frontDot = toCameraFlat.sqrMagnitude > 1e-6f
            ? Vector3.Dot(toCameraFlat.normalized, refForward)
            : 1f;

        if (UpdateHemisphereState(frontDot, dt) && dt > 0f)
        {
            _hemisphereTransitionBlend = 1f;
            float speedCap = Mathf.Min(maxAngularSpeed, hemisphereTransitionMaxSpeed);
            _yawVelocity = Mathf.Clamp(_yawVelocity, -speedCap, speedCap);
            _pitchVelocity = Mathf.Clamp(_pitchVelocity, -speedCap, speedCap);
        }

        Vector3 desiredWorldDir = _isCameraInFrontHemisphere
            ? (toCameraWorld.sqrMagnitude > 1e-6f ? toCameraWorld.normalized : (-activeCam.forward).normalized)
            : (activeCam.forward.sqrMagnitude > 1e-6f ? activeCam.forward.normalized : refForward);
        _lastDesiredWorldDirection = desiredWorldDir;

        float localX = Vector3.Dot(desiredWorldDir, refRight);
        float localY = Vector3.Dot(desiredWorldDir, refUp);
        float localZ = Vector3.Dot(desiredWorldDir, refForward);

        float rawPitch = Mathf.Asin(Mathf.Clamp(localY, -1f, 1f)) * Mathf.Rad2Deg;
        float horizSq = localX * localX + localZ * localZ;
        float rawYaw = horizSq > 0.0025f ? Mathf.Atan2(localX, localZ) * Mathf.Rad2Deg : 0f;

        _targetYaw = Mathf.Clamp(rawYaw, -maxYawAngle, maxYawAngle);
        _targetPitch = Mathf.Clamp(rawPitch, -maxPitchDownAngle, maxPitchUpAngle);

        UpdateSmoothedAngles(dt, prevMasterWeight, animYaw, animPitch);

        float effectiveWeight = Mathf.Clamp01(_masterWeight) * Mathf.Clamp01(lookWeight);
        float deltaYaw;
        float deltaPitch;
        if (compensateAnimatedHeadPose)
        {
            float blendedTargetYaw = Mathf.Lerp(animYaw, _currentYaw, effectiveWeight);
            float blendedTargetPitch = Mathf.Lerp(animPitch, _currentPitch, effectiveWeight);
            deltaYaw = Mathf.Clamp(blendedTargetYaw - animYaw, -(maxYawAngle + 25f), maxYawAngle + 25f);
            deltaPitch = Mathf.Clamp(blendedTargetPitch - animPitch, -(maxPitchDownAngle + 15f), maxPitchUpAngle + 15f);
        }
        else
        {
            deltaYaw = _currentYaw * effectiveWeight;
            deltaPitch = _currentPitch * effectiveWeight;
        }

        DistributeAndApplyRotations(in refUp, in refRight, animYaw, animPitch, deltaYaw, deltaPitch);
    }

    private void UpdateSmoothedAngles(float dt, float prevMasterWeight, float animYaw, float animPitch)
    {
        if (dt <= 0f)
        {
            _currentYaw = _targetYaw;
            _currentPitch = _targetPitch;
            _yawVelocity = 0f;
            _pitchVelocity = 0f;
            _hemisphereTransitionBlend = 0f;
            _hasInitializedAngles = true;
            return;
        }

        if (!_hasInitializedAngles)
        {
            bool resumingFromInactive = prevMasterWeight <= 0.01f;
            if (resumingFromInactive)
            {
                _currentYaw = Mathf.Clamp(animYaw, -maxYawAngle, maxYawAngle);
                _currentPitch = Mathf.Clamp(animPitch, -maxPitchDownAngle, maxPitchUpAngle);
                _hemisphereTransitionBlend = 1f;
            }
            else
            {
                _currentYaw = _targetYaw;
                _currentPitch = _targetPitch;
                _hemisphereTransitionBlend = 0f;
            }
            _yawVelocity = 0f;
            _pitchVelocity = 0f;
            _hasInitializedAngles = true;
        }

        float transBlend = SmoothStep(0f, 1f, _hemisphereTransitionBlend);
        float activeYawSmooth = Mathf.Lerp(yawSmoothTime, Mathf.Max(yawSmoothTime, hemisphereTransitionSmoothTime), transBlend);
        float activePitchSmooth = Mathf.Lerp(pitchSmoothTime, Mathf.Max(pitchSmoothTime, hemisphereTransitionSmoothTime * 0.7f), transBlend);
        float activeMaxSpeed = Mathf.Lerp(maxAngularSpeed, Mathf.Min(maxAngularSpeed, hemisphereTransitionMaxSpeed), transBlend);

        _currentYaw = activeYawSmooth > 0.0001f
            ? Mathf.SmoothDamp(_currentYaw, _targetYaw, ref _yawVelocity, activeYawSmooth, activeMaxSpeed, dt)
            : Mathf.MoveTowards(_currentYaw, _targetYaw, activeMaxSpeed * dt);

        _currentPitch = activePitchSmooth > 0.0001f
            ? Mathf.SmoothDamp(_currentPitch, _targetPitch, ref _pitchVelocity, activePitchSmooth, activeMaxSpeed, dt)
            : Mathf.MoveTowards(_currentPitch, _targetPitch, activeMaxSpeed * dt);

        if (_hemisphereTransitionBlend > 0f
            && Mathf.Abs(_targetYaw - _currentYaw) < 8f
            && Mathf.Abs(_targetPitch - _currentPitch) < 5f)
        {
            _hemisphereTransitionBlend = Mathf.MoveTowards(_hemisphereTransitionBlend, 0f, dt / 0.35f);
        }

        _currentYaw = Mathf.Clamp(_currentYaw, -maxYawAngle, maxYawAngle);
        _currentPitch = Mathf.Clamp(_currentPitch, -maxPitchDownAngle, maxPitchUpAngle);
    }

    private void DistributeAndApplyRotations(
        in Vector3 refUp,
        in Vector3 refRight,
        float animYaw,
        float animPitch,
        float deltaYaw,
        float deltaPitch)
    {
        float totalNeck = SafeTotalNeckShare;
        float rawLower = neckLowerBone != null ? Mathf.Max(0f, lowerNeckShare) : 0f;
        float rawUpper = neckUpperBone != null ? Mathf.Max(0f, upperNeckShare) : 0f;
        float neckSum = rawLower + rawUpper;
        if (neckSum > totalNeck && neckSum > 0.0001f)
        {
            float scale = totalNeck / neckSum;
            rawLower *= scale;
            rawUpper *= scale;
            neckSum = totalNeck;
        }
        float headShare = 1f - neckSum;

        _lastAppliedTotalYaw = deltaYaw;
        _lastAppliedTotalPitch = deltaPitch;
        _lastAppliedLowerNeckYaw = deltaYaw * rawLower;
        _lastAppliedLowerNeckPitch = deltaPitch * rawLower;
        _lastAppliedUpperNeckYaw = deltaYaw * rawUpper;
        _lastAppliedUpperNeckPitch = deltaPitch * rawUpper;
        _lastAppliedHeadYaw = deltaYaw * headShare;
        _lastAppliedHeadPitch = deltaPitch * headShare;

        Quaternion basePose = Quaternion.AngleAxis(animYaw, refUp) * Quaternion.AngleAxis(-animPitch, refRight);
        Quaternion invBasePose = Quaternion.Inverse(basePose);

        float cumLower = rawLower;
        float cumUpper = rawLower + rawUpper;

        Quaternion lowerPose = Quaternion.AngleAxis(animYaw + deltaYaw * cumLower, refUp)
            * Quaternion.AngleAxis(-(animPitch + deltaPitch * cumLower), refRight);
        Quaternion upperPose = Quaternion.AngleAxis(animYaw + deltaYaw * cumUpper, refUp)
            * Quaternion.AngleAxis(-(animPitch + deltaPitch * cumUpper), refRight);
        Quaternion finalPose = Quaternion.AngleAxis(animYaw + deltaYaw, refUp)
            * Quaternion.AngleAxis(-(animPitch + deltaPitch), refRight);

        Quaternion animLowerRot = neckLowerBone != null ? neckLowerBone.rotation : Quaternion.identity;
        Quaternion animUpperRot = neckUpperBone != null ? neckUpperBone.rotation : Quaternion.identity;
        Quaternion animHeadRot = headBone.rotation;

        if (neckLowerBone != null)
            neckLowerBone.rotation = (lowerPose * invBasePose) * animLowerRot;

        if (neckUpperBone != null)
            neckUpperBone.rotation = (upperPose * invBasePose) * animUpperRot;

        headBone.rotation = (finalPose * invBasePose) * animHeadRot;
    }

    private void ClearAppliedDeltas()
    {
        _lastAppliedTotalYaw = 0f;
        _lastAppliedTotalPitch = 0f;
        _lastAppliedLowerNeckYaw = 0f;
        _lastAppliedLowerNeckPitch = 0f;
        _lastAppliedUpperNeckYaw = 0f;
        _lastAppliedUpperNeckPitch = 0f;
        _lastAppliedHeadYaw = 0f;
        _lastAppliedHeadPitch = 0f;
    }

    private Transform ResolveCameraTransform()
    {
        if (cameraTransform != null)
            return cameraTransform;

        if (_movement != null)
        {
            if (onlyAutoResolveCameraForLocalPlayer && !_movement.isLocalPlayer)
                return null;

            if (_movement.cameraTransform != null)
                return _movement.cameraTransform;
        }

        if (_cachedMainCamera == null || !_cachedMainCamera.isActiveAndEnabled)
            _cachedMainCamera = Camera.main;
        return _cachedMainCamera != null ? _cachedMainCamera.transform : null;
    }

    /// <summary>
    /// Computes target look-at strength [0..1] for Hsin-Fox's current state.
    /// </summary>
    public float EvaluateTargetStateWeight(Transform activeCam)
    {
        if (!lookEnabled || suspend || activeCam == null)
            return 0f;

        if (_movement != null)
        {
            if (_movement.IsAttackLocked || _movement.IsExternallyActionLocked)
                return 0f;

            if (_movement.Entity != null && (!_movement.Entity.IsAlive || _movement.Entity.IsStunned))
                return 0f;
        }

        float gaitWeight = _movement != null
            ? GetGaitLookWeight(_movement.CurrentGait)
            : Mathf.Clamp01(idleLookWeight);

        if (Application.isPlaying
            && _animator != null
            && _animator.isActiveAndEnabled
            && _animator.isInitialized
            && _animator.runtimeAnimatorController != null
            && _animator.layerCount > 0)
        {
            float animWeight = GetAnimatorStateLookWeight(_animator.GetCurrentAnimatorStateInfo(0));
            if (_animator.IsInTransition(0))
            {
                float nextWeight = GetAnimatorStateLookWeight(_animator.GetNextAnimatorStateInfo(0));
                animWeight = Mathf.Min(animWeight, nextWeight);
            }

            return Mathf.Min(gaitWeight, animWeight);
        }

        return gaitWeight;
    }

    public float GetGaitLookWeight(HsinMovement.Gait gait)
    {
        switch (gait)
        {
            case HsinMovement.Gait.Idle:
                return Mathf.Clamp01(idleLookWeight);
            case HsinMovement.Gait.Walk:
                return Mathf.Clamp(walkLookWeight, 0f, idleLookWeight);
            case HsinMovement.Gait.Run:
            case HsinMovement.Gait.Sprint:
                return Mathf.Clamp(runLookWeight, 0f, walkLookWeight);
            default:
                return Mathf.Clamp01(idleLookWeight);
        }
    }

    /// <summary>
    /// Evaluates HsinFox_AnimatorController states:
    /// Idle / Swim-Idle -> idleLookWeight; Walk / Swim -> walkLookWeight; Run -> runLookWeight;
    /// Jump / Spell1 morph transitions / unknown states -> 0.
    /// </summary>
    private static readonly int T_Air = Animator.StringToHash("Air");
    private static readonly int T_Spell = Animator.StringToHash("Spell");
    private static readonly int T_Attack = Animator.StringToHash("Attack");
    private static readonly int T_AttackEnd = Animator.StringToHash("AttackEnd");
    private static readonly int T_Emote = Animator.StringToHash("Emote");
    private static readonly int T_Death = Animator.StringToHash("Death");
    private static readonly int T_Stun = Animator.StringToHash("Stun");
    private static readonly int T_Idle = Animator.StringToHash("Idle");
    private static readonly int T_Move = Animator.StringToHash("Move");
    private static readonly int H_Jump = Animator.StringToHash("Jump");
    private static readonly int H_Spell1Fox = Animator.StringToHash("Spell1-Fox-Transform");
    private static readonly int H_Spell1Human = Animator.StringToHash("Spell1-Human-Transform");
    private static readonly int H_Idle = Animator.StringToHash("Idle");
    private static readonly int H_SwimIdle = Animator.StringToHash("Swim-Idle");
    private static readonly int H_Run = Animator.StringToHash("Run");
    private static readonly int H_Walk = Animator.StringToHash("Walk");
    private static readonly int H_Swim = Animator.StringToHash("Swim");

    public float GetAnimatorStateLookWeight(in AnimatorStateInfo state)
    {
        int t = state.tagHash;
        int h = state.shortNameHash;
        if (t == T_Air
            || t == T_Spell
            || t == T_Attack
            || t == T_AttackEnd
            || t == T_Emote
            || t == T_Death
            || t == T_Stun
            || h == H_Jump
            || h == H_Spell1Fox
            || h == H_Spell1Human)
        {
            return 0f;
        }

        if (t == T_Idle || h == H_Idle || h == H_SwimIdle)
            return Mathf.Clamp01(idleLookWeight);

        if (h == H_Run)
            return Mathf.Clamp(runLookWeight, 0f, walkLookWeight);

        if (t == T_Move || h == H_Walk || h == H_Swim)
            return Mathf.Clamp(walkLookWeight, 0f, idleLookWeight);

        return 0f;
    }

    private void UpdateMasterWeight(float targetWeight, float dt)
    {
        targetWeight = Mathf.Clamp01(targetWeight);
        if (dt <= 0f)
        {
            _masterWeight = targetWeight;
            _weightVelocity = 0f;
            return;
        }

        if (targetWeight <= 0.001f)
        {
            _masterWeight = Mathf.MoveTowards(_masterWeight, 0f, weightBlendOutSpeed * dt);
            _weightVelocity = 0f;
            return;
        }

        if (targetWeight >= _masterWeight)
        {
            _masterWeight = Mathf.SmoothDamp(
                _masterWeight,
                targetWeight,
                ref _weightVelocity,
                Mathf.Max(0.05f, weightBlendInSmoothTime),
                Mathf.Max(0.2f, weightBlendInMaxSpeed),
                dt);
        }
        else
        {
            _masterWeight = Mathf.SmoothDamp(
                _masterWeight,
                targetWeight,
                ref _weightVelocity,
                Mathf.Max(0.05f, moveWeightRelaxSmoothTime),
                Mathf.Max(0.5f, weightBlendInMaxSpeed * 1.4f),
                dt);
        }

        _masterWeight = Mathf.Clamp01(_masterWeight);
    }

    private bool UpdateHemisphereState(float frontDot, float dt)
    {
        bool hadPrev = _hasHemisphereState;
        bool prevFront = _isCameraInFrontHemisphere;

        if (!_hasHemisphereState || dt <= 0f || hemisphereHysteresisAngle <= 0.001f)
        {
            _isCameraInFrontHemisphere = frontDot >= 0f;
            _hasHemisphereState = true;
            return hadPrev && (_isCameraInFrontHemisphere != prevFront);
        }

        float hystDot = Mathf.Sin(hemisphereHysteresisAngle * Mathf.Deg2Rad);
        if (_isCameraInFrontHemisphere)
        {
            if (frontDot < -hystDot)
                _isCameraInFrontHemisphere = false;
        }
        else if (frontDot >= hystDot)
        {
            _isCameraInFrontHemisphere = true;
        }

        return _isCameraInFrontHemisphere != prevFront;
    }

    private Vector3 GetHeadLookOrigin(Vector3 refUp)
    {
        if (headBone != null)
        {
            float scale = Mathf.Max(0.01f, transform.lossyScale.y);
            return headBone.position + refUp * (fallbackEyeHeightOffset * scale);
        }

        return transform.position + refUp * 0.50f;
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / Mathf.Max(0.0001f, edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    private static void BuildBoneLookup(Transform root)
    {
        BoneLookupCache.Clear();
        if (root == null) return;
        PopulateBoneLookup(root);
    }

    private static void PopulateBoneLookup(Transform current)
    {
        if (!BoneLookupCache.ContainsKey(current.name))
            BoneLookupCache.Add(current.name, current);
        for (int i = 0; i < current.childCount; i++)
            PopulateBoneLookup(current.GetChild(i));
    }

    private static Transform LookupBone(string boneName)
    {
        return BoneLookupCache.TryGetValue(boneName, out Transform found) ? found : null;
    }

    private static Transform FindDescendantByName(Transform root, string targetName)
    {
        if (root == null || string.IsNullOrEmpty(targetName)) return null;
        if (root.name == targetName) return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform hit = FindDescendantByName(root.GetChild(i), targetName);
            if (hit != null) return hit;
        }
        return null;
    }

    private void OnDrawGizmosSelected()
    {
        if (!drawDebugGizmos || headBone == null)
            return;

        Vector3 origin = _lastHeadOrigin != Vector3.zero ? _lastHeadOrigin : headBone.position;
        Gizmos.color = _isCameraInFrontHemisphere ? Color.cyan : Color.yellow;
        Gizmos.DrawLine(origin, origin + _lastDesiredWorldDirection * 0.7f);

        Gizmos.color = Color.green;
        Gizmos.DrawLine(origin, origin + HeadWorldForward * 0.5f);
    }
}
