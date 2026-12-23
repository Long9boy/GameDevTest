using UnityEngine;

/// <summary>
/// Terrain-adaptive two-bone leg IK solver for Hsin.
/// References Hsin.blend's rig layout:
/// - Tracks animation timing, swing arcs, and sole clearance from Bip001Foot_ik.{L,R} and ORG-Bip001{Foot,Toe0,Heel0}.{L,R}.
/// - Solves forward-pole 2-bone IK across the deforming ORG thigh/calf/foot chain while keeping the parallel DEF thigh/calf twist chains synchronized.
/// - Probes multi-point terrain (heel + ball/toe) with slope-plane height prediction for lag-free, zero-penetration adaptation.
/// - Adjusts pelvis height via torso so the lower stance foot reaches down uneven slopes or CharacterController skinWidth gaps without upright-walk knee crouch.
/// - Uses slip-aware, C1-smooth anti-slide world pinning that locks ground contact when stride speed allows while preventing stop-lurch jitter or knee squat.
/// </summary>
[DefaultExecutionOrder(0)]
public class HsinFootIK : MonoBehaviour
{
    [Header("Rig References (Auto-Resolved if Unassigned)")]
    [Tooltip("Deforming right ankle bone (ORG-Bip001Foot.R).")]
    public Transform rightFoot;

    [Tooltip("Deforming left ankle bone (ORG-Bip001Foot.L).")]
    public Transform leftFoot;

    [Tooltip("Reference IK target bone for right foot from Hsin.blend (Bip001Foot_ik.R).")]
    public Transform rightFootIK;

    [Tooltip("Reference IK target bone for left foot from Hsin.blend (Bip001Foot_ik.L).")]
    public Transform leftFootIK;

    [Tooltip("Pelvis/torso control bone adjusted vertically for uneven terrain reach (torso).")]
    public Transform pelvisControl;

    [Header("Optional Collider Markers (Legacy Compatibility)")]
    public bool createFootColliderMarkers = false;
    public float footColliderRadius = 0.08f;
    public Vector3 rightFootColliderCenter = Vector3.zero;
    public Vector3 leftFootColliderCenter = Vector3.zero;

    [Header("Controller Integration (Managed by HsinMovement / LobbyManager)")]
    [Tooltip("Keep false when CharacterController owns root grounding.")]
    public bool lowerUntilFootTouchesCollider = false;
    public bool stepUpFromFootContacts = false;
    public bool disableControllerAutoStep = false;

    [HideInInspector]
    public bool suspend;

    [Header("IK Enable & Blending")]
    public bool ikEnabled = true;

    [Range(0f, 1f)]
    public float footPositionWeight = 1f;

    [Range(0f, 1f)]
    public float footRotationWeight = 1f;

    [Tooltip("Speed at which master IK weight blends in when grounded.")]
    public float weightBlendInSpeed = 10f;

    [Tooltip("Speed at which master IK weight blends out when jumping/swimming/disabled.")]
    public float weightBlendOutSpeed = 14f;

    [Header("Terrain Probing")]
    [Tooltip("Layers considered walkable terrain. Excludes Ignore Raycast, Water, UI, and Suimono layers by default.")]
    public LayerMask groundMask = ~0;

    [Tooltip("Probe cast start height above character root (scaled with character).")]
    public float probeRayStartHeight = 0.65f;

    [Tooltip("Maximum probe cast distance downward from start height (scaled with character).")]
    public float probeRayDistance = 1.45f;

    [Tooltip("Spherecast radius used around sole contact probes for smoother step/edge detection.")]
    public float probeSphereRadius = 0.045f;

    [Tooltip("Maximum ground drop below character root that a foot will attempt to reach.")]
    public float maxStepDown = 0.45f;

    [Tooltip("Maximum ground rise above character root that a foot will adapt onto.")]
    public float maxStepUp = 0.45f;

    [Tooltip("Maximum foot slope pitch/roll alignment angle in degrees.")]
    [Range(0f, 60f)]
    public float maxFootSlopeAngle = 40f;

    [Tooltip("Smoothing time for sudden step/bump terrain changes (slope ramps advance with zero lag).")]
    public float groundHeightSmoothTime = 0.045f;

    [Tooltip("Rotation smoothing speed for terrain normal alignment.")]
    public float footNormalSmoothSpeed = 16f;

    [Header("Pelvis Adaptation")]
    [Range(0f, 1f)]
    public float pelvisAdjustWeight = 1f;

    [Tooltip("Maximum downward torso drop to reach lower ground or absorb CharacterController skinWidth.")]
    public float maxPelvisDrop = 0.42f;

    [Tooltip("Max leg extension ratio allowed before lowering torso (higher keeps knees upright like Walk.fbx).")]
    [Range(0.95f, 0.9995f)]
    public float maxComfortableLegExtension = 0.9980f;

    [Tooltip("Minimum hip-to-ankle distance ratio prevented during steep step-ups.")]
    [Range(0.25f, 0.65f)]
    public float minLegCompressionRatio = 0.35f;

    [Tooltip("Smooth time when lowering torso down hills or steps.")]
    public float pelvisDropSmoothTime = 0.06f;

    [Tooltip("Smooth time when raising torso back up.")]
    public float pelvisRiseSmoothTime = 0.12f;

    [Tooltip("Small natural stride pelvis drop allowed to keep a trailing planted foot locked longer during fast walk (scaled).")]
    [Range(0f, 0.06f)]
    public float maxPinStridePelvisDrop = 0.025f;

    [Header("Footstep Contact & Anti-Slide")]
    [Tooltip("Animated sole height above root below which foot enters ground stance (meters at scale 1).")]
    public float stanceEnterClearance = 0.016f;

    [Tooltip("Animated sole height above which stance contact ends.")]
    public float stanceExitClearance = 0.028f;

    [Tooltip("Animated heel height above which push-off exits world pinning.")]
    public float heelLiftExitClearance = 0.025f;

    [Tooltip("Animated sole clearance above which full swing releases terrain lock.")]
    public float fullSwingClearance = 0.055f;

    [Tooltip("Enable reach-bounded XZ pinning during ground contact to reduce/eliminate foot sliding.")]
    public bool enableAntiSlidePinning = true;

    [Range(0f, 1f)]
    public float antiSlideWeight = 1f;

    [Tooltip("Maximum horizontal pin lag relative to animated foot before releasing cleanly into stride (scaled).")]
    public float maxPinDeviationFromAnim = 0.42f;

    [Tooltip("Maximum leg reach ratio allowed while holding an anti-slide world pin before smoothly trailing.")]
    [Range(0.95f, 0.9995f)]
    public float maxPinReachRatio = 0.9994f;

    [Tooltip("How quickly horizontal anti-slide pin releases when leaving stance.")]
    public float pinReleaseSmoothSpeed = 12f;

    [Tooltip("Animated world stance slip speed (m/s) where anti-slide begins tapering so extreme speed mismatches glide smoothly.")]
    public float antiSlideSlipFadeStart = 1.15f;

    [Tooltip("Animated world stance slip speed (m/s) where anti-slide yields cleanly to original clip stride.")]
    public float antiSlideSlipFadeEnd = 1.65f;

    [Header("Knee Pole (Matches Hsin.blend +Forward Pole)")]
    [Tooltip("Minimum animated knee bend offset before blending toward anatomical forward pole.")]
    public float minAnimKneeBendForPlane = 0.015f;

    [Tooltip("Outward anatomical knee turnout relative to forward direction.")]
    [Range(0f, 0.35f)]
    public float kneeOutwardBias = 0.10f;

    [Header("Debug")]
    public bool drawDebugGizmos = false;

    private const string SkeletonRootName = "RIG-R2T1XinMd10011_LOD0_Skeleton";
    private const string RightMarkerName = "HsinFootIK_RightFoot_Empty";
    private const string LeftMarkerName = "HsinFootIK_LeftFoot_Empty";
    private const int DefaultExcludedLayerMask = (1 << 2) | (1 << 4) | (1 << 5) | (1 << 8) | (1 << 9) | (1 << 10);

    private struct LegBones
    {
        public string sideSuffix; // "L" or "R"
        public float sideSign;    // -1 left, +1 right in Unity (+X is right)

        // Primary IK animation reference (Hsin.blend)
        public Transform footIK;

        // Deforming ORG chain (shoes, feet, toes, heel marker, corrective ZSpring parents)
        public Transform orgThigh;
        public Transform orgCalf;
        public Transform orgFoot;
        public Transform orgToe;
        public Transform orgHeel;

        // Synchronized DEF chain (thigh & calf skin + boot cuff)
        public Transform defThigh;
        public Transform defThighTwist;
        public Transform defCalf;
        public Transform defCalfTwist;
        public Transform defFoot;

        public Transform marker;

        public bool IsValid => orgThigh != null && orgCalf != null && orgFoot != null;
    }

    private struct LegRuntimeState
    {
        public bool initialized;

        // Animated frame snapshot (captured before any pelvis/IK edits)
        public Vector3 animHipPos;
        public Vector3 animKneePos;
        public Vector3 animAnklePos;
        public Vector3 animIKBonePos;
        public Vector3 animHeelPos;
        public Vector3 animToePos;
        public Vector3 animMidSolePos;

        public Quaternion animOrgThighRot;
        public Quaternion animOrgCalfRot;
        public Quaternion animOrgFootRot;
        public Quaternion animIKBoneRot;

        public Quaternion animDefThighRot;
        public Quaternion animDefCalfRot;

        public float thighLen;
        public float calfLen;
        public float animLegDist;
        public float animContactClearance;
        public float animHeelClearance;

        // Terrain probe result (plane-predicted world Y avoids lag on ramps)
        public bool hasProbedGround;
        public bool hasGroundHit;
        public float rawGroundWorldY;
        public float smoothedGroundWorldY;
        public float groundWorldVelY;
        public Vector3 prevProbeSoleXZ;
        public float rawGroundDeltaY;
        public float smoothedGroundDeltaY;
        public Vector3 rawGroundNormal;
        public Vector3 smoothedGroundNormal;

        // Stationary ground probe cache (PlayMode only)
        public bool hasCachedProbe;
        public Vector3 cachedProbeHeel;
        public Vector3 cachedProbeToe;
        public Vector3 cachedProbeMid;
        public float cachedProbeRootY;
        public float cachedProbeAge;
        public float cachedRawGroundWorldY;
        public Vector3 cachedRawGroundNormal;
        public float cachedReachValidity;

        // Contact & C1-continuous anti-slide state
        public bool isAnimPlanted;
        public float rawContactWeight;
        public float contactWeight;
        public Vector3 plantedWorldXZ; // only X and Z are significant
        public Vector3 currentSoleXZ;
        public Vector3 pinOffsetXZ;
        public Vector3 pinReleaseVelXZ;
        public float pinBlend;
        public float pinBlendVel;
        public bool hasPinXZ;
        public bool hasPrevAnimClearance;
        public float prevAnimClearance;
        public bool hasPrevAnimSoleXZ;
        public Vector3 prevAnimSoleXZ;
        public float smoothedStanceSlipSpeed;
        public float slipAttenuation;
        public int plantedFrameCount;

        // Knee pole temporal continuity (character-local space)
        public bool hasPrevLocalPole;
        public Vector3 smoothedLocalPole;

        // Computed targets & debug points
        public float requiredPelvisDrop;
        public float groundReachValidity;
        public Vector3 terrainAnkleTarget;
        public Vector3 desiredAnkleTarget;
        public Vector3 solvedKneePos;
        public Quaternion desiredFootRot;
    }

    [System.NonSerialized] private LegBones _leftBones;
    [System.NonSerialized] private LegBones _rightBones;
    [System.NonSerialized] private LegRuntimeState _leftState;
    [System.NonSerialized] private LegRuntimeState _rightState;

    [System.NonSerialized] private Animator _animator;
    [System.NonSerialized] private CharacterController _controller;
    [System.NonSerialized] private Transform _skeletonRoot;

    [System.NonSerialized] private float _masterWeight;
    [System.NonSerialized] private float _actionCombatDamping = 1f;
    [System.NonSerialized] private float _pelvisOffsetY;
    [System.NonSerialized] private float _targetPelvisOffsetY;
    [System.NonSerialized] private float _pelvisVelY;
    [System.NonSerialized] private bool _rigResolved;
    [System.NonSerialized] private bool _hasPrevRootPos;
    [System.NonSerialized] private Vector3 _prevRootPos;

    private readonly RaycastHit[] _hitBuffer = new RaycastHit[16];

    public bool IsRigResolved => _rigResolved;
    public float MasterWeight => _masterWeight;
    public float PelvisOffsetY => _pelvisOffsetY;
    public Transform LeftFootBone => _leftBones.orgFoot;
    public Transform RightFootBone => _rightBones.orgFoot;
    public Transform LeftFootIKBone => _leftBones.footIK;
    public Transform RightFootIKBone => _rightBones.footIK;
    public Transform LeftThighBone => _leftBones.orgThigh;
    public Transform RightThighBone => _rightBones.orgThigh;
    public Transform LeftCalfBone => _leftBones.orgCalf;
    public Transform RightCalfBone => _rightBones.orgCalf;
    public Transform LeftHeelBone => _leftBones.orgHeel;
    public Transform RightHeelBone => _rightBones.orgHeel;
    public Transform LeftToeBone => _leftBones.orgToe;
    public Transform RightToeBone => _rightBones.orgToe;
    public Transform LeftDefThighBone => _leftBones.defThigh;
    public Transform RightDefThighBone => _rightBones.defThigh;
    public Transform LeftDefCalfBone => _leftBones.defCalf;
    public Transform RightDefCalfBone => _rightBones.defCalf;
    public bool LeftHasGroundHit => _leftState.hasGroundHit;
    public bool RightHasGroundHit => _rightState.hasGroundHit;
    public bool LeftIsPlanted => _leftState.isAnimPlanted;
    public bool RightIsPlanted => _rightState.isAnimPlanted;
    public float LeftPinBlend => _leftState.pinBlend;
    public float RightPinBlend => _rightState.pinBlend;
    public float LeftGroundDeltaY => _leftState.smoothedGroundDeltaY;
    public float RightGroundDeltaY => _rightState.smoothedGroundDeltaY;
    public Vector3 LeftGroundNormal => _leftState.smoothedGroundNormal;
    public Vector3 RightGroundNormal => _rightState.smoothedGroundNormal;

    private void Reset()
    {
        groundMask = ~DefaultExcludedLayerMask;
        ResolveRig();
    }

    private void Awake()
    {
        Initialize();
    }

    /// <summary>
    /// Initializes references and resolves rig hierarchy (safe to invoke in EditMode tests or runtime).
    /// </summary>
    public void Initialize()
    {
        if (_animator == null)
        {
            _animator = GetComponent<Animator>();
            if (_animator == null) _animator = GetComponentInChildren<Animator>();
        }
        if (_controller == null)
            _controller = GetComponent<CharacterController>();

        // Replace an unconfigured "everything" mask (~0) with a mask excluding water/UI/ignore-raycast layers.
        if (groundMask.value == ~0)
            groundMask = ~DefaultExcludedLayerMask;

        if (!_rigResolved || !_leftBones.IsValid || !_rightBones.IsValid)
            ResolveRig();
    }

    private void OnEnable()
    {
        _leftState.hasCachedProbe = false;
        _rightState.hasCachedProbe = false;
        if (!_rigResolved)
            ResolveRig();
    }

    /// <summary>
    /// Resolves Hsin's RIG-R2T1XinMd10011_LOD0_Skeleton bones matching Hsin.blend:
    /// Bip001Foot_ik.{L,R}, torso, ORG-Bip001* deforming leg/foot chain, and DEF-Bip001* upper leg chain.
    /// </summary>
    private static readonly System.Collections.Generic.Dictionary<string, Transform> BoneLookupCache =
        new System.Collections.Generic.Dictionary<string, Transform>(512);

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

    public void ResolveRig()
    {
        _skeletonRoot = FindDescendantByName(transform, SkeletonRootName);
        Transform searchRoot = _skeletonRoot != null ? _skeletonRoot : transform;
        BuildBoneLookup(searchRoot);

        if (pelvisControl == null)
        {
            pelvisControl = LookupBone("torso") ?? LookupBone("ORG-Bip001Pelvis");
        }

        ResolveLegSide("L", -1f, ref leftFoot, ref leftFootIK, ref _leftBones);
        ResolveLegSide("R", 1f, ref rightFoot, ref rightFootIK, ref _rightBones);
        BoneLookupCache.Clear();

        if (createFootColliderMarkers)
        {
            EnsureFootMarker(ref _rightBones, RightMarkerName, rightFootColliderCenter);
            EnsureFootMarker(ref _leftBones, LeftMarkerName, leftFootColliderCenter);
        }

        _rigResolved = _leftBones.IsValid && _rightBones.IsValid;
    }

    private void ResolveLegSide(
        string side,
        float sideSign,
        ref Transform footField,
        ref Transform footIKField,
        ref LegBones bones)
    {
        bones.sideSuffix = side;
        bones.sideSign = sideSign;

        bones.orgThigh = LookupBone("ORG-Bip001Thigh." + side);
        bones.orgCalf = LookupBone("ORG-Bip001Calf." + side);

        if (footField == null)
            footField = LookupBone("ORG-Bip001Foot." + side);
        bones.orgFoot = footField;

        if (footIKField == null)
            footIKField = LookupBone("Bip001Foot_ik." + side);
        bones.footIK = footIKField;

        bones.orgToe = LookupBone("ORG-Bip001Toe0." + side);
        bones.orgHeel = LookupBone("ORG-Bip001Heel0." + side);

        bones.defThigh = LookupBone("DEF-Bip001Thigh." + side);
        bones.defThighTwist = LookupBone("DEF-Bip001Thigh." + side + ".001");
        bones.defCalf = LookupBone("DEF-Bip001Calf." + side);
        bones.defCalfTwist = LookupBone("DEF-Bip001Calf." + side + ".001");
        bones.defFoot = LookupBone("DEF-Bip001Foot." + side);
    }

    private void EnsureFootMarker(ref LegBones bones, string markerName, Vector3 customCenter)
    {
        if (bones.orgFoot == null) return;

        Transform existing = bones.orgFoot.Find(markerName);
        if (existing == null)
        {
            var go = new GameObject(markerName);
            existing = go.transform;
            existing.SetParent(bones.orgFoot, false);
        }

        if (customCenter != Vector3.zero)
        {
            existing.localPosition = customCenter;
        }
        else if (bones.orgHeel != null)
        {
            existing.position = bones.orgHeel.position;
        }
        else
        {
            existing.position = bones.orgFoot.position - Vector3.up * (0.1072f * GetCharacterScale());
        }

        bones.marker = existing;
    }

    private void LateUpdate()
    {
        EvaluateStep(Time.deltaTime);
    }

    /// <summary>
    /// Runs one deterministic evaluation step of the foot IK pipeline against the current sampled animation pose.
    /// </summary>
    public void EvaluateStep(float dt)
    {
        if (!_rigResolved || !_leftBones.IsValid || !_rightBones.IsValid)
        {
            Initialize();
            if (!_rigResolved || !_leftBones.IsValid || !_rightBones.IsValid) return;
        }

        float charScale = GetCharacterScale();

        // Guard against scene respawns/teleports so temporal state never drags across map jumps.
        float rootPlanarSpeed = 0f;
        if (_hasPrevRootPos)
        {
            Vector3 rootStep = transform.position - _prevRootPos;
            if (rootStep.magnitude > 0.75f * charScale)
            {
                ResetRuntimeBlending();
            }
            else if (dt > 0.0001f)
            {
                rootStep.y = 0f;
                rootPlanarSpeed = rootStep.magnitude / dt;
            }
        }
        _prevRootPos = transform.position;
        _hasPrevRootPos = true;

        // 1. Update overall IK weight and smoothed combat damping cleanly so entering/leaving Jump, Swim, FoxForm, or Attacks never pops.
        EvaluateStateWeights(dt);

        if (_masterWeight <= 0.0005f)
        {
            ResetRuntimeBlending();
            return;
        }

        float smoothMaster = SmoothStep(0f, 1f, _masterWeight);

        // 2. Capture exact animated pose before modifying pelvis/torso or legs.
        CaptureAnimatedPose(_leftBones, charScale, ref _leftState);
        CaptureAnimatedPose(_rightBones, charScale, ref _rightState);

        // 3. Determine stance/swing contact from original animation timing & update slip-aware anti-slide sole XZ.
        UpdateFootContactAndPinning(_leftBones, charScale, dt, rootPlanarSpeed, _actionCombatDamping, ref _leftState);
        UpdateFootContactAndPinning(_rightBones, charScale, dt, rootPlanarSpeed, _actionCombatDamping, ref _rightState);

        // 4. Probe terrain beneath each foot's resolved sole/heel/toe positions for ground height & slope normal.
        ProbeTerrainForLeg(_leftBones, charScale, dt, ref _leftState);
        ProbeTerrainForLeg(_rightBones, charScale, dt, ref _rightState);

        // 5. Compute target ankle positions (before pelvis offset) so pelvis drop preserves upright walk knees.
        ComputeDesiredAnkleTarget(_leftBones, charScale, ref _leftState);
        ComputeDesiredAnkleTarget(_rightBones, charScale, ref _rightState);

        // 6. Lower pelvis (torso) smoothly if terrain drops or CharacterController skinWidth leaves hip too high.
        UpdateAndApplyPelvisOffset(charScale, dt, smoothMaster, _actionCombatDamping);

        // Refresh hip world positions after pelvis shift, then apply slope-aware reach & walk-upright guards before solving.
        Vector3 steadyHipL = _leftState.animHipPos + Vector3.up * _targetPelvisOffsetY;
        Vector3 steadyHipR = _rightState.animHipPos + Vector3.up * _targetPelvisOffsetY;
        _leftState.animHipPos = _leftBones.orgThigh.position;
        _rightState.animHipPos = _rightBones.orgThigh.position;

        ApplyReachGuardToAnkleTarget(_leftBones, steadyHipL, ref _leftState);
        ApplyReachGuardToAnkleTarget(_rightBones, steadyHipR, ref _rightState);

        float posWeight = smoothMaster * footPositionWeight;
        float rotWeight = smoothMaster * footRotationWeight;
        SolveLeg(_leftBones, posWeight, rotWeight, dt, ref _leftState);
        SolveLeg(_rightBones, posWeight, rotWeight, dt, ref _rightState);

        // Update optional collider debug markers if present.
        if (createFootColliderMarkers)
        {
            if (_leftBones.marker != null)
                _leftBones.marker.position = _leftBones.orgHeel != null ? _leftBones.orgHeel.position : _leftBones.orgFoot.position;
            if (_rightBones.marker != null)
                _rightBones.marker.position = _rightBones.orgHeel != null ? _rightBones.orgHeel.position : _rightBones.orgFoot.position;
        }
    }

    private void EvaluateStateWeights(float dt)
    {
        float targetCombatDamping = 1f;
        bool wantSuspended = !ikEnabled || suspend;

        if (!wantSuspended
            && Application.isPlaying
            && _animator != null
            && _animator.isActiveAndEnabled
            && _animator.isInitialized
            && _animator.runtimeAnimatorController != null
            && _animator.layerCount > 0)
        {
            AnimatorStateInfo current = _animator.GetCurrentAnimatorStateInfo(0);
            bool inTransition = _animator.IsInTransition(0);
            AnimatorStateInfo next = inTransition ? _animator.GetNextAnimatorStateInfo(0) : current;

            if (IsNonIKAnimatorState(current) || (inTransition && IsNonIKAnimatorState(next)))
                wantSuspended = true;
            else if (IsCombatAnimatorState(current) || (inTransition && IsCombatAnimatorState(next)))
                targetCombatDamping = 0.35f;
        }

        if (!wantSuspended && _controller != null && !_controller.isGrounded && suspend)
            wantSuspended = true;

        float targetWeight = wantSuspended ? 0f : 1f;
        if (dt <= 0f)
        {
            _masterWeight = targetWeight;
            _actionCombatDamping = targetCombatDamping;
            return;
        }

        float rate = targetWeight > _masterWeight ? weightBlendInSpeed : weightBlendOutSpeed;
        _masterWeight = Mathf.MoveTowards(_masterWeight, targetWeight, rate * dt);
        _actionCombatDamping = Mathf.MoveTowards(_actionCombatDamping, targetCombatDamping, 6f * dt);
    }

    private static readonly int H_Jump = Animator.StringToHash("Jump");
    private static readonly int H_RunJump = Animator.StringToHash("Run-Jump");
    private static readonly int H_JumpAttack = Animator.StringToHash("Jump-Attack");
    private static readonly int H_Swim = Animator.StringToHash("Swim");
    private static readonly int H_SwimIdle = Animator.StringToHash("Swim-Idle");
    private static readonly int H_Death = Animator.StringToHash("Death");
    private static readonly int H_Stun = Animator.StringToHash("Stun");
    private static readonly int H_Spell1Fox = Animator.StringToHash("Spell1-Fox-Transform");
    private static readonly int H_Spell1Human = Animator.StringToHash("Spell1-Human-Transform");
    private static readonly int H_Spell2 = Animator.StringToHash("Spell2");
    private static readonly int H_Attack1 = Animator.StringToHash("Attack1");
    private static readonly int H_Attack2 = Animator.StringToHash("Attack2");
    private static readonly int H_Attack3 = Animator.StringToHash("Attack3");
    private static readonly int H_Attack4 = Animator.StringToHash("Attack4");
    private static readonly int H_Spell3 = Animator.StringToHash("Spell3");

    private static bool IsNonIKAnimatorState(in AnimatorStateInfo state)
    {
        int h = state.shortNameHash;
        return h == H_Jump
            || h == H_RunJump
            || h == H_JumpAttack
            || h == H_Swim
            || h == H_SwimIdle
            || h == H_Death
            || h == H_Stun
            || h == H_Spell1Fox
            || h == H_Spell1Human
            || h == H_Spell2;
    }

    private static bool IsCombatAnimatorState(in AnimatorStateInfo state)
    {
        int h = state.shortNameHash;
        return h == H_Attack1
            || h == H_Attack2
            || h == H_Attack3
            || h == H_Attack4
            || h == H_Spell3;
    }

    private void ResetRuntimeBlending()
    {
        _pelvisOffsetY = 0f;
        _targetPelvisOffsetY = 0f;
        _pelvisVelY = 0f;
        _actionCombatDamping = 1f;

        ResetLegRuntimeState(ref _leftState);
        ResetLegRuntimeState(ref _rightState);
    }

    private static void ResetLegRuntimeState(ref LegRuntimeState state)
    {
        state.hasProbedGround = false;
        state.hasCachedProbe = false;
        state.hasGroundHit = false;
        state.rawGroundWorldY = 0f;
        state.smoothedGroundWorldY = 0f;
        state.groundWorldVelY = 0f;
        state.rawGroundDeltaY = 0f;
        state.smoothedGroundDeltaY = 0f;

        state.isAnimPlanted = false;
        state.hasPinXZ = false;
        state.pinBlend = 0f;
        state.pinBlendVel = 0f;
        state.pinOffsetXZ = Vector3.zero;
        state.pinReleaseVelXZ = Vector3.zero;
        state.hasPrevAnimClearance = false;
        state.hasPrevAnimSoleXZ = false;
        state.smoothedStanceSlipSpeed = 0f;
        state.slipAttenuation = 1f;
        state.plantedFrameCount = 0;
        state.hasPrevLocalPole = false;
    }

    private void CaptureAnimatedPose(in LegBones bones, float charScale, ref LegRuntimeState state)
    {
        state.animHipPos = bones.orgThigh.position;
        state.animKneePos = bones.orgCalf.position;
        state.animAnklePos = bones.orgFoot.position;

        state.animIKBonePos = bones.footIK != null ? bones.footIK.position : state.animAnklePos;
        state.animIKBoneRot = bones.footIK != null ? bones.footIK.rotation : bones.orgFoot.rotation;

        state.animOrgThighRot = bones.orgThigh.rotation;
        state.animOrgCalfRot = bones.orgCalf.rotation;
        state.animOrgFootRot = bones.orgFoot.rotation;

        if (bones.defThigh != null) state.animDefThighRot = bones.defThigh.rotation;
        if (bones.defCalf != null) state.animDefCalfRot = bones.defCalf.rotation;

        state.thighLen = Mathf.Max(0.01f, Vector3.Distance(state.animHipPos, state.animKneePos));
        state.calfLen = Mathf.Max(0.01f, Vector3.Distance(state.animKneePos, state.animAnklePos));
        state.animLegDist = Vector3.Distance(state.animHipPos, state.animAnklePos);

        // Rest offset from Hsin.blend: ankle Z = 0.1072, heel0/toe0 Z = 0.0002.
        state.animHeelPos = bones.orgHeel != null
            ? bones.orgHeel.position
            : state.animAnklePos - transform.up * (0.107f * charScale);

        state.animToePos = bones.orgToe != null
            ? bones.orgToe.position
            : state.animHeelPos + transform.forward * (0.0913f * charScale);

        state.animMidSolePos = Vector3.Lerp(state.animHeelPos, state.animToePos, 0.45f);

        float rootY = transform.position.y;
        float invScale = 1f / Mathf.Max(0.001f, charScale);

        float heelClear = (state.animHeelPos.y - rootY) * invScale;
        float toeClear = (state.animToePos.y - rootY) * invScale;
        state.animHeelClearance = heelClear;
        state.animContactClearance = Mathf.Min(heelClear, toeClear);

        if (!state.initialized)
        {
            state.initialized = true;
            state.smoothedGroundNormal = Vector3.up;
            state.rawGroundNormal = Vector3.up;
            state.currentSoleXZ = new Vector3(state.animMidSolePos.x, 0f, state.animMidSolePos.z);
        }
    }

    private void UpdateFootContactAndPinning(
        in LegBones bones,
        float charScale,
        float dt,
        float rootPlanarSpeed,
        float actionCombatDamping,
        ref LegRuntimeState state)
    {
        float invDt = dt > 0.0001f ? 1f / dt : 0f;
        float liftSpeed = state.hasPrevAnimClearance && invDt > 0f
            ? (state.animContactClearance - state.prevAnimClearance) * invDt
            : 0f;
        state.prevAnimClearance = state.animContactClearance;
        state.hasPrevAnimClearance = true;

        // Continuous contact curve from raw animation height above root (0 = stance sole on floor, 0.055 = swing).
        state.rawContactWeight = 1f - SmoothStep(0.010f, fullSwingClearance, state.animContactClearance);
        state.contactWeight = state.rawContactWeight * (state.hasProbedGround ? state.groundReachValidity : 1f);

        Vector3 animSoleXZ = new Vector3(state.animMidSolePos.x, 0f, state.animMidSolePos.z);
        bool hadPrevSole = state.hasPrevAnimSoleXZ && invDt > 0f;
        float instantAnimWorldSpeed = hadPrevSole
            ? Vector3.Distance(animSoleXZ, state.prevAnimSoleXZ) * invDt
            : 0f;
        state.prevAnimSoleXZ = animSoleXZ;
        state.hasPrevAnimSoleXZ = true;

        bool wasPlanted = state.isAnimPlanted;
        if (!state.isAnimPlanted)
        {
            if (state.animContactClearance <= stanceEnterClearance && liftSpeed <= 0.25f)
                state.isAnimPlanted = true;
        }
        else
        {
            if (state.animContactClearance > stanceExitClearance || state.animHeelClearance > heelLiftExitClearance)
                state.isAnimPlanted = false;
        }

        // Measure stance slip speed ONLY during genuine planted contact (ignoring swing-entry deceleration frame).
        if (state.isAnimPlanted)
        {
            if (!wasPlanted)
            {
                state.plantedFrameCount = 1;
                float expectedClipStanceSpeed = 0.80f * charScale;
                float estStanceSlip = Mathf.Max(0f, rootPlanarSpeed - expectedClipStanceSpeed);
                state.smoothedStanceSlipSpeed = hadPrevSole
                    ? Mathf.Min(instantAnimWorldSpeed, estStanceSlip)
                    : estStanceSlip;
            }
            else
            {
                state.plantedFrameCount++;
                if (state.plantedFrameCount == 2)
                {
                    state.smoothedStanceSlipSpeed = instantAnimWorldSpeed;
                }
                else if (dt > 0f)
                {
                    float alpha = 1f - Mathf.Exp(-16f * dt);
                    state.smoothedStanceSlipSpeed = Mathf.Lerp(state.smoothedStanceSlipSpeed, instantAnimWorldSpeed, alpha);
                }
            }
        }
        else
        {
            state.plantedFrameCount = 0;
            if (dt > 0f && state.animContactClearance <= stanceExitClearance)
            {
                float alpha = 1f - Mathf.Exp(-10f * dt);
                state.smoothedStanceSlipSpeed = Mathf.Lerp(state.smoothedStanceSlipSpeed, instantAnimWorldSpeed, alpha);
            }
        }

        // Smoothly taper anti-slide when controller glides much faster than clip stance speed
        // (e.g. 2.5 m/s Walk or 6 m/s Run), while keeping full lock during normal 1.5 m/s Walk.
        float slipAtten = 1f - SmoothStep(antiSlideSlipFadeStart * charScale, antiSlideSlipFadeEnd * charScale, state.smoothedStanceSlipSpeed);
        state.slipAttenuation = slipAtten;

        bool canPin = enableAntiSlidePinning
            && antiSlideWeight > 0.001f
            && actionCombatDamping > 0.5f
            && slipAtten > 0.02f
            && (!state.hasProbedGround || (state.hasGroundHit && state.groundReachValidity > 0.25f));

        if (!canPin || !state.isAnimPlanted)
        {
            state.hasPinXZ = false;

            if (dt > 0f)
            {
                float releaseSmoothTime = Mathf.Clamp(1f / Mathf.Max(4f, pinReleaseSmoothSpeed), 0.025f, 0.12f);
                state.pinOffsetXZ = Vector3.SmoothDamp(
                    state.pinOffsetXZ,
                    Vector3.zero,
                    ref state.pinReleaseVelXZ,
                    releaseSmoothTime,
                    Mathf.Infinity,
                    dt);
                state.pinOffsetXZ.y = 0f;
                state.pinBlend = Mathf.SmoothDamp(state.pinBlend, 0f, ref state.pinBlendVel, releaseSmoothTime, Mathf.Infinity, dt);
            }
            else
            {
                state.pinOffsetXZ = Vector3.zero;
                state.pinReleaseVelXZ = Vector3.zero;
                state.pinBlend = 0f;
                state.pinBlendVel = 0f;
            }

            state.currentSoleXZ = animSoleXZ + state.pinOffsetXZ;
            return;
        }

        float effectiveTargetPin = Mathf.Clamp01(antiSlideWeight * slipAtten);

        // Planted: latch seamlessly onto current sole XZ so landing never snaps or slips on frame 1.
        if (!state.hasPinXZ)
        {
            state.plantedWorldXZ = animSoleXZ + state.pinOffsetXZ;
            state.hasPinXZ = true;
            state.pinReleaseVelXZ = Vector3.zero;
            if (state.pinOffsetXZ.sqrMagnitude < 0.0004f * charScale * charScale)
            {
                state.pinBlend = effectiveTargetPin;
                state.pinBlendVel = 0f;
            }
        }

        if (dt > 0f)
        {
            // Fast smooth latch avoids initial stance slip while staying C1-continuous.
            state.pinBlend = Mathf.SmoothDamp(state.pinBlend, effectiveTargetPin, ref state.pinBlendVel, 0.008f, Mathf.Infinity, dt);
        }
        else
        {
            state.pinBlend = effectiveTargetPin;
            state.pinBlendVel = 0f;
        }

        // Smooth asymptotic deviation envelope instead of a hard wall collision at maxDev.
        float maxDev = Mathf.Max(0.01f, maxPinDeviationFromAnim * charScale);
        float softDev = maxDev * 0.85f;
        Vector3 dev = state.plantedWorldXZ - animSoleXZ;
        dev.y = 0f;
        float devDist = dev.magnitude;
        if (devDist > softDev)
        {
            float excess = devDist - softDev;
            float range = Mathf.Max(0.005f, maxDev - softDev);
            float compressedDist = softDev + range * (1f - Mathf.Exp(-excess / range));
            state.plantedWorldXZ = animSoleXZ + dev * (compressedDist / devDist);
        }

        // When slipFade is partial (moderate speed mismatch), smoothly let plantedWorldXZ track part of residual drift.
        if (slipAtten < 0.999f && dt > 0f)
        {
            float driftFollow = 1f - Mathf.Exp(-(1f - slipAtten) * 10f * dt);
            state.plantedWorldXZ = Vector3.Lerp(state.plantedWorldXZ, animSoleXZ, driftFollow);
        }

        Vector3 targetSoleXZ = Vector3.Lerp(animSoleXZ, state.plantedWorldXZ, state.pinBlend);
        state.currentSoleXZ = targetSoleXZ;
        state.pinOffsetXZ = targetSoleXZ - animSoleXZ;
        state.pinOffsetXZ.y = 0f;
    }

    private void ProbeTerrainForLeg(in LegBones bones, float charScale, float dt, ref LegRuntimeState state)
    {
        float rootY = transform.position.y;
        float castTopY = rootY + probeRayStartHeight * charScale;
        float castDist = probeRayDistance * charScale;
        float radius = probeSphereRadius * charScale;

        // Shift probe XZ by any active anti-slide pin offset so terrain height matches the actual resolved foot spot.
        float shiftX = state.currentSoleXZ.x - state.animMidSolePos.x;
        float shiftZ = state.currentSoleXZ.z - state.animMidSolePos.z;
        float midProbeX = state.currentSoleXZ.x;
        float midProbeZ = state.currentSoleXZ.z;

        Vector3 heelXZ = new Vector3(state.animHeelPos.x + shiftX, castTopY, state.animHeelPos.z + shiftZ);
        Vector3 toeXZ = new Vector3(state.animToePos.x + shiftX, castTopY, state.animToePos.z + shiftZ);
        Vector3 midXZ = new Vector3(midProbeX, castTopY, midProbeZ);

        // Reuse recent ground probe in PlayMode when foot & character are stationary.
        if (Application.isPlaying && dt > 0f && state.hasCachedProbe && state.hasGroundHit
            && state.cachedProbeAge + dt < 0.25f
            && Mathf.Abs(rootY - state.cachedProbeRootY) < 0.002f
            && (midXZ - state.cachedProbeMid).sqrMagnitude < 0.0001f
            && (heelXZ - state.cachedProbeHeel).sqrMagnitude < 0.0001f
            && (toeXZ - state.cachedProbeToe).sqrMagnitude < 0.0001f)
        {
            state.cachedProbeAge += dt;
            state.hasProbedGround = true;
            state.hasGroundHit = true;
            state.groundReachValidity = state.cachedReachValidity;
            state.contactWeight = state.rawContactWeight * state.cachedReachValidity;
            state.rawGroundWorldY = state.cachedRawGroundWorldY;
            state.rawGroundDeltaY = state.cachedRawGroundWorldY - rootY;
            state.rawGroundNormal = state.cachedRawGroundNormal;
            SmoothGroundSample(true, midProbeX, midProbeZ, charScale, dt, ref state);
            return;
        }

        bool hitHeel = CastGroundPoint(heelXZ, castDist, radius, out RaycastHit heelHit);
        bool hitToe = CastGroundPoint(toeXZ, castDist, radius, out RaycastHit toeHit);
        bool hitMid = CastGroundPoint(midXZ, castDist, radius * 0.6f, out RaycastHit midHit);

        bool wasProbed = state.hasProbedGround;
        state.hasProbedGround = true;

        if (!hitMid && !hitHeel && !hitToe)
        {
            state.hasCachedProbe = false;
            state.hasGroundHit = false;
            state.groundReachValidity = 0f;
            state.contactWeight = 0f;
            state.hasPinXZ = false;
            state.pinBlend = 0f;
            state.pinOffsetXZ = Vector3.zero;
            state.currentSoleXZ = new Vector3(state.animMidSolePos.x, 0f, state.animMidSolePos.z);
            state.rawGroundWorldY = rootY;
            state.rawGroundDeltaY = 0f;
            state.rawGroundNormal = Vector3.up;
            SmoothGroundSample(wasProbed, midProbeX, midProbeZ, charScale, dt, ref state);
            return;
        }

        // Compute representative ground normal from hit normals and heel-to-toe slope line.
        Vector3 normalAccum = Vector3.zero;
        if (hitHeel) normalAccum += heelHit.normal;
        if (hitToe) normalAccum += toeHit.normal;
        if (hitMid) normalAccum += midHit.normal;

        Vector3 hitNormal = normalAccum.sqrMagnitude > 0.0001f ? normalAccum.normalized : Vector3.up;

        if (hitHeel && hitToe)
        {
            Vector3 heelToToe = toeHit.point - heelHit.point;
            float horizSq = heelToToe.x * heelToToe.x + heelToToe.z * heelToToe.z;
            if (horizSq > 0.0001f && Mathf.Abs(heelToToe.y) <= maxStepUp * charScale)
            {
                Vector3 sideAxis = Vector3.Cross(Vector3.up, heelToToe).normalized;
                Vector3 spanNormal = Vector3.Cross(heelToToe, sideAxis).normalized;
                if (spanNormal.y < 0f) spanNormal = -spanNormal;

                // Blend geometric surface normal with local heel-toe plane normal for step edges and terrain grids.
                hitNormal = Vector3.Slerp(hitNormal, spanNormal, 0.35f).normalized;
            }
        }

        // Clamp slope angle relative to world up so steep cliff walls do not over-twist ankles.
        float angleFromUp = Vector3.Angle(Vector3.up, hitNormal);
        if (angleFromUp > maxFootSlopeAngle)
            hitNormal = Vector3.Slerp(Vector3.up, hitNormal, maxFootSlopeAngle / angleFromUp).normalized;

        // Pick sole plane Y so neither heel nor toe penetrates above ground along the clamped slope plane.
        float midY = hitMid
            ? midHit.point.y
            : (hitHeel && hitToe ? 0.5f * (heelHit.point.y + toeHit.point.y) : (hitHeel ? heelHit.point.y : toeHit.point.y));

        float maxDirectHitY = float.NegativeInfinity;
        if (hitMid) maxDirectHitY = Mathf.Max(maxDirectHitY, midHit.point.y);
        if (hitHeel) maxDirectHitY = Mathf.Max(maxDirectHitY, heelHit.point.y);
        if (hitToe) maxDirectHitY = Mathf.Max(maxDirectHitY, toeHit.point.y);

        float requiredMidY = midY;
        if (hitHeel && hitNormal.y > 0.35f)
        {
            float dx = heelHit.point.x - midProbeX;
            float dz = heelHit.point.z - midProbeZ;
            float planeMidYFromHeel = heelHit.point.y + (hitNormal.x * dx + hitNormal.z * dz) / hitNormal.y;
            requiredMidY = Mathf.Max(requiredMidY, planeMidYFromHeel);
        }
        if (hitToe && hitNormal.y > 0.35f)
        {
            float dx = toeHit.point.x - midProbeX;
            float dz = toeHit.point.z - midProbeZ;
            float planeMidYFromToe = toeHit.point.y + (hitNormal.x * dx + hitNormal.z * dz) / hitNormal.y;
            requiredMidY = Mathf.Max(requiredMidY, planeMidYFromToe);
        }
        requiredMidY = Mathf.Min(requiredMidY, maxDirectHitY + 0.025f * charScale);

        float deltaY = requiredMidY - rootY;
        float minAllowed = -maxStepDown * charScale;
        float maxAllowed = maxStepUp * charScale;

        // If ground falls far below maxStepDown (ledge / cliff void), smoothly release foot instead of dragging pelvis down.
        float reachValidity = 1f;
        if (deltaY < minAllowed)
        {
            float excess = minAllowed - deltaY;
            reachValidity = Mathf.Clamp01(1f - excess / Mathf.Max(0.05f, 0.20f * charScale));
            deltaY = Mathf.Max(deltaY, minAllowed);
        }
        else if (deltaY > maxAllowed)
        {
            deltaY = maxAllowed;
        }

        state.hasGroundHit = true;
        state.groundReachValidity = reachValidity;
        state.contactWeight = state.rawContactWeight * reachValidity;
        if (reachValidity <= 0.25f)
        {
            state.hasPinXZ = false;
            state.pinBlend = 0f;
            state.pinOffsetXZ = Vector3.zero;
            state.currentSoleXZ = new Vector3(state.animMidSolePos.x, 0f, state.animMidSolePos.z);
        }

        state.rawGroundDeltaY = deltaY;
        state.rawGroundWorldY = rootY + deltaY;
        state.rawGroundNormal = hitNormal;

        state.hasCachedProbe = true;
        state.cachedProbeHeel = heelXZ;
        state.cachedProbeToe = toeXZ;
        state.cachedProbeMid = midXZ;
        state.cachedProbeRootY = rootY;
        state.cachedProbeAge = 0f;
        state.cachedRawGroundWorldY = state.rawGroundWorldY;
        state.cachedRawGroundNormal = hitNormal;
        state.cachedReachValidity = reachValidity;

        SmoothGroundSample(wasProbed, midProbeX, midProbeZ, charScale, dt, ref state);
    }

    private void SmoothGroundSample(
        bool wasProbed,
        float probeX,
        float probeZ,
        float charScale,
        float dt,
        ref LegRuntimeState state)
    {
        float rootY = transform.position.y;
        Vector3 probeXZ = new Vector3(probeX, 0f, probeZ);

        if (!wasProbed || dt <= 0f)
        {
            state.smoothedGroundWorldY = state.rawGroundWorldY;
            state.smoothedGroundNormal = state.rawGroundNormal;
            state.groundWorldVelY = 0f;
            state.prevProbeSoleXZ = probeXZ;
            state.smoothedGroundDeltaY = state.smoothedGroundWorldY - rootY;
            return;
        }

        // Advance smoothed ground Y along the local terrain slope plane BEFORE SmoothDamp:
        // this eliminates spatial slope-lag during continuous locomotion while still smoothing sharp steps/bumps.
        Vector3 probeStep = probeXZ - state.prevProbeSoleXZ;
        if (probeStep.sqrMagnitude > 0.25f * charScale * charScale)
        {
            state.smoothedGroundWorldY = state.rawGroundWorldY;
            state.groundWorldVelY = 0f;
        }
        else if (state.smoothedGroundNormal.y > 0.35f)
        {
            float slopeAdvanceY = -(state.smoothedGroundNormal.x * probeStep.x + state.smoothedGroundNormal.z * probeStep.z) / state.smoothedGroundNormal.y;
            state.smoothedGroundWorldY += Mathf.Clamp(slopeAdvanceY, -0.25f * charScale, 0.25f * charScale);
        }
        state.prevProbeSoleXZ = probeXZ;

        float smoothTime = state.rawGroundWorldY > state.smoothedGroundWorldY
            ? groundHeightSmoothTime * 0.65f
            : groundHeightSmoothTime;

        state.smoothedGroundWorldY = Mathf.SmoothDamp(
            state.smoothedGroundWorldY,
            state.rawGroundWorldY,
            ref state.groundWorldVelY,
            Mathf.Max(0.005f, smoothTime),
            Mathf.Infinity,
            dt);

        state.smoothedGroundDeltaY = state.smoothedGroundWorldY - rootY;
        state.smoothedGroundNormal = Vector3.Slerp(
            state.smoothedGroundNormal,
            state.rawGroundNormal,
            1f - Mathf.Exp(-footNormalSmoothSpeed * dt));
    }

    private bool CastGroundPoint(Vector3 origin, float maxDistance, float sphereRadius, out RaycastHit bestHit)
    {
        bestHit = default;
        float bestY = float.NegativeInfinity;
        bool found = false;

        int count = Physics.RaycastNonAlloc(origin, Vector3.down, _hitBuffer, maxDistance, groundMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = _hitBuffer[i];
            if (hit.normal.y < 0.30f || ShouldIgnoreCollider(hit.collider)) continue;
            if (hit.point.y > bestY)
            {
                bestY = hit.point.y;
                bestHit = hit;
                found = true;
            }
        }

        if (!found && sphereRadius > 0.002f)
        {
            count = Physics.SphereCastNonAlloc(origin, sphereRadius, Vector3.down, _hitBuffer, maxDistance, groundMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _hitBuffer[i];
                if (hit.normal.y < 0.30f || ShouldIgnoreCollider(hit.collider)) continue;
                if (hit.point.y > bestY)
                {
                    bestY = hit.point.y;
                    bestHit = hit;
                    found = true;
                }
            }
        }

        return found;
    }

    private bool ShouldIgnoreCollider(Collider col)
    {
        if (col == null || col.isTrigger) return true;
        if (col == _controller || col is CharacterController) return true;
        return col.transform == transform || col.transform.IsChildOf(transform);
    }

    private void ComputeDesiredAnkleTarget(in LegBones bones, float charScale, ref LegRuntimeState state)
    {
        float groundDelta = state.smoothedGroundDeltaY * state.groundReachValidity;

        // Animated lowest sole point (keeps natural heel-strike or toe push-off clearance above terrain surface).
        float animLowestSoleY = Mathf.Min(state.animHeelPos.y, state.animToePos.y);
        Vector3 animContactPoint = new Vector3(state.animMidSolePos.x, animLowestSoleY, state.animMidSolePos.z);
        Vector3 animAnkleFromContact = state.animAnklePos - animContactPoint;

        // Tilt foot rotation onto local terrain slope weighted smoothly by ground contact.
        Quaternion slopeTilt = Quaternion.FromToRotation(Vector3.up, state.smoothedGroundNormal);
        Quaternion blendedSlopeTilt = Quaternion.Slerp(Quaternion.identity, slopeTilt, state.contactWeight);

        state.desiredFootRot = blendedSlopeTilt * state.animOrgFootRot;

        float targetSoleSurfaceY = transform.position.y + groundDelta + Mathf.Max(0f, state.animContactClearance * charScale);
        Vector3 soleTarget = new Vector3(state.currentSoleXZ.x, targetSoleSurfaceY, state.currentSoleXZ.z);
        Vector3 rotatedAnkleOffset = blendedSlopeTilt * animAnkleFromContact;

        state.desiredAnkleTarget = soleTarget + rotatedAnkleOffset;

        // Compute true terrain ankle target at the unlagged animated sole XZ (used both for upright pelvis drop
        // and as a slope-aligned retraction line in ApplyReachGuardToAnkleTarget).
        float unlaggedSoleY = targetSoleSurfaceY;
        if (state.hasGroundHit && state.smoothedGroundNormal.y > 0.35f)
        {
            float dx = state.animMidSolePos.x - state.currentSoleXZ.x;
            float dz = state.animMidSolePos.z - state.currentSoleXZ.z;
            unlaggedSoleY -= (state.smoothedGroundNormal.x * dx + state.smoothedGroundNormal.z * dz) / state.smoothedGroundNormal.y;
        }
        Vector3 terrainAnkleTarget = new Vector3(state.animMidSolePos.x, unlaggedSoleY, state.animMidSolePos.z) + rotatedAnkleOffset;
        state.terrainAnkleTarget = terrainAnkleTarget;

        float totalLen = Mathf.Max(0.01f, state.thighLen + state.calfLen);
        float animExt = Mathf.Clamp(state.animLegDist / totalLen, 0f, 0.9996f);
        float comfortableReach = totalLen * Mathf.Max(maxComfortableLegExtension, animExt);

        Vector3 hipToTarget = terrainAnkleTarget - state.animHipPos;
        float horizSq = hipToTarget.x * hipToTarget.x + hipToTarget.z * hipToTarget.z;
        float maxVert = Mathf.Sqrt(Mathf.Max(0f, comfortableReach * comfortableReach - horizSq));

        float requiredHipY = terrainAnkleTarget.y + maxVert;
        float terrainReqDrop = Mathf.Min(0f, requiredHipY - state.animHipPos.y); // negative = pelvis must lower

        // Allow a subtle, bounded natural stride pelvis drop so a trailing pinned stance foot stays locked longer.
        float totalReqDrop = terrainReqDrop;
        if (state.isAnimPlanted
            && state.hasPinXZ
            && maxPinStridePelvisDrop > 0.0001f
            && state.slipAttenuation > 0.05f)
        {
            Vector3 hipToPinned = state.desiredAnkleTarget - state.animHipPos;
            float pinHorizSq = hipToPinned.x * hipToPinned.x + hipToPinned.z * hipToPinned.z;
            float pinMaxVert = Mathf.Sqrt(Mathf.Max(0f, comfortableReach * comfortableReach - pinHorizSq));
            float pinReqDrop = Mathf.Min(0f, (state.desiredAnkleTarget.y + pinMaxVert) - state.animHipPos.y);
            float extraStrideDrop = Mathf.Clamp(
                pinReqDrop - terrainReqDrop,
                -maxPinStridePelvisDrop * charScale * state.slipAttenuation,
                0f);
            totalReqDrop = terrainReqDrop + extraStrideDrop;
        }

        state.requiredPelvisDrop = totalReqDrop;
    }

    private void UpdateAndApplyPelvisOffset(float charScale, float dt, float smoothMaster, float actionCombatDamping)
    {
        if (pelvisControl == null || pelvisAdjustWeight <= 0.001f)
        {
            _pelvisOffsetY = 0f;
            return;
        }

        // Shared minimum floor offset (e.g. CharacterController skinWidth on flat ground or rolling hills)
        // stays weighted at 1.0 even during brief push-off/Run-flight transitions so torso never bounces vertically.
        float sharedGroundDelta = (_leftState.hasGroundHit && _rightState.hasGroundHit)
            ? Mathf.Max(_leftState.smoothedGroundDeltaY, _rightState.smoothedGroundDeltaY)
            : 0f;
        float sharedValidity = (_leftState.hasGroundHit && _rightState.hasGroundHit)
            ? Mathf.Min(_leftState.groundReachValidity, _rightState.groundReachValidity)
            : 0f;
        bool hasSharedFloorDrop = sharedGroundDelta < -0.02f * charScale && sharedValidity > 0.25f;

        float dropWeightL = _leftState.hasGroundHit
            ? _leftState.groundReachValidity * Mathf.Max(_leftState.contactWeight, hasSharedFloorDrop ? 1f : (_leftState.smoothedGroundDeltaY < -0.02f * charScale ? 0.5f : 0f))
            : 0f;
        float dropWeightR = _rightState.hasGroundHit
            ? _rightState.groundReachValidity * Mathf.Max(_rightState.contactWeight, hasSharedFloorDrop ? 1f : (_rightState.smoothedGroundDeltaY < -0.02f * charScale ? 0.5f : 0f))
            : 0f;

        float weightedDropL = _leftState.requiredPelvisDrop * dropWeightL;
        float weightedDropR = _rightState.requiredPelvisDrop * dropWeightR;
        float targetDrop = Mathf.Min(weightedDropL, weightedDropR);

        // Safety: do not crush higher uphill leg below minLegCompressionRatio.
        float minLegLenL = (_leftState.thighLen + _leftState.calfLen) * minLegCompressionRatio;
        float minLegLenR = (_rightState.thighLen + _rightState.calfLen) * minLegCompressionRatio;
        float minAllowedDropL = (_leftState.desiredAnkleTarget.y + minLegLenL) - _leftState.animHipPos.y;
        float minAllowedDropR = (_rightState.desiredAnkleTarget.y + minLegLenR) - _rightState.animHipPos.y;
        float safeFloor = Mathf.Max(minAllowedDropL, minAllowedDropR);

        float maxDropLimit = -maxPelvisDrop * charScale;
        targetDrop = Mathf.Clamp(targetDrop, Mathf.Max(maxDropLimit, Mathf.Min(0f, safeFloor)), 0f);
        targetDrop *= pelvisAdjustWeight * smoothMaster * footPositionWeight * actionCombatDamping;
        _targetPelvisOffsetY = targetDrop;

        if (dt <= 0f)
        {
            _pelvisOffsetY = targetDrop;
            _pelvisVelY = 0f;
        }
        else
        {
            float smoothTime = targetDrop < _pelvisOffsetY ? pelvisDropSmoothTime : pelvisRiseSmoothTime;
            _pelvisOffsetY = Mathf.SmoothDamp(
                _pelvisOffsetY,
                targetDrop,
                ref _pelvisVelY,
                Mathf.Max(0.005f, smoothTime),
                Mathf.Infinity,
                dt);
        }

        if (Mathf.Abs(_pelvisOffsetY) > 0.00001f)
            pelvisControl.position += Vector3.up * _pelvisOffsetY;
    }

    private void ApplyReachGuardToAnkleTarget(in LegBones bones, Vector3 steadyHipPos, ref LegRuntimeState state)
    {
        // Only pull along the slope-aligned line toward terrainAnkleTarget when anti-slide pinning actually
        // shifted the sole away from the animated foot. Never teleport onto a sphere boundary cliff!
        if (state.pinOffsetXZ.sqrMagnitude < 0.0000001f)
            return;

        Vector3 animSoleXZ = new Vector3(state.animMidSolePos.x, 0f, state.animMidSolePos.z);
        Vector3 v = state.terrainAnkleTarget - state.desiredAnkleTarget;
        float vSq = v.sqrMagnitude;
        if (vSq < 0.0000001f)
            return;

        float totalLen = Mathf.Max(0.01f, state.thighLen + state.calfLen);
        float animExt = state.animLegDist / totalLen;
        float reachCap = totalLen * Mathf.Clamp(maxPinReachRatio, 0.95f, 0.9995f);

        float retractT = 0f;
        float plantedRetractT = 0f;

        // 1. Steady-state pin retraction (updates plantedWorldXZ only when steady pelvis cannot reach it).
        if (state.isAnimPlanted)
        {
            float steadyT = SolveSegmentSphereRetract(state.desiredAnkleTarget - steadyHipPos, v, vSq, reachCap);
            if (steadyT > 0.0001f)
            {
                plantedRetractT = Mathf.Max(plantedRetractT, steadyT);
                retractT = Mathf.Max(retractT, steadyT);
            }
        }

        // 2. Momentary reach retraction against actual post-pelvis hip position (does not wipe plantedWorldXZ
        //    while torso is mid-drop toward steadyHipPos).
        float momentaryT = SolveSegmentSphereRetract(state.desiredAnkleTarget - state.animHipPos, v, vSq, reachCap);
        retractT = Mathf.Max(retractT, momentaryT);

        // 3. Anti-knee-squat invariant during upright Walk stance:
        // Allow natural upright stance flex (~17.7deg, ext >= 0.988) so the planted foot stays locked under the hip
        // instead of sliding forward, while still preventing deep knee crouch.
        if (animExt > 0.97f)
        {
            float terrainDist = Vector3.Distance(state.animHipPos, state.terrainAnkleTarget);
            float minWalkDist = Mathf.Min(terrainDist, totalLen * 0.9880f);
            float pinnedDist = Vector3.Distance(state.animHipPos, state.desiredAnkleTarget);
            if (pinnedDist < minWalkDist)
            {
                float uncompressT = SolveSegmentOutsideSphereRetract(state.desiredAnkleTarget - state.animHipPos, v, vSq, minWalkDist);
                plantedRetractT = Mathf.Max(plantedRetractT, uncompressT);
                retractT = Mathf.Max(retractT, uncompressT);
            }
        }

        if (state.isAnimPlanted && plantedRetractT > 0.0001f)
            state.plantedWorldXZ = Vector3.Lerp(state.plantedWorldXZ, animSoleXZ, plantedRetractT);

        if (retractT > 0.0001f)
        {
            state.desiredAnkleTarget = Vector3.Lerp(state.desiredAnkleTarget, state.terrainAnkleTarget, retractT);
            state.currentSoleXZ = Vector3.Lerp(state.currentSoleXZ, animSoleXZ, retractT);
            state.pinOffsetXZ = state.currentSoleXZ - animSoleXZ;
            state.pinOffsetXZ.y = 0f;
        }
    }

    private static float SolveSegmentSphereRetract(Vector3 a, Vector3 v, float vSq, float maxRadius)
    {
        float aSq = a.sqrMagnitude;
        float rSq = maxRadius * maxRadius;
        if (aSq <= rSq) return 0f;

        Vector3 b = a + v;
        if (b.sqrMagnitude >= aSq) return 0f; // moving further away, cannot fix via retract

        if (b.sqrMagnitude >= rSq) return 1f; // even terrain target is >= maxRadius, fully retract to anim target

        // Solve |a + t * v|^2 = rSq -> vSq * t^2 + 2*(a·v)*t + (aSq - rSq) = 0
        float aDotV = Vector3.Dot(a, v);
        float disc = aDotV * aDotV - vSq * (aSq - rSq);
        if (disc <= 0f) return 1f;

        float t = (-aDotV - Mathf.Sqrt(disc)) / vSq;
        return Mathf.Clamp01(t);
    }

    private static float SolveSegmentOutsideSphereRetract(Vector3 a, Vector3 v, float vSq, float minRadius)
    {
        float aSq = a.sqrMagnitude;
        float rSq = minRadius * minRadius;
        if (aSq >= rSq) return 0f;

        Vector3 b = a + v;
        if (b.sqrMagnitude <= aSq) return 0f;
        if (b.sqrMagnitude <= rSq) return 1f;

        float aDotV = Vector3.Dot(a, v);
        float disc = aDotV * aDotV - vSq * (aSq - rSq);
        if (disc <= 0f) return 1f;

        float t = (-aDotV + Mathf.Sqrt(disc)) / vSq;
        return Mathf.Clamp01(t);
    }

    private void SolveLeg(in LegBones bones, float posWeight, float rotWeight, float dt, ref LegRuntimeState state)
    {
        if (posWeight <= 0.0001f && rotWeight <= 0.0001f)
            return;

        Vector3 hipPos = bones.orgThigh.position;
        Vector3 rawTarget = state.desiredAnkleTarget;
        Vector3 blendedTarget = Vector3.Lerp(bones.orgFoot.position, rawTarget, posWeight);

        Vector3 hipToTarget = blendedTarget - hipPos;
        float dist = hipToTarget.magnitude;
        if (dist < 0.001f) return;

        float l1 = state.thighLen;
        float l2 = state.calfLen;
        float minDist = Mathf.Abs(l1 - l2) + 0.001f;
        float maxDist = (l1 + l2) * 0.9995f;
        float clampedDist = Mathf.Clamp(dist, minDist, maxDist);

        Vector3 dirToTarget = hipToTarget / dist;

        // Law of cosines for hip angle.
        float cosAlpha = Mathf.Clamp((l1 * l1 + clampedDist * clampedDist - l2 * l2) / (2f * l1 * clampedDist), -1f, 1f);
        float sinAlpha = Mathf.Sqrt(Mathf.Max(0f, 1f - cosAlpha * cosAlpha));

        // Pole vector: matches Hsin.blend's forward pole (Bip001Thigh_ik_target at -Y in Blender == +forward in Unity),
        // smoothed in character-local space so rapid turns never lag and knee bend transitions never flicker.
        Vector3 poleDir = ComputeKneePoleDirection(bones, hipPos, dirToTarget, dt, ref state);

        // Orthogonalize pole against hip-to-target axis.
        Vector3 polePerp = poleDir - Vector3.Dot(poleDir, dirToTarget) * dirToTarget;
        if (polePerp.sqrMagnitude < 0.0001f)
        {
            Vector3 fallbackForward = Vector3.Cross(transform.right, dirToTarget);
            polePerp = fallbackForward.sqrMagnitude > 0.0001f
                ? fallbackForward.normalized
                : Vector3.Cross(Vector3.right, dirToTarget).normalized;
        }
        else
        {
            polePerp.Normalize();
        }

        Vector3 solvedKnee = hipPos + (l1 * cosAlpha) * dirToTarget + (l1 * sinAlpha) * polePerp;
        state.solvedKneePos = solvedKnee;

        // Solve ORG thigh rotation.
        Vector3 animUpperDir = (bones.orgCalf.position - hipPos).normalized;
        Vector3 solvedUpperDir = (solvedKnee - hipPos).normalized;
        if (animUpperDir.sqrMagnitude > 0.0001f && solvedUpperDir.sqrMagnitude > 0.0001f)
        {
            Quaternion thighDelta = Quaternion.FromToRotation(animUpperDir, solvedUpperDir);
            bones.orgThigh.rotation = thighDelta * state.animOrgThighRot;
        }

        // Solve ORG calf rotation after thigh moved ORG calf into solvedKnee.
        Vector3 currentLowerDir = (bones.orgFoot.position - bones.orgCalf.position).normalized;
        Vector3 targetAnkleOnCircle = hipPos + dirToTarget * clampedDist;
        Vector3 solvedLowerDir = (targetAnkleOnCircle - bones.orgCalf.position).normalized;
        if (currentLowerDir.sqrMagnitude > 0.0001f && solvedLowerDir.sqrMagnitude > 0.0001f)
        {
            Quaternion calfDelta = Quaternion.FromToRotation(currentLowerDir, solvedLowerDir);
            bones.orgCalf.rotation = calfDelta * bones.orgCalf.rotation;
        }

        // Synchronize DEF-Bip001Thigh / DEF-Bip001Calf so thigh/shin skin and boot cuff stay locked to ORG-Bip001Foot.
        if (bones.defThigh != null)
        {
            Quaternion netThighDelta = bones.orgThigh.rotation * Quaternion.Inverse(state.animOrgThighRot);
            bones.defThigh.rotation = netThighDelta * state.animDefThighRot;
        }

        if (bones.defCalf != null)
        {
            Quaternion netCalfDelta = bones.orgCalf.rotation * Quaternion.Inverse(state.animOrgCalfRot);
            bones.defCalf.rotation = netCalfDelta * state.animDefCalfRot;
            bones.defCalf.position = bones.orgCalf.position;
        }

        // Apply smoothed terrain slope rotation to ORG-Bip001Foot and keep DEF-Bip001Foot / Bip001Foot_ik.{L,R} synced.
        if (rotWeight > 0.0001f)
            bones.orgFoot.rotation = Quaternion.Slerp(state.animOrgFootRot, state.desiredFootRot, rotWeight);

        if (bones.defFoot != null)
        {
            bones.defFoot.position = bones.orgFoot.position;
            bones.defFoot.rotation = bones.orgFoot.rotation;
        }

        if (bones.footIK != null)
        {
            Quaternion footRotDelta = bones.orgFoot.rotation * Quaternion.Inverse(state.animOrgFootRot);
            bones.footIK.position = Vector3.Lerp(state.animIKBonePos, bones.orgFoot.position, posWeight);
            bones.footIK.rotation = footRotDelta * state.animIKBoneRot;
        }
    }

    private Vector3 ComputeKneePoleDirection(
        in LegBones bones,
        Vector3 hipPos,
        Vector3 hipToTargetDir,
        float dt,
        ref LegRuntimeState state)
    {
        // Foot horizontal forward vector blended with character forward for natural turnout pole.
        Vector3 footFwd = state.animToePos - state.animHeelPos;
        footFwd.y = 0f;
        Vector3 charFwd = transform.forward;
        charFwd.y = 0f;

        Vector3 baseForward = footFwd.sqrMagnitude > 0.0004f
            ? Vector3.Slerp(charFwd.sqrMagnitude > 0.0001f ? charFwd.normalized : Vector3.forward, footFwd.normalized, 0.65f)
            : (charFwd.sqrMagnitude > 0.0001f ? charFwd.normalized : Vector3.forward);

        Vector3 outward = transform.right * (bones.sideSign * kneeOutwardBias);
        Vector3 anatomicalPole = (baseForward + outward).normalized;
        Vector3 targetWorldPole = anatomicalPole;

        // Extract animated knee offset perpendicular to animated hip-to-ankle line and blend smoothly.
        Vector3 animAxis = state.animAnklePos - state.animHipPos;
        float animLen = animAxis.magnitude;
        if (animLen > 0.01f)
        {
            Vector3 animDir = animAxis / animLen;
            Vector3 kneeVec = state.animKneePos - state.animHipPos;
            Vector3 animKneeOffset = kneeVec - Vector3.Dot(kneeVec, animDir) * animDir;
            float bendMag = animKneeOffset.magnitude;

            if (bendMag > minAnimKneeBendForPlane)
            {
                Vector3 animPole = animKneeOffset / bendMag;
                float alignWeight = SmoothStep(-0.20f, 0.25f, Vector3.Dot(animPole, anatomicalPole));
                float bendWeight = SmoothStep(minAnimKneeBendForPlane, minAnimKneeBendForPlane * 4f, bendMag);
                targetWorldPole = Vector3.Slerp(anatomicalPole, animPole, bendWeight * alignWeight).normalized;
            }
        }

        Vector3 targetLocalPole = transform.InverseTransformDirection(targetWorldPole);
        if (!state.hasPrevLocalPole || dt <= 0f)
        {
            state.smoothedLocalPole = targetLocalPole;
            state.hasPrevLocalPole = true;
        }
        else
        {
            state.smoothedLocalPole = Vector3.Slerp(
                state.smoothedLocalPole,
                targetLocalPole,
                1f - Mathf.Exp(-24f * dt)).normalized;
        }

        return transform.TransformDirection(state.smoothedLocalPole).normalized;
    }

    private float GetCharacterScale()
    {
        float y = Mathf.Abs(transform.lossyScale.y);
        return y > 0.001f ? y : 1f;
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        if (edge1 <= edge0) return x >= edge1 ? 1f : 0f;
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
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
        if (!drawDebugGizmos || !_rigResolved) return;

        DrawLegGizmos(_leftBones, _leftState, Color.cyan);
        DrawLegGizmos(_rightBones, _rightState, Color.green);
    }

    private static void DrawLegGizmos(in LegBones bones, in LegRuntimeState state, Color color)
    {
        if (!bones.IsValid) return;

        Gizmos.color = color;
        Gizmos.DrawLine(bones.orgThigh.position, bones.orgCalf.position);
        Gizmos.DrawLine(bones.orgCalf.position, bones.orgFoot.position);
        Gizmos.DrawWireSphere(state.desiredAnkleTarget, 0.03f);

        if (state.hasGroundHit)
        {
            Gizmos.color = Color.yellow;
            Vector3 groundPt = new Vector3(state.currentSoleXZ.x, bones.orgFoot.parent != null ? state.desiredAnkleTarget.y - 0.1f : 0f, state.currentSoleXZ.z);
            Gizmos.DrawRay(groundPt, state.smoothedGroundNormal * 0.25f);
        }
    }
}
