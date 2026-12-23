using UnityEngine;
using Game.Champions.Hsin;

/// <summary>
/// Camera-driven Head &amp; Neck look-at controller for Hsin.
///
/// Behavior:
/// - Active ONLY during Idle and locomotion (Walk / Run / Run-Hash / Swim / Stop).
///   Completely disabled (smoothly blended to 0) during attacks (Attack1..4, Jump-Attack, AttackEnd),
///   skills/spells (Spell1 Fox Transform, Spell2, Spell3), jumps, emotes, stun, and death.
/// - Moving states use reduced look-at strength (Walk &lt; Idle, Run/Sprint &lt; Walk) so movement looks natural.
/// - When the camera is in the front 180-degree hemisphere of Hsin, the head turns to look directly at the camera.
/// - When the camera is in the rear 180-degree hemisphere of Hsin, the head turns to look along the camera's forward direction.
/// - Drives Hsin's deforming neck &amp; head chain (ORG-Bip001Neck / ORG-Bip001Head) and keeps parallel DEF/control chains
///   synchronized so skinning, facial bones, hair bones, and MagicaCloth2 collision capsules stay aligned.
/// - Distributes rotation across neck and head with head always taking a larger angle than neck (default 65% head / 35% neck).
/// - Enforces combined (neck + head) angular limits: +/-70 deg horizontal (yaw), +20 deg up, -10 deg down.
/// - Uses gentle, natural slow-turn damping whenever the camera crosses between the front and rear 180-degree hemispheres.
/// </summary>
[DefaultExecutionOrder(250)] // Runs after HsinMovement (-100), HsinFootIK (0), and ThirdPersonOrbitCamera (200), before MagicaCloth2
public class HsinHeadLookIK : MonoBehaviour
{
    [Header("Camera & Enable")]
    [Tooltip("Camera transform to track. Auto-resolved from HsinMovement or Camera.main when unassigned.")]
    public Transform cameraTransform;

    [Tooltip("Master toggle for head/neck look-at.")]
    public bool lookEnabled = true;

    [Tooltip("Only auto-resolve Camera.main when this Hsin is the local player (prevents bots from tracking the player camera).")]
    public bool onlyAutoResolveCameraForLocalPlayer = true;

    [HideInInspector]
    public bool suspend;

    [Range(0f, 1f)]
    [Tooltip("Overall blend weight for head/neck look-at.")]
    public float lookWeight = 1f;

    [Header("Rig References (Auto-Resolved if Unassigned)")]
    [Tooltip("Primary deforming neck bone (ORG-Bip001Neck).")]
    public Transform neckBone;

    [Tooltip("Primary deforming head bone (ORG-Bip001Head).")]
    public Transform headBone;

    [Tooltip("Optional upper spine/chest reference bone (ORG-Bip001Spine2).")]
    public Transform chestBone;

    [Tooltip("Upward offset from head bone pivot to eye level (meters at character scale 1) used if eye bones are unavailable.")]
    public float fallbackEyeHeightOffset = 0.085f;

    [Header("Angle Limits (Combined Neck + Head)")]
    [Tooltip("Maximum combined horizontal (left/right) rotation angle in degrees.")]
    [Range(0f, 120f)]
    public float maxYawAngle = 70f;

    [Tooltip("Maximum combined upward pitch angle in degrees.")]
    [Range(0f, 60f)]
    public float maxPitchUpAngle = 20f;

    [Tooltip("Maximum combined downward pitch angle in degrees.")]
    [Range(0f, 60f)]
    public float maxPitchDownAngle = 10f;

    [Header("Neck / Head Rotation Split (Head > Neck)")]
    [Tooltip("Fraction of total rotation carried by the neck (strictly < 0.5 so head always rotates more than neck).")]
    [Range(0.05f, 0.49f)]
    public float neckRotationShare = 0.35f;

    [Header("Smoothing & Transitions")]
    [Tooltip("Smooth time (seconds) for normal horizontal yaw tracking within the same hemisphere.")]
    [Min(0f)]
    public float yawSmoothTime = 0.16f;

    [Tooltip("Smooth time (seconds) for vertical pitch tracking.")]
    [Min(0f)]
    public float pitchSmoothTime = 0.14f;

    [Tooltip("Maximum angular tracking speed (deg/s) during normal same-hemisphere tracking.")]
    [Min(30f)]
    public float maxAngularSpeed = 240f;

    [Tooltip("Slower smooth time (seconds) used when the camera crosses hemispheres or when resuming after an action ends.")]
    [Min(0.05f)]
    public float hemisphereTransitionSmoothTime = 0.45f;

    [Tooltip("Maximum angular speed (deg/s) during hemisphere crossings or post-action resume turns so the head never whips abruptly.")]
    [Min(15f)]
    public float hemisphereTransitionMaxSpeed = 105f;

    [Tooltip("Small angular deadband (degrees) around the +/-90 deg side boundary to prevent rapid flipping.")]
    [Range(0f, 10f)]
    public float hemisphereHysteresisAngle = 2.0f;

    [Tooltip("SmoothDamp time (seconds) when head look-at strength increases (stopping Walk/Run -> Idle, or returning after Attack/Spell ends). Larger = slower, more natural turn.")]
    [Min(0.05f)]
    public float weightBlendInSmoothTime = 0.42f;

    [Tooltip("Maximum rate (weight/sec) at which head look-at strength increases when stopping movement or finishing an action.")]
    [Min(0.2f)]
    public float weightBlendInMaxSpeed = 1.35f;

    [Tooltip("SmoothDamp time (seconds) when relaxing look-at strength from Idle -> Walk/Run.")]
    [Min(0.05f)]
    public float moveWeightRelaxSmoothTime = 0.30f;

    [Tooltip("Speed at which look weight blends out when entering Attack, Spell, Jump, Emote, Stun, or Death.")]
    [Min(0.5f)]
    public float weightBlendOutSpeed = 14f;

    [Header("State Strength Scaling (Idle vs Moving)")]
    [Tooltip("Head look-at strength while Idle / Swim-Idle (full strength).")]
    [Range(0f, 1f)]
    public float idleLookWeight = 1.0f;

    [Tooltip("Reduced head look-at strength while Walking / Swimming / Stopping.")]
    [Range(0f, 1f)]
    public float walkLookWeight = 0.55f;

    [Tooltip("Further reduced head look-at strength while Running / Sprinting (Run / Run-Hash).")]
    [Range(0f, 1f)]
    public float runLookWeight = 0.35f;

    [Tooltip("Compensate subtle animated head sway so the head points accurately at the camera or camera direction.")]
    public bool compensateAnimatedHeadPose = true;

    [Header("Debug")]
    public bool drawDebugGizmos = false;

    private const string SkeletonRootName = "RIG-R2T1XinMd10011_LOD0_Skeleton";

    [System.NonSerialized] private Animator _animator;
    [System.NonSerialized] private HsinMovement _movement;
    [System.NonSerialized] private HsinCombat _combat;
    [System.NonSerialized] private Transform _skeletonRoot;

    // Parallel chains kept in sync with ORG-Bip001Neck / ORG-Bip001Head
    [System.NonSerialized] private Transform _defNeckBone;
    [System.NonSerialized] private Transform _defHeadBone;
    [System.NonSerialized] private Transform _ctrlNeckBone;
    [System.NonSerialized] private Transform _ctrlHeadBone;
    [System.NonSerialized] private Transform _rawNeckBone;
    [System.NonSerialized] private Transform _rawHeadBone;

    // Optional facial eye bones for accurate eye-level origin
    [System.NonSerialized] private Transform _leftEyeLineBone;
    [System.NonSerialized] private Transform _rightEyeLineBone;

    // Calibrated head anatomical axes in headBone local space
    [System.NonSerialized] private Vector3 _headLocalForward = Vector3.forward;
    [System.NonSerialized] private Vector3 _headLocalUp = Vector3.up;
    [System.NonSerialized] private bool _rigResolved;
    [System.NonSerialized] private bool _headAxesCalibrated;
    [System.NonSerialized] private Camera _cachedMainCamera;

    // Runtime state
    [System.NonSerialized] private float _masterWeight;
    [System.NonSerialized] private float _weightVelocity;
    [System.NonSerialized] private float _targetStateWeight;
    [System.NonSerialized] private float _currentYaw;
    [System.NonSerialized] private float _currentPitch;
    [System.NonSerialized] private float _yawVelocity;
    [System.NonSerialized] private float _pitchVelocity;
    [System.NonSerialized] private bool _hasHemisphereState;
    [System.NonSerialized] private bool _isCameraInFrontHemisphere;
    [System.NonSerialized] private float _hemisphereTransitionBlend;
    [System.NonSerialized] private bool _hasInitializedAngles;

    // Telemetry / Verification state
    [System.NonSerialized] private float _targetYaw;
    [System.NonSerialized] private float _targetPitch;
    [System.NonSerialized] private float _lastAppliedTotalYaw;
    [System.NonSerialized] private float _lastAppliedTotalPitch;
    [System.NonSerialized] private float _lastAppliedNeckYaw;
    [System.NonSerialized] private float _lastAppliedNeckPitch;
    [System.NonSerialized] private float _lastAppliedHeadYaw;
    [System.NonSerialized] private float _lastAppliedHeadPitch;
    [System.NonSerialized] private Vector3 _lastDesiredWorldDirection = Vector3.forward;
    [System.NonSerialized] private Vector3 _lastHeadOrigin;

    public bool IsRigResolved => _rigResolved;
    public float MasterWeight => _masterWeight;
    public float TargetStateWeight => _targetStateWeight;
    public bool IsCameraInFrontHemisphere => _isCameraInFrontHemisphere;
    public bool IsInHemisphereTransition => _hemisphereTransitionBlend > 0.01f;
    public float TargetYaw => _targetYaw;
    public float TargetPitch => _targetPitch;
    public float CurrentYaw => _currentYaw;
    public float CurrentPitch => _currentPitch;
    public float LastAppliedTotalYaw => _lastAppliedTotalYaw;
    public float LastAppliedTotalPitch => _lastAppliedTotalPitch;
    public float LastAppliedNeckYaw => _lastAppliedNeckYaw;
    public float LastAppliedNeckPitch => _lastAppliedNeckPitch;
    public float LastAppliedHeadYaw => _lastAppliedHeadYaw;
    public float LastAppliedHeadPitch => _lastAppliedHeadPitch;
    public float SafeNeckShare => Mathf.Clamp(neckRotationShare, 0.05f, 0.49f);
    public float SafeHeadShare => 1f - SafeNeckShare;
    public Transform DefNeckBone => _defNeckBone;
    public Transform DefHeadBone => _defHeadBone;
    public Transform ControlNeckBone => _ctrlNeckBone;
    public Transform ControlHeadBone => _ctrlHeadBone;
    public Vector3 HeadLocalForward => _headLocalForward;
    public Vector3 HeadWorldForward => headBone != null
        ? headBone.TransformDirection(_headLocalForward).normalized
        : transform.forward;
    public Vector3 LastDesiredWorldDirection => _lastDesiredWorldDirection;

    private void OnValidate()
    {
        maxYawAngle = Mathf.Clamp(maxYawAngle, 0f, 120f);
        maxPitchUpAngle = Mathf.Clamp(maxPitchUpAngle, 0f, 60f);
        maxPitchDownAngle = Mathf.Clamp(maxPitchDownAngle, 0f, 60f);
        neckRotationShare = Mathf.Clamp(neckRotationShare, 0.05f, 0.49f);
        yawSmoothTime = Mathf.Max(0f, yawSmoothTime);
        pitchSmoothTime = Mathf.Max(0f, pitchSmoothTime);
        maxAngularSpeed = Mathf.Max(30f, maxAngularSpeed);
        hemisphereTransitionSmoothTime = Mathf.Max(0.05f, hemisphereTransitionSmoothTime);
        hemisphereTransitionMaxSpeed = Mathf.Max(15f, hemisphereTransitionMaxSpeed);
        weightBlendInSmoothTime = Mathf.Max(0.05f, weightBlendInSmoothTime);
        weightBlendInMaxSpeed = Mathf.Max(0.2f, weightBlendInMaxSpeed);
        moveWeightRelaxSmoothTime = Mathf.Max(0.05f, moveWeightRelaxSmoothTime);
        idleLookWeight = Mathf.Clamp01(idleLookWeight);
        walkLookWeight = Mathf.Clamp(walkLookWeight, 0f, idleLookWeight);
        runLookWeight = Mathf.Clamp(runLookWeight, 0f, walkLookWeight);
    }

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
    /// Initializes references and resolves Hsin's neck/head bone chains (safe for EditMode tests and runtime).
    /// </summary>
    public void Initialize()
    {
        if (_movement == null)
            _movement = GetComponent<HsinMovement>();
        if (_combat == null)
            _combat = GetComponent<HsinCombat>();

        if (_animator == null)
        {
            if (_movement != null && _movement.animator != null)
                _animator = _movement.animator;
            else
                _animator = GetComponent<Animator>() ?? GetComponentInChildren<Animator>();
        }

        if (!_rigResolved || neckBone == null || headBone == null)
            ResolveRig();
    }

    /// <summary>
    /// Resolves Hsin's neck &amp; head bones in RIG-R2T1XinMd10011_LOD0_Skeleton:
    /// - Primary deforming chain: ORG-Bip001Neck -&gt; ORG-Bip001Head
    /// - Synced parallel chains: DEF-Bip001Neck/Head, Rigify neck/head, and Bip001Neck/Head
    /// </summary>
    private static readonly System.Collections.Generic.Dictionary<string, Transform> SkeletonBoneLookup =
        new System.Collections.Generic.Dictionary<string, Transform>(512);
    private static readonly System.Collections.Generic.Dictionary<string, Transform> RootBoneLookup =
        new System.Collections.Generic.Dictionary<string, Transform>(512);

    private void PopulateBoneLookupsSinglePass(Transform current, bool insideSkeleton)
    {
        string nodeName = current.name;
        if (!RootBoneLookup.ContainsKey(nodeName))
            RootBoneLookup.Add(nodeName, current);

        if (!insideSkeleton && nodeName == SkeletonRootName)
        {
            _skeletonRoot = current;
            insideSkeleton = true;
        }

        if (insideSkeleton && !SkeletonBoneLookup.ContainsKey(nodeName))
            SkeletonBoneLookup.Add(nodeName, current);

        for (int i = 0; i < current.childCount; i++)
            PopulateBoneLookupsSinglePass(current.GetChild(i), insideSkeleton);
    }

    private static Transform Lookup(System.Collections.Generic.Dictionary<string, Transform> map, string boneName)
    {
        return map.TryGetValue(boneName, out Transform found) ? found : null;
    }

    public void ResolveRig()
    {
        RootBoneLookup.Clear();
        SkeletonBoneLookup.Clear();
        _skeletonRoot = null;
        PopulateBoneLookupsSinglePass(transform, false);

        System.Collections.Generic.Dictionary<string, Transform> skelMap =
            (_skeletonRoot != null && _skeletonRoot != transform) ? SkeletonBoneLookup : RootBoneLookup;

        if (chestBone == null)
        {
            chestBone = Lookup(skelMap, "ORG-Bip001Spine2")
                ?? Lookup(skelMap, "Bip001Spine2")
                ?? Lookup(skelMap, "chest");
        }

        if (neckBone == null)
        {
            neckBone = Lookup(skelMap, "ORG-Bip001Neck")
                ?? Lookup(skelMap, "DEF-Bip001Neck")
                ?? Lookup(skelMap, "neck")
                ?? Lookup(RootBoneLookup, "Bip001Neck");
        }

        if (headBone == null)
        {
            headBone = Lookup(skelMap, "ORG-Bip001Head")
                ?? Lookup(skelMap, "DEF-Bip001Head")
                ?? Lookup(skelMap, "head")
                ?? Lookup(RootBoneLookup, "Bip001Head");
        }

        _defNeckBone = Lookup(skelMap, "DEF-Bip001Neck");
        _defHeadBone = Lookup(skelMap, "DEF-Bip001Head");
        if (_defNeckBone == neckBone) _defNeckBone = null;
        if (_defHeadBone == headBone) _defHeadBone = null;

        _ctrlNeckBone = Lookup(skelMap, "neck");
        _ctrlHeadBone = Lookup(skelMap, "head");
        if (_ctrlNeckBone == neckBone) _ctrlNeckBone = null;
        if (_ctrlHeadBone == headBone) _ctrlHeadBone = null;

        _rawNeckBone = Lookup(RootBoneLookup, "Bip001Neck");
        _rawHeadBone = Lookup(RootBoneLookup, "Bip001Head");
        if (_rawNeckBone == neckBone) _rawNeckBone = null;
        if (_rawHeadBone == headBone) _rawHeadBone = null;

        _leftEyeLineBone = Lookup(skelMap, "ORG-Facial_EyeLine_A_01_L");
        _rightEyeLineBone = Lookup(skelMap, "ORG-Facial_EyeLine_A_01_R");

        RootBoneLookup.Clear();
        SkeletonBoneLookup.Clear();

        _rigResolved = neckBone != null && headBone != null;
        if (_rigResolved && !_headAxesCalibrated)
        {
            CalibrateHeadAxesFromCurrentPose();
        }
    }

    /// <summary>
    /// Captures the head bone's anatomical forward &amp; up vectors in local space relative to character root.
    /// Call on the neutral/bind pose if rig bones are reassigned dynamically.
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
    /// Resets smoothed runtime state (useful after teleports, respawns, or test setup).
    /// </summary>
    public void ResetRuntimeState()
    {
        _currentYaw = 0f;
        _currentPitch = 0f;
        _yawVelocity = 0f;
        _pitchVelocity = 0f;
        _targetYaw = 0f;
        _targetPitch = 0f;
        _lastAppliedTotalYaw = 0f;
        _lastAppliedTotalPitch = 0f;
        _lastAppliedNeckYaw = 0f;
        _lastAppliedNeckPitch = 0f;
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
    /// Evaluates one deterministic step of the head &amp; neck look-at controller against the current sampled pose.
    /// Pass dt &lt;= 0 for instantaneous evaluation (no smoothing lag).
    /// </summary>
    public void EvaluateStep(float dt)
    {
        if (!_rigResolved || neckBone == null || headBone == null)
        {
            Initialize();
            if (!_rigResolved || neckBone == null || headBone == null)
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
            _lastAppliedTotalYaw = 0f;
            _lastAppliedTotalPitch = 0f;
            _lastAppliedNeckYaw = 0f;
            _lastAppliedNeckPitch = 0f;
            _lastAppliedHeadYaw = 0f;
            _lastAppliedHeadPitch = 0f;
            if (_targetStateWeight <= 0.0005f && _masterWeight <= 0.0005f)
                ResetRuntimeState();
            return;
        }

        // Character reference frame (upright horizontal facing basis)
        Vector3 refUp = transform.up.sqrMagnitude > 0.0001f ? transform.up.normalized : Vector3.up;
        Vector3 refForward = Vector3.ProjectOnPlane(transform.forward, refUp);
        if (refForward.sqrMagnitude < 0.0001f)
            refForward = transform.forward.normalized;
        else
            refForward.Normalize();
        Vector3 refRight = Vector3.Cross(refUp, refForward).normalized;

        // Read animated head orientation early so resuming after an action starts smoothly from the actual head pose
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

        // 1. Determine whether camera is in the front 180° hemisphere or rear 180° hemisphere.
        // Use character center (aligned with orbit camera pivot) for hemisphere side classification,
        // and eye-level headOrigin for accurate front-hemisphere look-at direction.
        Vector3 headOrigin = GetHeadLookOrigin(refUp);
        _lastHeadOrigin = headOrigin;

        Vector3 toCameraWorld = activeCam.position - headOrigin;
        Vector3 toCameraFlat = Vector3.ProjectOnPlane(activeCam.position - transform.position, refUp);
        if (toCameraFlat.sqrMagnitude < 1e-6f)
            toCameraFlat = Vector3.ProjectOnPlane(-activeCam.forward, refUp);

        float frontDot = toCameraFlat.sqrMagnitude > 1e-6f
            ? Vector3.Dot(toCameraFlat.normalized, refForward)
            : 1f;

        bool hemisphereFlipped = UpdateHemisphereState(frontDot, dt);
        if (hemisphereFlipped && dt > 0f)
        {
            _hemisphereTransitionBlend = 1f;
            float speedCap = Mathf.Min(maxAngularSpeed, hemisphereTransitionMaxSpeed);
            _yawVelocity = Mathf.Clamp(_yawVelocity, -speedCap, speedCap);
            _pitchVelocity = Mathf.Clamp(_pitchVelocity, -speedCap, speedCap);
        }

        // 2. Compute desired world gaze direction:
        //    - Front 180°: look straight at the camera
        //    - Rear 180°:  look along the camera's forward direction
        Vector3 desiredWorldDir;
        if (_isCameraInFrontHemisphere)
        {
            desiredWorldDir = toCameraWorld.sqrMagnitude > 1e-6f
                ? toCameraWorld.normalized
                : (-activeCam.forward).normalized;
        }
        else
        {
            desiredWorldDir = activeCam.forward.sqrMagnitude > 1e-6f
                ? activeCam.forward.normalized
                : refForward;
        }
        _lastDesiredWorldDirection = desiredWorldDir;

        // 3. Decompose desired direction into (yaw, pitch) in character frame and clamp to combined limits
        float localX = Vector3.Dot(desiredWorldDir, refRight);
        float localY = Vector3.Dot(desiredWorldDir, refUp);
        float localZ = Vector3.Dot(desiredWorldDir, refForward);

        float rawPitch = Mathf.Asin(Mathf.Clamp(localY, -1f, 1f)) * Mathf.Rad2Deg; // + = up, - = down
        float horizSq = localX * localX + localZ * localZ;
        float rawYaw = horizSq > 0.0025f
            ? Mathf.Atan2(localX, localZ) * Mathf.Rad2Deg // + = right, - = left
            : 0f;

        _targetYaw = Mathf.Clamp(rawYaw, -maxYawAngle, maxYawAngle);
        _targetPitch = Mathf.Clamp(rawPitch, -maxPitchDownAngle, maxPitchUpAngle);

        // 4. Smooth (yaw, pitch) linearly so +/-90° side crossings and post-action resumes pan gently across the front.
        if (dt <= 0f)
        {
            _currentYaw = _targetYaw;
            _currentPitch = _targetPitch;
            _yawVelocity = 0f;
            _pitchVelocity = 0f;
            _hemisphereTransitionBlend = 0f;
            _hasInitializedAngles = true;
        }
        else
        {
            if (!_hasInitializedAngles)
            {
                // Resuming from an ended action (Attack/Spell/Jump/Emote) or first active frame:
                // start from the head's current animated orientation and turn gradually toward the camera.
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
        }

        // Guarantee combined angles never overshoot limits during smoothing
        _currentYaw = Mathf.Clamp(_currentYaw, -maxYawAngle, maxYawAngle);
        _currentPitch = Mathf.Clamp(_currentPitch, -maxPitchDownAngle, maxPitchUpAngle);

        // 5. Compute exact delta from current animated head pose and split across Neck + Head (Head > Neck).
        // _masterWeight smoothly reflects Idle (1.0), Walk (walkLookWeight), Run (runLookWeight), or 0 (Attack/Spell/other).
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

        float neckShare = SafeNeckShare;
        float headShare = 1f - neckShare;

        float neckYaw = deltaYaw * neckShare;
        float neckPitch = deltaPitch * neckShare;
        float headYaw = deltaYaw * headShare;
        float headPitch = deltaPitch * headShare;

        _lastAppliedTotalYaw = deltaYaw;
        _lastAppliedTotalPitch = deltaPitch;
        _lastAppliedNeckYaw = neckYaw;
        _lastAppliedNeckPitch = neckPitch;
        _lastAppliedHeadYaw = headYaw;
        _lastAppliedHeadPitch = headPitch;

        // Build exact roll-free world-space rotation deltas from animated pose -> neck intermediate -> final head pose.
        // Unity left-handed rule: +yaw around refUp turns right; -pitch around refRight tilts up.
        Quaternion basePose = Quaternion.AngleAxis(animYaw, refUp) * Quaternion.AngleAxis(-animPitch, refRight);
        Quaternion invBasePose = Quaternion.Inverse(basePose);

        Quaternion neckPose = Quaternion.AngleAxis(animYaw + neckYaw, refUp) * Quaternion.AngleAxis(-(animPitch + neckPitch), refRight);
        Quaternion finalPose = Quaternion.AngleAxis(animYaw + deltaYaw, refUp) * Quaternion.AngleAxis(-(animPitch + deltaPitch), refRight);

        Quaternion neckWorldDelta = neckPose * invBasePose;
        Quaternion headWorldDelta = finalPose * invBasePose;

        // 6. Apply to primary deforming ORG chain and synchronize parallel DEF / Rigify / Bip001 chains
        ApplyBonePairDelta(neckBone, headBone, neckWorldDelta, headWorldDelta);
        ApplyBonePairDelta(_defNeckBone, _defHeadBone, neckWorldDelta, headWorldDelta);
        ApplyBonePairDelta(_ctrlNeckBone, _ctrlHeadBone, neckWorldDelta, headWorldDelta);
        ApplyBonePairDelta(_rawNeckBone, _rawHeadBone, neckWorldDelta, headWorldDelta);
    }

    private static void ApplyBonePairDelta(
        Transform neck,
        Transform head,
        Quaternion neckWorldDelta,
        Quaternion headWorldDelta)
    {
        if (neck == null && head == null)
            return;

        // Capture both animated world rotations before modifying neck so child head never double-rotates
        Quaternion animNeckRot = neck != null ? neck.rotation : Quaternion.identity;
        Quaternion animHeadRot = head != null ? head.rotation : Quaternion.identity;

        if (neck != null)
            neck.rotation = neckWorldDelta * animNeckRot;

        if (head != null)
            head.rotation = headWorldDelta * animHeadRot;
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
    /// Computes the target head-look strength [0..1] for Hsin's current state:
    /// - Idle / Swim-Idle: idleLookWeight (1.0)
    /// - Moving (Walk / Swim / Stop): walkLookWeight (0.55)
    /// - Fast moving (Run / Run-Hash / Sprint): runLookWeight (0.35)
    /// - Attacking, using skills/spells, jumping, emotes, stun, death, or fox form: 0.0 (disabled).
    /// </summary>
    public float EvaluateTargetStateWeight(Transform activeCam)
    {
        if (!lookEnabled || suspend || activeCam == null)
            return 0f;

        if (_movement != null)
        {
            if (_movement.isFoxForm || _movement.IsAttackLocked || _movement.IsExternallyActionLocked)
                return 0f;

            if (_movement.Entity != null && (!_movement.Entity.IsAlive || _movement.Entity.IsStunned))
                return 0f;
        }

        if (_combat != null && (_combat.IsCastingSpell2 || _combat.IsCastingSpell3))
            return 0f;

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
    /// Strict allowlist for Hsin_AnimatorController states:
    /// Only Idle, Move, Stop, and Swim states allow head look-at;
    /// Attack, AttackEnd, Spell, Air (Jump), Emote, Stun, Death return 0.
    /// </summary>
    private static readonly int T_Attack = Animator.StringToHash("Attack");
    private static readonly int T_AttackEnd = Animator.StringToHash("AttackEnd");
    private static readonly int T_Spell = Animator.StringToHash("Spell");
    private static readonly int T_Air = Animator.StringToHash("Air");
    private static readonly int T_Emote = Animator.StringToHash("Emote");
    private static readonly int T_Death = Animator.StringToHash("Death");
    private static readonly int T_Stun = Animator.StringToHash("Stun");
    private static readonly int T_Idle = Animator.StringToHash("Idle");
    private static readonly int T_Move = Animator.StringToHash("Move");
    private static readonly int T_Stop = Animator.StringToHash("Stop");
    private static readonly int H_Idle = Animator.StringToHash("Idle");
    private static readonly int H_SwimIdle = Animator.StringToHash("Swim-Idle");
    private static readonly int H_Run = Animator.StringToHash("Run");
    private static readonly int H_RunHash = Animator.StringToHash("Run-Hash");
    private static readonly int H_RunToIdle = Animator.StringToHash("Run-To-Idle");
    private static readonly int H_RunHashToIdle = Animator.StringToHash("Run-Hash-To-Idle");
    private static readonly int H_Walk = Animator.StringToHash("Walk");
    private static readonly int H_WalkToIdle = Animator.StringToHash("Walk-To-Idle");
    private static readonly int H_Swim = Animator.StringToHash("Swim");

    public float GetAnimatorStateLookWeight(in AnimatorStateInfo state)
    {
        int t = state.tagHash;
        // Explicitly disallow attack, recovery, spell, jump, emote, death, and stun states
        if (t == T_Attack
            || t == T_AttackEnd
            || t == T_Spell
            || t == T_Air
            || t == T_Emote
            || t == T_Death
            || t == T_Stun)
        {
            return 0f;
        }

        int h = state.shortNameHash;
        if (t == T_Idle || h == H_Idle || h == H_SwimIdle)
            return Mathf.Clamp01(idleLookWeight);

        if (h == H_Run
            || h == H_RunHash
            || h == H_RunToIdle
            || h == H_RunHashToIdle)
        {
            return Mathf.Clamp(runLookWeight, 0f, walkLookWeight);
        }

        if (t == T_Move
            || t == T_Stop
            || h == H_Walk
            || h == H_WalkToIdle
            || h == H_Swim)
        {
            return Mathf.Clamp(walkLookWeight, 0f, idleLookWeight);
        }

        // Any other unrecognized/special state disables head look-at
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

        // Entering a disallowed action (Attack, Spell, Jump, Emote, Stun, Death): blend out crisply so it never fights the action animation
        if (targetWeight <= 0.001f)
        {
            _masterWeight = Mathf.MoveTowards(_masterWeight, 0f, weightBlendOutSpeed * dt);
            _weightVelocity = 0f;
            return;
        }

        // Increasing strength (stopping Walk/Run -> Idle, or returning after an action finishes):
        // use gentle SmoothDamp with ease-in / ease-out so the head turns back toward the camera gradually.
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
            // Relaxing strength from Idle -> Walk/Run: smooth gradual decrease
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
        else
        {
            if (frontDot >= hystDot)
                _isCameraInFrontHemisphere = true;
        }

        return _isCameraInFrontHemisphere != prevFront;
    }

    private Vector3 GetHeadLookOrigin(Vector3 refUp)
    {
        if (_leftEyeLineBone != null && _rightEyeLineBone != null)
            return (_leftEyeLineBone.position + _rightEyeLineBone.position) * 0.5f;

        if (headBone != null)
        {
            float scale = Mathf.Max(0.01f, transform.lossyScale.y);
            return headBone.position + refUp * (fallbackEyeHeightOffset * scale);
        }

        return transform.position + refUp * 1.45f;
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / Mathf.Max(0.0001f, edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    private static Transform FindDescendantByName(Transform root, string targetName)
    {
        if (root == null || string.IsNullOrEmpty(targetName))
            return null;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform child = root.GetChild(i);
            if (child.name == targetName)
                return child;

            Transform nested = FindDescendantByName(child, targetName);
            if (nested != null)
                return nested;
        }

        return null;
    }

    private void OnDrawGizmosSelected()
    {
        if (!drawDebugGizmos || headBone == null)
            return;

        Vector3 origin = _lastHeadOrigin != Vector3.zero ? _lastHeadOrigin : headBone.position;
        Gizmos.color = _isCameraInFrontHemisphere ? Color.cyan : Color.yellow;
        Gizmos.DrawLine(origin, origin + _lastDesiredWorldDirection * 1.0f);

        Gizmos.color = Color.green;
        Gizmos.DrawLine(origin, origin + HeadWorldForward * 0.8f);
    }
}
