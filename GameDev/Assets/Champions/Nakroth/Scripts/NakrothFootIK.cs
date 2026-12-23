using Game.Entity.Player;
using UnityEngine;

namespace Nakroth15010
{
    /// <summary>
    /// Terrain-adaptive two-bone Foot IK & Pelvis Grounding for Nakroth (15010_HanXin).
    /// Runs at executionOrder = 1 (after Animator = 0, BEFORE AoVShowBattleModelDriver = 5),
    /// so Pelvis height adaptation and L/R Thigh-Calf-Foot IK automatically propagate to the
    /// High-Detail Show visual model and MagicaCloth2 colliders in the same frame.
    /// </summary>
    [DefaultExecutionOrder(1)]
    [DisallowMultipleComponent]
    public class NakrothFootIK : MonoBehaviour
    {
        [Header("Rig References (Auto-Resolved if Unassigned)")]
        public Transform bipRoot;       // Bip001 (vertical pelvis drop)
        public Transform leftThigh;     // Bip001 L Thigh
        public Transform leftCalf;      // Bip001 L Calf
        public Transform leftFoot;      // Bip001 L Foot
        public Transform leftToe;       // Bip001 L Toe0
        public Transform rightThigh;    // Bip001 R Thigh
        public Transform rightCalf;     // Bip001 R Calf
        public Transform rightFoot;     // Bip001 R Foot
        public Transform rightToe;      // Bip001 R Toe0

        [HideInInspector]
        public bool suspend;

        [Header("IK Enable & Blending")]
        public bool ikEnabled = true;
        [Range(0f, 1f)] public float footPositionWeight = 1f;
        [Range(0f, 1f)] public float footRotationWeight = 0.9f;
        public float weightBlendInSpeed = 10f;
        public float weightBlendOutSpeed = 16f;

        [Header("Terrain Probing")]
        public LayerMask groundMask = ~0;
        public float probeRayStartHeight = 0.65f;
        public float probeRayDistance = 1.45f;
        public float probeSphereRadius = 0.045f;
        public float maxStepDown = 0.45f;
        public float maxStepUp = 0.42f;
        [Range(0f, 55f)] public float maxFootSlopeAngle = 38f;
        public float groundHeightSmoothTime = 0.045f;
        public float footNormalSmoothSpeed = 16f;

        [Header("Pelvis & Foot Clearance")]
        [Range(0f, 1f)] public float pelvisAdjustWeight = 1f;
        public float maxPelvisDrop = 0.40f;
        public float pelvisDropSmoothTime = 0.055f;
        public float pelvisRiseSmoothTime = 0.11f;
        [Tooltip("Height of ankle bone above sole when standing flat on ground (auto-calibrated if <= 0).")]
        public float soleAnkleHeight = 0.10f;
        [Tooltip("Animated sole clearance above root at which Foot IK smoothly releases for swing phase.")]
        public float swingReleaseHeight = 0.12f;

        private const int DefaultExcludedLayerMask = (1 << 2) | (1 << 4) | (1 << 5) | (1 << 8) | (1 << 9) | (1 << 10);

        private struct FootState
        {
            public bool hasGround;
            public float smoothedGroundY;
            public float groundVelY;
            public Vector3 smoothedNormal;
            public float contactWeight;
            public float requiredPelvisDrop;
            public Vector3 targetAnklePos;
        }

        private NakrothBattleController _battleController;
        private PlayerEntity _entity;
        private CharacterController _controller;

        private FootState _left;
        private FootState _right;
        private float _masterWeight;
        private float _pelvisOffsetY;
        private float _pelvisVelY;
        private bool _rigResolved;
        private bool _calibratedSoleHeight;

        private readonly RaycastHit[] _hitBuffer = new RaycastHit[16];

        public bool IsRigResolved => _rigResolved;
        public float MasterWeight => _masterWeight;
        public float PelvisOffsetY => _pelvisOffsetY;

        private void Reset()
        {
            groundMask = ~DefaultExcludedLayerMask;
            ResolveRig();
        }

        private void Awake()
        {
            Initialize();
        }

        public void Initialize()
        {
            if (_battleController == null) _battleController = GetComponent<NakrothBattleController>();
            if (_entity == null) _entity = GetComponent<PlayerEntity>();
            if (_controller == null) _controller = GetComponent<CharacterController>();

            if (groundMask.value == ~0)
                groundMask = ~DefaultExcludedLayerMask;

            ResolveRig();
        }

        public void ResolveRig()
        {
            Transform[] all = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                switch (t.name)
                {
                    case "Bip001": if (bipRoot == null) bipRoot = t; break;
                    case "Bip001 L Thigh": if (leftThigh == null) leftThigh = t; break;
                    case "Bip001 L Calf": if (leftCalf == null) leftCalf = t; break;
                    case "Bip001 L Foot": if (leftFoot == null) leftFoot = t; break;
                    case "Bip001 L Toe0": if (leftToe == null) leftToe = t; break;
                    case "Bip001 R Thigh": if (rightThigh == null) rightThigh = t; break;
                    case "Bip001 R Calf": if (rightCalf == null) rightCalf = t; break;
                    case "Bip001 R Foot": if (rightFoot == null) rightFoot = t; break;
                    case "Bip001 R Toe0": if (rightToe == null) rightToe = t; break;
                }
            }

            _rigResolved = bipRoot != null && leftThigh != null && leftCalf != null && leftFoot != null
                && rightThigh != null && rightCalf != null && rightFoot != null;

            _left.smoothedNormal = Vector3.up;
            _right.smoothedNormal = Vector3.up;
        }

        private void LateUpdate()
        {
            if (!_rigResolved)
                Initialize();
            if (!_rigResolved)
                return;

            float dt = Application.isPlaying ? Time.deltaTime : 0f;
            bool shouldBeActive = EvaluateShouldBeActive();

            float targetWeight = shouldBeActive ? 1f : 0f;
            if (dt > 0f)
            {
                float speed = targetWeight > _masterWeight ? weightBlendInSpeed : weightBlendOutSpeed;
                _masterWeight = Mathf.MoveTowards(_masterWeight, targetWeight, speed * dt);
            }
            else
            {
                _masterWeight = targetWeight;
            }

            if (_masterWeight <= 0.001f)
            {
                _pelvisOffsetY = Mathf.MoveTowards(_pelvisOffsetY, 0f, 3f * dt);
                _pelvisVelY = 0f;
                return;
            }

            float scale = Mathf.Max(0.25f, transform.lossyScale.y);
            float rootY = transform.position.y;

            // Auto-calibrate standing ankle height above sole once on first grounded idle frame
            if (!_calibratedSoleHeight && (_battleController == null || _battleController.IsIdleGrounded))
            {
                float minFootY = Mathf.Min(leftFoot.position.y, rightFoot.position.y);
                float measured = minFootY - rootY;
                if (measured > 0.03f && measured < 0.25f)
                    soleAnkleHeight = measured / scale;
                _calibratedSoleHeight = true;
            }

            float ankleSoleOffset = Mathf.Max(0.04f, soleAnkleHeight) * scale;

            // 1. Probe terrain under both feet BEFORE modifying pelvis
            ProbeFoot(leftFoot, leftToe, rootY, scale, ankleSoleOffset, dt, ref _left);
            ProbeFoot(rightFoot, rightToe, rootY, scale, ankleSoleOffset, dt, ref _right);

            // 2. Smooth pelvis drop so lower foot reaches down slopes cleanly without overstretching
            float desiredPelvisDrop = 0f;
            if (pelvisAdjustWeight > 0.001f)
            {
                float maxReq = Mathf.Max(_left.requiredPelvisDrop, _right.requiredPelvisDrop);
                desiredPelvisDrop = Mathf.Clamp(maxReq, 0f, maxPelvisDrop * scale) * pelvisAdjustWeight * _masterWeight;
            }

            float targetOffsetY = -desiredPelvisDrop;
            if (dt > 0f)
            {
                float smooth = targetOffsetY < _pelvisOffsetY ? pelvisDropSmoothTime : pelvisRiseSmoothTime;
                _pelvisOffsetY = Mathf.SmoothDamp(_pelvisOffsetY, targetOffsetY, ref _pelvisVelY, Mathf.Max(0.01f, smooth), Mathf.Infinity, dt);
            }
            else
            {
                _pelvisOffsetY = targetOffsetY;
            }

            if (Mathf.Abs(_pelvisOffsetY) > 0.0002f)
            {
                Vector3 bipPos = bipRoot.position;
                bipPos.y += _pelvisOffsetY;
                bipRoot.position = bipPos;
            }

            // 3. Solve world-space 2-bone IK + foot slope alignment for both legs
            SolveLeg(leftThigh, leftCalf, leftFoot, -1f, ref _left);
            SolveLeg(rightThigh, rightCalf, rightFoot, +1f, ref _right);
        }

        private bool EvaluateShouldBeActive()
        {
            if (!ikEnabled || suspend)
                return false;

            if (_entity != null && (!_entity.IsAlive || _entity.IsStunned || _entity.IsSpawnHidden || _entity.IsSpawnControlLocked))
                return false;

            if (_battleController != null)
            {
                if (_battleController.IsSwimming || _battleController.IsJumping || _battleController.IsOnSprintMoto || _battleController.IsPerformingCombatAction)
                    return false;
            }

            if (_controller != null && _controller.enabled && !_controller.isGrounded)
                return false;

            return true;
        }

        private void ProbeFoot(
            Transform foot,
            Transform toe,
            float rootY,
            float scale,
            float ankleSoleOffset,
            float dt,
            ref FootState state)
        {
            Vector3 anklePos = foot.position;
            Vector3 toePos = toe != null ? toe.position : (anklePos + transform.forward * (0.14f * scale));
            Vector3 probeXZ = Vector3.Lerp(anklePos, toePos, 0.35f);

            // Animated clearance above character root determines stance vs mid-swing foot weight
            float animSoleClearance = Mathf.Max(0f, (anklePos.y - ankleSoleOffset) - rootY);
            float swingRel = Mathf.Max(0.03f, swingReleaseHeight * scale);
            float stanceW = 1f - Mathf.Clamp01(animSoleClearance / swingRel);
            state.contactWeight = stanceW;

            bool hitMain = TryRaycastGround(probeXZ, rootY, scale, out Vector3 hitPointMain, out Vector3 hitNormalMain);
            Vector3 hitPointToe = Vector3.zero;
            Vector3 hitNormalToe = Vector3.up;
            bool hitToe = toe != null && TryRaycastGround(toePos, rootY, scale, out hitPointToe, out hitNormalToe);

            if (!hitMain && !hitToe)
            {
                state.hasGround = false;
                state.requiredPelvisDrop = 0f;
                return;
            }

            float rawGroundY;
            Vector3 rawNormal;
            if (hitMain && hitToe)
            {
                // Keep sole above the higher of heel/toe points so toes never clip into uphill slopes
                rawGroundY = Mathf.Max(hitPointMain.y, hitPointToe.y - 0.02f * scale);
                rawNormal = (hitNormalMain + hitNormalToe).normalized;
            }
            else if (hitMain)
            {
                rawGroundY = hitPointMain.y;
                rawNormal = hitNormalMain;
            }
            else
            {
                rawGroundY = hitPointToe.y;
                rawNormal = hitNormalToe;
            }

            // Clamp step up/down range relative to character root
            float minAllowedY = rootY - maxStepDown * scale;
            float maxAllowedY = rootY + maxStepUp * scale;
            rawGroundY = Mathf.Clamp(rawGroundY, minAllowedY, maxAllowedY);

            // Clamp ground normal tilt angle
            float slopeAngle = Vector3.Angle(Vector3.up, rawNormal);
            if (slopeAngle > maxFootSlopeAngle && slopeAngle > 0.01f)
            {
                rawNormal = Vector3.Slerp(Vector3.up, rawNormal, maxFootSlopeAngle / slopeAngle).normalized;
            }

            if (!state.hasGround || dt <= 0f)
            {
                state.smoothedGroundY = rawGroundY;
                state.groundVelY = 0f;
                state.smoothedNormal = rawNormal;
                state.hasGround = true;
            }
            else
            {
                state.smoothedGroundY = Mathf.SmoothDamp(
                    state.smoothedGroundY,
                    rawGroundY,
                    ref state.groundVelY,
                    Mathf.Max(0.008f, groundHeightSmoothTime),
                    Mathf.Infinity,
                    dt);
                state.smoothedNormal = Vector3.Slerp(
                    state.smoothedNormal,
                    rawNormal,
                    1f - Mathf.Exp(-footNormalSmoothSpeed * dt)).normalized;
            }

            float targetAnkleY = state.smoothedGroundY + ankleSoleOffset + animSoleClearance;
            state.targetAnklePos = new Vector3(anklePos.x, targetAnkleY, anklePos.z);

            // If ground is below root on a slope, pelvis must drop so this leg can comfortably reach it
            float dropNeeded = Mathf.Max(0f, (rootY - state.smoothedGroundY) * stanceW);
            state.requiredPelvisDrop = dropNeeded;
        }

        private bool TryRaycastGround(Vector3 xzPos, float rootY, float scale, out Vector3 hitPoint, out Vector3 hitNormal)
        {
            Vector3 origin = new Vector3(xzPos.x, rootY + probeRayStartHeight * scale, xzPos.z);
            float dist = probeRayDistance * scale;
            float radius = Mathf.Max(0.01f, probeSphereRadius * scale);

            int count = Physics.SphereCastNonAlloc(
                origin,
                radius,
                Vector3.down,
                _hitBuffer,
                dist,
                groundMask,
                QueryTriggerInteraction.Ignore);

            float bestY = float.MinValue;
            int bestIdx = -1;
            float maxReasonableY = rootY + maxStepUp * scale + 0.15f;

            for (int i = 0; i < count; i++)
            {
                Collider col = _hitBuffer[i].collider;
                if (col == null) continue;
                if (col.transform.IsChildOf(transform)) continue;
                if (col is CharacterController) continue;
                if (col.GetComponentInParent<PlayerEntity>() != null) continue;

                float py = _hitBuffer[i].point.y;
                if (py > maxReasonableY) continue;
                if (_hitBuffer[i].normal.y < 0.35f) continue;

                if (py > bestY)
                {
                    bestY = py;
                    bestIdx = i;
                }
            }

            if (bestIdx >= 0)
            {
                hitPoint = _hitBuffer[bestIdx].point;
                hitNormal = _hitBuffer[bestIdx].normal;
                return true;
            }

            hitPoint = Vector3.zero;
            hitNormal = Vector3.up;
            return false;
        }

        private void SolveLeg(Transform thigh, Transform calf, Transform foot, float sideSign, ref FootState state)
        {
            if (!state.hasGround)
                return;

            float posW = Mathf.Clamp01(_masterWeight * footPositionWeight * state.contactWeight);
            float rotW = Mathf.Clamp01(_masterWeight * footRotationWeight * state.contactWeight);
            if (posW <= 0.001f && rotW <= 0.001f)
                return;

            Vector3 hipPos = thigh.position;
            Vector3 kneePos = calf.position;
            Vector3 anklePos = foot.position;
            Quaternion animFootRot = foot.rotation;

            float len1 = Vector3.Distance(hipPos, kneePos);
            float len2 = Vector3.Distance(kneePos, anklePos);
            if (len1 < 0.05f || len2 < 0.05f)
                return;

            Vector3 targetAnkle = Vector3.Lerp(anklePos, state.targetAnklePos, posW);

            // Analytic 2-bone IK in world space (bone-axis agnostic for 3ds Max Biped!)
            Vector3 toTarget = targetAnkle - hipPos;
            float rawDist = toTarget.magnitude;
            float minReach = Mathf.Abs(len1 - len2) + 0.02f;
            float maxReach = (len1 + len2) * 0.998f;
            float dist = Mathf.Clamp(rawDist, minReach, maxReach);
            if (rawDist < 0.0001f)
                return;

            Vector3 dirHT = toTarget / rawDist;
            Vector3 clampedTarget = hipPos + dirHT * dist;

            // Anatomical forward knee pole blended smoothly with animated bend plane
            Vector3 charFwdPole = (transform.forward + transform.right * (sideSign * 0.12f)).normalized;
            Vector3 animKneeOffset = (kneePos - hipPos) - dirHT * Vector3.Dot(kneePos - hipPos, dirHT);
            Vector3 fallbackPole = charFwdPole - dirHT * Vector3.Dot(charFwdPole, dirHT);
            if (fallbackPole.sqrMagnitude < 0.0001f)
                fallbackPole = Vector3.Cross(dirHT, transform.right * sideSign);
            fallbackPole.Normalize();

            Vector3 poleDir;
            if (animKneeOffset.sqrMagnitude > 0.0004f && Vector3.Dot(animKneeOffset, fallbackPole) > 0f)
                poleDir = Vector3.Slerp(fallbackPole, animKneeOffset.normalized, 0.7f).normalized;
            else
                poleDir = fallbackPole;

            float cosAlpha = Mathf.Clamp((len1 * len1 + dist * dist - len2 * len2) / (2f * len1 * dist), -1f, 1f);
            float sinAlpha = Mathf.Sqrt(Mathf.Max(0f, 1f - cosAlpha * cosAlpha));
            Vector3 desiredKnee = hipPos + dirHT * (len1 * cosAlpha) + poleDir * (len1 * sinAlpha);

            // Rotate thigh so hip->knee aligns with hip->desiredKnee
            Vector3 curUpper = (kneePos - hipPos).normalized;
            Vector3 dstUpper = (desiredKnee - hipPos).normalized;
            Quaternion thighDelta = Quaternion.FromToRotation(curUpper, dstUpper);
            thigh.rotation = thighDelta * thigh.rotation;

            // Rotate calf so knee->ankle aligns with knee->clampedTarget
            Vector3 newKnee = calf.position;
            Vector3 newAnkle = foot.position;
            Vector3 curLower = (newAnkle - newKnee).normalized;
            Vector3 dstLower = (clampedTarget - newKnee).normalized;
            Quaternion calfDelta = Quaternion.FromToRotation(curLower, dstLower);
            calf.rotation = calfDelta * calf.rotation;

            // Align foot to terrain slope normal cleanly without accumulating twist
            if (rotW > 0.001f)
            {
                Quaternion slopeDelta = Quaternion.FromToRotation(Vector3.up, state.smoothedNormal);
                Quaternion targetFootRot = slopeDelta * animFootRot;
                foot.rotation = Quaternion.Slerp(animFootRot, targetFootRot, rotW);
            }
            else
            {
                foot.rotation = animFootRot;
            }
        }
    }
}
