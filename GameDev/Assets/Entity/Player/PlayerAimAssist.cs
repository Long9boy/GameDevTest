using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Game.Entity.Player
{
    public enum AimAssistPendingActionType
    {
        None = 0,
        BasicAttack = 1,
        TargetedAbility = 2
    }

    public enum AimAssistActionResult
    {
        Blocked = 0,
        ReadyToExecute = 1,
        Approaching = 2
    }

    /// <summary>
    /// Hệ thống Aim Assist cho PlayerEntity:
    /// - Kích hoạt khi người chơi click chuột tấn công hoặc nhấn nút chiêu chỉ định mục tiêu.
    /// - Quét các mục tiêu đối địch/có thể gây sát thương trong bán kính quanh tâm màn hình và tầm hoạt động.
    /// - Nếu đã khóa mục tiêu nhưng chưa đủ tầm đánh/tầm chiêu, tự động chạy tới tầm rồi mới tung đòn.
    /// - Ghim mục tiêu trong 3 giây (cột sáng mờ + mũi tên + vòng đếm ngược), hỗ trợ 3 chế độ ưu tiên trong Cài đặt/ESC:
    ///   1. Gần player nhất, 2. Máu thấp nhất, 3. % máu thấp nhất.
    /// - Trong quá trình ghim, người chơi có thể lia chuột tự do và camera sẽ từ từ lia về lại mục tiêu.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(PlayerEntity))]
    public sealed class PlayerAimAssist : MonoBehaviour
    {
        public readonly struct CandidateTarget
        {
            public readonly IAimAssistTarget Target;
            public readonly Vector3 AimWorldPosition;
            public readonly float WorldDistance;
            public readonly float ScreenDistanceNormalized;

            public int CurrentHealth => Target != null ? Target.CurrentHealth : 0;
            public int MaxHealth => Target != null ? Mathf.Max(1, Target.MaxHealth) : 1;
            public float HealthPercent => (float)CurrentHealth / MaxHealth;

            public CandidateTarget(
                IAimAssistTarget target,
                Vector3 aimWorldPosition,
                float worldDistance,
                float screenDistanceNormalized)
            {
                Target = target;
                AimWorldPosition = aimWorldPosition;
                WorldDistance = worldDistance;
                ScreenDistanceNormalized = screenDistanceNormalized;
            }
        }

        [Header("Lock Timing & Range")]
        [Tooltip("Thời gian ghim mục tiêu (giây) từ lúc bắt đầu đến khi tự kết thúc.")]
        [SerializeField, Min(0.1f)] private float lockDuration = 3.0f;

        [Tooltip("Khoảng cộng thêm vào tầm đánh (AttackRange) của Player để xác định bán kính Aim Assist (mặc định +5m).")]
        [SerializeField, Min(0f)] private float assistRangeBonus = 5.0f;

        [Tooltip("Khoảng đệm thêm khi đang ghim (mét). 0 = giữ đúng giới hạn tầm đánh + 5m.")]
        [SerializeField, Min(0f)] private float unlockRangeBuffer = 0.0f;

        [Tooltip("Bán kính quét tính từ trung tâm màn hình (chuẩn hóa theo nửa chiều cao/nhỏ màn hình: 0.62 ~ 62%).")]
        [SerializeField, Range(0.05f, 1.5f)] private float screenAssistRadius = 0.62f;

        [Header("Target Rules")]
        [Tooltip("Bỏ qua mục tiêu đang ở trạng thái bất tử (ví dụ Hsin dạng Cáo).")]
        [SerializeField] private bool ignoreInvulnerableTargets = true;

        [Tooltip("Kiểm tra vật cản che khuất tầm nhìn từ camera tới mục tiêu.")]
        [SerializeField] private bool requireLineOfSight = false;

        [SerializeField] private LayerMask lineOfSightMask = ~0;

        [Tooltip("Tự động xoay mặt nhân vật về phía mục tiêu khi bấm đánh/chiêu.")]
        [SerializeField] private bool faceTargetOnTrigger = true;

        [Header("Mid-Lock Switching")]
        [Tooltip("Cho phép chuyển sang mục tiêu ưu tiên hơn trong vùng tâm màn hình trong thời gian ghim 3 giây.")]
        [SerializeField] private bool allowMidLockSwitching = true;

        [Tooltip("Khoảng trễ tối thiểu giữa 2 lần tự đổi mục tiêu (giây) để tránh giật.")]
        [SerializeField, Min(0f)] private float midLockSwitchCooldown = 0.25f;

        [Tooltip("Chênh lệch khoảng cách tối thiểu (mét) để đổi sang mục tiêu gần hơn khi dùng chế độ Gần nhất.")]
        [SerializeField, Min(0f)] private float switchDistanceHysteresis = 0.5f;

        [Tooltip("Chênh lệch % máu tối thiểu (0..1) để đổi mục tiêu khi dùng chế độ % Máu thấp nhất.")]
        [SerializeField, Range(0f, 0.25f)] private float switchHealthPercentHysteresis = 0.02f;

        [Tooltip("Chênh lệch độ gần tâm màn hình khi các chỉ số ưu tiên bằng nhau.")]
        [SerializeField, Range(0f, 0.3f)] private float switchScreenCenterMargin = 0.03f;

        [Header("Input Triggers")]
        [Tooltip("Tự động bắt click chuột trái cho nhân vật không có script chiến đấu riêng (như PlayerMovementController).")]
        [SerializeField] private bool triggerOnBasicAttackFallback = true;

        [Tooltip("Các phím chiêu chỉ định mục tiêu kích hoạt Aim Assist (ví dụ E, R) khi tướng không có script kỹ năng riêng.")]
        [SerializeField] private KeyCode[] targetedSkillKeys = { KeyCode.E, KeyCode.R };

        [Header("Targeted Skill (Tap / Hold Preview)")]
        [Tooltip("Thời gian giữ nút chiêu chỉ định tối thiểu (giây) để hiện con trỏ vàng chọn mục tiêu; thả nhanh hơn sẽ tính là bấm nhanh.")]
        [SerializeField, Range(0.05f, 0.5f)] private float targetedSkillHoldThreshold = 0.18f;

        [Tooltip("Bán kính quét quanh trung tâm màn hình khi giữ nút chiêu chỉ định để hiển thị con trỏ vàng trên đầu mục tiêu.")]
        [SerializeField, Range(0.05f, 1.5f)] private float targetedSkillPreviewScreenRadius = 0.45f;

        [SerializeField] private Color targetedSkillPreviewColor = new Color(1.0f, 0.84f, 0.12f, 1.0f);

        [Header("Visual Indicator")]
        [SerializeField] private AimAssistIndicatorStyle indicatorStyle = AimAssistIndicatorStyle.LightPillarOnly;
        [SerializeField] private Color indicatorColor = new Color(1.35f, 0.18f, 0.12f, 1.0f);
        [SerializeField, Range(0.05f, 1f)] private float pillarMaxAlpha = 0.42f;

        private PlayerEntity owner;
        private HsinMovement hsinMovement;
        private IChampionTargetedAbilityController championAbilityController;
        private IChampionAimFacingReceiver championAimFacingReceiver;
        private IBotLocomotionDriver botLocomotionDriver;
        private ThirdPersonOrbitCamera cachedCameraController;
        private Camera cachedCamera;
        private AimAssistLockIndicator lockIndicator;
        private TargetedSkillPreviewPointer previewPointer;

        private IAimAssistTarget currentTarget;
        private float lockTimeRemaining;
        private float midLockSwitchTimer;
        private float lockedAbilityRange;
        private int lastExternalTriggerFrame = -1;
        private bool hasInitialized;
        private bool searchedHsinMovement;
        private bool searchedAbilityController;
        private bool searchedAimFacingReceiver;
        private bool searchedLocomotionDriver;
        private float nextCameraControllerLookupTime = -10f;

        public static int ComponentVersion { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetAimAssistStaticState()
        {
            ComponentVersion = 0;
        }

        private AimAssistPendingActionType pendingActionType;
        private string pendingAbilityId = string.Empty;
        private float pendingRequiredRange;
        private Action<IAimAssistTarget> pendingActionCallback;
        private float bufferedTargetedSkillTimer;

        private bool isPreviewingTargetedSkill;
        private string previewAbilityId = string.Empty;
        private float previewAbilityRange;
        private IAimAssistTarget previewTarget;

        // Trạng thái nhấn/giữ dự phòng cho tướng không có script kỹ năng riêng
        private KeyCode fallbackHeldSkillKey = KeyCode.None;
        private float fallbackSkillHoldElapsed;
        private bool fallbackSkillPreviewStarted;

        private readonly List<CandidateTarget> candidateBuffer = new List<CandidateTarget>(16);
        private readonly HashSet<Transform> uniqueTransformBuffer = new HashSet<Transform>();
        private static readonly RaycastHit[] LosHitBuffer = new RaycastHit[12];

        public event Action<IAimAssistTarget, IAimAssistTarget> TargetLockChanged;
        public event Action<IAimAssistTarget> BasicAttackReady;
        public event Action<string, IAimAssistTarget> TargetedAbilityReady;

        public PlayerEntity Owner => owner;
        public IAimAssistTarget CurrentTarget => IsLocked ? currentTarget : null;
        public PlayerEntity CurrentTargetPlayerEntity => CurrentTarget as PlayerEntity;
        public bool IsLocked => currentTarget != null && lockTimeRemaining > 0f;
        public float LockTimeRemaining => Mathf.Max(0f, lockTimeRemaining);
        public float LockDuration => lockDuration;
        public float ScreenAssistRadius => screenAssistRadius;
        public float AssistRangeBonus => assistRangeBonus;
        public float MaxAssistRange => (owner != null ? owner.AttackRange : 2.0f) + assistRangeBonus;
        public float MaxUnlockRange => MaxAssistRange + unlockRangeBuffer;

        public float TargetedSkillHoldThreshold => targetedSkillHoldThreshold;
        public float TargetedSkillPreviewScreenRadius => targetedSkillPreviewScreenRadius;
        public bool IsPreviewingTargetedSkill => isPreviewingTargetedSkill;
        public string PreviewAbilityId => isPreviewingTargetedSkill ? previewAbilityId : string.Empty;
        public IAimAssistTarget PreviewTarget => isPreviewingTargetedSkill && IsTargetReferenceAlive(previewTarget) ? previewTarget : null;
        public TargetedSkillPreviewPointer PreviewPointer => previewPointer;

        public bool IsApproachingTarget => pendingActionType != AimAssistPendingActionType.None && IsLocked;
        public AimAssistPendingActionType PendingAction => IsApproachingTarget ? pendingActionType : AimAssistPendingActionType.None;
        public string PendingAbilityId => IsApproachingTarget ? pendingAbilityId : string.Empty;
        public float PendingRequiredRange => IsApproachingTarget ? pendingRequiredRange : 0f;

        private void Awake()
        {
            ComponentVersion++;
            EnsureInitialized();
        }

        private void OnEnable()
        {
            ComponentVersion++;
            EnsureInitialized();
        }

        /// <summary>Tạo sẵn indicator ghim mục tiêu và con trỏ kỹ năng ở trạng thái ẩn trong lúc loading để tránh khựng combat đầu trận.</summary>
        public void PrewarmVisuals()
        {
            EnsureInitialized();
            if (lockIndicator == null)
            {
                var indicatorGo = new GameObject($"AimAssistIndicator_{name}");
                lockIndicator = indicatorGo.AddComponent<AimAssistLockIndicator>();
            }
            lockIndicator.Configure(indicatorStyle, indicatorColor, pillarMaxAlpha);
            lockIndicator.Prewarm();

            if (previewPointer == null)
            {
                var pointerGo = new GameObject($"TargetedSkillPreviewPointer_{name}");
                previewPointer = pointerGo.AddComponent<TargetedSkillPreviewPointer>();
            }
            previewPointer.Configure(targetedSkillPreviewColor);
            previewPointer.Prewarm();
        }

        internal void RefreshChampionComponents()
        {
            searchedHsinMovement = false;
            searchedAbilityController = false;
            searchedAimFacingReceiver = false;
            searchedLocomotionDriver = false;
            hsinMovement = GetComponent<HsinMovement>();
            championAbilityController = GetComponent<IChampionTargetedAbilityController>();
            championAimFacingReceiver = GetComponent<IChampionAimFacingReceiver>();
            botLocomotionDriver = GetComponent<IBotLocomotionDriver>();
            searchedHsinMovement = true;
            searchedAbilityController = true;
            searchedAimFacingReceiver = true;
            searchedLocomotionDriver = true;
        }

        private void OnDisable()
        {
            bufferedTargetedSkillTimer = 0f;
            fallbackHeldSkillKey = KeyCode.None;
            fallbackSkillHoldElapsed = 0f;
            fallbackSkillPreviewStarted = false;
            CancelTargetedSkillPreview();
            ClearLock();
            if (lockIndicator != null)
            {
                lockIndicator.Hide();
            }
        }

        private void OnDestroy()
        {
            CancelTargetedSkillPreview();
            ClearLock();
            if (lockIndicator != null)
            {
                if (Application.isPlaying) Destroy(lockIndicator.gameObject);
                else DestroyImmediate(lockIndicator.gameObject);
                lockIndicator = null;
            }
            if (previewPointer != null)
            {
                if (Application.isPlaying) Destroy(previewPointer.gameObject);
                else DestroyImmediate(previewPointer.gameObject);
                previewPointer = null;
            }
        }

        private void Update()
        {
            if (owner == null || !owner.IsLocalPlayer)
                return;

            if (!owner.IsAlive || MatchManager.IsInputBlocked || owner.IsStunned)
            {
                CancelTargetedSkillPreview();
                fallbackHeldSkillKey = KeyCode.None;
                fallbackSkillHoldElapsed = 0f;
                fallbackSkillPreviewStarted = false;
                if (!owner.IsAlive)
                    ClearLock();
                else if (owner.IsStunned)
                    CancelPendingApproach();
                return;
            }

            HandleInputTriggers();
            TickAimAssist(Time.deltaTime);
        }

        private void LateUpdate()
        {
            if (owner == null || !owner.IsLocalPlayer)
            {
                if (lockIndicator != null && lockIndicator.IsVisible)
                    lockIndicator.Hide();
                if (previewPointer != null && previewPointer.IsVisible)
                    previewPointer.Hide();
                return;
            }

            UpdateLockIndicator(Time.deltaTime);
            if (isPreviewingTargetedSkill)
                UpdateTargetedSkillPreviewVisual(Time.deltaTime);
            else if (previewPointer != null && previewPointer.IsVisible)
                previewPointer.Hide();
        }

        public void HandleOwnershipChanged(bool isLocal)
        {
            EnsureInitialized();
            if (!isLocal)
            {
                CancelTargetedSkillPreview();
                ClearLock();
                if (lockIndicator != null)
                    lockIndicator.Hide();
            }
        }

        /// <summary>Được gọi bởi script tấn công riêng của Champion (ví dụ HsinMovement.PerformBasicAttack).</summary>
        public bool NotifyBasicAttackPerformed()
        {
            lastExternalTriggerFrame = Time.frameCount;
            return TriggerAimAssist(allowTargetSwitch: true);
        }

        /// <summary>Được gọi khi người chơi nhấn hoặc tung chiêu chỉ định mục tiêu.</summary>
        public bool NotifyTargetedAbilityPerformed(string abilityId = "", float abilityRange = -1f, Action<IAimAssistTarget> onReadyToExecute = null)
        {
            lastExternalTriggerFrame = Time.frameCount;
            AimAssistActionResult result = RequestTargetedAbility(abilityId, abilityRange, onReadyToExecute);
            return result != AimAssistActionResult.Blocked && IsLocked;
        }

        /// <summary>
        /// Yêu cầu đánh thường có kiểm tra tầm đánh với mục tiêu Aim Assist đã khóa:
        /// - Nếu không khóa mục tiêu hoặc mục tiêu đã nằm trong tầm đánh: trả về ReadyToExecute.
        /// - Nếu đã khóa mục tiêu nhưng chưa đủ tầm đánh (và allowAutoApproach = true): chuyển sang Approaching để chạy tới tầm rồi mới đánh.
        /// </summary>
        public AimAssistActionResult RequestBasicAttack(
            float attackRangeOverride = -1f,
            Action<IAimAssistTarget> onReadyToExecute = null,
            Camera overrideCamera = null,
            bool allowAutoApproach = true)
        {
            lastExternalTriggerFrame = Time.frameCount;
            return RequestActionWithRangeCheck(
                AimAssistPendingActionType.BasicAttack,
                string.Empty,
                attackRangeOverride,
                onReadyToExecute,
                overrideCamera,
                allowAutoApproach);
        }

        /// <summary>
        /// Yêu cầu dùng chiêu chỉ định mục tiêu có kiểm tra tầm:
        /// - Nếu đã khóa mục tiêu nhưng chưa đủ tầm chiêu/tầm đánh: tự động chạy đến tầm rồi gọi onReadyToExecute / TargetedAbilityReady.
        /// </summary>
        public AimAssistActionResult RequestTargetedAbility(
            string abilityId = "",
            float abilityRangeOverride = -1f,
            Action<IAimAssistTarget> onReadyToExecute = null,
            Camera overrideCamera = null,
            bool allowAutoApproach = true)
        {
            lastExternalTriggerFrame = Time.frameCount;
            return RequestActionWithRangeCheck(
                AimAssistPendingActionType.TargetedAbility,
                abilityId,
                abilityRangeOverride,
                onReadyToExecute,
                overrideCamera,
                allowAutoApproach);
        }

        /// <summary>
        /// Chọn mục tiêu khi người chơi CHỈ BẤM NHANH phím chiêu chỉ định:
        /// 1. Ưu tiên mục tiêu đang được Aim Assist ngắm/ghim (nếu còn hợp lệ trong tầm cho phép).
        /// 2. Nếu chưa aim mục tiêu nào: chọn mục tiêu hợp lệ tốt nhất đang nằm trong tầm chiêu (abilityRange).
        /// 3. Dự phòng: mục tiêu trong bán kính tâm màn hình trong khoảng abilityRange + assistRangeBonus để tự chạy áp sát.
        /// </summary>
        public IAimAssistTarget ResolveTapTargetedSkillTarget(float abilityRangeOverride = -1f, Camera overrideCamera = null)
        {
            EnsureInitialized();
            if (owner == null || !owner.IsLocalPlayer || !owner.IsAlive || !CanPerformCombatAction())
                return null;

            float effectiveRange = abilityRangeOverride > 0f ? abilityRangeOverride : owner.AttackRange;
            float maxSearchRange = Mathf.Max(effectiveRange + assistRangeBonus, MaxAssistRange);
            Camera cam = overrideCamera != null ? overrideCamera : ResolveCamera();

            // 1. Đang aim/ghim mục tiêu hợp lệ -> dùng ngay mục tiêu đó.
            if (IsLocked && IsTargetReferenceAlive(currentTarget) && currentTarget.TargetTransform != null
                && currentTarget.CanBeTargetedBy(owner, ignoreInvulnerableTargets))
            {
                float currentDist = Vector3.Distance(owner.transform.position, currentTarget.TargetTransform.position);
                if (currentDist <= maxSearchRange)
                {
                    return currentTarget;
                }
            }

            // 2. Chưa aim mục tiêu nào -> tìm mục tiêu hợp lệ nằm trong tầm chiêu (không bắt buộc phải ở sát tâm màn hình).
            GatherRangeCandidates(effectiveRange, cam, candidateBuffer);
            CandidateTarget? bestInRange = SelectBestCandidate(candidateBuffer, GameSettings.AimAssistPriority);
            if (bestInRange.HasValue)
            {
                return bestInRange.Value.Target;
            }

            // 3. Dự phòng trong vùng tâm màn hình có cộng thêm khoảng tự chạy áp sát.
            if (cam != null)
            {
                GatherScreenCandidatesWithinRange(cam, maxSearchRange, screenAssistRadius, candidateBuffer);
                CandidateTarget? bestAssist = SelectBestCandidate(candidateBuffer, GameSettings.AimAssistPriority);
                if (bestAssist.HasValue)
                {
                    return bestAssist.Value.Target;
                }
            }

            return null;
        }

        /// <summary>
        /// Tìm mục tiêu tốt nhất để ghim ban đầu cho chiêu định hướng / chọn vị trí (SkillAimController):
        /// 1. Ưu tiên mục tiêu đang được Aim Assist ghim nếu vẫn nằm trong tầm.
        /// 2. Nếu chưa ghim: chọn mục tiêu hợp lệ tốt nhất trong tầm theo độ ưu tiên cài đặt.
        /// </summary>
        public bool TryResolveSkillAimSnapTarget(float maxRange, Camera overrideCamera, out IAimAssistTarget target)
        {
            target = null;
            EnsureInitialized();
            if (owner == null || !owner.IsLocalPlayer || !owner.IsAlive || !CanPerformCombatAction() || maxRange <= 0f)
                return false;

            float searchRange = Mathf.Max(maxRange, 0.5f);
            if (IsLocked && IsTargetReferenceAlive(currentTarget) && currentTarget.TargetTransform != null
                && currentTarget.CanBeTargetedBy(owner, ignoreInvulnerableTargets))
            {
                Vector3 delta = currentTarget.TargetTransform.position - owner.transform.position;
                delta.y = 0f;
                if (delta.magnitude <= searchRange)
                {
                    target = currentTarget;
                    return true;
                }
            }

            Camera cam = overrideCamera != null ? overrideCamera : ResolveCamera();
            GatherRangeCandidates(searchRange, cam, candidateBuffer);
            CandidateTarget? best = SelectBestCandidate(candidateBuffer, GameSettings.AimAssistPriority);
            if (best.HasValue && IsTargetReferenceAlive(best.Value.Target))
            {
                target = best.Value.Target;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Tìm mục tiêu nằm trong bán kính trung tâm màn hình khi người chơi GIỮ nút chiêu chỉ định
        /// để hiển thị con trỏ vàng trên đầu model mục tiêu đó.
        /// </summary>
        public IAimAssistTarget FindHoldPreviewTarget(float abilityRangeOverride = -1f, Camera overrideCamera = null)
        {
            EnsureInitialized();
            if (owner == null || !owner.IsLocalPlayer || !owner.IsAlive || !CanPerformCombatAction())
                return null;

            Camera cam = overrideCamera != null ? overrideCamera : ResolveCamera();
            if (cam == null)
                return null;

            float effectiveRange = abilityRangeOverride > 0f ? abilityRangeOverride : owner.AttackRange;
            float maxRange = Mathf.Max(effectiveRange + assistRangeBonus, MaxAssistRange);
            GatherScreenCandidatesWithinRange(cam, maxRange, targetedSkillPreviewScreenRadius, candidateBuffer);
            if (candidateBuffer.Count == 0)
                return null;

            // Khi người chơi chủ động giữ nút để lia ngắm bằng tâm màn hình, ưu tiên mục tiêu gần tâm màn hình nhất
            // (hòa thì xét theo quy tắc ưu tiên trong cài đặt).
            CandidateTarget best = candidateBuffer[0];
            AimAssistTargetPriority priority = GameSettings.AimAssistPriority;
            for (int i = 1; i < candidateBuffer.Count; i++)
            {
                CandidateTarget challenger = candidateBuffer[i];
                int screenCmp = CompareFloatWithEpsilon(challenger.ScreenDistanceNormalized, best.ScreenDistanceNormalized, 0.02f);
                if (screenCmp < 0 || (screenCmp == 0 && CompareCandidates(challenger, best, priority) < 0))
                {
                    best = challenger;
                }
            }

            return best.Target;
        }

        /// <summary>Bắt đầu chế độ giữ phím chiêu chỉ định để hiện con trỏ vàng trên đầu mục tiêu trong tâm màn hình.</summary>
        public IAimAssistTarget BeginTargetedSkillPreview(string abilityId, float abilityRangeOverride = -1f, Camera overrideCamera = null)
        {
            EnsureInitialized();
            if (owner == null || !owner.IsLocalPlayer || !owner.IsAlive || !CanPerformCombatAction())
            {
                CancelTargetedSkillPreview();
                return null;
            }

            isPreviewingTargetedSkill = true;
            previewAbilityId = abilityId ?? string.Empty;
            previewAbilityRange = abilityRangeOverride > 0f ? abilityRangeOverride : owner.AttackRange;
            return UpdateTargetedSkillPreview(previewAbilityRange, 0f, overrideCamera);
        }

        /// <summary>Cập nhật mục tiêu đang được chọn và vị trí con trỏ vàng trong lúc người chơi giữ phím chiêu.</summary>
        public IAimAssistTarget UpdateTargetedSkillPreview(float abilityRangeOverride, float deltaTime, Camera overrideCamera = null)
        {
            EnsureInitialized();
            if (!isPreviewingTargetedSkill || owner == null || !owner.IsLocalPlayer || !owner.IsAlive || !CanPerformCombatAction())
            {
                CancelTargetedSkillPreview();
                return null;
            }

            if (abilityRangeOverride > 0f)
                previewAbilityRange = abilityRangeOverride;

            previewTarget = FindHoldPreviewTarget(previewAbilityRange, overrideCamera);
            UpdateTargetedSkillPreviewVisual(deltaTime, overrideCamera);
            return PreviewTarget;
        }

        /// <summary>Hủy chế độ giữ phím chiêu chỉ định và ẩn con trỏ vàng.</summary>
        public void CancelTargetedSkillPreview()
        {
            isPreviewingTargetedSkill = false;
            previewAbilityId = string.Empty;
            previewAbilityRange = 0f;
            previewTarget = null;
            if (previewPointer != null && previewPointer.IsVisible)
                previewPointer.Hide();
        }

        /// <summary>
        /// Hoàn tất chọn mục tiêu và thực thi chiêu chỉ định khi người chơi thả phím:
        /// - fromHoldPreview = true: dùng mục tiêu đang có con trỏ vàng trên đầu.
        /// - fromHoldPreview = false (bấm nhanh): dùng mục tiêu đang aim hoặc mục tiêu tốt nhất trong tầm.
        /// </summary>
        public AimAssistActionResult CommitTargetedSkill(
            string abilityId,
            float abilityRangeOverride,
            Action<IAimAssistTarget> onReadyToExecute,
            bool fromHoldPreview,
            Camera overrideCamera = null,
            bool allowAutoApproach = true)
        {
            EnsureInitialized();
            lastExternalTriggerFrame = Time.frameCount;

            IAimAssistTarget chosen = fromHoldPreview
                ? PreviewTarget
                : ResolveTapTargetedSkillTarget(abilityRangeOverride, overrideCamera);

            CancelTargetedSkillPreview();

            if (!IsTargetReferenceAlive(chosen) || !chosen.CanBeTargetedBy(owner, ignoreInvulnerableTargets))
                return AimAssistActionResult.Blocked;

            return RequestTargetedAbilityOnTarget(
                abilityId,
                chosen,
                abilityRangeOverride,
                onReadyToExecute,
                overrideCamera,
                allowAutoApproach);
        }

        /// <summary>Ghìm một mục tiêu cụ thể đã chọn và thực thi chiêu (hoặc tự chạy tới tầm chiêu rồi thực thi).</summary>
        public AimAssistActionResult RequestTargetedAbilityOnTarget(
            string abilityId,
            IAimAssistTarget explicitTarget,
            float abilityRangeOverride = -1f,
            Action<IAimAssistTarget> onReadyToExecute = null,
            Camera overrideCamera = null,
            bool allowAutoApproach = true)
        {
            EnsureInitialized();
            lastExternalTriggerFrame = Time.frameCount;

            if (owner == null || !owner.IsLocalPlayer || !owner.IsAlive || !CanPerformCombatAction())
            {
                CancelPendingApproach();
                return AimAssistActionResult.Blocked;
            }

            if (!IsTargetReferenceAlive(explicitTarget) || !explicitTarget.CanBeTargetedBy(owner, ignoreInvulnerableTargets))
            {
                CancelPendingApproach();
                return AimAssistActionResult.Blocked;
            }

            float requiredRange = abilityRangeOverride > 0f ? abilityRangeOverride : owner.AttackRange;
            lockedAbilityRange = Mathf.Max(requiredRange + assistRangeBonus, MaxUnlockRange);
            SetLockedTarget(explicitTarget, resetDuration: true, resetManualPan: true);

            if (faceTargetOnTrigger && explicitTarget != null)
                FaceTargetPlanar(explicitTarget.AimWorldPosition);

            if (!allowAutoApproach || IsTargetInActionRange(explicitTarget, requiredRange))
            {
                CancelPendingApproach();
                DispatchActionReady(AimAssistPendingActionType.TargetedAbility, abilityId, explicitTarget, onReadyToExecute);
                return AimAssistActionResult.ReadyToExecute;
            }

            pendingActionType = AimAssistPendingActionType.TargetedAbility;
            pendingAbilityId = abilityId ?? string.Empty;
            pendingRequiredRange = requiredRange;
            pendingActionCallback = onReadyToExecute;
            return AimAssistActionResult.Approaching;
        }

        private AimAssistActionResult RequestActionWithRangeCheck(
            AimAssistPendingActionType actionType,
            string abilityId,
            float rangeOverride,
            Action<IAimAssistTarget> onReadyToExecute,
            Camera overrideCamera,
            bool allowAutoApproach)
        {
            EnsureInitialized();
            if (owner == null || !owner.IsLocalPlayer || !owner.IsAlive || !CanPerformCombatAction())
            {
                CancelPendingApproach();
                return AimAssistActionResult.Blocked;
            }

            if (actionType == AimAssistPendingActionType.BasicAttack)
                lockedAbilityRange = 0f;
            else if (rangeOverride > 0f)
                lockedAbilityRange = Mathf.Max(rangeOverride + assistRangeBonus, MaxUnlockRange);

            TriggerAimAssist(allowTargetSwitch: true, overrideCamera: overrideCamera);

            float requiredRange = rangeOverride > 0f ? rangeOverride : owner.AttackRange;
            if (!IsLocked || !IsTargetReferenceAlive(currentTarget) || !allowAutoApproach)
            {
                CancelPendingApproach();
                DispatchActionReady(actionType, abilityId, CurrentTarget, onReadyToExecute);
                return AimAssistActionResult.ReadyToExecute;
            }

            if (IsTargetInActionRange(currentTarget, requiredRange))
            {
                CancelPendingApproach();
                if (faceTargetOnTrigger)
                    FaceTargetPlanar(currentTarget.AimWorldPosition);
                DispatchActionReady(actionType, abilityId, currentTarget, onReadyToExecute);
                return AimAssistActionResult.ReadyToExecute;
            }

            pendingActionType = actionType;
            pendingAbilityId = abilityId ?? string.Empty;
            pendingRequiredRange = Mathf.Max(0.1f, requiredRange);
            pendingActionCallback = onReadyToExecute;
            return AimAssistActionResult.Approaching;
        }

        /// <summary>Kiểm tra khoảng cách từ Player tới mục tiêu có nằm trong tầm đánh/chiêu hay không.</summary>
        public bool IsTargetInActionRange(IAimAssistTarget target, float requiredRange)
        {
            EnsureInitialized();
            if (!IsTargetReferenceAlive(target) || target.TargetTransform == null || owner == null)
                return false;

            Vector3 delta = target.TargetTransform.position - owner.transform.position;
            float planarDist = new Vector2(delta.x, delta.z).magnitude;
            float effectiveDist = Mathf.Abs(delta.y) <= 2.5f ? planarDist : delta.magnitude;
            return effectiveDist <= Mathf.Max(0.1f, requiredRange);
        }

        /// <summary>Trả về hướng di chuyển phẳng (XZ) tới mục tiêu đang chạy áp sát.</summary>
        public bool TryGetAutoApproachDirection(out Vector3 planarDirection)
        {
            planarDirection = Vector3.zero;
            if (!IsApproachingTarget || !IsTargetReferenceAlive(currentTarget) || currentTarget.TargetTransform == null || owner == null)
                return false;

            if (IsTargetInActionRange(currentTarget, pendingRequiredRange))
                return false;

            Vector3 toTarget = currentTarget.TargetTransform.position - owner.transform.position;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude < 0.0001f)
                return false;

            planarDirection = toTarget.normalized;
            return true;
        }

        /// <summary>
        /// Kiểm tra nếu đã chạy vào đủ tầm thì tiêu thụ hành động chờ và trả về loại hành động để tung đòn ngay.
        /// </summary>
        public bool TryConsumePendingAction(out AimAssistPendingActionType actionType, out string abilityId)
        {
            actionType = AimAssistPendingActionType.None;
            abilityId = string.Empty;

            if (pendingActionType == AimAssistPendingActionType.None)
                return false;

            EnsureInitialized();
            if (!IsLocked || !IsTargetReferenceAlive(currentTarget) || !IsTargetStillValidForLock(currentTarget) || !CanPerformCombatAction())
            {
                CancelPendingApproach();
                return false;
            }

            if (!IsTargetInActionRange(currentTarget, pendingRequiredRange))
                return false;

            actionType = pendingActionType;
            abilityId = pendingAbilityId;
            Action<IAimAssistTarget> callback = pendingActionCallback;
            IAimAssistTarget target = currentTarget;

            CancelPendingApproach();
            lockTimeRemaining = lockDuration;

            if (faceTargetOnTrigger && target != null)
                FaceTargetPlanar(target.AimWorldPosition);

            DispatchActionReady(actionType, abilityId, target, callback);
            return true;
        }

        /// <summary>Hủy trạng thái tự chạy vào tầm đánh.</summary>
        public void CancelPendingApproach()
        {
            pendingActionType = AimAssistPendingActionType.None;
            pendingAbilityId = string.Empty;
            pendingRequiredRange = 0f;
            pendingActionCallback = null;
        }

        private void DispatchActionReady(
            AimAssistPendingActionType actionType,
            string abilityId,
            IAimAssistTarget target,
            Action<IAimAssistTarget> callback)
        {
            callback?.Invoke(target);
            if (actionType == AimAssistPendingActionType.BasicAttack)
                BasicAttackReady?.Invoke(target);
            else if (actionType == AimAssistPendingActionType.TargetedAbility)
                TargetedAbilityReady?.Invoke(abilityId ?? string.Empty, target);
        }

        /// <summary>
        /// Kích hoạt tìm và ghim mục tiêu từ tâm màn hình theo tùy chọn ưu tiên hiện tại.
        /// </summary>
        public bool TriggerAimAssist(bool allowTargetSwitch = true, Camera overrideCamera = null)
        {
            EnsureInitialized();
            if (owner == null || !owner.IsLocalPlayer || !owner.IsAlive || !CanPerformCombatAction())
                return false;

            Camera cam = overrideCamera != null ? overrideCamera : ResolveCamera();
            if (cam == null)
                return false;

            AimAssistTargetPriority priority = GameSettings.AimAssistPriority;
            GatherScreenCandidates(cam, candidateBuffer);
            CandidateTarget? best = SelectBestCandidate(candidateBuffer, priority);

            if (!best.HasValue)
            {
                // Nếu đang ghim sẵn mục tiêu còn hợp lệ thì làm mới nhẹ thời gian? Không: chỉ giữ lock hiện tại nếu vẫn hợp lệ,
                // hoặc làm mới thời gian nếu mục tiêu đang ghim vẫn đứng trước mặt trong tầm.
                return IsLocked;
            }

            IAimAssistTarget selectedTarget = best.Value.Target;
            if (!allowTargetSwitch && IsLocked && currentTarget != null && !ReferenceEquals(selectedTarget, currentTarget))
            {
                selectedTarget = currentTarget;
            }

            SetLockedTarget(selectedTarget, resetDuration: true, resetManualPan: true);
            if (faceTargetOnTrigger && currentTarget != null)
            {
                FaceTargetPlanar(currentTarget.AimWorldPosition);
            }

            return true;
        }

        /// <summary>Gán camera và controller trực tiếp (hữu ích cho multi-camera hoặc unit test).</summary>
        public void SetCameraOverride(Camera cam, ThirdPersonOrbitCamera cameraController)
        {
            cachedCamera = cam;
            cachedCameraController = cameraController;
        }

        /// <summary>Cập nhật hiển thị cột sáng/mũi tên ghim mục tiêu.</summary>
        public void RefreshLockIndicator(float deltaTime, Camera overrideCamera = null)
        {
            UpdateLockIndicator(deltaTime, overrideCamera);
        }

        /// <summary>Hủy ghim mục tiêu hiện tại ngay lập tức.</summary>
        public void ClearLock()
        {
            CancelPendingApproach();
            if (currentTarget == null && lockTimeRemaining <= 0f)
                return;

            IAimAssistTarget previous = currentTarget;
            currentTarget = null;
            lockTimeRemaining = 0f;
            midLockSwitchTimer = 0f;
            lockedAbilityRange = 0f;

            if (lockIndicator != null)
                lockIndicator.Hide();

            if (cachedCameraController != null)
                cachedCameraController.ResetAimAssistState();

            if (previous != null)
                TargetLockChanged?.Invoke(previous, null);
        }

        /// <summary>Cập nhật bộ đếm 3 giây, kiểm tra tính hợp lệ và đổi mục tiêu giữa chừng nếu cần.</summary>
        public void TickAimAssist(float deltaTime, Camera overrideCamera = null)
        {
            EnsureInitialized();
            if (currentTarget == null || lockTimeRemaining <= 0f)
                return;

            float dt = Mathf.Max(0f, deltaTime);
            lockTimeRemaining = Mathf.Max(0f, lockTimeRemaining - dt);
            if (midLockSwitchTimer > 0f)
                midLockSwitchTimer = Mathf.Max(0f, midLockSwitchTimer - dt);

            if (lockTimeRemaining <= 0f)
            {
                ClearLock();
                return;
            }

            if (!IsTargetStillValidForLock(currentTarget))
            {
                ClearLock();
                return;
            }

            if (pendingActionType == AimAssistPendingActionType.TargetedAbility
                || (pendingActionType == AimAssistPendingActionType.BasicAttack && !HasActiveChampionAttackHandler()))
            {
                TryConsumePendingAction(out _, out _);
            }

            if (!allowMidLockSwitching)
                return;

            ThirdPersonOrbitCamera camCtrl = ResolveCameraController();
            if (camCtrl != null && (camCtrl.IsAimAssistManualPanActive || camCtrl.IsAimAssistReturningFromPan))
                return;

            Camera cam = overrideCamera != null ? overrideCamera : ResolveCamera();
            if (cam == null)
                return;

            EvaluateMidLockSwitch(cam);
        }

        /// <summary>Trả về tọa độ thế giới để camera xoay vào ghim.</summary>
        public bool TryGetDesiredLockWorldPosition(out Vector3 worldPos)
        {
            if (!IsLocked || !IsTargetReferenceAlive(currentTarget) || currentTarget.TargetTransform == null)
            {
                worldPos = Vector3.zero;
                return false;
            }

            worldPos = currentTarget.AimWorldPosition;
            return true;
        }

        /// <summary>
        /// Thu thập tất cả mục tiêu hợp lệ trong bán kính quanh tâm màn hình của camera.
        /// </summary>
        public void GatherScreenCandidates(Camera cam, List<CandidateTarget> results)
        {
            GatherScreenCandidatesWithinRange(cam, MaxAssistRange, screenAssistRadius, results);
        }

        /// <summary>
        /// Thu thập các mục tiêu hợp lệ trong tầm maxRange và nằm trong bán kính chuẩn hóa quanh tâm màn hình.
        /// </summary>
        public void GatherScreenCandidatesWithinRange(
            Camera cam,
            float maxRange,
            float normalizedScreenRadius,
            List<CandidateTarget> results)
        {
            EnsureInitialized();
            results.Clear();
            uniqueTransformBuffer.Clear();
            if (cam == null || owner == null || maxRange <= 0f)
                return;

            Vector3 ownerPos = owner.transform.position;
            float maxRangeSqr = maxRange * maxRange;

            IReadOnlyList<PlayerEntity> players = PlayerEntity.AllActiveEntities;
            for (int i = 0; i < players.Count; i++)
            {
                TryAddCandidate(players[i], cam, ownerPos, maxRangeSqr, normalizedScreenRadius, requireScreenRadius: true, results);
            }

            IReadOnlyList<IAimAssistTarget> customTargets = AimAssistTargetRegistry.ActiveTargets;
            for (int i = 0; i < customTargets.Count; i++)
            {
                TryAddCandidate(customTargets[i], cam, ownerPos, maxRangeSqr, normalizedScreenRadius, requireScreenRadius: true, results);
            }
        }

        /// <summary>
        /// Thu thập tất cả mục tiêu hợp lệ nằm trong tầm maxRange quanh người chơi (dùng khi bấm nhanh chiêu chỉ định mà chưa aim).
        /// </summary>
        public void GatherRangeCandidates(float maxRange, Camera cam, List<CandidateTarget> results)
        {
            EnsureInitialized();
            results.Clear();
            uniqueTransformBuffer.Clear();
            if (owner == null || maxRange <= 0f)
                return;

            Vector3 ownerPos = owner.transform.position;
            float maxRangeSqr = maxRange * maxRange;

            IReadOnlyList<PlayerEntity> players = PlayerEntity.AllActiveEntities;
            for (int i = 0; i < players.Count; i++)
            {
                TryAddCandidate(players[i], cam, ownerPos, maxRangeSqr, float.MaxValue, requireScreenRadius: false, results);
            }

            IReadOnlyList<IAimAssistTarget> customTargets = AimAssistTargetRegistry.ActiveTargets;
            for (int i = 0; i < customTargets.Count; i++)
            {
                TryAddCandidate(customTargets[i], cam, ownerPos, maxRangeSqr, float.MaxValue, requireScreenRadius: false, results);
            }
        }

        /// <summary>
        /// Chọn mục tiêu tốt nhất từ danh sách ứng viên dựa trên 1 trong 3 tùy chọn cài đặt:
        /// 1. Gần player nhất, 2. Máu thấp nhất, 3. % Máu thấp nhất.
        /// </summary>
        public static CandidateTarget? SelectBestCandidate(
            IReadOnlyList<CandidateTarget> candidates,
            AimAssistTargetPriority priority)
        {
            if (candidates == null || candidates.Count == 0)
                return null;

            CandidateTarget best = candidates[0];
            for (int i = 1; i < candidates.Count; i++)
            {
                CandidateTarget challenger = candidates[i];
                if (CompareCandidates(challenger, best, priority) < 0)
                {
                    best = challenger;
                }
            }

            return best;
        }

        /// <summary>
        /// Kiểm tra một điểm thế giới có nằm trong vòng tròn bán kính chuẩn hóa quanh tâm màn hình hay không.
        /// </summary>
        public static bool IsWorldPointInScreenRadius(
            Camera cam,
            Vector3 worldPoint,
            float normalizedRadius,
            out float normalizedScreenDistance)
        {
            normalizedScreenDistance = float.MaxValue;
            if (cam == null)
                return false;

            Vector3 sp = cam.WorldToScreenPoint(worldPoint);
            if (sp.z <= 0.05f)
                return false;

            float width = Mathf.Max(1f, cam.pixelWidth);
            float height = Mathf.Max(1f, cam.pixelHeight);
            if (sp.x < 0f || sp.x > width || sp.y < 0f || sp.y > height)
                return false;

            Vector2 center = new Vector2(width * 0.5f, height * 0.5f);
            float halfMinDim = Mathf.Max(1f, Mathf.Min(width, height) * 0.5f);
            normalizedScreenDistance = Vector2.Distance(new Vector2(sp.x, sp.y), center) / halfMinDim;
            return normalizedScreenDistance <= normalizedRadius;
        }

        public static int CompareCandidates(CandidateTarget a, CandidateTarget b, AimAssistTargetPriority priority)
        {
            int primary = 0;
            switch (priority)
            {
                case AimAssistTargetPriority.LowestHealth:
                    primary = a.CurrentHealth.CompareTo(b.CurrentHealth);
                    if (primary != 0) return primary;

                    primary = CompareFloatWithEpsilon(a.WorldDistance, b.WorldDistance, 0.05f);
                    if (primary != 0) return primary;
                    break;

                case AimAssistTargetPriority.LowestHealthPercent:
                    primary = CompareFloatWithEpsilon(a.HealthPercent, b.HealthPercent, 0.0005f);
                    if (primary != 0) return primary;

                    primary = a.CurrentHealth.CompareTo(b.CurrentHealth);
                    if (primary != 0) return primary;

                    primary = CompareFloatWithEpsilon(a.WorldDistance, b.WorldDistance, 0.05f);
                    if (primary != 0) return primary;
                    break;

                case AimAssistTargetPriority.NearestToPlayer:
                default:
                    primary = CompareFloatWithEpsilon(a.WorldDistance, b.WorldDistance, 0.05f);
                    if (primary != 0) return primary;
                    break;
            }

            return a.ScreenDistanceNormalized.CompareTo(b.ScreenDistanceNormalized);
        }

        private static int CompareFloatWithEpsilon(float a, float b, float epsilon)
        {
            float diff = a - b;
            if (Mathf.Abs(diff) <= epsilon)
                return 0;
            return diff < 0f ? -1 : 1;
        }

        private void EnsureInitialized()
        {
            if (hasInitialized)
                return;

            hasInitialized = true;
            owner = GetComponent<PlayerEntity>();
            hsinMovement = GetComponent<HsinMovement>();
            championAbilityController = GetComponent<IChampionTargetedAbilityController>();
            championAimFacingReceiver = GetComponent<IChampionAimFacingReceiver>();
            botLocomotionDriver = GetComponent<IBotLocomotionDriver>();
            searchedHsinMovement = true;
            searchedAbilityController = true;
            searchedAimFacingReceiver = true;
            searchedLocomotionDriver = true;
        }

        private void HandleInputTriggers()
        {
            if (bufferedTargetedSkillTimer > 0f)
                bufferedTargetedSkillTimer = Mathf.Max(0f, bufferedTargetedSkillTimer - Time.deltaTime);

            if (lastExternalTriggerFrame == Time.frameCount)
                return;
            if (!CanPerformCombatAction())
            {
                bufferedTargetedSkillTimer = 0f;
                ResetFallbackSkillHold(cancelPreview: true);
                return;
            }
            if (IsPointerOverUI())
                return;

            bool hasChampionAbilityHandler = HasActiveChampionAbilityHandler();
            bool lockedInAttack = hsinMovement != null
                && hsinMovement.isActiveAndEnabled
                && hsinMovement.IsAttackLocked;

            // Tướng chưa có script kỹ năng chỉ định riêng: dùng hệ thống nhấn/giữ chọn mục tiêu mặc định của PlayerAimAssist
            if (!hasChampionAbilityHandler)
            {
                HandleFallbackTargetedSkillInput(lockedInAttack);
            }

            if (triggerOnBasicAttackFallback && !HasActiveChampionAttackHandler() && !isPreviewingTargetedSkill)
            {
                if (WasPrimaryAttackPressedThisFrame())
                {
                    RequestBasicAttack();
                }
            }
        }

        private void HandleFallbackTargetedSkillInput(bool lockedInAttack)
        {
            if (fallbackHeldSkillKey != KeyCode.None)
            {
                bool stillHeld = IsKeyHeld(fallbackHeldSkillKey);
                bool released = WasKeyReleasedThisFrame(fallbackHeldSkillKey) || !stillHeld;

                if (stillHeld && !released)
                {
                    fallbackSkillHoldElapsed += Time.deltaTime;
                    if (!fallbackSkillPreviewStarted && fallbackSkillHoldElapsed >= targetedSkillHoldThreshold)
                    {
                        fallbackSkillPreviewStarted = true;
                        BeginTargetedSkillPreview("TargetedSkill", owner != null ? owner.AttackRange : 2f);
                    }
                    else if (fallbackSkillPreviewStarted)
                    {
                        UpdateTargetedSkillPreview(owner != null ? owner.AttackRange : 2f, Time.deltaTime);
                    }
                    return;
                }

                bool wasPreview = fallbackSkillPreviewStarted;
                ResetFallbackSkillHold(cancelPreview: false);
                if (lockedInAttack && !wasPreview)
                {
                    bufferedTargetedSkillTimer = 0.70f;
                    CancelTargetedSkillPreview();
                    return;
                }

                CommitTargetedSkill(
                    "TargetedSkill",
                    owner != null ? owner.AttackRange : 2f,
                    onReadyToExecute: null,
                    fromHoldPreview: wasPreview);
                return;
            }

            KeyCode pressedKey = GetFirstTargetedSkillKeyPressedThisFrame();
            if (pressedKey != KeyCode.None)
            {
                fallbackHeldSkillKey = pressedKey;
                fallbackSkillHoldElapsed = 0f;
                fallbackSkillPreviewStarted = false;
                return;
            }

            if (!lockedInAttack && bufferedTargetedSkillTimer > 0f)
            {
                bufferedTargetedSkillTimer = 0f;
                CommitTargetedSkill(
                    "TargetedSkill",
                    owner != null ? owner.AttackRange : 2f,
                    onReadyToExecute: null,
                    fromHoldPreview: false);
            }
        }

        private void ResetFallbackSkillHold(bool cancelPreview)
        {
            fallbackHeldSkillKey = KeyCode.None;
            fallbackSkillHoldElapsed = 0f;
            fallbackSkillPreviewStarted = false;
            if (cancelPreview)
                CancelTargetedSkillPreview();
        }

        private bool HasActiveChampionAttackHandler()
        {
            if (hsinMovement == null && (!searchedHsinMovement || !Application.isPlaying))
            {
                searchedHsinMovement = true;
                hsinMovement = GetComponent<HsinMovement>();
            }
            if (hsinMovement != null && hsinMovement.isActiveAndEnabled)
                return true;

            return HasActiveChampionAbilityHandler();
        }

        private bool HasActiveChampionAbilityHandler()
        {
            if (championAbilityController == null && (!searchedAbilityController || !Application.isPlaying))
            {
                searchedAbilityController = true;
                championAbilityController = GetComponent<IChampionTargetedAbilityController>();
            }
            return championAbilityController != null && championAbilityController.HandlesTargetedSkillInput;
        }

        private bool CanPerformCombatAction()
        {
            if (owner != null && owner.IsStunned)
                return false;

            if (hsinMovement == null && (!searchedHsinMovement || !Application.isPlaying))
            {
                searchedHsinMovement = true;
                hsinMovement = GetComponent<HsinMovement>();
            }

            if (hsinMovement != null && hsinMovement.isActiveAndEnabled)
            {
                if (hsinMovement.IsSwimming || hsinMovement.isFoxForm || hsinMovement.IsExternallyActionLocked || hsinMovement.IsJumpAttackLocked)
                    return false;
            }

            if (botLocomotionDriver == null && (!searchedLocomotionDriver || !Application.isPlaying))
            {
                searchedLocomotionDriver = true;
                botLocomotionDriver = GetComponent<IBotLocomotionDriver>();
            }

            if (botLocomotionDriver != null && botLocomotionDriver.IsBotSwimming)
                return false;

            return true;
        }

        private KeyCode GetFirstTargetedSkillKeyPressedThisFrame()
        {
            if (targetedSkillKeys == null || targetedSkillKeys.Length == 0)
                return KeyCode.None;

            for (int i = 0; i < targetedSkillKeys.Length; i++)
            {
                if (WasKeyPressedThisFrame(targetedSkillKeys[i]))
                    return targetedSkillKeys[i];
            }

            return KeyCode.None;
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

        private static bool WasKeyPressedThisFrame(KeyCode keyCode)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null && TryGetInputSystemKey(keyCode, out Key inputKey))
            {
                if (kb[inputKey].wasPressedThisFrame)
                    return true;
            }
#endif

            try
            {
                return Input.GetKeyDown(keyCode);
            }
            catch
            {
                return false;
            }
        }

        private static bool WasPrimaryAttackPressedThisFrame()
        {
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
                return true;
#endif
            try
            {
                return Input.GetMouseButtonDown(0);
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
                case KeyCode.Alpha1: key = Key.Digit1; return true;
                case KeyCode.Alpha2: key = Key.Digit2; return true;
                case KeyCode.Alpha3: key = Key.Digit3; return true;
                case KeyCode.Alpha4: key = Key.Digit4; return true;
                default:
                    return Enum.TryParse(code.ToString(), true, out key);
            }
        }
#endif

        private static bool IsPointerOverUI()
        {
            return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        }

        private void TryAddCandidate(
            IAimAssistTarget target,
            Camera cam,
            Vector3 ownerPos,
            float maxRangeSqr,
            float normalizedScreenRadius,
            bool requireScreenRadius,
            List<CandidateTarget> results)
        {
            if (!IsTargetReferenceAlive(target) || ReferenceEquals(target, owner))
                return;

            Transform targetTransform = target.TargetTransform;
            if (targetTransform == null || !uniqueTransformBuffer.Add(targetTransform))
                return;

            if (!target.CanBeTargetedBy(owner, ignoreInvulnerableTargets))
                return;

            Vector3 aimPos = target.AimWorldPosition;
            Vector3 delta = targetTransform.position - ownerPos;
            float sqrDist = delta.sqrMagnitude;
            if (sqrDist > maxRangeSqr)
                return;

            float screenDist = float.MaxValue;
            if (requireScreenRadius)
            {
                if (!IsWorldPointInScreenRadius(cam, aimPos, normalizedScreenRadius, out screenDist))
                    return;
            }
            else if (cam != null)
            {
                IsWorldPointInScreenRadius(cam, aimPos, float.MaxValue, out screenDist);
            }

            if (requireLineOfSight && cam != null && !HasClearLineOfSight(cam, targetTransform, aimPos))
                return;

            results.Add(new CandidateTarget(target, aimPos, Mathf.Sqrt(sqrDist), screenDist));
        }

        private static bool IsTargetReferenceAlive(IAimAssistTarget target)
        {
            if (target == null)
                return false;
            if (target is UnityEngine.Object unityObj && unityObj == null)
                return false;
            return true;
        }

        private bool HasClearLineOfSight(Camera cam, Transform targetRoot, Vector3 aimPos)
        {
            Vector3 origin = cam.transform.position;
            Vector3 toTarget = aimPos - origin;
            float distance = toTarget.magnitude;
            if (distance <= 0.05f)
                return true;

            int count = Physics.RaycastNonAlloc(
                origin,
                toTarget / distance,
                LosHitBuffer,
                distance,
                lineOfSightMask,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < count; i++)
            {
                Collider col = LosHitBuffer[i].collider;
                if (col == null) continue;
                if (col.transform.IsChildOf(owner.transform)) continue;
                if (col.transform.IsChildOf(targetRoot)) continue;
                return false;
            }

            return true;
        }

        private bool IsTargetStillValidForLock(IAimAssistTarget target)
        {
            if (!IsTargetReferenceAlive(target) || target.TargetTransform == null)
                return false;
            if (!target.CanBeTargetedBy(owner, ignoreInvulnerableTargets))
                return false;

            float dist = Vector3.Distance(owner.transform.position, target.TargetTransform.position);
            float effectiveUnlockRange = Mathf.Max(
                MaxUnlockRange,
                lockedAbilityRange,
                pendingRequiredRange > 0f ? pendingRequiredRange + assistRangeBonus : 0f);
            return dist <= effectiveUnlockRange;
        }

        private void EvaluateMidLockSwitch(Camera cam)
        {
            if (midLockSwitchTimer > 0f)
                return;

            GatherScreenCandidates(cam, candidateBuffer);
            if (candidateBuffer.Count <= 1)
                return;

            // Tìm thông số hiện tại của currentTarget trong màn hình; chỉ tự động đổi khi currentTarget
            // cũng đang nằm trong vùng ngắm (tức không phải lúc camera đang quay dở).
            int currentIdx = -1;
            for (int i = 0; i < candidateBuffer.Count; i++)
            {
                if (ReferenceEquals(candidateBuffer[i].Target, currentTarget))
                {
                    currentIdx = i;
                    break;
                }
            }

            if (currentIdx < 0)
                return;

            AimAssistTargetPriority priority = GameSettings.AimAssistPriority;
            CandidateTarget currentInfo = candidateBuffer[currentIdx];
            CandidateTarget? bestOpt = SelectBestCandidate(candidateBuffer, priority);
            if (!bestOpt.HasValue)
                return;

            CandidateTarget best = bestOpt.Value;
            if (ReferenceEquals(best.Target, currentTarget))
                return;

            if (!ShouldSwitchToChallenger(currentInfo, best, priority))
                return;

            midLockSwitchTimer = midLockSwitchCooldown;
            SetLockedTarget(best.Target, resetDuration: false, resetManualPan: false);
        }

        private bool ShouldSwitchToChallenger(
            CandidateTarget current,
            CandidateTarget challenger,
            AimAssistTargetPriority priority)
        {
            switch (priority)
            {
                case AimAssistTargetPriority.LowestHealth:
                    if (challenger.CurrentHealth < current.CurrentHealth)
                        return true;
                    if (challenger.CurrentHealth == current.CurrentHealth)
                        return challenger.ScreenDistanceNormalized + switchScreenCenterMargin < current.ScreenDistanceNormalized;
                    return false;

                case AimAssistTargetPriority.LowestHealthPercent:
                    if (challenger.HealthPercent + switchHealthPercentHysteresis < current.HealthPercent)
                        return true;
                    if (Mathf.Abs(challenger.HealthPercent - current.HealthPercent) <= 0.005f)
                        return challenger.ScreenDistanceNormalized + switchScreenCenterMargin < current.ScreenDistanceNormalized;
                    return false;

                case AimAssistTargetPriority.NearestToPlayer:
                default:
                    if (challenger.WorldDistance + switchDistanceHysteresis < current.WorldDistance)
                        return true;
                    if (Mathf.Abs(challenger.WorldDistance - current.WorldDistance) <= 0.15f)
                        return challenger.ScreenDistanceNormalized + switchScreenCenterMargin < current.ScreenDistanceNormalized;
                    return false;
            }
        }

        private void SetLockedTarget(IAimAssistTarget target, bool resetDuration, bool resetManualPan)
        {
            IAimAssistTarget previous = currentTarget;
            currentTarget = target;

            if (resetDuration)
            {
                lockTimeRemaining = lockDuration;
            }

            if (resetManualPan)
            {
                ThirdPersonOrbitCamera camCtrl = ResolveCameraController();
                if (camCtrl != null)
                    camCtrl.NotifyAimAssistTriggered();
            }

            if (!ReferenceEquals(previous, currentTarget))
            {
                TargetLockChanged?.Invoke(previous, currentTarget);
            }
        }

        private void FaceTargetPlanar(Vector3 targetWorldPos)
        {
            Vector3 toTarget = targetWorldPos - transform.position;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude < 0.0001f)
                return;

            Vector3 planarDir = toTarget.normalized;
            Quaternion lookRot = Quaternion.LookRotation(planarDir, Vector3.up);
            transform.rotation = lookRot;

            if (championAimFacingReceiver == null && (!searchedAimFacingReceiver || !Application.isPlaying))
            {
                searchedAimFacingReceiver = true;
                championAimFacingReceiver = GetComponent<IChampionAimFacingReceiver>();
            }

            if (championAimFacingReceiver != null)
            {
                championAimFacingReceiver.SetAimAssistFacing(planarDir);
            }
            else if (hsinMovement != null)
            {
                hsinMovement.SetAimAssistFacing(planarDir);
            }
        }

        private void UpdateLockIndicator(float deltaTime, Camera overrideCamera = null)
        {
            if (!IsLocked || currentTarget == null)
            {
                if (lockIndicator != null && lockIndicator.IsVisible)
                    lockIndicator.Hide();
                return;
            }

            if (lockIndicator == null)
            {
                var indicatorGo = new GameObject($"AimAssistIndicator_{name}");
                lockIndicator = indicatorGo.AddComponent<AimAssistLockIndicator>();
            }

            lockIndicator.Configure(indicatorStyle, indicatorColor, pillarMaxAlpha);
            float normalizedRemaining = lockDuration > 0f ? Mathf.Clamp01(lockTimeRemaining / lockDuration) : 1f;
            Camera cam = overrideCamera != null ? overrideCamera : ResolveCamera();
            lockIndicator.ShowAndUpdate(currentTarget, cam, normalizedRemaining, deltaTime);
        }

        private void UpdateTargetedSkillPreviewVisual(float deltaTime, Camera overrideCamera = null)
        {
            IAimAssistTarget target = PreviewTarget;
            if (!isPreviewingTargetedSkill || target == null)
            {
                if (previewPointer != null && previewPointer.IsVisible)
                    previewPointer.Hide();
                return;
            }

            if (previewPointer == null)
            {
                var pointerGo = new GameObject($"TargetedSkillPreviewPointer_{name}");
                previewPointer = pointerGo.AddComponent<TargetedSkillPreviewPointer>();
            }

            previewPointer.Configure(targetedSkillPreviewColor);
            Camera cam = overrideCamera != null ? overrideCamera : ResolveCamera();
            previewPointer.ShowAndUpdate(target, cam, deltaTime);
        }

        private Camera ResolveCamera()
        {
            if (cachedCamera != null && cachedCamera.isActiveAndEnabled)
                return cachedCamera;

            ThirdPersonOrbitCamera camCtrl = ResolveCameraController();
            if (camCtrl != null)
            {
                cachedCamera = camCtrl.GetComponent<Camera>();
                if (cachedCamera != null)
                    return cachedCamera;
            }

            cachedCamera = Camera.main;
            return cachedCamera;
        }

        private ThirdPersonOrbitCamera ResolveCameraController()
        {
            if (cachedCameraController != null && cachedCameraController.isActiveAndEnabled)
                return cachedCameraController;

            if (Application.isPlaying && Time.unscaledTime < nextCameraControllerLookupTime)
                return null;
            nextCameraControllerLookupTime = Time.unscaledTime + 1.0f;

            Camera mainCam = Camera.main;
            if (mainCam != null)
                cachedCameraController = mainCam.GetComponent<ThirdPersonOrbitCamera>();

            if (cachedCameraController == null)
                cachedCameraController = FindAnyObjectByType<ThirdPersonOrbitCamera>();

            return cachedCameraController;
        }
    }
}
