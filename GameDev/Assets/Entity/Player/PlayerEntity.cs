using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Entity.Player
{
    /// <summary>
    /// Shared runtime identity and health for any player-controlled entity.
    /// Champion-specific scripts supply actions and damage; champion data supplies stats.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerEntity : MonoBehaviour, IAimAssistTarget
    {
        [Header("Identity")]
        [SerializeField] private string playerName = "Player";
        [SerializeField] private string heroId = string.Empty;
        [SerializeField] private int teamId;
        [SerializeField] private bool isLocalPlayer;

        [Header("Collision")]
        [Tooltip("Khi tắt, thực thể đi xuyên qua các thực thể khác.")]
        [SerializeField] private bool collision = true;

        [Header("Champion data")]
        [SerializeField] private TextAsset championConfigJson;
        [SerializeField] private TextAsset championDamageJson;
        private PlayerStatsDefinition stats;
        private bool statsLoaded;
        private ChampionDamageConfig damageConfig;
        private bool damageConfigLoaded;

        [Header("Runtime state")]
        [SerializeField] private int currentHealth = -1;
        [SerializeField] private bool isInvulnerable;
        [SerializeField] private float stunTimeRemaining;
        [SerializeField] private float knockupTimeRemaining;

        private float pendingKnockupHeight;
        private int knockupAppliedFrame = -1;
        private float fallbackKnockupVerticalVelocity;
        private bool fallbackKnockupActive;

        [Header("Hồi máu ngoài giao tranh")]
        public const float DefaultOutOfCombatRegenDelay = 9.0f;
        public const float DefaultOutOfCombatRegenPercentPerSecond = 0.08f;
        [SerializeField] private bool enableOutOfCombatRegen = true;
        [SerializeField, Min(0.5f)] private float outOfCombatRegenDelay = DefaultOutOfCombatRegenDelay;
        [SerializeField, Range(0.01f, 1f)] private float outOfCombatRegenPercentPerSecond = DefaultOutOfCombatRegenPercentPerSecond;

        private float outOfCombatElapsed;
        private float outOfCombatRegenCarry;

        // Trạng thái dùng chung cho Spawn / Respawn / Mạng P2P / KDA
        public bool IsSpawnHidden { get; set; }
        public bool IsSpawnControlLocked { get; set; }
        public bool ManagedRespawnEnabled { get; set; }
        public int DeathCount { get; set; }
        public int Kills { get; set; }
        public int Deaths { get; set; }
        public int Assists { get; set; }
        public int TotalDamageDealt { get; set; }
        public int NetworkSlotIndex { get; set; } = -1;
        public string NetworkOwnerUid { get; set; } = string.Empty;
        public bool IsRemoteNetworkPlayer { get; set; }

        public void ResetMatchCombatStats()
        {
            DeathCount = 0;
            Kills = 0;
            Deaths = 0;
            Assists = 0;
            TotalDamageDealt = 0;
        }

        private bool initialized;
        private bool deathRaised;
        private PlayerAimAssist cachedAimAssist;
        private CharacterController cachedCharacterController;
        private PlayerCollisionPush cachedCollisionPush;
        private bool collisionPushSearched;
        private Collider cachedPrimaryCollider;
        private Vector3 fallbackKnockbackDirection;
        private float fallbackKnockbackDistance;
        private float fallbackKnockbackDuration;
        private float fallbackKnockbackElapsed;

        public string PlayerName => playerName;
        public string HeroId
        {
            get => heroId;
            set => heroId = value ?? string.Empty;
        }
        public int TeamId => teamId;
        public bool IsLocalPlayer => isLocalPlayer;
        public bool CollisionEnabled => collision;
        public PlayerStatsDefinition Stats
        {
            get
            {
                EnsureStatsLoaded();
                return stats;
            }
        }
        public TextAsset ChampionDamageJson => championDamageJson;
        public ChampionDamageConfig DamageConfig
        {
            get
            {
                EnsureDamageConfigLoaded();
                return damageConfig;
            }
        }
        public int MaxHealth => Stats.hp;
        public int CurrentHealth
        {
            get
            {
                EnsureInitialized();
                return currentHealth;
            }
        }
        public float HealthPercent => MaxHealth > 0 ? (float)CurrentHealth / MaxHealth : 0f;
        public float AttackRange => Stats.attackRange;
        public bool IsInvulnerable => isInvulnerable;
        public bool IsAlive => CurrentHealth > 0;
        public bool IsStunned => IsAlive && stunTimeRemaining > 0f;
        public float StunTimeRemaining => IsStunned ? stunTimeRemaining : 0f;
        public bool IsKnockedUp => IsAlive && knockupTimeRemaining > 0f;
        public float KnockupTimeRemaining => IsKnockedUp ? knockupTimeRemaining : 0f;
        public float OutOfCombatRegenDelay => outOfCombatRegenDelay;
        public float OutOfCombatRegenPercentPerSecond => outOfCombatRegenPercentPerSecond;
        public float OutOfCombatElapsed => outOfCombatElapsed;
        public bool IsInCombat => outOfCombatElapsed < outOfCombatRegenDelay;
        public bool IsOutOfCombatRegenerating =>
            enableOutOfCombatRegen
            && IsAlive
            && !IsSpawnHidden
            && CurrentHealth < MaxHealth
            && outOfCombatElapsed >= outOfCombatRegenDelay;
        public PlayerCollisionPush CachedCollisionPush
        {
            get
            {
                if (cachedCollisionPush == null && !collisionPushSearched)
                {
                    collisionPushSearched = true;
                    cachedCollisionPush = GetComponent<PlayerCollisionPush>();
                }
                return cachedCollisionPush;
            }
            internal set
            {
                cachedCollisionPush = value;
                collisionPushSearched = true;
            }
        }
        public bool IsBeingKnockedBack
        {
            get
            {
                if (fallbackKnockbackDistance > 0.0001f && fallbackKnockbackDirection != Vector3.zero)
                    return true;
                PlayerCollisionPush push = CachedCollisionPush;
                return push != null && push.IsBeingKnockedBack;
            }
        }
        public Vector3 PlanarVelocity { get; private set; }
        public PlayerAimAssist AimAssist => cachedAimAssist != null ? cachedAimAssist : (cachedAimAssist = GetComponent<PlayerAimAssist>());

        Transform IAimAssistTarget.TargetTransform => this != null ? transform : null;
        Vector3 IAimAssistTarget.AimWorldPosition => this != null ? GetAimWorldPosition() : Vector3.zero;

        public event Action<PlayerEntity, int, int> HealthChanged;
        public event Action<PlayerEntity, PlayerDamage, int> Damaged;
        public event Action<PlayerEntity> Died;
        public event Action<PlayerEntity, bool> StunStateChanged;
        public event Action<PlayerEntity, Vector3, float, float, PlayerEntity, string> KnockbackApplied;
        public event Action<PlayerEntity, float, float, PlayerEntity, string> KnockupApplied;

        /// <summary>Sự kiện toàn cục phát ra mỗi khi bất kỳ thực thể nào chịu sát thương thực tế (> 0).</summary>
        public static event Action<PlayerEntity, PlayerDamage, int> AnyDamaged;

        private static readonly List<PlayerEntity> ActiveEntities = new List<PlayerEntity>();
        private static readonly Dictionary<Collider, PlayerEntity> ColliderToEntity = new Dictionary<Collider, PlayerEntity>(32);
        private static readonly Dictionary<TextAsset, PlayerStatsDefinition> ParsedStatsCache = new Dictionary<TextAsset, PlayerStatsDefinition>(8);
        private static readonly Dictionary<TextAsset, ChampionDamageConfig> ParsedDamageConfigCache = new Dictionary<TextAsset, ChampionDamageConfig>(8);
        private static readonly List<Collider> ColliderScratchBuffer = new List<Collider>(8);
        private readonly List<Collider> cachedOwnColliders = new List<Collider>(4);
        private bool ownCollidersCached;
        public static int ActiveEntitiesVersion { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticCaches()
        {
            ActiveEntities.Clear();
            ColliderToEntity.Clear();
            ParsedStatsCache.Clear();
            ParsedDamageConfigCache.Clear();
            ColliderScratchBuffer.Clear();
            ActiveEntitiesVersion = 0;
        }

        public static bool TryGetEntityByCollider(Collider col, out PlayerEntity entity)
        {
            if (col != null && ColliderToEntity.TryGetValue(col, out entity))
            {
                if (entity != null)
                    return true;
                ColliderToEntity.Remove(col);
            }
            entity = null;
            return false;
        }

        public static IReadOnlyList<PlayerEntity> AllActiveEntities
        {
            get
            {
                bool removed = false;
                for (int i = ActiveEntities.Count - 1; i >= 0; i--)
                {
                    if (ActiveEntities[i] == null)
                    {
                        ActiveEntities.RemoveAt(i);
                        removed = true;
                    }
                }
                if (removed)
                    ActiveEntitiesVersion++;
                return ActiveEntities;
            }
        }

        private void OnEnable()
        {
            if (!ActiveEntities.Contains(this))
            {
                ActiveEntities.Add(this);
                ActiveEntitiesVersion++;
            }

            RefreshCollisionState();
        }

        private void OnDisable()
        {
            if (ActiveEntities.Remove(this))
                ActiveEntitiesVersion++;
            UnregisterOwnCollidersFromLookup();
            ownCollidersCached = false;
            ClearKnockback();
        }

        private void OnDestroy()
        {
            if (ActiveEntities.Remove(this))
                ActiveEntitiesVersion++;
            UnregisterOwnCollidersFromLookup();
            cachedOwnColliders.Clear();
            ownCollidersCached = false;
        }

        private void OnValidate()
        {
            if (Application.isPlaying)
                RefreshCollisionState();
        }

        private void Awake()
        {
            EnsureInitialized();
            if (isLocalPlayer)
            {
                EnsureAimAssist();
            }
        }

        private void Update()
        {
            TickStatusEffects(Time.deltaTime);
        }

        /// <summary>Cập nhật các hiệu ứng trạng thái (choáng, đẩy lùi dự phòng, v.v.). Có thể gọi trực tiếp trong EditMode test.</summary>
        public void TickStatusEffects(float deltaTime)
        {
            float dt = Mathf.Max(0f, deltaTime);

            if (stunTimeRemaining > 0f)
            {
                if (!IsAlive)
                {
                    ClearStun();
                }
                else if (dt > 0f)
                {
                    stunTimeRemaining = Mathf.Max(0f, stunTimeRemaining - dt);
                    if (stunTimeRemaining <= 0f)
                    {
                        StunStateChanged?.Invoke(this, false);
                    }
                }
            }

            if (knockupTimeRemaining > 0f)
            {
                if (!IsAlive)
                {
                    ClearKnockup();
                }
                else if (dt > 0f)
                {
                    knockupTimeRemaining = Mathf.Max(0f, knockupTimeRemaining - dt);
                }
            }

            TickFallbackKnockup(dt);
            TickFallbackKnockback(dt);
            TickOutOfCombatRegen(dt);
        }

        /// <summary>Đánh dấu thực thể đang trong giao tranh (đặt lại đồng hồ 9 giây hồi máu ngoài giao tranh).</summary>
        public void MarkInCombat()
        {
            outOfCombatElapsed = 0f;
            outOfCombatRegenCarry = 0f;
        }

        private void TickOutOfCombatRegen(float dt)
        {
            if (!enableOutOfCombatRegen || dt <= 0f)
                return;

            EnsureInitialized();
            if (!IsAlive || IsSpawnHidden)
            {
                outOfCombatRegenCarry = 0f;
                return;
            }

            float prevElapsed = outOfCombatElapsed;
            outOfCombatElapsed = Mathf.Min(outOfCombatElapsed + dt, outOfCombatRegenDelay + 60f);

            if (currentHealth >= MaxHealth)
            {
                outOfCombatRegenCarry = 0f;
                return;
            }

            if (outOfCombatElapsed < outOfCombatRegenDelay)
            {
                outOfCombatRegenCarry = 0f;
                return;
            }

            // Chỉ tính phần thời gian thực sự sau mốc 9 giây thoát giao tranh
            float regenDt = prevElapsed < outOfCombatRegenDelay
                ? (outOfCombatElapsed - outOfCombatRegenDelay)
                : dt;
            if (regenDt <= 0f)
                return;

            float healPerSecond = Mathf.Max(1f, MaxHealth * outOfCombatRegenPercentPerSecond);
            outOfCombatRegenCarry += healPerSecond * regenDt;
            if (outOfCombatRegenCarry >= 1f)
            {
                int healAmount = Mathf.FloorToInt(outOfCombatRegenCarry);
                outOfCombatRegenCarry -= healAmount;
                Heal(healAmount);
                if (currentHealth >= MaxHealth)
                    outOfCombatRegenCarry = 0f;
            }
        }

        /// <summary>
        /// Đẩy lùi thực thể theo hướng phẳng trong thời lượng duration giây (miễn nhiễm khi bất tử hoặc đã chết).
        /// Ưu tiên trượt mượt qua PlayerCollisionPush nếu thực thể có CharacterController.
        /// </summary>
        public bool ApplyKnockback(Vector3 direction, float distance, float duration = 0.22f, PlayerEntity source = null, string abilityId = "")
        {
            EnsureInitialized();
            if (!IsAlive || isInvulnerable || distance <= 0.0001f)
                return false;

            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f)
                return false;
            direction.Normalize();

            float safeDuration = Mathf.Max(0.04f, duration);
            if (cachedCharacterController == null)
                cachedCharacterController = GetComponent<CharacterController>();

            if (cachedCharacterController != null && cachedCharacterController.enabled)
            {
                if (cachedCollisionPush == null)
                    cachedCollisionPush = GetComponent<PlayerCollisionPush>();
                if (cachedCollisionPush == null)
                    cachedCollisionPush = gameObject.AddComponent<PlayerCollisionPush>();
                cachedCollisionPush.ApplyKnockback(direction, distance, safeDuration);
            }
            else
            {
                Vector3 remaining = Vector3.zero;
                if (fallbackKnockbackDistance > 0.0001f && fallbackKnockbackDuration > 0.0001f)
                {
                    float prevProgress = Mathf.Clamp01(fallbackKnockbackElapsed / fallbackKnockbackDuration);
                    float prevInv = 1f - prevProgress;
                    float remainingFraction = prevInv * prevInv;
                    remaining = fallbackKnockbackDirection * (fallbackKnockbackDistance * remainingFraction);
                }

                Vector3 combined = remaining + direction * distance;
                float maxCombined = Mathf.Max(distance * 1.5f, fallbackKnockbackDistance);
                if (combined.magnitude > maxCombined)
                    combined = combined.normalized * maxCombined;

                fallbackKnockbackDistance = combined.magnitude;
                fallbackKnockbackDirection = fallbackKnockbackDistance > 0.0001f ? combined / fallbackKnockbackDistance : Vector3.zero;
                fallbackKnockbackDuration = safeDuration;
                fallbackKnockbackElapsed = 0f;
            }

            KnockbackApplied?.Invoke(this, direction, distance, safeDuration, source, abilityId);
            MarkInCombat();
            if (source != null && source != this)
                source.MarkInCombat();
            return true;
        }

        /// <summary>Xóa lực đẩy lùi đang hoạt động trên thực thể.</summary>
        public void ClearKnockback()
        {
            fallbackKnockbackDirection = Vector3.zero;
            fallbackKnockbackDistance = 0f;
            fallbackKnockbackDuration = 0f;
            fallbackKnockbackElapsed = 0f;
            if (cachedCollisionPush != null)
                cachedCollisionPush.ClearKnockback();
        }

        private void TickFallbackKnockback(float dt)
        {
            if (fallbackKnockbackDistance <= 0.0001f || fallbackKnockbackDirection == Vector3.zero)
                return;

            if (!IsAlive)
            {
                ClearKnockback();
                return;
            }

            if (dt <= 0f)
                return;

            float duration = Mathf.Max(0.04f, fallbackKnockbackDuration);
            float prevProgress = Mathf.Clamp01(fallbackKnockbackElapsed / duration);
            fallbackKnockbackElapsed = Mathf.Min(fallbackKnockbackElapsed + dt, duration);
            float curProgress = Mathf.Clamp01(fallbackKnockbackElapsed / duration);

            float prevInv = 1f - prevProgress;
            float curInv = 1f - curProgress;
            float prevDist = (1f - prevInv * prevInv) * fallbackKnockbackDistance;
            float curDist = (1f - curInv * curInv) * fallbackKnockbackDistance;

            transform.position += fallbackKnockbackDirection * (curDist - prevDist);

            if (fallbackKnockbackElapsed >= duration)
            {
                fallbackKnockbackDirection = Vector3.zero;
                fallbackKnockbackDistance = 0f;
                fallbackKnockbackDuration = 0f;
                fallbackKnockbackElapsed = 0f;
            }
        }

        /// <summary>Áp dụng hiệu ứng choáng (Stun) lên thực thể trong duration giây (miễn nhiễm khi bất tử).</summary>
        public bool ApplyStun(float duration, PlayerEntity source = null, string abilityId = "")
        {
            EnsureInitialized();
            if (duration <= 0f || !IsAlive || isInvulnerable)
                return false;

            bool wasStunned = IsStunned;
            stunTimeRemaining = Mathf.Max(stunTimeRemaining, duration);
            MarkInCombat();
            if (source != null && source != this)
                source.MarkInCombat();
            if (!wasStunned && IsStunned)
            {
                StunStateChanged?.Invoke(this, true);
            }
            return true;
        }

        /// <summary>Xóa trạng thái choáng ngay lập tức.</summary>
        public void ClearStun()
        {
            bool wasStunned = stunTimeRemaining > 0f;
            stunTimeRemaining = 0f;
            ClearKnockup();
            if (wasStunned)
            {
                StunStateChanged?.Invoke(this, false);
            }
        }

        /// <summary>
        /// Hất tung thực thể lên không trung (kèm hiệu ứng choáng trong suốt thời gian bị hất tung).
        /// Miễn nhiễm khi bất tử (ví dụ Hsin hóa cáo) hoặc đã chết.
        /// </summary>
        public bool ApplyKnockup(float height, float duration, PlayerEntity source = null, string abilityId = "")
        {
            EnsureInitialized();
            if (!IsAlive || isInvulnerable || (height <= 0.01f && duration <= 0.01f))
                return false;

            float safeHeight = Mathf.Max(0.4f, height);
            float safeDuration = Mathf.Max(0.25f, duration);
            knockupTimeRemaining = Mathf.Max(knockupTimeRemaining, safeDuration);
            pendingKnockupHeight = Mathf.Max(pendingKnockupHeight, safeHeight);
            knockupAppliedFrame = Time.frameCount;
            fallbackKnockupActive = true;
            fallbackKnockupVerticalVelocity = Mathf.Sqrt(safeHeight * 2f * 15f);

            ApplyStun(safeDuration, source, abilityId);
            KnockupApplied?.Invoke(this, safeHeight, safeDuration, source, abilityId);
            return true;
        }

        /// <summary>
        /// Controller di chuyển (HsinMovement / NakrothBattleController) gọi để tiêu thụ lực hất tung
        /// và áp dụng vận tốc dọc thực tế theo đúng trọng lực của mình.
        /// </summary>
        public bool TryConsumeKnockupLaunchVelocity(float gravity, out float upwardVelocity)
        {
            if (pendingKnockupHeight > 0.001f)
            {
                float g = Mathf.Max(1f, Mathf.Abs(gravity));
                upwardVelocity = Mathf.Sqrt(pendingKnockupHeight * 2f * g);
                pendingKnockupHeight = 0f;
                fallbackKnockupActive = false;
                fallbackKnockupVerticalVelocity = 0f;
                return true;
            }

            upwardVelocity = 0f;
            return false;
        }

        public void ClearKnockup()
        {
            knockupTimeRemaining = 0f;
            pendingKnockupHeight = 0f;
            fallbackKnockupActive = false;
            fallbackKnockupVerticalVelocity = 0f;
        }

        private void TickFallbackKnockup(float dt)
        {
            // Dự phòng cho thực thể không có HsinMovement / NakrothBattleController tự tiêu thụ lực hất tung
            if (!fallbackKnockupActive || dt <= 0f)
                return;

            if (!IsAlive)
            {
                ClearKnockup();
                return;
            }

            // Đợi qua hết 1 frame để controller di chuyển (order -100) luôn có cơ hội tiêu thụ lực hất tung trước
            if (Time.frameCount <= knockupAppliedFrame + 1)
                return;

            if (pendingKnockupHeight > 0.001f)
            {
                pendingKnockupHeight = 0f;
            }

            if (cachedCharacterController == null)
                cachedCharacterController = GetComponent<CharacterController>();

            fallbackKnockupVerticalVelocity -= 15f * dt;
            if (cachedCharacterController != null && cachedCharacterController.enabled)
            {
                cachedCharacterController.Move(new Vector3(0f, fallbackKnockupVerticalVelocity * dt, 0f));
                if (cachedCharacterController.isGrounded && fallbackKnockupVerticalVelocity <= 0f)
                {
                    fallbackKnockupActive = false;
                    fallbackKnockupVerticalVelocity = 0f;
                }
            }
            else
            {
                fallbackKnockupActive = false;
                fallbackKnockupVerticalVelocity = 0f;
            }
        }

        /// <summary>Sets per-instance identity and optional spawn health.</summary>
        public void Configure(string displayName, int newTeamId, bool localPlayer, int? startingHealth = null)
        {
            EnsureInitialized();
            playerName = string.IsNullOrWhiteSpace(displayName) ? name : displayName;
            teamId = newTeamId;
            isLocalPlayer = localPlayer;

            if (startingHealth.HasValue)
                SetHealth(startingHealth.Value, true);

            if (isLocalPlayer)
            {
                EnsureAimAssist();
            }

            if (AimAssist != null)
            {
                AimAssist.HandleOwnershipChanged(isLocalPlayer);
            }
        }

        /// <summary>Ensures a PlayerAimAssist component exists for the local player.</summary>
        public PlayerAimAssist EnsureAimAssist()
        {
            if (cachedAimAssist == null)
                cachedAimAssist = GetComponent<PlayerAimAssist>();
            if (cachedAimAssist == null)
                cachedAimAssist = gameObject.AddComponent<PlayerAimAssist>();
            return cachedAimAssist;
        }

        /// <summary>Triggers Aim Assist from a basic attack or target-directed ability.</summary>
        public bool TriggerAimAssist(bool allowTargetSwitch = true)
        {
            if (!isLocalPlayer)
                return false;

            return EnsureAimAssist().TriggerAimAssist(allowTargetSwitch);
        }

        /// <summary>Returns true if the other entity belongs to a hostile team.</summary>
        public bool IsHostileTo(PlayerEntity other)
        {
            return other != null && other != this && other.TeamId != TeamId;
        }

        /// <summary>Returns true if the other entity belongs to the same valid team.</summary>
        public bool IsTeammateOf(PlayerEntity other)
        {
            return other != null && other != this && TeamId != 0 && other.TeamId == TeamId;
        }

        /// <summary>Returns true if this entity can currently be attacked/locked by the attacker.</summary>
        public bool CanBeTargetedBy(PlayerEntity attacker, bool ignoreInvulnerable = true)
        {
            if (attacker == null || this == attacker)
                return false;
            if (!isActiveAndEnabled || !gameObject.activeInHierarchy || !IsAlive)
                return false;
            if (!IsHostileTo(attacker))
                return false;
            if (ignoreInvulnerable && IsInvulnerable)
                return false;

            return true;
        }

        /// <summary>World-space aim point (chest/center height) used for camera lock and screen projection.</summary>
        public Vector3 GetAimWorldPosition()
        {
            if (cachedCharacterController == null)
                cachedCharacterController = GetComponent<CharacterController>();

            if (cachedCharacterController != null && cachedCharacterController.enabled)
            {
                return transform.TransformPoint(cachedCharacterController.center + new Vector3(0f, 0.15f, 0f));
            }

            if (cachedPrimaryCollider == null)
                cachedPrimaryCollider = GetComponentInChildren<Collider>();

            if (cachedPrimaryCollider != null && cachedPrimaryCollider.enabled)
            {
                return cachedPrimaryCollider.bounds.center;
            }

            return transform.position + Vector3.up * 1.05f;
        }

        /// <summary>Returns target base position, visual height, and radius for lock indicators.</summary>
        public void GetIndicatorExtents(out Vector3 baseWorldPosition, out float height, out float radius)
        {
            if (cachedCharacterController == null)
                cachedCharacterController = GetComponent<CharacterController>();

            if (cachedCharacterController != null && cachedCharacterController.enabled)
            {
                float worldScaleY = Mathf.Abs(transform.lossyScale.y);
                float worldScaleXZ = Mathf.Max(Mathf.Abs(transform.lossyScale.x), Mathf.Abs(transform.lossyScale.z));
                height = Mathf.Max(0.8f, cachedCharacterController.height * worldScaleY);
                radius = Mathf.Max(0.35f, cachedCharacterController.radius * worldScaleXZ);
                baseWorldPosition = transform.position;
                return;
            }

            if (cachedPrimaryCollider == null)
                cachedPrimaryCollider = GetComponentInChildren<Collider>();

            if (cachedPrimaryCollider != null && cachedPrimaryCollider.enabled)
            {
                Bounds bounds = cachedPrimaryCollider.bounds;
                baseWorldPosition = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                height = Mathf.Max(0.8f, bounds.size.y);
                radius = Mathf.Max(0.35f, Mathf.Max(bounds.extents.x, bounds.extents.z));
                return;
            }

            baseWorldPosition = transform.position;
            height = 1.7f;
            radius = 0.45f;
        }

        /// <summary>Enables or disables physical collision for this entity.</summary>
        public void SetCollisionEnabled(bool value)
        {
            if (collision == value)
            {
                RefreshCollisionState();
                return;
            }

            collision = value;
            RefreshCollisionState();
        }

        /// <summary>Reports horizontal movement so shared collision responses can scale their push.</summary>
        public void SetPlanarVelocity(Vector3 velocity)
        {
            velocity.y = 0f;
            PlanarVelocity = velocity;
        }

        /// <summary>Reapplies the collision setting after colliders are added or configured.</summary>
        public void RefreshCollisionState()
        {
            if (!isActiveAndEnabled)
                return;

            if (cachedCharacterController == null)
                cachedCharacterController = GetComponent<CharacterController>();
            if (cachedCharacterController != null)
                cachedCharacterController.detectCollisions = collision;

            RebuildOwnCollidersCache();
            RefreshCollisionPairsFor(this);
        }

        private void UnregisterOwnCollidersFromLookup()
        {
            for (int i = 0; i < cachedOwnColliders.Count; i++)
            {
                Collider col = cachedOwnColliders[i];
                if (col != null && ColliderToEntity.TryGetValue(col, out PlayerEntity mapped) && mapped == this)
                {
                    ColliderToEntity.Remove(col);
                }
            }
        }

        private void RebuildOwnCollidersCache()
        {
            UnregisterOwnCollidersFromLookup();
            cachedOwnColliders.Clear();
            ColliderScratchBuffer.Clear();
            GetComponentsInChildren(true, ColliderScratchBuffer);
            for (int i = 0; i < ColliderScratchBuffer.Count; i++)
            {
                Collider col = ColliderScratchBuffer[i];
                if (col == null || !col.gameObject.activeInHierarchy || col.isTrigger)
                    continue;
                if (col.GetComponentInParent<PlayerEntity>() != this)
                    continue;
                cachedOwnColliders.Add(col);
                ColliderToEntity[col] = this;
            }
            ColliderScratchBuffer.Clear();
            ownCollidersCached = true;
        }

        private static void RefreshCollisionPairsFor(PlayerEntity target)
        {
            if (target == null || !target.isActiveAndEnabled)
                return;

            if (!target.ownCollidersCached)
                target.RebuildOwnCollidersCache();

            List<Collider> targetColliders = target.cachedOwnColliders;
            if (targetColliders.Count == 0)
                return;

            for (int i = ActiveEntities.Count - 1; i >= 0; i--)
            {
                PlayerEntity other = ActiveEntities[i];
                if (other == null)
                {
                    ActiveEntities.RemoveAt(i);
                    continue;
                }
                if (other == target || !other.isActiveAndEnabled)
                    continue;

                if (!other.ownCollidersCached)
                    other.RebuildOwnCollidersCache();

                List<Collider> otherColliders = other.cachedOwnColliders;
                if (otherColliders.Count == 0)
                    continue;

                bool shouldIgnore = !target.collision || !other.collision;
                for (int a = 0; a < targetColliders.Count; a++)
                {
                    Collider firstCollider = targetColliders[a];
                    if (firstCollider == null || !firstCollider.gameObject.activeInHierarchy || firstCollider.isTrigger)
                        continue;

                    for (int b = 0; b < otherColliders.Count; b++)
                    {
                        Collider secondCollider = otherColliders[b];
                        if (secondCollider == null || !secondCollider.gameObject.activeInHierarchy || secondCollider.isTrigger)
                            continue;

                        Physics.IgnoreCollision(firstCollider, secondCollider, shouldIgnore);
                    }
                }
            }
        }

        public void SetInvulnerable(bool value)
        {
            EnsureInitialized();
            isInvulnerable = value;
        }

        /// <summary>Applies raw damage after the target's matching resistance mitigation.</summary>
        public int ApplyDamage(PlayerDamage damage)
        {
            EnsureInitialized();
            if (damage.Amount <= 0 || currentHealth <= 0 || isInvulnerable)
                return 0;

            int resistance = 0;
            if (damage.Type == PlayerDamageType.Physical) resistance = Stats.armor;
            else if (damage.Type == PlayerDamageType.Magical) resistance = Stats.magicArmor;

            int finalDamage = CalculateMitigatedDamage(damage.Amount, resistance);
            if (finalDamage <= 0)
                return 0;

            int before = currentHealth;
            currentHealth = Mathf.Max(0, currentHealth - finalDamage);
            int applied = before - currentHealth;

            if (applied > 0)
            {
                MarkInCombat();
                if (damage.Source != null && damage.Source != this)
                    damage.Source.MarkInCombat();
            }

            DamageNumberDisplay.Show(this, damage, applied);
            HealthChanged?.Invoke(this, currentHealth, MaxHealth);
            Damaged?.Invoke(this, damage, applied);
            AnyDamaged?.Invoke(this, damage, applied);

            if (currentHealth == 0 && !deathRaised)
            {
                ClearStun();
                ClearKnockback();
                deathRaised = true;
                Died?.Invoke(this);
            }

            return applied;
        }

        private static int CalculateMitigatedDamage(int rawDamage, int resistance)
        {
            // League-style resistance scaling: positive resistance reduces damage,
            // while negative resistance increases it. True damage passes resistance 0.
            float multiplier = resistance >= 0
                ? 100f / (100f + resistance)
                : 2f - (100f / (100f - resistance));

            // Health and damage are stored as integers in this project.
            return Mathf.Max(0, Mathf.RoundToInt(rawDamage * multiplier));
        }

        public int ApplyDamage(
            int amount,
            PlayerEntity source = null,
            string abilityId = "",
            PlayerDamageType type = PlayerDamageType.Physical,
            bool isCritical = false,
            Vector3? hitPosition = null)
        {
            return ApplyDamage(new PlayerDamage(source, amount, abilityId, type, isCritical, hitPosition));
        }

        public int Heal(int amount)
        {
            EnsureInitialized();
            if (amount <= 0 || currentHealth <= 0)
                return 0;

            int before = currentHealth;
            currentHealth = Mathf.Min(MaxHealth, currentHealth + amount);
            int healed = currentHealth - before;
            if (healed > 0)
                HealthChanged?.Invoke(this, currentHealth, MaxHealth);
            return healed;
        }

        /// <summary>Used by match spawning and respawn systems, not by Champion abilities.</summary>
        public void SetHealth(int value, bool allowRevive = false)
        {
            EnsureInitialized();
            if (currentHealth <= 0 && value > 0 && !allowRevive)
                return;

            int before = currentHealth;
            currentHealth = Mathf.Clamp(value, 0, MaxHealth);
            if (currentHealth > 0)
                deathRaised = false;
            if (allowRevive || currentHealth < before)
                MarkInCombat();

            if (before != currentHealth)
                HealthChanged?.Invoke(this, currentHealth, MaxHealth);

            if (currentHealth == 0 && !deathRaised)
            {
                ClearStun();
                ClearKnockback();
                deathRaised = true;
                Died?.Invoke(this);
            }
        }

        private void EnsureInitialized()
        {
            if (initialized)
                return;

            EnsureStatsLoaded();
            EnsureDamageConfigLoaded();
            initialized = true;
            currentHealth = currentHealth < 0 ? MaxHealth : Mathf.Clamp(currentHealth, 0, MaxHealth);
            deathRaised = currentHealth == 0;

            if (isActiveAndEnabled && !ActiveEntities.Contains(this))
            {
                ActiveEntities.Add(this);
                ActiveEntitiesVersion++;
            }
        }

        /// <summary>Gán lại file JSON chỉ số tướng ở runtime hoặc trong test.</summary>
        public void SetChampionConfigJson(TextAsset configJson, bool resetHealthToMax = false)
        {
            championConfigJson = configJson;
            stats = null;
            statsLoaded = false;
            EnsureStatsLoaded();
            if (resetHealthToMax || !initialized || currentHealth <= 0)
            {
                currentHealth = MaxHealth;
                deathRaised = false;
            }
            else
            {
                currentHealth = Mathf.Clamp(currentHealth, 1, MaxHealth);
            }
        }

        /// <summary>Gán lại file JSON tính sát thương tướng ở runtime hoặc trong test.</summary>
        public void SetChampionDamageJson(TextAsset damageJson)
        {
            championDamageJson = damageJson;
            damageConfig = null;
            damageConfigLoaded = false;
            EnsureDamageConfigLoaded();
        }

        /// <summary>Gán trực tiếp nội dung JSON tính sát thương tướng (hữu ích cho runtime override & kiểm thử).</summary>
        public void SetChampionDamageJsonText(string rawJson)
        {
            damageConfig = ChampionDamageConfig.Parse(rawJson);
            damageConfigLoaded = true;
        }

        /// <summary>
        /// Tính sát thương gốc của một chiêu/đòn đánh theo file JSON sát thương (vd: "attack2": "170% ad", "spell1": "200% ad").
        /// Trả về false nếu JSON không có khóa tương ứng để caller tự rơi về tỷ lệ dự phòng.
        /// </summary>
        public bool TryGetAbilityDamage(
            string abilityKey,
            out int rawDamage,
            out PlayerDamageType resolvedType,
            PlayerDamageType defaultType = PlayerDamageType.Physical)
        {
            EnsureStatsLoaded();
            EnsureDamageConfigLoaded();
            if (damageConfig != null && damageConfig.TryEvaluate(abilityKey, stats, out rawDamage, out resolvedType, defaultType))
                return true;

            rawDamage = 0;
            resolvedType = defaultType;
            return false;
        }

        /// <summary>Tính sát thương gốc theo JSON sát thương của tướng; dùng fallbackDamage nếu thiếu khóa.</summary>
        public int CalculateAbilityDamage(
            string abilityKey,
            out PlayerDamageType resolvedType,
            PlayerDamageType defaultType = PlayerDamageType.Physical,
            int fallbackDamage = 0)
        {
            if (TryGetAbilityDamage(abilityKey, out int raw, out resolvedType, defaultType))
                return raw;

            resolvedType = defaultType;
            return Mathf.Max(0, fallbackDamage);
        }

        public int CalculateAbilityDamage(string abilityKey, int fallbackDamage = 0)
        {
            return CalculateAbilityDamage(abilityKey, out _, PlayerDamageType.Physical, fallbackDamage);
        }

        private void EnsureDamageConfigLoaded()
        {
            if (damageConfigLoaded)
                return;

            damageConfigLoaded = true;
            damageConfig = null;

#if UNITY_EDITOR
            if (championDamageJson == null && championConfigJson != null)
            {
                string cfgPath = UnityEditor.AssetDatabase.GetAssetPath(championConfigJson);
                if (!string.IsNullOrEmpty(cfgPath))
                {
                    string damagePath = cfgPath.EndsWith("-config.json", StringComparison.OrdinalIgnoreCase)
                        ? cfgPath.Substring(0, cfgPath.Length - "-config.json".Length) + "-damage.json"
                        : null;
                    if (!string.IsNullOrEmpty(damagePath))
                    {
                        championDamageJson = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(damagePath);
                    }
                }
            }
#endif

            if (championDamageJson != null && !string.IsNullOrWhiteSpace(championDamageJson.text))
            {
                if (!ParsedDamageConfigCache.TryGetValue(championDamageJson, out ChampionDamageConfig cached))
                {
                    cached = ChampionDamageConfig.Parse(championDamageJson.text);
                    ParsedDamageConfigCache[championDamageJson] = cached;
                }
                damageConfig = cached;
            }
        }

        private void EnsureStatsLoaded()
        {
            if (statsLoaded)
                return;

            statsLoaded = true;
            stats = null;
            if (championConfigJson != null && !string.IsNullOrWhiteSpace(championConfigJson.text))
            {
                if (!ParsedStatsCache.TryGetValue(championConfigJson, out PlayerStatsDefinition cachedTemplate))
                {
                    try
                    {
                        cachedTemplate = JsonUtility.FromJson<PlayerStatsDefinition>(championConfigJson.text);
                        if (cachedTemplate != null)
                        {
                            cachedTemplate.Normalize();
                            ParsedStatsCache[championConfigJson] = cachedTemplate;
                        }
                    }
                    catch (Exception exception)
                    {
                        Debug.LogError($"[{name}] Không đọc được config tướng '{championConfigJson.name}': {exception.Message}", this);
                    }
                }

                if (cachedTemplate != null)
                {
                    stats = CloneStatsDefinition(cachedTemplate);
                }
            }

            if (stats == null)
            {
                stats = new PlayerStatsDefinition();
                if (championConfigJson == null)
                    Debug.LogWarning($"[{name}] Chưa gán config JSON; dùng chỉ số mặc định.", this);
            }

            stats.Normalize();
        }

        private static PlayerStatsDefinition CloneStatsDefinition(PlayerStatsDefinition source)
        {
            return new PlayerStatsDefinition
            {
                hp = source.hp,
                ad = source.ad,
                ap = source.ap,
                armor = source.armor,
                magicArmor = source.magicArmor,
                moveSpeed = source.moveSpeed,
                attackSpeed = source.attackSpeed,
                attackRange = source.attackRange,
                walkSpeed = source.walkSpeed,
                sprintSpeed = source.sprintSpeed
            };
        }
    }
}
