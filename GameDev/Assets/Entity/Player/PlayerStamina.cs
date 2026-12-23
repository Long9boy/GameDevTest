using System;
using UnityEngine;

namespace Game.Entity.Player
{
    /// <summary>
    /// Hệ thống thể lực (Stamina) dùng chung cho cả người chơi và Bot:
    /// - Giữ Shift chạy nhanh tiêu hao thể lực liên tục.
    /// - Nếu thể lực tụt về 0: rơi vào trạng thái Walk bắt buộc trong 3 giây (exhaustedWalkDuration),
    ///   hết 3 giây mới bắt đầu hồi thể lực từ từ trở lại, và khóa cả Shift lẫn Chuột phải (Dash)
    ///   cho đến khi thể lực hồi ĐẦY 100%.
    /// - Chuột phải (Dash): lướt nhanh về phía trước bằng animation chạy nhanh (Run-Hash) tốc độ cao hơn,
    ///   cooldown 1.5 giây, tiêu hao lượng lớn thể lực.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(PlayerEntity))]
    public sealed class PlayerStamina : MonoBehaviour
    {
        [Header("Chỉ số thể lực")]
        [SerializeField, Min(1f)] private float maxStamina = 200f;
        [SerializeField, Min(0.1f)] private float sprintDrainPerSecond = 20f;
        [SerializeField, Min(0.1f)] private float regenRatePerSecond = 28f;
        [SerializeField, Min(0f)] private float regenDelayAfterUse = 0.5f;
        [SerializeField, Min(0.1f)] private float exhaustedWalkDuration = 3.0f;

        [Header("Lướt nhanh (Chuột phải / Dash)")]
        [SerializeField, Min(1f)] private float dashStaminaCost = 40f;
        [SerializeField, Min(0.1f)] private float dashCooldown = 1.5f;
        [SerializeField, Min(0.05f)] private float dashDuration = 0.28f;
        [SerializeField, Min(1.05f)] private float dashSpeedMultiplier = 2.0f;
        [SerializeField, Min(1.05f)] private float dashAnimSpeedMultiplier = 1.85f;

        [Header("Trạng thái vận hành")]
        [SerializeField] private bool applyOnlyToLocalPlayer = false;

        private PlayerEntity owner;
        private float currentStamina;
        private float exhaustedRemaining;
        private bool waitingForFullRecovery;
        private float regenDelayRemaining;
        private float dashCooldownRemaining;
        private float dashTimeRemaining;
        private Vector3 dashDirection = Vector3.forward;
        private bool pendingExhaustionAfterDash;
        private float timeSinceLastInteraction = 999f;
        private bool initialized;

        public float MaxStamina => maxStamina;
        public float CurrentStamina
        {
            get
            {
                EnsureInitialized();
                return currentStamina;
            }
        }
        public float StaminaPercent => maxStamina > 0f ? Mathf.Clamp01(CurrentStamina / maxStamina) : 1f;
        public float RegenRatePerSecond => regenRatePerSecond;
        public bool IsExhausted => exhaustedRemaining > 0f;
        public float ExhaustedTimeRemaining => Mathf.Max(0f, exhaustedRemaining);
        public bool IsWaitingForFullRecovery => waitingForFullRecovery;
        public float FullRecoveryTotalDuration => exhaustedWalkDuration + (maxStamina / Mathf.Max(0.1f, regenRatePerSecond));
        public float FullRecoveryTimeRemaining =>
            !waitingForFullRecovery
                ? 0f
                : ExhaustedTimeRemaining + Mathf.Max(0f, maxStamina - CurrentStamina) / Mathf.Max(0.1f, regenRatePerSecond);
        public bool IsDashing => dashTimeRemaining > 0f;
        public float DashTimeRemaining => Mathf.Max(0f, dashTimeRemaining);
        public float DashDuration => dashDuration;
        public float DashCooldown => dashCooldown;
        public float DashCooldownRemaining => Mathf.Max(0f, dashCooldownRemaining);
        public float DashCooldownProgress => dashCooldown > 0f ? Mathf.Clamp01(1f - dashCooldownRemaining / dashCooldown) : 1f;
        public Vector3 DashDirection => dashDirection;
        public float DashSpeedMultiplier => dashSpeedMultiplier;
        public float DashAnimSpeedMultiplier => dashAnimSpeedMultiplier;
        public float DashStaminaCost => dashStaminaCost;
        public float ExhaustedWalkDuration => exhaustedWalkDuration;
        public float TimeSinceLastInteraction => timeSinceLastInteraction;

        public bool IsSystemActive =>
            (owner == null || !owner.IsRemoteNetworkPlayer)
            && (!applyOnlyToLocalPlayer || (owner != null && owner.IsLocalPlayer));

        public bool CanSprint =>
            !IsSystemActive
            || (!IsExhausted && !waitingForFullRecovery && CurrentStamina > 0.01f);

        public bool CanDash =>
            !IsExhausted
            && !waitingForFullRecovery
            && !IsDashing
            && dashCooldownRemaining <= 0f
            && CurrentStamina >= dashStaminaCost;

        public event Action<PlayerStamina, Vector3> DashStarted;
        public event Action<PlayerStamina> ExhaustedStarted;

        private void Awake()
        {
            owner = GetComponent<PlayerEntity>();
            EnsureInitialized();
        }

        private void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            if (owner == null) owner = GetComponent<PlayerEntity>();
            currentStamina = Mathf.Max(1f, maxStamina);
            timeSinceLastInteraction = 999f;
        }

        public void SetApplyOnlyToLocalPlayerForTest(bool value)
        {
            applyOnlyToLocalPlayer = value;
        }

        public void ResetFull()
        {
            EnsureInitialized();
            currentStamina = maxStamina;
            exhaustedRemaining = 0f;
            waitingForFullRecovery = false;
            regenDelayRemaining = 0f;
            dashCooldownRemaining = 0f;
            dashTimeRemaining = 0f;
            pendingExhaustionAfterDash = false;
            timeSinceLastInteraction = 999f;
        }

        public void CancelDash()
        {
            dashTimeRemaining = 0f;
            if (pendingExhaustionAfterDash)
            {
                pendingExhaustionAfterDash = false;
                TriggerExhaustion();
            }
        }

        /// <summary>
        /// Thử kích hoạt lướt nhanh (Dash) bằng chuột phải.
        /// </summary>
        public bool TryStartDash(Vector3 desiredDirection, out Vector3 resolvedDirection)
        {
            EnsureInitialized();
            resolvedDirection = desiredDirection;
            resolvedDirection.y = 0f;
            if (resolvedDirection.sqrMagnitude < 0.0001f)
            {
                resolvedDirection = transform.forward;
                resolvedDirection.y = 0f;
                if (resolvedDirection.sqrMagnitude < 0.0001f)
                    resolvedDirection = Vector3.forward;
            }
            resolvedDirection.Normalize();

            if (!IsSystemActive)
            {
                // Khi test hoặc tắt hệ thống thể lực cho bot vẫn tôn trọng cooldown cơ bản.
                if (IsDashing || dashCooldownRemaining > 0f)
                    return false;
                dashDirection = resolvedDirection;
                dashTimeRemaining = dashDuration;
                dashCooldownRemaining = dashCooldown;
                DashStarted?.Invoke(this, dashDirection);
                return true;
            }

            if (IsExhausted || waitingForFullRecovery || IsDashing || dashCooldownRemaining > 0f)
            {
                // Ghi nhận tương tác để thanh vòng cung hiện lên báo cho người chơi
                timeSinceLastInteraction = 0f;
                return false;
            }

            if (currentStamina < dashStaminaCost)
            {
                timeSinceLastInteraction = 0f;
                return false;
            }

            currentStamina = Mathf.Max(0f, currentStamina - dashStaminaCost);
            dashDirection = resolvedDirection;
            dashTimeRemaining = dashDuration;
            dashCooldownRemaining = dashCooldown;
            regenDelayRemaining = regenDelayAfterUse;
            timeSinceLastInteraction = 0f;

            if (currentStamina <= 0.001f)
            {
                currentStamina = 0f;
                pendingExhaustionAfterDash = true;
            }

            DashStarted?.Invoke(this, dashDirection);
            return true;
        }

        /// <summary>
        /// Cập nhật tiêu hao/hồi thể lực, thời gian phạt đi bộ 3s và thời lượng Dash mỗi frame.
        /// </summary>
        public void Tick(float deltaTime, bool isActivelySprinting)
        {
            EnsureInitialized();
            float dt = Mathf.Max(0f, deltaTime);

            if (dashCooldownRemaining > 0f)
                dashCooldownRemaining = Mathf.Max(0f, dashCooldownRemaining - dt);

            if (dashTimeRemaining > 0f)
            {
                dashTimeRemaining = Mathf.Max(0f, dashTimeRemaining - dt);
                timeSinceLastInteraction = 0f;
                if (dashTimeRemaining <= 0f && pendingExhaustionAfterDash)
                {
                    pendingExhaustionAfterDash = false;
                    TriggerExhaustion();
                }
                return;
            }

            if (!IsSystemActive)
            {
                currentStamina = maxStamina;
                exhaustedRemaining = 0f;
                waitingForFullRecovery = false;
                return;
            }

            // Đang trong 3 giây kiệt sức -> ép Walk, không hồi thể lực cho tới khi hết 3 giây.
            if (exhaustedRemaining > 0f)
            {
                timeSinceLastInteraction = 0f;
                exhaustedRemaining = Mathf.Max(0f, exhaustedRemaining - dt);
                if (exhaustedRemaining <= 0f)
                {
                    // Hết 3 giây phạt Walk -> bắt đầu hồi thể lực từ từ ngay (vẫn khóa Shift/Dash cho đến khi đầy 100%)
                    regenDelayRemaining = 0f;
                }
                return;
            }

            if (isActivelySprinting && !waitingForFullRecovery)
            {
                currentStamina = Mathf.Max(0f, currentStamina - sprintDrainPerSecond * dt);
                regenDelayRemaining = regenDelayAfterUse;
                timeSinceLastInteraction = 0f;

                if (currentStamina <= 0f)
                {
                    currentStamina = 0f;
                    TriggerExhaustion();
                }
                return;
            }

            // Không chạy nhanh & không lướt (hoặc đang khóa chờ hồi đầy 100%) -> hồi thể lực từ từ
            if (currentStamina < maxStamina)
            {
                timeSinceLastInteraction = 0f;
                if (regenDelayRemaining > 0f && !waitingForFullRecovery)
                {
                    regenDelayRemaining = Mathf.Max(0f, regenDelayRemaining - dt);
                }
                else
                {
                    currentStamina = Mathf.Min(maxStamina, currentStamina + regenRatePerSecond * dt);
                    if (currentStamina >= maxStamina - 0.001f)
                    {
                        currentStamina = maxStamina;
                        waitingForFullRecovery = false;
                    }
                }
            }
            else
            {
                waitingForFullRecovery = false;
                timeSinceLastInteraction += dt;
            }
        }

        private void TriggerExhaustion()
        {
            exhaustedRemaining = Mathf.Max(0.1f, exhaustedWalkDuration);
            waitingForFullRecovery = true;
            regenDelayRemaining = 0f;
            timeSinceLastInteraction = 0f;
            ExhaustedStarted?.Invoke(this);
        }
    }
}
