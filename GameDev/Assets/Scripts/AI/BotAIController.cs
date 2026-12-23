using System.Collections.Generic;
using Game.Entity.Player;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace Game.AI
{
    public enum BotAIState
    {
        Idle = 0,
        MoveToBanner = 1,
        CaptureBanner = 2,
        ChaseEnemy = 3,
        AttackEnemy = 4
    }

    /// <summary>
    /// AI dùng chung cho MỌI bot / MỌI tướng (không phụ thuộc vào lớp cụ thể của bất kỳ tướng nào):
    /// 1. Nếu trong bán kính 50m có mục tiêu đối địch còn sống -> di chuyển áp sát và ủy quyền tấn công
    ///    toàn bộ tài nguyên/chiêu thức cho <see cref="IBotCombatController"/> của tướng đó (hoặc đánh thường mặc định nếu tướng chưa có script chiến đấu riêng).
    /// 2. Nếu trong bán kính 50m không có mục tiêu đối địch nào -> chạy đến cờ (Banner) gần nhất chưa bị chiếm
    ///    (Neutral) hoặc đang thuộc đội đối địch để chiếm cờ.
    /// 3. Điều khiển di chuyển qua giao diện chung <see cref="IBotLocomotionDriver"/> kèm tránh vật cản nhẹ (0 GC) và tự gỡ kẹt địa hình.
    /// </summary>
    [DefaultExecutionOrder(-150)] // Chạy trước các controller di chuyển (-100) trong cùng 1 frame
    [DisallowMultipleComponent]
    [RequireComponent(typeof(PlayerEntity))]
    public sealed class BotAIController : MonoBehaviour
    {
        [Header("Phát hiện mục tiêu & Chiếm cờ")]
        [Tooltip("Bán kính phát hiện mục tiêu đối địch (m). Mặc định 50m.")]
        [SerializeField, Min(1f)] private float enemyDetectionRadius = 50f;
        [Tooltip("Khoảng đệm (m) tránh đổi mục tiêu liên tục khi 2 địch ở khoảng cách gần bằng nhau.")]
        [SerializeField, Min(0f)] private float targetSwitchHysteresis = 2.0f;
        [Tooltip("Khoảng đệm (m) tránh đổi cờ liên tục khi 2 cờ cách gần bằng nhau.")]
        [SerializeField, Min(0f)] private float bannerSwitchHysteresis = 2.5f;
        [Tooltip("Chu kỳ quét lại danh sách địch & cờ (giây). Vẫn cập nhật tức thời nếu mục tiêu chết hoặc cờ đã chiếm xong.")]
        [SerializeField, Min(0.02f)] private float decisionInterval = 0.15f;
        [Tooltip("Khi đội đã chiếm toàn bộ cờ và không có địch trong 50m, bot di chuyển về bảo vệ cờ gần nhất.")]
        [SerializeField] private bool guardNearestOwnedBannerWhenAllCaptured = true;

        [Header("Di chuyển & Né vật cản (không cần NavMesh)")]
        [Tooltip("Khoảng cách tối thiểu để bot chạy nhanh (Sprint) khi di chuyển đến cờ (m).")]
        [SerializeField, Min(0.5f)] private float bannerSprintMinDistance = 5.5f;
        [Tooltip("Khoảng cách tối thiểu để bot chạy nhanh (Sprint) khi đuổi địch (fallback khi tướng chưa có IBotCombatController).")]
        [SerializeField, Min(0.5f)] private float defaultChaseSprintMinDistance = 4.5f;
        [Tooltip("Bật dò vật cản phía trước (đá, vách dốc) để tự né khi chạy.")]
        [SerializeField] private bool enableObstacleAvoidance = true;
        [Tooltip("Tầm dò vật cản phía trước (m).")]
        [SerializeField, Min(0.5f)] private float obstacleProbeDistance = 2.3f;
        [Tooltip("Chu kỳ bắn tia dò vật cản (giây).")]
        [SerializeField, Min(0.02f)] private float obstacleProbeInterval = 0.20f;
        [Tooltip("Độ trễ rải pha khởi động giữa các bot khi vừa vào trận (giây/bot) để tránh 9 bot tung chiêu cùng 1 frame.")]
        [SerializeField, Min(0f)] private float matchStartStaggerStep = 0.14f;
        [Tooltip("Chu kỳ kiểm tra bot có bị kẹt địa hình hay không (giây).")]
        [SerializeField, Min(0.2f)] private float stuckCheckInterval = 0.65f;
        [Tooltip("Quãng đường di chuyển tối thiểu trong một chu kỳ stuckCheckInterval để không bị coi là kẹt (m).")]
        [SerializeField, Min(0.05f)] private float stuckMinMoveDistance = 0.45f;

        private static readonly RaycastHit[] ObstacleHitBuffer = new RaycastHit[8];
        private static readonly float[] SteeringTestAngles = { 35f, -35f, 70f, -70f, 105f, -105f };
        private static readonly Dictionary<EntityId, bool> IgnorableColliderCache = new Dictionary<EntityId, bool>(128);
        private static Scene cachedObstacleScene;
        private static int nextBotSlotSeed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetBotStaticCaches()
        {
            IgnorableColliderCache.Clear();
            cachedObstacleScene = default;
            nextBotSlotSeed = 0;
        }

        private PlayerEntity entity;
        private PlayerStamina stamina;
        private IBotLocomotionDriver[] locomotionDrivers;
        private IBotCombatController combatController;
        private bool driversResolved;
        private bool offsetsInitialized;
        private int botSlotIndex;
        private float startupDelayRemaining;

        private PlayerEntity currentEnemyTarget;
        private BannerCapturePoint currentBannerTarget;
        private BannerCapturePoint currentGuardBanner;
        private BotMovementCommand lastCommand;

        private float decisionTimer;
        private float obstacleProbeTimer;
        private float avoidanceHoldTimer;
        private float unstuckDetourTimer;
        private float avoidanceSideSign = 1f;
        private Vector3 cachedAvoidanceDir;
        private bool hasCachedAvoidanceDir;

        private float stuckCheckTimer;
        private Vector3 lastStuckCheckPosition;
        private bool hasLastStuckCheckPosition;

        private float combatTimeOnTarget;
        private float genericAttackCooldownRemaining;
        private bool initialStaggerPending = true;
        private int obstacleLayerMask;
        private Vector3 bannerStandOffset;

        public BotAIState CurrentState { get; private set; } = BotAIState.Idle;
        public PlayerEntity CurrentEnemyTarget => currentEnemyTarget;
        public BannerCapturePoint CurrentBannerTarget => currentBannerTarget;
        public BotMovementCommand LastCommand => lastCommand;

        public float EnemyDetectionRadius
        {
            get => enemyDetectionRadius;
            set => enemyDetectionRadius = Mathf.Max(0.5f, value);
        }

        public bool EnableObstacleAvoidance
        {
            get => enableObstacleAvoidance;
            set => enableObstacleAvoidance = value;
        }

        private void Awake()
        {
            EnsureReferences();
            BuildObstacleLayerMask();
            InitPerBotOffsets();
        }

        private void OnEnable()
        {
            EnsureReferences();
            if (obstacleLayerMask == 0)
                BuildObstacleLayerMask();
            ResetRuntimeTimers();
        }

        private void OnDisable()
        {
            ClearMovementControl();
            combatController?.OnBotCombatReset();
            currentEnemyTarget = null;
            currentBannerTarget = null;
            currentGuardBanner = null;
            CurrentState = BotAIState.Idle;
        }

        private void Update()
        {
            TickAI(Time.deltaTime);
        }

        /// <summary>
        /// Thực thi một bước ra quyết định AI (hỗ trợ gọi trực tiếp trong EditMode/PlayMode unit test).
        /// </summary>
        public void TickAI(float deltaTime)
        {
            EnsureReferences();
            float dt = Mathf.Max(0f, deltaTime);
            IBotLocomotionDriver driver = ResolveActiveLocomotionDriver();

            if (entity == null || entity.IsLocalPlayer || entity.IsRemoteNetworkPlayer || !entity.isActiveAndEnabled)
            {
                ClearMovementControl();
                combatController?.OnBotCombatReset();
                CurrentState = BotAIState.Idle;
                return;
            }

            if (MatchManager.IsMatchLoading
                || entity.IsSpawnControlLocked
                || (MatchManager.Instance != null && MatchManager.Instance.isGameOver)
                || !entity.IsAlive
                || (driver != null && driver.IsBotDead))
            {
                currentEnemyTarget = null;
                currentBannerTarget = null;
                currentGuardBanner = null;
                combatTimeOnTarget = 0f;
                combatController?.OnBotCombatReset();
                ClearMovementControl();
                CurrentState = BotAIState.Idle;
                return;
            }

            if (genericAttackCooldownRemaining > 0f)
                genericAttackCooldownRemaining = Mathf.Max(0f, genericAttackCooldownRemaining - dt);

            // Rải nhẹ khoảnh khắc bắt đầu hành động giữa các bot khi vừa vào trận (tránh 9 bot đồng loạt nổ chiêu ở đúng frame 1).
            if (startupDelayRemaining > 0f)
            {
                startupDelayRemaining = Mathf.Max(0f, startupDelayRemaining - dt);
                ApplyCommand(driver, default);
                CurrentState = BotAIState.Idle;
                return;
            }

            if (entity.IsStunned)
            {
                ResetStuckTracker();
                ApplyCommand(driver, default);
                CurrentState = currentEnemyTarget != null ? BotAIState.AttackEnemy : BotAIState.Idle;
                return;
            }

            decisionTimer -= dt;
            bool needImmediateRefresh = NeedsImmediateDecisionRefresh();
            if (decisionTimer <= 0f || needImmediateRefresh)
            {
                float stagger = initialStaggerPending ? (botSlotIndex % 5) * 0.02f : 0f;
                initialStaggerPending = false;
                decisionTimer = Mathf.Max(0.02f, decisionInterval) + stagger;
                RefreshTargets();
            }

            BotMovementCommand cmd;
            if (currentEnemyTarget != null)
            {
                combatTimeOnTarget += dt;
                cmd = ComputeCombatCommand(driver, dt);
            }
            else
            {
                if (combatTimeOnTarget > 0f)
                {
                    combatTimeOnTarget = 0f;
                    combatController?.OnBotCombatReset();
                }
                cmd = ComputeBannerObjectiveCommand(driver, dt);
            }

            ApplyCommand(driver, cmd);
        }

        /// <summary>Ép AI đánh giá lại mục tiêu địch và cờ ngay lập tức.</summary>
        public void ForceRefreshTargets()
        {
            EnsureReferences();
            decisionTimer = 0f;
            RefreshTargets();
        }

        /// <summary>Làm mới cache driver di chuyển và combat (gọi nếu gắn thêm component tướng lúc runtime).</summary>
        public void RefreshChampionAdapters()
        {
            driversResolved = false;
            EnsureReferences();
        }

        private void EnsureReferences()
        {
            if (entity == null) entity = GetComponent<PlayerEntity>();
            if (stamina == null) stamina = GetComponent<PlayerStamina>();
            if (obstacleLayerMask == 0) BuildObstacleLayerMask();
            if (!offsetsInitialized) InitPerBotOffsets();
            if (!driversResolved)
            {
                driversResolved = true;
                locomotionDrivers = GetComponents<IBotLocomotionDriver>();
                combatController = GetComponent<IBotCombatController>();
            }
            else if (combatController == null && !Application.isPlaying)
            {
                combatController = GetComponent<IBotCombatController>();
            }
        }

        private IBotLocomotionDriver ResolveActiveLocomotionDriver()
        {
            if ((locomotionDrivers == null || locomotionDrivers.Length == 0) && (!driversResolved || !Application.isPlaying))
            {
                locomotionDrivers = GetComponents<IBotLocomotionDriver>();
            }
            if (locomotionDrivers == null || locomotionDrivers.Length == 0)
                return null;

            for (int i = 0; i < locomotionDrivers.Length; i++)
            {
                IBotLocomotionDriver d = locomotionDrivers[i];
                if (d != null && d.IsBotLocomotionActive)
                    return d;
            }

            return locomotionDrivers[0];
        }

        private void InitPerBotOffsets()
        {
            if (offsetsInitialized) return;
            offsetsInitialized = true;
            botSlotIndex = nextBotSlotSeed++;
            int seed = botSlotIndex;
            float angleRad = ((seed % 12) * 30f) * Mathf.Deg2Rad;
            float radius = 1.45f + (seed % 3) * 0.35f; // 1.45m .. 2.15m (nằm gọn trong vòng 5m, tránh cột cờ ở tâm 0)
            bannerStandOffset = new Vector3(Mathf.Cos(angleRad) * radius, 0f, Mathf.Sin(angleRad) * radius);
            avoidanceSideSign = (seed & 1) == 0 ? 1f : -1f;
        }

        private void ResetRuntimeTimers()
        {
            if (!offsetsInitialized) InitPerBotOffsets();
            decisionTimer = 0f;
            obstacleProbeTimer = Application.isPlaying ? (botSlotIndex % 5) * 0.04f : 0f;
            startupDelayRemaining = Application.isPlaying ? (0.20f + (botSlotIndex % 10) * matchStartStaggerStep) : 0f;
            initialStaggerPending = true;
            avoidanceHoldTimer = 0f;
            unstuckDetourTimer = 0f;
            hasCachedAvoidanceDir = false;
            combatTimeOnTarget = 0f;
            combatController?.OnBotCombatReset();
            ResetStuckTracker();
        }

        private void ResetStuckTracker()
        {
            stuckCheckTimer = 0f;
            hasLastStuckCheckPosition = false;
        }

        private bool NeedsImmediateDecisionRefresh()
        {
            if (currentEnemyTarget != null)
            {
                if (!IsValidHostileInRange(currentEnemyTarget, enemyDetectionRadius))
                    return true;
            }

            if (currentBannerTarget != null)
            {
                if (!currentBannerTarget.isActiveAndEnabled
                    || !currentBannerTarget.gameObject.activeInHierarchy
                    || !currentBannerTarget.IsCapturableByTeam(entity.TeamId))
                {
                    return true;
                }
            }

            return false;
        }

        private void RefreshTargets()
        {
            PlayerEntity previousEnemy = currentEnemyTarget;
            currentEnemyTarget = SelectHostileTarget();

            if (currentEnemyTarget != previousEnemy)
            {
                combatTimeOnTarget = 0f;
                combatController?.OnBotTargetChanged(currentEnemyTarget);
                ResetStuckTracker();
            }

            if (currentEnemyTarget != null)
            {
                currentBannerTarget = null;
                currentGuardBanner = null;
                return;
            }

            currentBannerTarget = SelectNearestCapturableBanner();
            currentGuardBanner = currentBannerTarget == null && guardNearestOwnedBannerWhenAllCaptured
                ? SelectNearestOwnedBanner()
                : null;
        }

        private bool IsValidHostileInRange(PlayerEntity candidate, float maxRadius)
        {
            if (candidate == null || candidate == entity)
                return false;
            if (!candidate.isActiveAndEnabled || !candidate.gameObject.activeInHierarchy || !candidate.IsAlive)
                return false;
            if (!candidate.IsHostileTo(entity))
                return false;

            float radiusSqr = maxRadius * maxRadius;
            return (candidate.transform.position - transform.position).sqrMagnitude <= radiusSqr;
        }

        private PlayerEntity SelectHostileTarget()
        {
            Vector3 myPos = transform.position;
            float radiusSqr = enemyDetectionRadius * enemyDetectionRadius;

            PlayerEntity bestVulnerable = null;
            float bestVulnerableSqr = float.MaxValue;

            PlayerEntity bestInvulnerable = null;
            float bestInvulnerableSqr = float.MaxValue;

            IReadOnlyList<PlayerEntity> entities = PlayerEntity.AllActiveEntities;
            for (int i = 0; i < entities.Count; i++)
            {
                PlayerEntity candidate = entities[i];
                if (candidate == null || candidate == entity)
                    continue;
                if (!candidate.isActiveAndEnabled || !candidate.gameObject.activeInHierarchy || !candidate.IsAlive)
                    continue;
                if (!candidate.IsHostileTo(entity))
                    continue;

                float sqrDist = (candidate.transform.position - myPos).sqrMagnitude;
                if (sqrDist > radiusSqr)
                    continue;

                if (!candidate.IsInvulnerable)
                {
                    if (sqrDist < bestVulnerableSqr)
                    {
                        bestVulnerableSqr = sqrDist;
                        bestVulnerable = candidate;
                    }
                }
                else
                {
                    if (sqrDist < bestInvulnerableSqr)
                    {
                        bestInvulnerableSqr = sqrDist;
                        bestInvulnerable = candidate;
                    }
                }
            }

            // Giữ mục tiêu hiện tại nếu vẫn hợp lệ, không bất tử và chưa có mục tiêu khác gần hơn rõ rệt.
            if (bestVulnerable != null
                && currentEnemyTarget != null
                && currentEnemyTarget != bestVulnerable
                && !currentEnemyTarget.IsInvulnerable
                && IsValidHostileInRange(currentEnemyTarget, enemyDetectionRadius))
            {
                float currentDist = Vector3.Distance(myPos, currentEnemyTarget.transform.position);
                float bestDist = Mathf.Sqrt(bestVulnerableSqr);
                if (bestDist + targetSwitchHysteresis >= currentDist)
                    return currentEnemyTarget;
            }

            return bestVulnerable != null ? bestVulnerable : bestInvulnerable;
        }

        private BannerCapturePoint SelectNearestCapturableBanner()
        {
            IReadOnlyList<BannerCapturePoint> banners = ResolveBannerList();
            if (banners == null || banners.Count == 0)
                return null;

            Vector3 myPos = transform.position;
            int myTeamId = entity.TeamId;
            BannerCapturePoint best = null;
            float bestPlanarSqr = float.MaxValue;

            for (int i = 0; i < banners.Count; i++)
            {
                BannerCapturePoint banner = banners[i];
                if (banner == null || !banner.isActiveAndEnabled || !banner.gameObject.activeInHierarchy)
                    continue;
                if (!banner.IsCapturableByTeam(myTeamId))
                    continue;

                float sqrDist = PlanarSqrDistance(myPos, banner.transform.position);
                if (sqrDist < bestPlanarSqr)
                {
                    bestPlanarSqr = sqrDist;
                    best = banner;
                }
            }

            if (best != null
                && currentBannerTarget != null
                && currentBannerTarget != best
                && currentBannerTarget.isActiveAndEnabled
                && currentBannerTarget.gameObject.activeInHierarchy
                && currentBannerTarget.IsCapturableByTeam(myTeamId))
            {
                float curDist = Mathf.Sqrt(PlanarSqrDistance(myPos, currentBannerTarget.transform.position));
                float bestDist = Mathf.Sqrt(bestPlanarSqr);
                if (bestDist + bannerSwitchHysteresis >= curDist)
                    return currentBannerTarget;
            }

            return best;
        }

        private BannerCapturePoint SelectNearestOwnedBanner()
        {
            IReadOnlyList<BannerCapturePoint> banners = ResolveBannerList();
            if (banners == null || banners.Count == 0)
                return null;

            BannerCapturePoint.Team ownTeam = BannerCapturePoint.TeamFromId(entity.TeamId);
            if (ownTeam == BannerCapturePoint.Team.Neutral)
                return null;

            Vector3 myPos = transform.position;
            BannerCapturePoint best = null;
            float bestPlanarSqr = float.MaxValue;

            for (int i = 0; i < banners.Count; i++)
            {
                BannerCapturePoint banner = banners[i];
                if (banner == null || !banner.isActiveAndEnabled || !banner.gameObject.activeInHierarchy)
                    continue;
                if (banner.ownerTeam != ownTeam)
                    continue;

                float sqrDist = PlanarSqrDistance(myPos, banner.transform.position);
                if (sqrDist < bestPlanarSqr)
                {
                    bestPlanarSqr = sqrDist;
                    best = banner;
                }
            }

            return best;
        }

        private static IReadOnlyList<BannerCapturePoint> ResolveBannerList()
        {
            IReadOnlyList<BannerCapturePoint> active = BannerCapturePoint.AllActiveBanners;
            if (active != null && active.Count > 0)
                return active;

            if (MatchManager.Instance != null && MatchManager.Instance.ManagedBanners.Count > 0)
                return MatchManager.Instance.ManagedBanners;

            return active;
        }

        // ═════════════════════════ Hành vi 1: Chạy đến & chiếm cờ ═════════════════════════
        private BotMovementCommand ComputeBannerObjectiveCommand(IBotLocomotionDriver driver, float dt)
        {
            var cmd = new BotMovementCommand();
            BannerCapturePoint destinationBanner = currentBannerTarget != null ? currentBannerTarget : currentGuardBanner;
            if (destinationBanner == null)
            {
                CurrentState = BotAIState.Idle;
                ResetStuckTracker();
                return cmd;
            }

            bool isCapturingObjective = currentBannerTarget != null;
            Vector3 bannerCenter = destinationBanner.GetGroundCenterPosition();
            float safeCaptureRadius = Mathf.Max(1.0f, destinationBanner.captureRadius);
            float maxOffset = Mathf.Clamp(safeCaptureRadius * 0.48f, 0.4f, 2.3f);
            Vector3 clampedOffset = Vector3.ClampMagnitude(bannerStandOffset, maxOffset);
            Vector3 standTarget = bannerCenter + clampedOffset;

            Vector3 myPos = transform.position;
            Vector3 toCenter = bannerCenter - myPos;
            toCenter.y = 0f;
            float distToCenter = toCenter.magnitude;

            Vector3 toStandPoint = standTarget - myPos;
            toStandPoint.y = 0f;
            float distToStandPoint = toStandPoint.magnitude;

            // Đã đứng chắc chắn trong vòng chiếm cờ -> dừng lại chờ chiếm xong (tránh va vào cột cờ giữa tâm).
            float arriveRadius = Mathf.Clamp(safeCaptureRadius * 0.60f, 1.0f, 3.0f);
            bool insideCaptureZone = distToCenter <= arriveRadius || (distToCenter <= safeCaptureRadius * 0.80f && distToStandPoint <= 0.85f);

            if (insideCaptureZone)
            {
                CurrentState = isCapturingObjective ? BotAIState.CaptureBanner : BotAIState.Idle;
                ResetStuckTracker();
                return cmd;
            }

            Vector3 desiredDir = distToStandPoint > 0.1f
                ? (toStandPoint / distToStandPoint)
                : (distToCenter > 0.001f ? toCenter / distToCenter : transform.forward);

            bool isSwimming = driver != null && driver.IsBotSwimming;
            Vector3 moveDir = ComputeSteeredDirection(driver, desiredDir, dt, out bool jumpToUnstuck);

            cmd.WorldMoveDirection = moveDir;
            cmd.Sprint = isSwimming || distToCenter > bannerSprintMinDistance;
            cmd.JumpPressed = jumpToUnstuck && !isSwimming;
            CurrentState = isCapturingObjective ? BotAIState.MoveToBanner : BotAIState.Idle;
            return cmd;
        }

        // ═════════════════════════ Hành vi 2: Áp sát & ủy quyền chiến đấu cho từng tướng ═════════════════════════
        private BotMovementCommand ComputeCombatCommand(IBotLocomotionDriver driver, float dt)
        {
            var cmd = new BotMovementCommand();
            Vector3 planarDelta = currentEnemyTarget.transform.position - transform.position;
            planarDelta.y = 0f;
            float planarDist = planarDelta.magnitude;
            Vector3 dirToTarget = planarDist > 0.001f ? (planarDelta / planarDist) : transform.forward;
            bool isSwimming = driver != null && driver.IsBotSwimming;

            BotCombatDirective directive;
            bool isAttacking;

            if (combatController != null)
            {
                isAttacking = combatController.UpdateBotCombat(currentEnemyTarget, dt, combatTimeOnTarget, out directive);
            }
            else
            {
                isAttacking = UpdateDefaultGenericCombat(currentEnemyTarget, planarDist, dirToTarget, isSwimming, out directive);
            }

            CurrentState = isAttacking ? BotAIState.AttackEnemy : BotAIState.ChaseEnemy;
            cmd.HasFacingOverride = directive.HasFacingOverride;
            cmd.FacingDirection = directive.FacingDirection;

            if (directive.PauseStuckDetection)
            {
                ResetStuckTracker();
            }

            if (directive.WantsMoveToTarget)
            {
                Vector3 moveDir = ComputeSteeredDirection(driver, dirToTarget, dt, out bool jumpToUnstuck);
                cmd.WorldMoveDirection = moveDir;
                cmd.Sprint = isSwimming || directive.PreferSprint;
                cmd.JumpPressed = jumpToUnstuck && !isSwimming;
            }

            return cmd;
        }

        /// <summary>
        /// Fallback cho tướng mới chưa cài IBotCombatController: tự chạy áp sát tầm đánh và gây sát thương thường theo chỉ số JSON.
        /// </summary>
        private bool UpdateDefaultGenericCombat(
            PlayerEntity target,
            float planarDist,
            Vector3 dirToTarget,
            bool isSwimming,
            out BotCombatDirective directive)
        {
            directive = default;
            if (isSwimming)
            {
                directive.WantsMoveToTarget = true;
                directive.PreferSprint = true;
                return false;
            }

            float attackRange = Mathf.Max(1.0f, entity.AttackRange);
            float verticalGap = Mathf.Abs(target.transform.position.y - transform.position.y);
            bool targetVulnerable = !target.IsInvulnerable;

            if (targetVulnerable && planarDist <= attackRange && verticalGap <= 2.2f)
            {
                directive.PauseStuckDetection = true;
                directive.HasFacingOverride = true;
                directive.FacingDirection = dirToTarget;
                TryPerformGenericBasicAttack(target);
                return true;
            }

            if (!targetVulnerable && planarDist <= Mathf.Max(2.2f, attackRange))
            {
                directive.PauseStuckDetection = true;
                directive.HasFacingOverride = true;
                directive.FacingDirection = dirToTarget;
                return false;
            }

            directive.WantsMoveToTarget = true;
            directive.PreferSprint = planarDist > defaultChaseSprintMinDistance;
            return false;
        }

        private void TryPerformGenericBasicAttack(PlayerEntity target)
        {
            if (target == null || !target.IsAlive || target.IsInvulnerable || genericAttackCooldownRemaining > 0f)
                return;

            int rawDamage = Mathf.Max(0, entity.Stats.ad);
            if (rawDamage > 0)
            {
                target.ApplyDamage(rawDamage, entity, "BasicAttack", PlayerDamageType.Physical, hitPosition: target.GetAimWorldPosition());
            }

            float atkSpeed = Mathf.Max(0.1f, entity.Stats.attackSpeed);
            genericAttackCooldownRemaining = 1.0f / atkSpeed;
        }

        // ═════════════════════════ Tránh vật cản & gỡ kẹt nhẹ (0 GC) ═════════════════════════
        private Vector3 ComputeSteeredDirection(IBotLocomotionDriver driver, Vector3 desiredDir, float dt, out bool jumpPressed)
        {
            jumpPressed = false;
            desiredDir.y = 0f;
            if (desiredDir.sqrMagnitude < 0.0001f)
            {
                ResetStuckTracker();
                return Vector3.zero;
            }
            desiredDir.Normalize();

            if (!enableObstacleAvoidance)
                return desiredDir;

            // 1. Theo dõi tiến độ di chuyển để phát hiện kẹt vào đá/vách dốc
            UpdateStuckDetection(driver, dt, ref jumpPressed);

            if (unstuckDetourTimer > 0f)
            {
                unstuckDetourTimer = Mathf.Max(0f, unstuckDetourTimer - dt);
                return RotatePlanar(desiredDir, avoidanceSideSign * 80f);
            }

            // 2. Bắn tia dò vật cản theo chu kỳ nhỏ để né tảng đá/vật cản đứng chắn trước mặt
            obstacleProbeTimer -= dt;
            if (avoidanceHoldTimer > 0f)
                avoidanceHoldTimer = Mathf.Max(0f, avoidanceHoldTimer - dt);

            if (obstacleProbeTimer <= 0f)
            {
                float probeInterval = Mathf.Max(0.02f, obstacleProbeInterval);
                // Bot ở xa (> 60m so với local player) giảm một nửa tần suất SphereCast PhysX để nhẹ CPU khi 9 bot chạy đồng thời.
                if (Application.isPlaying && !EntityStreamingManager.IsEntityWithinClothRadius(entity))
                    probeInterval = Mathf.Max(probeInterval, 0.30f);

                obstacleProbeTimer = probeInterval;
                if (IsDirectionBlockedByObstacle(desiredDir))
                {
                    Vector3 clearDir = FindOpenSteeringDirection(desiredDir);
                    cachedAvoidanceDir = clearDir;
                    hasCachedAvoidanceDir = true;
                    avoidanceHoldTimer = 0.35f;
                }
                else if (avoidanceHoldTimer <= 0f)
                {
                    hasCachedAvoidanceDir = false;
                }
            }

            if (hasCachedAvoidanceDir && avoidanceHoldTimer > 0f)
                return cachedAvoidanceDir;

            return desiredDir;
        }

        private void UpdateStuckDetection(IBotLocomotionDriver driver, float dt, ref bool jumpPressed)
        {
            if (driver != null && driver.IsBotMovementTemporarilyPaused)
            {
                ResetStuckTracker();
                return;
            }

            if (!hasLastStuckCheckPosition)
            {
                lastStuckCheckPosition = transform.position;
                hasLastStuckCheckPosition = true;
                stuckCheckTimer = 0f;
                return;
            }

            stuckCheckTimer += dt;
            if (stuckCheckTimer < stuckCheckInterval)
                return;

            float movedSqr = PlanarSqrDistance(transform.position, lastStuckCheckPosition);
            lastStuckCheckPosition = transform.position;
            stuckCheckTimer = 0f;

            if (movedSqr < stuckMinMoveDistance * stuckMinMoveDistance)
            {
                avoidanceSideSign = -avoidanceSideSign;
                unstuckDetourTimer = 0.95f;
                hasCachedAvoidanceDir = false;
                jumpPressed = true;
            }
        }

        private Vector3 FindOpenSteeringDirection(Vector3 desiredDir)
        {
            for (int i = 0; i < SteeringTestAngles.Length; i++)
            {
                float signedAngle = SteeringTestAngles[i] * avoidanceSideSign;
                Vector3 candidate = RotatePlanar(desiredDir, signedAngle);
                if (!IsDirectionBlockedByObstacle(candidate))
                {
                    if (signedAngle < 0f) avoidanceSideSign = -1f;
                    else if (signedAngle > 0f) avoidanceSideSign = 1f;
                    return candidate;
                }
            }

            return RotatePlanar(desiredDir, avoidanceSideSign * 95f);
        }

        private bool IsDirectionBlockedByObstacle(Vector3 planarDir)
        {
            Vector3 origin = transform.position + Vector3.up * 0.95f;
            int hitCount = Physics.SphereCastNonAlloc(
                origin,
                0.30f,
                planarDir,
                ObstacleHitBuffer,
                obstacleProbeDistance,
                obstacleLayerMask,
                QueryTriggerInteraction.Ignore);

            if (hitCount <= 0)
                return false;

            Scene currentScene = gameObject.scene;
            if (currentScene != cachedObstacleScene)
            {
                IgnorableColliderCache.Clear();
                cachedObstacleScene = currentScene;
            }

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = ObstacleHitBuffer[i];
                Collider col = hit.collider;
                if (col == null) continue;
                if (col.transform == transform || col.transform.IsChildOf(transform)) continue;
                if (hit.normal.y >= 0.55f) continue; // Mặt đất/dốc đi bộ được không phải vật cản
                if (PlayerEntity.TryGetEntityByCollider(col, out _)) continue;

                if (Application.isPlaying)
                {
                    EntityId colId = col.GetEntityId();
                    if (IgnorableColliderCache.TryGetValue(colId, out bool isIgnorable))
                    {
                        if (isIgnorable) continue;
                        return true;
                    }

                    bool isPlayer = !(col is TerrainCollider || col.gameObject.isStatic)
                        && col.GetComponentInParent<PlayerEntity>() != null;
                    if (isPlayer) continue;

                    bool ignorable = col.GetComponentInParent<BannerCapturePoint>() != null
                        || col.GetComponentInParent<WaterSurface>() != null;
                    if (IgnorableColliderCache.Count < 512)
                        IgnorableColliderCache[colId] = ignorable;
                    if (ignorable) continue;
                    return true;
                }

                if (col.GetComponentInParent<PlayerEntity>() != null) continue;
                if (col.GetComponentInParent<BannerCapturePoint>() != null) continue;
                if (col.GetComponentInParent<WaterSurface>() != null) continue;
                return true;
            }

            return false;
        }

        private void BuildObstacleLayerMask()
        {
            int mask = Physics.DefaultRaycastLayers;
            mask &= ~(1 << 2); // Ignore Raycast
            mask &= ~(1 << 4); // Water
            mask &= ~(1 << 5); // UI
            ExcludeNamedLayer(ref mask, "Suimono_Water");
            ExcludeNamedLayer(ref mask, "Suimono_Depth");
            ExcludeNamedLayer(ref mask, "Suimono_Screen");
            obstacleLayerMask = mask;
        }

        private static void ExcludeNamedLayer(ref int mask, string layerName)
        {
            int layer = LayerMask.NameToLayer(layerName);
            if (layer >= 0 && layer < 32)
                mask &= ~(1 << layer);
        }

        private void ApplyCommand(IBotLocomotionDriver driver, BotMovementCommand command)
        {
            if (stamina != null && stamina.IsSystemActive)
            {
                if (stamina.IsExhausted)
                {
                    command.Sprint = false;
                    command.Walk = true;
                }
                else if (!stamina.CanSprint)
                {
                    command.Sprint = false;
                }
            }

            lastCommand = command;
            driver?.SetBotMovementCommand(command);
        }

        private void ClearMovementControl()
        {
            lastCommand = default;
            if (locomotionDrivers == null) return;
            for (int i = 0; i < locomotionDrivers.Length; i++)
            {
                locomotionDrivers[i]?.ClearBotMovementCommand();
            }
        }

        private static float PlanarSqrDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return dx * dx + dz * dz;
        }

        private static Vector3 RotatePlanar(Vector3 dir, float degrees)
        {
            float rad = degrees * Mathf.Deg2Rad;
            float cos = Mathf.Cos(rad);
            float sin = Mathf.Sin(rad);
            return new Vector3(dir.x * cos + dir.z * sin, 0f, -dir.x * sin + dir.z * cos).normalized;
        }
    }
}
