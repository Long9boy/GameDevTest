using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Game.Entity.Player;
using Game.Champions.Hsin;
using MagicaCloth2;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// Điều khiển nhân vật Hsin (WASD theo camera góc nhìn thứ 3) + chiến đấu + Animator.
///
/// Tính năng cập nhật:
/// - Dưới nước: WASD để bơi ngang; Shift bơi nhanh, Ctrl bơi chậm; không thể nhảy, lặn, ngoi hoặc dùng kỹ năng.
/// - Đòn đánh thường (Click chuột trái):
///     + Lần đầu click: Chọn ngẫu nhiên Attack 1..4.
///     + Nhấp liên tục: Phát lần lượt 1 -> 2 -> 3 -> 4 -> 1 lặp lại.
///     + Phát VFX riêng của Hsin (Assets/Champions/Hsin/VFX): Attack1..4 khi ở trên mặt đất,
///       Jump-Attack khi đánh lúc đang ở trên không (khớp với animation đang phát).
/// - Phím Q (Spell 1):
///     + Phát animation Spell1-Fox-Transform đến frame cuối, ở frame cuối phát VFX Spell1 rồi mới chuyển thành prefab Hsin-Fox
///       và phát animation của Hsin-Fox trong trạng thái cáo.
///     + Bất tử (không nhận sát thương), không thể tấn công.
///     + Hết thời gian hóa cáo phát animation Spell1-Human-Transform đến frame cuối, ở frame cuối phát VFX Spell1 rồi mới trở lại dạng người
///       và phát Spell1-Human-Transform trên model người.
/// </summary>
[DefaultExecutionOrder(-100)] // LateUpdate chạy trước camera để camera đọc đúng vị trí cuối cùng
[RequireComponent(typeof(CharacterController))]
[RequireComponent(typeof(PlayerEntity))]
public class HsinMovement : MonoBehaviour, IVfxPrewarmProvider, IBotLocomotionDriver
{
    public enum Gait { Idle = 0, Walk = 1, Run = 2, Sprint = 3 }

    // Trạng thái định danh, đội và HP thuộc PlayerEntity; các property này chỉ
    // giữ tương thích với những script cũ đang đọc HsinMovement.
    public string playerName => playerEntity != null ? playerEntity.PlayerName : name;
    public int teamId => playerEntity != null ? playerEntity.TeamId : 0;
    public int currentHP => playerEntity != null ? playerEntity.CurrentHealth : 0;
    public int maxHP => playerEntity != null ? playerEntity.MaxHealth : 100;
    public bool isInvulnerable => playerEntity != null && playerEntity.IsInvulnerable;
    public bool isLocalPlayer => playerEntity != null && playerEntity.IsLocalPlayer;
    public float walkSpeed => playerEntity != null ? playerEntity.Stats.walkSpeed : 2.5f;
    public float runSpeed => playerEntity != null ? playerEntity.Stats.moveSpeed : 6f;
    public float sprintSpeed => playerEntity != null ? playerEntity.Stats.sprintSpeed : 8f;

    [Header("Trạng thái riêng của Hsin")]
    public bool isFoxForm = false;

    // ───────────────────────── Di chuyển ─────────────────────────
    [Header("Điều khiển vận tốc")]
    public float acceleration = 20f;
    public float deceleration = 12f;
    public float rotationSpeed = 720f;
    public float gravity = -15f;
    public float stopGraceTime = 0.08f;

    // ───────────────────────── Phím Ctrl / Shift ─────────────────────────
    [Header("Ctrl = đi bộ")]
    public bool toggleWalk = true;

    [Header("Shift = chạy nhanh (Run-Hash)")]
    public float sprintBurstDuration = 1.0f;
    public float sprintSettleDuration = 1.0f;
    public float sprintBurstMultiplier = 1.10f;

    // ───────────────────────── Idle emote ─────────────────────────
    [Header("Idle-Emote ngẫu nhiên")]
    public float emoteDelayMin = 6f;
    public float emoteDelayMax = 14f;
    public int emoteCount = 3;

    public Quaternion desiredRotation;

    // ───────────────────────── Nhảy ─────────────────────────
    [Header("Jump (Space)")]
    public float jumpHeight = 1.2f;
    public float airborneDelay = 0.12f;

    // ───────────────────────── Bơi & Mặt nước ─────────────────────────
    [Header("Bơi & Mặt nước")]
    public WaterSurface waterSurface;
    public float swimSpeed = 2.0f;
    public float swimAcceleration = 8.0f;
    public float swimDeceleration = 4.5f;
    public float swimFastMultiplier = 1.6f;
    [Range(0.2f, 1f)]
    public float swimSlowMultiplier = 0.55f;
    public float swimVerticalSpeed = 1.5f;
    public float swimEnterDepth = 1.1f;
    public float swimExitDepth = 0.8f;
    public float swimFloatDepth = 1.2f;
    [Range(0.2f, 1f)]
    public float wadingMinSpeedFactor = 0.7f;
    public bool useManualWaterLevel = false;
    public float manualWaterLevel = 0f;

    // ───────────────────────── Chiến đấu & Tấn công ─────────────────────────
    [Header("Tấn công thường (Chuột trái)")]
    public float comboWindow = 1.3f;
    public int currentAttackIndex = 1;
    public float lastAttackTime = -10f;
    [Tooltip("Thời gian nhân vật di chuyển một đoạn ngắn giữa các đòn đánh khi người chơi vừa bấm di chuyển vừa click đánh liên tục (giây).")]
    [Min(0f)]
    public float moveStepBetweenAttacksDuration = 0.25f;
    [Tooltip("Thời gian lưu lệnh click đánh thường (buffer) trong lúc đang đánh hoặc đang bước di chuyển ngắn (giây).")]
    [Min(0.05f)]
    public float attackInputBufferDuration = 0.70f;
    [Tooltip("Mốc normalizedTime (0..1) của mọi animation đánh trên mặt đất (Attack1..4, v.v. — không áp dụng cho Jump-Attack) trước khi có thể tung đòn đánh tiếp theo (0.5 = 1/2 animation).")]
    [Range(0.1f, 0.95f)]
    public float attackCancelNormalizedTime = 0.5f;
    [Tooltip("Thời gian nhân vật bị khựng lại một khắc rõ rệt khi tung đòn đánh trên mặt đất rồi có thể di chuyển tiếp (giây). Không áp dụng cho Jump-Attack.")]
    [Range(0f, 0.6f)]
    public float attackMovePauseDuration = 0.28f;
    [Tooltip("Tỷ lệ tốc độ di chuyển giữ lại trong khoảnh khắc khựng khi đánh trên mặt đất (0 = khựng đứng hẳn một khắc, 0.03 = ghìm gần như đứng lại rồi tăng tốc chạy tiếp).")]
    [Range(0f, 0.5f)]
    public float attackMovePauseSpeedRatio = 0.03f;

    [Header("VFX đòn đánh (Assets/Champions/Hsin/VFX)")]
    [Tooltip("[0]=Attack1, [1]=Attack2, [2]=Attack3, [3]=Attack4. Dùng khi đánh lúc đang ở trên mặt đất.")]
    public GameObject[] slashVFXPrefabs;
    [Tooltip("VFX Jump-Attack: dùng khi đánh lúc đang ở trên không (animation Jump-Attack).")]
    public GameObject jumpAttackVFXPrefab;
    [Tooltip("VFX Hit: phát tại mục tiêu khi trúng đòn đánh thường (Attack1..4 & Jump-Attack) của Hsin.")]
    public GameObject hitVFXPrefab;

    [Header("Vùng đánh, sát thương & hiệu ứng đòn đánh thường")]
    [Tooltip("Tỷ lệ AD gây ra bởi Attack1/2/3/4 (1.0 = 100% AD).")]
    [Min(0f)]
    public float basicAttackAdRatio = 1.0f;
    [Tooltip("Tỷ lệ AD gây ra bởi Jump-Attack khi đáp xuống đất (1.15 = 115% AD).")]
    [Min(0f)]
    public float jumpAttackAdRatio = 1.15f;
    [Tooltip("Góc quét phía trước của Attack1 & Attack2 (độ, mặc định 120°).")]
    [Range(10f, 360f)]
    public float attack12ArcAngle = 120f;
    [Tooltip("Khoảng cách phía trước của Attack1 & Attack2 (m, mặc định 2.5m).")]
    [Min(0.1f)]
    public float attack12Range = 2.5f;
    [Tooltip("Bán kính vòng tròn quanh Hsin của Attack3 (m, mặc định 2.5m).")]
    [Min(0.1f)]
    public float attack3Radius = 2.5f;
    [Tooltip("Chiều dài vùng chữ nhật phía trước của Attack4 (m, mặc định 3.0m).")]
    [Min(0.1f)]
    public float attack4Length = 3.0f;
    [Tooltip("Độ rộng về mỗi bên (trái/phải) của Attack4 (m, mặc định 1.0m mỗi bên).")]
    [Min(0.1f)]
    public float attack4HalfWidth = 1.0f;
    [Tooltip("Quãng đường đẩy lùi nhẹ của Attack4 (m).")]
    [Min(0f)]
    public float attack4KnockbackDistance = 1.2f;
    [Tooltip("Thời gian đẩy lùi mượt của Attack4 (giây).")]
    [Min(0.04f)]
    public float attack4KnockbackDuration = 0.22f;
    [Tooltip("Tâm vùng đánh Jump-Attack đặt phía trước Hsin bao nhiêu mét (mặc định 1.0m).")]
    public float jumpAttackCenterForwardOffset = 1.0f;
    [Tooltip("Bán kính vùng đánh Jump-Attack khi đáp xuống đất (m, mặc định 2.0m).")]
    [Min(0.1f)]
    public float jumpAttackRadius = 2.0f;

    [Header("Rung màn hình khi Jump-Attack đáp đất")]
    [Tooltip("Biên độ rung vị trí của camera khi Jump-Attack đáp đất (m).")]
    [Min(0f)]
    public float jumpAttackLandingShakeAmplitude = 0.24f;
    [Tooltip("Biên độ rung góc xoay của camera khi Jump-Attack đáp đất (độ).")]
    [Min(0f)]
    public float jumpAttackLandingShakeRotation = 2.2f;
    [Tooltip("Thời lượng rung màn hình khi Jump-Attack đáp đất (giây).")]
    [Min(0f)]
    public float jumpAttackLandingShakeDuration = 0.28f;
    [Tooltip("Tần số rung màn hình khi Jump-Attack đáp đất (Hz).")]
    [Min(1f)]
    public float jumpAttackLandingShakeFrequency = 26f;

    public event System.Action<GameObject, Vector3> BasicAttackHitVfxSpawned;
    public event System.Action<Vector3> JumpAttackLanded;

    [Header("VFX kỹ năng Q (Assets/Champions/Hsin/VFX)")]
    [Tooltip("VFX Spell1 phát ở frame cuối lúc chuyển dạng người <-> cáo.")]
    public GameObject spell1VFXPrefab;
    [Tooltip("Độ lệch vị trí gốc VFX Spell1 theo hệ trục của Hsin (x = phải, y = lên, z = trước).")]
    public Vector3 spell1VFXOffset = Vector3.zero;
    [Tooltip("Vị trí gốc VFX theo hệ trục của Hsin (x = phải, y = lên, z = trước). Thứ tự giống slashVFXPrefabs.")]
    public Vector3[] slashVFXOffsets =
    {
        new Vector3(0f, 1f, 0.8f),
        new Vector3(0f, 1f, 0.8f),
        new Vector3(0f, 1f, 0.8f),
        new Vector3(0f, 1f, 0f),   // Attack4: prefab tự đẩy sóng xung kích ra phía trước (+Z)
    };
    [Tooltip("Jump-Attack: y tính từ mặt đất bên dưới Hsin (các hạt chạm đất nằm ở y = -1 so với gốc prefab).")]
    public Vector3 jumpAttackVFXOffset = new Vector3(0f, 1f, 0f);
    [Tooltip("Frame của clip animation mà VFX bắt đầu phát. Thứ tự giống slashVFXPrefabs (Attack1..4). 0 = phát ngay khi bấm đánh.")]
    public int[] slashVFXFrames = { 0, 0, 6, 13 };
    [Tooltip("Frame của clip Jump-Attack mà VFX bắt đầu phát.")]
    public int jumpAttackVFXFrame = 12;
    [Tooltip("Frame rate của các clip Attack/Jump-Attack (file FBX xuất 60 fps).")]
    public float attackClipFrameRate = 60f;
    [Tooltip("Tốc độ phát của các state Attack1..4 / Jump-Attack trong Hsin_AnimatorController (hiện là 0.5). Thời gian thật = frame / frameRate / tốc độ.")]
    public float attackStateSpeed = 0.5f;

    // ───────────────────────── Kỹ năng Q (Hóa cáo) ─────────────────────────
    [Header("Spell 1 (Q) - Hóa cáo")]
    [Tooltip("Thời gian hiệu lực tối đa của dạng cáo (giây). Có thể bấm Q lần nữa để trở về dạng Human sớm hơn.")]
    public float foxDuration = 9.0f;
    [Tooltip("Thời gian hồi chiêu của kỹ năng Q (giây) - chỉ bắt đầu đếm ngược sau khi kết thúc dạng cáo.")]
    [Min(0f)]
    public float foxCooldown = 24.0f;
    [Tooltip("Độ cao nhảy lên khi kích hoạt Q (hóa cáo) và khi biến trở lại thành Human (m).")]
    [Min(0f)]
    public float foxTransformJumpHeight = 1.0f;
    [Tooltip("Quãng đường di chuyển nhẹ về phía trước khi kích hoạt Q và khi biến trở lại thành Human (m).")]
    [Min(0f)]
    public float foxTransformForwardDistance = 1.8f;
    [Tooltip("Thời gian lướt nhẹ về phía trước khi biến hình Q (giây).")]
    [Min(0.05f)]
    public float foxTransformHopDuration = 0.35f;
    public GameObject foxModelPrefab;
    public GameObject foxModelInstance;
    public Animator foxAnimator;
    public SkinnedMeshRenderer[] humanMeshes;

    // ───────────────────────── Chết (Death) ─────────────────────────
    [Header("Chết (Death)")]
    [Tooltip("Thời gian giữ nguyên frame cuối của animation Death trước khi xóa model (giây).")]
    [Min(0f)]
    public float deathHoldDuration = 3.0f;

    // ───────────────────────── Tham chiếu ─────────────────────────
    [Header("References")]
    public Transform cameraTransform;
    public Animator animator;
    public HsinFootIK footIK;
    public HsinHeadLookIK headLookIK;
    public HsinFoxFootIK foxFootIK;
    public HsinFoxHeadLookIK foxHeadLookIK;
    public HsinAudio hsinAudio;
    [SerializeField] private PlayerEntity playerEntity;

    /// <summary>Shared entity state used by other Champion and game systems.</summary>
    public PlayerEntity Entity => playerEntity;

    public bool IsSwimming { get; private set; }
    public bool IsSwimMoving => IsSwimming && swimMoving;
    public Gait CurrentGait => gait;
    public float CurrentWaterDepth { get; private set; }
    public float CurrentWaterSurfaceY => waterSurfaceY;
    public bool IsInWater { get; private set; }
    public float VerticalVelocity => verticalVelocity;
    public float HorizontalSpeed => currentPlanarVelocity.magnitude;
    public float SwimSlowSpeed => swimSpeed * swimSlowMultiplier;
    public float SwimFastSpeed => swimSpeed * swimFastMultiplier;
    public bool IsDead => isDead;
    public bool IsDeathHoldingLastFrame => deathHoldingLastFrame;

    /// <summary>Trả về và tiêu thụ tốc độ rơi xuống mặt nước vừa ghi nhận trước khi vận tốc dọc bị xóa/kẹp.</summary>
    public float ConsumeWaterImpactSpeed()
    {
        float speed = pendingWaterImpactSpeed;
        pendingWaterImpactSpeed = 0f;
        return speed;
    }

    // ───────────────────────── Animator Hashes ─────────────────────────
    private static readonly int P_Gait          = Animator.StringToHash("Gait");
    private static readonly int P_IsMoving      = Animator.StringToHash("IsMoving");
    private static readonly int P_Grounded      = Animator.StringToHash("Grounded");
    private static readonly int P_Swimming      = Animator.StringToHash("Swimming");
    private static readonly int P_AnimSpeed     = Animator.StringToHash("AnimSpeed");
    private static readonly int P_Jump          = Animator.StringToHash("Jump");
    private static readonly int P_Emote         = Animator.StringToHash("Emote");
    private static readonly int P_EmoteIndex    = Animator.StringToHash("EmoteIndex");
    private static readonly int P_Attack        = Animator.StringToHash("Attack");
    private static readonly int P_AttackIndex   = Animator.StringToHash("AttackIndex");
    private static readonly int P_SpellFox      = Animator.StringToHash("SpellFox");
    private static readonly int P_SpellHuman    = Animator.StringToHash("SpellHuman");
    private static readonly int P_Spell2        = Animator.StringToHash("Spell2");
    private static readonly int P_Spell3        = Animator.StringToHash("Spell3");
    private static readonly int P_Stunned       = Animator.StringToHash("Stunned");
    private static readonly int P_Death         = Animator.StringToHash("Death");
    private static readonly int S_Spell1FoxTransform   = Animator.StringToHash("Spell1-Fox-Transform");
    private static readonly int S_Spell1HumanTransform = Animator.StringToHash("Spell1-Human-Transform");
    private static readonly int S_Spell2               = Animator.StringToHash("Spell2");
    private static readonly int S_Spell3               = Animator.StringToHash("Spell3");
    private static readonly int S_Stun                 = Animator.StringToHash("Stun");
    private static readonly int S_Death                = Animator.StringToHash("Death");
    private static readonly int S_Attack1              = Animator.StringToHash("Attack1");
    private static readonly int S_Attack2              = Animator.StringToHash("Attack2");
    private static readonly int S_Attack3              = Animator.StringToHash("Attack3");
    private static readonly int S_Attack4              = Animator.StringToHash("Attack4");
    private static readonly int S_JumpAttack           = Animator.StringToHash("Jump-Attack");

    private const string TagIdle   = "Idle";
    private const string TagMove   = "Move";
    private const string TagAttack = "Attack";
    private const string TagSpell  = "Spell";

    private struct KeyState
    {
        public Vector2 move;
        public bool hasWorldMove;
        public Vector3 worldMove;
        public bool hasFacingOverride;
        public Vector3 facingDirection;
        public bool shiftHeld, ctrlDown, ctrlHeld, jumpDown, anyKey;
        public bool attackDown, dashDown, spell1Down;
    }

    // Đầu vào điều khiển từ Bot AI (IBotLocomotionDriver — chỉ dùng khi !isLocalPlayer)
    private bool hasBotControlInput;
    private BotMovementCommand botControlInput;
    private bool botBasicAttackPending;
    private bool botSpell1Pending;

    public bool IsBotLocomotionActive => isActiveAndEnabled;
    public bool IsBotSwimming => IsSwimming;
    public bool IsBotDead => isDead;
    public bool IsBotMovementTemporarilyPaused => IsAttackMovePaused || IsBackstepping || IsExternallyActionLocked || IsJumpAttackLocked;

    /// <summary>Gán lệnh di chuyển world-space từ Bot AI cho nhân vật không phải local player.</summary>
    public void SetBotMovementCommand(BotMovementCommand command)
    {
        hasBotControlInput = true;
        botControlInput = command;
    }

    /// <summary>Xóa toàn bộ lệnh điều khiển từ Bot AI.</summary>
    public void ClearBotMovementCommand()
    {
        hasBotControlInput = false;
        botControlInput = default;
        botBasicAttackPending = false;
        botSpell1Pending = false;
    }

    /// <summary>Yêu cầu tung 1 đòn đánh thường (do HsinCombat gọi khi bot chiến đấu).</summary>
    public void RequestBotBasicAttack()
    {
        if (!isLocalPlayer)
            botBasicAttackPending = true;
    }

    /// <summary>Yêu cầu kích hoạt hoặc thoát sớm chiêu Q - Hóa Cáo (do HsinCombat gọi khi bot chiến đấu).</summary>
    public void RequestBotSpell1()
    {
        if (!isLocalPlayer)
            botSpell1Pending = true;
    }

    private CharacterController characterController;
    private PlayerCollisionPush collisionPush;
    private PlayerStamina playerStamina;
    private HsinCombat cachedHsinCombat;
    public PlayerStamina Stamina => playerStamina != null ? playerStamina : (playerStamina = GetComponent<PlayerStamina>());
    public bool IsDashing => playerStamina != null && playerStamina.IsDashing;
    private Gait gait = Gait.Idle;
    private bool walkToggled;
    private float sprintTimer;
    private Vector3 desiredDir;
    private Vector3 lastDesiredDir;
    private Vector3 planarDir;
    private float noInputTimer = 10f;
    private float currentSpeed;
    private Vector3 currentPlanarVelocity;
    private float verticalVelocity;
    private float airTime;
    private bool grounded = true;
    private bool prevGrounded = true;

    // Emote
    private float idleTimer;
    private float emoteDelay;
    private int lastEmote;

    // Bơi & Nước
    private static WaterSurface sharedWaterSurface;
    private static float nextSharedWaterLookupTime;
    private static Suimono.Core.SuimonoModule sharedSuimonoModule;
    private static float nextSharedSuimonoLookupTime;
    private bool swimMoving;
    private bool hasValidWaterSurface;
    private float waterSurfaceY;
    private float lastPreClampVerticalVelocity;
    private float pendingWaterImpactSpeed;
    private float nextWaterQueryTime;
    private bool hasSampledWaterY;
    private float sampledWaterY;
    private Suimono.Core.SuimonoModule suimonoModule;
    private WaterSearchParameters waterSearchParameters = new WaterSearchParameters();
    private WaterSearchResult waterSearchResult = new WaterSearchResult();

    // Animator
    private bool animatorReady;
    private bool warnedBadController;
    private float nextAnimatorValidateTime;
    private AnimatorStateInfo curInfo;
    private AnimatorStateInfo nextInfo;
    private bool inTransition;

    // Fox Animator & Morph State
    private bool foxAnimatorReady;
    private bool warnedBadFoxController;
    private bool foxVisualActive;
    private bool foxEnteringMorph;
    private bool foxExitingToHuman;
    private AnimatorStateInfo foxCurInfo;
    private AnimatorStateInfo foxNextInfo;
    private bool foxInTransition;

    private Coroutine foxCoroutine;
    private Coroutine deathCoroutine;
    private float nextIdleGroundVerifyTime;

    // Trạng thái chết & âm thanh di chuyển
    private bool isDead;
    private bool deathHoldingLastFrame;
    private float savedAnimatorSpeed = 1f;
    private float footstepTimer;
    private bool wasMovingForFootsteps;
    private bool wasSwimmingLastFrame;
    private bool collisionPushSearched;
    private bool humanAnimatorPausedByFox;
    private MagicaCloth[] humanCloths;
    [SerializeField] private bool enableCombatDebugLogs = false;
    private static readonly List<PlayerEntity> BasicAttackHitScratch = new List<PlayerEntity>(8);

    private struct DelayedAttackVfxTimer
    {
        public bool active;
        public bool airAttack;
        public int attackIdx;
        public float remaining;
    }

    private readonly DelayedAttackVfxTimer[] delayedAttackVfxTimers = new DelayedAttackVfxTimer[4];
    private int activeDelayedAttackVfxCount;

    public bool IsFoxVisualActive => foxVisualActive;
    public Transform FoxVisualRoot => foxModelInstance != null ? foxModelInstance.transform : null;

    private PlayerCollisionPush ResolveCollisionPush()
    {
        if (collisionPush != null)
            return collisionPush;
        if (playerEntity != null)
            collisionPush = playerEntity.CachedCollisionPush;
        else if (!collisionPushSearched)
        {
            collisionPushSearched = true;
            collisionPush = GetComponent<PlayerCollisionPush>();
        }
        return collisionPush;
    }

    private void Awake()
    {
        useGUILayout = false;
        characterController = GetComponent<CharacterController>();
        if (playerEntity == null) playerEntity = GetComponent<PlayerEntity>();
        if (playerEntity == null) playerEntity = gameObject.AddComponent<PlayerEntity>();
        playerStamina = GetComponent<PlayerStamina>();
        if (playerStamina == null) playerStamina = gameObject.AddComponent<PlayerStamina>();
        cachedHsinCombat = GetComponent<HsinCombat>();
        collisionPush = playerEntity.CachedCollisionPush;
        collisionPushSearched = true;
        playerEntity.Configure(playerEntity.PlayerName, playerEntity.TeamId, playerEntity.IsLocalPlayer);
        playerEntity.Died += OnEntityDied;
        playerEntity.Damaged += OnEntityDamaged;
        playerEntity.StunStateChanged += OnEntityStunStateChanged;
        if (TryGetComponent<PlayerAimAssist>(out PlayerAimAssist aimAssist))
            aimAssist.RefreshChampionComponents();

        if (characterController.height <= 0.01f || characterController.radius <= 0.01f)
        {
            characterController.height = 1.7f;
            characterController.radius = 0.35f;
            characterController.center = new Vector3(0f, 0.85f, 0f);
            characterController.stepOffset = 0.3f;
            characterController.slopeLimit = 45f;
        }

        InitAnimatorReference();

        if (isLocalPlayer && cameraTransform == null && Camera.main != null)
            cameraTransform = Camera.main.transform;

        if (footIK == null) footIK = GetComponent<HsinFootIK>();
        if (footIK == null) footIK = GetComponentInChildren<HsinFootIK>();
        if (footIK != null)
        {
            // CharacterController must own grounding. Moving the whole root from foot probes
            // bypasses its collision solver and can push Hsin through a slope or terrain.
            footIK.lowerUntilFootTouchesCollider = false;
            footIK.stepUpFromFootContacts = false;
            footIK.disableControllerAutoStep = false;
        }

        if (headLookIK == null) headLookIK = GetComponent<HsinHeadLookIK>();
        if (headLookIK == null) headLookIK = GetComponentInChildren<HsinHeadLookIK>();
        if (headLookIK == null) headLookIK = gameObject.AddComponent<HsinHeadLookIK>();

        planarDir = transform.forward;
        desiredRotation = transform.rotation;
        verticalVelocity = -2f;

        if (GetComponent<HsinWaterInteraction>() == null)
            gameObject.AddComponent<HsinWaterInteraction>();

        if (isLocalPlayer || cameraTransform != null)
        {
            Camera activeCam = (cameraTransform != null) ? cameraTransform.GetComponent<Camera>() : Camera.main;
            if (activeCam != null && activeCam.GetComponent<UnderwaterCameraEffect>() == null)
            {
                activeCam.gameObject.AddComponent<UnderwaterCameraEffect>();
            }
        }

        InitFoxModel();
        CollectHumanMeshes();
        InitVFX();
        ResolveAudio();
        if (animator != null && animator.speed > 0.01f)
            savedAnimatorSpeed = animator.speed;
    }

    private HsinAudio ResolveAudio()
    {
        if (hsinAudio == null)
            hsinAudio = GetComponent<HsinAudio>();
        return hsinAudio;
    }

    private void OnDisable()
    {
        humanAnimParamCache.Invalidate();
        foxAnimParamCache.Invalidate();
        pendingAttackVFX = false;
        ClearDelayedAttackVFX();
        pendingAttackAudio = false;
        pendingBasicAttackHit = false;
        pendingJumpAttackLandingImpact = false;
        footstepTimer = 0f;
        wasMovingForFootsteps = false;
        ClearPendingCombatInputs();
        ClearBotMovementCommand();
        StopBackstepDash();
        externalActionLockCount = 0;
        if (deathCoroutine != null)
        {
            StopCoroutine(deathCoroutine);
            deathCoroutine = null;
        }
        if (isFoxForm || foxVisualActive || foxCoroutine != null)
            ResetFoxFormImmediate();
    }

    private void OnDestroy()
    {
        if (playerEntity == null) return;
        playerEntity.Died -= OnEntityDied;
        playerEntity.Damaged -= OnEntityDamaged;
        playerEntity.StunStateChanged -= OnEntityStunStateChanged;
    }

    /// <summary>Called by the match spawner after applying lobby identity and spawn health.</summary>
    public void ConfigureAsPlayer(string displayName, int newTeamId, bool localPlayer, int startingHealth)
    {
        if (playerEntity == null) playerEntity = GetComponent<PlayerEntity>();
        if (playerEntity == null) playerEntity = gameObject.AddComponent<PlayerEntity>();
        playerEntity.Configure(displayName, newTeamId, localPlayer, startingHealth);

        if (startingHealth > 0 && isDead)
        {
            isDead = false;
            deathHoldingLastFrame = false;
            if (deathCoroutine != null)
            {
                StopCoroutine(deathCoroutine);
                deathCoroutine = null;
            }
            if (animator != null)
                animator.speed = savedAnimatorSpeed > 0.01f ? savedAnimatorSpeed : 1f;
        }

        AnimatorCullingMode desiredCulling = (!Application.isPlaying || localPlayer)
            ? AnimatorCullingMode.AlwaysAnimate
            : AnimatorCullingMode.CullUpdateTransforms;
        if (animator != null) animator.cullingMode = desiredCulling;
        if (foxAnimator != null) foxAnimator.cullingMode = desiredCulling;

        ResetFoxFormImmediate();
    }

    private void OnEntityDamaged(PlayerEntity entity, PlayerDamage damage, int appliedDamage)
    {
        if (appliedDamage <= 0)
            return;

        // Nếu bị mục tiêu khác (không phải HsinMovement tự phát) đánh thường -> vẫn phát attack-hit tại Hsin.
        if (string.Equals(damage.AbilityId, "BasicAttack", System.StringComparison.Ordinal))
        {
            bool sourceIsHsin = damage.Source != null && damage.Source.GetComponent<HsinMovement>() != null;
            if (!sourceIsHsin)
            {
                ResolveAudio()?.PlayAttackHit(entity.GetAimWorldPosition(), transform);
            }
        }
    }

    private void OnEntityDied(PlayerEntity entity)
    {
        ResetFoxFormImmediate();
        Die();
    }

    private void OnEntityStunStateChanged(PlayerEntity entity, bool stunned)
    {
        if (stunned)
        {
            ClearPendingCombatInputs();
            EndAttackLock(clearPendingJumpLanding: true);
            StopBackstepDash();
        }

        if (!animatorReady)
        {
            InitAnimatorReference();
            ValidateAnimator();
        }

        if (animatorReady && animator != null)
        {
            animator.SetBool(P_Stunned, stunned);
            if (stunned)
            {
                animator.ResetTrigger(P_Attack);
                animator.ResetTrigger(P_Jump);
                animator.ResetTrigger(P_Emote);
                animator.ResetTrigger(P_Spell2);
                animator.ResetTrigger(P_Spell3);
                animator.ResetTrigger(P_SpellFox);
                animator.ResetTrigger(P_SpellHuman);

                if (!isFoxForm && animator.HasState(0, S_Stun))
                {
                    AnimatorStateInfo cur = animator.GetCurrentAnimatorStateInfo(0);
                    bool alreadyStun = cur.shortNameHash == S_Stun
                        || (animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).shortNameHash == S_Stun);
                    if (!alreadyStun)
                    {
                        animator.CrossFadeInFixedTime(S_Stun, 0.12f, 0, 0f);
                    }
                }
            }
        }

        if (headLookIK != null)
            headLookIK.suspend = isFoxForm || stunned;
    }

    private void CollectHumanMeshes()
    {
        var allMeshes = GetComponentsInChildren<SkinnedMeshRenderer>(true);
        var allCloths = GetComponentsInChildren<MagicaCloth>(true);
        if (foxModelInstance == null)
        {
            humanMeshes = allMeshes;
            humanCloths = allCloths;
            return;
        }

        var filtered = new List<SkinnedMeshRenderer>(allMeshes.Length);
        Transform foxRoot = foxModelInstance.transform;
        for (int i = 0; i < allMeshes.Length; i++)
        {
            var smr = allMeshes[i];
            if (smr != null && !smr.transform.IsChildOf(foxRoot))
                filtered.Add(smr);
        }
        humanMeshes = filtered.ToArray();

        var filteredCloths = new List<MagicaCloth>(allCloths.Length);
        for (int i = 0; i < allCloths.Length; i++)
        {
            var cloth = allCloths[i];
            if (cloth != null && !cloth.transform.IsChildOf(foxRoot))
                filteredCloths.Add(cloth);
        }
        humanCloths = filteredCloths.ToArray();
    }

    private void InitFoxModel()
    {
        if (foxModelInstance == null)
        {
            if (foxModelPrefab == null)
                foxModelPrefab = ChampionCatalog.ResolveHeroSecondaryFormPrefab("Hsin");
            if (foxModelPrefab == null)
                foxModelPrefab = Resources.Load<GameObject>("Champions/Hsin/Hsin-Fox");

#if UNITY_EDITOR
            if (foxModelPrefab == null)
            {
                foxModelPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Champions/Hsin/Hsin-Fox.prefab");
            }
            if (foxModelPrefab == null)
            {
                foxModelPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Champions/Hsin/Hsin-Fox.fbx");
            }
#endif

            if (foxModelPrefab != null)
            {
                foxModelInstance = Instantiate(foxModelPrefab, transform);
                foxModelInstance.name = foxModelPrefab.name;
            }
            else
            {
                Debug.LogWarning("[HsinMovement] Không tìm thấy prefab Hsin-Fox; kiểm tra trường foxModelPrefab trên Hsin.prefab.", this);
                return;
            }
        }

        foxModelInstance.transform.localPosition = Vector3.zero;
        foxModelInstance.transform.localRotation = Quaternion.identity;
        foxModelInstance.transform.localScale = Vector3.one;
        if (!foxVisualActive)
            foxModelInstance.SetActive(false);

        InitFoxAnimatorReference();
        ValidateFoxAnimator();
    }

    private void InitFoxAnimatorReference()
    {
        if (foxModelInstance == null) return;

        if (foxAnimator == null || foxAnimator == animator)
        {
            foxAnimator = foxModelInstance.GetComponent<Animator>();
            if (foxAnimator == null) foxAnimator = foxModelInstance.GetComponentInChildren<Animator>(true);
        }

#if UNITY_EDITOR
        if (foxAnimator == null)
            foxAnimator = foxModelInstance.AddComponent<Animator>();

        if (foxAnimator.runtimeAnimatorController == null)
        {
            var ctrl = UnityEditor.AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                "Assets/Champions/Hsin/HsinFox_AnimatorController.controller");
            if (ctrl == null) ctrl = TryInvokeFoxAnimatorBuilder();
            if (ctrl != null) foxAnimator.runtimeAnimatorController = ctrl;
        }

        if (foxAnimator.avatar == null)
            foxAnimator.avatar = LoadFoxAvatarInEditor();
#endif

        if (foxAnimator != null)
        {
            foxAnimator.enabled = true;
            foxAnimator.applyRootMotion = false;
            foxAnimator.cullingMode = (!Application.isPlaying || isLocalPlayer)
                ? AnimatorCullingMode.AlwaysAnimate
                : AnimatorCullingMode.CullUpdateTransforms;
        }

        InitFoxIKReferences();
    }

    private void InitFoxIKReferences()
    {
        if (foxModelInstance == null) return;

        if (foxFootIK == null)
        {
            foxFootIK = foxModelInstance.GetComponent<HsinFoxFootIK>();
            if (foxFootIK == null) foxFootIK = foxModelInstance.GetComponentInChildren<HsinFoxFootIK>(true);
            if (foxFootIK == null) foxFootIK = foxModelInstance.AddComponent<HsinFoxFootIK>();
        }

        if (foxHeadLookIK == null)
        {
            foxHeadLookIK = foxModelInstance.GetComponent<HsinFoxHeadLookIK>();
            if (foxHeadLookIK == null) foxHeadLookIK = foxModelInstance.GetComponentInChildren<HsinFoxHeadLookIK>(true);
            if (foxHeadLookIK == null) foxHeadLookIK = foxModelInstance.AddComponent<HsinFoxHeadLookIK>();
        }

        foxFootIK.Initialize();
        foxHeadLookIK.Initialize();
        if (cameraTransform != null)
            foxHeadLookIK.cameraTransform = cameraTransform;

        UpdateFoxIKSuspendState();
    }

    private void UpdateFoxIKSuspendState()
    {
        bool foxInactive = !foxVisualActive || foxEnteringMorph || foxExitingToHuman;
        if (foxFootIK != null)
            foxFootIK.suspend = IsSwimming || !grounded || foxInactive;

        if (foxHeadLookIK != null)
        {
            foxHeadLookIK.suspend = foxInactive;
            if (cameraTransform != null && foxHeadLookIK.cameraTransform == null)
                foxHeadLookIK.cameraTransform = cameraTransform;
        }
    }

    private void ValidateFoxAnimator()
    {
        foxAnimatorReady = false;
        if (foxAnimator == null) return;

#if UNITY_EDITOR
        if (foxAnimator.runtimeAnimatorController is UnityEditor.Animations.AnimatorController edCtrl)
        {
            bool hasRequired = false;
            foreach (var p in edCtrl.parameters)
            {
                if (p.nameHash == P_Gait) { hasRequired = true; break; }
            }

            bool missingMotion = false;
            if (hasRequired)
            {
                foreach (var layer in edCtrl.layers)
                {
                    foreach (var cs in layer.stateMachine.states)
                    {
                        if (cs.state.motion == null) { missingMotion = true; break; }
                    }
                    if (missingMotion) break;
                }
            }

            if ((!hasRequired || missingMotion) && !autoRebuildFoxTried)
            {
                autoRebuildFoxTried = true;
                var rebuilt = TryInvokeFoxAnimatorBuilder();
                if (rebuilt != null) foxAnimator.runtimeAnimatorController = rebuilt;
            }
        }
        else if (foxAnimator.runtimeAnimatorController == null && !autoRebuildFoxTried)
        {
            autoRebuildFoxTried = true;
            var rebuilt = TryInvokeFoxAnimatorBuilder();
            if (rebuilt != null) foxAnimator.runtimeAnimatorController = rebuilt;
        }

        if (foxAnimator.avatar == null)
            foxAnimator.avatar = LoadFoxAvatarInEditor();
#endif

        if (foxAnimator.runtimeAnimatorController == null)
        {
            if (!warnedBadFoxController)
            {
                warnedBadFoxController = true;
                Debug.LogError("[HsinMovement] Hsin-Fox thiếu AnimatorController; chạy Tools/Hsin/Build Fox Animator & Prefab.", this);
            }
            return;
        }

        if (foxAnimator.avatar == null && !warnedBadFoxController)
        {
            warnedBadFoxController = true;
            Debug.LogWarning("[HsinMovement] Animator của Hsin-Fox chưa có Avatar; chạy Tools/Hsin/Build Fox Animator & Prefab để tạo Avatar Generic.", this);
        }

        foxAnimatorReady = true;
    }

#if UNITY_EDITOR
    private static bool autoRebuildFoxTried;

    private static RuntimeAnimatorController TryInvokeFoxAnimatorBuilder()
    {
        var builderType = System.Type.GetType("HsinFoxAnimatorBuilder, Assembly-CSharp-Editor");
        var method = builderType?.GetMethod("Build", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        return method?.Invoke(null, null) as RuntimeAnimatorController;
    }

    private static Avatar LoadFoxAvatarInEditor()
    {
        string[] paths =
        {
            "Assets/Champions/Hsin/Hsin-Fox.fbx",
            "Assets/Champions/Hsin/Animations/Fox/Idle.fbx"
        };
        for (int i = 0; i < paths.Length; i++)
        {
            foreach (var asset in UnityEditor.AssetDatabase.LoadAllAssetsAtPath(paths[i]))
            {
                if (asset is Avatar avatar) return avatar;
            }
        }
        return null;
    }
#endif

    private const string VfxFolder = "Assets/Champions/Hsin/VFX/";
    private const string JumpAttackVfxName = "Jump-Attack";
    private const string HitVfxName = "Hit";
    private const string Spell1VfxName = "Spell1";
    private static readonly string[] SlashVfxNames = { "Attack1", "Attack2", "Attack3", "Attack4" };

    private void InitVFX()
    {
        // Luôn có đúng 4 slot cho Attack1..4 (mảng trong prefab có thể rỗng hoặc thiếu).
        if (slashVFXPrefabs == null || slashVFXPrefabs.Length != SlashVfxNames.Length)
            System.Array.Resize(ref slashVFXPrefabs, SlashVfxNames.Length);

#if UNITY_EDITOR
        // Trong Editor: slot nào chưa gán thì tự lấy từ thư mục VFX của Hsin.
        // (Bản build dùng reference đã gán sẵn trong Hsin.prefab.)
        for (int i = 0; i < SlashVfxNames.Length; i++)
        {
            if (slashVFXPrefabs[i] == null)
                slashVFXPrefabs[i] = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + SlashVfxNames[i] + ".prefab");
        }
        if (jumpAttackVFXPrefab == null)
            jumpAttackVFXPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + JumpAttackVfxName + ".prefab");
        if (hitVFXPrefab == null)
            hitVFXPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + HitVfxName + ".prefab");
        if (spell1VFXPrefab == null)
            spell1VFXPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + Spell1VfxName + ".prefab");
#endif

        for (int i = 0; i < SlashVfxNames.Length; i++)
        {
            if (slashVFXPrefabs[i] == null)
                Debug.LogWarning($"[HsinMovement] Thiếu VFX {SlashVfxNames[i]}: hãy gán prefab trong {VfxFolder} vào slashVFXPrefabs[{i}].", this);
        }
        if (jumpAttackVFXPrefab == null)
            Debug.LogWarning($"[HsinMovement] Thiếu VFX {JumpAttackVfxName}: hãy gán prefab trong {VfxFolder} vào jumpAttackVFXPrefab.", this);
        if (hitVFXPrefab == null)
            Debug.LogWarning($"[HsinMovement] Thiếu VFX {HitVfxName}: hãy gán prefab trong {VfxFolder} vào hitVFXPrefab.", this);
        if (spell1VFXPrefab == null)
            Debug.LogWarning($"[HsinMovement] Thiếu VFX {Spell1VfxName}: hãy gán prefab trong {VfxFolder} vào spell1VFXPrefab.", this);
    }

    public void CollectVfxPrefabs(List<GameObject> prefabs)
    {
        if (prefabs == null) return;
        InitVFX();

        if (slashVFXPrefabs != null)
        {
            for (int i = 0; i < slashVFXPrefabs.Length; i++)
            {
                if (slashVFXPrefabs[i] != null)
                    prefabs.Add(slashVFXPrefabs[i]);
            }
        }
        if (jumpAttackVFXPrefab != null)
            prefabs.Add(jumpAttackVFXPrefab);
        if (hitVFXPrefab != null)
        {
            // Đòn đánh diện rộng có thể trúng nhiều mục tiêu cùng lúc -> prewarm sẵn 3 instance Hit
            for (int i = 0; i < 3; i++)
                prefabs.Add(hitVFXPrefab);
        }
        if (spell1VFXPrefab != null)
            prefabs.Add(spell1VFXPrefab);
    }

    private void Start()
    {
        InitAnimatorReference();
        ValidateAnimator();
        if (animatorReady && animator.HasState(0, Animator.StringToHash("Idle")))
        {
            animator.SetInteger(P_Gait, (int)Gait.Idle);
            animator.SetBool(P_IsMoving, false);
            animator.SetBool(P_Grounded, true);
            animator.Play("Idle", 0, 0f);
            animator.Update(0f);
        }
    }

    private void InitAnimatorReference()
    {
        if (animator == null)
        {
            animator = GetComponent<Animator>();
            if (animator == null)
            {
                foreach (var childAnim in GetComponentsInChildren<Animator>(true))
                {
                    if (foxModelInstance != null && childAnim.transform.IsChildOf(foxModelInstance.transform))
                        continue;
                    animator = childAnim;
                    break;
                }
            }
        }

#if UNITY_EDITOR
        bool animatorSetupChanged = false;
        if (animator != null && animator.runtimeAnimatorController == null)
        {
            var ctrl = UnityEditor.AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                "Assets/Champions/Hsin/Hsin_AnimatorController.controller");
            if (ctrl != null)
            {
                animator.runtimeAnimatorController = ctrl;
                animatorSetupChanged = true;
            }
        }

        if (animator != null && animator.avatar == null)
        {
            foreach (var asset in UnityEditor.AssetDatabase.LoadAllAssetsAtPath("Assets/Champions/Hsin/Hsin.fbx"))
            {
                if (asset is Avatar avatar)
                {
                    animator.avatar = avatar;
                    animatorSetupChanged = true;
                    break;
                }
            }
        }

        if (animator != null && animatorSetupChanged)
        {
            animator.applyRootMotion = false;
            animator.Rebind();
            animator.Update(0f);
            humanAnimParamCache.Invalidate();
        }
#endif

        if (animator != null)
        {
            animator.enabled = true;
            animator.applyRootMotion = false;
            animator.cullingMode = (!Application.isPlaying || isLocalPlayer)
                ? AnimatorCullingMode.AlwaysAnimate
                : AnimatorCullingMode.CullUpdateTransforms;
        }
    }

    private void ValidateAnimator()
    {
        animatorReady = false;
        if (animator == null || animator.runtimeAnimatorController == null) return;

        bool hasGait = false;
        foreach (var p in animator.parameters)
        {
            if (p.nameHash == P_Gait) { hasGait = true; break; }
        }

        if (!hasGait)
        {
#if UNITY_EDITOR
            var builderType = System.Type.GetType("HsinAnimatorBuilder, Assembly-CSharp-Editor");
            if (builderType != null)
            {
                var method = builderType.GetMethod("Build", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (method != null)
                {
                    Debug.Log("[HsinMovement] Controller chưa cập nhật. Đang tự động gọi HsinAnimatorBuilder.Build()...");
                    var newCtrl = method.Invoke(null, null) as RuntimeAnimatorController;
                    if (newCtrl != null)
                    {
                        animator.runtimeAnimatorController = newCtrl;
                        animator.Rebind();
                        humanAnimParamCache.Invalidate();
                        animatorReady = true;
                        return;
                    }
                }
            }
#endif
            if (!warnedBadController)
            {
                warnedBadController = true;
                Debug.LogError("[HsinMovement] Animator Controller cần được dựng lại từ Tools/Hsin/Rebuild Animator Controller.", this);
            }
            return;
        }

#if UNITY_EDITOR
        // Nếu controller có state bị mất clip (tham chiếu tới file .anim đã bị xóa) thì tự dựng lại 1 lần.
        if (!autoRebuildTried && animator.runtimeAnimatorController is UnityEditor.Animations.AnimatorController edCtrl)
        {
            bool missingMotion = false;
            foreach (var layer in edCtrl.layers)
            {
                foreach (var cs in layer.stateMachine.states)
                {
                    if (cs.state.motion == null) { missingMotion = true; break; }
                }
                if (missingMotion) break;
            }

            if (missingMotion)
            {
                autoRebuildTried = true;
                var builderType = System.Type.GetType("HsinAnimatorBuilder, Assembly-CSharp-Editor");
                var method = builderType?.GetMethod("Build", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (method != null)
                {
                    Debug.Log("[HsinMovement] Controller có state thiếu clip. Đang tự động dựng lại bằng HsinAnimatorBuilder.Build()...");
                    var rebuilt = method.Invoke(null, null) as RuntimeAnimatorController;
                    if (rebuilt != null)
                    {
                        animator.runtimeAnimatorController = rebuilt;
                        animator.Rebind();
                        animator.Update(0f);
                        humanAnimParamCache.Invalidate();
                    }
                }
            }
        }
#endif

        animatorReady = true;
    }

    private static bool autoRebuildTried;

    private void Update()
    {
        if (!animatorReady && Time.unscaledTime >= nextAnimatorValidateTime)
        {
            nextAnimatorValidateTime = Time.unscaledTime + 1f;
            InitAnimatorReference();
            ValidateAnimator();
        }

        if (isLocalPlayer && cameraTransform == null && Camera.main != null)
            cameraTransform = Camera.main.transform;

        if (playerEntity != null && playerEntity.IsRemoteNetworkPlayer)
        {
            hasExpectedPos = false;
            return;
        }

        if (isDead)
        {
            if (footIK != null) footIK.suspend = true;
            if (headLookIK != null) headLookIK.suspend = true;
            UpdateFoxIKSuspendState();
            HandleDeadOnGround(Time.deltaTime);
            expectedPos = transform.position;
            expectedRot = transform.rotation;
            hasExpectedPos = true;
            return;
        }

        TickCooldowns(Time.deltaTime);
        TickPendingBasicAttackHit(Time.deltaTime);
        TickDelayedAttackVFX(Time.deltaTime);

        KeyState keys = ReadKeys();
        CacheAnimatorState();
        UpdateWaterState();
        UpdateAttackLock(Time.deltaTime);
        ApplyBotFacingOverride(keys, Time.deltaTime);

        // Xử lý tấn công và kỹ năng
        HandleCombat(keys, Time.deltaTime);

        if (IsSwimming) HandleSwim(keys, Time.deltaTime);
        else HandleGround(keys, Time.deltaTime);

        grounded = !IsSwimming && (characterController.isGrounded || airTime < airborneDelay);
        TryTriggerJumpAttackLandingImpact();
        UpdateJumpAttackLandingCompletion();
        UpdateFootstepAudio(Time.deltaTime);
        UpdateAnimatorParameters(keys);
        FlushPendingAttackAudio();
        FlushPendingAttackVFX();

        bool stunnedNow = playerEntity != null && playerEntity.IsStunned;
        if (footIK != null) footIK.suspend = IsSwimming || !grounded || isFoxForm;
        if (headLookIK != null) headLookIK.suspend = isFoxForm || stunnedNow;
        UpdateFoxIKSuspendState();

        // Ghi nhớ vị trí sau khi CharacterController di chuyển để phát hiện bị ghi đè (Animator root curve...)
        expectedPos = transform.position;
        expectedRot = transform.rotation;
        hasExpectedPos = true;
    }

    // Animator cập nhật SAU Update và TRƯỚC LateUpdate. Nếu clip có curve vị trí trên root (xuất từ Blender)
    // thì nó sẽ đặt nhân vật về lại chỗ cũ mỗi frame => đứng im dù CharacterController đã Move.
    private void LateUpdate()
    {
        // Nhân vật đồng bộ từ xa qua P2P do P2PRemotePlayerProxy toàn quyền di chuyển & chống drift.
        if (playerEntity != null && playerEntity.IsRemoteNetworkPlayer) return;
        if (!hasExpectedPos || characterController == null || !characterController.enabled) return;

        Vector3 drift = transform.position - expectedPos;
        // Dùng Dot thay vì Quaternion.Angle để tránh Mathf.Acos mỗi frame trên 10 nhân vật (cos(0.05°/2) ≈ 0.9999999).
        bool rotDrift = Mathf.Abs(Quaternion.Dot(transform.rotation, expectedRot)) < 0.9999999f;
        if (drift.sqrMagnitude < 0.0000001f && !rotDrift) return;

        // Không can thiệp nếu HsinFootIK đang chủ động dịch root (các cờ này mặc định tắt).
        if (footIK != null && (footIK.lowerUntilFootTouchesCollider || footIK.stepUpFromFootContacts)) return;

        if (!warnedDrift)
        {
            warnedDrift = true;
            Debug.LogWarning($"[HsinMovement] {name}: vị trí bị ghi đè sau khi di chuyển (lệch {drift.magnitude:F3}m/frame). " +
                             "Nhiều khả năng clip animation có curve vị trí trên root. Đang tự khôi phục vị trí.", this);
        }

        characterController.enabled = false;
        transform.SetPositionAndRotation(expectedPos, expectedRot);
        characterController.enabled = true;
    }

    private KeyState ReadKeys()
    {
        var k = new KeyState();
        if (!isLocalPlayer)
        {
            if ((!hasBotControlInput && !botBasicAttackPending && !botSpell1Pending)
                || MatchManager.IsMatchLoading
                || (playerEntity != null && (playerEntity.IsSpawnControlLocked || playerEntity.IsRemoteNetworkPlayer))
                || (MatchManager.Instance != null && MatchManager.Instance.isGameOver))
                return k;

            Vector3 worldDir = hasBotControlInput ? botControlInput.WorldMoveDirection : Vector3.zero;
            worldDir.y = 0f;
            if (worldDir.sqrMagnitude > 1f)
                worldDir.Normalize();

            k.hasWorldMove = true;
            k.worldMove = worldDir;
            k.move = new Vector2(worldDir.x, worldDir.z);
            k.shiftHeld = hasBotControlInput && botControlInput.Sprint;
            k.ctrlHeld = hasBotControlInput && botControlInput.Walk;
            k.jumpDown = hasBotControlInput && botControlInput.JumpPressed;
            k.attackDown = botBasicAttackPending;
            k.spell1Down = botSpell1Pending;
            k.hasFacingOverride = hasBotControlInput && botControlInput.HasFacingOverride;
            k.facingDirection = hasBotControlInput ? botControlInput.FacingDirection : Vector3.zero;
            k.anyKey = worldDir.sqrMagnitude > 0.01f || k.jumpDown || k.attackDown || k.spell1Down;

            // Tiêu thụ các trigger 1-frame của bot để tránh lặp lại nếu AI không ghi đè ngay frame sau
            botControlInput.JumpPressed = false;
            botBasicAttackPending = false;
            botSpell1Pending = false;
            return k;
        }

        if (MatchManager.IsInputBlocked || (playerEntity != null && playerEntity.IsSpawnControlLocked)) return k; // đang mở menu, tải trận hoặc khóa spawn không được đọc phím của người chơi

#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        var mouse = Mouse.current;
        if (kb != null)
        {
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) k.move.y += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) k.move.y -= 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) k.move.x -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) k.move.x += 1f;

            k.shiftHeld = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
            k.ctrlHeld  = kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
            k.ctrlDown  = kb.leftCtrlKey.wasPressedThisFrame || kb.rightCtrlKey.wasPressedThisFrame;
            k.jumpDown  = kb.spaceKey.wasPressedThisFrame;
            k.anyKey    = kb.anyKey.isPressed;

            k.spell1Down = kb.qKey.wasPressedThisFrame;
        }
        if (mouse != null)
        {
            k.attackDown = mouse.leftButton.wasPressedThisFrame;
            k.dashDown   = mouse.rightButton.wasPressedThisFrame;
        }
#endif

        try
        {
            if (k.move == Vector2.zero)
            {
                float h = Input.GetAxisRaw("Horizontal");
                float v = Input.GetAxisRaw("Vertical");
                if (Mathf.Abs(h) > 0.05f || Mathf.Abs(v) > 0.05f) k.move = new Vector2(h, v);
            }

            k.shiftHeld  |= Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool ctrl     = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            k.ctrlHeld   |= ctrl;
            k.ctrlDown   |= Input.GetKeyDown(KeyCode.LeftControl) || Input.GetKeyDown(KeyCode.RightControl);
            k.jumpDown   |= Input.GetKeyDown(KeyCode.Space);
            k.anyKey     |= Input.anyKey;

            k.attackDown |= Input.GetMouseButtonDown(0);
            k.dashDown   |= Input.GetMouseButtonDown(1);
            k.spell1Down |= Input.GetKeyDown(KeyCode.Q);
        }
        catch { }

        if (k.dashDown)
        {
            if (cachedHsinCombat == null) cachedHsinCombat = GetComponent<HsinCombat>();
            if (cachedHsinCombat != null && (cachedHsinCombat.IsHoldingTargetedSkillPreview || cachedHsinCombat.WasPreviewCancelledThisFrame))
            {
                k.dashDown = false;
            }
            if (UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject())
            {
                k.dashDown = false;
            }
        }

        k.move = Vector2.ClampMagnitude(k.move, 1f);
        return k;
    }

    private Vector3 ResolveMoveDirection(KeyState keys)
    {
        if (keys.hasWorldMove)
        {
            Vector3 d = keys.worldMove;
            d.y = 0f;
            return d.sqrMagnitude > 0.0001f ? d.normalized : Vector3.zero;
        }

        return CameraRelative(keys.move);
    }

    private void ApplyBotFacingOverride(KeyState keys, float dt)
    {
        if (!keys.hasFacingOverride || isDead || IsExternallyActionLocked || backstepActive || IsJumpAttackLocked)
            return;
        if (playerEntity != null && playerEntity.IsStunned)
            return;

        Vector3 dir = keys.facingDirection;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.0001f)
            return;
        dir.Normalize();

        if (keys.attackDown)
        {
            SetAimAssistFacing(dir);
        }
        else if (keys.move.sqrMagnitude <= 0.01f)
        {
            Quaternion targetRot = Quaternion.LookRotation(dir, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRot, rotationSpeed * Mathf.Max(0f, dt));
            desiredRotation = transform.rotation;
            planarDir = transform.forward;
            planarDir.y = 0f;
            if (planarDir.sqrMagnitude > 0.0001f)
                planarDir.Normalize();
        }
    }

    private Vector3 CameraRelative(Vector2 input)
    {
        if (cameraTransform != null)
        {
            Vector3 f = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
            if (f.sqrMagnitude < 0.001f)
                f = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            if (f.sqrMagnitude < 0.001f)
                f = Vector3.forward;

            Vector3 r = Vector3.Cross(Vector3.up, f).normalized;
            return (f * input.y + r * input.x).normalized;
        }
        return new Vector3(input.x, 0f, input.y).normalized;
    }

    // ═════════════════════════ Di chuyển trên cạn ═════════════════════════
    private void HandleGround(KeyState keys, float dt)
    {
        // Đang bị choáng hoặc đang thi triển chiêu đứng yên (ví dụ Spell3 / R): dừng toàn bộ di chuyển ngang.
        bool stunned = playerEntity != null && playerEntity.IsStunned;
        if (stunned || IsExternallyActionLocked)
        {
            if (stunned)
            {
                StopBackstepDash();
                playerStamina?.CancelDash();
            }
            playerStamina?.Tick(dt, false);
            HandleRootedOnGround(dt);
            return;
        }

        // Đang lùi về sau (ví dụ Spell2 / E): đẩy mượt theo hướng lùi, giữ nguyên hướng nhìn mục tiêu.
        if (backstepActive)
        {
            playerStamina?.CancelDash();
            playerStamina?.Tick(dt, false);
            HandleBackstepDash(dt);
            return;
        }

        // Jump-Attack: giữ nguyên khóa cứng hoàn toàn (lơ lửng -> rơi nhanh -> hết animation).
        if (attackLocked)
        {
            playerStamina?.CancelDash();
            playerStamina?.Tick(dt, false);
            HandleAttackLocked(dt);
            return;
        }

        // Kiểm tra lướt nhanh về phía trước (Chuột phải, không cần giữ Shift, cooldown 1.5s, tốn nhiều thể lực)
        if (keys.dashDown && playerStamina != null && !IsSwimming)
        {
            Vector3 desiredDashDir = keys.move.sqrMagnitude > 0.01f ? ResolveMoveDirection(keys) : transform.forward;
            if (playerStamina.TryStartDash(desiredDashDir, out Vector3 resolvedDashDir))
            {
                walkToggled = false;
                attackMovePauseRemaining = 0f;
                playerEntity?.AimAssist?.CancelPendingApproach();
                SetAimAssistFacing(resolvedDashDir);
            }
        }

        if (playerStamina != null && playerStamina.IsDashing)
        {
            HandleForwardDash(dt);
            return;
        }

        // Đánh thường trên mặt đất: chỉ khựng lại một khắc ngắn rồi cho phép di chuyển tiếp ngay.
        if (attackMovePauseRemaining > 0f)
        {
            playerStamina?.Tick(dt, false);
            HandleGroundAttackHitch(keys, dt);
            return;
        }

        bool exhaustedWalk = playerStamina != null && playerStamina.IsSystemActive && playerStamina.IsExhausted;

        // Ctrl: bật/tắt đi bộ — Shift (bấm hoặc giữ): hủy đi bộ, quay lại Run (khi không bị kiệt sức)
        bool walkMode = exhaustedWalk || ResolveWalkMode(keys);

        bool rawInput = keys.move.sqrMagnitude > 0.01f;
        Vector3 autoApproachDir = Vector3.zero;
        bool hasAutoApproach = !rawInput
            && playerEntity != null
            && playerEntity.AimAssist != null
            && playerEntity.AimAssist.TryGetAutoApproachDirection(out autoApproachDir);

        if (rawInput)
        {
            noInputTimer = 0f;
            Vector3 d = ResolveMoveDirection(keys);
            if (d.sqrMagnitude > 0.001f) lastDesiredDir = d;
        }
        else if (hasAutoApproach)
        {
            noInputTimer = 0f;
            lastDesiredDir = autoApproachDir;
        }
        else
        {
            noInputTimer += dt;
        }

        bool wantsMove = lastDesiredDir.sqrMagnitude > 0.001f && (rawInput || hasAutoApproach || noInputTimer < stopGraceTime);
        desiredDir = wantsMove ? lastDesiredDir : Vector3.zero;

        bool canSprintNow = playerStamina == null || playerStamina.CanSprint;
        bool isTryingSprint = wantsMove && keys.shiftHeld && canSprintNow && !exhaustedWalk;
        playerStamina?.Tick(dt, isTryingSprint);
        // Nếu vừa tụt thể lực về 0 ngay frame này -> rơi vào Walk lập tức
        exhaustedWalk = playerStamina != null && playerStamina.IsSystemActive && playerStamina.IsExhausted;
        if (exhaustedWalk)
        {
            walkMode = true;
            isTryingSprint = false;
        }

        // Gait
        Gait target;
        if (!wantsMove) target = Gait.Idle;
        else if (exhaustedWalk) target = Gait.Walk;
        else if (isTryingSprint) target = Gait.Sprint;
        else if (!hasAutoApproach && walkMode) target = Gait.Walk;
        else target = Gait.Run;

        sprintTimer = target == Gait.Sprint ? sprintTimer + dt : 0f;
        gait = target;

        // Xoay người mượt mà theo hướng di chuyển
        if (desiredDir.sqrMagnitude > 0.001f)
        {
            Quaternion tr = Quaternion.LookRotation(desiredDir, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, tr, rotationSpeed * dt);
        }

        // Tốc độ
        float targetSpeed = 0f;
        switch (gait)
        {
            case Gait.Walk:   targetSpeed = walkSpeed; break;
            case Gait.Run:    targetSpeed = runSpeed; break;
            case Gait.Sprint: targetSpeed = sprintSpeed * SprintFactor(); break;
        }

        float rate = targetSpeed > currentSpeed ? acceleration : deceleration;
        currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, rate * dt);

        if (IsInWater && CurrentWaterDepth > 0.05f)
        {
            float w = Mathf.Clamp01(CurrentWaterDepth / swimEnterDepth);
            currentSpeed *= Mathf.Lerp(1.0f, wadingMinSpeedFactor, w);
        }

        Vector3 moveDir = desiredDir.sqrMagnitude > 0.001f ? desiredDir : planarDir;
        moveDir.y = 0f;
        if (moveDir.sqrMagnitude > 0.001f) planarDir = moveDir.normalized;

        // Trọng lực & Nhảy: Khi ở dưới nước KHÔNG THỂ NHẢY
        if (characterController.isGrounded)
        {
            airTime = 0f;
            if (verticalVelocity < 0f) verticalVelocity = -2f;

            // Chỉ cho phép nhảy khi KHÔNG ở dưới nước
            if (keys.jumpDown && !IsSwimming)
            {
                playerEntity?.AimAssist?.CancelPendingApproach();
                verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
                airTime = airborneDelay;
                if (!isFoxForm && !foxVisualActive)
                    ResolveAudio()?.PlayJumpGrunt();
            }
        }
        else
        {
            airTime += dt;
            verticalVelocity += gravity * dt;
        }

        currentPlanarVelocity = planarDir * currentSpeed;
        if (playerEntity != null) playerEntity.SetPlanarVelocity(currentPlanarVelocity);
        PlayerCollisionPush activePush = ResolveCollisionPush();
        Vector3 movementVelocity = activePush != null
            ? activePush.GetPlanarVelocityWithPush(currentPlanarVelocity, dt)
            : currentPlanarVelocity;
        Vector3 motion = movementVelocity + Vector3.up * verticalVelocity;
        // Bot đang đứng yên trên mặt đất không cần gọi PhysX CharacterController.Move() mỗi frame
        // (giảm 9 lượt quét va chạm Terrain/nhân vật mỗi frame; vẫn kiểm tra lại mỗi 0.5s).
        if (!isLocalPlayer
            && characterController.isGrounded
            && movementVelocity.sqrMagnitude < 0.000001f
            && !keys.jumpDown
            && !IsSwimming
            && verticalVelocity <= 0f
            && !backstepActive
            && Time.unscaledTime < nextIdleGroundVerifyTime)
        {
            return;
        }
        if (!isLocalPlayer && characterController.isGrounded && movementVelocity.sqrMagnitude < 0.000001f)
            nextIdleGroundVerifyTime = Time.unscaledTime + 0.5f;

        MoveOnGround(motion * dt);
    }

    /// <summary>
    /// Quy tắc đi bộ trên mặt đất:
    /// - Ctrl: bật/tắt chế độ đi bộ (toggleWalk) hoặc giữ để đi bộ (khi toggleWalk tắt).
    /// - Shift (bấm hoặc giữ): hủy chế độ đi bộ đã bật, nên khi thả Shift nhân vật ở trạng thái Run chứ không quay lại Walk.
    /// Shift được xử lý sau Ctrl để nếu bấm cùng lúc thì Shift thắng.
    /// </summary>
    private bool ResolveWalkMode(KeyState keys)
    {
        if (!toggleWalk)
            return keys.ctrlHeld;

        if (keys.ctrlDown) walkToggled = !walkToggled;
        if (keys.shiftHeld) walkToggled = false;
        return walkToggled || keys.ctrlHeld;
    }

    private void MoveOnGround(Vector3 displacement)
    {
        lastPreClampVerticalVelocity = verticalVelocity;
        characterController.Move(displacement);
        if (characterController.isGrounded && verticalVelocity < 0f)
        {
            verticalVelocity = -2f;
            airTime = 0f;
        }
    }

    private float SprintFactor()
    {
        if (playerStamina != null && playerStamina.IsDashing)
            return playerStamina.DashAnimSpeedMultiplier;
        if (sprintTimer <= sprintBurstDuration) return sprintBurstMultiplier;
        float t = Mathf.Clamp01((sprintTimer - sprintBurstDuration) / Mathf.Max(0.01f, sprintSettleDuration));
        return Mathf.Lerp(sprintBurstMultiplier, 1f, Mathf.SmoothStep(0f, 1f, t));
    }

    private void HandleForwardDash(float dt)
    {
        float safeDt = Mathf.Max(0f, dt);
        playerStamina.Tick(safeDt, false);

        Vector3 dir = playerStamina.DashDirection;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.0001f) dir = transform.forward;
        else dir.Normalize();

        gait = Gait.Sprint;
        sprintTimer = 0f;
        noInputTimer = 0f;
        desiredDir = dir;
        lastDesiredDir = dir;
        planarDir = dir;

        Quaternion tr = Quaternion.LookRotation(dir, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, tr, rotationSpeed * 2f * safeDt);

        float dashSpeed = sprintSpeed * playerStamina.DashSpeedMultiplier;
        currentSpeed = dashSpeed;

        if (characterController.isGrounded)
        {
            airTime = 0f;
            if (verticalVelocity < 0f) verticalVelocity = -2f;
        }
        else
        {
            airTime += safeDt;
            verticalVelocity += gravity * safeDt;
        }

        currentPlanarVelocity = dir * dashSpeed;
        if (playerEntity != null) playerEntity.SetPlanarVelocity(currentPlanarVelocity);
        PlayerCollisionPush activePush = ResolveCollisionPush();
        Vector3 movementVelocity = activePush != null
            ? activePush.GetPlanarVelocityWithPush(currentPlanarVelocity, safeDt)
            : currentPlanarVelocity;
        MoveOnGround((movementVelocity + Vector3.up * verticalVelocity) * safeDt);
    }

    // ═════════════════════════ Chiến đấu (Combat & Spells) ═════════════════════════
    private float bufferedAttackTimer;
    private float bufferedSpell1Timer;
    private float interAttackMoveRemaining;
    private float lastAttackEndTime = -10f;
    private int executedAttackCount;

    public bool HasBufferedAttack => bufferedAttackTimer > 0f;
    public bool HasBufferedSpell1 => bufferedSpell1Timer > 0f;
    public float InterAttackMoveRemaining => interAttackMoveRemaining;
    public int ExecutedAttackCount => executedAttackCount;

    private void ClearPendingCombatInputs()
    {
        bufferedAttackTimer = 0f;
        bufferedSpell1Timer = 0f;
        interAttackMoveRemaining = 0f;
        if (playerEntity != null && playerEntity.AimAssist != null)
            playerEntity.AimAssist.CancelPendingApproach();
    }

    private void HandleCombat(KeyState keys, float dt, Camera overrideCamera = null)
    {
        // Chặn toàn bộ đầu vào tấn công/kỹ năng khi bơi, bị choáng, hoặc đang thi triển chiêu đứng yên (Spell3).
        bool stunned = playerEntity != null && playerEntity.IsStunned;
        if (IsSwimming || stunned || IsExternallyActionLocked)
        {
            ClearPendingCombatInputs();
            return;
        }

        // Đang thực hiện Jump-Attack (chưa kết thúc animation Jump-Attack hoặc chưa tiếp đất):
        // chặn hoàn toàn mọi đầu vào tấn công/kỹ năng khác và không lưu buffer.
        if (IsJumpAttackLocked)
        {
            ClearPendingCombatInputs();
            return;
        }

        if (bufferedSpell1Timer > 0f)
        {
            bufferedSpell1Timer = Mathf.Max(0f, bufferedSpell1Timer - dt);
        }

        // 1. Phím Q: Hóa cáo trong 9 giây (hồi chiêu 24s), có thể bấm Q lại để trở về dạng Human sớm hơn.
        if (keys.spell1Down)
        {
            if (isFoxForm)
            {
                RequestEarlyExitFoxForm();
                return;
            }

            if (foxCooldownRemaining > 0f)
                return;

            if (IsAttackLocked)
            {
                bufferedSpell1Timer = attackInputBufferDuration;
                return;
            }

            ClearPendingCombatInputs();
            TriggerFoxTransform();
            return;
        }

        if (!IsAttackLocked && bufferedSpell1Timer > 0f && !isFoxForm && foxCooldownRemaining <= 0f)
        {
            ClearPendingCombatInputs();
            TriggerFoxTransform();
            return;
        }

        if (isFoxForm)
        {
            ClearPendingCombatInputs();
            return;
        }

        bool hasMoveInput = keys.move.sqrMagnitude > 0.01f;
        if (bufferedAttackTimer > 0f)
        {
            bufferedAttackTimer = Mathf.Max(0f, bufferedAttackTimer - dt);
        }

        if (!IsAttackLocked)
        {
            if (hasMoveInput && interAttackMoveRemaining > 0f)
            {
                interAttackMoveRemaining = Mathf.Max(0f, interAttackMoveRemaining - dt);
            }
            else if (!hasMoveInput && interAttackMoveRemaining > 0f && Time.time - lastAttackEndTime > comboWindow)
            {
                interAttackMoveRemaining = 0f;
            }
        }

        PlayerAimAssist aimAssist = playerEntity != null ? playerEntity.AimAssist : null;
        if (aimAssist != null && aimAssist.IsApproachingTarget && !IsAttackLocked)
        {
            // Người chơi tự bấm nhảy hoặc tự bấm di chuyển lệch/ngược hướng mục tiêu khi không còn spam click -> hủy tự chạy áp sát.
            if (keys.jumpDown)
            {
                aimAssist.CancelPendingApproach();
            }
            else if (hasMoveInput && !keys.attackDown && bufferedAttackTimer <= 0f)
            {
                Vector3 manualDir = CameraRelative(keys.move);
                if (aimAssist.TryGetAutoApproachDirection(out Vector3 toTargetDir)
                    && Vector3.Dot(manualDir, toTargetDir) < 0.35f)
                {
                    aimAssist.CancelPendingApproach();
                }
            }

            if (aimAssist.TryConsumePendingAction(out AimAssistPendingActionType readyAction, out _))
            {
                if (readyAction == AimAssistPendingActionType.BasicAttack)
                {
                    ExecuteBasicAttackNow();
                    return;
                }
            }
        }

        // 2. Click chuột trái: Đòn đánh thường
        // QUY TẮC: Khi ở dưới nước KHÔNG THỂ TẤN CÔNG; Khi ở trạng thái cáo KHÔNG THỂ TẤN CÔNG.
        // - Jump-Attack: khóa hoàn toàn tới khi hết Jump-Attack.
        // - Các animation đánh trên mặt đất (Attack1..4, v.v.): chỉ khựng di chuyển một khắc ngắn (attackMovePauseDuration),
        //   nhưng đòn đánh tiếp theo vẫn chờ đủ 1/2 animation đòn trước (IsAttackCooldownActive) và lưu click vào buffer.
        if (keys.attackDown)
        {
            if (attackLocked && (attackLockInAir || attackLockIsJumpAttack))
                return;

            if (IsAttackLocked || IsAttackCooldownActive)
            {
                bufferedAttackTimer = attackInputBufferDuration;
                return;
            }

            if (hasMoveInput && grounded && interAttackMoveRemaining > 0f)
            {
                // Đang trong quãng di chuyển ngắn giữa các đòn đánh:
                // lưu lệnh click vào buffer để nhân vật di chuyển một đoạn ngắn trước rồi mới tung đòn tiếp theo.
                bufferedAttackTimer = attackInputBufferDuration;
                return;
            }

            TryInitiateBasicAttack(allowAutoApproach: grounded, overrideCamera: overrideCamera);
            return;
        }

        // 3. Nếu đang có lệnh đánh chờ trong buffer và đã hết khựng + hết hồi 1/2 animation đòn trước:
        //    - Khi người chơi vẫn giữ phím di chuyển trên mặt đất: đợi hết quãng bước ngắn (interAttackMoveRemaining <= 0) rồi mới đánh.
        //    - Khi người chơi không bấm di chuyển (hoặc đang trên không): thực hiện đòn ngay sau khi đạt mốc 1/2.
        if (!IsAttackLocked && !IsAttackCooldownActive && bufferedAttackTimer > 0f
            && (!hasMoveInput || !grounded || interAttackMoveRemaining <= 0f))
        {
            bufferedAttackTimer = 0f;
            TryInitiateBasicAttack(allowAutoApproach: grounded, overrideCamera: overrideCamera);
        }
    }

    private void TryInitiateBasicAttack(bool allowAutoApproach, Camera overrideCamera = null)
    {
        if (playerEntity != null && playerEntity.IsLocalPlayer)
        {
            AimAssistActionResult result = playerEntity.EnsureAimAssist().RequestBasicAttack(
                attackRangeOverride: playerEntity.AttackRange,
                onReadyToExecute: null,
                overrideCamera: overrideCamera,
                allowAutoApproach: allowAutoApproach);

            if (result == AimAssistActionResult.Blocked || result == AimAssistActionResult.Approaching)
                return;
        }

        ExecuteBasicAttackNow();
    }

    private static int GetGroundAttackStateHash(int attackIndex)
    {
        switch (attackIndex)
        {
            case 1:  return S_Attack1;
            case 2:  return S_Attack2;
            case 3:  return S_Attack3;
            case 4:  return S_Attack4;
            default: return S_Attack1;
        }
    }

    /// <summary>
    /// Thực thi đòn đánh thường ngay lập tức (combo 1..4):
    /// - Lần đầu click chuột: ngẫu nhiên 1 trong 4 đòn (Attack 1..4).
    /// - Tấn công liên tục (trong vòng comboWindow): phát tuần tự (VD: 3 -> 4 -> 1 -> 2 -> 3...).
    /// </summary>
    private void ExecuteBasicAttackNow()
    {
        float timeSinceLast = Time.time - lastAttackTime;

        if (timeSinceLast > comboWindow)
        {
            // Lần đầu hoặc đã hết combo window: chọn ngẫu nhiên 1..4
            currentAttackIndex = Random.Range(1, 5);
            // Tránh chọn trùng đúng state Attack đang chạy (AnyState -> AttackN có CanTransitionToSelf = false).
            if (animatorReady && grounded && curInfo.IsTag(TagAttack)
                && curInfo.shortNameHash == GetGroundAttackStateHash(currentAttackIndex))
            {
                currentAttackIndex = (currentAttackIndex % 4) + 1;
            }
        }
        else
        {
            // Nhấp liên tục: phát lần lượt 1 -> 2 -> 3 -> 4 -> 1
            currentAttackIndex = (currentAttackIndex % 4) + 1;
        }

        lastAttackTime = Time.time;
        executedAttackCount++;
        bufferedAttackTimer = 0f;
        interAttackMoveRemaining = 0f;

        if (animatorReady && animator != null)
        {
            animator.SetInteger(P_AttackIndex, currentAttackIndex);
            if (!grounded && animator.HasState(0, S_JumpAttack))
            {
                // Vào thẳng Jump-Attack để không bị kẹt chờ transition Jump đang chạy dở hay sót trigger Attack.
                animator.ResetTrigger(P_Attack);
                animator.ResetTrigger(P_Jump);
                animator.CrossFadeInFixedTime(S_JumpAttack, 0.035f, 0, 0f);
            }
            else
            {
                int targetAttackHash = grounded ? GetGroundAttackStateHash(currentAttackIndex) : S_JumpAttack;
                bool reEnteringSameState = !inTransition && curInfo.shortNameHash == targetAttackHash;
                if (reEnteringSameState && animator.HasState(0, targetAttackHash))
                {
                    animator.ResetTrigger(P_Attack);
                    animator.CrossFadeInFixedTime(targetAttackHash, 0.06f, 0, 0f);
                }
                else
                {
                    animator.SetTrigger(P_Attack);
                }
            }
            BeginAttackLock();
        }

        // VFX & âm thanh đòn đánh được phát ở cuối Update (sau khi Grounded đã đồng bộ với Animator).
        pendingAttackAudio = true;
        pendingAttackVFX = true;
        pendingAttackIndex = currentAttackIndex;

        if (isLocalPlayer && Game.Networking.P2PNetworkManager.Instance != null && Game.Networking.P2PNetworkManager.Instance.IsOnlineMatchActive && playerEntity != null)
            Game.Networking.P2PNetworkManager.Instance.BroadcastCombatEvent(playerEntity.NetworkSlotIndex, 1, (byte)currentAttackIndex);
    }

    /// <summary>Hàm hỗ trợ kiểm thử trong EditMode cho luồng tự chạy vào tầm & bước di chuyển khi spam click.</summary>
    public void StepCombatAndMovementForTest(
        Vector2 moveInput,
        bool attackDown,
        float dt,
        Camera overrideCamera = null,
        bool forceGrounded = true)
    {
        if (characterController == null) characterController = GetComponent<CharacterController>();
        if (playerEntity == null) playerEntity = GetComponent<PlayerEntity>();
        if (isDead)
        {
            HandleDeadOnGround(dt);
            return;
        }
        TickPendingBasicAttackHit(dt);
        grounded = forceGrounded;
        var keys = new KeyState { move = Vector2.ClampMagnitude(moveInput, 1f), attackDown = attackDown };
        HandleCombat(keys, dt, overrideCamera);
        HandleGround(keys, dt);
        TryTriggerJumpAttackLandingImpact();
        UpdateJumpAttackLandingCompletion();
        UpdateFootstepAudio(dt);
        prevGrounded = grounded;
        FlushPendingAttackAudio();
    }

    /// <summary>Hàm hỗ trợ kiểm thử trong EditMode với Animator thật (chạy đầy đủ luồng Update của HsinMovement).</summary>
    public void StepFullFrameWithAnimatorForTest(
        Vector2 moveInput,
        bool attackDown,
        float dt,
        bool jumpDown = false,
        bool spell1Down = false,
        Camera overrideCamera = null,
        bool? forceGrounded = null,
        bool shiftHeld = false,
        bool ctrlHeld = false,
        bool dashDown = false)
    {
        if (characterController == null) characterController = GetComponent<CharacterController>();
        if (playerEntity == null) playerEntity = GetComponent<PlayerEntity>();
        if (playerStamina == null) playerStamina = GetComponent<PlayerStamina>();
        if (!animatorReady)
        {
            InitAnimatorReference();
            ValidateAnimator();
        }

        if (animatorReady && animator != null && dt > 0f)
            animator.Update(dt);

        if (isDead)
        {
            if (footIK != null) footIK.suspend = true;
            if (headLookIK != null) headLookIK.suspend = true;
            HandleDeadOnGround(dt);
            return;
        }

        TickPendingBasicAttackHit(dt);

        if (forceGrounded.HasValue)
            grounded = forceGrounded.Value;

        CacheAnimatorState();
        if (useManualWaterLevel)
            UpdateWaterState();
        UpdateAttackLock(dt);

        var keys = new KeyState
        {
            move = Vector2.ClampMagnitude(moveInput, 1f),
            shiftHeld = shiftHeld,
            ctrlHeld = ctrlHeld,
            attackDown = attackDown,
            dashDown = dashDown,
            jumpDown = jumpDown,
            spell1Down = spell1Down,
            anyKey = moveInput.sqrMagnitude > 0.01f || attackDown || dashDown || jumpDown || spell1Down
        };

        HandleCombat(keys, dt, overrideCamera);
        if (IsSwimming) HandleSwim(keys, dt);
        else HandleGround(keys, dt);

        if (forceGrounded.HasValue)
            grounded = forceGrounded.Value;
        else
            grounded = !IsSwimming && (characterController.isGrounded || airTime < airborneDelay);

        TryTriggerJumpAttackLandingImpact();
        UpdateJumpAttackLandingCompletion();
        UpdateFootstepAudio(dt);
        UpdateAnimatorParameters(keys);
        FlushPendingAttackAudio();

        if (useManualWaterLevel)
        {
            var waterInteraction = GetComponent<HsinWaterInteraction>();
            if (waterInteraction != null && waterInteraction.enabled)
                waterInteraction.StepWaterInteraction(dt);
        }
    }

    /// <summary>Hàm hỗ trợ kiểm thử EditMode cho bot: tiêu thụ BotMovementCommand đã đặt và bước 1 frame di chuyển/chiến đấu.</summary>
    public void StepBotControlFrameForTest(float dt, bool? forceGrounded = true)
    {
        if (characterController == null) characterController = GetComponent<CharacterController>();
        if (playerEntity == null) playerEntity = GetComponent<PlayerEntity>();
        if (isDead)
        {
            HandleDeadOnGround(dt);
            return;
        }

        TickCooldowns(dt);
        TickPendingBasicAttackHit(dt);

        if (forceGrounded.HasValue)
            grounded = forceGrounded.Value;

        KeyState keys = ReadKeys();
        CacheAnimatorState();
        if (useManualWaterLevel)
            UpdateWaterState();
        UpdateAttackLock(dt);
        ApplyBotFacingOverride(keys, dt);

        HandleCombat(keys, dt);
        if (IsSwimming) HandleSwim(keys, dt);
        else HandleGround(keys, dt);

        if (forceGrounded.HasValue)
            grounded = forceGrounded.Value;
        else
            grounded = !IsSwimming && (characterController.isGrounded || airTime < airborneDelay);

        TryTriggerJumpAttackLandingImpact();
        UpdateJumpAttackLandingCompletion();
        UpdateFootstepAudio(dt);
        if (animatorReady)
            UpdateAnimatorParameters(keys);
        FlushPendingAttackAudio();
    }

    public void ForceBeginAttackLockForTest(bool inAir = false)
    {
        grounded = !inAir;
        CacheAnimatorState();
        BeginAttackLock();
        attackLockAwaitStateChange = false;
    }

    public void ForceEndAttackLockForTest()
    {
        EndAttackLock(clearPendingJumpLanding: true);
    }

    // ═════════════════════════ Khóa ngoài (Spell3) & Nhảy lùi / Nhảy biến hình (Spell2 / Spell1) ═════════════════════════
    private int externalActionLockCount;
    private bool backstepActive;
    private bool backstepJustLaunched;
    private Vector3 backstepDir;
    private float backstepSpeed;
    private float backstepRemaining;

    public bool IsExternallyActionLocked => externalActionLockCount > 0;
    public bool IsBackstepping => backstepActive;
    public bool IsAnimatorReady => animatorReady;

    public void BeginExternalActionLock()
    {
        externalActionLockCount++;
        ClearPendingCombatInputs();
        EndAttackLock(clearPendingJumpLanding: true);
        StopBackstepDash();
    }

    public void EndExternalActionLock()
    {
        externalActionLockCount = Mathf.Max(0, externalActionLockCount - 1);
    }

    /// <summary>Đẩy mượt Hsin nhảy/lướt theo hướng chỉ định bằng CharacterController (dùng cho Spell2 / E và bước nhảy biến hình Q).</summary>
    public void StartBackstepDash(Vector3 planarDirection, float distance, float duration, float leapJumpHeight = 0f)
    {
        planarDirection.y = 0f;
        bool hasHorizontal = planarDirection.sqrMagnitude >= 0.0001f && distance > 0.001f;
        bool hasJump = leapJumpHeight > 0.001f && !IsSwimming;
        if (!hasHorizontal && !hasJump)
            return;

        ClearPendingCombatInputs();
        EndAttackLock(clearPendingJumpLanding: true);

        if (hasHorizontal)
        {
            backstepDir = planarDirection.normalized;
            float safeDuration = Mathf.Max(0.02f, duration);
            backstepSpeed = distance / safeDuration;
            backstepRemaining = safeDuration;
            backstepActive = true;
        }

        if (hasJump && gravity < -0.01f)
        {
            float launchVy = Mathf.Sqrt(leapJumpHeight * -2f * gravity);
            verticalVelocity = Mathf.Max(verticalVelocity, launchVy);
            airTime = airborneDelay;
            grounded = false;
            backstepJustLaunched = true;
        }
    }

    public void StopBackstepDash()
    {
        backstepActive = false;
        backstepJustLaunched = false;
        backstepRemaining = 0f;
        backstepSpeed = 0f;
    }

    public void TriggerSpell2Animation()
    {
        if (!animatorReady || animator == null) return;
        animator.ResetTrigger(P_Attack);
        animator.ResetTrigger(P_Emote);
        animator.SetTrigger(P_Spell2);
    }

    public void TriggerSpell3Animation()
    {
        if (!animatorReady || animator == null) return;
        animator.ResetTrigger(P_Attack);
        animator.ResetTrigger(P_Emote);
        animator.SetTrigger(P_Spell3);
    }

    public bool IsPlayingSpell3Animation()
    {
        if (!animatorReady || animator == null) return false;
        AnimatorStateInfo cur = animator.GetCurrentAnimatorStateInfo(0);
        if (cur.shortNameHash == S_Spell3) return true;
        if (animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).shortNameHash == S_Spell3) return true;
        return false;
    }

    public IEnumerator WaitForSpell3AnimationToFinish(float enterTimeout = 0.25f, float maxDuration = 1.5f)
    {
        if (!animatorReady || animator == null)
        {
            float fallback = 0f;
            while (fallback < 0.35f)
            {
                yield return null;
                fallback += GetRoutineDeltaTime();
            }
            yield break;
        }

        var wait = WaitForAnimatorStateToFinish(animator, S_Spell3, enterTimeout, maxDuration);
        while (wait.MoveNext())
            yield return wait.Current;
    }

    private void HandleRootedOnGround(float dt)
    {
        gait = Gait.Idle;
        sprintTimer = 0f;
        currentSpeed = 0f;
        desiredDir = Vector3.zero;
        noInputTimer = 10f;

        if (playerEntity != null && playerEntity.TryConsumeKnockupLaunchVelocity(gravity, out float knockupVy))
        {
            verticalVelocity = Mathf.Max(verticalVelocity, knockupVy);
            airTime = Mathf.Max(airTime, airborneDelay);
            grounded = false;
        }
        else if (characterController.isGrounded && verticalVelocity <= 0f)
        {
            airTime = 0f;
            if (verticalVelocity < 0f) verticalVelocity = -2f;
        }
        else
        {
            airTime += dt;
            verticalVelocity += gravity * dt;
        }

        currentPlanarVelocity = Vector3.zero;
        if (playerEntity != null) playerEntity.SetPlanarVelocity(currentPlanarVelocity);
        PlayerCollisionPush activePush = ResolveCollisionPush();
        Vector3 movementVelocity = activePush != null
            ? activePush.GetPlanarVelocityWithPush(currentPlanarVelocity, dt)
            : currentPlanarVelocity;
        MoveOnGround((movementVelocity + Vector3.up * verticalVelocity) * dt);
    }

    private void HandleBackstepDash(float dt)
    {
        float safeDt = Mathf.Max(0f, dt);
        float stepDt = Mathf.Min(safeDt, backstepRemaining);
        backstepRemaining = Mathf.Max(0f, backstepRemaining - safeDt);

        gait = Gait.Idle;
        sprintTimer = 0f;
        currentSpeed = 0f;
        desiredDir = Vector3.zero;
        noInputTimer = 10f;

        if (backstepJustLaunched)
        {
            backstepJustLaunched = false;
            airTime = Mathf.Max(airTime, airborneDelay);
        }
        else if (characterController.isGrounded && verticalVelocity <= 0f)
        {
            airTime = 0f;
            if (verticalVelocity < 0f) verticalVelocity = -2f;
        }
        else
        {
            airTime += safeDt;
            verticalVelocity += gravity * safeDt;
        }

        Vector3 dashVel = stepDt > 0f ? backstepDir * (backstepSpeed * (stepDt / Mathf.Max(0.0001f, safeDt))) : Vector3.zero;
        currentPlanarVelocity = dashVel;
        if (playerEntity != null) playerEntity.SetPlanarVelocity(currentPlanarVelocity);
        PlayerCollisionPush activePush = ResolveCollisionPush();
        Vector3 combinedPlanar = activePush != null
            ? activePush.GetPlanarVelocityWithPush(currentPlanarVelocity, safeDt)
            : currentPlanarVelocity;
        MoveOnGround(combinedPlanar * safeDt + Vector3.up * (verticalVelocity * safeDt));

        if (backstepRemaining <= 0f)
        {
            StopBackstepDash();
        }
    }

    /// <summary>Xoay hướng nhân vật khi Aim Assist ghim mục tiêu hoặc kích hoạt chiêu (E, R).</summary>
    public void SetAimAssistFacing(Vector3 planarForward)
    {
        planarForward.y = 0f;
        if (planarForward.sqrMagnitude < 0.0001f)
            return;

        Vector3 dir = planarForward.normalized;
        Quaternion lookRot = Quaternion.LookRotation(dir, Vector3.up);
        transform.rotation = lookRot;
        desiredRotation = lookRot;
        // Cập nhật expectedRot để LateUpdate (chống root-curve drift) không xoay ngược model về góc cũ
        expectedRot = lookRot;
        planarDir = dir;
        lastDesiredDir = dir;
    }

    // ═════════════════════════ Khóa / khựng di chuyển khi đánh ═════════════════════════
    // Khi đánh:
    // - Mọi animation đánh trên mặt đất (Attack1..4 và mọi state gắn tag "Attack" khác trừ Jump-Attack):
    //   không dừng cứng hết animation mà khựng rõ lại một khắc (attackMovePauseDuration ~0.28s) rồi có thể di chuyển tiếp,
    //   đồng thời KHÔNG cắt ngang animation đánh — để animation phát hết rồi tự chuyển sang AttackN-To-Run/Walk/Idle.
    //   Đòn đánh tiếp theo vẫn đợi đủ 1/2 animation đòn trước (attackCancelNormalizedTime = 0.5).
    // - Jump-Attack: KHÔNG áp dụng khựng ngắn hay mở khóa ở 1/2, giữ khóa cứng cho đến hết animation Jump-Attack.
    private const float AttackLockEnterTimeout = 0.3f;  // thời gian tối đa chờ Animator xử lý trigger Attack
    private const float AttackLockMaxDuration  = 4f;    // chốt an toàn, tránh kẹt nhân vật nếu Animator lỗi
    [Header("Jump-Attack: rơi nhanh")]
    [Tooltip("Frame của clip Jump-Attack mà Hsin lập tức rơi nhanh xuống (trước đó lơ lửng tại chỗ).")]
    public int jumpAttackDropFrame = 13;
    [Tooltip("Vận tốc rơi ban đầu (m/s, hướng xuống) khi tới frame rơi; sau đó trọng lực tiếp tục tăng tốc.")]
    public float jumpAttackDropSpeed = 30f;

    private bool attackLocked;               // True trong suốt Jump-Attack (khóa cứng hoàn toàn cho đến khi hết animation & tiếp đất)
    private bool attackLockInAir;
    private bool attackLockIsJumpAttack;
    private bool attackLockEntered;
    private bool jumpAttackAnimFinished;
    private float attackLockElapsed;
    private bool attackFalling;              // Jump-Attack đã tới frame rơi: đang lao xuống đất
    private float attackMovePauseRemaining;  // Thời gian khựng ngắn còn lại khi đánh thường trên mặt đất
    private float attackCooldownRemaining;   // Thời gian chờ đạt 1/2 animation đòn trước để tung đòn đánh tiếp theo
    private float attackObservedStateDuration = 1.0f; // Tự hiệu chỉnh từ delta normalizedTime thực tế của Animator
    private int attackNormTrackStateHash;
    private float attackNormTrackPrev;
    private bool attackLockAwaitStateChange;
    private int attackLockPreviousStateHash;
    private float attackLockPreviousNormalizedTime;

    /// <summary>True khi Hsin đang khựng ngắn lúc tung đòn đánh trên mặt đất hoặc đang trong Jump-Attack.</summary>
    public bool IsAttackLocked => attackLocked || attackMovePauseRemaining > 0f;
    /// <summary>True khi Hsin đang trong Jump-Attack (chưa kết thúc animation Jump-Attack hoặc chưa tiếp đất).</summary>
    public bool IsJumpAttackLocked => attackLocked && (attackLockIsJumpAttack || attackLockInAir);
    /// <summary>True khi Hsin đang trong khoảnh khắc khựng ngắn của đòn đánh trên mặt đất.</summary>
    public bool IsAttackMovePaused => attackMovePauseRemaining > 0f;
    /// <summary>True khi đòn đánh trên mặt đất chưa chạy đủ 1/2 để tung đòn đánh tiếp theo.</summary>
    public bool IsAttackCooldownActive => attackCooldownRemaining > 0f;

    private void BeginAttackLock()
    {
        bool isAirJumpAttack = !grounded;
        attackLockEntered = false;
        jumpAttackAnimFinished = false;
        attackLockElapsed = 0f;
        attackLockInAir = isAirJumpAttack;
        attackLockIsJumpAttack = isAirJumpAttack;
        attackNormTrackStateHash = 0;
        attackNormTrackPrev = -1f;
        ReleaseAttackFall();

        if (isAirJumpAttack)
        {
            attackLocked = true;
            attackMovePauseRemaining = 0f;
            attackCooldownRemaining = 0f;
            bufferedAttackTimer = 0f;
            bufferedSpell1Timer = 0f;
            if (playerEntity != null && playerEntity.AimAssist != null)
            {
                playerEntity.AimAssist.CancelPendingApproach();
                playerEntity.AimAssist.CancelTargetedSkillPreview();
            }
        }
        else
        {
            attackLocked = false;
            attackMovePauseRemaining = Mathf.Max(0f, attackMovePauseDuration);
            float unlockThreshold = Mathf.Clamp(attackCancelNormalizedTime, 0.1f, 0.95f);
            attackCooldownRemaining = Mathf.Max(0.05f, unlockThreshold * Mathf.Clamp(attackObservedStateDuration, 0.2f, 3.0f));
            if (attackMovePauseRemaining <= 0f)
            {
                lastAttackEndTime = Time.time;
                interAttackMoveRemaining = Mathf.Max(interAttackMoveRemaining, Mathf.Max(0f, moveStepBetweenAttacksDuration));
            }
        }

        // Nếu vừa nối đòn mới trong khi Animator vẫn đang ở state Attack cũ,
        // đánh dấu chờ chuyển state/reset normalizedTime để không đọc nhầm tiến độ của đòn cũ.
        if (animatorReady && animator != null && !inTransition
            && curInfo.IsTag(TagAttack) && curInfo.normalizedTime >= 0.08f
            && (!isAirJumpAttack || curInfo.shortNameHash == S_JumpAttack))
        {
            attackLockAwaitStateChange = true;
            attackLockPreviousStateHash = curInfo.shortNameHash;
            attackLockPreviousNormalizedTime = curInfo.normalizedTime;
        }
        else
        {
            attackLockAwaitStateChange = false;
            attackLockPreviousStateHash = 0;
            attackLockPreviousNormalizedTime = 0f;
        }
    }

    private void EndAttackLock(bool clearPendingJumpLanding = false)
    {
        bool wasRestricted = attackLocked || attackMovePauseRemaining > 0f || attackCooldownRemaining > 0f;
        bool wasJumpAttack = attackLocked && (attackLockIsJumpAttack || attackLockInAir);
        attackLocked = false;
        attackLockInAir = false;
        attackLockIsJumpAttack = false;
        attackLockEntered = false;
        jumpAttackAnimFinished = false;
        attackLockAwaitStateChange = false;
        attackMovePauseRemaining = 0f;
        attackCooldownRemaining = 0f;
        attackNormTrackStateHash = 0;
        attackNormTrackPrev = -1f;
        if (clearPendingJumpLanding)
            pendingJumpAttackLandingImpact = false;
        ReleaseAttackFall();

        if (wasJumpAttack && animatorReady && animator != null)
        {
            animator.ResetTrigger(P_Attack);
            animator.ResetTrigger(P_Jump);
        }

        if (wasRestricted)
        {
            lastAttackEndTime = Time.time;
            interAttackMoveRemaining = Mathf.Max(0f, moveStepBetweenAttacksDuration);
        }
    }

    private bool HasLandedFromJumpAttack()
    {
        if (characterController != null && characterController.isGrounded)
            return verticalVelocity <= 0.01f;
        return grounded && verticalVelocity <= 0.01f;
    }

    private void UpdateJumpAttackLandingCompletion()
    {
        if (!attackLocked || !(attackLockIsJumpAttack || attackLockInAir))
            return;

        if (!HasLandedFromJumpAttack())
            return;

        if (attackFalling)
            ReleaseAttackFall();
        attackLockInAir = false;

        if (jumpAttackAnimFinished)
        {
            EndAttackLock();
        }
    }

    private bool IsLockedJumpAttackStateActive()
    {
        if (!animatorReady || animator == null)
            return false;

        if (inTransition)
        {
            if (nextInfo.shortNameHash == S_JumpAttack)
            {
                attackLockAwaitStateChange = false;
                return true;
            }

            attackLockAwaitStateChange = false;
            return false;
        }

        if (curInfo.shortNameHash != S_JumpAttack)
            return false;

        if (attackLockAwaitStateChange)
        {
            bool restartedSameState = curInfo.normalizedTime < attackLockPreviousNormalizedTime - 0.05f;
            if (!restartedSameState)
                return false;

            attackLockAwaitStateChange = false;
        }

        return true;
    }

    /// <summary>Kết thúc pha rơi nhanh của Jump-Attack.</summary>
    private void ReleaseAttackFall()
    {
        attackFalling = false;
    }

    /// <summary>Số giây (từ lúc bấm đánh) tới frame rơi của Jump-Attack; cùng cách quy đổi với VFX.</summary>
    private float GetJumpAttackDropDelay()
    {
        if (jumpAttackDropFrame <= 0) return 0f;
        float animatorSpeed = animator != null ? Mathf.Max(0.01f, animator.speed) : 1f;
        float playbackSpeed = Mathf.Max(0.01f, attackStateSpeed) * animatorSpeed;
        return jumpAttackDropFrame / Mathf.Max(1f, attackClipFrameRate) / playbackSpeed;
    }

    private void UpdateAttackLock(float dt)
    {
        float safeDt = Mathf.Max(0f, dt);

        // 1. Đánh thường trên mặt đất: chỉ khựng di chuyển một khắc ngắn (attackMovePauseRemaining)
        //    và đồng bộ thời gian chờ nối đòn tiếp theo theo đúng mốc 1/2 animation (attackCooldownRemaining).
        if (!attackLocked)
        {
            if (IsSwimming)
            {
                attackMovePauseRemaining = 0f;
                attackCooldownRemaining = 0f;
                return;
            }

            if (attackMovePauseRemaining > 0f)
            {
                attackMovePauseRemaining = Mathf.Max(0f, attackMovePauseRemaining - safeDt);
                if (attackMovePauseRemaining <= 0f)
                {
                    lastAttackEndTime = Time.time;
                    interAttackMoveRemaining = Mathf.Max(interAttackMoveRemaining, Mathf.Max(0f, moveStepBetweenAttacksDuration));
                }
            }

            if (attackCooldownRemaining > 0f)
            {
                attackCooldownRemaining = Mathf.Max(0f, attackCooldownRemaining - safeDt);
            }

            if (animatorReady && (attackCooldownRemaining > 0f || attackMovePauseRemaining > 0f))
            {
                attackLockElapsed += safeDt;
                if (TryGetLockedAttackNormalizedTime(out float groundNorm, out bool isJump, out int activeHash))
                {
                    if (!isJump)
                    {
                        if (attackNormTrackStateHash == activeHash && attackNormTrackPrev >= 0f && safeDt > 0.0005f)
                        {
                            float deltaNorm = groundNorm - attackNormTrackPrev;
                            if (deltaNorm > 0.0005f && deltaNorm < 0.5f)
                            {
                                attackObservedStateDuration = Mathf.Clamp(safeDt / deltaNorm, 0.15f, 4.0f);
                            }
                        }
                        attackNormTrackStateHash = activeHash;
                        attackNormTrackPrev = groundNorm;

                        float unlockThreshold = Mathf.Clamp(attackCancelNormalizedTime, 0.1f, 0.95f);
                        attackCooldownRemaining = groundNorm >= unlockThreshold
                            ? 0f
                            : Mathf.Max(0f, (unlockThreshold - groundNorm) * attackObservedStateDuration);
                    }
                }
                else if (attackLockAwaitStateChange && attackLockElapsed > AttackLockEnterTimeout)
                {
                    attackLockAwaitStateChange = false;
                }
            }
            return;
        }

        // 2. Jump-Attack: giữ khóa cứng hoàn toàn cho đến khi VỪA kết thúc animation Jump-Attack
        //    VỪA đã tiếp đất (không cho bấm lặp Jump-Attack trên không hay thực hiện hành động khác trước khi chạm đất).
        attackLockElapsed += safeDt;

        if (IsSwimming || !animatorReady || attackLockElapsed > AttackLockMaxDuration)
        {
            EndAttackLock(clearPendingJumpLanding: IsSwimming || attackLockElapsed > AttackLockMaxDuration);
            return;
        }

        // Đang rơi hoặc đã tiếp đất: khi chạm đất thì thôi pha lơ lửng/lao xuống nhưng vẫn chờ hết animation Jump-Attack.
        bool landedNow = HasLandedFromJumpAttack();
        if (landedNow)
        {
            if (attackFalling)
                ReleaseAttackFall();
            attackLockInAir = false;
        }

        if (!jumpAttackAnimFinished && IsLockedJumpAttackStateActive())
        {
            attackLockEntered = true;
            attackLockIsJumpAttack = true;

            // Tới frame rơi của Jump-Attack (và đã lên đến đỉnh nhảy): bắt đầu lao nhanh xuống (animation vẫn chạy bình thường).
            if (attackLockInAir && !attackFalling && !landedNow && verticalVelocity <= 0f
                && attackLockElapsed >= GetJumpAttackDropDelay())
            {
                attackFalling = true;
                verticalVelocity = -Mathf.Abs(jumpAttackDropSpeed);
            }
            return;
        }

        // Đang đợi Animator chuyển từ nửa sau đòn cũ sang đòn mới: chờ tối đa AttackLockEnterTimeout.
        if (!jumpAttackAnimFinished && attackLockAwaitStateChange)
        {
            if (attackLockElapsed > AttackLockEnterTimeout)
            {
                attackLockAwaitStateChange = false;
                jumpAttackAnimFinished = true;
            }
            else
            {
                return;
            }
        }

        // Animation Jump-Attack đã kết thúc; hoặc Animator chưa vào state Jump-Attack sau khi đợi quá timeout.
        if (!jumpAttackAnimFinished && (attackLockEntered || attackLockElapsed > AttackLockEnterTimeout))
        {
            jumpAttackAnimFinished = true;
        }

        if (!jumpAttackAnimFinished)
            return;

        // Animation Jump-Attack đã xong nhưng vẫn chưa tiếp đất: tiếp tục khóa và đảm bảo đang rơi xuống đất.
        if (!landedNow)
        {
            if (attackLockInAir && !attackFalling)
            {
                attackFalling = true;
                verticalVelocity = Mathf.Min(verticalVelocity, -Mathf.Abs(jumpAttackDropSpeed));
            }
            return;
        }

        // Đã VỪA kết thúc animation Jump-Attack VỪA tiếp đất -> mở khóa cho các hành động khác.
        EndAttackLock();
    }

    /// <summary>
    /// Trả về tiến độ normalizedTime (0..1+) của animation đánh hiện tại (áp dụng cho mọi state gắn tag "Attack"),
    /// đồng thời cho biết đó có phải Jump-Attack hay không và tránh đọc nhầm normalizedTime của đòn cũ.
    /// </summary>
    private bool TryGetLockedAttackNormalizedTime(out float normalizedTime, out bool isJumpAttack, out int stateHash)
    {
        normalizedTime = 0f;
        isJumpAttack = attackLockIsJumpAttack || attackLockInAir;
        stateHash = 0;
        if (!animatorReady || animator == null)
            return false;

        if (inTransition)
        {
            if (nextInfo.IsTag(TagAttack))
            {
                attackLockAwaitStateChange = false;
                normalizedTime = nextInfo.normalizedTime;
                stateHash = nextInfo.shortNameHash;
                isJumpAttack |= stateHash == S_JumpAttack;
                return true;
            }

            attackLockAwaitStateChange = false;
            return false;
        }

        if (!curInfo.IsTag(TagAttack))
            return false;

        if (attackLockAwaitStateChange)
        {
            bool switchedState = curInfo.shortNameHash != attackLockPreviousStateHash;
            bool restartedSameState = curInfo.normalizedTime < attackLockPreviousNormalizedTime - 0.05f;
            if (!switchedState && !restartedSameState)
                return false;

            attackLockAwaitStateChange = false;
        }

        normalizedTime = curInfo.normalizedTime;
        stateHash = curInfo.shortNameHash;
        isJumpAttack |= stateHash == S_JumpAttack;
        return true;
    }

    /// <summary>
    /// True khi Animator đang chạy (hoặc đang chuyển vào) một state đánh. Đang chuyển ra khỏi state đánh sang
    /// state không phải đánh (AttackN-To-...) nghĩa là animation đánh đã hết.
    /// </summary>
    private bool IsAttackAnimationActive()
    {
        if (inTransition) return nextInfo.IsTag(TagAttack);
        return curInfo.IsTag(TagAttack);
    }

    /// <summary>
    /// Xử lý khoảnh khắc khựng ngắn khi tung đòn đánh thường trên mặt đất:
    /// giảm mạnh tốc độ trong một khắc ngắn thay vì đứng chết hẳn, giữ đà để chạy tiếp mượt ngay sau đó.
    /// </summary>
    private void HandleGroundAttackHitch(KeyState keys, float dt)
    {
        bool walkMode = ResolveWalkMode(keys);

        bool rawInput = keys.move.sqrMagnitude > 0.01f;
        if (rawInput)
        {
            noInputTimer = 0f;
            Vector3 d = ResolveMoveDirection(keys);
            if (d.sqrMagnitude > 0.001f) lastDesiredDir = d;
        }
        else
        {
            noInputTimer += dt;
        }

        // Giữ trạng thái Gait = Idle trong đúng khoảnh khắc khựng để animation vung đòn hiện rõ, không bị cắt ngay frame đầu.
        gait = Gait.Idle;
        if (!keys.shiftHeld) sprintTimer = 0f;

        float baseSpeed = 0f;
        if (rawInput)
        {
            if (keys.shiftHeld) baseSpeed = sprintSpeed * SprintFactor();
            else if (walkMode)  baseSpeed = walkSpeed;
            else                baseSpeed = runSpeed;
        }

        float hitchCap = baseSpeed * Mathf.Clamp01(attackMovePauseSpeedRatio);
        float desiredHitchSpeed = rawInput ? Mathf.Min(currentSpeed, hitchCap) : 0f;
        float hitchBrakeRate = Mathf.Max(deceleration * 8.0f, 95f);
        currentSpeed = Mathf.MoveTowards(currentSpeed, desiredHitchSpeed, hitchBrakeRate * dt);

        Vector3 hitchDir = rawInput && lastDesiredDir.sqrMagnitude > 0.001f ? lastDesiredDir : planarDir;
        hitchDir.y = 0f;
        if (hitchDir.sqrMagnitude > 0.001f) planarDir = hitchDir.normalized;
        desiredDir = rawInput ? planarDir : Vector3.zero;

        if (playerEntity != null && playerEntity.TryConsumeKnockupLaunchVelocity(gravity, out float knockupVy))
        {
            verticalVelocity = Mathf.Max(verticalVelocity, knockupVy);
            airTime = Mathf.Max(airTime, airborneDelay);
            grounded = false;
        }
        else if (characterController.isGrounded && verticalVelocity <= 0f)
        {
            airTime = 0f;
            if (verticalVelocity < 0f) verticalVelocity = -2f;
        }
        else
        {
            airTime += dt;
            verticalVelocity += gravity * dt;
        }

        currentPlanarVelocity = planarDir * currentSpeed;
        if (playerEntity != null) playerEntity.SetPlanarVelocity(currentPlanarVelocity);
        PlayerCollisionPush activePush = ResolveCollisionPush();
        Vector3 movementVelocity = activePush != null
            ? activePush.GetPlanarVelocityWithPush(currentPlanarVelocity, dt)
            : currentPlanarVelocity;
        MoveOnGround((movementVelocity + Vector3.up * verticalVelocity) * dt);
    }

    private void HandleAttackLocked(float dt)
    {
        gait = Gait.Idle;
        sprintTimer = 0f;
        currentSpeed = 0f;
        desiredDir = Vector3.zero;
        noInputTimer = 10f; // sau khi mở khóa không "trượt" thêm theo stopGraceTime

        if (attackLockInAir && !attackFalling)
        {
            // Đang bay lên thì tiếp tục lên đến đỉnh của cú nhảy (chiều cao tối đa), rồi mới lơ lửng ở đó.
            // Nếu bấm đánh lúc đang rơi (vận tốc <= 0) thì lơ lửng ngay tại độ cao đó.
            if (verticalVelocity > 0f)
                verticalVelocity = Mathf.Max(0f, verticalVelocity + gravity * dt);
            else
                verticalVelocity = 0f;
            airTime += dt;
        }
        else if (attackLockInAir)
        {
            // Tới frame rơi của Jump-Attack: rơi nhanh xuống đất (animation vẫn chạy tiếp).
            airTime += dt;
            verticalVelocity += gravity * dt;
        }
        else if (characterController.isGrounded)
        {
            airTime = 0f;
            if (verticalVelocity < 0f) verticalVelocity = -2f;
        }
        else
        {
            airTime += dt;
            verticalVelocity += gravity * dt;
        }

        currentPlanarVelocity = Vector3.zero;
        if (playerEntity != null) playerEntity.SetPlanarVelocity(currentPlanarVelocity);
        PlayerCollisionPush activePush = ResolveCollisionPush();
        Vector3 movementVelocity = activePush != null
            ? activePush.GetPlanarVelocityWithPush(currentPlanarVelocity, dt)
            : currentPlanarVelocity;
        MoveOnGround((movementVelocity + Vector3.up * verticalVelocity) * dt);
    }

    // ═════════════════════════ VFX & âm thanh đòn đánh ═════════════════════════
    private bool pendingAttackAudio;
    private bool pendingAttackVFX;
    private int pendingAttackIndex;
    private bool pendingBasicAttackHit;
    private bool pendingBasicAttackHitAir;
    private int pendingBasicAttackHitIndex;
    private float pendingBasicAttackHitDelay;
    private bool pendingJumpAttackLandingImpact;
    private int pendingJumpAttackHitIndex;
    private static readonly Vector3 DefaultSlashOffset = new Vector3(0f, 1f, 0.8f);
    private static readonly RaycastHit[] groundHits = new RaycastHit[8];

    public bool HasPendingJumpAttackLandingImpact => pendingJumpAttackLandingImpact;

    private void FlushPendingAttackAudio()
    {
        if (!pendingAttackAudio) return;
        pendingAttackAudio = false;

        bool airAttack = !grounded;
        ResolveAudio()?.PlayBasicAttack(airAttack, pendingAttackIndex);
        if (airAttack)
        {
            pendingBasicAttackHit = false;
            pendingJumpAttackLandingImpact = true;
            pendingJumpAttackHitIndex = pendingAttackIndex;
        }
        else
        {
            pendingJumpAttackLandingImpact = false;
            ScheduleBasicAttackHitCheck(false, pendingAttackIndex);
        }
    }

    private void ScheduleBasicAttackHitCheck(bool airAttack, int attackIdx)
    {
        float delay = GetAttackVFXDelay(airAttack, attackIdx);
        if (delay <= 0f)
        {
            pendingBasicAttackHit = false;
            PerformBasicAttackHitCheck(airAttack, attackIdx);
        }
        else
        {
            pendingBasicAttackHit = true;
            pendingBasicAttackHitAir = airAttack;
            pendingBasicAttackHitIndex = attackIdx;
            pendingBasicAttackHitDelay = delay;
        }
    }

    private void TickPendingBasicAttackHit(float dt)
    {
        if (!pendingBasicAttackHit)
            return;

        if (isDead || isFoxForm || IsSwimming || (playerEntity != null && (!playerEntity.IsAlive || playerEntity.IsStunned)))
        {
            pendingBasicAttackHit = false;
            return;
        }

        pendingBasicAttackHitDelay -= Mathf.Max(0f, dt);
        if (pendingBasicAttackHitDelay <= 0f)
        {
            pendingBasicAttackHit = false;
            PerformBasicAttackHitCheck(pendingBasicAttackHitAir, pendingBasicAttackHitIndex);
        }
    }

    private void TryTriggerJumpAttackLandingImpact()
    {
        if (!pendingJumpAttackLandingImpact)
            return;

        if (isDead || isFoxForm || IsSwimming || (playerEntity != null && (!playerEntity.IsAlive || playerEntity.IsStunned)))
        {
            pendingJumpAttackLandingImpact = false;
            return;
        }

        bool landedNow = (characterController != null && characterController.isGrounded) || grounded;
        if (!landedNow)
            return;

        pendingJumpAttackLandingImpact = false;
        int idx = pendingJumpAttackHitIndex;

        PerformBasicAttackHitCheck(airAttack: true, idx);
        TriggerJumpAttackLandingShake();
        JumpAttackLanded?.Invoke(transform.position);
    }

    private void TriggerJumpAttackLandingShake()
    {
        if (jumpAttackLandingShakeDuration <= 0f
            || (jumpAttackLandingShakeAmplitude <= 0f && jumpAttackLandingShakeRotation <= 0f))
            return;

        int shaken = ThirdPersonOrbitCamera.TriggerShakeForTarget(
            transform,
            jumpAttackLandingShakeAmplitude,
            jumpAttackLandingShakeDuration,
            jumpAttackLandingShakeFrequency,
            jumpAttackLandingShakeRotation);

        if (shaken == 0 && isLocalPlayer && cameraTransform != null)
        {
            ThirdPersonOrbitCamera camCtrl = cameraTransform.GetComponent<ThirdPersonOrbitCamera>();
            if (camCtrl != null && (camCtrl.target == null || camCtrl.target == transform))
            {
                camCtrl.AddShake(
                    jumpAttackLandingShakeAmplitude,
                    jumpAttackLandingShakeDuration,
                    jumpAttackLandingShakeFrequency,
                    jumpAttackLandingShakeRotation);
            }
        }
    }

    /// <summary>
    /// Kiểm tra vị trí mục tiêu có nằm trong vùng đánh thường của Hsin hay không:
    /// - Attack1 & Attack2: hình quạt 120° và 2.5m phía trước.
    /// - Attack3: hình tròn bán kính 2.5m quanh Hsin.
    /// - Attack4: hình chữ nhật phía trước 3m, rộng 1m về mỗi bên.
    /// - Jump-Attack: hình tròn bán kính 2m có tâm ở 1m phía trước Hsin (khi đáp xuống đất).
    /// </summary>
    public bool IsPointWithinBasicAttackHitbox(Vector3 targetWorldPos, bool isJumpAttack, int attackIndex)
    {
        Vector3 origin = transform.position;
        float verticalGap = Mathf.Abs(targetWorldPos.y - origin.y);
        float maxVerticalGap = isJumpAttack ? 2.8f : 2.2f;
        if (verticalGap > maxVerticalGap)
            return false;

        Vector3 forward = transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;
        else
            forward.Normalize();

        const float epsilon = 0.0001f;

        if (isJumpAttack)
        {
            Vector3 center = origin + forward * jumpAttackCenterForwardOffset;
            Vector3 fromCenter = targetWorldPos - center;
            fromCenter.y = 0f;
            float r = Mathf.Max(0.1f, jumpAttackRadius) + epsilon;
            return fromCenter.sqrMagnitude <= r * r;
        }

        Vector3 planarDelta = targetWorldPos - origin;
        planarDelta.y = 0f;

        if (attackIndex == 3)
        {
            float r = Mathf.Max(0.1f, attack3Radius) + epsilon;
            return planarDelta.sqrMagnitude <= r * r;
        }

        if (attackIndex == 4)
        {
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            float forwardDist = Vector3.Dot(planarDelta, forward);
            float lateralDist = Mathf.Abs(Vector3.Dot(planarDelta, right));
            return forwardDist >= -epsilon
                && forwardDist <= Mathf.Max(0.1f, attack4Length) + epsilon
                && lateralDist <= Mathf.Max(0.1f, attack4HalfWidth) + epsilon;
        }

        // Attack1 & Attack2 (và fallback mặc định): 120° phía trước, tầm 2.5m
        float range = Mathf.Max(0.1f, attack12Range) + epsilon;
        float distSqr = planarDelta.sqrMagnitude;
        if (distSqr > range * range)
            return false;
        if (distSqr <= 0.000001f)
            return true;

        float halfAngleRad = Mathf.Clamp(attack12ArcAngle, 1f, 360f) * 0.5f * Mathf.Deg2Rad;
        float minDot = Mathf.Cos(halfAngleRad);
        float dot = Vector3.Dot(forward, planarDelta / Mathf.Sqrt(distSqr));
        return dot >= minDot - epsilon;
    }

    private void PerformBasicAttackHitCheck(bool airAttack, int attackIdx)
    {
        if (isDead || isFoxForm || IsSwimming || playerEntity == null || !playerEntity.IsAlive || playerEntity.IsStunned)
            return;

        HsinAudio audio = ResolveAudio();
        float adRatio = airAttack ? Mathf.Max(0f, jumpAttackAdRatio) : Mathf.Max(0f, basicAttackAdRatio);
        int fallbackDamage = Mathf.Max(0, Mathf.RoundToInt(playerEntity.Stats.ad * adRatio));
        string damageConfigKey = airAttack ? "jumpAttack" : ("attack" + Mathf.Clamp(attackIdx, 1, 4));
        int rawDamage = playerEntity.CalculateAbilityDamage(
            damageConfigKey,
            out PlayerDamageType basicDamageType,
            PlayerDamageType.Physical,
            fallbackDamage);
        bool applyAttack4Knockback = !airAttack && attackIdx == 4 && attack4KnockbackDistance > 0.001f;

        Vector3 attackForward = transform.forward;
        attackForward.y = 0f;
        if (attackForward.sqrMagnitude < 0.0001f)
            attackForward = Vector3.forward;
        else
            attackForward.Normalize();

        BasicAttackHitScratch.Clear();
        IReadOnlyList<PlayerEntity> allEntities = PlayerEntity.AllActiveEntities;
        for (int i = 0; i < allEntities.Count; i++)
        {
            PlayerEntity candidate = allEntities[i];
            if (candidate == null || !candidate.CanBeTargetedBy(playerEntity, ignoreInvulnerable: true))
                continue;

            if (IsPointWithinBasicAttackHitbox(candidate.transform.position, airAttack, attackIdx))
            {
                BasicAttackHitScratch.Add(candidate);
            }
        }

        for (int i = 0; i < BasicAttackHitScratch.Count; i++)
        {
            PlayerEntity victim = BasicAttackHitScratch[i];
            if (victim == null || !victim.IsAlive)
                continue;

            Vector3 hitPos = victim.GetAimWorldPosition();
            audio?.PlayAttackHit(hitPos, victim.transform);
            SpawnBasicAttackHitVFX(hitPos);

            if (rawDamage > 0)
            {
                victim.ApplyDamage(rawDamage, playerEntity, "BasicAttack", basicDamageType, hitPosition: hitPos);
            }

            if (applyAttack4Knockback && victim.IsAlive)
            {
                victim.ApplyKnockback(attackForward, attack4KnockbackDistance, attack4KnockbackDuration, playerEntity, "BasicAttack");
            }
        }

        // Hỗ trợ cả mục tiêu IAimAssistTarget tùy biến (không phải PlayerEntity) nếu đang trong vùng đánh thường
        IAimAssistTarget lockedTarget = playerEntity.AimAssist != null ? playerEntity.AimAssist.CurrentTarget : null;
        if (lockedTarget != null && !(lockedTarget is PlayerEntity) && lockedTarget.TargetTransform != null && lockedTarget.IsAlive
            && lockedTarget.CanBeTargetedBy(playerEntity, ignoreInvulnerable: true))
        {
            if (IsPointWithinBasicAttackHitbox(lockedTarget.TargetTransform.position, airAttack, attackIdx))
            {
                Vector3 hitPos = lockedTarget.AimWorldPosition;
                audio?.PlayAttackHit(hitPos, lockedTarget.TargetTransform);
                SpawnBasicAttackHitVFX(hitPos);
            }
        }

        BasicAttackHitScratch.Clear();
    }

    private GameObject SpawnBasicAttackHitVFX(Vector3 hitPosition)
    {
#if UNITY_EDITOR
        if (hitVFXPrefab == null)
            hitVFXPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + HitVfxName + ".prefab");
#endif
        if (hitVFXPrefab == null)
            return null;

        Vector3 toTarget = hitPosition - transform.position;
        toTarget.y = 0f;
        Quaternion facing = toTarget.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(toTarget.normalized, Vector3.up)
            : Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        Quaternion spawnRot = facing * hitVFXPrefab.transform.localRotation;

        GameObject fx = VfxPool.SpawnForEntity(
            hitVFXPrefab,
            hitPosition,
            spawnRot,
            playerEntity,
            maxConcurrentRemote: 5,
            allowLightsForRemote: false);
        if (fx == null)
            return null;

        float lifetime = VfxPool.PrepareOneShot(fx);
        if (Application.isPlaying)
            VfxPool.Release(fx, lifetime);

        BasicAttackHitVfxSpawned?.Invoke(fx, hitPosition);
        return fx;
    }

    private void UpdateFootstepAudio(float dt)
    {
        // Bot ở ngoài 50m (xa hơn nhiều tầm nghe bước chân 18m) không cần tính toán bước chân mỗi frame.
        if (!isLocalPlayer && Application.isPlaying && !EntityStreamingManager.IsEntityWithinClothRadius(playerEntity))
        {
            footstepTimer = 0f;
            wasMovingForFootsteps = false;
            wasSwimmingLastFrame = IsSwimming;
            return;
        }

        if (isDead || isFoxForm || foxVisualActive || (playerEntity != null && !playerEntity.IsAlive))
        {
            footstepTimer = 0f;
            wasMovingForFootsteps = false;
            wasSwimmingLastFrame = IsSwimming;
            return;
        }

        HsinAudio audio = ResolveAudio();

        // 1. Khi chạm đất sau khi nhảy/rơi trên cạn (không ở trong nước) -> phát footsteps
        float postMoveDepth = hasValidWaterSurface ? (waterSurfaceY - transform.position.y) : CurrentWaterDepth;
        float effectiveWaterDepth = Mathf.Max(CurrentWaterDepth, postMoveDepth);
        bool inWaterFootstepZone = IsSwimming
            || ((IsInWater || (hasValidWaterSurface && postMoveDepth > 0.05f)) && effectiveWaterDepth >= 0.12f);
        bool justLanded = !prevGrounded && grounded && !IsSwimming && !wasSwimmingLastFrame && !inWaterFootstepZone;
        if (justLanded)
        {
            audio?.PlayLandingFootstep();
            footstepTimer = 0f;
            wasMovingForFootsteps = false;
        }

        wasSwimmingLastFrame = IsSwimming;

        // 2. Khi di chuyển trên mặt đất khô -> phát footsteps theo nhịp phụ thuộc vào tốc độ di chuyển
        //    (khi lội/bơi trong nước, âm thanh lội nước & bơi do HsinWaterInteraction phát thay thế)
        float horizontalSpeed = currentPlanarVelocity.magnitude;
        float minSpeed = audio != null ? audio.FootstepMinSpeed : 0.35f;
        bool canStep = grounded && !IsSwimming && !inWaterFootstepZone && !backstepActive && !attackLocked
            && !(playerEntity != null && playerEntity.IsStunned)
            && !IsExternallyActionLocked
            && horizontalSpeed >= minSpeed;

        if (!canStep)
        {
            footstepTimer = 0f;
            wasMovingForFootsteps = false;
            return;
        }

        float interval = audio != null ? audio.ComputeFootstepInterval(horizontalSpeed) : 0.35f;
        if (!wasMovingForFootsteps)
        {
            wasMovingForFootsteps = true;
            footstepTimer = justLanded ? 0f : interval * 0.65f;
        }

        footstepTimer += Mathf.Max(0f, dt);
        if (footstepTimer >= interval)
        {
            footstepTimer -= interval;
            if (footstepTimer >= interval)
                footstepTimer = 0f;
            audio?.PlayFootstep(horizontalSpeed);
        }
    }

    /// <summary>
    /// Chạy cuối Update, SAU khi Grounded đã được đẩy vào Animator. VFX chọn theo đúng điều kiện
    /// của Animator Controller: Attack + Grounded=false → Jump-Attack;
    /// Attack + Grounded=true + AttackIndex=N → AttackN.
    /// </summary>
    private void FlushPendingAttackVFX()
    {
        if (!pendingAttackVFX) return;
        pendingAttackVFX = false;

        bool airAttack = !grounded;
        if (airAttack && !attackLocked)
        {
            attackLocked = true;
            attackLockInAir = true; // khớp với state Animator thực sự chạy (Jump-Attack)
            attackLockIsJumpAttack = true;
            attackLockEntered = false;
            jumpAttackAnimFinished = false;
            attackLockElapsed = 0f;
            attackMovePauseRemaining = 0f;
            attackCooldownRemaining = 0f;
            bufferedAttackTimer = 0f;
            bufferedSpell1Timer = 0f;
            ReleaseAttackFall();
        }
        float delay = GetAttackVFXDelay(airAttack, pendingAttackIndex);
        if (delay <= 0f) SpawnAttackVFX(airAttack, pendingAttackIndex);
        else ScheduleDelayedAttackVFX(airAttack, pendingAttackIndex, delay);
    }

    private void ScheduleDelayedAttackVFX(bool airAttack, int attackIdx, float delay)
    {
        int targetSlot = -1;
        float lowestRemaining = float.MaxValue;
        int oldestSlot = 0;
        for (int i = 0; i < delayedAttackVfxTimers.Length; i++)
        {
            if (!delayedAttackVfxTimers[i].active)
            {
                targetSlot = i;
                break;
            }
            if (delayedAttackVfxTimers[i].remaining < lowestRemaining)
            {
                lowestRemaining = delayedAttackVfxTimers[i].remaining;
                oldestSlot = i;
            }
        }

        if (targetSlot < 0)
        {
            targetSlot = oldestSlot;
        }
        else
        {
            activeDelayedAttackVfxCount++;
        }

        delayedAttackVfxTimers[targetSlot] = new DelayedAttackVfxTimer
        {
            active = true,
            airAttack = airAttack,
            attackIdx = attackIdx,
            remaining = delay
        };
    }

    private void TickDelayedAttackVFX(float dt)
    {
        if (activeDelayedAttackVfxCount <= 0)
            return;

        for (int i = 0; i < delayedAttackVfxTimers.Length; i++)
        {
            if (!delayedAttackVfxTimers[i].active)
                continue;

            delayedAttackVfxTimers[i].remaining -= dt;
            if (delayedAttackVfxTimers[i].remaining > 0f)
                continue;

            bool airAttack = delayedAttackVfxTimers[i].airAttack;
            int attackIdx = delayedAttackVfxTimers[i].attackIdx;
            delayedAttackVfxTimers[i].active = false;
            activeDelayedAttackVfxCount = Mathf.Max(0, activeDelayedAttackVfxCount - 1);

            // Đang bơi hoặc đã hóa cáo trong lúc chờ thì đòn đánh bị hủy, không phát VFX nữa.
            if (!isFoxForm && !IsSwimming)
            {
                SpawnAttackVFX(airAttack, attackIdx);
            }
        }
    }

    private void ClearDelayedAttackVFX()
    {
        if (activeDelayedAttackVfxCount <= 0)
            return;

        for (int i = 0; i < delayedAttackVfxTimers.Length; i++)
            delayedAttackVfxTimers[i].active = false;
        activeDelayedAttackVfxCount = 0;
    }

    /// <summary>
    /// Đổi "frame của clip" sang giây thật, tính từ lúc bấm đánh. Transition Any State → Attack có offset 0 nên
    /// clip chạy từ frame 0 ngay lúc trigger. Frame đánh số từ 0 như trong cửa sổ Animation của Unity.
    /// </summary>
    private float GetAttackVFXDelay(bool airAttack, int attackIdx)
    {
        int frame = 0;
        if (airAttack)
        {
            frame = jumpAttackVFXFrame;
        }
        else
        {
            int i = Mathf.Clamp(attackIdx - 1, 0, SlashVfxNames.Length - 1);
            if (slashVFXFrames != null && i < slashVFXFrames.Length) frame = slashVFXFrames[i];
        }

        if (frame <= 0) return 0f;

        float animatorSpeed = animator != null ? Mathf.Max(0.01f, animator.speed) : 1f;
        float playbackSpeed = Mathf.Max(0.01f, attackStateSpeed) * animatorSpeed;
        return frame / Mathf.Max(1f, attackClipFrameRate) / playbackSpeed;
    }

    private void SpawnAttackVFX(bool airAttack, int attackIdx)
    {
        GameObject prefab;
        Vector3 localOffset;

        if (airAttack)
        {
            prefab = jumpAttackVFXPrefab;
            localOffset = jumpAttackVFXOffset;
        }
        else
        {
            int i = Mathf.Clamp(attackIdx - 1, 0, SlashVfxNames.Length - 1);
            prefab = (slashVFXPrefabs != null && i < slashVFXPrefabs.Length) ? slashVFXPrefabs[i] : null;
            localOffset = (slashVFXOffsets != null && i < slashVFXOffsets.Length) ? slashVFXOffsets[i] : DefaultSlashOffset;
        }

        // Đánh trên không: neo VFX vào mặt đất bên dưới để các hạt chạm đất (GroundCrack, GroundFlash...) không lơ lửng.
        Vector3 origin = transform.position;
        if (airAttack && TryGetGroundY(out float groundY)) origin.y = groundY;

        SpawnOneShotVfx(prefab, origin, localOffset);
    }

    private void SpawnSpell1VFX()
    {
#if UNITY_EDITOR
        if (spell1VFXPrefab == null)
            spell1VFXPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(VfxFolder + Spell1VfxName + ".prefab");
#endif
        SpawnOneShotVfx(spell1VFXPrefab, transform.position, spell1VFXOffset);
    }

    private GameObject SpawnOneShotVfx(GameObject prefab, Vector3 origin, Vector3 localOffset)
    {
        if (prefab == null) return null;

        // Prefab VFX đã được chỉnh sẵn góc xoay (Attack1 = Z 215°, Attack2 = Z 150°, Jump-Attack = Y -90°...).
        // Phải giữ lại góc đó, tính tương đối theo hướng nhìn của Hsin; Instantiate(pos, rot) sẽ ghi đè mất
        // góc gốc nếu chỉ truyền hướng nhìn của nhân vật.
        Quaternion facing = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        Vector3 spawnPos = origin + facing * localOffset;
        Quaternion spawnRot = facing * prefab.transform.localRotation;

        GameObject fx = VfxPool.SpawnForEntity(
            prefab,
            spawnPos,
            spawnRot,
            playerEntity,
            maxConcurrentRemote: 5,
            allowLightsForRemote: false);
        if (fx == null)
            return null;

        float lifetime = VfxPool.PrepareOneShot(fx);
        if (Application.isPlaying)
            VfxPool.Release(fx, lifetime);
        return fx;
    }

    /// <summary>
    /// Particle của các prefab này để looping (để xem trước trong Editor) nên nếu chỉ Destroy theo thời gian cố định
    /// thì VFX dài bị cắt giữa chừng, hoặc VFX ngắn bị phát lặp lại. Mỗi đòn đánh chỉ nên phát 1 lần.
    /// Trả về thời gian (giây) để hạt cuối cùng tắt hẳn rồi mới Destroy.
    /// </summary>
    private static float PrepareOneShotVFX(GameObject fx)
    {
        float longest = 0f;
        foreach (var ps in fx.GetComponentsInChildren<ParticleSystem>(true))
        {
            var main = ps.main;
            main.loop = false;

            float speed = Mathf.Max(0.01f, main.simulationSpeed);
            float total = (MaxOf(main.startDelay) + main.duration + MaxOf(main.startLifetime)) / speed;
            if (total > longest) longest = total;
        }
        return Mathf.Clamp(longest + 0.25f, 1f, 10f);
    }

    private static float MaxOf(ParticleSystem.MinMaxCurve curve)
    {
        switch (curve.mode)
        {
            case ParticleSystemCurveMode.Constant:     return curve.constant;
            case ParticleSystemCurveMode.TwoConstants: return curve.constantMax;
            default:                                   return curve.curveMultiplier;
        }
    }

    private bool TryGetGroundY(out float groundY)
    {
        groundY = transform.position.y;
        Vector3 origin = transform.position + Vector3.up * 0.5f;
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, groundHits, 30f, ~0, QueryTriggerInteraction.Ignore);

        bool found = false;
        float nearest = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            RaycastHit h = groundHits[i];
            if (h.collider == null || h.collider.transform.IsChildOf(transform)) continue; // bỏ qua chính Hsin
            if (h.distance >= nearest) continue;
            nearest = h.distance;
            groundY = h.point.y;
            found = true;
        }
        return found;
    }

    // ═════════════════════════ Kỹ năng Q (Hóa cáo 9s, tái kích hoạt, hồi chiêu 24s) ═════════════════════════
    private float foxCooldownRemaining;
    private float foxFormTimeRemaining;
    private bool foxEarlyExitRequested;

    public float FoxCooldownRemaining => Mathf.Max(0f, foxCooldownRemaining);
    public bool IsFoxOnCooldown => foxCooldownRemaining > 0f;
    public float FoxFormTimeRemaining => isFoxForm ? Mathf.Max(0f, foxFormTimeRemaining) : 0f;
    public bool CanRecastFoxExit => isFoxForm && !foxEnteringMorph && !foxExitingToHuman;

    private void TickCooldowns(float dt)
    {
        // Hồi chiêu Q chỉ bắt đầu đếm ngược sau khi đã kết thúc dạng cáo
        if (!isFoxForm && foxCooldownRemaining > 0f && dt > 0f)
            foxCooldownRemaining = Mathf.Max(0f, foxCooldownRemaining - dt);
    }

    public void TickCooldownsForTest(float dt) => TickCooldowns(dt);
    public void ResetFoxCooldownForTest() => foxCooldownRemaining = 0f;

    /// <summary>Tái kích hoạt Q trong lúc đang ở dạng cáo để trở về dạng Human sớm hơn.</summary>
    public bool RequestEarlyExitFoxForm()
    {
        if (!CanRecastFoxExit)
            return false;

        foxEarlyExitRequested = true;
        return true;
    }

    /// <summary>
    /// Kỹ năng Q: Hóa cáo tối đa 9 giây (hồi chiêu 24 giây chỉ bắt đầu đếm ngược sau khi kết thúc dạng cáo),
    /// miễn nhiễm sát thương (bất tử), không thể tấn công. Có thể tái kích hoạt Q để trở về dạng Human sớm hơn.
    /// Khi kích hoạt và khi biến trở lại thành Human đều nhảy lên và di chuyển nhẹ về phía trước.
    /// </summary>
    public void TriggerFoxTransform()
    {
        if (IsSwimming || isFoxForm || foxCooldownRemaining > 0f || IsExternallyActionLocked || IsJumpAttackLocked) return;
        if (playerEntity != null && playerEntity.IsStunned) return;

        foxEarlyExitRequested = false;
        if (foxCoroutine != null) StopCoroutine(foxCoroutine);
        foxCoroutine = StartCoroutine(FoxTransformRoutine(foxDuration));
    }

    private void TriggerFoxTransformHop()
    {
        if (IsSwimming) return;

        Vector3 forward = desiredDir.sqrMagnitude > 0.001f ? desiredDir : transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;
        forward.Normalize();

        StartBackstepDash(forward, foxTransformForwardDistance, foxTransformHopDuration, foxTransformJumpHeight);
    }

    private void ResetFoxFormImmediate()
    {
        if (foxCoroutine != null)
        {
            StopCoroutine(foxCoroutine);
            foxCoroutine = null;
        }

        isFoxForm = false;
        foxVisualActive = false;
        foxEnteringMorph = false;
        foxExitingToHuman = false;
        foxEarlyExitRequested = false;
        foxFormTimeRemaining = 0f;
        ClearPendingCombatInputs();

        SetFoxVisualActive(false);

        if (footIK != null)
            footIK.suspend = IsSwimming || !grounded;
        if (headLookIK != null)
            headLookIK.suspend = false;
        UpdateFoxIKSuspendState();

        if (playerEntity != null)
            playerEntity.SetInvulnerable(false);
    }

    private void SetFoxVisualActive(bool active)
    {
        if (active)
        {
            if (foxModelInstance == null)
                InitFoxModel();

            if (foxModelInstance == null)
            {
                foxVisualActive = false;
                return;
            }

            if (humanMeshes != null)
            {
                for (int i = 0; i < humanMeshes.Length; i++)
                {
                    if (humanMeshes[i] != null)
                        humanMeshes[i].enabled = false;
                }
            }

            if (animator != null)
            {
                animator.enabled = false;
                humanAnimatorPausedByFox = true;
            }

            foxModelInstance.transform.localPosition = Vector3.zero;
            foxModelInstance.transform.localRotation = Quaternion.identity;
            foxModelInstance.transform.localScale = Vector3.one;
            foxModelInstance.SetActive(true);
            foxVisualActive = true;
            foxAnimParamCache.Invalidate();

            if (!foxAnimatorReady || foxAnimator == null)
            {
                InitFoxAnimatorReference();
                ValidateFoxAnimator();
            }

            if (foxFootIK != null) foxFootIK.ResetRuntimeBlending();
            if (foxHeadLookIK != null) foxHeadLookIK.ResetRuntimeState();
            UpdateFoxIKSuspendState();
            if (Application.isPlaying && EntityStreamingManager.Instance != null)
            {
                EntityStreamingManager.Instance.SyncEntityClothState(playerEntity);
            }
            else if (humanCloths != null && humanCloths.Length > 0)
            {
                ChampionClothUtility.ApplyClothExternalPause(
                    humanCloths,
                    pauseMeshCloth: true,
                    swapMeshClothToOriginal: false,
                    pauseBoneCloth: true);
            }
        }
        else
        {
            foxVisualActive = false;
            if (foxFootIK != null)
            {
                foxFootIK.suspend = true;
                foxFootIK.ResetRuntimeBlending();
            }
            if (foxHeadLookIK != null)
            {
                foxHeadLookIK.suspend = true;
                foxHeadLookIK.ResetRuntimeState();
            }
            if (foxModelInstance != null)
                foxModelInstance.SetActive(false);
            foxAnimParamCache.Invalidate();

            if (humanMeshes != null)
            {
                for (int i = 0; i < humanMeshes.Length; i++)
                {
                    if (humanMeshes[i] != null)
                        humanMeshes[i].enabled = true;
                }
            }

            if (animator != null && (humanAnimatorPausedByFox || !animator.enabled))
            {
                animator.enabled = true;
                humanAnimatorPausedByFox = false;
                humanAnimParamCache.Invalidate();
            }

            if (Application.isPlaying && EntityStreamingManager.Instance != null)
            {
                EntityStreamingManager.Instance.SyncEntityClothState(playerEntity);
            }
            else if (humanCloths != null && humanCloths.Length > 0 && !ChampionClothUtility.ShouldSkipClothBuildForCurrentPreset())
            {
                ChampionClothUtility.ApplyClothExternalPause(
                    humanCloths,
                    pauseMeshCloth: false,
                    swapMeshClothToOriginal: false,
                    pauseBoneCloth: false);
            }
        }
    }

    private IEnumerator FoxTransformRoutine(float duration)
    {
        isFoxForm = true;
        foxVisualActive = false;
        foxEnteringMorph = true;
        foxExitingToHuman = false;
        foxEarlyExitRequested = false;
        foxFormTimeRemaining = Mathf.Max(0f, duration);
        pendingAttackAudio = false;
        pendingAttackVFX = false;
        pendingBasicAttackHit = false;
        pendingJumpAttackLandingImpact = false;
        EndAttackLock();

        if (playerEntity != null) playerEntity.SetInvulnerable(true);
        if (footIK != null) footIK.suspend = true;
        if (headLookIK != null) headLookIK.suspend = true;
        UpdateFoxIKSuspendState();

        // Nhảy lên và di chuyển một chút về phía trước khi kích hoạt Q hóa cáo
        TriggerFoxTransformHop();

        // 1. Phát animation Spell1-Fox-Transform trên dạng người đến frame cuối
        if (animatorReady && animator != null)
        {
            if (!animator.enabled)
            {
                animator.enabled = true;
                humanAnimatorPausedByFox = false;
                humanAnimParamCache.Invalidate();
            }
            animator.ResetTrigger(P_Attack);
            animator.ResetTrigger(P_Emote);
            animator.ResetTrigger(P_SpellHuman);
            animator.SetTrigger(P_SpellFox);

            var waitHumanMorph = WaitForAnimatorStateToFinish(animator, S_Spell1FoxTransform, enterTimeout: 0.35f, maxDuration: 1.5f);
            while (waitHumanMorph.MoveNext())
                yield return waitHumanMorph.Current;
        }

        // Ở frame cuối của Spell1-Fox-Transform: phát VFX & âm thanh Spell1 rồi mới chuyển sang model Hsin-Fox
        SpawnSpell1VFX();
        ResolveAudio()?.PlaySpell1Transform();
        yield return null;

        // 2. Sau khi phát VFX Spell1 -> ẩn model người, bật prefab Hsin-Fox và phát animation của Hsin-Fox
        SetFoxVisualActive(true);

        float foxElapsed = 0f;
        if (foxVisualActive && foxAnimatorReady && foxAnimator != null)
        {
            // Tránh gọi foxAnimator.Rebind() mỗi lần biến hình trong PlayMode (rất nặng cho bot/MagicaCloth);
            // SetActive(true) đã tự khởi tạo lại state machine của Animator.
            if (!Application.isPlaying)
                foxAnimator.Rebind();
            foxAnimParamCache.Invalidate();
            ApplyLocomotionParameters(
                foxAnimator,
                ref foxAnimParamCache,
                IsSwimming,
                grounded,
                gait,
                swimMoving,
                SprintFactor(),
                allowJumpTrigger: false,
                allowSwimBool: true);
            foxAnimator.ResetTrigger(P_SpellHuman);
            foxAnimator.ResetTrigger(P_Jump);

            if (foxAnimator.HasState(0, S_Spell1FoxTransform))
                foxAnimator.Play(S_Spell1FoxTransform, 0, 0f);
            else
                foxAnimator.SetTrigger(P_SpellFox);

            foxAnimator.Update(0f);

            var waitFoxMorphIn = WaitForAnimatorStateToFinish(
                foxAnimator,
                S_Spell1FoxTransform,
                enterTimeout: 0.25f,
                maxDuration: 1.0f,
                dt => foxElapsed += dt);
            while (waitFoxMorphIn.MoveNext())
                yield return waitFoxMorphIn.Current;
        }

        foxEnteringMorph = false;

        // 3. Duy trì trạng thái cáo đủ duration hoặc thoát sớm nếu người chơi tái kích hoạt Q
        bool hasFoxExitClip = foxVisualActive && foxAnimatorReady && foxAnimator != null && foxAnimator.HasState(0, S_Spell1HumanTransform);
        float exitReserve = hasFoxExitClip ? 0.4f : 0f;
        float targetFoxHold = Mathf.Max(foxElapsed, Mathf.Max(0.4f, duration - exitReserve));
        while (foxElapsed < targetFoxHold && !foxEarlyExitRequested)
        {
            foxFormTimeRemaining = Mathf.Max(0f, targetFoxHold - foxElapsed);
            yield return null;
            foxElapsed += GetRoutineDeltaTime();
        }
        foxFormTimeRemaining = 0f;
        foxEarlyExitRequested = false;

        // 4. Phát Spell1-Human-Transform trên Hsin-Fox đến frame cuối trước khi phát VFX Spell1 và về dạng Human
        foxExitingToHuman = true;
        // Nhảy lên và di chuyển một chút về phía trước khi biến trở lại thành Human
        TriggerFoxTransformHop();
        bool humanMorphOutPlayed = false;
        if (foxVisualActive && foxAnimatorReady && foxAnimator != null)
        {
            foxAnimator.ResetTrigger(P_Jump);
            foxAnimator.ResetTrigger(P_SpellFox);

            if (hasFoxExitClip)
            {
                foxAnimator.Play(S_Spell1HumanTransform, 0, 0f);
                foxAnimator.Update(0f);
                var waitFoxMorphOut = WaitForAnimatorStateToFinish(
                    foxAnimator,
                    S_Spell1HumanTransform,
                    enterTimeout: 0.25f,
                    maxDuration: 1.0f);
                while (waitFoxMorphOut.MoveNext())
                    yield return waitFoxMorphOut.Current;
            }
            else
            {
                foxAnimator.SetTrigger(P_SpellHuman);
                float fallbackWait = 0f;
                while (fallbackWait < 0.2f)
                {
                    yield return null;
                    fallbackWait += GetRoutineDeltaTime();
                }
            }
        }
        else if (animatorReady && animator != null && animator.HasState(0, S_Spell1HumanTransform))
        {
            if (humanAnimatorPausedByFox || !animator.enabled)
            {
                animator.enabled = true;
                humanAnimatorPausedByFox = false;
                humanAnimParamCache.Invalidate();
            }
            humanMorphOutPlayed = true;
            animator.ResetTrigger(P_Attack);
            animator.ResetTrigger(P_Emote);
            animator.ResetTrigger(P_SpellFox);
            animator.Play(S_Spell1HumanTransform, 0, 0f);
            animator.Update(0f);
            var waitHumanFallbackOut = WaitForAnimatorStateToFinish(animator, S_Spell1HumanTransform, enterTimeout: 0.25f, maxDuration: 2.0f);
            while (waitHumanFallbackOut.MoveNext())
                yield return waitHumanFallbackOut.Current;
        }

        // Ở frame cuối của Spell1-Human-Transform: phát VFX & âm thanh Spell1 rồi mới trở về dạng người
        SpawnSpell1VFX();
        ResolveAudio()?.PlaySpell1Transform();
        yield return null;

        // 5. Ẩn model cáo, hiện lại model người và phát animation Spell1-Human-Transform trên model người
        SetFoxVisualActive(false);

        if (animatorReady && animator != null)
        {
            animator.ResetTrigger(P_SpellFox);
            animator.ResetTrigger(P_Jump);
            if (!humanMorphOutPlayed)
            {
                if (animator.HasState(0, S_Spell1HumanTransform))
                {
                    animator.Play(S_Spell1HumanTransform, 0, 0f);
                    animator.Update(0f);
                }
                else
                {
                    animator.SetTrigger(P_SpellHuman);
                }
            }
            else
            {
                animator.ResetTrigger(P_SpellHuman);
            }
        }

        foxExitingToHuman = false;
        foxEnteringMorph = false;
        isFoxForm = false;
        // Thời gian hồi chiêu Q chỉ bắt đầu đếm ngược sau khi kết thúc dạng cáo
        foxCooldownRemaining = Mathf.Max(0f, foxCooldown);
        if (playerEntity != null) playerEntity.SetInvulnerable(false);
        foxCoroutine = null;
    }

    private static float GetRoutineDeltaTime()
    {
        return Application.isPlaying ? Time.deltaTime : (1f / 60f);
    }

    private static IEnumerator WaitForAnimatorStateToFinish(
        Animator anim,
        int targetStateHash,
        float enterTimeout,
        float maxDuration,
        System.Action<float> onStep = null)
    {
        if (anim == null || !anim.gameObject.activeInHierarchy || anim.runtimeAnimatorController == null || !anim.HasState(0, targetStateHash))
            yield break;

        float elapsed = 0f;
        bool entered = false;

        while (elapsed < maxDuration)
        {
            if (anim == null || !anim.gameObject.activeInHierarchy || anim.runtimeAnimatorController == null)
                yield break;

            AnimatorStateInfo cur = anim.GetCurrentAnimatorStateInfo(0);
            bool inTrans = anim.IsInTransition(0);
            AnimatorStateInfo next = inTrans ? anim.GetNextAnimatorStateInfo(0) : cur;

            bool curIsTarget = cur.shortNameHash == targetStateHash;
            bool nextIsTarget = inTrans && next.shortNameHash == targetStateHash;

            if (curIsTarget || nextIsTarget)
                entered = true;

            if (curIsTarget)
            {
                if (inTrans && next.shortNameHash != targetStateHash)
                    yield break;

                if (!inTrans && cur.normalizedTime >= 0.99f)
                    yield break;
            }
            else if (entered && !nextIsTarget)
            {
                yield break;
            }
            else if (!entered && elapsed >= enterTimeout)
            {
                yield break;
            }

            yield return null;
            float dt = GetRoutineDeltaTime();
            elapsed += dt;
            onStep?.Invoke(dt);
        }
    }

    /// <summary>
    /// Nhận sát thương: nếu đang bất tử (trạng thái cáo) thì không mất máu.
    /// </summary>
    public void TakeDamage(int damage)
    {
        if (playerEntity == null) playerEntity = GetComponent<PlayerEntity>();
        if (playerEntity == null)
        {
            Debug.LogError("[HsinMovement] Thiếu PlayerEntity; không thể xử lý sát thương qua lõi người chơi.", this);
            return;
        }

        if (playerEntity.IsInvulnerable)
        {
            if (enableCombatDebugLogs)
                Debug.Log($"[{playerName}] Đang ở trạng thái cáo - Miễn nhiễm mọi sát thương!");
            return;
        }

        int applied = playerEntity.ApplyDamage(damage, null, "Incoming");
        if (applied > 0 && enableCombatDebugLogs)
            Debug.Log($"[{playerName}] Nhận {applied} sát thương. Máu còn lại: {currentHP}/{maxHP}");
    }

    private void HandleDeadOnGround(float dt)
    {
        gait = Gait.Idle;
        sprintTimer = 0f;
        currentSpeed = 0f;
        desiredDir = Vector3.zero;
        currentPlanarVelocity = Vector3.zero;
        if (playerEntity != null) playerEntity.SetPlanarVelocity(Vector3.zero);

        if (characterController == null || !characterController.enabled)
            return;

        if (characterController.isGrounded)
        {
            airTime = 0f;
            if (verticalVelocity < 0f) verticalVelocity = -2f;
        }
        else
        {
            airTime += Mathf.Max(0f, dt);
            verticalVelocity += gravity * Mathf.Max(0f, dt);
            MoveOnGround(Vector3.up * (verticalVelocity * Mathf.Max(0f, dt)));
        }
    }

    private void Die()
    {
        if (isDead)
            return;

        isDead = true;
        deathHoldingLastFrame = false;
        pendingAttackAudio = false;
        pendingAttackVFX = false;
        pendingBasicAttackHit = false;
        pendingJumpAttackLandingImpact = false;
        footstepTimer = 0f;
        wasMovingForFootsteps = false;
        ClearPendingCombatInputs();
        EndAttackLock();
        StopBackstepDash();

        var combat = GetComponent<HsinCombat>();
        if (combat != null)
            combat.CancelAllSkillsOnDeath();

        if (footIK != null) footIK.suspend = true;
        if (headLookIK != null) headLookIK.suspend = true;
        UpdateFoxIKSuspendState();

        if (playerEntity != null)
            playerEntity.SetCollisionEnabled(false);

        if (foxVisualActive)
            SetFoxVisualActive(false);

        if (!animatorReady)
        {
            InitAnimatorReference();
            ValidateAnimator();
        }

        if (animator != null && animator.runtimeAnimatorController != null)
        {
            if (!animator.enabled)
            {
                animator.enabled = true;
                humanAnimatorPausedByFox = false;
                humanAnimParamCache.Invalidate();
            }
            if (animator.speed > 0.01f)
                savedAnimatorSpeed = animator.speed;
            animator.speed = savedAnimatorSpeed > 0.01f ? savedAnimatorSpeed : 1f;

            animator.ResetTrigger(P_Attack);
            animator.ResetTrigger(P_Jump);
            animator.ResetTrigger(P_Emote);
            animator.ResetTrigger(P_Spell2);
            animator.ResetTrigger(P_Spell3);
            animator.ResetTrigger(P_SpellFox);
            animator.ResetTrigger(P_SpellHuman);
            animator.SetBool(P_Swimming, false);
            animator.SetBool(P_Stunned, false);
            animator.SetBool(P_IsMoving, false);
            animator.SetInteger(P_Gait, 0);

            animator.SetTrigger(P_Death);
            if (animator.HasState(0, S_Death))
            {
                AnimatorStateInfo cur = animator.GetCurrentAnimatorStateInfo(0);
                bool alreadyDeath = cur.shortNameHash == S_Death
                    || (animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).shortNameHash == S_Death);
                if (!alreadyDeath)
                {
                    animator.CrossFadeInFixedTime(S_Death, 0.12f, 0, 0f);
                }
            }
        }

        ResolveAudio()?.PlayDeath();

        if (Application.isPlaying)
        {
            if (deathCoroutine != null)
                StopCoroutine(deathCoroutine);
            deathCoroutine = StartCoroutine(DeathSequenceRoutine());
        }

        ClearDelayedAttackVFX();
        if (enableCombatDebugLogs)
            Debug.Log($"[{playerName}] Đã bị hạ gục!");
    }

    /// <summary>Coroutine trình tự chết (dùng trực tiếp trong EditMode test).</summary>
    public IEnumerator CreateDeathRoutineForTest() => DeathSequenceRoutine();

    private IEnumerator DeathSequenceRoutine()
    {
        // 1. Chờ animation Death chạy đến frame cuối cùng
        if (animator != null && animator.runtimeAnimatorController != null && animator.HasState(0, S_Death))
        {
            var waitDeathClip = WaitForAnimatorStateToFinish(animator, S_Death, enterTimeout: 0.35f, maxDuration: 6.0f);
            while (waitDeathClip.MoveNext())
                yield return waitDeathClip.Current;

            // Giữ chặt đúng frame cuối của animation Death (hold on last frame)
            if (animator != null && animator.gameObject.activeInHierarchy)
            {
                animator.Play(S_Death, 0, 0.999f);
                animator.Update(0f);
                animator.speed = 0f;
            }
        }

        // 2. Giữ frame cuối trong 3 giây (deathHoldDuration) rồi mới xóa model
        deathHoldingLastFrame = true;
        float holdElapsed = 0f;
        float holdTarget = Mathf.Max(0f, deathHoldDuration);
        while (holdElapsed < holdTarget)
        {
            yield return null;
            holdElapsed += GetRoutineDeltaTime();
        }

        deathCoroutine = null;

        // 3. Nếu trận đấu đang quản lý hồi sinh (ManagedRespawnEnabled), giữ lại object và ẩn model thay vì hủy
        //    để hồi sinh tức thì mà không phải dựng lại Magica Cloth.
        if (playerEntity != null && playerEntity.ManagedRespawnEnabled)
        {
            SetAllVisualRenderersHidden(true);
            yield break;
        }

        // Chế độ đứng riêng lẻ (không quản lý hồi sinh): xóa model sau khi hết 3 giây giữ frame cuối
        if (Application.isPlaying)
            Destroy(gameObject);
        else
            DestroyImmediate(gameObject);
    }

    /// <summary>Đồng bộ mốc vị trí chống drift khi có hệ thống ngoài (spawn/respawn/teleport) dịch chuyển Hsin.</summary>
    public void SyncExpectedTransform()
    {
        expectedPos = transform.position;
        expectedRot = transform.rotation;
        hasExpectedPos = playerEntity == null || !playerEntity.IsRemoteNetworkPlayer;
    }

    /// <summary>Áp dụng trạng thái di chuyển/bơi/nhảy/hóa cáo nhận qua P2P lên Animator & IK của Hsin từ xa.</summary>
    public void ApplyRemoteNetworkState(
        byte remoteGait,
        bool remoteGrounded,
        bool remoteSwimming,
        bool remoteDashing,
        bool remoteFoxForm,
        Vector3 planarVelocity)
    {
        if (!animatorReady)
        {
            InitAnimatorReference();
            ValidateAnimator();
        }

        IsSwimming = remoteSwimming;
        grounded = remoteGrounded;
        gait = (Gait)Mathf.Clamp(remoteGait, 0, 3);
        swimMoving = remoteSwimming && (remoteGait != 0 || planarVelocity.sqrMagnitude > 0.05f);
        currentPlanarVelocity = planarVelocity;
        currentSpeed = planarVelocity.magnitude;
        isFoxForm = remoteFoxForm;

        if (foxVisualActive != remoteFoxForm)
        {
            SetFoxVisualActive(remoteFoxForm);
        }

        bool alive = playerEntity == null || playerEntity.IsAlive;
        bool stunned = playerEntity != null && playerEntity.IsStunned;
        float animSpeed = remoteDashing ? 1.85f : 1.0f;

        if (alive)
        {
            if (animatorReady && animator != null && animator.runtimeAnimatorController != null && !foxVisualActive)
            {
                ApplyLocomotionParameters(
                    animator,
                    ref humanAnimParamCache,
                    remoteSwimming,
                    remoteGrounded,
                    gait,
                    swimMoving,
                    animSpeed,
                    allowJumpTrigger: !remoteFoxForm && !stunned,
                    allowSwimBool: !stunned);
                if (remoteDashing && !remoteSwimming)
                    animator.SetFloat(P_AnimSpeed, animSpeed);
            }

            if (foxVisualActive && foxAnimatorReady && foxAnimator != null && foxModelInstance != null && foxModelInstance.activeInHierarchy)
            {
                ApplyLocomotionParameters(
                    foxAnimator,
                    ref foxAnimParamCache,
                    remoteSwimming,
                    remoteGrounded,
                    gait,
                    swimMoving,
                    animSpeed,
                    allowJumpTrigger: true,
                    allowSwimBool: true);
                if (remoteDashing && !remoteSwimming)
                    foxAnimator.SetFloat(P_AnimSpeed, animSpeed);
            }
        }

        if (footIK != null) footIK.suspend = remoteSwimming || !remoteGrounded || remoteFoxForm || !alive;
        if (headLookIK != null) headLookIK.suspend = remoteFoxForm || stunned || !alive;
        UpdateFoxIKSuspendState();
        prevGrounded = grounded;
    }

    /// <summary>Ẩn hoặc hiện tạm toàn bộ renderer của model (phục vụ spawn 1.5s và trạng thái chờ hồi sinh).</summary>
    public void SetAllVisualRenderersHidden(bool hidden)
    {
        Renderer[] allRenderers = GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < allRenderers.Length; i++)
        {
            if (allRenderers[i] != null)
                allRenderers[i].forceRenderingOff = hidden;
        }
    }

    /// <summary>Đưa nhân vật lên vị trí trên cao và kích hoạt animation Jump rơi xuống đất khi spawn/hồi sinh.</summary>
    public void BeginSpawnDropPose(Vector3 elevatedPosition)
    {
        if (characterController != null)
        {
            bool prevEnabled = characterController.enabled;
            characterController.enabled = false;
            transform.position = elevatedPosition;
            characterController.enabled = prevEnabled;
        }
        else
        {
            transform.position = elevatedPosition;
        }

        expectedPos = transform.position;
        expectedRot = transform.rotation;
        hasExpectedPos = true;

        grounded = false;
        prevGrounded = true;
        airTime = airborneDelay + 0.05f;
        verticalVelocity = -2f;
        currentSpeed = 0f;
        currentPlanarVelocity = Vector3.zero;
        gait = Gait.Idle;

        if (!animatorReady)
        {
            InitAnimatorReference();
            ValidateAnimator();
        }

        if (animator != null && animator.runtimeAnimatorController != null)
        {
            if (!animator.enabled)
            {
                animator.enabled = true;
                humanAnimatorPausedByFox = false;
            }
            animator.speed = savedAnimatorSpeed > 0.01f ? savedAnimatorSpeed : 1f;
            humanAnimParamCache.Invalidate();
            animator.SetBool(P_Grounded, false);
            animator.SetBool(P_Swimming, false);
            animator.SetBool(P_IsMoving, false);
            animator.SetInteger(P_Gait, 0);
            animator.ResetTrigger(P_Death);
            animator.SetTrigger(P_Jump);
            int jumpHash = Animator.StringToHash("Jump");
            if (animator.HasState(0, jumpHash))
            {
                animator.CrossFadeInFixedTime(jumpHash, 0.05f, 0, 0f);
            }
        }
    }

    /// <summary>Hồi sinh Hsin tại vị trí mới mà không cần Instantiate/build lại Magica Cloth.</summary>
    public void ReviveAtPosition(Vector3 spawnPos)
    {
        if (deathCoroutine != null)
        {
            StopCoroutine(deathCoroutine);
            deathCoroutine = null;
        }

        isDead = false;
        deathHoldingLastFrame = false;
        pendingAttackAudio = false;
        pendingAttackVFX = false;
        pendingBasicAttackHit = false;
        pendingJumpAttackLandingImpact = false;
        ClearDelayedAttackVFX();
        ClearPendingCombatInputs();
        EndAttackLock(clearPendingJumpLanding: true);
        StopBackstepDash();
        externalActionLockCount = 0;
        ResetFoxFormImmediate();
        foxCooldownRemaining = 0f;
        playerStamina?.ResetFull();

        var combat = cachedHsinCombat != null ? cachedHsinCombat : GetComponent<HsinCombat>();
        combat?.ResetCooldownsForTest();

        if (characterController != null)
        {
            characterController.enabled = false;
            transform.position = spawnPos;
            characterController.enabled = true;
        }
        else
        {
            transform.position = spawnPos;
        }

        expectedPos = transform.position;
        expectedRot = transform.rotation;
        hasExpectedPos = true;
        currentSpeed = 0f;
        currentPlanarVelocity = Vector3.zero;
        verticalVelocity = -2f;
        gait = Gait.Idle;
        walkToggled = false;
        IsSwimming = false;
        IsInWater = false;

        if (playerEntity != null)
        {
            playerEntity.ClearStun();
            playerEntity.ClearKnockback();
            playerEntity.SetHealth(playerEntity.MaxHealth, allowRevive: true);
            playerEntity.SetCollisionEnabled(true);
        }

        if (animator != null && animator.runtimeAnimatorController != null)
        {
            animator.enabled = true;
            animator.speed = savedAnimatorSpeed > 0.01f ? savedAnimatorSpeed : 1f;
            humanAnimParamCache.Invalidate();
            animator.ResetTrigger(P_Death);
            animator.SetBool(P_Stunned, false);
            animator.SetBool(P_Swimming, false);
            animator.SetBool(P_Grounded, true);
            animator.SetBool(P_IsMoving, false);
            animator.SetInteger(P_Gait, 0);
            int idleHash = Animator.StringToHash("Idle");
            if (animator.HasState(0, idleHash))
                animator.Play(idleHash, 0, 0f);
        }

        SetAllVisualRenderersHidden(false);
        EntityStreamingManager.Instance?.SyncEntityClothState(playerEntity);
        EntityStreamingManager.Instance?.ForceRefresh();
    }

    // ═════════════════════════ Animator ═════════════════════════
    private Vector3 expectedPos;
    private Quaternion expectedRot = Quaternion.identity;
    private bool hasExpectedPos;
    private bool warnedDrift;

    private void CacheAnimatorState()
    {
        if (animatorReady && animator != null && animator.enabled)
        {
            curInfo = animator.GetCurrentAnimatorStateInfo(0);
            inTransition = animator.IsInTransition(0);
            nextInfo = inTransition ? animator.GetNextAnimatorStateInfo(0) : curInfo;
        }

        if (foxVisualActive && foxAnimatorReady && foxAnimator != null && foxModelInstance != null && foxModelInstance.activeInHierarchy)
        {
            foxCurInfo = foxAnimator.GetCurrentAnimatorStateInfo(0);
            foxInTransition = foxAnimator.IsInTransition(0);
            foxNextInfo = foxInTransition ? foxAnimator.GetNextAnimatorStateInfo(0) : foxCurInfo;
        }
    }

    private struct AnimatorParamCache
    {
        public Animator lastAnimator;
        public RuntimeAnimatorController lastController;
        public bool initialized;
        public bool stunned;
        public bool swimming;
        public bool grounded;
        public int gait;
        public bool isMoving;
        public float animSpeed;
        public bool jumpTriggerPending;
        public bool emoteResetDone;

        public void Invalidate()
        {
            initialized = false;
            lastAnimator = null;
            lastController = null;
            jumpTriggerPending = false;
            emoteResetDone = false;
        }
    }

    private AnimatorParamCache humanAnimParamCache;
    private AnimatorParamCache foxAnimParamCache;

    private void UpdateAnimatorParameters(KeyState keys)
    {
        bool swimming = IsSwimming;
        float sprintAnimSpeed = SprintFactor();

        if (animatorReady && animator != null && animator.enabled)
        {
            bool stunned = playerEntity != null && playerEntity.IsStunned;
            bool playingSkill = IsPlayingSpellAnimation();
            bool humanCacheValid = humanAnimParamCache.initialized
                && humanAnimParamCache.lastAnimator == animator
                && humanAnimParamCache.lastController == animator.runtimeAnimatorController;
            if (!humanCacheValid || humanAnimParamCache.stunned != stunned)
            {
                animator.SetBool(P_Stunned, stunned);
                humanAnimParamCache.stunned = stunned;
            }
            if (stunned)
            {
                animator.ResetTrigger(P_Attack);
                animator.ResetTrigger(P_Emote);
                animator.ResetTrigger(P_Spell2);
                animator.ResetTrigger(P_Spell3);
                animator.ResetTrigger(P_SpellFox);
                animator.ResetTrigger(P_SpellHuman);
            }
            ApplyLocomotionParameters(
                animator,
                ref humanAnimParamCache,
                swimming,
                grounded,
                gait,
                swimMoving,
                sprintAnimSpeed,
                allowJumpTrigger: !isFoxForm && !stunned && !IsExternallyActionLocked && !backstepActive && !playingSkill && !attackLocked,
                allowSwimBool: !foxEnteringMorph && !stunned);

            UpdateIdleEmote(keys);
        }

        if (foxVisualActive && foxAnimatorReady && foxAnimator != null && foxModelInstance != null && foxModelInstance.activeInHierarchy)
        {
            bool suppressJump = foxEnteringMorph || foxExitingToHuman || backstepActive;
            ApplyLocomotionParameters(
                foxAnimator,
                ref foxAnimParamCache,
                swimming,
                grounded,
                gait,
                swimMoving,
                sprintAnimSpeed,
                allowJumpTrigger: !suppressJump,
                allowSwimBool: !foxExitingToHuman);
        }

        prevGrounded = grounded;
    }

    private bool IsPlayingSpellAnimation()
    {
        if (!animatorReady || animator == null) return false;
        if (curInfo.IsTag(TagSpell)) return true;
        if (inTransition && nextInfo.IsTag(TagSpell)) return true;
        return false;
    }

    private void ApplyLocomotionParameters(
        Animator target,
        ref AnimatorParamCache cache,
        bool swimming,
        bool isGrounded,
        Gait currentGait,
        bool isSwimMoving,
        float sprintAnimSpeed,
        bool allowJumpTrigger,
        bool allowSwimBool)
    {
        if (target == null || target.runtimeAnimatorController == null) return;

        bool valid = cache.initialized
            && cache.lastAnimator == target
            && cache.lastController == target.runtimeAnimatorController;

        bool effectiveSwim = allowSwimBool && swimming;
        int gaitInt = effectiveSwim ? 0 : (int)currentGait;
        bool moving = effectiveSwim ? isSwimMoving : currentGait != Gait.Idle;
        float speed = (!effectiveSwim && currentGait == Gait.Sprint) ? sprintAnimSpeed : 1f;

        if (!valid)
        {
            cache.lastAnimator = target;
            cache.lastController = target.runtimeAnimatorController;
            cache.initialized = true;
            cache.swimming = effectiveSwim;
            cache.grounded = isGrounded;
            cache.gait = gaitInt;
            cache.isMoving = moving;
            cache.animSpeed = speed;
            target.SetBool(P_Swimming, effectiveSwim);
            target.SetBool(P_Grounded, isGrounded);
            target.SetInteger(P_Gait, gaitInt);
            target.SetBool(P_IsMoving, moving);
            target.SetFloat(P_AnimSpeed, speed);
        }
        else
        {
            if (cache.swimming != effectiveSwim)
            {
                cache.swimming = effectiveSwim;
                target.SetBool(P_Swimming, effectiveSwim);
            }
            if (cache.grounded != isGrounded)
            {
                cache.grounded = isGrounded;
                target.SetBool(P_Grounded, isGrounded);
            }
            if (cache.gait != gaitInt)
            {
                cache.gait = gaitInt;
                target.SetInteger(P_Gait, gaitInt);
            }
            if (cache.isMoving != moving)
            {
                cache.isMoving = moving;
                target.SetBool(P_IsMoving, moving);
            }
            if (Mathf.Abs(cache.animSpeed - speed) > 0.002f)
            {
                cache.animSpeed = speed;
                target.SetFloat(P_AnimSpeed, speed);
            }
        }

        // Nhảy / rơi: Khi ở dưới nước KHÔNG trigger Jump
        if (!allowJumpTrigger || isGrounded || effectiveSwim)
        {
            if (!valid || cache.jumpTriggerPending)
            {
                target.ResetTrigger(P_Jump);
                cache.jumpTriggerPending = false;
            }
        }
        else if (prevGrounded && !effectiveSwim)
        {
            target.SetTrigger(P_Jump);
            cache.jumpTriggerPending = true;
        }
    }

    private void UpdateIdleEmote(KeyState keys)
    {
        bool stunned = playerEntity != null && playerEntity.IsStunned;
        bool active = keys.anyKey || gait != Gait.Idle || !grounded || IsSwimming || isFoxForm || stunned || attackLocked;
        if (active)
        {
            idleTimer = 0f;
            emoteDelay = 0f;
            if (!humanAnimParamCache.emoteResetDone)
            {
                animator.ResetTrigger(P_Emote);
                humanAnimParamCache.emoteResetDone = true;
            }
            return;
        }

        if (!curInfo.IsTag(TagIdle) || inTransition) return;

        if (emoteDelay <= 0f) emoteDelay = Random.Range(emoteDelayMin, Mathf.Max(emoteDelayMin, emoteDelayMax));

        idleTimer += Time.deltaTime;
        if (idleTimer < emoteDelay) return;

        int count = Mathf.Max(1, emoteCount);
        int idx = Random.Range(1, count + 1);
        if (count > 1 && idx == lastEmote) idx = idx % count + 1;
        lastEmote = idx;

        animator.SetInteger(P_EmoteIndex, idx);
        animator.SetTrigger(P_Emote);
        humanAnimParamCache.emoteResetDone = false;

        idleTimer = 0f;
        emoteDelay = 0f;
    }

    // ═════════════════════════ Bơi & Nước ═════════════════════════
    private void UpdateWaterState()
    {
        bool wasInWater = IsInWater;
        bool hasWater = TryGetWaterSurface(out waterSurfaceY);
        hasValidWaterSurface = hasWater;
        float depth = hasWater ? waterSurfaceY - transform.position.y : float.NegativeInfinity;
        CurrentWaterDepth = depth;
        IsInWater = hasWater && depth > 0.05f;

        bool wasSwimming = IsSwimming;
        if (!IsSwimming && depth > swimEnterDepth)
        {
            IsSwimming = true;
        }
        else if (IsSwimming && (depth < swimExitDepth || (characterController.isGrounded && depth < 0.95f)))
        {
            IsSwimming = false;
        }

        // Ghi nhận vận tốc rơi xuống trước khi UpdateWaterState hoặc MoveOnGround xóa/kẹp về -2.
        if ((!wasInWater && IsInWater) || (!wasSwimming && IsSwimming))
        {
            float entryVy = Mathf.Min(verticalVelocity, lastPreClampVerticalVelocity);
            if (entryVy < 0f)
                pendingWaterImpactSpeed = Mathf.Max(pendingWaterImpactSpeed, -entryVy);
        }
        else if (!IsInWater && !IsSwimming && characterController != null && characterController.isGrounded)
        {
            pendingWaterImpactSpeed = 0f;
        }

        if (!wasSwimming && IsSwimming)
        {
            ClearPendingCombatInputs();
            pendingBasicAttackHit = false;
            pendingJumpAttackLandingImpact = false;
            currentSpeed = 0f;
            sprintTimer = 0f;
            verticalVelocity = 0f;
        }
        if (wasSwimming && !IsSwimming) verticalVelocity = 0f;
    }

    private bool TryGetWaterSurface(out float surfaceY)
    {
        surfaceY = 0f;
        if (useManualWaterLevel)
        {
            surfaceY = manualWaterLevel;
            return true;
        }

        if (waterSurface == null)
        {
            if (sharedWaterSurface == null && Time.unscaledTime >= nextSharedWaterLookupTime)
            {
                nextSharedWaterLookupTime = Time.unscaledTime + 2f;
                sharedWaterSurface = FindAnyObjectByType<WaterSurface>();
            }
            waterSurface = sharedWaterSurface;
        }

        if (waterSurface != null && waterSurface.isActiveAndEnabled)
        {
            float baseWaterY = waterSurface.transform.position.y;
            float posY = transform.position.y;

            // Nhanh: khi đang trên cạn cao hơn mặt nước > 8m thì chắc chắn không chạm nước, bỏ qua 8 vòng lặp ProjectPointOnWaterSurface.
            if (!IsInWater && !IsSwimming && posY > baseWaterY + 8f)
            {
                surfaceY = baseWaterY;
                sampledWaterY = baseWaterY;
                hasSampledWaterY = true;
                return true;
            }

            // Giảm tần suất truy vấn mặt nước cho bot (và cho local player khi chưa ở sát mặt nước).
            float now = Time.unscaledTime;
            if (hasSampledWaterY && now < nextWaterQueryTime)
            {
                surfaceY = sampledWaterY;
                return true;
            }

            bool local = isLocalPlayer;
            bool nearWater = IsInWater || IsSwimming || posY <= baseWaterY + 2.5f;
            nextWaterQueryTime = local
                ? (nearWater ? 0f : now + 0.1f)
                : (nearWater ? now + 0.15f : now + 0.45f);

            Vector3 candidate = (Vector3)waterSearchResult.candidateLocationWS;
            waterSearchParameters.startPositionWS = (candidate.sqrMagnitude > 0.001f)
                ? candidate
                : transform.position;
            waterSearchParameters.targetPositionWS = transform.position;
            waterSearchParameters.error = local ? 0.01f : 0.05f;
            waterSearchParameters.maxIterations = local ? 8 : 4;
            waterSearchParameters.includeDeformation = local && nearWater;
            waterSearchParameters.excludeSimulation = false;

            if (waterSurface.ProjectPointOnWaterSurface(waterSearchParameters, out waterSearchResult))
            {
                surfaceY = waterSearchResult.projectedPositionWS.y;
                sampledWaterY = surfaceY;
                hasSampledWaterY = true;
                return true;
            }

            surfaceY = baseWaterY;
            sampledWaterY = baseWaterY;
            hasSampledWaterY = true;
            return true;
        }

        if (suimonoModule == null)
        {
            if (sharedSuimonoModule == null && Time.unscaledTime >= nextSharedSuimonoLookupTime)
            {
                nextSharedSuimonoLookupTime = Time.unscaledTime + 2f;
                sharedSuimonoModule = FindAnyObjectByType<Suimono.Core.SuimonoModule>();
            }
            suimonoModule = sharedSuimonoModule;
            if (suimonoModule == null) return false;
        }

        float tNow = Time.unscaledTime;
        if (!isLocalPlayer && hasSampledWaterY && tNow < nextWaterQueryTime)
        {
            surfaceY = sampledWaterY;
            return true;
        }
        if (!isLocalPlayer)
            nextWaterQueryTime = tNow + (IsInWater || IsSwimming ? 0.15f : 0.45f);

        float[] h = suimonoModule.SuimonoGetHeightAll(transform.position);
        if (h == null || h.Length < 5 || h[4] < 0.5f) return false;

        surfaceY = h[0];
        sampledWaterY = surfaceY;
        hasSampledWaterY = true;
        return true;
    }

    private void HandleSwim(KeyState keys, float dt)
    {
        bool stunned = playerEntity != null && playerEntity.IsStunned;

        Vector3 dir = stunned ? Vector3.zero : ResolveMoveDirection(keys);
        swimMoving = !stunned && keys.move.sqrMagnitude > 0.01f && dir.sqrMagnitude > 0.001f;
        airTime = 0f;
        gait = Gait.Idle;
        currentSpeed = 0f;

        if (swimMoving)
        {
            Quaternion tr = Quaternion.LookRotation(dir, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, tr, rotationSpeed * dt);
        }

        // Giữ người chơi ở một độ sâu cố định dưới mặt nước; không nhận input dọc.
        float floatY = waterSurfaceY - swimFloatDepth;
        float y = transform.position.y;
        float desiredVy = Mathf.Clamp((floatY - y) * 4f, -swimVerticalSpeed, swimVerticalSpeed);

        verticalVelocity = Mathf.Lerp(verticalVelocity, desiredVy, 8f * dt);

        bool exhausted = playerStamina != null && playerStamina.IsSystemActive && playerStamina.IsExhausted;
        bool fastSwim = swimMoving && keys.shiftHeld && !exhausted && (playerStamina == null || playerStamina.CanSprint);
        playerStamina?.Tick(dt, fastSwim);
        exhausted = playerStamina != null && playerStamina.IsSystemActive && playerStamina.IsExhausted;
        if (exhausted) fastSwim = false;

        float speedMultiplier = (keys.ctrlHeld || exhausted)
            ? swimSlowMultiplier
            : fastSwim ? swimFastMultiplier : 1f;
        float speed = swimSpeed * speedMultiplier;
        Vector3 targetHorizontal = swimMoving ? dir * speed : Vector3.zero;
        float swimAccelRate = swimMoving ? swimAcceleration : swimDeceleration;
        currentPlanarVelocity = Vector3.MoveTowards(currentPlanarVelocity, targetHorizontal, swimAccelRate * dt);
        if (playerEntity != null) playerEntity.SetPlanarVelocity(currentPlanarVelocity);
        PlayerCollisionPush activePush = ResolveCollisionPush();
        Vector3 movementVelocity = activePush != null
            ? activePush.GetPlanarVelocityWithPush(currentPlanarVelocity, dt)
            : currentPlanarVelocity;
        characterController.Move((movementVelocity + Vector3.up * verticalVelocity) * dt);
    }
}
