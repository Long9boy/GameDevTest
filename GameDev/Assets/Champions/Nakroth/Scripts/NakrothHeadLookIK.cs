using Game.Entity.Player;
using UnityEngine;

namespace Nakroth15010
{
    /// <summary>
    /// Camera-driven Head & Neck Look IK for Nakroth (15010_HanXin), matching HsinHeadLookIK behavior:
    /// - Active during Idle, Walk, Run, and Swim; smoothly disabled during Combat actions, Jump, Moto Sprint, Stun, and Death.
    /// - Front 180° hemisphere: looks directly toward the camera; Rear 180° hemisphere: looks along the camera's forward vector.
    /// - Splits rotation across Bip001 Neck (35%) and Bip001 Head (65%) with +/-70° yaw, +20°/-10° pitch limits.
    /// - Runs at executionOrder = 2 (after NakrothFootIK = 1, BEFORE AoVShowBattleModelDriver = 5) so the High-Detail Show head,
    ///   facial rig, and MagicaCloth2 hair chains all inherit the exact head look rotation in the same frame!
    /// </summary>
    [DefaultExecutionOrder(2)]
    [DisallowMultipleComponent]
    public class NakrothHeadLookIK : MonoBehaviour
    {
        [Header("Camera & Enable")]
        public Transform cameraTransform;
        public bool lookEnabled = true;
        public bool onlyAutoResolveCameraForLocalPlayer = true;

        [HideInInspector]
        public bool suspend;

        [Range(0f, 1f)]
        public float lookWeight = 1f;

        [Header("Rig References (Auto-Resolved if Unassigned)")]
        public Transform chestBone;     // Bip001 Spine2
        public Transform neckBone;      // Bip001 Neck
        public Transform headBone;      // Bip001 Head
        public float fallbackEyeHeightOffset = 0.09f;

        [Header("Angle Limits (Combined Neck + Head)")]
        [Range(0f, 120f)] public float maxYawAngle = 70f;
        [Range(0f, 60f)] public float maxPitchUpAngle = 20f;
        [Range(0f, 60f)] public float maxPitchDownAngle = 10f;

        [Header("Neck / Head Rotation Split")]
        [Range(0.05f, 0.49f)] public float neckRotationShare = 0.35f;

        [Header("Smoothing & Hemisphere Transitions")]
        [Min(0f)] public float yawSmoothTime = 0.16f;
        [Min(0f)] public float pitchSmoothTime = 0.14f;
        [Min(30f)] public float maxAngularSpeed = 240f;
        [Min(0.05f)] public float hemisphereTransitionSmoothTime = 0.45f;
        [Min(15f)] public float hemisphereTransitionMaxSpeed = 105f;
        [Range(0f, 10f)] public float hemisphereHysteresisAngle = 2.0f;
        [Min(0.05f)] public float weightBlendInSmoothTime = 0.42f;
        [Min(0.2f)] public float weightBlendInMaxSpeed = 1.35f;
        [Min(0.05f)] public float moveWeightRelaxSmoothTime = 0.30f;
        [Min(0.5f)] public float weightBlendOutSpeed = 14f;

        [Header("State Strength Scaling (Matches Hsin)")]
        [Range(0f, 1f)] public float idleLookWeight = 1.0f;
        [Range(0f, 1f)] public float walkLookWeight = 0.55f;
        [Range(0f, 1f)] public float runLookWeight = 0.35f;

        private NakrothBattleController _battleController;
        private PlayerEntity _entity;
        private Camera _cachedMainCamera;

        private Vector3 _headLocalForward = Vector3.forward;
        private bool _rigResolved;
        private bool _headAxisCalibrated;

        private float _masterWeight;
        private float _weightVelocity;
        private float _currentYaw;
        private float _currentPitch;
        private float _yawVelocity;
        private float _pitchVelocity;
        private bool _hasHemisphereState;
        private bool _isCameraInFrontHemisphere;
        private float _hemisphereTransitionBlend;
        private bool _hasInitializedAngles;

        public bool IsRigResolved => _rigResolved;
        public float MasterWeight => _masterWeight;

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

        public void Initialize()
        {
            if (_battleController == null) _battleController = GetComponent<NakrothBattleController>();
            if (_entity == null) _entity = GetComponent<PlayerEntity>();
            if (!_rigResolved || neckBone == null || headBone == null)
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
                    case "Bip001 Spine2": if (chestBone == null) chestBone = t; break;
                    case "Bip001 Neck": if (neckBone == null) neckBone = t; break;
                    case "Bip001 Head": if (headBone == null) headBone = t; break;
                }
            }

            _rigResolved = neckBone != null && headBone != null;
            if (_rigResolved)
            {
                _headLocalForward = headBone.InverseTransformDirection(transform.forward).normalized;
                if (_headLocalForward.sqrMagnitude < 0.001f)
                    _headLocalForward = Vector3.forward;
                _headAxisCalibrated = true;
            }
        }

        private void LateUpdate()
        {
            if (!_rigResolved)
                Initialize();
            if (!_rigResolved)
                return;

            float dt = Application.isPlaying ? Time.deltaTime : 0f;
            Transform activeCam = ResolveCameraTransform();
            float targetStateWeight = EvaluateTargetStateWeight(activeCam);
            UpdateMasterWeight(targetStateWeight, dt);

            if (_masterWeight <= 0.0005f || activeCam == null)
            {
                _hasInitializedAngles = false;
                return;
            }

            if (!_headAxisCalibrated)
            {
                _headLocalForward = headBone.InverseTransformDirection(transform.forward).normalized;
                _headAxisCalibrated = true;
            }

            // Reference frame anchored to character upright orientation
            Vector3 refUp = Vector3.up;
            Vector3 refFwd = transform.forward;
            refFwd.y = 0f;
            if (refFwd.sqrMagnitude < 0.0001f) refFwd = Vector3.forward;
            refFwd.Normalize();
            Vector3 refRight = Vector3.Cross(refUp, refFwd).normalized;

            Vector3 headOrigin = headBone.position + Vector3.up * (fallbackEyeHeightOffset * Mathf.Max(0.25f, transform.lossyScale.y));

            // Determine camera front vs rear hemisphere (exact match with HsinHeadLookIK)
            Vector3 toCam = activeCam.position - headOrigin;
            Vector3 toCamFlat = new Vector3(toCam.x, 0f, toCam.z);
            float frontDot = toCamFlat.sqrMagnitude > 0.0001f ? Vector3.Dot(refFwd, toCamFlat.normalized) : -1f;
            float hystSin = Mathf.Sin(hemisphereHysteresisAngle * Mathf.Deg2Rad);

            bool frontNow;
            if (!_hasHemisphereState)
            {
                frontNow = frontDot >= 0f;
                _isCameraInFrontHemisphere = frontNow;
                _hasHemisphereState = true;
            }
            else
            {
                frontNow = _isCameraInFrontHemisphere ? (frontDot >= -hystSin) : (frontDot > hystSin);
                if (frontNow != _isCameraInFrontHemisphere)
                {
                    _isCameraInFrontHemisphere = frontNow;
                    _hemisphereTransitionBlend = 1f;
                }
            }

            Vector3 desiredWorldDir = _isCameraInFrontHemisphere
                ? (toCam.sqrMagnitude > 0.0001f ? toCam.normalized : refFwd)
                : activeCam.forward.normalized;

            // Project desired direction into character yaw/pitch
            float dFwd = Vector3.Dot(desiredWorldDir, refFwd);
            float dRight = Vector3.Dot(desiredWorldDir, refRight);
            float dUp = Vector3.Dot(desiredWorldDir, refUp);
            float horizMag = Mathf.Sqrt(dFwd * dFwd + dRight * dRight);

            float targetYaw = Mathf.Atan2(dRight, dFwd) * Mathf.Rad2Deg;
            float targetPitch = Mathf.Atan2(dUp, Mathf.Max(0.0001f, horizMag)) * Mathf.Rad2Deg;

            // Clamp to anatomical limits
            targetYaw = Mathf.Clamp(targetYaw, -maxYawAngle, maxYawAngle);
            targetPitch = Mathf.Clamp(targetPitch, -maxPitchDownAngle, maxPitchUpAngle);

            if (dt <= 0f)
            {
                _currentYaw = targetYaw;
                _currentPitch = targetPitch;
                _hasInitializedAngles = true;
            }
            else
            {
                if (!_hasInitializedAngles)
                {
                    _currentYaw = 0f;
                    _currentPitch = 0f;
                    _yawVelocity = 0f;
                    _pitchVelocity = 0f;
                    _hemisphereTransitionBlend = 1f;
                    _hasInitializedAngles = true;
                }

                float tBlend = _hemisphereTransitionBlend * _hemisphereTransitionBlend * (3f - 2f * _hemisphereTransitionBlend);
                float activeYawSmooth = Mathf.Lerp(yawSmoothTime, Mathf.Max(yawSmoothTime, hemisphereTransitionSmoothTime), tBlend);
                float activePitchSmooth = Mathf.Lerp(pitchSmoothTime, Mathf.Max(pitchSmoothTime, hemisphereTransitionSmoothTime * 0.7f), tBlend);
                float activeMaxSpd = Mathf.Lerp(maxAngularSpeed, Mathf.Min(maxAngularSpeed, hemisphereTransitionMaxSpeed), tBlend);

                _currentYaw = activeYawSmooth > 0.0001f
                    ? Mathf.SmoothDamp(_currentYaw, targetYaw, ref _yawVelocity, activeYawSmooth, activeMaxSpd, dt)
                    : Mathf.MoveTowards(_currentYaw, targetYaw, activeMaxSpd * dt);
                _currentPitch = activePitchSmooth > 0.0001f
                    ? Mathf.SmoothDamp(_currentPitch, targetPitch, ref _pitchVelocity, activePitchSmooth, activeMaxSpd, dt)
                    : Mathf.MoveTowards(_currentPitch, targetPitch, activeMaxSpd * dt);

                if (_hemisphereTransitionBlend > 0f
                    && Mathf.Abs(targetYaw - _currentYaw) < 8f
                    && Mathf.Abs(targetPitch - _currentPitch) < 5f)
                {
                    _hemisphereTransitionBlend = Mathf.MoveTowards(_hemisphereTransitionBlend, 0f, dt / 0.35f);
                }
            }

            _currentYaw = Mathf.Clamp(_currentYaw, -maxYawAngle, maxYawAngle);
            _currentPitch = Mathf.Clamp(_currentPitch, -maxPitchDownAngle, maxPitchUpAngle);

            float effW = Mathf.Clamp01(_masterWeight) * Mathf.Clamp01(lookWeight);
            float totalYaw = _currentYaw * effW;
            float totalPitch = _currentPitch * effW;

            float neckShare = Mathf.Clamp(neckRotationShare, 0.05f, 0.49f);
            float neckYaw = totalYaw * neckShare;
            float neckPitch = totalPitch * neckShare;

            Quaternion neckWorldDelta = Quaternion.AngleAxis(neckYaw, refUp) * Quaternion.AngleAxis(-neckPitch, refRight);
            Quaternion headWorldDelta = Quaternion.AngleAxis(totalYaw, refUp) * Quaternion.AngleAxis(-totalPitch, refRight);

            // Snapshot both animated world rotations before applying so head never double-rotates
            Quaternion animNeckRot = neckBone.rotation;
            Quaternion animHeadRot = headBone.rotation;

            neckBone.rotation = neckWorldDelta * animNeckRot;
            headBone.rotation = headWorldDelta * animHeadRot;
        }

        private Transform ResolveCameraTransform()
        {
            if (cameraTransform != null)
                return cameraTransform;

            if (onlyAutoResolveCameraForLocalPlayer && _entity != null && !_entity.IsLocalPlayer)
                return null;

            if (_battleController != null && _battleController.GameplayCamera != null)
                return _battleController.GameplayCamera.transform;

            if (_cachedMainCamera == null || !_cachedMainCamera.isActiveAndEnabled)
                _cachedMainCamera = Camera.main;
            return _cachedMainCamera != null ? _cachedMainCamera.transform : null;
        }

        private float EvaluateTargetStateWeight(Transform activeCam)
        {
            if (!lookEnabled || suspend || activeCam == null)
                return 0f;

            if (_entity != null && (!_entity.IsAlive || _entity.IsStunned || _entity.IsSpawnHidden))
                return 0f;

            if (_battleController != null)
            {
                if (_battleController.IsPerformingCombatAction || _battleController.IsJumping || _battleController.IsOnSprintMoto)
                    return 0f;

                if (_battleController.IsSwimming)
                    return _battleController.PlanarSpeed > 0.2f ? walkLookWeight : idleLookWeight;

                if (_battleController.IsIdleGrounded)
                    return idleLookWeight;

                if (_battleController.IsWalkingGait)
                    return walkLookWeight;

                return runLookWeight;
            }

            return idleLookWeight;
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

            if (targetWeight <= 0.0001f)
            {
                _weightVelocity = 0f;
                _masterWeight = Mathf.MoveTowards(_masterWeight, 0f, weightBlendOutSpeed * dt);
            }
            else if (targetWeight > _masterWeight)
            {
                _masterWeight = Mathf.SmoothDamp(_masterWeight, targetWeight, ref _weightVelocity, weightBlendInSmoothTime, weightBlendInMaxSpeed, dt);
            }
            else
            {
                _masterWeight = Mathf.SmoothDamp(_masterWeight, targetWeight, ref _weightVelocity, moveWeightRelaxSmoothTime, weightBlendOutSpeed, dt);
            }
        }
    }
}
