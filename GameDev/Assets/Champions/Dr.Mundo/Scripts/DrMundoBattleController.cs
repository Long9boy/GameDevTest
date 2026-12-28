using System.Collections;
using System.Collections.Generic;
using Game.Entity.Player;
using Game.Networking;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Game.Champions.DrMundo
{
    /// <summary>
    /// Controller chiến đấu & di chuyển cho Dr. Mundo (skin Giám Đốc / Corporate Mundo),
    /// tuân thủ trọn vẹn chuẩn điều khiển & giao diện dùng chung của game:
    /// - WASD: Di chuyển theo góc nhìn camera | Ctrl: Đi bộ (bật/tắt hoặc giữ)
    /// - Shift + WASD: Chạy nhanh (tiêu hao PlayerStamina -> lái Xe Giám Đốc Corporate Car!)
    /// - Space: Nhảy | Chuột phải (RMB): Lướt nhanh (PlayerStamina Dash) hoặc Hủy ngắm chiêu
    /// - Chuột trái (LMB): Combo 4 đòn đánh cận chiến (Cặp -> Trái tay -> Húc đầu Crit -> Đập cặp mạnh) kèm Aim Assist
    /// - Phím Q (Giữ ngắm mũi tên -> Thả ném): Ném Cặp Giám Đốc (gây sát thương phép + choáng nhẹ + hồi máu khi trúng)
    /// - Phím E (Giữ ngắm vòng tròn -> Thả đập): Sốc Điện & Chấn Thương Cùn (lướt ngắn + đập AoE hất tung/choáng + hồi máu)
    /// - Phím R (Bấm kích hoạt): Liều Tối Đa (biến hình Ult xé vest, phóng to 1.16x, hồi máu mạnh mỗi giây, tăng tốc & sát thương 8s)
    /// - Phím B: Biến về (Recall) | Phím 1 / 2 / 3: Nhảy (Dance) / Tung Tiền + Bảng (Joke) / Khiêu khích + Cười (Taunt)
    /// </summary>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    public sealed class DrMundoBattleController : MonoBehaviour,
        IBotLocomotionDriver,
        IBotCombatController,
        IChampionSkillHudProvider,
        IChampionLifecycleDriver,
        IChampionTargetedAbilityController,
        IChampionAimFacingReceiver,
        IVfxPrewarmProvider
    {
        private enum LocomotionPhase
        {
            Idle,
            Walk,
            Run,
            CarEnter,
            CarLoop,
            CarExit,
            Jumping
        }

        [Header("Core References")]
        [SerializeField] private Animator animator;
        [SerializeField] private CharacterController characterController;
        [SerializeField] private Camera gameplayCamera;
        [SerializeField] private Transform modelRoot;
        [SerializeField] private GameObject briefcaseProjectilePrefab;

        [Header("Corporate Mundo Submeshes (Auto-resolved by name)")]
        [SerializeField] private GameObject[] normalFormMeshes;
        [SerializeField] private GameObject[] ultFormMeshes;
        [SerializeField] private GameObject carMesh;
        [SerializeField] private GameObject[] emoteJokeMeshes;
        [SerializeField] private GameObject[] hiddenDefaultMeshes;

        [Header("Movement & Jump")]
        [SerializeField] private float walkSpeed = 2.2f;
        [SerializeField] private float moveSpeed = 5.9f;
        [SerializeField] private float sprintSpeed = 8.8f;
        [SerializeField] private float turnSpeed = 14f;
        [SerializeField] private float gravity = -15f;
        [SerializeField] private float jumpHeight = 1.25f;
        [SerializeField] private bool toggleWalk = true;
        [SerializeField] private float walkAnimSpeed = 0.62f;
        [SerializeField] private float runAnimSpeed = 1.0f;
        [SerializeField] private float carEnterDuration = 0.55f;
        [SerializeField] private float carExitDuration = 0.42f;

        [Header("Water & Swim Settings")]
        [SerializeField] private WaterSurface waterSurface;
        [SerializeField] private float swimSpeed = 2.1f;
        [SerializeField] private float swimAcceleration = 7.5f;
        [SerializeField] private float swimDeceleration = 4.5f;
        [SerializeField] private float swimFastMultiplier = 1.55f;
        [SerializeField, Range(0.2f, 1f)] private float swimSlowMultiplier = 0.55f;
        [SerializeField] private float swimVerticalSpeed = 1.5f;
        [SerializeField] private float swimEnterDepth = 1.1f;
        [SerializeField] private float swimExitDepth = 0.8f;
        [SerializeField] private float swimFloatDepth = 1.2f;
        [SerializeField, Range(0.2f, 1f)] private float wadingMinSpeedFactor = 0.72f;
        [SerializeField] private bool useManualWaterLevel = false;
        [SerializeField] private float manualWaterLevel = 0f;

        [Header("Animation Blending")]
        [SerializeField, Range(0.04f, 0.40f)] private float locomotionFade = 0.16f;
        [SerializeField, Range(0.04f, 0.35f)] private float combatActionFade = 0.10f;
        [SerializeField, Range(0.05f, 0.45f)] private float returnToIdleFade = 0.22f;

        [Header("Basic Attack Combo (LMB - 4 Hits)")]
        [SerializeField] private float attackLockDuration = 0.44f;
        [SerializeField] private float attackFullDuration = 0.88f;
        [SerializeField] private float comboResetWindow = 2.4f;
        [SerializeField] private float attackRangePadding = 0.7f;
        [SerializeField] private float attackForwardStep = 0.38f;

        [Header("Skill Q - Briefcase Throw (DirectionArrow)")]
        [SerializeField] private float qCooldown = 3.5f;
        [SerializeField] private float qRange = 14.5f;
        [SerializeField] private float qArrowWidth = 1.5f;
        [SerializeField] private float qProjectileSpeed = 23f;
        [SerializeField] private float qLockTime = 0.36f;
        [SerializeField] private float qStunDuration = 0.45f;
        [SerializeField, Range(0f, 0.25f)] private float qHealMaxHpRatio = 0.05f;

        [Header("Skill E - Blunt Force Trauma + Heart Zapper (GroundCircle)")]
        [SerializeField] private float eCooldown = 5.5f;
        [SerializeField] private float eMaxRange = 5.0f;
        [SerializeField] private float eImpactRadius = 3.6f;
        [SerializeField] private float eDashDuration = 0.22f;
        [SerializeField] private float eLockTime = 0.50f;
        [SerializeField] private float eKnockupHeight = 1.35f;
        [SerializeField] private float eKnockupDuration = 0.65f;
        [SerializeField, Range(0f, 0.25f)] private float eHealPerHitRatio = 0.05f;

        [Header("Skill R - Maximum Dosage / Corporate Overdrive")]
        [SerializeField] private float rCooldown = 18.0f;
        [SerializeField] private float rDuration = 8.0f;
        [SerializeField] private float rCastLockTime = 0.52f;
        [SerializeField] private float rShockwaveRadius = 4.2f;
        [SerializeField, Range(0.01f, 0.25f)] private float rHealPerSecondRatio = 0.075f;
        [SerializeField] private float rMoveSpeedMultiplier = 1.22f;
        [SerializeField] private float rDamageMultiplier = 1.20f;
        [SerializeField] private float rUltVisualScale = 1.16f;
        [SerializeField] private float rCameraZoomOutOffset = 2.0f;

        [Header("Camera Shake")]
        [SerializeField] private float lightShakeAmplitude = 0.18f;
        [SerializeField] private float lightShakeRotation = 1.5f;
        [SerializeField] private float lightShakeDuration = 0.20f;
        [SerializeField] private float strongShakeAmplitude = 0.72f;
        [SerializeField] private float strongShakeRotation = 5.2f;
        [SerializeField] private float strongShakeDuration = 0.45f;

        [Header("Corporate Mundo VFX Prefabs (Auto-wired by DrMundoVfxBuilder)")]
        public GameObject hitVfxPrefab;
        public GameObject vfxAttackSlash;
        public GameObject vfxAttackHit;
        public GameObject vfxQHit;
        public GameObject vfxQGroundMiss;
        public GameObject vfxESlam;
        public GameObject vfxRCast;
        public GameObject vfxRAura;
        public GameObject vfxCarSprint;
        public GameObject vfxRecall;

        [Header("Audio Settings")]
        [SerializeField, Range(0f, 1.5f)] private float sfxVolume = 0.90f;
        [SerializeField, Range(0f, 1.5f)] private float voVolume = 0.95f;
        [SerializeField, Range(0f, 1.5f)] private float loopVolume = 0.60f;
        [SerializeField, Range(0f, 1f)] private float audioSpatialBlend = 0f;
        [SerializeField, Range(0f, 1f)] private float attackVoChance = 0.45f;
        [SerializeField, Range(0f, 1f)] private float skillVoChance = 0.80f;
        [SerializeField] private float moveVoMinInterval = 13f;
        [SerializeField] private float moveVoMaxInterval = 20f;

        [Header("SFX Clips (Auto-wired by DrMundoSetupTool)")]
        public AudioClip[] sfxAttack1Cast;
        public AudioClip[] sfxAttack2Cast;
        public AudioClip[] sfxAttackHeavyCast;
        public AudioClip[] sfxAttackHit;
        public AudioClip[] sfxAttackHeavyHit;
        public AudioClip[] sfxQCast;
        public AudioClip[] sfxQHit;
        public AudioClip[] sfxQGround;
        public AudioClip[] sfxECast;
        public AudioClip[] sfxEHit;
        public AudioClip[] sfxWCast;
        public AudioClip[] sfxWHit;
        public AudioClip sfxWHeal;
        public AudioClip sfxRCast;
        public AudioClip sfxRBuffOn;
        public AudioClip sfxRBuffOff;
        public AudioClip sfxCarStart;
        public AudioClip[] sfxCarLoop;
        public AudioClip sfxCarStop;
        public AudioClip sfxDeath;
        public AudioClip sfxRecall;
        public AudioClip sfxRespawn;
        public AudioClip sfxDanceMusic;
        public AudioClip sfxJokeCast;
        public AudioClip sfxTauntCast;
        public AudioClip sfxLaugh;

        [Header("VO Clips (Auto-wired by DrMundoSetupTool)")]
        public AudioClip[] voAttackGrunt;
        public AudioClip[] voQCast;
        public AudioClip[] voQHit;
        public AudioClip[] voECast;
        public AudioClip[] voWCast;
        public AudioClip[] voRCast;
        public AudioClip[] voMove;
        public AudioClip[] voDeath;
        public AudioClip[] voRespawn;
        public AudioClip[] voRecall;
        public AudioClip[] voJoke;
        public AudioClip[] voTaunt;
        public AudioClip[] voLaugh;

        // Animator state hashes (exact names built in Dr.Mundo_AnimatorController)
        private static readonly int HashIdle = Animator.StringToHash("Idle");
        private static readonly int HashRun = Animator.StringToHash("Run");
        private static readonly int HashCarIn = Animator.StringToHash("CarIn");
        private static readonly int HashCarLoop = Animator.StringToHash("CarLoop");
        private static readonly int HashCarOut = Animator.StringToHash("CarOut");
        private static readonly int HashAttack1 = Animator.StringToHash("Attack1");
        private static readonly int HashAttack2 = Animator.StringToHash("Attack2");
        private static readonly int HashAttackCrit = Animator.StringToHash("AttackCrit");
        private static readonly int HashAttackHeavy = Animator.StringToHash("AttackHeavy");
        private static readonly int HashSpellQ = Animator.StringToHash("SpellQ");
        private static readonly int HashSpellE = Animator.StringToHash("SpellE");
        private static readonly int HashSpellR = Animator.StringToHash("SpellR");
        private static readonly int HashSpellROut = Animator.StringToHash("SpellROut");
        private static readonly int HashStun = Animator.StringToHash("Stun");
        private static readonly int HashKnockup = Animator.StringToHash("Knockup");
        private static readonly int HashDeath = Animator.StringToHash("Death");
        private static readonly int HashRespawn = Animator.StringToHash("Respawn");
        private static readonly int HashRecall = Animator.StringToHash("Recall");
        private static readonly int HashDance = Animator.StringToHash("Dance");
        private static readonly int HashJoke = Animator.StringToHash("Joke");
        private static readonly int HashTaunt = Animator.StringToHash("Taunt");
        private static readonly int[] AttackHashes = { HashAttack1, HashAttack2, HashAttackCrit, HashAttackHeavy };

        private static WaterSurface _sharedWaterSurface;
        private static float _nextSharedWaterLookupTime;
        private static Suimono.Core.SuimonoModule _sharedSuimonoModule;
        private static float _nextSharedSuimonoLookupTime;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _sharedWaterSurface = null;
            _nextSharedWaterLookupTime = 0f;
            _sharedSuimonoModule = null;
            _nextSharedSuimonoLookupTime = 0f;
        }

        private PlayerEntity _entity;
        private PlayerStamina _stamina;
        private PlayerAimAssist _aimAssist;
        private PlayerCollisionPush _collisionPush;
        private SkillAimController _skillAim;
        private bool _isMatchManaged;

        private AudioSource _sfxSource;
        private AudioSource _voSource;
        private AudioSource _loopSource;

        private LocomotionPhase _locoPhase = LocomotionPhase.Idle;
        private float _locoPhaseTimer;
        private int _currentStateHash;
        private byte _currentNetworkGait;

        private Vector3 _lastPlanarVelocity;
        private float _verticalVelocity = -2f;
        private bool _walkToggled;
        private bool _isPerformingAction;
        private float _actionLockTimer;
        private float _actionAnimTimer;
        private bool _isRecalling;
        private bool _isEmoting;
        private bool _isJokeEmote;
        private bool _isDashing;
        private Coroutine _dashCoroutine;

        private int _attackComboIndex;
        private float _comboResetTimer;
        private float _qCdTimer;
        private float _eCdTimer;
        private float _rCdTimer;
        private float _rActiveTimer;
        private float _rHealCarry;
        private bool _isUltForm;
        private Vector3 _baseModelScale = Vector3.one;

        private bool _wasDeadState;
        private bool _wasStunnedState;
        private bool _spawnDropFalling;
        private bool _remoteCombatPending;
        private float _remoteCombatHoldTimer;

        private float _voCooldownTimer;
        private float _moveVoCountdown = 6f;
        private int _lastSfxHitIdx = -1;
        private int _lastVoMoveIdx = -1;

        // Water state
        public bool IsInWater { get; private set; }
        public bool IsSwimming { get; private set; }
        public float CurrentWaterDepth { get; private set; }
        private float _waterSurfaceY;
        private float _sampledWaterY;
        private bool _hasSampledWaterY;
        private float _nextWaterQueryTime;
        private WaterSearchParameters _waterSearchParams;
        private WaterSearchResult _waterSearchResult;
        private Suimono.Core.SuimonoModule _suimonoModule;
        private Vector3 _swimPlanarVelocity;

        // Bot AI state
        private bool _hasBotCommand;
        private BotMovementCommand _botCommand;
        private float _botAttackGuard;

        // Camera zoom tracking for R
        private ThirdPersonOrbitCamera _zoomedOrbitCamera;
        private float _rZoomTimer;

        // Active looping VFX instances
        private GameObject _activeUltAuraVfx;
        private GameObject _activeCarSprintVfx;
        private GameObject _activeRecallVfx;
        private bool _visualsHidden;

        // IChampionTargetedAbilityController
        public bool HandlesTargetedSkillInput => isActiveAndEnabled;

        // IChampionAimFacingReceiver
        public void SetAimAssistFacing(Vector3 planarForward)
        {
            planarForward.y = 0f;
            if (planarForward.sqrMagnitude > 0.0001f)
                transform.rotation = Quaternion.LookRotation(planarForward.normalized, Vector3.up);
        }

        public void ConfigureForMatch(PlayerEntity entity, Camera cam, bool isLocalPlayer, bool isRemoteControlled)
        {
            _entity = entity != null ? entity : GetComponent<PlayerEntity>();
            _stamina = GetComponent<PlayerStamina>();
            _aimAssist = GetComponent<PlayerAimAssist>();
            _aimAssist?.RefreshChampionComponents();
            _collisionPush = GetComponent<PlayerCollisionPush>();
            _skillAim = GetComponent<SkillAimController>();
            if (_skillAim == null && isLocalPlayer)
                _skillAim = gameObject.AddComponent<SkillAimController>();
            if (cam != null)
                gameplayCamera = cam;

            _isMatchManaged = _entity != null;
            audioSpatialBlend = isLocalPlayer ? 0f : 1f;
            ApplyAudioSpatialBlend();

            if (_entity != null)
            {
                PlayerStatsDefinition s = _entity.Stats;
                if (s != null)
                {
                    walkSpeed = Mathf.Max(0.5f, s.walkSpeed);
                    moveSpeed = Mathf.Max(1.0f, s.moveSpeed);
                    sprintSpeed = Mathf.Max(moveSpeed, s.sprintSpeed);
                }
                _entity.Died -= HandleEntityDied;
                _entity.Died += HandleEntityDied;
            }
        }

        private void Awake()
        {
            if (animator == null)
                animator = GetComponentInChildren<Animator>(true);
            if (characterController == null)
                characterController = GetComponent<CharacterController>();
            if (gameplayCamera == null)
                gameplayCamera = Camera.main;
            if (modelRoot == null)
                modelRoot = animator != null && animator.transform != transform ? animator.transform : transform;
            if (modelRoot != null)
                _baseModelScale = modelRoot.localScale;

            _entity = GetComponent<PlayerEntity>();
            _stamina = GetComponent<PlayerStamina>();
            _aimAssist = GetComponent<PlayerAimAssist>();
            _collisionPush = GetComponent<PlayerCollisionPush>();
            _skillAim = GetComponent<SkillAimController>();
            if (_skillAim == null && (_entity == null || _entity.IsLocalPlayer))
                _skillAim = gameObject.AddComponent<SkillAimController>();

            if (_entity != null)
            {
                _isMatchManaged = true;
                _entity.Died -= HandleEntityDied;
                _entity.Died += HandleEntityDied;
            }

            if (hitVfxPrefab == null)
                hitVfxPrefab = ChampionCatalog.ResolveSharedHitVfxPrefab();

            ResolveSubmeshesIfNeeded();
            ApplyFormVisuals(ultActive: false, carVisible: false, jokePropsVisible: false);
            SetupAudioSources();
            _moveVoCountdown = Random.Range(4f, 8f);
        }

        private void Start()
        {
            if (animator != null)
            {
                animator.applyRootMotion = false;
                PlayState(HashIdle, 0f);
            }
        }

        private void OnDisable()
        {
            _skillAim?.CancelAim(markCancelledKeyWaitRelease: false);
            ClearRCameraZoom();
            StopLoopAudio();
            StopCarSprintVfx();
            StopUltAuraVfx();
            StopRecallVfx();
            ClearBotMovementCommand();
        }

        private void OnDestroy()
        {
            _skillAim?.CancelAim(markCancelledKeyWaitRelease: false);
            ClearRCameraZoom();
            StopCarSprintVfx();
            StopUltAuraVfx();
            StopRecallVfx();
            if (_entity != null)
                _entity.Died -= HandleEntityDied;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            if (gameplayCamera == null)
                gameplayCamera = Camera.main;

            UpdateTimers(dt);
            UpdateUltVisualScale(dt);

            // ── Match lifecycle gates (Remote P2P / Dead / SpawnLock) ──
            if (_isMatchManaged && _entity != null)
            {
                if (_entity.IsRemoteNetworkPlayer)
                {
                    if (_remoteCombatHoldTimer > 0f)
                    {
                        _remoteCombatHoldTimer = Mathf.Max(0f, _remoteCombatHoldTimer - dt);
                        if (_remoteCombatHoldTimer <= 0f)
                            _remoteCombatPending = false;
                    }
                    if (_entity.IsStunned && _currentStateHash != HashStun)
                        PlayState(HashStun, 0.08f);
                    return;
                }

                if (!_entity.IsAlive)
                {
                    if (!_wasDeadState)
                        HandleEntityDied(_entity);
                    ResetAnimatorSpeed();
                    _stamina?.Tick(dt, false);
                    ReportPlanarVelocity(Vector3.zero);
                    ApplyGravityOnly(dt);
                    return;
                }
                _wasDeadState = false;

                if (_entity.IsSpawnControlLocked || MatchManager.IsMatchLoading)
                {
                    ResetAnimatorSpeed();
                    _stamina?.Tick(dt, false);
                    ReportPlanarVelocity(Vector3.zero);
                    ApplyGravityOnly(dt);
                    if (_spawnDropFalling && characterController != null && characterController.isGrounded && _verticalVelocity <= 0f)
                    {
                        _spawnDropFalling = false;
                        PlayState(HashIdle, returnToIdleFade);
                    }
                    return;
                }
            }

            UpdateWaterState();

            // ── Stun / Knockup & InputBlock gates ──
            if (_isMatchManaged && _entity != null)
            {
                if (_entity.IsStunned)
                {
                    if (!_wasStunnedState)
                    {
                        _wasStunnedState = true;
                        CancelActiveActionsForInterrupt();
                        SetCarVisible(false);
                        PlayState(_entity.IsKnockedUp ? HashKnockup : HashStun, 0.08f);
                    }
                    if (_entity.TryConsumeKnockupLaunchVelocity(gravity, out float knockupVy))
                    {
                        _verticalVelocity = Mathf.Max(_verticalVelocity, knockupVy);
                        PlayState(HashKnockup, 0.06f);
                    }
                    ResetAnimatorSpeed();
                    _stamina?.Tick(dt, false);
                    ReportPlanarVelocity(Vector3.zero);
                    ApplyGravityOnly(dt);
                    return;
                }
                if (_wasStunnedState)
                {
                    _wasStunnedState = false;
                    PlayState(IsSwimming ? HashRun : HashIdle, returnToIdleFade);
                }

                if (_entity.IsLocalPlayer && MatchManager.IsInputBlocked)
                {
                    _skillAim?.CancelAim(markCancelledKeyWaitRelease: false);
                    ResetAnimatorSpeed();
                    _stamina?.Tick(dt, false);
                    ReportPlanarVelocity(Vector3.zero);
                    SetCarVisible(false);
                    if (IsSwimming)
                        HandleSwim(Vector3.zero, false, false, false, dt);
                    else
                    {
                        if (!_isPerformingAction && _locoPhase != LocomotionPhase.Idle)
                        {
                            _locoPhase = LocomotionPhase.Idle;
                            PlayState(HashIdle, returnToIdleFade);
                        }
                        ApplyGravityOnly(dt);
                    }
                    return;
                }
            }

            bool isLocalHuman = !_isMatchManaged || (_entity != null && _entity.IsLocalPlayer);

            Vector2 moveInput = Vector2.zero;
            Vector3 worldMoveOverride = Vector3.zero;
            bool useWorldMove = false;
            bool sprintHeld;
            bool walkHeld;
            bool walkPressed = false;
            bool jumpPressed;
            bool attackPressed = false;
            bool qPressed = false;
            bool ePressed = false;
            bool rPressed = false;
            bool rmbDashPressed = false;
            bool recallPressed = false;
            bool emote1 = false, emote2 = false, emote3 = false;

            if (isLocalHuman)
            {
                moveInput = ReadMoveInput();
                sprintHeld = ReadSprintHeld();
                walkHeld = ReadWalkHeld();
                walkPressed = ReadWalkPressed();
                jumpPressed = ReadJumpPressed();
                attackPressed = ReadAttackPressed();
                qPressed = ReadKeyDown(KeyCode.Q);
                ePressed = ReadKeyDown(KeyCode.E);
                rPressed = ReadKeyDown(KeyCode.R);
                rmbDashPressed = ReadRightClickPressed();
                recallPressed = ReadKeyDown(KeyCode.B);
                emote1 = ReadKeyDown(KeyCode.Alpha1);
                emote2 = ReadKeyDown(KeyCode.Alpha2);
                emote3 = ReadKeyDown(KeyCode.Alpha3);

                if (toggleWalk)
                {
                    if (walkPressed) _walkToggled = !_walkToggled;
                    if (sprintHeld) _walkToggled = false;
                    walkHeld = _walkToggled || walkHeld;
                }
            }
            else
            {
                useWorldMove = true;
                worldMoveOverride = _hasBotCommand ? _botCommand.WorldMoveDirection : Vector3.zero;
                worldMoveOverride.y = 0f;
                if (worldMoveOverride.sqrMagnitude > 1f) worldMoveOverride.Normalize();
                sprintHeld = _hasBotCommand && _botCommand.Sprint;
                walkHeld = _hasBotCommand && _botCommand.Walk;
                jumpPressed = _hasBotCommand && _botCommand.JumpPressed;
                if (_hasBotCommand) _botCommand.JumpPressed = false;
            }

            bool hasMove = useWorldMove ? (worldMoveOverride.sqrMagnitude > 0.0025f) : (moveInput.sqrMagnitude > 0.01f);
            Vector3 desiredDir = hasMove
                ? (useWorldMove ? worldMoveOverride : ComputeWorldMoveDirection(moveInput))
                : Vector3.zero;

            // ── Deep Water Swim Mode ──
            if (IsSwimming)
            {
                _skillAim?.CancelAim(markCancelledKeyWaitRelease: false);
                HandleSwim(desiredDir, hasMove, sprintHeld, walkHeld, dt);
                return;
            }

            // ── Hold-to-Aim Skill System (Q DirectionArrow, E GroundCircle, RMB cancels) ──
            if (isLocalHuman && _skillAim != null)
            {
                if (_skillAim.IsAiming)
                {
                    KeyCode aimedKey = _skillAim.ActiveKey;
                    SkillAimPollResult aimResult = _skillAim.UpdateAim(dt, out Vector3 aimWorldPos, out Vector3 aimDir);
                    if (aimResult == SkillAimPollResult.ReleasedCast && !_isDashing && _actionLockTimer <= 0f)
                    {
                        if (aimedKey == KeyCode.Q && _qCdTimer <= 0f)
                        {
                            _stamina?.Tick(dt, false);
                            TriggerSkillQ(aimDir);
                            ReportPlanarVelocity(Vector3.zero);
                            ApplyGravityOnly(dt);
                            return;
                        }
                        if (aimedKey == KeyCode.E && _eCdTimer <= 0f)
                        {
                            _stamina?.Tick(dt, false);
                            TriggerSkillE(aimWorldPos, aimDir);
                            ReportPlanarVelocity(Vector3.zero);
                            ApplyGravityOnly(dt);
                            return;
                        }
                    }
                }
                else
                {
                    _skillAim.TickCancelledKeyRelease();
                }
            }

            bool skillAimBusy = _skillAim != null && (_skillAim.IsAiming || _skillAim.WasCancelledThisFrame);

            // ── Shared PlayerStamina (Shift drain + RMB Dash) ──
            if (_stamina != null)
            {
                if (rmbDashPressed && !skillAimBusy && !_isDashing && _actionLockTimer <= 0f && !_isRecalling)
                {
                    Vector3 dashDir = hasMove ? desiredDir : ResolveCameraOrFacingForward();
                    if (_stamina.TryStartDash(dashDir, out Vector3 resolvedDash))
                    {
                        CancelEmotesAndRecall();
                        _walkToggled = false;
                        _isPerformingAction = false;
                        _actionAnimTimer = 0f;
                        transform.rotation = Quaternion.LookRotation(resolvedDash, Vector3.up);
                        SetCarVisible(true);
                        _locoPhase = LocomotionPhase.CarLoop;
                        PlayState(HashCarLoop, 0.08f);
                        if (animator != null) animator.speed = _stamina.DashAnimSpeedMultiplier;
                        PlaySfx(sfxCarStart, 0.85f);
                    }
                }

                if (_stamina.IsDashing)
                {
                    _stamina.Tick(dt, false);
                    Vector3 dashDir = _stamina.DashDirection;
                    if (dashDir.sqrMagnitude > 0.001f)
                        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dashDir, Vector3.up), turnSpeed * 1.5f * dt);
                    float dashSpd = GetEffectiveSprintSpeed() * _stamina.DashSpeedMultiplier;
                    MoveHorizontalAndGravity(dashDir * dashSpd, dt);
                    ReportPlanarVelocity(dashDir * dashSpd);
                    _currentNetworkGait = 3;
                    return;
                }

                if (_stamina.IsExhausted)
                {
                    sprintHeld = false;
                    walkHeld = true;
                }
                else if (!_stamina.CanSprint)
                {
                    sprintHeld = false;
                }
            }

            // ── AimAssist Auto-Approach integration (matches PlayerMovementController) ──
            bool isAutoApproaching = false;
            if (isLocalHuman && _aimAssist != null && _aimAssist.IsApproachingTarget)
            {
                if (jumpPressed)
                {
                    _aimAssist.CancelPendingApproach();
                }
                else if (hasMove)
                {
                    if (_aimAssist.TryGetAutoApproachDirection(out Vector3 toTargetDir)
                        && Vector3.Dot(desiredDir, toTargetDir) < 0.35f)
                    {
                        _aimAssist.CancelPendingApproach();
                    }
                }
                else if (_aimAssist.TryGetAutoApproachDirection(out Vector3 approachDir))
                {
                    desiredDir = approachDir;
                    hasMove = true;
                    isAutoApproaching = true;
                }
            }

            // ── Combat & Skill triggers ──
            if (!_isDashing && _actionLockTimer <= 0f && !skillAimBusy)
            {
                if (rPressed && _rCdTimer <= 0f && !_isUltForm)
                {
                    _stamina?.Tick(dt, false);
                    TriggerSkillR();
                    ReportPlanarVelocity(Vector3.zero);
                    ApplyGravityOnly(dt);
                    return;
                }

                if (qPressed && _qCdTimer <= 0f)
                {
                    if (isLocalHuman && _skillAim != null)
                    {
                        if (!_skillAim.IsKeyAwaitingReleaseAfterCancel(KeyCode.Q))
                        {
                            _skillAim.BeginDirectionArrowAim(
                                KeyCode.Q,
                                arrowLength: qRange,
                                arrowWidth: qArrowWidth,
                                cam: gameplayCamera,
                                aimAssist: _aimAssist);
                        }
                    }
                    else
                    {
                        _stamina?.Tick(dt, false);
                        TriggerSkillQ(transform.forward);
                        ReportPlanarVelocity(Vector3.zero);
                        ApplyGravityOnly(dt);
                        return;
                    }
                }

                if (ePressed && _eCdTimer <= 0f && (_skillAim == null || !_skillAim.IsAiming))
                {
                    if (isLocalHuman && _skillAim != null)
                    {
                        if (!_skillAim.IsKeyAwaitingReleaseAfterCancel(KeyCode.E))
                        {
                            _skillAim.BeginGroundCircleAim(
                                KeyCode.E,
                                maxRange: eMaxRange,
                                impactRadius: eImpactRadius,
                                cam: gameplayCamera,
                                aimAssist: _aimAssist);
                        }
                    }
                    else
                    {
                        _stamina?.Tick(dt, false);
                        TriggerSkillE(transform.position + transform.forward * 2.5f, transform.forward);
                        ReportPlanarVelocity(Vector3.zero);
                        ApplyGravityOnly(dt);
                        return;
                    }
                }

                if (attackPressed && (_skillAim == null || !_skillAim.IsAiming))
                {
                    _stamina?.Tick(dt, false);
                    TriggerBasicAttack();
                    ReportPlanarVelocity(Vector3.zero);
                    ApplyGravityOnly(dt);
                    return;
                }

                if (isLocalHuman && !hasMove)
                {
                    if (recallPressed && !_isRecalling)
                    {
                        TriggerRecall();
                    }
                    else if (emote1)
                    {
                        TriggerEmote(HashDance, 6.0f, jokeProps: false, sfxDanceMusic, null);
                    }
                    else if (emote2)
                    {
                        TriggerEmote(HashJoke, 4.8f, jokeProps: true, sfxJokeCast, PickRandom(voJoke));
                    }
                    else if (emote3)
                    {
                        TriggerEmote(HashTaunt, 4.2f, jokeProps: false, sfxTauntCast, PickRandom(voTaunt));
                    }
                }
            }

            if (_isDashing)
            {
                _stamina?.Tick(dt, false);
                ApplyGravityOnly(dt);
                return;
            }

            // ── Jump (Space) ──
            bool isGrounded = characterController == null || characterController.isGrounded;
            if (jumpPressed && isGrounded && _actionLockTimer <= 0f && !skillAimBusy && _locoPhase != LocomotionPhase.Jumping)
            {
                CancelEmotesAndRecall();
                SetCarVisible(false);
                _isPerformingAction = false;
                _actionAnimTimer = 0f;
                _verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
                _locoPhase = LocomotionPhase.Jumping;
                _locoPhaseTimer = 0f;
                PlayState(HashKnockup, 0.10f);
                ResetAnimatorSpeed();
            }

            // Orb-walking: WASD cancels action recovery/emotes once lock expires
            if (_actionLockTimer <= 0f && hasMove && (_isPerformingAction || _isRecalling || _isEmoting))
            {
                CancelEmotesAndRecall();
                _isPerformingAction = false;
                _actionAnimTimer = 0f;
            }

            if (_isPerformingAction || _isRecalling || _isEmoting)
            {
                _stamina?.Tick(dt, false);
                ReportPlanarVelocity(Vector3.zero);
                ApplyGravityOnly(dt);
                return;
            }

            UpdateLocomotion(desiredDir, hasMove, sprintHeld && !isAutoApproaching, walkHeld && !isAutoApproaching, dt);
        }

        // ==================== TIMERS & ULT ====================

        private void UpdateTimers(float dt)
        {
            if (_botAttackGuard > 0f) _botAttackGuard = Mathf.Max(0f, _botAttackGuard - dt);
            if (_qCdTimer > 0f) _qCdTimer = Mathf.Max(0f, _qCdTimer - dt);
            if (_eCdTimer > 0f) _eCdTimer = Mathf.Max(0f, _eCdTimer - dt);
            if (_rCdTimer > 0f) _rCdTimer = Mathf.Max(0f, _rCdTimer - dt);
            if (_voCooldownTimer > 0f) _voCooldownTimer = Mathf.Max(0f, _voCooldownTimer - dt);

            if (_comboResetTimer > 0f)
            {
                _comboResetTimer -= dt;
                if (_comboResetTimer <= 0f) _attackComboIndex = 0;
            }

            if (_actionLockTimer > 0f)
                _actionLockTimer = Mathf.Max(0f, _actionLockTimer - dt);

            if (_actionAnimTimer > 0f)
            {
                _actionAnimTimer -= dt;
                if (_actionAnimTimer <= 0f)
                {
                    _isPerformingAction = false;
                    if (_isEmoting || _isRecalling)
                        CancelEmotesAndRecall();
                    if (_locoPhase == LocomotionPhase.Idle && (_entity == null || (_entity.IsAlive && !_entity.IsStunned)) && !IsSwimming)
                        PlayState(HashIdle, returnToIdleFade);
                }
            }

            if (_rZoomTimer > 0f)
            {
                _rZoomTimer -= dt;
                if (_rZoomTimer <= 0f) ClearRCameraZoom();
            }

            // R Maximum Dosage active tick (massive HP regeneration + auto revert on end)
            if (_isUltForm)
            {
                _rActiveTimer -= dt;
                if (_entity != null && _entity.IsAlive)
                {
                    _rHealCarry += _entity.MaxHealth * rHealPerSecondRatio * dt;
                    int healInt = Mathf.FloorToInt(_rHealCarry);
                    if (healInt > 0)
                    {
                        _rHealCarry -= healInt;
                        _entity.Heal(healInt);
                    }
                }
                if (_rActiveTimer <= 0f)
                {
                    EndUltForm();
                }
            }
        }

        private void UpdateUltVisualScale(float dt)
        {
            if (modelRoot == null) return;
            float mul = _isUltForm ? rUltVisualScale : 1f;
            Vector3 target = _baseModelScale * mul;
            if ((modelRoot.localScale - target).sqrMagnitude > 0.00001f)
                modelRoot.localScale = Vector3.Lerp(modelRoot.localScale, target, 7f * dt);
        }

        // ==================== LOCOMOTION ====================

        private void UpdateLocomotion(Vector3 desiredDir, bool hasMove, bool sprintHeld, bool walkHeld, float dt)
        {
            bool isSprinting = hasMove && sprintHeld && (_stamina == null || _stamina.CanSprint);
            _stamina?.Tick(dt, isSprinting);
            if (_stamina != null && _stamina.IsSystemActive && _stamina.IsExhausted)
            {
                isSprinting = false;
                walkHeld = true;
            }

            bool isGrounded = characterController == null || characterController.isGrounded;
            float wadingFactor = GetWadingSpeedFactor();

            // Facing
            if (hasMove && desiredDir.sqrMagnitude > 0.001f)
            {
                float rotRate = _locoPhase == LocomotionPhase.Jumping ? turnSpeed * 0.45f : turnSpeed;
                Quaternion targetRot = Quaternion.LookRotation(desiredDir, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, rotRate * dt);
            }
            else if (_hasBotCommand && _botCommand.HasFacingOverride && _botCommand.FacingDirection.sqrMagnitude > 0.001f)
            {
                Vector3 f = _botCommand.FacingDirection;
                f.y = 0f;
                if (f.sqrMagnitude > 0.001f)
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(f.normalized, Vector3.up), turnSpeed * dt);
            }

            float targetSpeed = 0f;
            if (hasMove)
            {
                if (isSprinting) targetSpeed = GetEffectiveSprintSpeed();
                else if (walkHeld) targetSpeed = walkSpeed;
                else targetSpeed = GetEffectiveMoveSpeed();
                targetSpeed *= wadingFactor;
            }

            // Jumping state handling
            if (_locoPhase == LocomotionPhase.Jumping)
            {
                _locoPhaseTimer += dt;
                Vector3 airVel = hasMove ? desiredDir * targetSpeed : Vector3.zero;
                MoveHorizontalAndGravity(airVel, dt);
                ReportPlanarVelocity(airVel);
                _currentNetworkGait = hasMove ? (byte)2 : (byte)0;

                if (_locoPhaseTimer > 0.14f && characterController != null && characterController.isGrounded && _verticalVelocity <= 0f)
                {
                    _locoPhase = hasMove ? (isSprinting ? LocomotionPhase.CarLoop : LocomotionPhase.Run) : LocomotionPhase.Idle;
                    PlayState(hasMove ? HashRun : HashIdle, locomotionFade);
                }
                return;
            }

            // Ground locomotion & Corporate Car Sprint transitions!
            if (isSprinting)
            {
                if (_locoPhase != LocomotionPhase.CarEnter && _locoPhase != LocomotionPhase.CarLoop)
                {
                    _locoPhase = LocomotionPhase.CarEnter;
                    _locoPhaseTimer = 0f;
                    SetCarVisible(true);
                    PlayState(HashCarIn, 0.10f);
                    ResetAnimatorSpeed();
                    PlaySfx(sfxCarStart, 0.75f);
                    StartLoopAudio(PickRandom(sfxCarLoop), loopVolume);
                }
                else if (_locoPhase == LocomotionPhase.CarEnter)
                {
                    _locoPhaseTimer += dt;
                    if (_locoPhaseTimer >= carEnterDuration)
                    {
                        _locoPhase = LocomotionPhase.CarLoop;
                        PlayState(HashCarLoop, 0.10f);
                    }
                }
                _currentNetworkGait = 3;
            }
            else
            {
                bool wasInCar = _locoPhase == LocomotionPhase.CarEnter || _locoPhase == LocomotionPhase.CarLoop;
                if (wasInCar)
                {
                    StopLoopAudio();
                    PlaySfx(sfxCarStop, 0.65f);
                    SetCarVisible(false);
                    if (!hasMove)
                    {
                        _locoPhase = LocomotionPhase.CarExit;
                        _locoPhaseTimer = 0f;
                        PlayState(HashCarOut, 0.12f);
                    }
                    else
                    {
                        _locoPhase = walkHeld ? LocomotionPhase.Walk : LocomotionPhase.Run;
                        PlayState(HashRun, locomotionFade);
                    }
                }

                if (_locoPhase == LocomotionPhase.CarExit)
                {
                    _locoPhaseTimer += dt;
                    if (hasMove || _locoPhaseTimer >= carExitDuration)
                    {
                        _locoPhase = hasMove ? (walkHeld ? LocomotionPhase.Walk : LocomotionPhase.Run) : LocomotionPhase.Idle;
                        PlayState(hasMove ? HashRun : HashIdle, locomotionFade);
                    }
                }
                else if (hasMove)
                {
                    LocomotionPhase next = walkHeld ? LocomotionPhase.Walk : LocomotionPhase.Run;
                    if (_locoPhase != next || _currentStateHash != HashRun)
                    {
                        _locoPhase = next;
                        PlayState(HashRun, locomotionFade);
                    }
                    if (animator != null)
                        animator.speed = walkHeld ? walkAnimSpeed : (runAnimSpeed * (_isUltForm ? 1.15f : 1f));
                    _currentNetworkGait = walkHeld ? (byte)1 : (byte)2;
                }
                else
                {
                    if (_locoPhase != LocomotionPhase.Idle)
                    {
                        _locoPhase = LocomotionPhase.Idle;
                        PlayState(HashIdle, returnToIdleFade);
                    }
                    ResetAnimatorSpeed();
                    _currentNetworkGait = 0;
                }
            }

            // Ambient Corporate Mundo move quips
            if (hasMove && (!_isMatchManaged || (_entity != null && _entity.IsLocalPlayer)))
            {
                _moveVoCountdown -= dt;
                if (_moveVoCountdown <= 0f)
                {
                    _moveVoCountdown = Random.Range(moveVoMinInterval, moveVoMaxInterval);
                    PlayVo(PickNonRepeating(voMove, ref _lastVoMoveIdx));
                }
            }

            Vector3 planar = hasMove ? desiredDir * targetSpeed : Vector3.zero;
            MoveHorizontalAndGravity(planar, dt);
            ReportPlanarVelocity(planar);
        }

        private float GetEffectiveMoveSpeed() => moveSpeed * (_isUltForm ? rMoveSpeedMultiplier : 1f);
        private float GetEffectiveSprintSpeed() => sprintSpeed * (_isUltForm ? rMoveSpeedMultiplier : 1f);

        // ==================== COMBAT & SKILLS ====================

        private void TriggerBasicAttack(bool skipAutoFacing = false)
        {
            CancelEmotesAndRecall();
            SetCarVisible(false);

            if (!skipAutoFacing)
                FaceAttackOrSkillTarget(GetEffectiveAttackRange() + 1.5f);

            int step = _attackComboIndex % AttackHashes.Length;
            _attackComboIndex = (step + 1) % AttackHashes.Length;
            _comboResetTimer = comboResetWindow;

            float atkSpd = _entity != null ? Mathf.Max(0.5f, _entity.Stats.attackSpeed) : 1f;
            float lockTime = attackLockDuration / atkSpd;
            float fullTime = attackFullDuration / atkSpd;

            StartAction(AttackHashes[step], lockTime, fullTime);
            if (animator != null) animator.speed = atkSpd;
            BroadcastCombatEvent(1, (byte)(step + 1));

            // Forward step impulse
            if (attackForwardStep > 0.01f && characterController != null && characterController.enabled)
                characterController.Move(transform.forward * (attackForwardStep * 0.5f));

            // Audio
            if (step == 0) PlaySfx(PickRandom(sfxAttack1Cast), 0.9f);
            else if (step == 3) PlaySfx(PickRandom(sfxAttackHeavyCast), 0.95f);
            else PlaySfx(PickRandom(sfxAttack2Cast), 0.9f);

            if (Random.value <= attackVoChance)
                PlayVo(PickRandom(voAttackGrunt));

            if (vfxAttackSlash != null && !_visualsHidden)
            {
                Quaternion slashRot = transform.rotation * Quaternion.Euler(0f, step % 2 == 1 ? 18f : -18f, step == 3 ? 0f : (step % 2 == 1 ? -14f : 14f));
                SpawnTimedVfx(vfxAttackSlash, transform.position + Vector3.up * 1.15f + transform.forward * 0.65f, slashRot, 0.9f, step == 3 ? 1.32f : 1.0f);
            }

            string key = $"attack{step + 1}";
            float fallbackRatio = step == 3 ? 1.35f : (step == 2 ? 1.20f : 1.0f);
            float hitDelay = (step == 3 ? 0.24f : 0.18f) / atkSpd;
            bool isHeavyHit = step == 3;
            StartCoroutine(DelayedMeleeHitRoutine(hitDelay, GetEffectiveAttackRange(), 85f, key, fallbackRatio, isHeavyHit));
        }

        private void TriggerSkillQ(Vector3 aimDirection)
        {
            CancelEmotesAndRecall();
            SetCarVisible(false);
            _qCdTimer = qCooldown;

            aimDirection.y = 0f;
            if (aimDirection.sqrMagnitude < 0.001f)
                aimDirection = transform.forward;
            aimDirection.Normalize();
            transform.rotation = Quaternion.LookRotation(aimDirection, Vector3.up);

            StartAction(HashSpellQ, qLockTime, 0.72f);
            BroadcastCombatEvent(2, 1);

            PlaySfx(PickRandom(sfxQCast), 0.95f);
            if (Random.value <= skillVoChance)
                PlayVo(PickRandom(voQCast));

            StartCoroutine(SpawnBriefcaseProjectileRoutine(aimDirection, 0.14f));
        }

        private IEnumerator SpawnBriefcaseProjectileRoutine(Vector3 direction, float delay)
        {
            yield return new WaitForSeconds(delay);
            if (_entity != null && (!_entity.IsAlive || _entity.IsStunned))
                yield break;

            Vector3 spawnPos = transform.position + Vector3.up * 1.25f + direction * 0.85f;
            GameObject projObj = briefcaseProjectilePrefab != null
                ? Instantiate(briefcaseProjectilePrefab, spawnPos, Quaternion.LookRotation(direction, Vector3.up))
                : CreateFallbackBriefcaseObject(spawnPos, direction);

            DrMundoBriefcaseProjectile proj = projObj.GetComponent<DrMundoBriefcaseProjectile>();
            if (proj == null)
                proj = projObj.AddComponent<DrMundoBriefcaseProjectile>();

            int dmg = EvaluateDamage("spell1", 130 + Mathf.RoundToInt((_entity != null ? _entity.Stats.ad : 235) * 0.95f), PlayerDamageType.Magical, out PlayerDamageType dtype);
            int heal = _entity != null ? Mathf.RoundToInt(_entity.MaxHealth * qHealMaxHpRatio) : 0;

            proj.Launch(_entity, this, direction, qProjectileSpeed, qRange, dmg, dtype, qStunDuration, heal);
        }

        private static GameObject CreateFallbackBriefcaseObject(Vector3 pos, Vector3 dir)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "DrMundo_BriefcaseFallback";
            go.transform.position = pos;
            go.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            go.transform.localScale = new Vector3(0.55f, 0.18f, 0.42f);
            Collider col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            return go;
        }

        public void NotifyQProjectileHit(Vector3 hitPos, bool hitEnemy)
        {
            if (hitEnemy)
            {
                PlaySfx(PickRandom(sfxQHit), 1.0f);
                if (Random.value <= 0.65f)
                    PlayVo(PickRandom(voQHit));
                if (vfxQHit != null)
                    SpawnTimedVfx(vfxQHit, hitPos, Quaternion.identity, 1.5f, 1.15f);
                else
                    SpawnHitVfx(hitPos, 1.15f);
                TriggerLightScreenShake();
            }
            else
            {
                PlaySfx(PickRandom(sfxQGround), 0.75f);
                if (vfxQGroundMiss != null)
                    SpawnTimedVfx(vfxQGroundMiss, hitPos, Quaternion.identity, 1.3f, 0.85f);
            }
        }

        private void TriggerSkillE(Vector3 targetWorldPos, Vector3 fallbackDir)
        {
            CancelEmotesAndRecall();
            SetCarVisible(false);
            _eCdTimer = eCooldown;

            Vector3 toTarget = targetWorldPos - transform.position;
            toTarget.y = 0f;
            float dist = toTarget.magnitude;
            Vector3 dir = dist > 0.05f ? toTarget / dist : (fallbackDir.sqrMagnitude > 0.001f ? fallbackDir.normalized : transform.forward);
            float dashDist = Mathf.Clamp(dist, 0.5f, eMaxRange);

            transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            StartAction(HashSpellE, eLockTime, 0.85f);
            BroadcastCombatEvent(3, 1);

            PlaySfx(PickRandom(sfxECast), 0.95f);
            PlaySfx(PickRandom(sfxWCast), 0.75f);
            if (Random.value <= skillVoChance)
                PlayVo(PickRandom(voECast));

            StartDash(dir, dashDist, eDashDuration, () =>
            {
                if (_entity != null && (!_entity.IsAlive || _entity.IsStunned))
                    return;
                PerformESlamImpact(transform.position + transform.forward * 0.75f);
            });
        }

        private void PerformESlamImpact(Vector3 center)
        {
            int hits = ApplyCircleDamage(
                center,
                eImpactRadius,
                "spell2",
                fallbackRaw: 90 + Mathf.RoundToInt((_entity != null ? _entity.Stats.ad : 235) * 1.35f + (_entity != null ? _entity.MaxHealth * 0.05f : 150f)),
                defaultType: PlayerDamageType.Physical,
                knockupHeight: eKnockupHeight,
                knockupDuration: eKnockupDuration,
                vfxScale: 1.45f);

            TriggerStrongWorldShake(center);
            PlaySfx(PickRandom(sfxEHit), 1.0f);
            if (vfxESlam != null && !_visualsHidden)
                SpawnTimedVfx(vfxESlam, center + Vector3.up * 0.08f, transform.rotation, 2.2f, 1.0f);

            if (hits > 0)
            {
                PlaySfx(PickRandom(sfxWHit), 0.85f);
                if (_entity != null && _entity.IsAlive && eHealPerHitRatio > 0f)
                {
                    int heal = Mathf.RoundToInt(_entity.MaxHealth * eHealPerHitRatio * Mathf.Min(hits, 3));
                    if (_entity.Heal(heal) > 0)
                        PlaySfx(sfxWHeal, 0.85f);
                }
            }
        }

        private void TriggerSkillR()
        {
            CancelEmotesAndRecall();
            SetCarVisible(false);
            _rCdTimer = rCooldown;
            _rActiveTimer = rDuration;
            _rHealCarry = 0f;
            _isUltForm = true;

            ApplyFormVisuals(ultActive: true, carVisible: false, jokePropsVisible: false);
            StartAction(HashSpellR, rCastLockTime, 0.95f);
            BroadcastCombatEvent(4, 1);

            PlaySfx(sfxRCast, 1.0f);
            PlaySfx(sfxRBuffOn, 0.85f);
            PlayVo(PickRandom(voRCast));
            TriggerStrongWorldShake(transform.position);
            ActivateRCameraZoom(1.4f);

            if (vfxRCast != null && !_visualsHidden)
                SpawnTimedVfx(vfxRCast, transform.position + Vector3.up * 0.1f, transform.rotation, 2.5f, 1.0f);
            StartUltAuraVfx();

            // Initial burst shockwave around Corporate Mundo as he rips his suit
            ApplyCircleDamage(
                transform.position,
                rShockwaveRadius,
                "spell3",
                fallbackRaw: 60 + Mathf.RoundToInt(_entity != null ? _entity.MaxHealth * 0.04f : 120f),
                defaultType: PlayerDamageType.Magical,
                knockupHeight: 0f,
                knockupDuration: 0f,
                vfxScale: 1.35f);
        }

        private void EndUltForm()
        {
            if (!_isUltForm) return;
            _isUltForm = false;
            _rActiveTimer = 0f;
            _rHealCarry = 0f;
            StopUltAuraVfx();
            ApplyFormVisuals(ultActive: false, carVisible: _locoPhase == LocomotionPhase.CarLoop, jokePropsVisible: _isJokeEmote);
            PlaySfx(sfxRBuffOff, 0.80f);
            if (!_isPerformingAction && !_isDashing && !IsSwimming && _locoPhase == LocomotionPhase.Idle && (_entity == null || (_entity.IsAlive && !_entity.IsStunned)))
                PlayState(HashSpellROut, 0.14f);
        }

        private void TriggerRecall()
        {
            CancelEmotesAndRecall();
            SetCarVisible(false);
            _isRecalling = true;
            _actionAnimTimer = 6.9f;
            PlayState(HashRecall, 0.15f);
            PlaySfx(sfxRecall, 0.85f);
            PlayVo(PickRandom(voRecall));
            StartRecallVfx();
        }

        private void TriggerEmote(int stateHash, float duration, bool jokeProps, AudioClip sfx, AudioClip vo)
        {
            CancelEmotesAndRecall();
            SetCarVisible(false);
            _isEmoting = true;
            _isJokeEmote = jokeProps;
            _actionAnimTimer = duration;
            ApplyFormVisuals(_isUltForm, carVisible: false, jokePropsVisible: jokeProps);
            PlayState(stateHash, 0.15f);
            if (sfx != null) PlaySfx(sfx, 0.85f);
            if (vo != null) PlayVo(vo);
        }

        private void CancelEmotesAndRecall()
        {
            _isRecalling = false;
            _isEmoting = false;
            StopRecallVfx();
            if (_isJokeEmote)
            {
                _isJokeEmote = false;
                SetObjectsActive(emoteJokeMeshes, false);
            }
        }

        private void StartAction(int stateHash, float lockTime, float fullAnimTime)
        {
            _isPerformingAction = true;
            _actionLockTimer = Mathf.Max(0.05f, lockTime);
            _actionAnimTimer = Mathf.Max(_actionLockTimer, fullAnimTime);
            _locoPhase = LocomotionPhase.Idle;
            ResetAnimatorSpeed();
            PlayState(stateHash, combatActionFade);
        }

        private IEnumerator DelayedMeleeHitRoutine(float delay, float range, float halfAngleDeg, string abilityKey, float fallbackAdRatio, bool heavy)
        {
            yield return new WaitForSeconds(delay);
            if (_entity != null && (!_entity.IsAlive || _entity.IsStunned))
                yield break;

            int fallbackRaw = Mathf.Max(1, Mathf.RoundToInt((_entity != null ? _entity.Stats.ad : 235) * fallbackAdRatio));
            int hits = ApplyArcDamage(transform.position, transform.forward, range, halfAngleDeg, abilityKey, fallbackRaw, PlayerDamageType.Physical, heavy ? 0.30f : 0f, heavy ? 1.25f : 1.0f);
            if (hits > 0)
            {
                PlaySfx(PickNonRepeating(heavy ? sfxAttackHeavyHit : sfxAttackHit, ref _lastSfxHitIdx), 0.95f);
                if (heavy) TriggerLightScreenShake();
            }
        }

        private int EvaluateDamage(string abilityKey, int fallbackRaw, PlayerDamageType defaultType, out PlayerDamageType resolvedType)
        {
            resolvedType = defaultType;
            int raw = fallbackRaw;
            if (_entity != null)
                raw = _entity.CalculateAbilityDamage(abilityKey, out resolvedType, defaultType, fallbackRaw);
            if (_isUltForm)
                raw = Mathf.RoundToInt(raw * rDamageMultiplier);
            return Mathf.Max(1, raw);
        }

        private int ApplyArcDamage(Vector3 origin, Vector3 fwd, float range, float halfAngleDeg, string abilityKey, int fallbackRaw, PlayerDamageType defaultType, float stunDuration, float vfxScale)
        {
            int dmg = EvaluateDamage(abilityKey, fallbackRaw, defaultType, out PlayerDamageType dtype);
            float cosLimit = Mathf.Cos(halfAngleDeg * Mathf.Deg2Rad);
            int hitCount = 0;

            var all = PlayerEntity.AllActiveEntities;
            for (int i = 0; i < all.Count; i++)
            {
                PlayerEntity target = all[i];
                if (target == null || target == _entity || !target.IsAlive || target.IsInvulnerable || target.IsSpawnHidden || !target.gameObject.activeInHierarchy)
                    continue;
                if (_entity != null && !_entity.IsHostileTo(target))
                    continue;

                Vector3 delta = target.transform.position - origin;
                delta.y = 0f;
                float dist = delta.magnitude;
                if (dist > range + 0.55f) continue;
                if (dist > 1.2f && Vector3.Dot(fwd, delta / dist) < cosLimit) continue;

                Vector3 hitPos = target.GetAimWorldPosition();
                target.ApplyDamage(dmg, _entity, $"DrMundo.{abilityKey}", dtype, hitPosition: hitPos);
                if (target.IsAlive && stunDuration > 0.01f)
                    target.ApplyStun(stunDuration, _entity, $"DrMundo.{abilityKey}");
                SpawnHitVfx(hitPos, vfxScale);
                hitCount++;
            }

            return hitCount;
        }

        private int ApplyCircleDamage(Vector3 center, float radius, string abilityKey, int fallbackRaw, PlayerDamageType defaultType, float knockupHeight, float knockupDuration, float vfxScale)
        {
            int dmg = EvaluateDamage(abilityKey, fallbackRaw, defaultType, out PlayerDamageType dtype);
            int hitCount = 0;

            var all = PlayerEntity.AllActiveEntities;
            for (int i = 0; i < all.Count; i++)
            {
                PlayerEntity target = all[i];
                if (target == null || target == _entity || !target.IsAlive || target.IsInvulnerable || target.IsSpawnHidden || !target.gameObject.activeInHierarchy)
                    continue;
                if (_entity != null && !_entity.IsHostileTo(target))
                    continue;

                Vector3 delta = target.transform.position - center;
                delta.y = 0f;
                if (delta.magnitude > radius + 0.5f) continue;

                Vector3 hitPos = target.GetAimWorldPosition();
                target.ApplyDamage(dmg, _entity, $"DrMundo.{abilityKey}", dtype, hitPosition: hitPos);
                if (target.IsAlive && knockupHeight > 0.05f && knockupDuration > 0.05f)
                    target.ApplyKnockup(knockupHeight, knockupDuration, _entity, $"DrMundo.{abilityKey}");
                SpawnHitVfx(hitPos, vfxScale);
                hitCount++;
            }

            return hitCount;
        }

        private float GetEffectiveAttackRange()
        {
            float baseRange = _entity != null ? _entity.AttackRange : 2.8f;
            return Mathf.Max(2.2f, baseRange + attackRangePadding);
        }

        // ==================== DASH / PHYSICS ====================

        private void StartDash(Vector3 direction, float distance, float duration, System.Action onComplete = null)
        {
            if (_dashCoroutine != null) StopCoroutine(_dashCoroutine);
            _dashCoroutine = StartCoroutine(DashRoutine(direction, distance, duration, onComplete));
        }

        private IEnumerator DashRoutine(Vector3 direction, float distance, float duration, System.Action onComplete)
        {
            _isDashing = true;
            float elapsed = 0f;
            float safeDur = Mathf.Max(0.05f, duration);
            float spd = distance / safeDur;
            while (elapsed < safeDur)
            {
                float dt = Time.deltaTime;
                elapsed += dt;
                MoveHorizontalAndGravity(direction * spd, dt);
                ReportPlanarVelocity(direction * spd);
                yield return null;
            }
            _isDashing = false;
            _dashCoroutine = null;
            onComplete?.Invoke();
        }

        private void MoveHorizontalAndGravity(Vector3 planarVel, float dt)
        {
            if (characterController != null && characterController.enabled)
            {
                if (characterController.isGrounded && _verticalVelocity <= 0f)
                    _verticalVelocity = -2f;
                else
                    _verticalVelocity += gravity * dt;

                if (_collisionPush == null) _collisionPush = GetComponent<PlayerCollisionPush>();
                Vector3 pushed = _collisionPush != null
                    ? _collisionPush.GetPlanarVelocityWithPush(planarVel, dt)
                    : planarVel;
                characterController.Move((pushed + Vector3.up * _verticalVelocity) * dt);
            }
            else
            {
                transform.position += planarVel * dt;
            }
        }

        private void ApplyGravityOnly(float dt)
        {
            if (characterController != null && characterController.enabled)
            {
                if (characterController.isGrounded && _verticalVelocity <= 0f)
                    _verticalVelocity = -2f;
                else
                    _verticalVelocity += gravity * dt;
                characterController.Move(new Vector3(0f, _verticalVelocity, 0f) * dt);
            }
        }

        private void ReportPlanarVelocity(Vector3 vel)
        {
            vel.y = 0f;
            _lastPlanarVelocity = vel;
            _entity?.SetPlanarVelocity(vel);
        }

        private Vector3 ComputeWorldMoveDirection(Vector2 input)
        {
            if (input.sqrMagnitude < 0.001f) return Vector3.zero;
            Transform camT = gameplayCamera != null ? gameplayCamera.transform : (Camera.main != null ? Camera.main.transform : null);
            if (camT == null) return new Vector3(input.x, 0f, input.y).normalized;

            Vector3 fwd = camT.forward; fwd.y = 0f; fwd.Normalize();
            Vector3 right = camT.right; right.y = 0f; right.Normalize();
            return (fwd * input.y + right * input.x).normalized;
        }

        private Vector3 ResolveCameraOrFacingForward()
        {
            Transform camT = gameplayCamera != null ? gameplayCamera.transform : (Camera.main != null ? Camera.main.transform : null);
            if (camT != null)
            {
                Vector3 fwd = camT.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude > 0.001f) return fwd.normalized;
            }
            Vector3 self = transform.forward;
            self.y = 0f;
            return self.sqrMagnitude > 0.001f ? self.normalized : Vector3.forward;
        }

        private void FaceAttackOrSkillTarget(float aimRange)
        {
            if (_isMatchManaged && _entity != null && !_entity.IsLocalPlayer)
            {
                if (_hasBotCommand && _botCommand.HasFacingOverride && _botCommand.FacingDirection.sqrMagnitude > 0.001f)
                {
                    Vector3 bDir = _botCommand.FacingDirection; bDir.y = 0f;
                    if (bDir.sqrMagnitude > 0.001f)
                        transform.rotation = Quaternion.LookRotation(bDir.normalized, Vector3.up);
                }
                return;
            }

            // Matches Hsin & Nakroth: only turns toward an enemy locked by PlayerAimAssist, never snaps to camera when swinging in open air.
            if (_aimAssist != null && (_entity == null || _entity.IsLocalPlayer))
            {
                _aimAssist.NotifyBasicAttackPerformed();
            }
        }

        // ==================== SUBMESH VISIBILITY ====================

        private void ResolveSubmeshesIfNeeded()
        {
            if (normalFormMeshes != null && normalFormMeshes.Length > 0 && ultFormMeshes != null && ultFormMeshes.Length > 0)
                return;

            var normal = new List<GameObject>(4);
            var ult = new List<GameObject>(4);
            var joke = new List<GameObject>(2);
            var hidden = new List<GameObject>(6);

            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                string n = r.gameObject.name;
                switch (n)
                {
                    case "BodyNormal":
                    case "TieNormal":
                    case "Weapon":
                    case "Phone":
                        normal.Add(r.gameObject);
                        break;
                    case "BodyUlt":
                    case "TieUlt":
                    case "WeaponUlt":
                    case "PhoneUlt":
                        ult.Add(r.gameObject);
                        break;
                    case "Car":
                        carMesh = r.gameObject;
                        break;
                    case "Money":
                    case "Board":
                        joke.Add(r.gameObject);
                        break;
                    case "Tongue":
                    case "Tie2":
                    case "Tie3":
                    case "Tie4":
                        hidden.Add(r.gameObject);
                        break;
                }
            }

            if (normal.Count > 0) normalFormMeshes = normal.ToArray();
            if (ult.Count > 0) ultFormMeshes = ult.ToArray();
            if (joke.Count > 0) emoteJokeMeshes = joke.ToArray();
            if (hidden.Count > 0) hiddenDefaultMeshes = hidden.ToArray();
        }

        private void ApplyFormVisuals(bool ultActive, bool carVisible, bool jokePropsVisible)
        {
            SetObjectsActive(normalFormMeshes, !ultActive);
            SetObjectsActive(ultFormMeshes, ultActive);
            SetObjectsActive(emoteJokeMeshes, jokePropsVisible);
            SetObjectsActive(hiddenDefaultMeshes, false);
            if (carMesh != null) carMesh.SetActive(carVisible);
        }

        private void SetCarVisible(bool visible)
        {
            if (carMesh != null && carMesh.activeSelf != visible)
                carMesh.SetActive(visible);
            if (visible && !_visualsHidden)
                StartCarSprintVfx();
            else
            {
                StopCarSprintVfx();
                StopLoopAudio();
            }
        }

        private static void SetObjectsActive(GameObject[] objs, bool active)
        {
            if (objs == null) return;
            for (int i = 0; i < objs.Length; i++)
            {
                if (objs[i] != null && objs[i].activeSelf != active)
                    objs[i].SetActive(active);
            }
        }

        // ==================== ANIMATION / VFX / AUDIO / CAMERA ====================

        private void PlayState(int stateHash, float fadeDuration)
        {
            if (animator == null) return;
            if (!animator.HasState(0, stateHash))
                return;
            _currentStateHash = stateHash;
            if (fadeDuration <= 0.001f)
                animator.Play(stateHash, 0, 0f);
            else
                animator.CrossFadeInFixedTime(stateHash, fadeDuration, 0, 0f);
        }

        private void ResetAnimatorSpeed()
        {
            if (animator != null && !Mathf.Approximately(animator.speed, 1f))
                animator.speed = 1f;
        }

        private void SpawnHitVfx(Vector3 worldPos, float scale)
        {
            GameObject prefab = vfxAttackHit != null
                ? vfxAttackHit
                : (hitVfxPrefab != null ? hitVfxPrefab : ChampionCatalog.ResolveSharedHitVfxPrefab());
            if (prefab == null) return;
            SpawnTimedVfx(prefab, worldPos, Quaternion.identity, 1.3f, scale);
        }

        private void SpawnTimedVfx(GameObject prefab, Vector3 worldPos, Quaternion rot, float lifetime, float scale)
        {
            if (prefab == null) return;
            GameObject fx = Instantiate(prefab, worldPos, rot);
            fx.transform.localScale = Vector3.one * Mathf.Max(0.2f, scale);
            Destroy(fx, Mathf.Max(0.25f, lifetime));
        }

        private void StartUltAuraVfx()
        {
            if (vfxRAura == null || _visualsHidden) return;
            if (_activeUltAuraVfx == null)
            {
                _activeUltAuraVfx = Instantiate(vfxRAura, transform);
                _activeUltAuraVfx.transform.localPosition = Vector3.zero;
                _activeUltAuraVfx.transform.localRotation = Quaternion.identity;
            }
            _activeUltAuraVfx.SetActive(true);
        }

        private void StopUltAuraVfx()
        {
            if (_activeUltAuraVfx != null)
            {
                Destroy(_activeUltAuraVfx);
                _activeUltAuraVfx = null;
            }
        }

        private void StartCarSprintVfx()
        {
            if (vfxCarSprint == null || _visualsHidden) return;
            if (_activeCarSprintVfx == null)
            {
                _activeCarSprintVfx = Instantiate(vfxCarSprint, transform);
                _activeCarSprintVfx.transform.localPosition = Vector3.zero;
                _activeCarSprintVfx.transform.localRotation = Quaternion.identity;
            }
            if (!_activeCarSprintVfx.activeSelf)
                _activeCarSprintVfx.SetActive(true);
        }

        private void StopCarSprintVfx()
        {
            if (_activeCarSprintVfx != null)
                _activeCarSprintVfx.SetActive(false);
        }

        private void StartRecallVfx()
        {
            StopRecallVfx();
            if (vfxRecall == null || _visualsHidden) return;
            _activeRecallVfx = Instantiate(vfxRecall, transform);
            _activeRecallVfx.transform.localPosition = Vector3.zero;
            _activeRecallVfx.transform.localRotation = Quaternion.identity;
        }

        private void StopRecallVfx()
        {
            if (_activeRecallVfx != null)
            {
                Destroy(_activeRecallVfx);
                _activeRecallVfx = null;
            }
        }

        private void SetupAudioSources()
        {
            if (_sfxSource == null) _sfxSource = CreateAudioSource("DrMundo_SFX", sfxVolume, loop: false);
            if (_voSource == null) _voSource = CreateAudioSource("DrMundo_VO", voVolume, loop: false);
            if (_loopSource == null) _loopSource = CreateAudioSource("DrMundo_Loop", loopVolume, loop: true);
            ApplyAudioSpatialBlend();
        }

        private AudioSource CreateAudioSource(string childName, float vol, bool loop)
        {
            var go = new GameObject(childName);
            go.transform.SetParent(transform, false);
            var src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = loop;
            src.volume = vol;
            src.minDistance = 4f;
            src.maxDistance = 32f;
            src.rolloffMode = AudioRolloffMode.Linear;
            return src;
        }

        private void ApplyAudioSpatialBlend()
        {
            if (_sfxSource != null) _sfxSource.spatialBlend = audioSpatialBlend;
            if (_voSource != null) _voSource.spatialBlend = audioSpatialBlend;
            if (_loopSource != null) _loopSource.spatialBlend = audioSpatialBlend;
        }

        private void PlaySfx(AudioClip clip, float scale = 1f)
        {
            if (clip == null || _sfxSource == null) return;
            _sfxSource.pitch = Random.Range(0.96f, 1.04f);
            _sfxSource.PlayOneShot(clip, sfxVolume * scale);
        }

        private void PlayVo(AudioClip clip, bool force = false)
        {
            if (clip == null || _voSource == null) return;
            if (!force && (_voSource.isPlaying || _voCooldownTimer > 0f)) return;
            _voSource.Stop();
            _voSource.clip = clip;
            _voSource.volume = voVolume;
            _voSource.Play();
            _voCooldownTimer = 0.8f;
        }

        private void StartLoopAudio(AudioClip clip, float vol)
        {
            if (clip == null || _loopSource == null) return;
            if (_loopSource.isPlaying && _loopSource.clip == clip) return;
            _loopSource.clip = clip;
            _loopSource.volume = vol;
            _loopSource.Play();
        }

        private void StopLoopAudio()
        {
            if (_loopSource != null && _loopSource.isPlaying)
                _loopSource.Stop();
        }

        private static AudioClip PickRandom(AudioClip[] clips)
        {
            if (clips == null || clips.Length == 0) return null;
            return clips[Random.Range(0, clips.Length)];
        }

        private static AudioClip PickNonRepeating(AudioClip[] clips, ref int lastIdx)
        {
            if (clips == null || clips.Length == 0) return null;
            if (clips.Length == 1) return clips[0];
            int idx = Random.Range(0, clips.Length);
            if (idx == lastIdx) idx = (idx + 1) % clips.Length;
            lastIdx = idx;
            return clips[idx];
        }

        private ThirdPersonOrbitCamera ResolveOrbitCamera()
        {
            if (gameplayCamera != null)
            {
                var orbit = gameplayCamera.GetComponent<ThirdPersonOrbitCamera>();
                if (orbit != null) return orbit;
            }
            return Camera.main != null ? Camera.main.GetComponent<ThirdPersonOrbitCamera>() : null;
        }

        private void ActivateRCameraZoom(float duration)
        {
            bool isLocal = !_isMatchManaged || (_entity != null && _entity.IsLocalPlayer);
            if (!isLocal || rCameraZoomOutOffset <= 0.01f) return;
            ThirdPersonOrbitCamera orbit = ResolveOrbitCamera();
            if (orbit == null) return;
            _zoomedOrbitCamera = orbit;
            _rZoomTimer = duration;
            orbit.SetTemporaryDistanceOffset(rCameraZoomOutOffset, 10f);
        }

        private void ClearRCameraZoom()
        {
            _rZoomTimer = 0f;
            if (_zoomedOrbitCamera != null)
            {
                _zoomedOrbitCamera.ClearTemporaryDistanceOffset(5f);
                _zoomedOrbitCamera = null;
            }
        }

        private void TriggerLightScreenShake()
        {
            ThirdPersonOrbitCamera.TriggerShakeForTarget(transform, lightShakeAmplitude, lightShakeDuration, 26f, lightShakeRotation);
        }

        private void TriggerStrongWorldShake(Vector3 origin)
        {
            ThirdPersonOrbitCamera.BroadcastWorldShake(origin, 22f, strongShakeAmplitude, strongShakeDuration, 22f, strongShakeRotation, requireLookingAt: false);
        }

        // ==================== WATER / SWIM ====================

        private float GetWadingSpeedFactor()
        {
            if (!IsInWater || IsSwimming || swimEnterDepth <= 0.01f) return 1f;
            return Mathf.Lerp(1f, wadingMinSpeedFactor, Mathf.Clamp01(CurrentWaterDepth / swimEnterDepth));
        }

        private void UpdateWaterState()
        {
            bool hasWater = TryGetWaterSurface(out _waterSurfaceY);
            float depth = hasWater ? (_waterSurfaceY - transform.position.y) : float.NegativeInfinity;
            CurrentWaterDepth = depth;
            IsInWater = hasWater && depth > 0.05f;

            bool wasSwimming = IsSwimming;
            if (!IsSwimming && depth > swimEnterDepth) IsSwimming = true;
            else if (IsSwimming && (depth < swimExitDepth || (characterController != null && characterController.isGrounded && depth < 0.95f))) IsSwimming = false;

            if (!wasSwimming && IsSwimming)
            {
                CancelActiveActionsForInterrupt();
                SetCarVisible(false);
                _verticalVelocity = 0f;
                _swimPlanarVelocity = _lastPlanarVelocity * 0.4f;
                PlayState(HashRun, locomotionFade);
            }
            else if (wasSwimming && !IsSwimming)
            {
                _verticalVelocity = 0f;
                _swimPlanarVelocity = Vector3.zero;
                ResetAnimatorSpeed();
                PlayState(HashIdle, returnToIdleFade);
            }
        }

        private bool TryGetWaterSurface(out float surfaceY)
        {
            surfaceY = 0f;
            if (useManualWaterLevel) { surfaceY = manualWaterLevel; return true; }

            if (waterSurface == null)
            {
                if (_sharedWaterSurface == null && Time.unscaledTime >= _nextSharedWaterLookupTime)
                {
                    _nextSharedWaterLookupTime = Time.unscaledTime + 2f;
                    _sharedWaterSurface = FindAnyObjectByType<WaterSurface>();
                }
                waterSurface = _sharedWaterSurface;
            }

            if (waterSurface != null && waterSurface.isActiveAndEnabled)
            {
                float baseY = waterSurface.transform.position.y;
                if (!IsInWater && !IsSwimming && transform.position.y > baseY + 8f)
                {
                    surfaceY = baseY;
                    return true;
                }
                float now = Time.unscaledTime;
                if (_hasSampledWaterY && now < _nextWaterQueryTime)
                {
                    surfaceY = _sampledWaterY;
                    return true;
                }
                _nextWaterQueryTime = now + 0.15f;
                _waterSearchParams.startPositionWS = transform.position;
                _waterSearchParams.targetPositionWS = transform.position;
                _waterSearchParams.error = 0.05f;
                _waterSearchParams.maxIterations = 4;
                if (waterSurface.ProjectPointOnWaterSurface(_waterSearchParams, out _waterSearchResult))
                {
                    surfaceY = _waterSearchResult.projectedPositionWS.y;
                    _sampledWaterY = surfaceY;
                    _hasSampledWaterY = true;
                    return true;
                }
                surfaceY = baseY;
                return true;
            }

            if (_suimonoModule == null)
            {
                if (_sharedSuimonoModule == null && Time.unscaledTime >= _nextSharedSuimonoLookupTime)
                {
                    _nextSharedSuimonoLookupTime = Time.unscaledTime + 2f;
                    _sharedSuimonoModule = FindAnyObjectByType<Suimono.Core.SuimonoModule>();
                }
                _suimonoModule = _sharedSuimonoModule;
                if (_suimonoModule == null) return false;
            }
            float[] h = _suimonoModule.SuimonoGetHeightAll(transform.position);
            if (h == null || h.Length < 5 || h[4] < 0.5f) return false;
            surfaceY = h[0];
            return true;
        }

        private void HandleSwim(Vector3 desiredDir, bool hasMove, bool sprintHeld, bool walkHeld, float dt)
        {
            SetCarVisible(false);
            if (hasMove && desiredDir.sqrMagnitude > 0.001f)
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(desiredDir, Vector3.up), turnSpeed * 0.6f * dt);

            float floatY = _waterSurfaceY - swimFloatDepth;
            float desiredVy = Mathf.Clamp((floatY - transform.position.y) * 4f, -swimVerticalSpeed, swimVerticalSpeed);
            _verticalVelocity = Mathf.Lerp(_verticalVelocity, desiredVy, 8f * dt);

            bool exhausted = _stamina != null && _stamina.IsSystemActive && _stamina.IsExhausted;
            bool fastSwim = hasMove && sprintHeld && !exhausted && (_stamina == null || _stamina.CanSprint);
            _stamina?.Tick(dt, fastSwim);
            if (_stamina != null && _stamina.IsSystemActive && _stamina.IsExhausted) fastSwim = false;

            float spd = swimSpeed * ((walkHeld || exhausted) ? swimSlowMultiplier : (fastSwim ? swimFastMultiplier : 1f));
            Vector3 targetHoriz = hasMove ? desiredDir * spd : Vector3.zero;
            _swimPlanarVelocity = Vector3.MoveTowards(_swimPlanarVelocity, targetHoriz, (hasMove ? swimAcceleration : swimDeceleration) * dt);
            ReportPlanarVelocity(_swimPlanarVelocity);
            _currentNetworkGait = !hasMove ? (byte)0 : (fastSwim ? (byte)3 : (byte)2);

            if (_currentStateHash != HashRun) PlayState(HashRun, locomotionFade);
            if (animator != null) animator.speed = fastSwim ? 0.95f : (hasMove ? 0.65f : 0.35f);

            if (characterController != null && characterController.enabled)
                characterController.Move((_swimPlanarVelocity + Vector3.up * _verticalVelocity) * dt);
            else
                transform.position += (_swimPlanarVelocity + Vector3.up * _verticalVelocity) * dt;
        }

        // ==================== LIFECYCLE / HUD / P2P / BOT AI ====================

        private void HandleEntityDied(PlayerEntity deadEntity)
        {
            _wasDeadState = true;
            CancelActiveActionsForInterrupt();
            EndUltForm();
            SetCarVisible(false);
            PlayState(HashDeath, 0.08f);
            PlaySfx(sfxDeath, 1.0f);
            PlayVo(PickRandom(voDeath), force: true);
            if (_entity != null)
                _entity.SetCollisionEnabled(false);
        }

        private void CancelActiveActionsForInterrupt()
        {
            if (_dashCoroutine != null)
            {
                StopCoroutine(_dashCoroutine);
                _dashCoroutine = null;
            }
            _isDashing = false;
            _isPerformingAction = false;
            _actionLockTimer = 0f;
            _actionAnimTimer = 0f;
            CancelEmotesAndRecall();
            _skillAim?.CancelAim(markCancelledKeyWaitRelease: false);
            _stamina?.CancelDash();
            ClearRCameraZoom();
            StopLoopAudio();
            ResetAnimatorSpeed();
        }

        private void BroadcastCombatEvent(byte eventKind, byte attackIndex)
        {
            if (!_isMatchManaged || _entity == null || _entity.IsRemoteNetworkPlayer)
                return;
            if (P2PNetworkManager.Instance != null && P2PNetworkManager.Instance.IsOnlineMatchActive && _entity.NetworkSlotIndex >= 0)
                P2PNetworkManager.Instance.BroadcastCombatEvent(_entity.NetworkSlotIndex, eventKind, attackIndex);
        }

        // --- IChampionLifecycleDriver ---
        public byte CurrentNetworkGait => _currentNetworkGait;
        public bool IsNetworkGrounded => !IsSwimming && (characterController == null || characterController.isGrounded);
        public bool IsNetworkDashing => _isDashing || (_stamina != null && _stamina.IsDashing);

        public void SetVisualRenderersHidden(bool hidden)
        {
            _visualsHidden = hidden;
            Renderer[] rends = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rends.Length; i++)
            {
                if (rends[i] != null)
                    rends[i].forceRenderingOff = hidden;
            }
            if (_activeCarSprintVfx != null) _activeCarSprintVfx.SetActive(!hidden && carMesh != null && carMesh.activeSelf);
            if (_activeUltAuraVfx != null) _activeUltAuraVfx.SetActive(!hidden && _isUltForm);
            if (_activeRecallVfx != null) _activeRecallVfx.SetActive(!hidden && _isRecalling);
        }

        public void BeginSpawnDropPose(Vector3 elevatedPosition)
        {
            CancelActiveActionsForInterrupt();
            SetCarVisible(false);
            TeleportTo(elevatedPosition);
            _verticalVelocity = 0f;
            _spawnDropFalling = true;
            _locoPhase = LocomotionPhase.Idle;
            PlayState(HashKnockup, 0.05f);
        }

        public void ReviveAtPosition(Vector3 spawnPosition)
        {
            CancelActiveActionsForInterrupt();
            EndUltForm();
            SetCarVisible(false);
            TeleportTo(spawnPosition);

            _wasDeadState = false;
            _wasStunnedState = false;
            _spawnDropFalling = false;
            IsSwimming = false;
            IsInWater = false;
            _swimPlanarVelocity = Vector3.zero;
            _verticalVelocity = 0f;
            _qCdTimer = 0f;
            _eCdTimer = 0f;
            _rCdTimer = 0f;

            if (_entity != null)
            {
                _entity.ClearStun();
                _entity.ClearKnockup();
                _entity.ClearKnockback();
                _entity.SetHealth(_entity.MaxHealth, allowRevive: true);
                _entity.SetCollisionEnabled(true);
            }
            _stamina?.ResetFull();

            ApplyFormVisuals(ultActive: false, carVisible: false, jokePropsVisible: false);
            PlayState(HashRespawn, 0f);
            PlaySfx(sfxRespawn, 0.85f);
            PlayVo(PickRandom(voRespawn), force: true);
            SetVisualRenderersHidden(false);
        }

        private void TeleportTo(Vector3 pos)
        {
            if (characterController != null)
            {
                bool prev = characterController.enabled;
                characterController.enabled = false;
                transform.position = pos;
                characterController.enabled = prev;
            }
            else
            {
                transform.position = pos;
            }
        }

        public void ApplyRemoteNetworkState(byte gait, bool grounded, bool swimming, bool dashing)
        {
            if (_remoteCombatPending) return;
            if (_entity != null && (!_entity.IsAlive || _entity.IsStunned)) return;

            IsSwimming = swimming;
            if (swimming)
            {
                SetCarVisible(false);
                if (_currentStateHash != HashRun) PlayState(HashRun, locomotionFade);
                if (animator != null) animator.speed = gait >= 3 ? 0.95f : (gait > 0 ? 0.65f : 0.35f);
                return;
            }
            if (!grounded)
            {
                SetCarVisible(false);
                if (_currentStateHash != HashKnockup) PlayState(HashKnockup, 0.10f);
                return;
            }
            if (dashing || gait >= 3)
            {
                SetCarVisible(true);
                if (_currentStateHash != HashCarLoop && _currentStateHash != HashCarIn) PlayState(HashCarLoop, 0.10f);
                if (animator != null) animator.speed = dashing ? 1.8f : 1f;
                return;
            }
            SetCarVisible(false);
            if (gait == 0)
            {
                if (_currentStateHash != HashIdle) PlayState(HashIdle, returnToIdleFade);
                ResetAnimatorSpeed();
            }
            else
            {
                if (_currentStateHash != HashRun) PlayState(HashRun, locomotionFade);
                if (animator != null) animator.speed = gait == 1 ? walkAnimSpeed : runAnimSpeed;
            }
        }

        public void TriggerRemoteNetworkCombat(byte eventKind, byte attackIndex)
        {
            _remoteCombatPending = true;
            SetCarVisible(false);
            switch (eventKind)
            {
                case 1:
                    int idx = Mathf.Clamp(attackIndex - 1, 0, AttackHashes.Length - 1);
                    PlayState(AttackHashes[idx], combatActionFade);
                    _remoteCombatHoldTimer = 0.45f;
                    break;
                case 2:
                    PlayState(HashSpellQ, combatActionFade);
                    _remoteCombatHoldTimer = 0.42f;
                    break;
                case 3:
                    PlayState(HashSpellE, combatActionFade);
                    _remoteCombatHoldTimer = 0.52f;
                    break;
                case 4:
                    _isUltForm = true;
                    _rActiveTimer = rDuration;
                    ApplyFormVisuals(ultActive: true, carVisible: false, jokePropsVisible: false);
                    PlayState(HashSpellR, combatActionFade);
                    if (vfxRCast != null && !_visualsHidden)
                        SpawnTimedVfx(vfxRCast, transform.position + Vector3.up * 0.1f, transform.rotation, 2.5f, 1.0f);
                    StartUltAuraVfx();
                    _remoteCombatHoldTimer = 0.60f;
                    break;
                default:
                    _remoteCombatPending = false;
                    break;
            }
        }

        // --- IChampionSkillHudProvider ---
        public void GetSkillSlotState(int slotIndex, out float remaining, out float totalDuration, out bool isActiveState)
        {
            switch (slotIndex)
            {
                case 0: // Q
                    remaining = Mathf.Max(0f, _qCdTimer);
                    totalDuration = Mathf.Max(0.1f, qCooldown);
                    isActiveState = false;
                    break;
                case 1: // E
                    remaining = Mathf.Max(0f, _eCdTimer);
                    totalDuration = Mathf.Max(0.1f, eCooldown);
                    isActiveState = false;
                    break;
                case 2: // R
                    if (_isUltForm && _rActiveTimer > 0.01f)
                    {
                        remaining = _rActiveTimer;
                        totalDuration = Mathf.Max(0.1f, rDuration);
                        isActiveState = true;
                    }
                    else
                    {
                        remaining = Mathf.Max(0f, _rCdTimer);
                        totalDuration = Mathf.Max(0.1f, rCooldown);
                        isActiveState = false;
                    }
                    break;
                default:
                    remaining = 0f;
                    totalDuration = 1f;
                    isActiveState = false;
                    break;
            }
        }

        public string BuildSkillStatusBarText(out Color statusColor)
        {
            if (_isUltForm && _rActiveTimer > 0.05f)
            {
                statusColor = new Color(0.42f, 1.0f, 0.56f);
                return $"💼 LIỀU TỐI ĐA ({_rActiveTimer:F1}s) — Hồi máu cực đại, +22% Tốc độ & +20% Sát thương!";
            }

            string qStr = _qCdTimer > 0.05f ? $"Q: Hồi {_qCdTimer:F1}s" : "Q: Ném Cặp";
            string eStr = _eCdTimer > 0.05f ? $"E: Hồi {_eCdTimer:F1}s" : "E: Đập Cặp AoE";
            string rStr = _rCdTimer > 0.05f ? $"R: Hồi {_rCdTimer:F1}s" : "R: Liều Tối Đa";
            statusColor = Color.white;
            return $"{qStr} | {eStr} | {rStr} | Shift: Xe Giám Đốc | Chuột trái: Đánh | Chuột phải: Lướt / Hủy";
        }

        // --- IBotLocomotionDriver ---
        public bool IsBotLocomotionActive => isActiveAndEnabled && _entity != null && !_entity.IsLocalPlayer && !_entity.IsRemoteNetworkPlayer;
        public bool IsBotSwimming => IsSwimming;
        public bool IsBotDead => _entity != null && !_entity.IsAlive;
        public bool IsBotMovementTemporarilyPaused => _isDashing || _actionLockTimer > 0f || (_stamina != null && _stamina.IsDashing);

        public void SetBotMovementCommand(BotMovementCommand command)
        {
            _botCommand = command;
            _hasBotCommand = true;
        }

        public void ClearBotMovementCommand()
        {
            _botCommand = default;
            _hasBotCommand = false;
        }

        // --- IBotCombatController ---
        public bool UpdateBotCombat(PlayerEntity target, float deltaTime, float combatTimeOnTarget, out BotCombatDirective directive)
        {
            directive = default;
            if (IsSwimming || target == null || !target.IsAlive || _entity == null || !_entity.IsAlive || _entity.IsStunned)
                return false;

            Vector3 toTarget = target.transform.position - transform.position;
            toTarget.y = 0f;
            float dist = toTarget.magnitude;
            Vector3 dir = dist > 0.001f ? toTarget / dist : transform.forward;

            directive.HasFacingOverride = true;
            directive.FacingDirection = dir;

            if (_isDashing || _actionLockTimer > 0f)
            {
                directive.PauseStuckDetection = true;
                return true;
            }

            // 1. Pop R Maximum Dosage when HP drops below 65% in fight
            if (_rCdTimer <= 0f && !_isUltForm && _entity.HealthPercent <= 0.65f && dist <= 10f)
            {
                TriggerSkillR();
                directive.PauseStuckDetection = true;
                return true;
            }

            // 2. Cast E AoE slam when in leap range
            if (_eCdTimer <= 0f && dist <= eMaxRange + 1.2f)
            {
                TriggerSkillE(target.transform.position, dir);
                directive.PauseStuckDetection = true;
                return true;
            }

            // 3. Throw Q briefcase at mid/long range
            if (_qCdTimer <= 0f && dist >= 3.2f && dist <= qRange * 0.9f)
            {
                TriggerSkillQ(dir);
                directive.PauseStuckDetection = true;
                return true;
            }

            // 4. Melee 4-hit combo
            float meleeRange = GetEffectiveAttackRange();
            if (dist <= meleeRange && _botAttackGuard <= 0f)
            {
                transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
                TriggerBasicAttack(skipAutoFacing: true);
                _botAttackGuard = 0.14f;
                directive.PauseStuckDetection = true;
                return true;
            }

            // 5. Chase target (sprint in Corporate Car when far!)
            directive.WantsMoveToTarget = true;
            directive.PreferSprint = dist > 4.5f && (_stamina == null || _stamina.CanSprint);
            return false;
        }

        public void OnBotTargetChanged(PlayerEntity newTarget) => _botAttackGuard = 0f;
        public void OnBotCombatReset() => _botAttackGuard = 0f;

        // --- IVfxPrewarmProvider ---
        public void CollectVfxPrefabs(List<GameObject> prefabs)
        {
            if (prefabs == null) return;
            void Add(GameObject go) { if (go != null) prefabs.Add(go); }
            Add(hitVfxPrefab);
            Add(briefcaseProjectilePrefab);
            Add(vfxAttackSlash);
            Add(vfxAttackHit);
            Add(vfxQHit);
            Add(vfxQGroundMiss);
            Add(vfxESlam);
            Add(vfxRCast);
            Add(vfxRAura);
            Add(vfxCarSprint);
            Add(vfxRecall);
        }

        // ==================== INPUT HELPERS ====================

        private static Vector2 ReadMoveInput()
        {
            Vector2 move = Vector2.zero;
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) move.x -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) move.x += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) move.y -= 1f;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) move.y += 1f;
            }
#endif
            if (move == Vector2.zero)
            {
                try
                {
                    float h = Input.GetAxisRaw("Horizontal");
                    float v = Input.GetAxisRaw("Vertical");
                    if (Mathf.Abs(h) > 0.05f || Mathf.Abs(v) > 0.05f)
                        move = new Vector2(h, v);
                }
                catch { }
            }
            return move;
        }

        private static bool ReadSprintHeld()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed)) return true;
#endif
            try { return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift); } catch { return false; }
        }

        private static bool ReadWalkHeld()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null && (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed)) return true;
#endif
            try { return Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl); } catch { return false; }
        }

        private static bool ReadWalkPressed()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null && (kb.leftCtrlKey.wasPressedThisFrame || kb.rightCtrlKey.wasPressedThisFrame)) return true;
#endif
            try { return Input.GetKeyDown(KeyCode.LeftControl) || Input.GetKeyDown(KeyCode.RightControl); } catch { return false; }
        }

        private static bool ReadJumpPressed()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame) return true;
#endif
            try { return Input.GetKeyDown(KeyCode.Space); } catch { return false; }
        }

        private static bool ReadAttackPressed()
        {
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame) return true;
#endif
            try { return Input.GetMouseButtonDown(0); } catch { return false; }
        }

        private static bool ReadRightClickPressed()
        {
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame) return true;
#endif
            try { return Input.GetMouseButtonDown(1); } catch { return false; }
        }

        private static bool ReadKeyDown(KeyCode key)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                switch (key)
                {
                    case KeyCode.Q: if (kb.qKey.wasPressedThisFrame) return true; break;
                    case KeyCode.E: if (kb.eKey.wasPressedThisFrame) return true; break;
                    case KeyCode.R: if (kb.rKey.wasPressedThisFrame) return true; break;
                    case KeyCode.B: if (kb.bKey.wasPressedThisFrame) return true; break;
                    case KeyCode.Alpha1: if (kb.digit1Key.wasPressedThisFrame) return true; break;
                    case KeyCode.Alpha2: if (kb.digit2Key.wasPressedThisFrame) return true; break;
                    case KeyCode.Alpha3: if (kb.digit3Key.wasPressedThisFrame) return true; break;
                }
            }
#endif
            try { return Input.GetKeyDown(key); } catch { return false; }
        }
    }
}
