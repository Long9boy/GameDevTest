using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lower-limb Terrain Inverse Kinematics (IK), paw normal alignment, and anti-slide
/// stance pinning for Hsin-Fox.
///
/// Design constraint:
/// - NEVER modifies the body/pelvis spine (spine.004) or upper proximal joints near the torso
///   (thigh.{L,R}, shoulder.{L,R}, front_thigh.{L,R}) so the model's torso posture and height
///   never sink down.
/// - Drives only the lower 2-bone chains emerging below the torso fur:
///   * Hind Left / Right:  shin.{L,R} -> foot.{L,R} -> toe.{L,R}        (backward hock pole)
///   * Front Left / Right: front_shin.{L,R} -> front_foot.{L,R} -> front_toe.{L,R} (forward carpal pole)
///
/// Runs after HsinMovement (-100) and Animator, before HsinFoxHeadLookIK (250) and MagicaCloth2.
/// </summary>
[DefaultExecutionOrder(0)]
public class HsinFoxFootIK : MonoBehaviour
{
    public enum LegId
    {
        HindLeft = 0,
        HindRight = 1,
        FrontLeft = 2,
        FrontRight = 3
    }

    public const int LegCount = 4;

    [Header("Enable & Blending")]
    [Tooltip("Master enable toggle for fox lower-limb terrain IK.")]
    public bool enableFootIK = true;

    [HideInInspector]
    public bool suspend;

    [Range(0f, 1f)]
    [Tooltip("Overall position IK weight.")]
    public float ikPositionWeight = 1f;

    [Range(0f, 1f)]
    [Tooltip("Overall paw rotation alignment weight.")]
    public float ikRotationWeight = 1f;

    [Tooltip("Speed at which IK blends out when entering Jump, Swim, or morph transitions.")]
    public float weightBlendOutSpeed = 14f;

    [Tooltip("Speed at which IK blends back in when returning to grounded locomotion.")]
    public float weightBlendInSpeed = 10f;

    [Header("Reference Transforms (Read-Only — Never Modified)")]
    [Tooltip("Read-only reference to spine.004 (kept strictly untouched so torso height never drops).")]
    public Transform pelvisBone;

    [Tooltip("Read-only reference to spine.008 used for pole forward orientation (never modified).")]
    public Transform chestBone;

    [Header("Terrain Probing & Paw Alignment")]
    [Tooltip("Collider layers considered walkable ground.")]
    public LayerMask groundMask = ~0;

    [Tooltip("Ray/SphereCast start height above character root (scaled).")]
    public float probeRayStartHeight = 0.34f;

    [Tooltip("Total downward probe distance (scaled).")]
    public float probeRayDistance = 1.00f;

    [Tooltip("SphereCast radius for paw terrain probing (scaled).")]
    public float probeSphereRadius = 0.022f;

    [Tooltip("Forward/backward offset around the paw center for multi-point slope sampling (scaled).")]
    public float pawProbeSpan = 0.038f;

    [Tooltip("Maximum step-up height accepted per paw (scaled).")]
    public float maxStepUp = 0.20f;

    [Tooltip("Maximum step-down depth accepted per paw before leg releases gracefully (scaled).")]
    public float maxStepDown = 0.30f;

    [Tooltip("Vertical resting clearance of paw pad bottom above hit ground (scaled; matches Hsin-Fox.fbx rest sole ~0.004m).")]
    public float footHeightOffset = 0.004f;

    [Tooltip("Distance from hind toe bone pivot down to resting ground plane (scaled).")]
    public float hindToeToGroundOffset = 0.044f;

    [Tooltip("Distance from front toe bone pivot down to resting ground plane (scaled).")]
    public float frontToeToGroundOffset = 0.033f;

    [Tooltip("SmoothDamp time for sampled ground elevation.")]
    public float groundHeightSmoothTime = 0.03f;

    [Tooltip("Maximum paw alignment slope angle relative to world up.")]
    [Range(0f, 65f)]
    public float maxFootSlopeAngle = 38f;

    [Tooltip("Smoothing speed for paw ground normal rotation.")]
    public float footNormalSmoothSpeed = 18f;

    [Header("Lower-Limb 2-Bone Solve & Anti-Slide Pinning")]
    [Tooltip("Maximum extension ratio of upper+mid lower-leg segments to preserve natural joint bend.")]
    [Range(0.90f, 0.996f)]
    public float maxHindReachRatio = 0.985f;

    [Tooltip("Maximum extension ratio of front lower-leg segments (front_shin + front_foot rests near straight).")]
    [Range(0.94f, 0.999f)]
    public float maxFrontReachRatio = 0.996f;

    [Header("Root Grounding & Downward Reach (Zero Spine Crouch)")]
    [Tooltip("When Fox is child of Hsin's CharacterController, settle root localPosition.y rigidly to cancel skinWidth float without lowering spine.004.")]
    public bool enableRootSkinWidthOffset = true;

    [Tooltip("Additional rigid root settle allowed beyond CharacterController.skinWidth on downhill slopes (keeps hind legs un-squashed).")]
    [Range(0f, 0.12f)]
    public float maxSlopeRootSettle = 0.055f;

    [Tooltip("Maximum hind lower-leg upward compression permitted while settling root onto downhill slopes.")]
    [Range(0.02f, 0.12f)]
    public float maxUphillCompressionForRootSettle = 0.065f;

    [Tooltip("SmoothDamp time for rigid fox root ground settle.")]
    public float rootOffsetSmoothTime = 0.06f;

    [Tooltip("Allow thigh.{L,R} and front_thigh.{L,R} to extend strictly downward when terrain drops below lower-limb reach (never raises or crouches body).")]
    public bool enableDownwardProximalReach = true;

    [Tooltip("Enable reach-bounded XZ world pinning during paw ground contact to reduce Walk/Run sliding.")]
    public bool enableAntiSlidePinning = true;

    [Range(0f, 1f)]
    public float antiSlideWeight = 1f;

    [Tooltip("Animated sole height above root below which stance pinning engages (scaled).")]
    public float stanceEnterClearance = 0.016f;

    [Tooltip("Animated sole height above root above which stance pinning releases into swing (scaled).")]
    public float stanceExitClearance = 0.024f;

    [Tooltip("Animated sole clearance above which paw reaches full swing (scaled).")]
    public float fullSwingClearance = 0.045f;

    [Tooltip("Maximum horizontal pin drift from animated paw before softly yielding (scaled).")]
    public float maxPinDeviationFromAnim = 0.14f;

    [Tooltip("Release speed (1/sec) for XZ anti-slide offset upon paw lift.")]
    public float pinReleaseSmoothSpeed = 14f;

    [Tooltip("Stance slip speed (m/s, scaled) where anti-slide begins tapering so fast Run/Sprint glides cleanly.")]
    public float antiSlideSlipFadeStart = 1.0f;

    [Tooltip("Stance slip speed (m/s, scaled) where anti-slide yields smoothly to clip stride.")]
    public float antiSlideSlipFadeEnd = 1.65f;

    [Header("Walk Joint Flexion Control (Lower Joints Only)")]
    [Tooltip("Scales excess paw lift during Walk swing so lower joints bend less aggressively.")]
    [Range(0.30f, 1f)]
    public float walkSwingLiftScale = 0.55f;

    [Tooltip("Minimum extension ratio enforced on hind lower legs during Walk when ground clearance permits.")]
    [Range(0.75f, 0.96f)]
    public float walkMinHindReachRatio = 0.91f;

    [Tooltip("Minimum extension ratio enforced on front lower legs during Walk when ground clearance permits.")]
    [Range(0.85f, 0.995f)]
    public float walkMinFrontReachRatio = 0.98f;

    [Tooltip("Scales max anti-slide horizontal lag during Walk to avoid trailing lower-joint crunches.")]
    [Range(0.4f, 1f)]
    public float walkPinDeviationScale = 0.75f;

    [Tooltip("Optional Walk blend override for tests (-1 = auto from Animator/HsinMovement, 0..1 = forced).")]
    [HideInInspector]
    public float walkWeightOverride = -1f;

    [Header("Hock / Carpus Pole Settings")]
    [Tooltip("Minimum animated lower-joint bend offset before blending with anatomical pole.")]
    public float minAnimBendForPlane = 0.008f;

    [Tooltip("Outward anatomical turnout bias for hind hocks (foot.{L,R}).")]
    [Range(0f, 0.35f)]
    public float hindHockOutwardBias = 0.06f;

    [Tooltip("Outward anatomical turnout bias for front wrists (front_foot.{L,R}).")]
    [Range(0f, 0.35f)]
    public float frontWristOutwardBias = 0.05f;

    [Header("Debug")]
    public bool drawDebugGizmos = false;

    private const int DefaultExcludedLayerMask = (1 << 2) | (1 << 4) | (1 << 5) | (1 << 8) | (1 << 9) | (1 << 10);

    private struct LegBones
    {
        public LegId id;
        public bool isFront;
        public float sideSign;        // -1 left, +1 right
        public float poleForwardSign; // -1 hind hock (bends backward), +1 front carpus (bends forward)

        // Proximal upper joint (used ONLY for strictly downward reach recruitment when terrain drops below lower reach):
        public Transform proximal; // thigh.{L,R} or front_thigh.{L,R}
        public float proximalPoleSign; // +1 hind stifle (forward), -1 front elbow (backward)

        // Primary lower 2-bone chain (handles flat, Walk, and upward steps cleanly):
        public Transform upper; // shin.{L,R} or front_shin.{L,R}
        public Transform mid;   // foot.{L,R} or front_foot.{L,R}
        public Transform paw;   // toe.{L,R} or front_toe.{L,R}

        public bool IsValid => upper != null && mid != null && paw != null;
    }

    private struct LegRuntimeState
    {
        public bool initialized;

        public Vector3 animProxPos;
        public Vector3 animUpperPos;
        public Vector3 animMidPos;
        public Vector3 animPawPos;
        public Vector3 animSolePos;
        public Quaternion animProxRot;
        public Quaternion animUpperRot;
        public Quaternion animMidRot;
        public Quaternion animPawRot;

        public float upperLen;
        public float midLen;
        public float animClearance;

        // Probed terrain data
        public bool hasProbedGround;
        public bool hasGroundHit;
        public float groundReachValidity;
        public float rawGroundWorldY;
        public float smoothedGroundWorldY;
        public float groundWorldVelY;
        public float rawGroundDeltaY;
        public float smoothedGroundDeltaY;
        public Vector3 prevProbeSoleXZ;
        public Vector3 rawGroundNormal;
        public Vector3 smoothedGroundNormal;

        // Stationary ground probe cache (PlayMode only)
        public bool hasCachedProbe;
        public Vector3 cachedProbeMidOrigin;
        public Vector3 cachedProbeSpanOffset;
        public float cachedProbeRootY;
        public float cachedProbeAge;
        public float cachedRawGroundWorldY;
        public Vector3 cachedRawGroundNormal;
        public float cachedReachValidity;

        // Stance & anti-slide state
        public bool isAnimPlanted;
        public float rawContactWeight;
        public float contactWeight;
        public bool hasPrevAnimClearance;
        public float prevAnimClearance;
        public bool hasPrevAnimSoleXZ;
        public Vector3 prevAnimSoleXZ;
        public int plantedFrameCount;
        public float smoothedStanceSlipSpeed;
        public float slipAttenuation;

        public bool hasPinXZ;
        public Vector3 plantedWorldXZ;
        public Vector3 currentSoleXZ;
        public Vector3 pinOffsetXZ;
        public Vector3 pinReleaseVelXZ;
        public float pinBlend;
        public float pinBlendVel;

        // Pole continuity (character-local)
        public bool hasPrevLocalPole;
        public Vector3 smoothedLocalPole;

        // Final targets / gizmo outputs
        public Vector3 desiredPawTarget;
        public Vector3 solvedMidPos;
        public Quaternion desiredPawRot;
    }

    private readonly LegBones[] _legs = new LegBones[LegCount];
    private readonly LegRuntimeState[] _legStates = new LegRuntimeState[LegCount];
    private readonly RaycastHit[] _hitBuffer = new RaycastHit[16];

    private static readonly Dictionary<string, Transform> BoneLookupCache =
        new Dictionary<string, Transform>(128);

    private Animator _animator;
    private CharacterController _controller;
    private HsinMovement _movement;

    private bool _rigResolved;
    private bool _hasGroundedParam;
    private bool _hasSwimmingParam;
    private float _masterWeight;
    private float _walkWeight;
    private float _walkWeightVel;
    private float _rootOffsetY;
    private float _rootOffsetVelY;
    private float _appliedRootOffsetY;
    private bool _hasPrevRootPos;
    private Vector3 _prevRootPos;

    private static readonly int P_Grounded = Animator.StringToHash("Grounded");
    private static readonly int P_Swimming = Animator.StringToHash("Swimming");

    public bool IsRigResolved => _rigResolved;
    public float MasterWeight => _masterWeight;
    public float WalkWeight => _walkWeight;
    public float AppliedRootOffsetY => _appliedRootOffsetY;

    public Transform GetUpperBone(LegId leg) => _legs[(int)leg].upper;
    public Transform GetMidBone(LegId leg) => _legs[(int)leg].mid;
    public Transform GetPawBone(LegId leg) => _legs[(int)leg].paw;

    public bool HasGroundHit(LegId leg) => _legStates[(int)leg].hasGroundHit;
    public bool IsLegPlanted(LegId leg) => _legStates[(int)leg].isAnimPlanted;
    public float GetPinBlend(LegId leg) => _legStates[(int)leg].pinBlend;
    public float GetGroundDeltaY(LegId leg) => _legStates[(int)leg].smoothedGroundDeltaY;
    public Vector3 GetGroundNormal(LegId leg) => _legStates[(int)leg].smoothedGroundNormal;
    public Vector3 GetSolvedMidPos(LegId leg) => _legStates[(int)leg].solvedMidPos;
    public Vector3 GetDesiredPawTarget(LegId leg) => _legStates[(int)leg].desiredPawTarget;

    private void Reset()
    {
        groundMask = ~DefaultExcludedLayerMask;
        ResolveRig();
    }

    private void Awake()
    {
        Initialize();
    }

    private void OnEnable()
    {
        for (int i = 0; i < LegCount; i++)
            _legStates[i].hasCachedProbe = false;
        if (!_rigResolved)
            ResolveRig();
    }

    /// <summary>
    /// Initializes references and resolves the 4 quadruped lower-leg chains without modifying
    /// torso or proximal upper limb bones.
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

        if (_controller == null)
        {
            _controller = GetComponent<CharacterController>();
            if (_controller == null && _movement != null)
                _controller = _movement.GetComponent<CharacterController>();
            if (_controller == null)
                _controller = GetComponentInParent<CharacterController>();
        }

        if (groundMask.value == ~0)
            groundMask = ~DefaultExcludedLayerMask;

        if (!_hasGroundedParam && !_hasSwimmingParam)
            CacheAnimatorParameters();

        if (!_rigResolved)
            ResolveRig();
    }

    private void CacheAnimatorParameters()
    {
        _hasGroundedParam = false;
        _hasSwimmingParam = false;
        if (_animator == null || _animator.runtimeAnimatorController == null || !_animator.isInitialized)
            return;

        AnimatorControllerParameter[] parameters = _animator.parameters;
        for (int i = 0; i < parameters.Length; i++)
        {
            int hash = parameters[i].nameHash;
            if (hash == P_Grounded) _hasGroundedParam = true;
            else if (hash == P_Swimming) _hasSwimmingParam = true;
        }
    }

    /// <summary>
    /// Resolves shin->foot->toe (hind) and front_shin->front_foot->front_toe (front).
    /// </summary>
    public void ResolveRig()
    {
        Transform skeletonRoot = FindDescendantByName(transform, "metarig") ?? transform;
        BuildBoneLookup(skeletonRoot);

        if (pelvisBone == null)
            pelvisBone = LookupBone("spine.004");

        if (chestBone == null)
            chestBone = LookupBone("spine.008");

        ResolveLegSlot(LegId.HindLeft, isFront: false, side: "L", sideSign: -1f, poleSign: -1f);
        ResolveLegSlot(LegId.HindRight, isFront: false, side: "R", sideSign: 1f, poleSign: -1f);
        ResolveLegSlot(LegId.FrontLeft, isFront: true, side: "L", sideSign: -1f, poleSign: 1f);
        ResolveLegSlot(LegId.FrontRight, isFront: true, side: "R", sideSign: 1f, poleSign: 1f);

        BoneLookupCache.Clear();

        _rigResolved = _legs[0].IsValid
            && _legs[1].IsValid
            && _legs[2].IsValid
            && _legs[3].IsValid;
    }

    private void ResolveLegSlot(LegId id, bool isFront, string side, float sideSign, float poleSign)
    {
        string prefix = isFront ? "front_" : string.Empty;
        _legs[(int)id] = new LegBones
        {
            id = id,
            isFront = isFront,
            sideSign = sideSign,
            poleForwardSign = poleSign,
            proximal = LookupBone(prefix + "thigh." + side),
            proximalPoleSign = isFront ? -1f : 1f,
            upper = LookupBone(prefix + "shin." + side),
            mid = LookupBone(prefix + "foot." + side),
            paw = LookupBone(prefix + "toe." + side)
        };
    }

    /// <summary>
    /// Clears runtime smoothing and pinning state (useful after teleports or in tests).
    /// </summary>
    public void ResetRuntimeBlending()
    {
        if (Mathf.Abs(transform.localPosition.y - _appliedRootOffsetY) < 0.01f)
            ApplyRootOffsetY(0f);
        else
            _appliedRootOffsetY = 0f;

        _masterWeight = 0f;
        _walkWeight = 0f;
        _walkWeightVel = 0f;
        _rootOffsetY = 0f;
        _rootOffsetVelY = 0f;
        _hasPrevRootPos = false;

        for (int i = 0; i < LegCount; i++)
            _legStates[i] = default;
    }

    private void ApplyRootOffsetY(float targetAppliedOffsetY)
    {
        float delta = targetAppliedOffsetY - _appliedRootOffsetY;
        if (Mathf.Abs(delta) > 1e-6f)
        {
            Vector3 lp = transform.localPosition;
            lp.y += delta;
            transform.localPosition = lp;
            _appliedRootOffsetY = targetAppliedOffsetY;
        }
    }

    private void LateUpdate()
    {
        EvaluateStep(Time.deltaTime);
    }

    /// <summary>
    /// Evaluates one deterministic step of Hsin-Fox lower-limb IK and paw normal alignment.
    /// Leaves spine.004, thigh.{L,R}, and front_thigh.{L,R} 100% untouched.
    /// Pass dt &lt;= 0 for instantaneous evaluation.
    /// </summary>
    public void EvaluateStep(float dt)
    {
        if (!_rigResolved)
        {
            Initialize();
            if (!_rigResolved)
                return;
        }

        float charScale = GetCharacterScale();
        float rootPlanarSpeed = ComputeRootPlanarSpeed(dt);

        bool blocked = EvaluateAnimatorBlockAndWalkWeight(!enableFootIK || suspend, out float targetWalkWeight);
        UpdateMasterWeight(blocked, dt);
        UpdateWalkWeight(blocked ? 0f : targetWalkWeight, dt);

        if (_masterWeight <= 0.0005f)
        {
            ApplyRootOffsetY(0f);
            _rootOffsetY = 0f;
            _rootOffsetVelY = 0f;
            for (int i = 0; i < LegCount; i++)
            {
                _legStates[i].hasCachedProbe = false;
                ResetLegTransientPinning(ref _legStates[i]);
            }
            return;
        }

        // 1. Capture raw animated lower-leg poses.
        for (int i = 0; i < LegCount; i++)
            CaptureAnimatedLegState(in _legs[i], charScale, ref _legStates[i]);

        // 2. Contact classification & reach-bounded XZ anti-slide pinning.
        for (int i = 0; i < LegCount; i++)
            UpdatePawContactAndPinning(in _legs[i], charScale, dt, rootPlanarSpeed, ref _legStates[i]);

        // 3. Multi-point terrain probe under each resolved paw XZ (relative to unshifted base root Y).
        float baseRootY = transform.position.y - _appliedRootOffsetY;
        for (int i = 0; i < LegCount; i++)
            ProbeTerrainForLeg(baseRootY, charScale, dt, ref _legStates[i]);

        // 4. Rigidly cancel CharacterController.skinWidth float (+ slight slope settle) on child fox root.
        float prevAppliedRootOffsetY = _appliedRootOffsetY;
        UpdateRootSkinWidthGrounding(baseRootY, charScale, dt);
        float rootDeltaY = _appliedRootOffsetY - prevAppliedRootOffsetY;
        if (Mathf.Abs(rootDeltaY) > 1e-6f)
            ShiftAnimatedSnapshotsY(rootDeltaY);

        // 5. Solve each lower leg chain (recruiting thigh/front_thigh strictly downward only when needed).
        for (int i = 0; i < LegCount; i++)
            SolveLeg(in _legs[i], charScale, dt, ref _legStates[i]);
    }

    private float ComputeRootPlanarSpeed(float dt)
    {
        Vector3 rootPos = transform.position;
        float speed = 0f;
        if (_hasPrevRootPos && dt > 0.0001f)
        {
            float dx = rootPos.x - _prevRootPos.x;
            float dz = rootPos.z - _prevRootPos.z;
            speed = Mathf.Sqrt(dx * dx + dz * dz) / dt;
        }
        _prevRootPos = rootPos;
        _hasPrevRootPos = true;
        return speed;
    }

    private bool EvaluateAnimatorBlockAndWalkWeight(bool preBlocked, out float targetWalkWeight)
    {
        targetWalkWeight = 0f;
        if (preBlocked)
            return true;

        if (_movement != null && _movement.IsSwimming)
            return true;

        bool hasActiveAnimator = _animator != null && _animator.isActiveAndEnabled && _animator.isInitialized;
        bool hasControllerLayer = hasActiveAnimator && _animator.runtimeAnimatorController != null && _animator.layerCount > 0;

        if (hasActiveAnimator)
        {
            if (!_hasGroundedParam && !_hasSwimmingParam)
                CacheAnimatorParameters();

            if (_hasSwimmingParam && _animator.GetBool(P_Swimming))
                return true;

            if (_hasGroundedParam && !_animator.GetBool(P_Grounded))
                return true;
        }

        if (hasControllerLayer)
        {
            AnimatorStateInfo current = _animator.GetCurrentAnimatorStateInfo(0);
            if (IsDisallowedStateInfo(in current))
                return true;

            bool inTransition = _animator.IsInTransition(0);
            AnimatorStateInfo next = default;
            if (inTransition)
            {
                next = _animator.GetNextAnimatorStateInfo(0);
                if (IsDisallowedStateInfo(in next))
                    return true;
            }

            if (walkWeightOverride >= 0f)
            {
                targetWalkWeight = Mathf.Clamp01(walkWeightOverride);
            }
            else
            {
                float curW = current.shortNameHash == H_Walk ? 1f : 0f;
                if (inTransition)
                {
                    float nextW = next.shortNameHash == H_Walk ? 1f : 0f;
                    targetWalkWeight = Mathf.Max(curW, nextW) > 0.5f && nextW < curW ? nextW : Mathf.Max(curW, nextW);
                }
                else
                {
                    targetWalkWeight = curW;
                }
            }
            return false;
        }

        if (walkWeightOverride >= 0f)
            targetWalkWeight = Mathf.Clamp01(walkWeightOverride);
        else if (_movement != null)
            targetWalkWeight = _movement.CurrentGait == HsinMovement.Gait.Walk ? 1f : 0f;

        return false;
    }

    private static readonly int T_Air = Animator.StringToHash("Air");
    private static readonly int T_Swim = Animator.StringToHash("Swim");
    private static readonly int T_Spell = Animator.StringToHash("Spell");
    private static readonly int T_Attack = Animator.StringToHash("Attack");
    private static readonly int T_Death = Animator.StringToHash("Death");
    private static readonly int T_Stun = Animator.StringToHash("Stun");
    private static readonly int H_Jump = Animator.StringToHash("Jump");
    private static readonly int H_Swim = Animator.StringToHash("Swim");
    private static readonly int H_SwimIdle = Animator.StringToHash("Swim-Idle");
    private static readonly int H_Spell1Fox = Animator.StringToHash("Spell1-Fox-Transform");
    private static readonly int H_Spell1Human = Animator.StringToHash("Spell1-Human-Transform");
    private static readonly int H_Walk = Animator.StringToHash("Walk");

    private static bool IsDisallowedStateInfo(in AnimatorStateInfo state)
    {
        int t = state.tagHash;
        if (t == T_Air || t == T_Swim || t == T_Spell || t == T_Attack || t == T_Death || t == T_Stun)
            return true;

        int h = state.shortNameHash;
        return h == H_Jump
            || h == H_Swim
            || h == H_SwimIdle
            || h == H_Spell1Fox
            || h == H_Spell1Human;
    }

    private void UpdateMasterWeight(bool blocked, float dt)
    {
        float target = blocked ? 0f : 1f;
        if (dt <= 0f)
        {
            _masterWeight = target;
            return;
        }

        float rate = blocked ? weightBlendOutSpeed : weightBlendInSpeed;
        _masterWeight = Mathf.MoveTowards(_masterWeight, target, Mathf.Max(0.1f, rate) * dt);
    }

    private void UpdateWalkWeight(float targetWalkWeight, float dt)
    {
        targetWalkWeight = Mathf.Clamp01(targetWalkWeight);
        if (dt <= 0f)
        {
            _walkWeight = targetWalkWeight;
            _walkWeightVel = 0f;
            return;
        }

        _walkWeight = Mathf.SmoothDamp(_walkWeight, targetWalkWeight, ref _walkWeightVel, 0.12f, Mathf.Infinity, dt);
    }

    private void CaptureAnimatedLegState(in LegBones bones, float charScale, ref LegRuntimeState state)
    {
        Vector3 upperPos = bones.upper.position;
        Vector3 midPos = bones.mid.position;
        Vector3 pawPos = bones.paw.position;

        state.animProxPos = bones.proximal != null ? bones.proximal.position : upperPos;
        state.animProxRot = bones.proximal != null ? bones.proximal.rotation : Quaternion.identity;
        state.animUpperPos = upperPos;
        state.animMidPos = midPos;
        state.animPawPos = pawPos;
        state.animUpperRot = bones.upper.rotation;
        state.animMidRot = bones.mid.rotation;
        state.animPawRot = bones.paw.rotation;

        state.upperLen = Mathf.Max(0.01f, Vector3.Distance(upperPos, midPos));
        state.midLen = Mathf.Max(0.01f, Vector3.Distance(midPos, pawPos));

        float toeOffset = (bones.isFront ? frontToeToGroundOffset : hindToeToGroundOffset) * charScale;
        Vector3 charUp = GetCharacterUp();
        state.animSolePos = pawPos - charUp * toeOffset;

        float rootY = transform.position.y;
        float invScale = 1f / Mathf.Max(0.001f, charScale);
        state.animClearance = (state.animSolePos.y - rootY) * invScale;

        if (!state.initialized)
        {
            state.initialized = true;
            state.rawGroundNormal = Vector3.up;
            state.smoothedGroundNormal = Vector3.up;
            state.currentSoleXZ = new Vector3(state.animSolePos.x, 0f, state.animSolePos.z);
        }
    }

    private void UpdatePawContactAndPinning(
        in LegBones bones,
        float charScale,
        float dt,
        float rootPlanarSpeed,
        ref LegRuntimeState state)
    {
        float invDt = dt > 0.0001f ? 1f / dt : 0f;
        float liftSpeed = state.hasPrevAnimClearance && invDt > 0f
            ? (state.animClearance - state.prevAnimClearance) * invDt
            : 0f;
        state.prevAnimClearance = state.animClearance;
        state.hasPrevAnimClearance = true;

        state.rawContactWeight = 1f - SmoothStep(0.008f, fullSwingClearance, state.animClearance);
        state.contactWeight = state.rawContactWeight * (state.hasProbedGround ? state.groundReachValidity : 1f);

        Vector3 animSoleXZ = new Vector3(state.animSolePos.x, 0f, state.animSolePos.z);
        bool hadPrevSole = state.hasPrevAnimSoleXZ && invDt > 0f;
        float instantAnimWorldSpeed = hadPrevSole
            ? Vector3.Distance(animSoleXZ, state.prevAnimSoleXZ) * invDt
            : 0f;
        state.prevAnimSoleXZ = animSoleXZ;
        state.hasPrevAnimSoleXZ = true;

        bool wasPlanted = state.isAnimPlanted;
        if (!state.isAnimPlanted)
        {
            if (state.animClearance <= stanceEnterClearance && liftSpeed <= 0.25f)
                state.isAnimPlanted = true;
        }
        else if (state.animClearance > stanceExitClearance)
        {
            state.isAnimPlanted = false;
        }

        if (state.isAnimPlanted)
        {
            if (!wasPlanted)
            {
                state.plantedFrameCount = 1;
                float estSlip = Mathf.Max(0f, rootPlanarSpeed - 0.85f * charScale);
                state.smoothedStanceSlipSpeed = hadPrevSole ? Mathf.Min(instantAnimWorldSpeed, estSlip) : estSlip;
            }
            else
            {
                state.plantedFrameCount++;
                if (state.plantedFrameCount == 2)
                    state.smoothedStanceSlipSpeed = instantAnimWorldSpeed;
                else if (dt > 0f)
                    state.smoothedStanceSlipSpeed = Mathf.Lerp(state.smoothedStanceSlipSpeed, instantAnimWorldSpeed, 1f - Mathf.Exp(-16f * dt));
            }
        }
        else
        {
            state.plantedFrameCount = 0;
            if (dt > 0f && state.animClearance <= stanceExitClearance)
                state.smoothedStanceSlipSpeed = Mathf.Lerp(state.smoothedStanceSlipSpeed, instantAnimWorldSpeed, 1f - Mathf.Exp(-10f * dt));
        }

        float slipAtten = 1f - SmoothStep(antiSlideSlipFadeStart * charScale, antiSlideSlipFadeEnd * charScale, state.smoothedStanceSlipSpeed);
        state.slipAttenuation = slipAtten;

        bool canPin = enableAntiSlidePinning
            && antiSlideWeight > 0.001f
            && slipAtten > 0.02f
            && (!state.hasProbedGround || (state.hasGroundHit && state.groundReachValidity > 0.25f));

        if (!canPin || !state.isAnimPlanted)
        {
            ResetLegTransientPinning(ref state, dt, animSoleXZ);
            return;
        }

        float targetPin = Mathf.Clamp01(antiSlideWeight * slipAtten);
        if (!state.hasPinXZ)
        {
            state.plantedWorldXZ = animSoleXZ + state.pinOffsetXZ;
            state.hasPinXZ = true;
            state.pinReleaseVelXZ = Vector3.zero;
            if (state.pinOffsetXZ.sqrMagnitude < 0.00025f * charScale * charScale)
            {
                state.pinBlend = targetPin;
                state.pinBlendVel = 0f;
            }
        }

        if (dt > 0f)
            state.pinBlend = Mathf.SmoothDamp(state.pinBlend, targetPin, ref state.pinBlendVel, 0.008f, Mathf.Infinity, dt);
        else
        {
            state.pinBlend = targetPin;
            state.pinBlendVel = 0f;
        }

        float baseMaxDev = maxPinDeviationFromAnim * Mathf.Lerp(1f, walkPinDeviationScale, _walkWeight);
        float maxDev = Mathf.Max(0.01f, baseMaxDev * charScale);
        float softDev = maxDev * 0.85f;
        Vector3 dev = state.plantedWorldXZ - animSoleXZ;
        dev.y = 0f;
        float devDist = dev.magnitude;
        if (devDist > softDev)
        {
            float excess = devDist - softDev;
            float range = Mathf.Max(0.004f, maxDev - softDev);
            float compressed = softDev + range * (1f - Mathf.Exp(-excess / range));
            state.plantedWorldXZ = animSoleXZ + dev * (compressed / devDist);
        }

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

    private void ResetLegTransientPinning(ref LegRuntimeState state)
    {
        state.hasPinXZ = false;
        state.pinBlend = 0f;
        state.pinBlendVel = 0f;
        state.pinOffsetXZ = Vector3.zero;
        state.pinReleaseVelXZ = Vector3.zero;
        if (state.initialized)
            state.currentSoleXZ = new Vector3(state.animSolePos.x, 0f, state.animSolePos.z);
    }

    private void ResetLegTransientPinning(ref LegRuntimeState state, float dt, Vector3 animSoleXZ)
    {
        state.hasPinXZ = false;
        if (dt > 0f)
        {
            float releaseSmoothTime = Mathf.Clamp(1f / Mathf.Max(4f, pinReleaseSmoothSpeed), 0.02f, 0.10f);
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
    }

    private void ProbeTerrainForLeg(float baseRootY, float charScale, float dt, ref LegRuntimeState state)
    {
        float rootY = baseRootY;
        float castTopY = rootY + probeRayStartHeight * charScale;
        float castDist = probeRayDistance * charScale;
        float radius = probeSphereRadius * charScale;

        Vector3 pawFwd = GetPlanarCharacterForward();
        Vector3 spanOffset = pawFwd * (pawProbeSpan * charScale);

        Vector3 midOrigin = new Vector3(state.currentSoleXZ.x, castTopY, state.currentSoleXZ.z);

        // Reuse recent ground probe in PlayMode when paw & character have not moved/rotated.
        if (Application.isPlaying && dt > 0f && state.hasCachedProbe && state.hasGroundHit
            && state.cachedProbeAge + dt < 0.25f
            && Mathf.Abs(rootY - state.cachedProbeRootY) < 0.002f
            && (midOrigin - state.cachedProbeMidOrigin).sqrMagnitude < 0.0001f
            && (spanOffset - state.cachedProbeSpanOffset).sqrMagnitude < 0.0001f)
        {
            state.cachedProbeAge += dt;
            state.hasProbedGround = true;
            state.hasGroundHit = true;
            state.groundReachValidity = state.cachedReachValidity;
            state.contactWeight = state.rawContactWeight * state.cachedReachValidity;
            state.rawGroundWorldY = state.cachedRawGroundWorldY;
            state.rawGroundDeltaY = state.cachedRawGroundWorldY - rootY;
            state.rawGroundNormal = state.cachedRawGroundNormal;
            SmoothGroundSample(true, baseRootY, midOrigin.x, midOrigin.z, charScale, dt, ref state);
            return;
        }

        Vector3 frontOrigin = midOrigin + spanOffset;
        Vector3 backOrigin = midOrigin - spanOffset;

        bool hitMid = CastGroundPoint(midOrigin, castDist, radius * 0.65f, out RaycastHit midHit);
        bool hitFront = CastGroundPoint(frontOrigin, castDist, radius, out RaycastHit frontHit);
        bool hitBack = CastGroundPoint(backOrigin, castDist, radius, out RaycastHit backHit);

        bool wasProbed = state.hasProbedGround;
        state.hasProbedGround = true;

        if (!hitMid && !hitFront && !hitBack)
        {
            state.hasCachedProbe = false;
            state.hasGroundHit = false;
            state.groundReachValidity = 0f;
            state.contactWeight = 0f;
            ResetLegTransientPinning(ref state);
            state.rawGroundWorldY = rootY;
            state.rawGroundDeltaY = 0f;
            state.rawGroundNormal = Vector3.up;
            SmoothGroundSample(wasProbed, baseRootY, midOrigin.x, midOrigin.z, charScale, dt, ref state);
            return;
        }

        Vector3 normalAccum = Vector3.zero;
        if (hitMid) normalAccum += midHit.normal;
        if (hitFront) normalAccum += frontHit.normal;
        if (hitBack) normalAccum += backHit.normal;

        Vector3 hitNormal = normalAccum.sqrMagnitude > 0.0001f ? normalAccum.normalized : Vector3.up;

        if (hitFront && hitBack)
        {
            Vector3 backToFront = frontHit.point - backHit.point;
            float horizSq = backToFront.x * backToFront.x + backToFront.z * backToFront.z;
            if (horizSq > 0.0001f && Mathf.Abs(backToFront.y) <= maxStepUp * charScale)
            {
                Vector3 sideAxis = Vector3.Cross(Vector3.up, backToFront).normalized;
                Vector3 spanNormal = Vector3.Cross(backToFront, sideAxis).normalized;
                if (spanNormal.y < 0f) spanNormal = -spanNormal;
                hitNormal = Vector3.Slerp(hitNormal, spanNormal, 0.35f).normalized;
            }
        }

        float angleFromUp = Vector3.Angle(Vector3.up, hitNormal);
        if (angleFromUp > maxFootSlopeAngle)
            hitNormal = Vector3.Slerp(Vector3.up, hitNormal, maxFootSlopeAngle / angleFromUp).normalized;

        float midY = hitMid
            ? midHit.point.y
            : (hitFront && hitBack ? 0.5f * (frontHit.point.y + backHit.point.y) : (hitFront ? frontHit.point.y : backHit.point.y));

        float maxDirectHitY = float.NegativeInfinity;
        if (hitMid) maxDirectHitY = Mathf.Max(maxDirectHitY, midHit.point.y);
        if (hitFront) maxDirectHitY = Mathf.Max(maxDirectHitY, frontHit.point.y);
        if (hitBack) maxDirectHitY = Mathf.Max(maxDirectHitY, backHit.point.y);

        float requiredMidY = midY;
        if (hitFront && hitNormal.y > 0.35f)
            requiredMidY = Mathf.Max(requiredMidY, ProjectHitToSampleMidY(in frontHit, in hitNormal, midOrigin.x, midOrigin.z));
        if (hitBack && hitNormal.y > 0.35f)
            requiredMidY = Mathf.Max(requiredMidY, ProjectHitToSampleMidY(in backHit, in hitNormal, midOrigin.x, midOrigin.z));
        requiredMidY = Mathf.Min(requiredMidY, maxDirectHitY + 0.02f * charScale);

        float deltaY = requiredMidY - rootY;
        float minAllowed = -maxStepDown * charScale;
        float maxAllowed = maxStepUp * charScale;

        float reachValidity = 1f;
        if (deltaY < minAllowed)
        {
            float excess = minAllowed - deltaY;
            reachValidity = Mathf.Clamp01(1f - excess / Mathf.Max(0.05f, 0.16f * charScale));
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
            ResetLegTransientPinning(ref state);

        state.rawGroundDeltaY = deltaY;
        state.rawGroundWorldY = rootY + deltaY;
        state.rawGroundNormal = hitNormal;

        state.hasCachedProbe = true;
        state.cachedProbeMidOrigin = midOrigin;
        state.cachedProbeSpanOffset = spanOffset;
        state.cachedProbeRootY = rootY;
        state.cachedProbeAge = 0f;
        state.cachedRawGroundWorldY = state.rawGroundWorldY;
        state.cachedRawGroundNormal = hitNormal;
        state.cachedReachValidity = reachValidity;

        SmoothGroundSample(wasProbed, baseRootY, midOrigin.x, midOrigin.z, charScale, dt, ref state);
    }

    private static float ProjectHitToSampleMidY(in RaycastHit hit, in Vector3 normal, float midX, float midZ)
    {
        float dx = hit.point.x - midX;
        float dz = hit.point.z - midZ;
        return hit.point.y + (normal.x * dx + normal.z * dz) / normal.y;
    }

    private void SmoothGroundSample(
        bool wasProbed,
        float baseRootY,
        float probeX,
        float probeZ,
        float charScale,
        float dt,
        ref LegRuntimeState state)
    {
        float rootY = baseRootY;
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

        Vector3 probeStep = probeXZ - state.prevProbeSoleXZ;
        if (probeStep.sqrMagnitude > 0.20f * charScale * charScale)
        {
            state.smoothedGroundWorldY = state.rawGroundWorldY;
            state.groundWorldVelY = 0f;
        }
        else if (state.smoothedGroundNormal.y > 0.35f)
        {
            float slopeAdvanceY = -(state.smoothedGroundNormal.x * probeStep.x + state.smoothedGroundNormal.z * probeStep.z) / state.smoothedGroundNormal.y;
            state.smoothedGroundWorldY += Mathf.Clamp(slopeAdvanceY, -0.20f * charScale, 0.20f * charScale);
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
        float closestDist = float.MaxValue;
        bool found = false;

        int rayHits = Physics.RaycastNonAlloc(origin, Vector3.down, _hitBuffer, maxDistance, groundMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < rayHits; i++)
        {
            RaycastHit hit = _hitBuffer[i];
            if (ShouldIgnoreCollider(hit.collider)) continue;
            if (hit.distance < closestDist)
            {
                closestDist = hit.distance;
                bestHit = hit;
                found = true;
            }
        }

        if (!found && sphereRadius > 0.001f)
        {
            int sphereHits = Physics.SphereCastNonAlloc(origin, sphereRadius, Vector3.down, _hitBuffer, maxDistance, groundMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < sphereHits; i++)
            {
                RaycastHit hit = _hitBuffer[i];
                if (ShouldIgnoreCollider(hit.collider)) continue;
                if (!found || (hit.point.y > bestHit.point.y && hit.distance <= closestDist + sphereRadius * 1.5f))
                {
                    closestDist = hit.distance;
                    bestHit = hit;
                    found = true;
                }
            }
        }

        return found;
    }

    private bool ShouldIgnoreCollider(Collider col)
    {
        if (col == null || col.isTrigger)
            return true;

        Transform colTr = col.transform;
        if (colTr.IsChildOf(transform))
            return true;

        if (_movement != null && colTr.IsChildOf(_movement.transform))
            return true;

        if (_controller != null && (col == _controller || colTr.IsChildOf(_controller.transform)))
            return true;

        return false;
    }

    private void UpdateRootSkinWidthGrounding(float baseRootY, float charScale, float dt)
    {
        bool canRootSettle = enableRootSkinWidthOffset
            && transform.parent != null
            && _controller != null
            && _controller.transform != transform;

        if (!canRootSettle)
        {
            _rootOffsetY = 0f;
            _rootOffsetVelY = 0f;
            ApplyRootOffsetY(0f);
            return;
        }

        float deltaSum = 0f;
        float weightSum = 0f;
        float highestGroundDelta = float.NegativeInfinity;

        for (int i = 0; i < LegCount; i++)
        {
            ref readonly LegRuntimeState state = ref _legStates[i];
            if (!state.hasGroundHit || state.groundReachValidity <= 0.05f)
                continue;

            float deltaFromBase = state.smoothedGroundWorldY - baseRootY;
            float w = state.groundReachValidity * Mathf.Lerp(0.35f, 1f, state.rawContactWeight);
            deltaSum += deltaFromBase * w;
            weightSum += w;
            highestGroundDelta = Mathf.Max(highestGroundDelta, deltaFromBase);
        }

        float targetRootOffset = 0f;
        if (weightSum > 0.001f)
        {
            float avgDelta = deltaSum / weightSum;
            float skin = Mathf.Max(0f, _controller.skinWidth) * charScale;
            float minDrop = -(skin + Mathf.Max(0f, maxSlopeRootSettle) * charScale);
            float compressionFloor = highestGroundDelta - Mathf.Max(0.02f, maxUphillCompressionForRootSettle) * charScale;
            targetRootOffset = Mathf.Clamp(avgDelta, Mathf.Max(minDrop, compressionFloor), 0.01f * charScale);
        }

        if (dt <= 0f)
        {
            _rootOffsetY = targetRootOffset;
            _rootOffsetVelY = 0f;
        }
        else
        {
            _rootOffsetY = Mathf.SmoothDamp(
                _rootOffsetY,
                targetRootOffset,
                ref _rootOffsetVelY,
                Mathf.Max(0.01f, rootOffsetSmoothTime),
                Mathf.Infinity,
                dt);
        }

        ApplyRootOffsetY(_rootOffsetY * _masterWeight);
    }

    private void ShiftAnimatedSnapshotsY(float deltaY)
    {
        Vector3 shift = Vector3.up * deltaY;
        for (int i = 0; i < LegCount; i++)
        {
            _legStates[i].animProxPos += shift;
            _legStates[i].animUpperPos += shift;
            _legStates[i].animMidPos += shift;
            _legStates[i].animPawPos += shift;
            _legStates[i].animSolePos += shift;
        }
    }

    private void TryExtendProximalDownward(
        in LegBones bones,
        in Vector3 targetPawPos,
        float maxLowerDist,
        float charScale,
        in LegRuntimeState state)
    {
        float rawLowerDist = Vector3.Distance(state.animUpperPos, targetPawPos);
        float recruitStart = maxLowerDist * 0.96f;
        if (rawLowerDist <= recruitStart)
            return;

        float recruitWeight = SmoothStep(recruitStart, maxLowerDist * 1.02f, rawLowerDist);
        if (recruitWeight <= 0.0001f)
            return;

        Vector3 proxPos = state.animProxPos;
        Vector3 proxToUpper = state.animUpperPos - proxPos;
        float proxLen = proxToUpper.magnitude;
        if (proxLen < 0.01f)
            return;

        float effLowerMax = Mathf.Max(0.02f, maxLowerDist * 0.99f);
        Vector3 toTarget = targetPawPos - proxPos;
        float rawProxDist = toTarget.magnitude;
        if (rawProxDist < 0.0001f)
            return;

        float maxTotal = (proxLen + effLowerMax) * 0.997f;
        float clampedProxDist = Mathf.Min(rawProxDist, maxTotal);
        Vector3 dir = toTarget / rawProxDist;

        Vector3 charFwd = GetPlanarCharacterForward();
        Vector3 charRight = Vector3.Cross(GetCharacterUp(), charFwd).normalized;
        Vector3 proxPole = (charFwd * bones.proximalPoleSign + charRight * (bones.sideSign * 0.06f)).normalized;
        Vector3 perp = proxPole - Vector3.Dot(proxPole, dir) * dir;
        if (perp.sqrMagnitude < 0.0001f)
            perp = Vector3.Cross(transform.right, dir).normalized;
        else
            perp.Normalize();

        float cosBeta = Mathf.Clamp(
            (proxLen * proxLen + clampedProxDist * clampedProxDist - effLowerMax * effLowerMax)
            / Mathf.Max(1e-5f, 2f * proxLen * clampedProxDist),
            -1f,
            1f);
        float sinBeta = Mathf.Sqrt(Mathf.Max(0f, 1f - cosBeta * cosBeta));

        Vector3 solvedUpperPos = proxPos + (proxLen * cosBeta) * dir + (proxLen * sinBeta) * perp;

        // Never pull thigh / front_thigh upward into torso; only extend downward when needed.
        if (solvedUpperPos.y > state.animUpperPos.y + 0.001f * charScale)
            return;

        Vector3 blendedUpperPos = Vector3.Lerp(state.animUpperPos, solvedUpperPos, recruitWeight);
        Vector3 targetDir = (blendedUpperPos - proxPos).normalized;
        Vector3 origDir = proxToUpper / proxLen;
        if (targetDir.sqrMagnitude > 0.0001f)
        {
            Quaternion delta = Quaternion.FromToRotation(origDir, targetDir);
            bones.proximal.rotation = delta * state.animProxRot;
        }
    }

    private void SolveLeg(in LegBones bones, float charScale, float dt, ref LegRuntimeState state)
    {
        float posWeight = Mathf.Clamp01(ikPositionWeight * _masterWeight * state.groundReachValidity);
        float rotWeight = Mathf.Clamp01(ikRotationWeight * _masterWeight * state.contactWeight);

        if (posWeight <= 0.0001f && rotWeight <= 0.0001f)
        {
            state.desiredPawTarget = state.animPawPos;
            state.solvedMidPos = state.animMidPos;
            return;
        }

        Vector3 charUp = GetCharacterUp();
        float animLiftY = Mathf.Max(0f, state.animClearance - footHeightOffset) * charScale;
        if (_walkWeight > 0.001f)
            animLiftY *= Mathf.Lerp(1f, walkSwingLiftScale, _walkWeight);

        float toeOffset = (bones.isFront ? frontToeToGroundOffset : hindToeToGroundOffset) * charScale;
        Vector3 terrainSoleTarget = new Vector3(
            state.currentSoleXZ.x,
            state.smoothedGroundWorldY + footHeightOffset * charScale + animLiftY,
            state.currentSoleXZ.z);
        Vector3 terrainPawTarget = terrainSoleTarget + charUp * toeOffset;

        Vector3 rawPawTarget = Vector3.Lerp(state.animPawPos, terrainPawTarget, posWeight);
        float l1 = state.upperLen;
        float l2 = state.midLen;
        float reachRatio = bones.isFront ? maxFrontReachRatio : maxHindReachRatio;
        float maxDist = (l1 + l2) * Mathf.Clamp(reachRatio, 0.90f, 0.999f);

        // Stage B (Downward-only proximal recruitment):
        // Leave thigh / front_thigh 100% untouched on flat, Walk, and uphill ground.
        // Only rotate thigh / front_thigh downward if ground drops beyond lower-limb reach.
        if (enableDownwardProximalReach
            && bones.proximal != null
            && rawPawTarget.y < state.animPawPos.y - 0.002f * charScale)
        {
            TryExtendProximalDownward(in bones, in rawPawTarget, maxDist, charScale, in state);
        }

        Vector3 upperPos = bones.upper.position;
        Vector3 toTarget = rawPawTarget - upperPos;

        float baseMinDist = Mathf.Max(0.015f * charScale, Mathf.Abs(l1 - l2) + 0.01f * charScale);
        float rawDist = toTarget.magnitude;
        Vector3 dirToTarget = rawDist > 0.0001f ? toTarget / rawDist : -Vector3.up;

        float effectiveMinDist = baseMinDist;
        if (_walkWeight > 0.001f)
        {
            float walkMinRatio = bones.isFront ? walkMinFrontReachRatio : walkMinHindReachRatio;
            float desiredWalkMinDist = Mathf.Lerp(baseMinDist, (l1 + l2) * walkMinRatio, _walkWeight);
            if (desiredWalkMinDist > baseMinDist && rawDist < desiredWalkMinDist && dirToTarget.y < -0.05f)
            {
                float minSafePawY = state.smoothedGroundWorldY + (footHeightOffset + 0.008f) * charScale + toeOffset;
                float maxSafeDownDist = (minSafePawY - upperPos.y) / dirToTarget.y;
                effectiveMinDist = Mathf.Clamp(Mathf.Min(desiredWalkMinDist, maxSafeDownDist), baseMinDist, maxDist);
            }
        }

        float clampedDist = Mathf.Clamp(rawDist, effectiveMinDist, maxDist);
        state.desiredPawTarget = upperPos + dirToTarget * clampedDist;

        // Law of Cosines for angle at upper joint of lower chain (shin / front_shin).
        float cosAlpha = Mathf.Clamp(
            (l1 * l1 + clampedDist * clampedDist - l2 * l2) / Mathf.Max(1e-5f, 2f * l1 * clampedDist),
            -1f,
            1f);
        float sinAlpha = Mathf.Sqrt(Mathf.Max(0f, 1f - cosAlpha * cosAlpha));

        Vector3 poleDir = ComputePoleDirection(in bones, upperPos, dirToTarget, dt, ref state);
        Vector3 polePerp = poleDir - Vector3.Dot(poleDir, dirToTarget) * dirToTarget;
        if (polePerp.sqrMagnitude < 0.0001f)
        {
            Vector3 fallback = Vector3.Cross(transform.right, dirToTarget) * bones.poleForwardSign;
            polePerp = fallback.sqrMagnitude > 0.0001f
                ? fallback.normalized
                : Vector3.Cross(Vector3.right, dirToTarget).normalized;
        }
        else
        {
            polePerp.Normalize();
        }

        Vector3 solvedMidPos = upperPos + (l1 * cosAlpha) * dirToTarget + (l1 * sinAlpha) * polePerp;
        state.solvedMidPos = solvedMidPos;

        // Rotate upper bone of lower chain (shin / front_shin) toward solved mid joint (foot / front_foot).
        Vector3 currentUpperDir = (bones.mid.position - upperPos).normalized;
        Vector3 solvedUpperDir = (solvedMidPos - upperPos).normalized;
        if (currentUpperDir.sqrMagnitude > 0.0001f && solvedUpperDir.sqrMagnitude > 0.0001f)
        {
            Quaternion upperDelta = Quaternion.FromToRotation(currentUpperDir, solvedUpperDir);
            bones.upper.rotation = upperDelta * bones.upper.rotation;
        }

        // Rotate mid bone (foot / front_foot) so paw (toe / front_toe) lands at desiredPawTarget.
        Vector3 currentLowerDir = (bones.paw.position - bones.mid.position).normalized;
        Vector3 solvedLowerDir = (state.desiredPawTarget - bones.mid.position).normalized;
        if (currentLowerDir.sqrMagnitude > 0.0001f && solvedLowerDir.sqrMagnitude > 0.0001f)
        {
            Quaternion lowerDelta = Quaternion.FromToRotation(currentLowerDir, solvedLowerDir);
            bones.mid.rotation = lowerDelta * bones.mid.rotation;
        }

        // Align paw (toe / front_toe) smoothly to terrain normal.
        Quaternion slopeDelta = Quaternion.FromToRotation(charUp, state.smoothedGroundNormal);
        state.desiredPawRot = Quaternion.Slerp(Quaternion.identity, slopeDelta, rotWeight) * state.animPawRot;
        if (rotWeight > 0.0001f)
            bones.paw.rotation = Quaternion.Slerp(bones.paw.rotation, state.desiredPawRot, rotWeight);
    }

    private Vector3 ComputePoleDirection(
        in LegBones bones,
        Vector3 upperPos,
        Vector3 upperToTargetDir,
        float dt,
        ref LegRuntimeState state)
    {
        Transform bodyRef = bones.isFront && chestBone != null ? chestBone : transform;
        Vector3 refForward = Vector3.ProjectOnPlane(bodyRef.forward, GetCharacterUp());
        if (refForward.sqrMagnitude < 0.0001f)
            refForward = GetPlanarCharacterForward();
        else
            refForward.Normalize();

        Vector3 charRight = Vector3.Cross(GetCharacterUp(), refForward).normalized;
        float turnout = bones.isFront ? frontWristOutwardBias : hindHockOutwardBias;
        Vector3 anatomicalPole = (refForward * bones.poleForwardSign + charRight * (bones.sideSign * turnout)).normalized;
        Vector3 targetWorldPole = anatomicalPole;

        Vector3 animSpan = state.animPawPos - state.animUpperPos;
        float spanLen = animSpan.magnitude;
        if (spanLen > 0.01f)
        {
            Vector3 spanDir = animSpan / spanLen;
            Vector3 midVec = state.animMidPos - state.animUpperPos;
            Vector3 animBendOffset = midVec - Vector3.Dot(midVec, spanDir) * spanDir;
            float bendMag = animBendOffset.magnitude;
            if (bendMag > minAnimBendForPlane)
            {
                Vector3 animPole = animBendOffset / bendMag;
                float alignWeight = SmoothStep(-0.15f, 0.25f, Vector3.Dot(animPole, anatomicalPole));
                float bendWeight = SmoothStep(minAnimBendForPlane, minAnimBendForPlane * 3.5f, bendMag);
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

    private Vector3 GetCharacterUp()
    {
        return transform.up.sqrMagnitude > 0.0001f ? transform.up.normalized : Vector3.up;
    }

    private Vector3 GetPlanarCharacterForward()
    {
        Vector3 up = GetCharacterUp();
        Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, up);
        if (fwd.sqrMagnitude < 0.0001f)
            fwd = transform.forward.sqrMagnitude > 0.0001f ? transform.forward.normalized : Vector3.forward;
        else
            fwd.Normalize();
        return fwd;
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
        if (!drawDebugGizmos || !_rigResolved) return;

        Color[] colors = { Color.cyan, Color.green, Color.magenta, Color.yellow };
        for (int i = 0; i < LegCount; i++)
        {
            ref readonly LegBones leg = ref _legs[i];
            ref readonly LegRuntimeState st = ref _legStates[i];
            if (!leg.IsValid) continue;

            Gizmos.color = colors[i];
            Gizmos.DrawLine(leg.upper.position, leg.mid.position);
            Gizmos.DrawLine(leg.mid.position, leg.paw.position);
            Gizmos.DrawWireSphere(st.desiredPawTarget, 0.02f);

            if (st.hasGroundHit)
            {
                Gizmos.color = Color.white;
                Vector3 groundPt = new Vector3(st.currentSoleXZ.x, st.smoothedGroundWorldY, st.currentSoleXZ.z);
                Gizmos.DrawRay(groundPt, st.smoothedGroundNormal * 0.18f);
            }
        }
    }
}
