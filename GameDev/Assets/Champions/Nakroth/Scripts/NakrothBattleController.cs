using System.Collections;
using System.Collections.Generic;
using Game.Entity.Player;
using Game.Networking;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.Serialization;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Nakroth15010
{
    public enum NakrothVfxFormMode
    {
        AutoAlternate = 0, // Automatically alternates Form 1 (Blue Rift) <-> Form 2 (Red Shatter) on R and Empowered E
        Form1_Blue = 1,    // Always Form 1 (Blue / Dimensional Cosmic Rift)
        Form2_Red = 2      // Always Form 2 (Red _B / Crimson Ground Shatter)
    }

    /// <summary>
    /// Battle & Exploration controller for Nakroth (15010_hanxin - Dimension Breaker):
    /// - NORMAL Stance (default):
    ///     Idle -> Idleshow | WASD -> Run | Ctrl+WASD -> Walk | Shift+WASD -> Sprint_Come -> Sprint (Moto) -> Sprint_End
    ///     Space -> Jump (standing/walk), Run-Jump (running), or Sprint_Jump (Moto Wheelie Jump when holding Shift!)
    /// - COMBAT Stance (entered on LMB / Q / E / R, auto-returns to Normal after combatTimeout or press C when Idle):
    ///     Idle -> Idle (Combat) | Ctrl+WASD -> Walk-Combat | WASD -> Run-Combat | Shift+WASD -> Sprint-Combat | Stop -> Run_End-Combat (skipped from Walk-Combat)
    ///     Space -> Jump-Combat (standing/walk) or Run-Jump-Combat (running/sprinting)
    /// - LMB: Alternating 4-hit Attack combo (Atk1..4), or Empowered Horizontal Sweep after E (Spell2_2 / Spell2_3)
    /// - Q: Spell 1 (2-stage dash) | E: Spell 2 (Backstep + Empower) | R: Spell 3 Ultimate (2 Forms)
    /// - B: Recall | 1/2/3: Dances | C: Toggle Normal/Combat | Tab: Cycle Form Mode (Auto / Blue / Red)
    /// </summary>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    public class NakrothBattleController : MonoBehaviour,
        IBotLocomotionDriver,
        IBotCombatController,
        IChampionSkillHudProvider,
        IChampionLifecycleDriver,
        IChampionTargetedAbilityController,
        IChampionAimFacingReceiver,
        IVfxPrewarmProvider
    {
        [Header("Core References")]
        [SerializeField] private Animator animator;
        [SerializeField] private CharacterController characterController;
        [SerializeField] private Camera gameplayCamera;

        [Header("Movement & Stance Settings")]
        [SerializeField] private float walkSpeed = 2.4f;
        [SerializeField] private float moveSpeed = 6.2f;
        [SerializeField] private float sprintSpeed = 9.2f;
        [SerializeField] private float turnSpeed = 16f;
        [SerializeField] private float gravity = -15f;
        [SerializeField] private float jumpHeight = 1.25f;
        [SerializeField] private bool faceMouseOnSkillOrAttack = false;

        [Header("Water & Swim Settings (Matches Hsin)")]
        [SerializeField] private WaterSurface waterSurface;
        [SerializeField] private float swimSpeed = 2.0f;
        [SerializeField] private float swimAcceleration = 8.0f;
        [SerializeField] private float swimDeceleration = 4.5f;
        [SerializeField] private float swimFastMultiplier = 1.6f;
        [SerializeField] [Range(0.2f, 1f)] private float swimSlowMultiplier = 0.55f;
        [SerializeField] private float swimVerticalSpeed = 1.5f;
        [SerializeField] private float swimEnterDepth = 1.1f;
        [SerializeField] private float swimExitDepth = 0.8f;
        [SerializeField] private float swimFloatDepth = 1.2f;
        [SerializeField] [Range(0.2f, 1f)] private float wadingMinSpeedFactor = 0.7f;
        [SerializeField] private bool useManualWaterLevel = false;
        [SerializeField] private float manualWaterLevel = 0f;

        [Header("Normal <-> Combat Transition & Playback Speeds")]
        [Tooltip("Seconds of Combat Idle before playing Idlerest and returning to Normal stance (paused/reset while moving; 0 = manual C when Idle).")]
        [SerializeField] private float combatTimeout = 6.0f;
        [Tooltip("Duration of trimmed Idlerest.anim (0..frame 260 @ 60fps = 4.333s) played when returning from Combat Idle to Normal.")]
        [SerializeField] private float idleRestExitDuration = 4.333f;
        [SerializeField] private float combatWalkAnimSpeed = 0.62f;
        [SerializeField] private float combatRunAnimSpeed = 1.0f;
        [SerializeField] private float combatSprintAnimSpeed = 1.38f;
        [SerializeField] private float sprintComeDuration = 0.96f;
        [SerializeField] private float sprintComeBikeStartDelay = 0.22f;
        [SerializeField] private float sprintComeBikeArriveTime = 0.88f;
        [SerializeField] private float sprintComeBikeStartDistance = 11.0f;
        [SerializeField] private float sprintComeBikeStartHeight = 6.5f;
        [SerializeField] private float sprintComeBikeMaxDivePitch = 46f;
        [SerializeField] private float sprintComeBikeMinScale = 0.04f;
        [SerializeField] private float sprintEndDuration = 0.92f;
        [SerializeField] private float sprintEndBikeFlyDuration = 0.68f;
        [SerializeField] private float sprintEndBikeFlyDistance = 15.0f;
        [SerializeField] private float sprintEndBikeAscendHeight = 7.0f;
        [SerializeField] private float sprintEndBikeMaxAscendPitch = 46f;
        [SerializeField] [Range(0f, 0.85f)] private float sprintEndBikeShrinkStart = 0.50f;
        [SerializeField] private float runEndCombatDuration = 0.45f;

        [Header("Jump Settings (Space - Normal & Combat)")]
        [SerializeField] private float jumpDuration = 1.20f;
        [SerializeField] private float sprintJumpDuration = 1.20f;
        [SerializeField] private float runJumpMoveCancelTime = 0.88f;
        [SerializeField] private float standingJumpMoveCancelTime = 0.94f;
        [SerializeField] private float runJumpAirSpeedMultiplier = 1.06f;
        [SerializeField] private float standingJumpAirMoveFactor = 0.35f;
        [SerializeField] private float jumpAirTurnFactor = 0.45f;

        [Header("Animation Transitions (Smooth Blending)")]
        [SerializeField] [Range(0.05f, 0.50f)] private float locomotionFadeDuration = 0.24f;
        [SerializeField] [Range(0.05f, 0.50f)] private float sprintFadeDuration = 0.20f;
        [SerializeField] [Range(0.05f, 0.40f)] private float jumpFadeDuration = 0.16f;
        [SerializeField] [Range(0.05f, 0.50f)] private float jumpLandFadeDuration = 0.24f;
        [SerializeField] [Range(0.05f, 0.35f)] private float combatActionFadeDuration = 0.14f;
        [SerializeField] [Range(0.05f, 0.50f)] private float danceFadeDuration = 0.28f;
        [SerializeField] [Range(0.05f, 0.60f)] private float returnToIdleFadeDuration = 0.28f;
        [SerializeField] [Range(0.05f, 0.50f)] private float recallLayerFadeDuration = 0.25f;

        [Header("Dimension Breaker VFX Form (Spell 3 R & Empowered E have 2 Forms)")]
        [SerializeField] private NakrothVfxFormMode vfxFormMode = NakrothVfxFormMode.AutoAlternate;

        [Header("Attack Combo (Left Click)")]
        [SerializeField] private float attackLockDuration = 0.42f;
        [SerializeField] private float attackFullDuration = 0.85f;
        [SerializeField] private float comboResetWindow = 2.2f;
        [SerializeField] private float attackForwardStep = 0.5f;

        [Header("Spell 1 (Q - 2 Stage Dash)")]
        [SerializeField] private float spell1Cooldown = 3.0f;
        [SerializeField] private float spell1Stage2Window = 5.0f;
        [SerializeField] private float spell1DashDistance = 12.0f;
        [SerializeField] private float spell1Stage2DashDistance = 11.5f;
        [SerializeField] private float spell1DashTime = 0.28f;
        [SerializeField] private float spell1LockTime = 0.46f;

        [Header("Spell 2 (E - Back-step & Empowered Sweep)")]
        [SerializeField] private float spell2Cooldown = 3.0f;
        [SerializeField] private float spell2BackDashDistance = 5.0f;
        [SerializeField] private float spell2DashTime = 0.22f;
        [SerializeField] private float spell2LockTime = 0.36f;
        [SerializeField] private float spell2EmpowerDuration = 4.5f;
        [SerializeField] private float spell2EmpoweredAttackLock = 0.48f;
        [SerializeField] private float spell2EmpoweredWave1ForwardOffset = 1.0f;

        [Header("Spell 3 (R - Ultimate Flurry - 3 Slashes & Camera Zoom)")]
        [SerializeField] private float spell3Cooldown = 6.0f;
        [SerializeField] private float spell3LockTime = 1.85f;
        [SerializeField] [Range(0.5f, 2.5f)] private float spell3SlashScale = 1.3f;
        [SerializeField] [Range(0f, 6f)] private float spell3CameraZoomOutOffset = 2.8f;
        [SerializeField] [Range(2f, 30f)] private float spell3CameraZoomOutSpeed = 14f;
        [SerializeField] [Range(1f, 20f)] private float spell3CameraZoomReturnSpeed = 5.5f;

        [Header("Skill Aim & Knockup / Screen Shake")]
        [SerializeField] private float spell1Stage1ImpactRadius = 3.6f;
        [SerializeField] private float spell1Stage2ImpactRadius = 4.4f;
        [SerializeField] private float spell1Stage1KnockupHeight = 1.85f;
        [SerializeField] private float spell1Stage1KnockupDuration = 0.85f;
        [SerializeField] private float spell2AimArrowWidth = 2.1f;
        [SerializeField] private float spell3FinalKnockupHeight = 2.15f;
        [SerializeField] private float spell3FinalKnockupDuration = 0.95f;
        [SerializeField] private float lightShakeAmplitude = 0.20f;
        [SerializeField] private float lightShakeRotation = 1.8f;
        [SerializeField] private float lightShakeDuration = 0.24f;
        [SerializeField] private float strongShakeAmplitude = 0.85f;
        [SerializeField] private float strongShakeRotation = 6.5f;
        [SerializeField] private float strongShakeDuration = 0.55f;

        [Header("Battle VFX - Normal Attacks (LMB)")]
        public GameObject vfxAttack1;             // Hanxin_attack_01
        public GameObject vfxAttack2;             // Hanxin_attack_02
        public GameObject vfxAttack3;             // Hanxin_attack_03
        public GameObject vfxAttack4;             // Hanxin_attack_04

        [Header("Battle VFX - Spell 1 (Q - Stage 1 Uppercut Slash, Stage 2 High Leap Crater)")]
        public GameObject vfxSpell1Stage1Slash;   // Hanxin_attack01_spell06 (Stage 1: low dash + vertical uppercut slash + crack)
        public GameObject vfxSpell1Stage1Impact;  // Hanxin_attack01_spell04 (Stage 1: circular ground impact burst + stones)
        public GameObject vfxSpell1Stage2Crater;  // Hanxin_attack01_spell03 (Stage 2: 4.56m leap slam -> 4-star explosion + starry crater)
        public GameObject vfxDashSmokeTrail;      // T2_spell01_01 (EF_kzy_nkls_T2_spell_02: billowing white anime speed smoke + speed lines for E & Q dash)

        [Header("Battle VFX - Spell 2 (E Backstep + Empowered LMB Sweep)")]
        public GameObject vfxSpell2Fade;          // T2_spell02_fade (world-space cyber clone dissolving at jump-off spot)
        public GameObject vfxSpell2Cast;          // Hanxin_attack01_spell05 (backstep cone dash gust)
        public GameObject vfxSpell2EmpoweredWave1;// Hanxin_attack01_spell02 (Form 1 Empowered LMB: huge 180° horizontal sweep shockwave)
        public GameObject vfxSpell2EmpoweredWave2;// Hanxin_attack01_spell02_2 (Form 2 Empowered LMB: huge DOUBLE horizontal sweep shockwave)
        public GameObject vfxSpell2Attack;        // T2_spell02_attack (Form 1 cyber clone slashing for Spell2_2)
        public GameObject vfxSpell2AttackB;       // T2_spell02_attack_B (Form 2 cyber clone slashing for Spell2_3)

        [Header("Battle VFX - Spell 3 (R) Form 1: Blue Cosmic Rift (all self-timed from t=0)")]
        public GameObject vfxSpell3Main;          // T2_spell03 (0.00..1.73s)
        public GameObject vfxSpell3Slash1;        // T2_spell03_01 (0.03..0.47s)
        public GameObject vfxSpell3Slash2;        // T2_spell03_02 (0.23..0.70s)
        public GameObject vfxSpell3Slash3;        // T2_spell03_03 (0.60..1.30s)
        public GameObject vfxSpell3Slash4;        // T2_spell03_04 (1.07..1.77s, Cosmic Galaxy Rift Plane006)

        [Header("Battle VFX - Spell 3 (R) Form 2: Red Crimson Shatter (_B, all self-timed from t=0)")]
        public GameObject vfxSpell3MainB;         // T2_spell03_B (0.00..1.67s)
        public GameObject vfxSpell3Slash1B;       // T2_spell03_01_B (0.10..0.43s)
        public GameObject vfxSpell3Slash2B;       // T2_spell03_02_B (0.23..0.57s)
        public GameObject vfxSpell3Slash3B;       // T2_spell03_03_B (0.57..1.27s)
        public GameObject vfxSpell3Slash4B;       // T2_spell03_04_B (1.17..1.90s, 3 Spiked Crimson Ground Shatters)

        [Header("Battle VFX - Sprint, Recall & Dance05")]
        [FormerlySerializedAs("vfxSprintTrail")]
        public GameObject vfxSprintBike;          // T2_Spint (cyber motorcycle for Shift+WASD Sprint)
        public GameObject vfxRecall;              // Huicheng_tongyong_01 (7.67s recall)
        public GameObject vfxRecallArrive;        // huijidi_01 (0.60s GoHome motorcycle dissolve)
        public GameObject vfxDance05Clone;        // T2_run (Dance05 cyber clone)

        [Header("Battle VFX - Target Hit / Hurt (On Enemy / Dummy Collider)")]
        public GameObject vfxHurtNormal;          // Hanxin_hurt_01 (Normal Attack impact)
        public GameObject vfxHurtSkill;           // Hanxin_hurt_02 (Skill Q / E Empowered / R hits 1-2)
        public GameObject vfxHurtUltimate;        // Hanxin_hurt_03 (Skill R hits 3-4)

        [Header("Combat Hitbox & Target Dummy")]
        [SerializeField] private bool isTargetDummy = false;
        [SerializeField] private bool autoDetectDuplicateAsDummy = true;
        [SerializeField] private LayerMask hitTargetLayers = ~0;
        [SerializeField] [Range(0.5f, 2.5f)] private float hurtVfxScale = 1.15f;

        [Header("Audio Settings (AoV 3-Bus: SFX / Priority VO / Cancellable Action)")]
        [SerializeField] [Range(0f, 1.5f)] private float sfxVolume = 0.9f;
        [SerializeField] [Range(0f, 1.5f)] private float voVolume = 1.0f;
        [SerializeField] [Range(0f, 1.5f)] private float actionAudioVolume = 0.85f;
        [SerializeField] [Range(0f, 1f)] private float audioSpatialBlend = 0f; // 0 = 2D Stereo (AoV Self Hero Bus)
        [SerializeField] [Range(0f, 1f)] private float attackGruntChance = 0.50f;
        [SerializeField] [Range(0f, 1f)] private float skillVoChance = 0.75f;
        [SerializeField] private float attackGruntMinGap = 0.75f;
        [SerializeField] private float moveVoFirstDelay = 3.5f;
        [SerializeField] private float moveVoIntervalMin = 12.0f;
        [SerializeField] private float moveVoIntervalMax = 18.0f;

        [Header("Battle SFX Clips (Hero_HanXin_Skin_15009_SFX)")]
        public AudioClip[] sfxAttack1;            // Play_HanXin_Attack1_Skin9 (Atk1 / Atk3)
        public AudioClip sfxAttack2;              // Play_HanXin_Attack2_Skin9 (Atk4 Knockup)
        public AudioClip[] sfxAttack3;            // Play_HanXin_Attack3_Skin9 (Atk2)
        public AudioClip[] sfxAttack1Hit;         // Play_HanXin_Attack1_Hit_Skin9
        public AudioClip sfxAttack2Hit;           // Play_HanXin_Attack2_Hit_Skin9
        public AudioClip[] sfxAttack3Hit;         // Play_HanXin_Attack3_Hit_Skin9
        public AudioClip sfxSkillA1;              // Play_HanXin_Skill_A_1_Skin9 (Q Stage 1)
        public AudioClip sfxSkillA2;              // Play_HanXin_Skill_A_2_Skin9 (Q Stage 2)
        public AudioClip[] sfxSkillAHit;          // Play_HanXin_Skill_A_Hit_1_2_Skin9
        public AudioClip sfxSkillBDash;           // Play_HanXin_Skill_B_Skin9 (E Dash)
        public AudioClip sfxSkillB2Sweep;         // Play_HanXin_Skill_B_2_Skin9 (E Empowered Form 1)
        public AudioClip sfxSkillB2SweepAlt;      // Skill_B_2_Sweep_Alt (E Empowered Form 2)
        public AudioClip sfxSkillBHit;            // Play_HanXin_Skill_B_Hit_Skin9
        public AudioClip sfxSkillCCast;           // Play_HanXin_Skill_C_Skin9 (R Flurry)
        public AudioClip[] sfxSkillCHit;          // Play_HanXin_Skill_C_Hit_Skin9
        public AudioClip sfxRecallBack;           // Recall_Back_231799714 (8.77s Moto Recall)
        public AudioClip sfxDance01;              // Dance_01_855375393 (Dance01_Ciyuan)
        public AudioClip sfxDance02;              // Dance_02_1029977812 (Dance02_Ciyuan)
        public AudioClip sfxDance15009;           // Dance_15009_302700414 (Play_15009_Dance)

        [Header("Battle VO Clips (Hero_HanXin_Skin_15009_VO - Japanese Anime VA)")]
        public AudioClip[] voAttackLight;         // Play_HanXin_Voice_Short_Skin9 (3 light grunts)
        public AudioClip[] voAttackHeavy;         // EV_3653653418 (3 heavy grunts)
        public AudioClip[] voSkillA;              // Play_HanXin_VOX_Skill_A_Skin9 (Q VO HQ)
        public AudioClip[] voSkillB;              // Play_HanXin_VOX_Skill_B_Skin9 (E VO HQ)
        public AudioClip[] voSkillC;              // Play_HanXin_VOX_Skill_C_Skin9 (R VO HQ)
        public AudioClip[] voMove;                // Play_HanXin_Voice_Move_Skin9 (13 move/ambient lines)
        public AudioClip[] voDead;                // Play_HanXin_Voice_Dead_Skin9 (3 death lines)
        public AudioClip voRecallBack;            // VO_Recall_Back_560124548 ("Ares, ikuzo!")
        public AudioClip voSpecialTaunt;          // VO_Special_Taunt_148624340 (Idlerest / Taunt)

        [Header("HUD")]
        [SerializeField] private bool showDebugHUD = true;

        // Animator state & parameter hashes (verified against 15010_HanXin_Animator.controller)
        private static readonly int HashIdleShow = Animator.StringToHash("Idleshow");
        private static readonly int HashIdle = Animator.StringToHash("Idle");
        private static readonly int HashIdleRest = Animator.StringToHash("Idlerest");
        private static readonly int HashWalkNormal = Animator.StringToHash("Walk");
        private static readonly int HashRunNormal = Animator.StringToHash("Run");
        private static readonly int HashSprintCome = Animator.StringToHash("Sprint_Come");
        private static readonly int HashSprint = Animator.StringToHash("Sprint");
        private static readonly int HashSprintEnd = Animator.StringToHash("Sprint_End");
        private static readonly int HashSprintJump = Animator.StringToHash("Sprint_Jump");
        private static readonly int HashSprintBikeState = Animator.StringToHash("EF_kzy_nkls_T2_Spint");
        private const float SprintLoopLengthSec = 2.0f;
        // Exact phase in Sprint.anim (t=1.468s / 2.0s) matching Sprint_Come end seat pose within 3mm
        private const float SprintSeatStartNormTime = 0.734f;
        private static readonly int HashWalkCombat = Animator.StringToHash("Walk-Combat");
        private static readonly int HashRunCombat = Animator.StringToHash("Run-Combat");
        private static readonly int HashSprintCombat = Animator.StringToHash("Sprint-Combat");
        private static readonly int HashRunEndCombat = Animator.StringToHash("Run_End-Combat");
        private static readonly int HashJumpNormal = Animator.StringToHash("Jump");
        private static readonly int HashJumpCombat = Animator.StringToHash("Jump-Combat");
        private static readonly int HashRunJumpNormal = Animator.StringToHash("Run-Jump");
        private static readonly int HashRunJumpCombat = Animator.StringToHash("Run-Jump-Combat");
        private static readonly int HashRunSpeed = Animator.StringToHash("runSpeed");
        private static readonly int HashNormalLoco = Animator.StringToHash("normalLoco");
        private static readonly int HashCombatLoco = Animator.StringToHash("combatLoco");
        private static readonly int HashAtk1 = Animator.StringToHash("Atk1");
        private static readonly int HashAtk2 = Animator.StringToHash("Atk2");
        private static readonly int HashAtk3 = Animator.StringToHash("Atk3");
        private static readonly int HashAtk4 = Animator.StringToHash("Atk4");
        private static readonly int HashSpell1_1 = Animator.StringToHash("Spell1_1");
        private static readonly int HashSpell1_2 = Animator.StringToHash("Spell1_2");
        private static readonly int HashSpell2_1 = Animator.StringToHash("Spell2_1");
        private static readonly int HashSpell2_2 = Animator.StringToHash("Spell2_2");
        private static readonly int HashSpell2_3 = Animator.StringToHash("Spell2_3");
        private static readonly int HashSpell3 = Animator.StringToHash("Spell3");
        private static readonly int HashHome = Animator.StringToHash("Home");
        private static readonly int HashGoHome = Animator.StringToHash("GoHome");
        private static readonly int HashLayer2Empty = Animator.StringToHash("New State 1");
        private static readonly int HashDance1 = Animator.StringToHash("Dance01_Ciyuan");
        private static readonly int HashDance2 = Animator.StringToHash("Dance02_Ciyuan");
        private static readonly int HashDance5 = Animator.StringToHash("Dance05");
        private static readonly int HashSwimCloneState = Animator.StringToHash("EF_kzy_nkls_dance_05");
        private static readonly int HashStun = Animator.StringToHash("Stun");
        private static readonly int HashParamStun = Animator.StringToHash("stun");

        private static readonly int[] AttackHashes = { HashAtk1, HashAtk2, HashAtk3, HashAtk4 };

        private static NakrothBattleController _primaryPlayer;
        private static WaterSurface _sharedWaterSurface;
        private static float _nextSharedWaterLookupTime = -10f;
        private static Suimono.Core.SuimonoModule _sharedSuimonoModule;
        private static float _nextSharedSuimonoLookupTime = -10f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticPlayer()
        {
            _primaryPlayer = null;
            _sharedWaterSurface = null;
            _nextSharedWaterLookupTime = -10f;
            _sharedSuimonoModule = null;
            _nextSharedSuimonoLookupTime = -10f;
        }

        // Target dummy state
        private float _dummyStunTimer;
        private float _dummyHitFlashTimer;
        private Vector3 _dummyBasePos;
        private bool _dummyHasBasePos;
        private Vector3 _dummyRecoilDir;

        private enum HitSoundKind { Attack, SkillA, SkillB, SkillC, SkillCFinal }

        private enum LocomotionPhase
        {
            Idle,
            NormalWalk,
            NormalRun,
            NormalSprintCome,
            NormalSprint,
            NormalSprintJump,
            NormalSprintEnd,
            CombatMove,
            CombatRunEnd,
            CombatExitIdleRest,
            Jumping
        }

        // Runtime stance & locomotion state
        private bool _isInCombat;
        private float _combatTimer;
        private LocomotionPhase _locoPhase = LocomotionPhase.Idle;
        private float _locoPhaseElapsed;
        private float _locoPhaseDuration;
        private int _activeJumpStateHash;
        private float _activeStateSpeed = 1f;
        private bool _wasCombatWalkingCtrl;
        private float _currentRunAnimSpeed = 1f;
        private bool _jumpIsRunning;
        private Vector3 _jumpMoveDir = Vector3.forward;
        private float _jumpMoveSpeed;

        // Runtime action state
        private int _currentBaseHash;
        private int _activeActionHash;
        private float _actionElapsed;
        private int _attackComboIndex;
        private float _lastAttackTime = -99f;
        private float _actionLockTimer;
        private float _actionAnimTimer;
        private bool _isPerformingAction;
        private bool _isDashing;
        private bool _isRecalling;
        private float _recallLayerWeight;
        private float _targetRecallLayerWeight;
        private Vector3 _sprintJumpBikeEntryPos;
        private Quaternion _sprintJumpBikeEntryRot = Quaternion.identity;
        private bool _hasSprintJumpBikeEntry;
        private float _idleTimer;
        private float _verticalVelocity;

        // Auto-alternating form toggle for R & Empowered E (0 = Form 1 Blue, 1 = Form 2 Red)
        private bool _nextSpell3IsRed;
        private bool _nextEmpoweredEIsRed;

        // Cooldowns & Buffs
        private float _spell1CdTimer;
        private float _spell1Stage2Timer;
        private float _spell2CdTimer;
        private float _spell2EmpowerTimer;
        private float _spell3CdTimer;

        // Active runtime VFX handles
        private AoVShowBattleModelDriver _showDriver;
        private GameObject _activeSprintVfx;
        private Animator _activeSprintVfxAnimator;
        private readonly List<GameObject> _departingSprintBikes = new List<GameObject>();
        private GameObject _activeRecallVfx;
        private GameObject _activeDanceVfx;
        private GameObject _activeSwimCloneVfx;
        private Animator _activeSwimCloneAnimator;
        private readonly List<GameObject> _defaultWeaponFx = new List<GameObject>();
        private readonly List<GameObject> _empoweredWeaponFx = new List<GameObject>();
        private readonly List<GameObject> _extraCombatWeaponFx = new List<GameObject>();
        private Coroutine _dashCoroutine;
        private Coroutine _recallCoroutine;
        private string _currentActionLabel = "Idleshow";

        // Runtime 3-bus audio state (mirrors AoV Wwise Self SFX / Priority VO / Cancellable Action)
        private AudioSource _sfxSource;
        private AudioSource _voSource;
        private AudioSource _actionSource;
        private int _currentVoPriority;
        private float _lastAttackGruntTime = -99f;
        private float _moveVoCountdown;
        private float _lastTauntTime = -99f;
        private readonly List<int> _moveVoDeck = new List<int>();
        private int _lastAttack1Idx = -1;
        private int _lastAttack3Idx = -1;
        private int _lastLightGruntIdx = -1;
        private int _lastHeavyGruntIdx = -1;
        private int _lastSkillAVoIdx = -1;
        private int _lastSkillBVoIdx = -1;
        private int _lastSkillCVoIdx = -1;

        // Match & shared gameplay integration (PlayerEntity, PlayerStamina, Bot AI, P2P, SkillAim, Water)
        private PlayerEntity _entity;
        private PlayerStamina _stamina;
        private PlayerAimAssist _aimAssist;
        private SkillAimController _skillAim;
        private bool _isMatchManaged;
        private bool _hasBotCommand;
        private BotMovementCommand _botCommand;
        private bool _staminaDashAnimActive;
        private bool _swimAnimSpeedModified;
        private bool _wasDeadState;
        private bool _wasStunnedState;
        private bool _spawnDropFalling;
        private bool _visualsHidden;
        private byte _currentNetworkGait;
        private Vector3 _lastPlanarVelocity;
        private bool _remoteCombatPending;
        private float _remoteCombatHoldTimer;
        private float _botAttackCooldownGuard;

        // Water & Swim runtime state (matches HsinMovement)
        private WaterSearchParameters _waterSearchParameters;
        private WaterSearchResult _waterSearchResult;
        private Suimono.Core.SuimonoModule _suimonoModule;
        private bool _hasValidWaterSurface;
        private float _waterSurfaceY;
        private float _sampledWaterY;
        private bool _hasSampledWaterY;
        private float _nextWaterQueryTime;
        private Vector3 _swimPlanarVelocity;

        // Spell 3 (R) temporary camera zoom-out state
        private bool _spell3CameraZoomActive;
        private float _spell3CameraZoomTimer;
        private ThirdPersonOrbitCamera _zoomedOrbitCamera;

        // Public read-only properties for IK, AimAssist, Streaming & HUD
        public PlayerEntity Entity => _entity;
        public Camera GameplayCamera => gameplayCamera;
        public bool IsSwimming { get; private set; }
        public bool IsInWater { get; private set; }
        public float CurrentWaterDepth { get; private set; }
        public float CurrentWaterSurfaceY => _waterSurfaceY;
        public bool IsInCombat => _isInCombat;
        public bool IsPerformingCombatAction => _isPerformingAction || _isDashing || (_stamina != null && _stamina.IsDashing);
        public bool IsJumping => _locoPhase == LocomotionPhase.Jumping || _locoPhase == LocomotionPhase.NormalSprintJump || _spawnDropFalling;
        public bool IsOnSprintMoto => _locoPhase == LocomotionPhase.NormalSprintCome || _locoPhase == LocomotionPhase.NormalSprint || _locoPhase == LocomotionPhase.NormalSprintJump || _locoPhase == LocomotionPhase.NormalSprintEnd;
        public bool IsWalkingGait => _locoPhase == LocomotionPhase.NormalWalk || (_locoPhase == LocomotionPhase.CombatMove && _wasCombatWalkingCtrl);
        public bool IsIdleGrounded => !IsSwimming && !_isPerformingAction && !_isDashing && _locoPhase == LocomotionPhase.Idle;
        public float PlanarSpeed => _lastPlanarVelocity.magnitude;

        // IChampionTargetedAbilityController (prevents PlayerAimAssist fallback gold pointer on E/R and fallback LMB)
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
            _skillAim = GetComponent<SkillAimController>();
            if (_skillAim == null && isLocalPlayer)
                _skillAim = gameObject.AddComponent<SkillAimController>();
            if (cam != null)
                gameplayCamera = cam;

            _isMatchManaged = _entity != null;
            isTargetDummy = false;
            autoDetectDuplicateAsDummy = false;
            showDebugHUD = false;

            // Local player nghe 2D stereo; bot / remote dùng 3D spatial audio để không ồn đè lên người chơi
            audioSpatialBlend = isLocalPlayer ? 0f : 1f;
            if (_sfxSource != null) _sfxSource.spatialBlend = audioSpatialBlend;
            if (_voSource != null) _voSource.spatialBlend = audioSpatialBlend;
            if (_actionSource != null) _actionSource.spatialBlend = audioSpatialBlend;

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
                animator = GetComponentInChildren<Animator>();
            if (characterController == null)
                characterController = GetComponent<CharacterController>();
            if (gameplayCamera == null)
                gameplayCamera = Camera.main;
            _showDriver = GetComponent<AoVShowBattleModelDriver>();
            _entity = GetComponent<PlayerEntity>();
            _stamina = GetComponent<PlayerStamina>();
            _aimAssist = GetComponent<PlayerAimAssist>();
            _skillAim = GetComponent<SkillAimController>();
            if (_skillAim == null && (_entity == null || _entity.IsLocalPlayer))
                _skillAim = gameObject.AddComponent<SkillAimController>();

            if (_entity != null)
            {
                _isMatchManaged = true;
                isTargetDummy = false;
                autoDetectDuplicateAsDummy = false;
                showDebugHUD = false;
                _entity.Died -= HandleEntityDied;
                _entity.Died += HandleEntityDied;
            }
            else
            {
                ResolveDummyMode();
            }

            EnsureHitboxCollider();
            EnsureDefaultVfxAssigned();
            EnsureDefaultAudioAssigned();
            SetupAudioSources();
            _moveVoCountdown = Mathf.Max(1.0f, moveVoFirstDelay);
            CacheWeaponEffects();
            RefreshWeaponFireState();

            if (animator != null && animator.layerCount > 2)
                animator.SetLayerWeight(2, 0f);
        }

        private void OnDisable()
        {
            _skillAim?.CancelAim(markCancelledKeyWaitRelease: false);
            ClearSpell3CameraZoom();
            StopSwimCloneVfx();
        }

        private void OnDestroy()
        {
            _skillAim?.CancelAim(markCancelledKeyWaitRelease: false);
            ClearSpell3CameraZoom();
            StopSwimCloneVfx();
            if (_entity != null)
                _entity.Died -= HandleEntityDied;
            if (_primaryPlayer == this)
                _primaryPlayer = null;
            for (int i = 0; i < _departingSprintBikes.Count; i++)
            {
                if (_departingSprintBikes[i] != null)
                    Destroy(_departingSprintBikes[i]);
            }
            _departingSprintBikes.Clear();
        }

        private void ResolveDummyMode()
        {
            if (isTargetDummy) return;
            if (!autoDetectDuplicateAsDummy) return;

            string n = gameObject.name;
            bool looksLikeDuplicate =
                n.Contains("(1)") || n.Contains("(2)") || n.Contains("(3)") ||
                n.IndexOf("Dummy", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Enemy", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Target", System.StringComparison.OrdinalIgnoreCase) >= 0;

            if (looksLikeDuplicate || (_primaryPlayer != null && _primaryPlayer != this))
            {
                isTargetDummy = true;
            }
            else
            {
                _primaryPlayer = this;
            }
        }

        private void EnsureHitboxCollider()
        {
            CapsuleCollider cap = GetComponent<CapsuleCollider>();
            if (cap == null)
            {
                cap = gameObject.AddComponent<CapsuleCollider>();
                cap.isTrigger = true;
                cap.center = new Vector3(0f, 1.0f, 0f);
                cap.radius = 0.55f;
                cap.height = 2.0f;
            }
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            EnsureDefaultVfxAssigned();
            EnsureDefaultAudioAssigned();
        }
#endif

        private void EnsureDefaultVfxAssigned()
        {
#if UNITY_EDITOR
            const string dir = "Assets/Champions/Nakroth/Prefab/Battle/VFX/";
            if (vfxAttack1 == null)              vfxAttack1 = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "Hanxin_attack_01.prefab");
            if (vfxAttack2 == null)              vfxAttack2 = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "Hanxin_attack_02.prefab");
            if (vfxAttack3 == null)              vfxAttack3 = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "Hanxin_attack_03.prefab");
            if (vfxAttack4 == null)              vfxAttack4 = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "Hanxin_attack_04.prefab");

            // Spell 1 (Q: Stage 1 Uppercut Slash = spell06 + spell04; Stage 2 High Leap Slam Crater = spell03) & Dash Smoke Trail (T2_spell01_01)
            if (vfxSpell1Stage1Slash == null)    vfxSpell1Stage1Slash = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "Hanxin_attack01_spell06.prefab");
            if (vfxSpell1Stage1Impact == null)   vfxSpell1Stage1Impact = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "Hanxin_attack01_spell04.prefab");
            if (vfxSpell1Stage2Crater == null)   vfxSpell1Stage2Crater = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "Hanxin_attack01_spell03.prefab");
            if (vfxDashSmokeTrail == null)       vfxDashSmokeTrail = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "T2_spell01_01.prefab");

            // Spell 2 (E + Empowered LMB)
            if (vfxSpell2Fade == null)           vfxSpell2Fade = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "T2_spell02_fade.prefab");
            if (vfxSpell2Cast == null)           vfxSpell2Cast = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "Hanxin_attack01_spell05.prefab");
            if (vfxSpell2EmpoweredWave1 == null) vfxSpell2EmpoweredWave1 = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "Hanxin_attack01_spell02.prefab");
            if (vfxSpell2EmpoweredWave2 == null) vfxSpell2EmpoweredWave2 = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "Hanxin_attack01_spell02_2.prefab");
            if (vfxSpell2Attack == null)         vfxSpell2Attack = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "T2_spell02_attack.prefab");
            if (vfxSpell2AttackB == null)        vfxSpell2AttackB = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "T2_spell02_attack_B.prefab");

            // Spell 3 (R) Form 1 (Blue Cosmic Rift)
            if (vfxSpell3Main == null)           vfxSpell3Main = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "T2_spell03.prefab");
            if (vfxSpell3Slash1 == null)         vfxSpell3Slash1 = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "T2_spell03_01.prefab");
            if (vfxSpell3Slash2 == null)         vfxSpell3Slash2 = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "T2_spell03_02.prefab");
            if (vfxSpell3Slash3 == null)         vfxSpell3Slash3 = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "T2_spell03_03.prefab");
            if (vfxSpell3Slash4 == null)         vfxSpell3Slash4 = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "T2_spell03_04.prefab");

            // Spell 3 (R) Form 2 (Red Crimson Shatter)
            if (vfxSpell3MainB == null)          vfxSpell3MainB = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "T2_spell03_B.prefab");
            if (vfxSpell3Slash1B == null)        vfxSpell3Slash1B = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "T2_spell03_01_B.prefab");
            if (vfxSpell3Slash2B == null)        vfxSpell3Slash2B = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "T2_spell03_02_B.prefab");
            if (vfxSpell3Slash3B == null)        vfxSpell3Slash3B = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "T2_spell03_03_B.prefab");
            if (vfxSpell3Slash4B == null)        vfxSpell3Slash4B = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "T2_spell03_04_B.prefab");

            // Sprint, Recall, Dance05
            if (vfxSprintBike == null)           vfxSprintBike = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "T2_Spint.prefab");
            if (vfxRecall == null)               vfxRecall = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "Huicheng_tongyong_01.prefab");
            if (vfxRecallArrive == null)         vfxRecallArrive = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "huijidi_01.prefab");
            if (vfxDance05Clone == null)         vfxDance05Clone = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "T2_run.prefab");

            // Target Hit / Hurt VFX
            if (vfxHurtNormal == null)           vfxHurtNormal = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "Hanxin_hurt_01.prefab");
            if (vfxHurtSkill == null)            vfxHurtSkill = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "Hanxin_hurt_02.prefab");
            if (vfxHurtUltimate == null)         vfxHurtUltimate = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "Hanxin_hurt_03.prefab");
#endif
        }

        private void EnsureDefaultAudioAssigned()
        {
#if UNITY_EDITOR
            const string sfxDir = "Assets/Champions/Nakroth/Audio/15010_HanXin/SFX/";
            const string voDir = "Assets/Champions/Nakroth/Audio/15010_HanXin/VO/";

            if (IsClipArrayEmpty(sfxAttack1))
                sfxAttack1 = LoadClips(sfxDir, "Attack1_01_927824708.wav", "Attack1_02_832739240.wav", "Attack1_03_933659914.wav");
            if (sfxAttack2 == null)
                sfxAttack2 = AssetDatabase.LoadAssetAtPath<AudioClip>(sfxDir + "Attack2_833952782.wav");
            if (IsClipArrayEmpty(sfxAttack3))
                sfxAttack3 = LoadClips(sfxDir, "Attack3_01_855088774.wav", "Attack3_02_379002613.wav", "Attack3_03_542625958.wav");
            if (IsClipArrayEmpty(sfxAttack1Hit))
                sfxAttack1Hit = LoadClips(sfxDir, "Attack1_Hit_01_339589618.wav", "Attack1_Hit_02_272012879.wav");
            if (sfxAttack2Hit == null)
                sfxAttack2Hit = AssetDatabase.LoadAssetAtPath<AudioClip>(sfxDir + "Attack2_Hit_935173149.wav");
            if (IsClipArrayEmpty(sfxAttack3Hit))
                sfxAttack3Hit = LoadClips(sfxDir, "Attack3_Hit_01_388807987.wav", "Attack3_Hit_02_81166885.wav", "Attack3_Hit_03_918113995.wav");

            if (sfxSkillA1 == null)
                sfxSkillA1 = AssetDatabase.LoadAssetAtPath<AudioClip>(sfxDir + "Skill_A_1_450387618.wav");
            if (sfxSkillA2 == null)
                sfxSkillA2 = AssetDatabase.LoadAssetAtPath<AudioClip>(sfxDir + "Skill_A_2_395206868.wav");
            if (IsClipArrayEmpty(sfxSkillAHit))
                sfxSkillAHit = LoadClips(sfxDir, "Skill_A_Hit_01_714310446.wav", "Skill_A_Hit_02_588290699.wav", "Skill_A_Hit_03_550545558.wav");

            if (sfxSkillBDash == null)
                sfxSkillBDash = AssetDatabase.LoadAssetAtPath<AudioClip>(sfxDir + "Skill_B_Dash_798885030.wav");
            if (sfxSkillB2Sweep == null)
                sfxSkillB2Sweep = AssetDatabase.LoadAssetAtPath<AudioClip>(sfxDir + "Skill_B_2_Sweep_33917141.wav");
            if (sfxSkillB2SweepAlt == null)
                sfxSkillB2SweepAlt = AssetDatabase.LoadAssetAtPath<AudioClip>(sfxDir + "Skill_B_2_Sweep_Alt_428160068.wav");
            if (sfxSkillBHit == null)
                sfxSkillBHit = AssetDatabase.LoadAssetAtPath<AudioClip>(sfxDir + "Skill_B_Hit_1045983862.wav");

            if (sfxSkillCCast == null)
                sfxSkillCCast = AssetDatabase.LoadAssetAtPath<AudioClip>(sfxDir + "Skill_C_Cast_598425766.wav");
            if (IsClipArrayEmpty(sfxSkillCHit))
                sfxSkillCHit = LoadClips(sfxDir, "Skill_C_Hit_01_1037208848.wav", "Skill_C_Hit_02_24968286.wav", "Skill_C_Hit_Finish_93105799.wav");

            if (sfxRecallBack == null)
                sfxRecallBack = AssetDatabase.LoadAssetAtPath<AudioClip>(sfxDir + "Recall_Back_231799714.wav");
            if (sfxDance01 == null)
                sfxDance01 = AssetDatabase.LoadAssetAtPath<AudioClip>(sfxDir + "Dance_01_855375393.wav");
            if (sfxDance02 == null)
                sfxDance02 = AssetDatabase.LoadAssetAtPath<AudioClip>(sfxDir + "Dance_02_1029977812.wav");
            if (sfxDance15009 == null)
                sfxDance15009 = AssetDatabase.LoadAssetAtPath<AudioClip>(sfxDir + "Dance_15009_302700414.wav");

            if (IsClipArrayEmpty(voAttackLight))
                voAttackLight = LoadClips(voDir, "VO_Attack_Light_01_114801145.wav", "VO_Attack_Light_02_359733305.wav", "VO_Attack_Light_03_783683130.wav");
            if (IsClipArrayEmpty(voAttackHeavy))
                voAttackHeavy = LoadClips(voDir, "VO_Attack_Heavy_01_402409404.wav", "VO_Attack_Heavy_02_957987515.wav", "VO_Attack_Heavy_03_440699153.wav");
            if (IsClipArrayEmpty(voSkillA))
                voSkillA = LoadClips(voDir, "VO_Skill_A_01_914303540.wav", "VO_Skill_A_02_55709451.wav");
            if (IsClipArrayEmpty(voSkillB))
                voSkillB = LoadClips(voDir, "VO_Skill_B_01_404556847.wav", "VO_Skill_B_02_970064842.wav");
            if (IsClipArrayEmpty(voSkillC))
                voSkillC = LoadClips(voDir, "VO_Skill_C_01_882623193.wav", "VO_Skill_C_02_622102901.wav");
            if (IsClipArrayEmpty(voMove))
                voMove = LoadClips(voDir,
                    "VO_Move_01_366192832.wav", "VO_Move_02_130548594.wav", "VO_Move_03_878810128.wav",
                    "VO_Move_04_338112141.wav", "VO_Move_05_386197414.wav", "VO_Move_06_969787868.wav",
                    "VO_Move_07_957422831.wav", "VO_Move_08_418557393.wav", "VO_Move_09_573161588.wav",
                    "VO_Move_10_400639417.wav", "VO_Move_11_793553326.wav", "VO_Move_12_760485413.wav",
                    "VO_Move_13_78266122.wav");
            if (IsClipArrayEmpty(voDead))
                voDead = LoadClips(voDir, "VO_Dead_01_810625675.wav", "VO_Dead_02_326918757.wav", "VO_Dead_03_607053722.wav");
            if (voRecallBack == null)
                voRecallBack = AssetDatabase.LoadAssetAtPath<AudioClip>(voDir + "VO_Recall_Back_560124548.wav");
            if (voSpecialTaunt == null)
                voSpecialTaunt = AssetDatabase.LoadAssetAtPath<AudioClip>(voDir + "VO_Special_Taunt_148624340.wav");
#endif
        }

#if UNITY_EDITOR
        private static bool IsClipArrayEmpty(AudioClip[] clips)
        {
            if (clips == null || clips.Length == 0) return true;
            for (int i = 0; i < clips.Length; i++)
                if (clips[i] != null) return false;
            return true;
        }

        private static AudioClip[] LoadClips(string dir, params string[] names)
        {
            var list = new List<AudioClip>(names.Length);
            for (int i = 0; i < names.Length; i++)
            {
                AudioClip c = AssetDatabase.LoadAssetAtPath<AudioClip>(dir + names[i]);
                if (c != null) list.Add(c);
            }
            return list.ToArray();
        }
#endif

        private void Start()
        {
            _isInCombat = false;
            _combatTimer = 0f;
            _locoPhase = LocomotionPhase.Idle;
            _currentRunAnimSpeed = combatRunAnimSpeed;
            if (animator != null)
                animator.SetFloat(HashRunSpeed, _currentRunAnimSpeed);

            RefreshWeaponFireState();

            if (isTargetDummy)
            {
                PlayBaseState(HashIdle, 0f, "Target Dummy (Idle)");
                _dummyBasePos = transform.position;
                _dummyHasBasePos = true;
            }
            else
            {
                PlayIdleForCurrentStance(0f);
            }
        }

        private void EnterCombat()
        {
            bool changed = !_isInCombat;
            bool wasExitingViaIdleRest = _locoPhase == LocomotionPhase.CombatExitIdleRest;
            _isInCombat = true;
            _combatTimer = combatTimeout;
            if (wasExitingViaIdleRest)
            {
                _locoPhase = LocomotionPhase.Idle;
                _locoPhaseElapsed = 0f;
                _locoPhaseDuration = 0f;
            }
            if (changed)
            {
                LaunchDepartingSprintBike();
                if (_locoPhase == LocomotionPhase.NormalSprintCome ||
                    _locoPhase == LocomotionPhase.NormalSprint ||
                    _locoPhase == LocomotionPhase.NormalSprintJump ||
                    _locoPhase == LocomotionPhase.NormalSprintEnd ||
                    _locoPhase == LocomotionPhase.Jumping)
                {
                    _locoPhase = LocomotionPhase.Idle;
                    _locoPhaseElapsed = 0f;
                    _locoPhaseDuration = 0f;
                }
            }
            if (changed || wasExitingViaIdleRest)
                RefreshWeaponFireState();
        }

        private void StartCombatExitViaIdleRest()
        {
            if (!_isInCombat || _locoPhase == LocomotionPhase.CombatExitIdleRest) return;
            _locoPhase = LocomotionPhase.CombatExitIdleRest;
            _locoPhaseElapsed = 0f;
            _locoPhaseDuration = Mathf.Max(0.5f, idleRestExitDuration);
            _combatTimer = 0f;
            _idleTimer = 0f;
            _wasCombatWalkingCtrl = false;
            PlayBaseState(HashIdleRest, locomotionFadeDuration, "Idlerest (Combat -> Normal)");
            if (Time.time - _lastTauntTime >= 22f)
            {
                _lastTauntTime = Time.time;
                PlayVo(voSpecialTaunt, priority: 1);
            }
        }

        private void ExitCombat()
        {
            if (!_isInCombat) return;
            _isInCombat = false;
            _combatTimer = 0f;
            _wasCombatWalkingCtrl = false;
            if (_locoPhase == LocomotionPhase.CombatMove ||
                _locoPhase == LocomotionPhase.CombatRunEnd ||
                _locoPhase == LocomotionPhase.CombatExitIdleRest ||
                _locoPhase == LocomotionPhase.Jumping)
            {
                _locoPhase = LocomotionPhase.Idle;
                _locoPhaseElapsed = 0f;
                _locoPhaseDuration = 0f;
            }
            RefreshWeaponFireState();
        }

        private void SetNormalLocoParam(int value)
        {
            if (animator != null)
                animator.SetInteger(HashNormalLoco, value);
        }

        private void SetCombatLocoParam(int value)
        {
            if (animator != null)
                animator.SetInteger(HashCombatLoco, value);
        }

        private bool IsAnimatorInNormalLocoGraph()
        {
            if (animator == null) return false;
            if (animator.IsInTransition(0))
            {
                int next = animator.GetNextAnimatorStateInfo(0).shortNameHash;
                if (next == HashIdleShow || next == HashWalkNormal || next == HashRunNormal)
                    return true;
            }
            int cur = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            return cur == HashIdleShow || cur == HashWalkNormal || cur == HashRunNormal;
        }

        private bool IsAnimatorInCombatLocoGraph()
        {
            if (animator == null) return false;
            if (animator.IsInTransition(0))
            {
                int next = animator.GetNextAnimatorStateInfo(0).shortNameHash;
                if (next == HashIdle || next == HashWalkCombat || next == HashRunCombat || next == HashSprintCombat)
                    return true;
            }
            int cur = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            return cur == HashIdle || cur == HashWalkCombat || cur == HashRunCombat || cur == HashSprintCombat;
        }

        private void PlayIdleForCurrentStance(float fadeDuration)
        {
            _locoPhase = LocomotionPhase.Idle;
            _locoPhaseElapsed = 0f;
            _locoPhaseDuration = 0f;
            _wasCombatWalkingCtrl = false;

            if (_isInCombat)
            {
                _currentBaseHash = HashIdle;
                _currentActionLabel = "Idle (Combat)";
                SetNormalLocoParam(-1);
                SetCombatLocoParam(0);
                // Let Animator's Walk/Run/Sprint-Combat -> Idle transitions handle smooth blends when already in Combat graph
                if (fadeDuration <= 0f || !IsAnimatorInCombatLocoGraph())
                    PlayBaseState(HashIdle, fadeDuration, "Idle (Combat)");
            }
            else
            {
                _currentBaseHash = HashIdleShow;
                _currentActionLabel = "Idleshow (Normal)";
                SetCombatLocoParam(-1);
                SetNormalLocoParam(0);
                // Let Animator's Run->Idleshow / Walk->Idleshow transitions handle smooth blends when already in Normal graph
                if (fadeDuration <= 0f || !IsAnimatorInNormalLocoGraph())
                    PlayBaseState(HashIdleShow, fadeDuration, "Idleshow (Normal)");
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (isTargetDummy && !_isMatchManaged)
            {
                UpdateTargetDummy(dt);
                return;
            }

            if (_botAttackCooldownGuard > 0f)
                _botAttackCooldownGuard = Mathf.Max(0f, _botAttackCooldownGuard - dt);

            UpdateTimers(dt);

            if (gameplayCamera == null)
                gameplayCamera = Camera.main;

            // ── Match-managed lifecycle gates (Remote P2P / Dead / SpawnLock / Stun / InputBlocked) ──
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
                    if (_entity.IsStunned)
                    {
                        if (animator != null)
                        {
                            animator.SetBool(HashParamStun, true);
                            if (animator.HasState(0, HashStun) && _currentBaseHash != HashStun)
                                PlayBaseState(HashStun, 0.08f, "Remote Stunned");
                        }
                    }
                    else if (animator != null && animator.GetBool(HashParamStun))
                    {
                        animator.SetBool(HashParamStun, false);
                    }
                    return;
                }

                if (!_entity.IsAlive)
                {
                    if (!_wasDeadState)
                        HandleEntityDied(_entity);
                    RestoreAnimatorSpeedIfNeeded();
                    _stamina?.Tick(dt, false);
                    ReportPlanarVelocity(Vector3.zero);
                    ApplyGravityOnly(dt);
                    return;
                }
                _wasDeadState = false;

                if (_entity.IsSpawnControlLocked || MatchManager.IsMatchLoading)
                {
                    RestoreAnimatorSpeedIfNeeded();
                    _stamina?.Tick(dt, false);
                    ReportPlanarVelocity(Vector3.zero);
                    ApplyGravityOnly(dt);
                    if (_spawnDropFalling && characterController != null && characterController.isGrounded && _verticalVelocity <= 0f)
                    {
                        _spawnDropFalling = false;
                        PlayIdleForCurrentStance(jumpLandFadeDuration);
                    }
                    return;
                }
            }

            UpdateWaterState();

            if (_isMatchManaged && _entity != null)
            {
                if (_entity.IsStunned)
                {
                    if (!_wasStunnedState)
                    {
                        _wasStunnedState = true;
                        CancelActiveActionsForInterrupt();
                        StopSprintVfx();
                        StopSwimCloneVfx();
                        if (animator != null)
                        {
                            animator.SetBool(HashParamStun, true);
                            if (animator.HasState(0, HashStun))
                                PlayBaseState(HashStun, 0.08f, "Stunned");
                        }
                    }
                    else if (animator != null)
                    {
                        animator.SetBool(HashParamStun, true);
                        if (animator.HasState(0, HashStun) && !IsAnimatorInOrEnteringState(HashStun))
                            PlayBaseState(HashStun, 0.08f, "Stunned");
                    }

                    if (_entity.TryConsumeKnockupLaunchVelocity(gravity, out float knockupVy))
                    {
                        _verticalVelocity = Mathf.Max(_verticalVelocity, knockupVy);
                    }

                    RestoreAnimatorSpeedIfNeeded();
                    _stamina?.Tick(dt, false);
                    ReportPlanarVelocity(Vector3.zero);
                    ApplyGravityOnly(dt);
                    return;
                }
                if (_wasStunnedState)
                {
                    _wasStunnedState = false;
                    if (animator != null)
                        animator.SetBool(HashParamStun, false);
                    if (IsSwimming)
                        PlayBaseState(HashDance5, locomotionFadeDuration, "Swimming (Dance05)");
                    else
                        PlayIdleForCurrentStance(returnToIdleFadeDuration);
                }

                if (_entity.IsLocalPlayer && MatchManager.IsInputBlocked)
                {
                    _skillAim?.CancelAim(markCancelledKeyWaitRelease: false);
                    RestoreAnimatorSpeedIfNeeded();
                    _stamina?.Tick(dt, false);
                    ReportPlanarVelocity(Vector3.zero);
                    if (!IsSwimming && !_isPerformingAction && !_isDashing && _locoPhase != LocomotionPhase.Idle)
                        PlayIdleForCurrentStance(returnToIdleFadeDuration);
                    if (IsSwimming)
                        HandleSwim(Vector3.zero, false, false, false, dt);
                    else
                        ApplyGravityOnly(dt);
                    return;
                }
            }

            bool isLocalHuman = !_isMatchManaged || (_entity != null && _entity.IsLocalPlayer);

            // Cycle VFX form: Tab only outside match (Tab opens Scoreboard in match); V works in match
            if ((!_isMatchManaged && ReadKeyPressedTab()) || (_isMatchManaged && isLocalHuman && ReadKeyPressedV()))
            {
                vfxFormMode = (NakrothVfxFormMode)(((int)vfxFormMode + 1) % 3);
                RefreshWeaponFireState();
            }

            // Optional manual Combat <-> Normal stance toggle (C key: exits Combat only when Idle, via Idlerest)
            if (isLocalHuman && !IsSwimming && ReadKeyPressedC() && !_isPerformingAction && !_isDashing && !_isRecalling &&
                (_skillAim == null || !_skillAim.IsAiming) &&
                _locoPhase != LocomotionPhase.Jumping && _locoPhase != LocomotionPhase.NormalSprintJump)
            {
                if (_isInCombat)
                {
                    if (_locoPhase == LocomotionPhase.Idle && ReadMoveInput().sqrMagnitude <= 0.01f)
                        StartCombatExitViaIdleRest();
                }
                else
                {
                    EnterCombat();
                }
            }

            Vector2 moveInput = Vector2.zero;
            Vector3 worldMoveOverride = Vector3.zero;
            bool useWorldMoveOverride = false;
            bool sprintHeld;
            bool walkHeld;
            bool jumpPressed;
            bool attackPressed = false;
            bool qPressed = false;
            bool ePressed = false;
            bool rPressed = false;
            bool rmbDashPressed = false;

            if (isLocalHuman)
            {
                moveInput = ReadMoveInput();
                sprintHeld = ReadSprintHeld();
                walkHeld = ReadWalkHeld();
                jumpPressed = ReadJumpPressed();
                attackPressed = ReadAttackPressed();
                qPressed = ReadKeyPressedQ();
                ePressed = ReadKeyPressedE();
                rPressed = ReadKeyPressedR();
                rmbDashPressed = _isMatchManaged && ReadRightClickDashPressed();
            }
            else
            {
                useWorldMoveOverride = true;
                worldMoveOverride = _hasBotCommand ? _botCommand.WorldMoveDirection : Vector3.zero;
                worldMoveOverride.y = 0f;
                if (worldMoveOverride.sqrMagnitude > 1f) worldMoveOverride.Normalize();
                sprintHeld = _hasBotCommand && _botCommand.Sprint;
                walkHeld = _hasBotCommand && _botCommand.Walk;
                jumpPressed = _hasBotCommand && _botCommand.JumpPressed;
            }

            bool hasMove = useWorldMoveOverride ? (worldMoveOverride.sqrMagnitude > 0.0025f) : (moveInput.sqrMagnitude > 0.01f);
            Vector3 desiredWorldMoveDir = hasMove
                ? (useWorldMoveOverride ? worldMoveOverride : ComputeWorldMoveDirection(moveInput))
                : Vector3.zero;

            // ── Deep Water Swim Mode (blocks all attacks, skills, jump, dash; loops Dance05 = key 3 animation) ──
            if (IsSwimming)
            {
                _skillAim?.CancelAim(markCancelledKeyWaitRelease: false);
                HandleSwim(desiredWorldMoveDir, hasMove, sprintHeld, walkHeld, dt);
                return;
            }

            // ── Hold-to-Aim Skill System (Q Ground Circle / E Direction Arrow, RMB cancels, AimAssist + free mouse) ──
            if (isLocalHuman && _skillAim != null)
            {
                if (_skillAim.IsAiming)
                {
                    KeyCode aimedKey = _skillAim.ActiveKey;
                    SkillAimPollResult aimResult = _skillAim.UpdateAim(dt, out Vector3 aimWorldPos, out Vector3 aimDir);
                    if (aimResult == SkillAimPollResult.ReleasedCast)
                    {
                        if (!_isDashing && _actionLockTimer <= 0f)
                        {
                            if (aimedKey == KeyCode.Q && (_spell1Stage2Timer > 0f || _spell1CdTimer <= 0f))
                            {
                                _stamina?.Tick(dt, false);
                                TriggerSpell1AtPoint(aimWorldPos, aimDir);
                                ReportPlanarVelocity(Vector3.zero);
                                ApplyGravityOnly(dt);
                                return;
                            }
                            if (aimedKey == KeyCode.E && _spell2CdTimer <= 0f)
                            {
                                _stamina?.Tick(dt, false);
                                TriggerSpell2InDirection(aimDir);
                                ReportPlanarVelocity(Vector3.zero);
                                ApplyGravityOnly(dt);
                                return;
                            }
                        }
                    }
                }
                else
                {
                    _skillAim.TickCancelledKeyRelease();
                }
            }

            bool skillAimBusy = _skillAim != null && (_skillAim.IsAiming || _skillAim.WasCancelledThisFrame);

            // ── Shared PlayerStamina (Shift drain, 3s exhausted Walk, 100% recovery lock, RMB 1.5s Dash) ──
            if (_stamina != null)
            {
                if (rmbDashPressed && !skillAimBusy && !_isDashing && _actionLockTimer <= 0f && !_isRecalling)
                {
                    Vector3 dashDir = hasMove ? desiredWorldMoveDir : ResolveCameraOrFacingForward();
                    if (_stamina.TryStartDash(dashDir, out Vector3 resolvedDash))
                    {
                        CancelRecall();
                        StopDanceVfx();
                        _isPerformingAction = false;
                        _actionAnimTimer = 0f;
                        transform.rotation = Quaternion.LookRotation(resolvedDash, Vector3.up);

                        if (_isInCombat)
                        {
                            StopSprintVfx();
                            EnterCombatMove(sprintHeld: true, isWalk: false, fadeDuration: 0.08f);
                            _currentActionLabel = "Dash (RMB - Combat)";
                        }
                        else
                        {
                            // Stay in Normal stance (NEVER auto-enter Combat on Shift+RMB!)
                            bool onMoto = _locoPhase == LocomotionPhase.NormalSprint || _locoPhase == LocomotionPhase.NormalSprintCome;
                            if (onMoto)
                            {
                                _locoPhase = LocomotionPhase.NormalSprint;
                                _locoPhaseElapsed = 0f;
                                _locoPhaseDuration = 0f;
                                PlayBaseState(HashSprint, 0.08f, "Dash (RMB - Moto)");
                                UpdateSprintVfx(true);
                            }
                            else
                            {
                                StopSprintVfx();
                                EnterNormalRun();
                                _currentActionLabel = "Dash (RMB - Normal)";
                            }
                        }

                        if (animator != null)
                            animator.speed = _stamina.DashAnimSpeedMultiplier;
                        _staminaDashAnimActive = true;
                    }
                }

                if (_stamina.IsDashing)
                {
                    _stamina.Tick(dt, false);
                    Vector3 dashDir = _stamina.DashDirection;
                    if (dashDir.sqrMagnitude > 0.001f)
                        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dashDir, Vector3.up), turnSpeed * 1.5f * dt);
                    float dashSpd = sprintSpeed * _stamina.DashSpeedMultiplier;
                    MoveHorizontalAndGravity(dashDir * dashSpd, dt);
                    if (!_isInCombat && _locoPhase == LocomotionPhase.NormalSprint)
                        UpdateSprintVfx(true);
                    ReportPlanarVelocity(dashDir * dashSpd);
                    _currentNetworkGait = 3;
                    return;
                }

                RestoreAnimatorSpeedIfNeeded();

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

            // Skills & Attacks when not locked (automatically enter Combat stance)
            if (!_isDashing && _actionLockTimer <= 0f && !skillAimBusy)
            {
                if (rPressed && _spell3CdTimer <= 0f)
                {
                    _stamina?.Tick(dt, false);
                    TriggerSpell3();
                    ReportPlanarVelocity(Vector3.zero);
                    ApplyGravityOnly(dt);
                    return;
                }
                if (qPressed && (_spell1Stage2Timer > 0f || _spell1CdTimer <= 0f))
                {
                    if (isLocalHuman && _skillAim != null)
                    {
                        if (!_skillAim.IsKeyAwaitingReleaseAfterCancel(KeyCode.Q))
                        {
                            bool isStage2 = _spell1Stage2Timer > 0f;
                            _skillAim.BeginGroundCircleAim(
                                KeyCode.Q,
                                maxRange: isStage2 ? spell1Stage2DashDistance : spell1DashDistance,
                                impactRadius: isStage2 ? spell1Stage2ImpactRadius : spell1Stage1ImpactRadius,
                                cam: gameplayCamera,
                                aimAssist: _aimAssist);
                        }
                    }
                    else
                    {
                        _stamina?.Tick(dt, false);
                        TriggerSpell1();
                        ReportPlanarVelocity(Vector3.zero);
                        ApplyGravityOnly(dt);
                        return;
                    }
                }
                if (ePressed && _spell2CdTimer <= 0f && (_skillAim == null || !_skillAim.IsAiming))
                {
                    if (isLocalHuman && _skillAim != null)
                    {
                        if (!_skillAim.IsKeyAwaitingReleaseAfterCancel(KeyCode.E))
                        {
                            _skillAim.BeginDirectionArrowAim(
                                KeyCode.E,
                                arrowLength: spell2BackDashDistance,
                                arrowWidth: spell2AimArrowWidth,
                                cam: gameplayCamera,
                                aimAssist: _aimAssist);
                        }
                    }
                    else
                    {
                        _stamina?.Tick(dt, false);
                        TriggerSpell2();
                        ReportPlanarVelocity(Vector3.zero);
                        ApplyGravityOnly(dt);
                        return;
                    }
                }
                if (attackPressed && (_skillAim == null || !_skillAim.IsAiming))
                {
                    _stamina?.Tick(dt, false);
                    TriggerAttack();
                    ReportPlanarVelocity(Vector3.zero);
                    ApplyGravityOnly(dt);
                    return;
                }
            }

            if (_isDashing)
            {
                _stamina?.Tick(dt, false);
                ApplyGravityOnly(dt);
                return;
            }

            // Space Jump (requires grounded; high jump arc matching Hsin!)
            bool canJumpNow = characterController == null || characterController.isGrounded;
            if (jumpPressed && canJumpNow && _actionLockTimer <= 0f && !skillAimBusy &&
                _locoPhase != LocomotionPhase.Jumping && _locoPhase != LocomotionPhase.NormalSprintJump && !_isRecalling)
            {
                _stamina?.Tick(dt, false);
                if (!_isInCombat && sprintHeld)
                {
                    StartNormalSprintJumpWorld(desiredWorldMoveDir, hasMove);
                    UpdateNormalSprintJump(desiredWorldMoveDir, hasMove, sprintHeld, walkHeld && !sprintHeld, dt);
                    return;
                }
                StartJumpWorld(desiredWorldMoveDir, hasMove, sprintHeld, walkHeld);
                UpdateJumpLocomotion(desiredWorldMoveDir, hasMove, sprintHeld, walkHeld && !sprintHeld, dt);
                return;
            }

            // MOBA orb-walking: WASD cancels attack/skill/dance recovery tail once lock expires
            if (_actionLockTimer <= 0f && hasMove && _isPerformingAction)
            {
                _isPerformingAction = false;
                _actionAnimTimer = 0f;
                StopDanceVfx();
            }

            if (_isPerformingAction || _isRecalling)
            {
                _stamina?.Tick(dt, false);
                StopSprintVfx();
                ReportPlanarVelocity(Vector3.zero);
                ApplyGravityOnly(dt);
                return;
            }

            bool activelySprinting = hasMove && sprintHeld && _locoPhase != LocomotionPhase.NormalSprintEnd && _locoPhase != LocomotionPhase.Jumping;
            _stamina?.Tick(dt, activelySprinting);

            // Re-check exhaustion right after Tick so walk penalty kicks in immediately on the exact frame stamina hits 0
            if (_stamina != null && _stamina.IsExhausted)
            {
                sprintHeld = false;
                walkHeld = true;
            }

            // Bot facing override when standing still aiming at a target
            if (!isLocalHuman && !hasMove && _hasBotCommand && _botCommand.HasFacingOverride && _botCommand.FacingDirection.sqrMagnitude > 0.001f)
            {
                Vector3 faceDir = _botCommand.FacingDirection;
                faceDir.y = 0f;
                if (faceDir.sqrMagnitude > 0.001f)
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(faceDir.normalized, Vector3.up), turnSpeed * dt);
            }

            UpdateLocomotionAndIdleWorld(desiredWorldMoveDir, hasMove, sprintHeld, walkHeld, dt);
        }

        private void ResetLocomotionPhase()
        {
            bool wasExitingCombat = _locoPhase == LocomotionPhase.CombatExitIdleRest;
            StopSprintVfx();
            _locoPhase = LocomotionPhase.Idle;
            _locoPhaseElapsed = 0f;
            _locoPhaseDuration = 0f;
            _wasCombatWalkingCtrl = false;
            if (wasExitingCombat)
            {
                _combatTimer = combatTimeout;
                RefreshWeaponFireState();
            }
        }

        private bool TryGetStateProgress(int expectedHash, out float normTime, out float effectiveSpeed)
        {
            normTime = 0f;
            effectiveSpeed = 1f;
            if (animator == null) return false;
            if (animator.IsInTransition(0))
            {
                AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(0);
                if (next.shortNameHash == expectedHash)
                {
                    normTime = next.normalizedTime;
                    effectiveSpeed = Mathf.Max(0.05f, Mathf.Abs(next.speed * next.speedMultiplier));
                    return true;
                }
            }
            AnimatorStateInfo cur = animator.GetCurrentAnimatorStateInfo(0);
            if (cur.shortNameHash == expectedHash)
            {
                normTime = cur.normalizedTime;
                effectiveSpeed = Mathf.Max(0.05f, Mathf.Abs(cur.speed * cur.speedMultiplier));
                return true;
            }
            return false;
        }

        private float GetLivePhaseNormalizedTime(int expectedHash, float fallbackDuration)
        {
            if (TryGetStateProgress(expectedHash, out float norm, out float spd))
            {
                // Ignore stale tail from a previous identical state while still blending out on frame 0
                if (_locoPhaseElapsed >= 0.12f || norm < 0.50f)
                {
                    _activeStateSpeed = spd;
                    return Mathf.Clamp01(norm);
                }
            }
            float denom = Mathf.Max(0.05f, fallbackDuration);
            return Mathf.Clamp01((_locoPhaseElapsed * _activeStateSpeed) / denom);
        }

        private void UpdateTimers(float dt)
        {
            float actionSpeed = 1f;
            float actionNorm = 0f;
            bool hasActionProgress = _isPerformingAction && _activeActionHash != 0 &&
                                     TryGetStateProgress(_activeActionHash, out actionNorm, out actionSpeed) &&
                                     (_actionElapsed >= 0.12f || actionNorm < 0.50f);

            if (_isPerformingAction)
                _actionElapsed += dt;

            if (_actionLockTimer > 0f)
                _actionLockTimer = Mathf.Max(0f, _actionLockTimer - dt * (hasActionProgress ? actionSpeed : 1f));

            if (_isPerformingAction && _actionAnimTimer > 0f)
            {
                _actionAnimTimer -= dt * (hasActionProgress ? actionSpeed : 1f);
                bool finishedByAnim = hasActionProgress && _actionElapsed >= 0.12f && _actionLockTimer <= 0f && actionNorm >= 0.94f;
                if (_actionAnimTimer <= 0f || finishedByAnim)
                {
                    _isPerformingAction = false;
                    _actionAnimTimer = 0f;
                    StopDanceVfx();
                    if (!_isRecalling)
                        PlayIdleForCurrentStance(returnToIdleFadeDuration);
                }
            }

            // Smooth Layer 2 weight fade for Recall (eliminates hard pop when starting or canceling Recall!)
            if (animator != null && animator.layerCount > 2)
            {
                float blendDur = Mathf.Max(0.05f, recallLayerFadeDuration);
                if (!Mathf.Approximately(_recallLayerWeight, _targetRecallLayerWeight))
                {
                    _recallLayerWeight = Mathf.MoveTowards(_recallLayerWeight, _targetRecallLayerWeight, dt / blendDur);
                    animator.SetLayerWeight(2, _recallLayerWeight);
                    if (_recallLayerWeight <= 0.0001f && _targetRecallLayerWeight <= 0f)
                    {
                        _recallLayerWeight = 0f;
                        animator.SetLayerWeight(2, 0f);
                        animator.Play(HashLayer2Empty, 2, 0f);
                    }
                }
            }

            if (_spell1CdTimer > 0f) _spell1CdTimer = Mathf.Max(0f, _spell1CdTimer - dt);
            if (_spell1Stage2Timer > 0f)
            {
                _spell1Stage2Timer -= dt;
                if (_spell1Stage2Timer <= 0f)
                {
                    _spell1Stage2Timer = 0f;
                    _spell1CdTimer = spell1Cooldown;
                }
            }

            if (_spell2CdTimer > 0f) _spell2CdTimer = Mathf.Max(0f, _spell2CdTimer - dt);
            if (_spell2EmpowerTimer > 0f)
            {
                _spell2EmpowerTimer -= dt;
                if (_spell2EmpowerTimer <= 0f)
                {
                    _spell2EmpowerTimer = 0f;
                    RefreshWeaponFireState();
                }
            }

            if (_spell3CdTimer > 0f) _spell3CdTimer = Mathf.Max(0f, _spell3CdTimer - dt);

            if (_spell3CameraZoomActive)
            {
                _spell3CameraZoomTimer -= dt;
                if (_spell3CameraZoomTimer <= 0f)
                {
                    ClearSpell3CameraZoom();
                }
            }
        }

        private bool IsAnimatorInOrEnteringState(int stateHash)
        {
            if (animator == null) return false;
            if (animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).shortNameHash == stateHash)
                return true;
            return animator.GetCurrentAnimatorStateInfo(0).shortNameHash == stateHash;
        }

        private Vector3 ComputeWorldMoveDirection(Vector2 moveInput)
        {
            Vector3 forward = Vector3.forward;
            Vector3 right = Vector3.right;
            if (gameplayCamera != null)
            {
                forward = gameplayCamera.transform.forward;
                forward.y = 0f;
                if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
                forward.Normalize();

                right = gameplayCamera.transform.right;
                right.y = 0f;
                if (right.sqrMagnitude < 0.0001f) right = Vector3.right;
                right.Normalize();
            }

            Vector3 moveDir = forward * moveInput.y + right * moveInput.x;
            if (moveDir.sqrMagnitude > 1f)
                moveDir.Normalize();
            return moveDir;
        }

        private void ReportPlanarVelocity(Vector3 vel)
        {
            vel.y = 0f;
            _lastPlanarVelocity = vel;
            if (_entity != null)
                _entity.SetPlanarVelocity(vel);
        }

        private void RestoreAnimatorSpeedIfNeeded()
        {
            if (_staminaDashAnimActive || _swimAnimSpeedModified)
            {
                _staminaDashAnimActive = false;
                _swimAnimSpeedModified = false;
                if (animator != null)
                    animator.speed = 1f;
            }
        }

        private Vector3 ResolveCameraOrFacingForward()
        {
            if (gameplayCamera != null)
            {
                Vector3 fwd = gameplayCamera.transform.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude > 0.0001f)
                    return fwd.normalized;
            }
            Vector3 selfFwd = transform.forward;
            selfFwd.y = 0f;
            return selfFwd.sqrMagnitude > 0.0001f ? selfFwd.normalized : Vector3.forward;
        }

        private void ApplyMovementStep(Vector3 moveDir, float speed, float dt)
        {
            if (moveDir.sqrMagnitude > 0.001f)
            {
                Quaternion targetRot = Quaternion.LookRotation(moveDir, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, turnSpeed * dt);
                float effectiveSpeed = speed * GetWadingSpeedFactor();
                Vector3 vel = moveDir * effectiveSpeed;
                MoveHorizontalAndGravity(vel, dt);
                ReportPlanarVelocity(vel);
            }
            else
            {
                ReportPlanarVelocity(Vector3.zero);
                ApplyGravityOnly(dt);
            }
        }

        private void UpdateLocomotionAndIdleWorld(Vector3 moveDir, bool hasMove, bool sprintHeld, bool walkHeld, float dt)
        {
            bool isWalk = walkHeld && !sprintHeld;
            _currentNetworkGait = !hasMove ? (byte)0 : (isWalk ? (byte)1 : (sprintHeld ? (byte)3 : (byte)2));

            if (_locoPhase == LocomotionPhase.NormalSprintJump)
            {
                UpdateNormalSprintJump(moveDir, hasMove, sprintHeld, isWalk, dt);
                return;
            }

            if (_locoPhase == LocomotionPhase.Jumping)
            {
                UpdateJumpLocomotion(moveDir, hasMove, sprintHeld, isWalk, dt);
                return;
            }

            if (_isInCombat)
            {
                UpdateCombatLocomotion(moveDir, hasMove, sprintHeld, isWalk, dt);
            }
            else
            {
                UpdateNormalLocomotion(moveDir, hasMove, sprintHeld, isWalk, dt);
            }
        }

        private void StartNormalSprintJumpWorld(Vector3 worldMoveDir, bool hasMove)
        {
            _isPerformingAction = false;
            _actionAnimTimer = 0f;
            StopDanceVfx();

            _jumpIsRunning = true;
            _jumpMoveDir = hasMove ? worldMoveDir : transform.forward;
            if (_jumpMoveDir.sqrMagnitude < 0.001f)
                _jumpMoveDir = transform.forward;
            _jumpMoveDir.Normalize();
            _jumpMoveSpeed = sprintSpeed * runJumpAirSpeedMultiplier;
            transform.rotation = Quaternion.LookRotation(_jumpMoveDir, Vector3.up);

            _locoPhase = LocomotionPhase.NormalSprintJump;
            _locoPhaseElapsed = 0f;
            _locoPhaseDuration = Mathf.Max(0.4f, sprintJumpDuration);
            _activeStateSpeed = 1f;
            _idleTimer = 0f;
            _wasCombatWalkingCtrl = false;
            // Sprint_Jump.anim already animates Bip001 vertically along the exact 1.32m wheelie arc (SprintJumpCenterY),
            // so keep root vertical velocity neutral to stay 100% glued to the motorcycle with zero separation.
            _verticalVelocity = 0f;

            if (_activeSprintVfx != null)
            {
                _sprintJumpBikeEntryPos = _activeSprintVfx.transform.localPosition;
                _sprintJumpBikeEntryRot = _activeSprintVfx.transform.localRotation;
                _hasSprintJumpBikeEntry = true;
            }
            else
            {
                _sprintJumpBikeEntryPos = Vector3.zero;
                _sprintJumpBikeEntryRot = Quaternion.identity;
                _hasSprintJumpBikeEntry = false;
            }

            EnsureSprintBikeSpawned(SprintSeatStartNormTime);
            PlayBaseState(HashSprintJump, jumpFadeDuration, "Sprint_Jump (Moto Jump)");
            UpdateSprintJumpBikeVfx(0f);
        }

        private void UpdateNormalSprintJump(Vector3 moveDir, bool hasMove, bool sprintHeld, bool isWalk, float dt)
        {
            _locoPhaseElapsed += dt;
            // Drive bike pitch/height & exit directly from live Animator normalizedTime so ANY state m_Speed (1.0x, 1.25x, 1.5x...) stays 100% synced!
            float u = GetLivePhaseNormalizedTime(HashSprintJump, _locoPhaseDuration);

            if (hasMove && moveDir.sqrMagnitude > 0.001f)
            {
                _jumpMoveDir = Vector3.Slerp(_jumpMoveDir, moveDir, Mathf.Clamp01(turnSpeed * jumpAirTurnFactor * dt));
                _jumpMoveDir.y = 0f;
                if (_jumpMoveDir.sqrMagnitude > 0.0001f)
                    _jumpMoveDir.Normalize();
            }
            else if (u > 0.72f)
            {
                _jumpMoveSpeed = Mathf.MoveTowards(_jumpMoveSpeed, 0f, sprintSpeed * 2.4f * dt);
            }

            if (_jumpMoveDir.sqrMagnitude > 0.001f)
            {
                Quaternion targetRot = Quaternion.LookRotation(_jumpMoveDir, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, turnSpeed * jumpAirTurnFactor * dt);
            }
            MoveHorizontalAndGravity(_jumpMoveDir * _jumpMoveSpeed, dt);
            ReportPlanarVelocity(_jumpMoveDir * _jumpMoveSpeed);
            UpdateSprintJumpBikeVfx(u);

            // Start exit crossfade right before final frame (u >= 0.93) — keeps bike & rider 100% locked through landing!
            if (u < 0.93f)
                return;

            // Landed cleanly from moto jump!
            if (hasMove && sprintHeld)
            {
                _locoPhase = LocomotionPhase.NormalSprint;
                _locoPhaseElapsed = 0f;
                _locoPhaseDuration = 0f;
                PlayBaseStateAtFixedTime(HashSprint, sprintFadeDuration, SprintSeatStartNormTime * SprintLoopLengthSec, "Sprint (Normal)");
                UpdateSprintVfx(true, forcePhaseNorm: SprintSeatStartNormTime);
            }
            else
            {
                StartNormalSprintEnd();
            }
        }

        private void UpdateSprintJumpBikeVfx(float u)
        {
            EnsureSprintBikeSpawned(SprintSeatStartNormTime);
            if (_activeSprintVfx == null) return;

            // Keep bike's internal animation frozen cleanly on the centered seat phase so jump pitch stays 100% locked to rider!
            if (_activeSprintVfxAnimator != null && _activeSprintVfxAnimator.runtimeAnimatorController != null)
            {
                _activeSprintVfxAnimator.speed = 0f;
                _activeSprintVfxAnimator.Play(HashSprintBikeState, 0, SprintSeatStartNormTime);
                _activeSprintVfxAnimator.Update(0f);
            }

            EvaluateSprintJumpBikePose(u, out float centerY, out float pitchDeg);
            // Negative X rotation pitches +Z forward UP (+pitchDeg on takeoff) and DOWN (-pitchDeg on descent & front-first landing)!
            // Track Sprint_Jump.anim's exact Bip001 vertical arc (centerY) so rider and motorcycle never separate.
            Quaternion targetRot = Quaternion.Euler(-pitchDeg, 0f, 0f);
            Vector3 targetPos = new Vector3(0f, centerY, 0f);

            // Smooth entry blend over first 0.10s if bike was mid-swoop (e.g., jumping right out of Sprint_Come)
            if (_hasSprintJumpBikeEntry && _locoPhaseElapsed < 0.10f)
            {
                float entryT = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_locoPhaseElapsed / 0.10f));
                targetPos = Vector3.Lerp(_sprintJumpBikeEntryPos, targetPos, entryT);
                targetRot = Quaternion.Slerp(_sprintJumpBikeEntryRot, targetRot, entryT);
            }

            Transform t = _activeSprintVfx.transform;
            t.localPosition = targetPos;
            t.localRotation = targetRot;
            t.localScale = Vector3.one;
        }

        // Exact 1:1 mirror of Blender's update_sprint_jump_arc Hermite curves (nose-UP +38 deg launch -> apex -> nose-DOWN -28 deg dive & front-first touchdown!)
        private static readonly float[] SprintJumpCenterYU = { 0.00f, 0.12f, 0.26f, 0.46f, 0.56f, 0.68f, 0.78f, 0.88f, 1.00f };
        private static readonly float[] SprintJumpCenterY  = { 0.000f, 0.300f, 0.920f, 1.320f, 1.210f, 0.820f, 0.360f, 0.010f, 0.000f };
        private static readonly float[] SprintJumpPitchU   = { 0.00f, 0.12f, 0.26f, 0.46f, 0.56f, 0.68f, 0.78f, 0.88f, 0.95f, 1.00f };
        private static readonly float[] SprintJumpPitchDeg = { 0.0f, 17.0f, 38.0f, 10.0f, -8.0f, -28.0f, -22.0f, 2.0f, -0.4f, 0.0f };

        private static void EvaluateSprintJumpBikePose(float u, out float centerY, out float pitchDeg)
        {
            u = Mathf.Clamp01(u);
            centerY = EvaluatePiecewiseHermite(SprintJumpCenterYU, SprintJumpCenterY, u);
            pitchDeg = EvaluatePiecewiseHermite(SprintJumpPitchU, SprintJumpPitchDeg, u);
        }

        private static float EvaluatePiecewiseHermite(float[] xs, float[] ys, float x)
        {
            int n = xs.Length;
            for (int i = 0; i < n - 1; i++)
            {
                if (x <= xs[i + 1] || i == n - 2)
                {
                    float du = xs[i + 1] - xs[i];
                    float t = du > 1e-6f ? Mathf.Clamp01((x - xs[i]) / du) : 0f;
                    float m0 = 0f;
                    if (i > 0 && (ys[i] - ys[i - 1]) * (ys[i + 1] - ys[i]) > 0f)
                        m0 = (ys[i + 1] - ys[i - 1]) / (xs[i + 1] - xs[i - 1]);
                    float m1 = 0f;
                    if (i + 1 < n - 1 && (ys[i + 1] - ys[i]) * (ys[i + 2] - ys[i + 1]) > 0f)
                        m1 = (ys[i + 2] - ys[i]) / (xs[i + 2] - xs[i]);

                    float t2 = t * t;
                    float t3 = t2 * t;
                    return (2f * t3 - 3f * t2 + 1f) * ys[i]
                         + (t3 - 2f * t2 + t) * (m0 * du)
                         + (-2f * t3 + 3f * t2) * ys[i + 1]
                         + (t3 - t2) * (m1 * du);
                }
            }
            return 0f;
        }

        private void StartJumpWorld(Vector3 worldMoveDir, bool hasMove, bool sprintHeld, bool walkHeld)
        {
            bool wasExitingCombat = _locoPhase == LocomotionPhase.CombatExitIdleRest;
            bool wasOnMoto = _locoPhase == LocomotionPhase.NormalSprintCome || _locoPhase == LocomotionPhase.NormalSprint;

            _isPerformingAction = false;
            _actionAnimTimer = 0f;
            StopDanceVfx();

            if (wasOnMoto)
                LaunchDepartingSprintBike();
            else
                StopSprintVfx();

            bool isWalk = walkHeld && !sprintHeld;
            bool isRunningJump = hasMove && !isWalk;

            _jumpIsRunning = isRunningJump;
            _jumpMoveDir = hasMove ? worldMoveDir : transform.forward;
            if (_jumpMoveDir.sqrMagnitude < 0.001f)
                _jumpMoveDir = transform.forward;
            _jumpMoveDir.Normalize();

            if (isRunningJump)
            {
                float baseSpd = sprintHeld ? sprintSpeed : moveSpeed;
                _jumpMoveSpeed = baseSpd * runJumpAirSpeedMultiplier;
                transform.rotation = Quaternion.LookRotation(_jumpMoveDir, Vector3.up);
            }
            else
            {
                _jumpMoveSpeed = 0f;
            }

            _locoPhase = LocomotionPhase.Jumping;
            _locoPhaseElapsed = 0f;
            _locoPhaseDuration = Mathf.Max(0.4f, jumpDuration);
            _activeStateSpeed = 1f;
            _idleTimer = 0f;
            _wasCombatWalkingCtrl = false;
            _verticalVelocity = Mathf.Sqrt(Mathf.Max(0.25f, jumpHeight) * -2f * gravity);

            if (_isInCombat)
            {
                _combatTimer = combatTimeout;
                if (wasExitingCombat)
                    RefreshWeaponFireState();

                if (isRunningJump)
                {
                    _activeJumpStateHash = HashRunJumpCombat;
                    PlayBaseState(HashRunJumpCombat, jumpFadeDuration, "Run-Jump-Combat");
                }
                else
                {
                    _activeJumpStateHash = HashJumpCombat;
                    PlayBaseState(HashJumpCombat, jumpFadeDuration, "Jump-Combat");
                }
            }
            else
            {
                if (isRunningJump)
                {
                    _activeJumpStateHash = HashRunJumpNormal;
                    PlayBaseState(HashRunJumpNormal, jumpFadeDuration, "Run-Jump (Normal)");
                }
                else
                {
                    _activeJumpStateHash = HashJumpNormal;
                    PlayBaseState(HashJumpNormal, jumpFadeDuration, "Jump (Normal)");
                }
            }
        }

        private void UpdateJumpLocomotion(Vector3 moveDir, bool hasMove, bool sprintHeld, bool isWalk, float dt)
        {
            if (_isInCombat)
                _combatTimer = combatTimeout;

            _locoPhaseElapsed += dt;
            // Read live normalized progress from the Animator state so m_Speed = 1.25 (or ANY speed) never freezes or desyncs!
            float u = GetLivePhaseNormalizedTime(_activeJumpStateHash, _locoPhaseDuration);

            if (_jumpIsRunning)
            {
                if (hasMove && moveDir.sqrMagnitude > 0.001f)
                {
                    _jumpMoveDir = Vector3.Slerp(_jumpMoveDir, moveDir, Mathf.Clamp01(turnSpeed * jumpAirTurnFactor * dt));
                    _jumpMoveDir.y = 0f;
                    if (_jumpMoveDir.sqrMagnitude > 0.0001f)
                        _jumpMoveDir.Normalize();
                }
                else if (u > 0.62f)
                {
                    _jumpMoveSpeed = Mathf.MoveTowards(_jumpMoveSpeed, 0f, moveSpeed * 2.8f * dt);
                }

                if (_jumpMoveDir.sqrMagnitude > 0.001f)
                {
                    Quaternion targetRot = Quaternion.LookRotation(_jumpMoveDir, Vector3.up);
                    transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, turnSpeed * jumpAirTurnFactor * dt);
                }
                MoveHorizontalAndGravity(_jumpMoveDir * _jumpMoveSpeed, dt);
                ReportPlanarVelocity(_jumpMoveDir * _jumpMoveSpeed);
            }
            else
            {
                // Standing Jump / Jump-Combat: allow gentle air drift if WASD held mid-air (like Hsin!)
                if (hasMove && _locoPhaseElapsed >= 0.05f)
                {
                    Quaternion targetRot = Quaternion.LookRotation(moveDir, Vector3.up);
                    transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, turnSpeed * jumpAirTurnFactor * dt);
                    Vector3 driftVel = moveDir * (moveSpeed * standingJumpAirMoveFactor);
                    MoveHorizontalAndGravity(driftVel, dt);
                    ReportPlanarVelocity(driftVel);
                }
                else
                {
                    ReportPlanarVelocity(Vector3.zero);
                    ApplyGravityOnly(dt);
                }
            }

            bool landed = characterController == null || (characterController.isGrounded && _verticalVelocity <= 0f);
            if (!landed || _locoPhaseElapsed < 0.14f)
                return;

            float moveCancelNorm = _jumpIsRunning
                ? Mathf.Clamp01(runJumpMoveCancelTime / Mathf.Max(0.1f, _locoPhaseDuration))
                : Mathf.Clamp01(standingJumpMoveCancelTime / Mathf.Max(0.1f, _locoPhaseDuration));
            // Once grounded after the physical jump arc, allow immediate smooth move-cancel or finish landing blend
            bool finishNow = landed && (_locoPhaseElapsed >= 0.45f || u >= 0.85f || (hasMove && u >= Mathf.Min(0.45f, moveCancelNorm)));
            if (!finishNow) return;

            _locoPhase = LocomotionPhase.Idle;
            _locoPhaseElapsed = 0f;
            _locoPhaseDuration = 0f;

            if (!hasMove)
            {
                PlayIdleForCurrentStance(jumpLandFadeDuration);
            }
            else if (_isInCombat)
            {
                EnterCombatMove(sprintHeld, isWalk, jumpLandFadeDuration);
            }
            else
            {
                if (sprintHeld)
                    StartNormalSprintCome();
                else if (isWalk)
                    EnterNormalWalk();
                else
                    EnterNormalRun();
            }
        }

        private void UpdateNormalLocomotion(Vector3 moveDir, bool hasMove, bool sprintHeld, bool isWalk, float dt)
        {
            // 1. Handle active Sprint_End transition (plays when stopping OR releasing Shift!)
            if (_locoPhase == LocomotionPhase.NormalSprintEnd)
            {
                StopSprintVfx();
                _locoPhaseElapsed += dt;
                float uEnd = GetLivePhaseNormalizedTime(HashSprintEnd, _locoPhaseDuration);

                // Allow re-entering Sprint_Come if player holds Shift+WASD again after brief dismount window
                if (hasMove && sprintHeld && uEnd >= 0.32f)
                {
                    StartNormalSprintCome();
                    ApplyMovementStep(moveDir, moveSpeed, dt);
                    return;
                }

                // Keep steering/moving smoothly while Sprint_End finishes if WASD is still held
                if (hasMove)
                {
                    float spd = isWalk ? walkSpeed : moveSpeed;
                    ApplyMovementStep(moveDir, spd, dt);
                }
                else
                {
                    ApplyGravityOnly(dt);
                }

                if (uEnd >= 0.90f)
                {
                    if (!hasMove)
                        PlayIdleForCurrentStance(returnToIdleFadeDuration);
                    else if (sprintHeld)
                        StartNormalSprintCome();
                    else if (isWalk)
                        EnterNormalWalk();
                    else
                        EnterNormalRun();
                }
                return;
            }

            // 2. Handle active Sprint_Come transition -> seamlessly enters Sprint loop
            if (_locoPhase == LocomotionPhase.NormalSprintCome)
            {
                _locoPhaseElapsed += dt;
                float uCome = GetLivePhaseNormalizedTime(HashSprintCome, _locoPhaseDuration);

                // Stopped moving OR released Shift -> trigger Sprint_End!
                if (!hasMove || !sprintHeld)
                {
                    if (uCome >= 0.17f)
                    {
                        StartNormalSprintEnd();
                        ApplyMovementStep(moveDir, hasMove ? (isWalk ? walkSpeed : moveSpeed) : 0f, dt);
                    }
                    else
                    {
                        StopSprintVfx();
                        if (!hasMove) PlayIdleForCurrentStance(locomotionFadeDuration);
                        else if (isWalk) EnterNormalWalk();
                        else EnterNormalRun();
                        ApplyMovementStep(moveDir, hasMove ? (isWalk ? walkSpeed : moveSpeed) : 0f, dt);
                    }
                    return;
                }

                float curSpeed = Mathf.Lerp(moveSpeed, sprintSpeed, uCome);
                ApplyMovementStep(moveDir, curSpeed, dt);
                float scaledElapsed = uCome * _locoPhaseDuration;
                float effectiveRemSec = Mathf.Max(0f, (1f - uCome) * (_locoPhaseDuration / Mathf.Max(0.05f, _activeStateSpeed)));
                UpdateSprintComeBikeVfx(scaledElapsed, effectiveRemSec);
                UpdateMoveDialogue(dt);

                if (uCome >= 0.92f)
                {
                    _locoPhase = LocomotionPhase.NormalSprint;
                    _locoPhaseElapsed = 0f;
                    _locoPhaseDuration = 0f;
                    PlayBaseStateAtFixedTime(HashSprint, sprintFadeDuration, SprintSeatStartNormTime * SprintLoopLengthSec, "Sprint (Normal)");
                    UpdateSprintVfx(true, forcePhaseNorm: SprintSeatStartNormTime);
                }
                return;
            }

            // 3. Handle active Sprint loop
            if (_locoPhase == LocomotionPhase.NormalSprint)
            {
                if (!hasMove || !sprintHeld)
                {
                    StartNormalSprintEnd();
                    ApplyMovementStep(moveDir, hasMove ? (isWalk ? walkSpeed : moveSpeed) : 0f, dt);
                    return;
                }

                ApplyMovementStep(moveDir, sprintSpeed, dt);
                UpdateSprintVfx(true);
                UpdateMoveDialogue(dt);
                return;
            }

            // 4. Standard Normal movement (Idle / Walk / Run) -> or enter Sprint_Come on Shift
            StopSprintVfx();
            if (hasMove)
            {
                _idleTimer = 0f;
                if (sprintHeld)
                {
                    StartNormalSprintCome();
                    ApplyMovementStep(moveDir, moveSpeed, dt);
                }
                else if (isWalk)
                {
                    if (_locoPhase != LocomotionPhase.NormalWalk || _currentBaseHash != HashWalkNormal)
                        EnterNormalWalk();
                    ApplyMovementStep(moveDir, walkSpeed, dt);
                }
                else
                {
                    if (_locoPhase != LocomotionPhase.NormalRun || _currentBaseHash != HashRunNormal)
                        EnterNormalRun();
                    ApplyMovementStep(moveDir, moveSpeed, dt);
                    UpdateMoveDialogue(dt);
                }
                return;
            }

            // 5. Normal Idle -> Idleshow
            if (_locoPhase != LocomotionPhase.Idle || _currentBaseHash != HashIdleShow)
            {
                PlayIdleForCurrentStance(returnToIdleFadeDuration);
            }
            ApplyGravityOnly(dt);
        }

        private void EnterNormalWalk()
        {
            _locoPhase = LocomotionPhase.NormalWalk;
            _locoPhaseElapsed = 0f;
            _locoPhaseDuration = 0f;
            _currentBaseHash = HashWalkNormal;
            _currentActionLabel = "Walk (Normal - Ctrl)";
            SetCombatLocoParam(-1);
            SetNormalLocoParam(1);
            if (!IsAnimatorInNormalLocoGraph())
                PlayBaseState(HashWalkNormal, locomotionFadeDuration, "Walk (Normal - Ctrl)");
        }

        private void EnterNormalRun()
        {
            _locoPhase = LocomotionPhase.NormalRun;
            _locoPhaseElapsed = 0f;
            _locoPhaseDuration = 0f;
            _currentBaseHash = HashRunNormal;
            _currentActionLabel = "Run (Normal)";
            SetCombatLocoParam(-1);
            SetNormalLocoParam(2);
            if (!IsAnimatorInNormalLocoGraph())
                PlayBaseState(HashRunNormal, locomotionFadeDuration, "Run (Normal)");
        }

        private void StartNormalSprintCome()
        {
            _locoPhase = LocomotionPhase.NormalSprintCome;
            _locoPhaseElapsed = 0f;
            _locoPhaseDuration = Mathf.Max(0.2f, sprintComeDuration);
            _activeStateSpeed = 1f;
            _idleTimer = 0f;
            PlayBaseState(HashSprintCome, sprintFadeDuration, "Sprint_Come (Normal)");
        }

        private void StartNormalSprintEnd()
        {
            LaunchDepartingSprintBike();
            _locoPhase = LocomotionPhase.NormalSprintEnd;
            _locoPhaseElapsed = 0f;
            _locoPhaseDuration = Mathf.Max(0.2f, sprintEndDuration);
            _activeStateSpeed = 1f;
            _idleTimer = 0f;
            PlayBaseState(HashSprintEnd, sprintFadeDuration, "Sprint_End (Normal)");
        }

        private void EnterCombatMove(bool sprintHeld, bool isWalk, float fadeDuration)
        {
            _locoPhase = LocomotionPhase.CombatMove;
            _locoPhaseElapsed = 0f;
            _locoPhaseDuration = 0f;
            _wasCombatWalkingCtrl = isWalk;
            SetNormalLocoParam(-1);

            if (isWalk)
            {
                _currentBaseHash = HashWalkCombat;
                _currentActionLabel = "Walk-Combat (Ctrl)";
                SetCombatLocoParam(1);
                if (!IsAnimatorInCombatLocoGraph())
                    PlayBaseState(HashWalkCombat, fadeDuration, "Walk-Combat (Ctrl)");
            }
            else if (sprintHeld)
            {
                _currentBaseHash = HashSprintCombat;
                _currentActionLabel = "Sprint-Combat (Shift)";
                SetCombatLocoParam(3);
                if (!IsAnimatorInCombatLocoGraph())
                    PlayBaseState(HashSprintCombat, fadeDuration, "Sprint-Combat (Shift)");
            }
            else
            {
                _currentRunAnimSpeed = combatRunAnimSpeed;
                if (animator != null)
                    animator.SetFloat(HashRunSpeed, _currentRunAnimSpeed);
                _currentBaseHash = HashRunCombat;
                _currentActionLabel = "Run-Combat";
                SetCombatLocoParam(2);
                if (!IsAnimatorInCombatLocoGraph())
                    PlayBaseState(HashRunCombat, fadeDuration, "Run-Combat");
            }
        }

        private void UpdateCombatLocomotion(Vector3 moveDir, bool hasMove, bool sprintHeld, bool isWalk, float dt)
        {
            StopSprintVfx();

            if (hasMove)
            {
                bool wasExiting = _locoPhase == LocomotionPhase.CombatExitIdleRest;
                _idleTimer = 0f;
                // Moving in Combat keeps Combat active indefinitely (never auto-returns to Normal while moving!)
                _combatTimer = combatTimeout;
                if (wasExiting)
                {
                    _locoPhase = LocomotionPhase.Idle;
                    _locoPhaseElapsed = 0f;
                    _locoPhaseDuration = 0f;
                    RefreshWeaponFireState();
                }

                float targetMoveSpeed = isWalk ? walkSpeed : (sprintHeld ? sprintSpeed : moveSpeed);
                int targetHash = isWalk ? HashWalkCombat : (sprintHeld ? HashSprintCombat : HashRunCombat);
                string modeLabel = isWalk
                    ? "Walk-Combat (Ctrl)"
                    : (sprintHeld ? "Sprint-Combat (Shift)" : "Run-Combat");

                if (_locoPhase != LocomotionPhase.CombatMove || _currentBaseHash != targetHash)
                {
                    EnterCombatMove(sprintHeld, isWalk, locomotionFadeDuration);
                }
                else
                {
                    if (!isWalk && !sprintHeld)
                    {
                        _currentRunAnimSpeed = Mathf.Lerp(_currentRunAnimSpeed, combatRunAnimSpeed, Mathf.Clamp01(dt * 12f));
                        if (animator != null)
                            animator.SetFloat(HashRunSpeed, _currentRunAnimSpeed);
                    }
                    _currentActionLabel = modeLabel;
                }

                _wasCombatWalkingCtrl = isWalk;
                ApplyMovementStep(moveDir, targetMoveSpeed, dt);
                UpdateMoveDialogue(dt);
                return;
            }

            // Stopped moving in Combat!
            if (_locoPhase == LocomotionPhase.CombatMove)
            {
                _combatTimer = combatTimeout;
                if (_wasCombatWalkingCtrl)
                {
                    // Moving with Ctrl -> skip Run_End-Combat and blend smoothly directly to Combat Idle!
                    PlayIdleForCurrentStance(returnToIdleFadeDuration);
                }
                else
                {
                    // Moving normal or Shift -> play Run_End-Combat before Idle!
                    _locoPhase = LocomotionPhase.CombatRunEnd;
                    _locoPhaseElapsed = 0f;
                    _locoPhaseDuration = Mathf.Max(0.15f, runEndCombatDuration);
                    _activeStateSpeed = 1f;
                    _idleTimer = 0f;
                    PlayBaseState(HashRunEndCombat, sprintFadeDuration, "Run_End-Combat");
                }
                ApplyGravityOnly(dt);
                return;
            }

            if (_locoPhase == LocomotionPhase.CombatRunEnd)
            {
                _combatTimer = combatTimeout;
                _locoPhaseElapsed += dt;
                float uRunEnd = GetLivePhaseNormalizedTime(HashRunEndCombat, _locoPhaseDuration);
                if (uRunEnd >= 0.85f)
                {
                    PlayIdleForCurrentStance(returnToIdleFadeDuration);
                }
                ApplyGravityOnly(dt);
                return;
            }

            // Playing trimmed Idlerest (0..frame 260 = 4.333s) to sheathe weapons & return to Normal!
            if (_locoPhase == LocomotionPhase.CombatExitIdleRest)
            {
                float prevElapsed = _locoPhaseElapsed;
                float restSpeed = 1f;
                if (TryGetStateProgress(HashIdleRest, out _, out float rs))
                    restSpeed = rs;
                _locoPhaseElapsed += dt * restSpeed;

                // Right after Idlerest shrinks Bone_Weapon_L01/R01 to 0.001 (~0.07s), hide weapon renderer + fire VFX
                // so Animator transitions into Idleshow (WriteDefaults -> 0.8) can NEVER scale the blades back up!
                if (prevElapsed < 0.12f && _locoPhaseElapsed >= 0.12f)
                    RefreshWeaponFireState();

                bool animInOrEnteringIdleShow = false;
                bool animFinishedIntoIdleShow = false;
                if (animator != null && _locoPhaseElapsed >= 0.25f)
                {
                    if (animator.IsInTransition(0))
                    {
                        animInOrEnteringIdleShow = animator.GetNextAnimatorStateInfo(0).shortNameHash == HashIdleShow;
                    }
                    else
                    {
                        animFinishedIntoIdleShow = animator.GetCurrentAnimatorStateInfo(0).shortNameHash == HashIdleShow;
                        animInOrEnteringIdleShow = animFinishedIntoIdleShow;
                    }
                }

                if (animFinishedIntoIdleShow || _locoPhaseElapsed >= _locoPhaseDuration)
                {
                    ExitCombat();
                    if (animInOrEnteringIdleShow)
                    {
                        // Animator transition Idlerest -> Idleshow already handles the blend seamlessly!
                        _currentBaseHash = HashIdleShow;
                        _currentActionLabel = "Idleshow (Normal)";
                        SetCombatLocoParam(-1);
                        SetNormalLocoParam(0);
                    }
                    else
                    {
                        PlayIdleForCurrentStance(returnToIdleFadeDuration);
                    }
                }
                ApplyGravityOnly(dt);
                return;
            }

            // Pure Combat Idle: ONLY count down combatTimeout while standing Idle -> play Idlerest -> Normal!
            _idleTimer += dt;
            if (_currentBaseHash != HashIdle)
            {
                PlayIdleForCurrentStance(returnToIdleFadeDuration);
            }
            else if (combatTimeout > 0f)
            {
                _combatTimer -= dt;
                if (_combatTimer <= 0f)
                {
                    StartCombatExitViaIdleRest();
                }
            }
            ApplyGravityOnly(dt);
        }

        private bool ResolveRedForm(ref bool autoToggleState)
        {
            if (vfxFormMode == NakrothVfxFormMode.Form1_Blue) return false;
            if (vfxFormMode == NakrothVfxFormMode.Form2_Red) return true;
            bool useRed = autoToggleState;
            autoToggleState = !autoToggleState;
            return useRed;
        }

        private void TryFaceAimAssistEnemyOnly()
        {
            if (_entity != null && !_entity.IsLocalPlayer)
                return;
            if (_aimAssist == null)
                return;

            // Matches Hsin: ONLY turns toward an actual enemy locked by PlayerAimAssist, NEVER turns toward camera!
            _aimAssist.NotifyBasicAttackPerformed();
        }

        private void TriggerAttack(bool skipAutoFacing = false)
        {
            EnterCombat();
            ResetLocomotionPhase();
            StopDanceVfx();
            _idleTimer = 0f;

            if (!skipAutoFacing)
                TryFaceAimAssistEnemyOnly();

            // EMPOWERED NEXT ATTACK AFTER SPELL 2 (E):
            // Unleashes the massive horizontal crescent shockwave (Hanxin_attack01_spell02 / _02_2)
            // + slashing Cyber Clone (T2_spell02_attack / _B)
            if (_spell2EmpowerTimer > 0f)
            {
                _spell2EmpowerTimer = 0f;
                RefreshWeaponFireState();

                bool red = ResolveRedForm(ref _nextEmpoweredEIsRed) && vfxSpell2EmpoweredWave2 != null;
                int stateHash = red ? HashSpell2_3 : HashSpell2_2;
                float animDur = red ? 1.37f : 1.33f;
                StartTimedAction(stateHash, spell2EmpoweredAttackLock, animDur, red ? "Spell2_3 (Empowered Double Wave)" : "Spell2_2 (Empowered Wave)");
                BroadcastMatchCombatEvent(eventKind: 3, attackIndex: (byte)(red ? 3 : 2));

                Vector3 pos = transform.position;
                Quaternion rot = transform.rotation;

                GameObject wavePrefab = red ? vfxSpell2EmpoweredWave2 : vfxSpell2EmpoweredWave1;
                GameObject clonePrefab = red ? vfxSpell2AttackB : vfxSpell2Attack;

                Vector3 wavePos = red ? pos : pos + transform.forward * spell2EmpoweredWave1ForwardOffset;
                SpawnVfx(wavePrefab, wavePos, rot, 1.85f, attachToSelf: false);
                SpawnVfx(clonePrefab, pos, rot, red ? 1.55f : 1.25f, attachToSelf: false);

                AudioClip sweepClip = (red && sfxSkillB2SweepAlt != null) ? sfxSkillB2SweepAlt : sfxSkillB2Sweep;
                PlaySfxOneShot(sweepClip, 1.0f, 0.02f);
                TryPlayAttackGrunt(heavy: true, chanceOverride: 0.65f);
                TriggerLightScreenShake();

                // Empowered E wide horizontal sweep hitbox -> Hanxin_hurt_02 + Skill_B_Hit
                float perWaveScale = red ? 0.58f : 1.0f;
                ScheduleArcHit(0.12f, 5.5f, 110f, 1.0f, vfxHurtSkill, HitSoundKind.SkillB, 0, heavyKnockup: false, vfxScaleMul: 1.15f, abilityKey: "spell2", fallbackAdRatio: 1.95f * perWaveScale, damageScale: perWaveScale);
                if (red)
                    ScheduleArcHit(0.26f, 5.5f, 110f, 1.0f, vfxHurtSkill, HitSoundKind.SkillB, 0, heavyKnockup: false, vfxScaleMul: 1.2f, abilityKey: "spell2", fallbackAdRatio: 1.95f * perWaveScale, damageScale: perWaveScale);

                StartDash(transform.forward, 1.0f, 0.14f);
                return;
            }

            // Normal 4-hit alternating Attack combo: Atk1 -> Atk2 -> Atk3 -> Atk4
            if (Time.time - _lastAttackTime > comboResetWindow)
                _attackComboIndex = 0;

            int step = _attackComboIndex;
            _attackComboIndex = (_attackComboIndex + 1) % AttackHashes.Length;
            _lastAttackTime = Time.time;

            float fullDur = (step >= 2) ? Mathf.Max(attackFullDuration, 1.15f) : attackFullDuration;
            StartTimedAction(AttackHashes[step], attackLockDuration, fullDur, $"Atk{step + 1}");
            BroadcastMatchCombatEvent(eventKind: 1, attackIndex: (byte)(step + 1));

            GameObject atkVfx = step switch
            {
                0 => vfxAttack1,
                1 => vfxAttack2,
                2 => vfxAttack3,
                _ => vfxAttack4,
            };
            SpawnVfx(atkVfx, transform.position, transform.rotation, 1.2f, attachToSelf: true);

            switch (step)
            {
                case 0:
                    PlaySfxOneShot(PickNonRepeating(sfxAttack1, ref _lastAttack1Idx), 0.95f, 0.03f);
                    TryPlayAttackGrunt(heavy: false);
                    break;
                case 1:
                    PlaySfxOneShot(PickNonRepeating(sfxAttack3, ref _lastAttack3Idx), 0.95f, 0.03f);
                    TryPlayAttackGrunt(heavy: false);
                    break;
                case 2:
                    PlaySfxOneShot(PickNonRepeating(sfxAttack1, ref _lastAttack1Idx), 1.0f, 0.03f);
                    TryPlayAttackGrunt(heavy: true);
                    break;
                default:
                    PlaySfxOneShot(sfxAttack2 != null ? sfxAttack2 : PickNonRepeating(sfxAttack1, ref _lastAttack1Idx), 1.05f, 0.02f);
                    TryPlayAttackGrunt(heavy: true, chanceOverride: Mathf.Max(attackGruntChance, 0.80f));
                    break;
            }

            string atkKey = step switch { 0 => "attack1", 1 => "attack2", 2 => "attack3", _ => "attack4" };
            float atkRatio = step switch { 0 => 1.0f, 1 => 1.05f, 2 => 1.10f, _ => 1.35f };
            ScheduleArcHit(0.10f, 3.6f, 88f, 0.4f, vfxHurtNormal, HitSoundKind.Attack, step, heavyKnockup: step == 3, vfxScaleMul: step == 3 ? 1.2f : 1.0f, abilityKey: atkKey, fallbackAdRatio: atkRatio);

            if (attackForwardStep > 0.01f)
                StartDash(transform.forward, attackForwardStep, 0.14f);
        }

        private void TriggerSpell1AtPoint(Vector3 targetWorldPos, Vector3 fallbackDir)
        {
            bool isStage2 = _spell1Stage2Timer > 0f;
            float maxDash = isStage2 ? spell1Stage2DashDistance : spell1DashDistance;
            Vector3 delta = targetWorldPos - transform.position;
            delta.y = 0f;
            float dist = delta.magnitude;
            Vector3 dir = dist > 0.05f ? (delta / dist) : (fallbackDir.sqrMagnitude > 0.001f ? fallbackDir.normalized : transform.forward);
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.001f)
            {
                dir.Normalize();
                transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            }
            float clampedDist = Mathf.Clamp(dist, 0.35f, maxDash);
            TriggerSpell1(skipAutoFacing: true, dashDistanceOverride: clampedDist);
        }

        private void TriggerSpell1(bool skipAutoFacing = false, float dashDistanceOverride = -1f)
        {
            EnterCombat();
            ResetLocomotionPhase();
            StopDanceVfx();
            _idleTimer = 0f;

            if (!skipAutoFacing && faceMouseOnSkillOrAttack)
                FaceAttackOrSkillTarget(aimRange: 7.5f);

            Vector3 startPos = transform.position;
            Quaternion startRot = transform.rotation;
            Vector3 fwd = transform.forward;
            bool isStage2 = _spell1Stage2Timer > 0f;

            if (!isStage2)
            {
                float dashDist = dashDistanceOverride > 0f ? Mathf.Clamp(dashDistanceOverride, 0.35f, spell1DashDistance) : spell1DashDistance;
                _spell1Stage2Timer = spell1Stage2Window;
                StartTimedAction(HashSpell1_1, spell1LockTime, 1.33f, "Spell1_1 (Q - Stage 1 Uppercut Knockup)");
                BroadcastMatchCombatEvent(eventKind: 2, attackIndex: 1);
                PlaySfxOneShot(sfxSkillA1, 1.0f, 0.02f);
                if (Random.value <= skillVoChance)
                    PlayVo(PickNonRepeating(voSkillA, ref _lastSkillAVoIdx), priority: 3);

                Vector3 predictedLanding = startPos + fwd * dashDist;
                SpawnVfx(vfxDashSmokeTrail, predictedLanding, startRot, 1.3f, attachToSelf: false);

                StartDash(fwd, dashDist, spell1DashTime, () =>
                {
                    SpawnVfx(vfxSpell1Stage1Slash, transform.position, startRot, 1.4f, attachToSelf: false);
                    SpawnVfx(vfxSpell1Stage1Impact, transform.position, startRot, 1.4f, attachToSelf: false);
                    PerformCircleHit(
                        transform.position + fwd * 0.4f,
                        spell1Stage1ImpactRadius,
                        vfxHurtSkill,
                        HitSoundKind.SkillA,
                        0,
                        heavyKnockup: true,
                        vfxScaleMul: 1.15f,
                        abilityKey: "spell1",
                        fallbackAdRatio: 1.40f,
                        knockupHeight: spell1Stage1KnockupHeight,
                        knockupDuration: spell1Stage1KnockupDuration);
                });
            }
            else
            {
                float dashDist = dashDistanceOverride > 0f ? Mathf.Clamp(dashDistanceOverride, 0.35f, spell1Stage2DashDistance) : spell1Stage2DashDistance;
                _spell1Stage2Timer = 0f;
                _spell1CdTimer = spell1Cooldown;
                StartTimedAction(HashSpell1_2, spell1LockTime, 1.56f, "Spell1_2 (Q - Stage 2 Crater Slam)");
                BroadcastMatchCombatEvent(eventKind: 2, attackIndex: 2);
                PlaySfxOneShot(sfxSkillA2, 1.05f, 0.02f);
                if (!IsVoPlaying() && Random.value <= skillVoChance * 0.55f)
                    PlayVo(PickNonRepeating(voSkillA, ref _lastSkillAVoIdx), priority: 3);

                Vector3 predictedLanding = startPos + fwd * dashDist;
                SpawnVfx(vfxSpell1Stage2Crater, predictedLanding, startRot, 1.7f, attachToSelf: false);

                StartDash(fwd, dashDist, spell1DashTime, () =>
                {
                    TriggerLightScreenShake();
                    PerformCircleHit(
                        transform.position,
                        spell1Stage2ImpactRadius,
                        vfxHurtSkill,
                        HitSoundKind.SkillA,
                        0,
                        heavyKnockup: false,
                        vfxScaleMul: 1.2f,
                        abilityKey: "spell1Stage2",
                        fallbackAdRatio: 1.55f);
                });
            }
        }

        private void TriggerSpell2InDirection(Vector3 aimDirection)
        {
            aimDirection.y = 0f;
            if (aimDirection.sqrMagnitude < 0.001f)
                aimDirection = transform.forward;
            aimDirection.Normalize();

            // Iconic AoV Nakroth Skill 2: faces the aimed arrow direction and backsteps OPPOSITE to the arrow (-aimDirection)!
            transform.rotation = Quaternion.LookRotation(aimDirection, Vector3.up);
            TriggerSpell2(skipAutoFacing: true);
        }

        private void TriggerSpell2(bool skipAutoFacing = false)
        {
            EnterCombat();
            ResetLocomotionPhase();
            StopDanceVfx();
            _idleTimer = 0f;

            if (!skipAutoFacing && faceMouseOnSkillOrAttack)
                FaceAttackOrSkillTarget(aimRange: 8.0f);

            _spell2CdTimer = spell2Cooldown;
            _spell2EmpowerTimer = spell2EmpowerDuration;
            RefreshWeaponFireState();

            StartTimedAction(HashSpell2_1, spell2LockTime, 1.33f, "Spell2_1 (E - Backstep + Empower)");
            BroadcastMatchCombatEvent(eventKind: 3, attackIndex: 1);
            PlaySfxOneShot(sfxSkillBDash, 1.0f, 0.02f);
            if (Random.value <= skillVoChance)
                PlayVo(PickNonRepeating(voSkillB, ref _lastSkillBVoIdx), priority: 3);

            Vector3 startPos = transform.position;
            Quaternion startRot = transform.rotation;
            Vector3 backDir = -transform.forward;
            Quaternion backRot = Quaternion.LookRotation(backDir, Vector3.up);
            Vector3 predictedLanding = startPos + backDir * spell2BackDashDistance;

            SpawnVfx(vfxSpell2Fade, startPos, startRot, 1.6f, attachToSelf: false);
            SpawnVfx(vfxDashSmokeTrail, predictedLanding, backRot, 1.35f, attachToSelf: false);
            SpawnVfx(vfxSpell2Cast, startPos, backRot, 1.25f, attachToSelf: false);

            StartDash(backDir, spell2BackDashDistance, spell2DashTime);
        }

        private void TriggerSpell3(bool skipAutoFacing = false)
        {
            EnterCombat();
            ResetLocomotionPhase();
            StopDanceVfx();
            _idleTimer = 0f;

            if (!skipAutoFacing)
                TryFaceAimAssistEnemyOnly();

            _spell3CdTimer = spell3Cooldown;
            bool red = ResolveRedForm(ref _nextSpell3IsRed) && vfxSpell3MainB != null;
            StartTimedAction(HashSpell3, spell3LockTime, 2.33f,
                red ? "Spell3 (R - 3 Slashes Crimson Shatter)" : "Spell3 (R - 3 Slashes Cosmic Rift)");
            BroadcastMatchCombatEvent(eventKind: 4, attackIndex: (byte)(red ? 2 : 1));
            PlaySfxOneShot(sfxSkillCCast, 1.05f, 0.0f);
            PlayVo(PickNonRepeating(voSkillC, ref _lastSkillCVoIdx), priority: 4);

            // Fast camera zoom-out for Ultimate R, returns smoothly to original distance when R finishes
            ActivateSpell3CameraZoom(spell3LockTime);

            Vector3 pos = transform.position;
            Quaternion rot = transform.rotation;
            float slashScale = Mathf.Max(0.1f, spell3SlashScale);
            float midAirYOffset = -1.8f * (slashScale - 1f);
            Vector3 midSlashPos = pos + new Vector3(0f, midAirYOffset, 0f);
            // 3 distinct slashes: Slash1 -> Slash3 -> Slash4 (final knockup rift/shatter)
            if (red)
            {
                SpawnVfx(vfxSpell3MainB, pos, rot, 2.1f, attachToSelf: false);
                SpawnVfx(vfxSpell3Slash1B, midSlashPos, rot, 1.1f, attachToSelf: false, scaleMultiplier: slashScale);
                SpawnVfx(vfxSpell3Slash3B, midSlashPos, rot, 1.7f, attachToSelf: false, scaleMultiplier: slashScale);
                SpawnVfx(vfxSpell3Slash4B, pos, rot, 2.25f, attachToSelf: false, scaleMultiplier: slashScale);
            }
            else
            {
                Vector3 riftSlashPos = pos + new Vector3(0f, -0.8f * (slashScale - 1f), 0f);
                SpawnVfx(vfxSpell3Main, pos, rot, 2.1f, attachToSelf: false);
                SpawnVfx(vfxSpell3Slash1, midSlashPos, rot, 1.1f, attachToSelf: false, scaleMultiplier: slashScale);
                SpawnVfx(vfxSpell3Slash3, midSlashPos, rot, 1.7f, attachToSelf: false, scaleMultiplier: slashScale);
                SpawnVfx(vfxSpell3Slash4, riftSlashPos, rot, 2.25f, attachToSelf: false, scaleMultiplier: slashScale);
            }

            Vector3 ultCenter = pos + transform.forward * (2.6f * Mathf.Max(1f, slashScale * 0.85f));
            float ultRadius = 4.6f * Mathf.Max(1f, slashScale * 0.9f);
            // 3 Slashes total; 3rd/final slash knocks enemies up + triggers strong screen shake!
            ScheduleCircleHit(0.22f, ultCenter, ultRadius, vfxHurtSkill, HitSoundKind.SkillC, 0, heavyKnockup: false, vfxScaleMul: 1.08f, abilityKey: "spell3", fallbackAdRatio: 1.15f);
            ScheduleCircleHit(0.68f, ultCenter, ultRadius, vfxHurtUltimate, HitSoundKind.SkillC, 0, heavyKnockup: false, vfxScaleMul: 1.15f, abilityKey: "spell3", fallbackAdRatio: 1.15f);
            ScheduleCircleHit(
                1.22f,
                ultCenter,
                ultRadius,
                vfxHurtUltimate,
                HitSoundKind.SkillCFinal,
                0,
                heavyKnockup: true,
                vfxScaleMul: 1.35f,
                abilityKey: "spell3",
                fallbackAdRatio: 1.15f,
                knockupHeight: spell3FinalKnockupHeight,
                knockupDuration: spell3FinalKnockupDuration,
                onExecute: () => TriggerStrongWorldShake(ultCenter));
        }

        private void TriggerRecall()
        {
            ResetLocomotionPhase();
            StopDanceVfx();
            if (_recallCoroutine != null)
                StopCoroutine(_recallCoroutine);

            _isRecalling = true;
            _isPerformingAction = false;
            _currentActionLabel = "Home (Recall)";

            if (animator != null)
            {
                if (animator.layerCount > 2)
                {
                    _targetRecallLayerWeight = 1f;
                    animator.CrossFadeInFixedTime(HashHome, recallLayerFadeDuration, 2, 0f);
                }
                else
                {
                    PlayBaseState(HashHome, recallLayerFadeDuration, "Home (Recall)");
                }
            }

            if (vfxRecall != null)
                _activeRecallVfx = SpawnVfx(vfxRecall, transform.position, transform.rotation, 8.2f, attachToSelf: true);

            PlayActionAudio(sfxRecallBack);
            PlayVo(voRecallBack, priority: 4);

            _recallCoroutine = StartCoroutine(RecallFinishRoutine());
        }

        private IEnumerator RecallFinishRoutine()
        {
            yield return new WaitForSeconds(7.0f);
            if (!_isRecalling) yield break;

            _currentActionLabel = "GoHome (Arrival)";
            if (animator != null && animator.layerCount > 2)
                animator.CrossFadeInFixedTime(HashGoHome, 0.18f, 2, 0f);

            if (vfxRecallArrive != null)
                SpawnVfx(vfxRecallArrive, transform.position, transform.rotation, 1.2f, attachToSelf: true);

            yield return new WaitForSeconds(0.65f);
            CancelRecall();
            PlayIdleForCurrentStance(returnToIdleFadeDuration);
        }

        private void CancelRecall()
        {
            _isRecalling = false;
            if (_recallCoroutine != null)
            {
                StopCoroutine(_recallCoroutine);
                _recallCoroutine = null;
            }
            // Smoothly fade Recall Layer 2 weight back to 0 in UpdateTimers() instead of snapping!
            _targetRecallLayerWeight = 0f;
            if (_activeRecallVfx != null)
            {
                Destroy(_activeRecallVfx);
                _activeRecallVfx = null;
            }
            StopActionAudio();
            if (_voSource != null && _voSource.isPlaying && _voSource.clip == voRecallBack)
            {
                _voSource.Stop();
                _currentVoPriority = 0;
            }
        }

        private void StartTimedAction(int stateHash, float lockTime, float fullAnimTime, string label, float fadeDurationOverride = -1f)
        {
            _activeActionHash = stateHash;
            _actionElapsed = 0f;
            _actionLockTimer = lockTime;
            _actionAnimTimer = fullAnimTime;
            _isPerformingAction = true;
            float fade = fadeDurationOverride >= 0f ? fadeDurationOverride : combatActionFadeDuration;
            PlayBaseState(stateHash, fade, label);
        }

        private void PlayBaseState(int stateHash, float fadeDuration, string label)
        {
            PlayBaseStateAtFixedTime(stateHash, fadeDuration, 0f, label);
        }

        private void PlayBaseStateAtFixedTime(int stateHash, float fadeDuration, float fixedTimeOffset, string label)
        {
            _currentBaseHash = stateHash;
            _currentActionLabel = label;
            if (animator == null) return;
            // Disarm Normal / Combat locomotion graph transitions whenever explicitly entering another state!
            if (stateHash != HashIdleShow && stateHash != HashWalkNormal && stateHash != HashRunNormal)
                animator.SetInteger(HashNormalLoco, -1);
            if (stateHash != HashIdle && stateHash != HashWalkCombat && stateHash != HashRunCombat && stateHash != HashSprintCombat)
                animator.SetInteger(HashCombatLoco, -1);
            if (fadeDuration <= 0f)
                animator.PlayInFixedTime(stateHash, 0, fixedTimeOffset);
            else
                animator.CrossFadeInFixedTime(stateHash, fadeDuration, 0, fixedTimeOffset);
        }

        private void StartDash(Vector3 direction, float distance, float duration, System.Action onComplete = null)
        {
            if (_dashCoroutine != null)
                StopCoroutine(_dashCoroutine);
            _dashCoroutine = StartCoroutine(DashRoutine(direction, distance, duration, onComplete));
        }

        private IEnumerator DashRoutine(Vector3 direction, float distance, float duration, System.Action onComplete)
        {
            _isDashing = true;
            direction.y = 0f;
            if (direction.sqrMagnitude > 0.0001f)
                direction.Normalize();

            float elapsed = 0f;
            float speed = duration > 0.001f ? distance / duration : 0f;
            while (elapsed < duration)
            {
                float dt = Time.deltaTime;
                elapsed += dt;
                MoveHorizontalAndGravity(direction * speed, dt);
                yield return null;
            }

            _isDashing = false;
            _dashCoroutine = null;
            onComplete?.Invoke();
        }

        private void MoveHorizontalAndGravity(Vector3 horizontalVelocity, float dt)
        {
            if (characterController != null && characterController.enabled)
            {
                if (characterController.isGrounded && _verticalVelocity <= 0f)
                    _verticalVelocity = -2f;
                else
                    _verticalVelocity += gravity * dt;

                Vector3 motion = horizontalVelocity;
                motion.y = _verticalVelocity;
                characterController.Move(motion * dt);
            }
            else
            {
                transform.position += horizontalVelocity * dt;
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

        private void FaceAttackOrSkillTarget(float aimRange)
        {
            if (_isMatchManaged && _entity != null && !_entity.IsLocalPlayer)
            {
                if (_hasBotCommand && _botCommand.HasFacingOverride && _botCommand.FacingDirection.sqrMagnitude > 0.001f)
                {
                    Vector3 bDir = _botCommand.FacingDirection;
                    bDir.y = 0f;
                    if (bDir.sqrMagnitude > 0.001f)
                        transform.rotation = Quaternion.LookRotation(bDir.normalized, Vector3.up);
                }
                return;
            }

            // In Match (ThirdPersonOrbitCamera with locked cursor): face nearest enemy in front aim cone, else camera forward
            if (_isMatchManaged && Cursor.lockState == CursorLockMode.Locked)
            {
                Vector3 camFwd = ResolveCameraOrFacingForward();
                Vector3 chosenDir = camFwd;

                if (_entity != null)
                {
                    PlayerEntity bestTarget = null;
                    float bestScore = float.MaxValue;
                    IReadOnlyList<PlayerEntity> all = PlayerEntity.AllActiveEntities;
                    Vector3 selfPos = transform.position;
                    for (int i = 0; i < all.Count; i++)
                    {
                        PlayerEntity candidate = all[i];
                        if (candidate == null || candidate == _entity || !candidate.IsAlive || candidate.IsSpawnHidden || !candidate.gameObject.activeInHierarchy)
                            continue;
                        if (!_entity.IsHostileTo(candidate))
                            continue;

                        Vector3 delta = candidate.transform.position - selfPos;
                        delta.y = 0f;
                        float dist = delta.magnitude;
                        if (dist > aimRange || dist < 0.05f)
                            continue;

                        Vector3 dir = delta / dist;
                        float dot = Vector3.Dot(camFwd, dir);
                        if (dot < 0.65f) // ~49° half-cone around crosshair
                            continue;

                        float score = dist * (1.35f - dot);
                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestTarget = candidate;
                        }
                    }

                    if (bestTarget != null)
                    {
                        Vector3 toBest = bestTarget.transform.position - selfPos;
                        toBest.y = 0f;
                        if (toBest.sqrMagnitude > 0.001f)
                            chosenDir = toBest.normalized;
                    }
                }

                if (chosenDir.sqrMagnitude > 0.001f)
                    transform.rotation = Quaternion.LookRotation(chosenDir, Vector3.up);
                return;
            }

            FaceMouseCursor();
        }

        private void FaceMouseCursor()
        {
            if (gameplayCamera == null) return;
            Vector2 screenPos = ReadMousePosition();
            Ray ray = gameplayCamera.ScreenPointToRay(screenPos);
            Plane groundPlane = new Plane(Vector3.up, new Vector3(0f, transform.position.y, 0f));
            if (groundPlane.Raycast(ray, out float enter))
            {
                Vector3 hitPoint = ray.GetPoint(enter);
                Vector3 dir = hitPoint - transform.position;
                dir.y = 0f;
                if (dir.sqrMagnitude > 0.01f)
                    transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
            }
        }

        private GameObject SpawnVfx(GameObject prefab, Vector3 position, Quaternion rotation, float lifetime, bool attachToSelf = false, float scaleMultiplier = 1f)
        {
            if (prefab == null) return null;

            // Distance cull VFX for distant non-local bots/remotes so large fights stay smooth in HDRP
            if (_isMatchManaged && _entity != null && !_entity.IsLocalPlayer && !attachToSelf)
            {
                if (_visualsHidden) return null;
                Camera cam = gameplayCamera != null ? gameplayCamera : Camera.main;
                if (cam != null && (position - cam.transform.position).sqrMagnitude > 55f * 55f)
                    return null;
            }

            GameObject instance = attachToSelf
                ? Instantiate(prefab, position, rotation, transform)
                : Instantiate(prefab, position, rotation);

            if (!Mathf.Approximately(scaleMultiplier, 1f))
                instance.transform.localScale *= scaleMultiplier;

            // 1. Force AlwaysAnimate & evaluate t=0 immediately BEFORE the first rendered frame
            Animator[] vfxAnims = instance.GetComponentsInChildren<Animator>(true);
            for (int i = 0; i < vfxAnims.Length; i++)
            {
                if (vfxAnims[i].runtimeAnimatorController != null)
                {
                    vfxAnims[i].enabled = true;
                    vfxAnims[i].speed = 1f;
                    vfxAnims[i].cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    vfxAnims[i].applyRootMotion = false;
                    vfxAnims[i].Rebind();
                    vfxAnims[i].Update(0f);
                }
            }

            // 2. Prevent Unity frustum culling on cyber clone / portal SkinnedMeshRenderers
            SkinnedMeshRenderer[] smrs = instance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < smrs.Length; i++)
            {
                smrs[i].updateWhenOffscreen = true;
            }

            // 3. For ParticleSystems disabled at t=0 (Animator activates them later via m_IsActive,
            //    e.g., suipian_men shards, Stone debris, flare_little stars, Lizi, Wind, zt_1), do NOT
            //    call Stop() — attach AoVDelayedParticlePlay so they reliably burst the exact frame they enable.
            //    For genuinely active playOnAwake systems, ensure they are playing immediately.
            ParticleSystem[] systems = instance.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < systems.Length; i++)
            {
                if (!systems[i].gameObject.activeInHierarchy)
                {
                    if (systems[i].GetComponent<AoVDelayedParticlePlay>() == null)
                        systems[i].gameObject.AddComponent<AoVDelayedParticlePlay>();
                }
                else if (systems[i].main.playOnAwake && !systems[i].isPlaying)
                {
                    systems[i].Play(false);
                }
            }

            // 4. Attach runtime replacements for AoV's stripped MeshSequence & Billboard MonoBehaviours
            AttachAoVRuntimeHelpers(instance, prefab.name);

            if (lifetime > 0f)
                Destroy(instance, lifetime);
            return instance;
        }

        private static void AttachAoVRuntimeHelpers(GameObject instance, string prefabName)
        {
            if (prefabName.StartsWith("Huicheng_tongyong"))
            {
                Transform[] children = instance.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < children.Length; i++)
                {
                    if (children[i].name == "trail0_01" && children[i].GetComponent<AoVMeshSequence>() == null)
                        children[i].gameObject.AddComponent<AoVMeshSequence>();
                }
            }
            else if (prefabName.StartsWith("Hanxin_hurt_02") || prefabName.StartsWith("Hanxin_hurt_03"))
            {
                Transform ani = instance.transform.Find("ani");
                if (ani != null && ani.GetComponent<AoVBillboard>() == null)
                    ani.gameObject.AddComponent<AoVBillboard>();
            }
        }

        private static void EnsureHierarchyParticleScaling(GameObject root)
        {
            if (root == null) return;
            ParticleSystem[] systems = root.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < systems.Length; i++)
            {
                var main = systems[i].main;
                if (main.scalingMode != ParticleSystemScalingMode.Hierarchy)
                    main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            }
        }

        private void EnsureSprintBikeSpawned(float initialNormTime = 0f)
        {
            if (_activeSprintVfx == null && vfxSprintBike != null)
            {
                _activeSprintVfx = SpawnVfx(vfxSprintBike, transform.position, transform.rotation, 0f, attachToSelf: true);
                EnsureHierarchyParticleScaling(_activeSprintVfx);
                _activeSprintVfxAnimator = _activeSprintVfx != null ? _activeSprintVfx.GetComponentInChildren<Animator>(true) : null;
                if (_activeSprintVfxAnimator != null && _activeSprintVfxAnimator.runtimeAnimatorController != null)
                {
                    _activeSprintVfxAnimator.Play(HashSprintBikeState, 0, Mathf.Repeat(initialNormTime, 1f));
                    _activeSprintVfxAnimator.Update(0f);
                }
            }
        }

        private void SyncSprintBikePhase(float forcePhaseNorm = -1f)
        {
            if (_activeSprintVfxAnimator == null || _activeSprintVfxAnimator.runtimeAnimatorController == null)
                return;

            float heroNorm = -1f;
            float heroStateSpeed = 1f;
            if (animator != null)
            {
                if (animator.IsInTransition(0))
                {
                    AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(0);
                    if (next.shortNameHash == HashSprint)
                    {
                        heroNorm = Mathf.Repeat(next.normalizedTime, 1f);
                        heroStateSpeed = Mathf.Max(0.05f, Mathf.Abs(next.speed * next.speedMultiplier));
                    }
                }
                if (heroNorm < 0f)
                {
                    AnimatorStateInfo cur = animator.GetCurrentAnimatorStateInfo(0);
                    if (cur.shortNameHash == HashSprint)
                    {
                        heroNorm = Mathf.Repeat(cur.normalizedTime, 1f);
                        heroStateSpeed = Mathf.Max(0.05f, Mathf.Abs(cur.speed * cur.speedMultiplier));
                    }
                }
                _activeSprintVfxAnimator.speed = animator.speed * heroStateSpeed;
            }
            if (forcePhaseNorm >= 0f)
                heroNorm = Mathf.Repeat(forcePhaseNorm, 1f);

            if (heroNorm < 0f) return;

            float bikeNorm = Mathf.Repeat(_activeSprintVfxAnimator.GetCurrentAnimatorStateInfo(0).normalizedTime, 1f);
            float phaseDiff = Mathf.Abs(Mathf.DeltaAngle(bikeNorm * 360f, heroNorm * 360f)) / 360f;
            if (forcePhaseNorm >= 0f || phaseDiff > 0.004f)
            {
                _activeSprintVfxAnimator.Play(HashSprintBikeState, 0, heroNorm);
                _activeSprintVfxAnimator.Update(0f);
            }
        }

        private void UpdateSprintComeBikeVfx(float elapsed, float remainingRealSec = -1f)
        {
            if (elapsed < sprintComeBikeStartDelay)
            {
                StopSprintVfx();
                return;
            }

            // Pre-wind bike Animator phase so it arrives at SprintSeatStartNormTime right when Sprint_Come finishes!
            float remSec = remainingRealSec >= 0f ? remainingRealSec : Mathf.Max(0f, _locoPhaseDuration - elapsed);
            float bikeStartNorm = Mathf.Repeat(SprintSeatStartNormTime - (remSec / SprintLoopLengthSec), 1f);
            EnsureSprintBikeSpawned(bikeStartNorm);
            if (_activeSprintVfx == null) return;

            float travelDur = Mathf.Max(0.05f, sprintComeBikeArriveTime - sprintComeBikeStartDelay);
            float u = Mathf.Clamp01((elapsed - sprintComeBikeStartDelay) / travelDur);
            float inv = 1f - u;

            // Steepest curve & fastest speed right at the start, decelerating into a low horizontal glide onto (0, 0, 0)
            // Y drops much faster than Z (exponent 6.5 vs 3.6) to carve a deep swoop right at the beginning!
            float posEaseZ = 1f - Mathf.Pow(inv, 3.6f);
            float posEaseY = 1f - Mathf.Pow(inv, 6.5f);
            float zOffset = Mathf.Lerp(-sprintComeBikeStartDistance, 0f, posEaseZ);
            float yOffset = Mathf.Lerp(sprintComeBikeStartHeight, 0f, posEaseY);

            // Exact trajectory-tangent dive pitch (steep nose-down at start -> levels smoothly to 0 deg on touchdown)
            float dz = sprintComeBikeStartDistance * 3.6f * Mathf.Pow(inv, 2.6f);
            float dy = -sprintComeBikeStartHeight * 6.5f * Mathf.Pow(inv, 5.5f);
            float divePitch = u < 0.995f
                ? Mathf.Clamp(Mathf.Atan2(-dy, Mathf.Max(0.001f, dz)) * Mathf.Rad2Deg, 0f, sprintComeBikeMaxDivePitch)
                : 0f;

            // Expand FAST right at the start (reaches ~80% size by u=0.30, full 1.0 on touchdown)
            float scaleEase = 1f - Mathf.Pow(inv, 4.5f);
            float s = Mathf.Lerp(sprintComeBikeMinScale, 1f, scaleEase);

            Transform t = _activeSprintVfx.transform;
            t.localPosition = new Vector3(0f, yOffset, zOffset);
            t.localRotation = Quaternion.Euler(divePitch, 0f, 0f);
            t.localScale = Vector3.one * s;
        }

        private void UpdateSprintVfx(bool sprinting, float forcePhaseNorm = -1f)
        {
            if (sprinting)
            {
                EnsureSprintBikeSpawned(forcePhaseNorm >= 0f ? forcePhaseNorm : SprintSeatStartNormTime);
                if (_activeSprintVfx != null)
                {
                    Transform t = _activeSprintVfx.transform;
                    t.localPosition = Vector3.zero;
                    t.localRotation = Quaternion.identity;
                    t.localScale = Vector3.one;
                    SyncSprintBikePhase(forcePhaseNorm);
                }
            }
            else
            {
                StopSprintVfx();
            }
        }

        private void LaunchDepartingSprintBike()
        {
            if (_activeSprintVfx == null) return;

            GameObject bike = _activeSprintVfx;
            if (_activeSprintVfxAnimator != null)
                _activeSprintVfxAnimator.speed = 1f;
            _activeSprintVfx = null;
            _activeSprintVfxAnimator = null;

            // Detach into world space so the departing moto blasts straight ahead independently of player turns/stops
            Transform bt = bike.transform;
            float startScale = Mathf.Max(0.05f, bt.localScale.x);
            Vector3 launchForward = bt.forward;
            launchForward.y = 0f;
            if (launchForward.sqrMagnitude < 0.0001f)
                launchForward = transform.forward;
            launchForward.Normalize();

            bt.SetParent(null, true);
            Quaternion startRot = Quaternion.LookRotation(launchForward, Vector3.up);
            bt.rotation = startRot;
            EnsureHierarchyParticleScaling(bike);
            _departingSprintBikes.Add(bike);
            StartCoroutine(DepartingSprintBikeRoutine(bike, bt.position, startRot, launchForward, startScale));
        }

        private IEnumerator DepartingSprintBikeRoutine(GameObject bike, Vector3 startPos, Quaternion startRot, Vector3 launchForward, float startScale)
        {
            float duration = Mathf.Max(0.15f, sprintEndBikeFlyDuration);
            float elapsed = 0f;
            bool stoppedEmission = false;
            ParticleSystem[] systems = bike != null ? bike.GetComponentsInChildren<ParticleSystem>(true) : null;

            while (elapsed < duration && bike != null)
            {
                elapsed += Time.deltaTime;
                float u = Mathf.Clamp01(elapsed / duration);

                // Exact mirror of Sprint_Come: starts gentle & low, then accelerates rapidly and whips sharply UP at the end!
                float dist = sprintEndBikeFlyDistance * (0.10f * u + 0.90f * Mathf.Pow(u, 3.4f));
                float rise = sprintEndBikeAscendHeight * Mathf.Pow(u, 6.2f);
                bike.transform.position = startPos + launchForward * dist + Vector3.up * rise;

                // Exact trajectory-tangent climb pitch (flat at release -> whips steeply nose-up into the sky at the end)
                float dz = sprintEndBikeFlyDistance * (0.10f + 0.90f * 3.4f * Mathf.Pow(u, 2.4f));
                float dy = sprintEndBikeAscendHeight * 6.2f * Mathf.Pow(u, 5.2f);
                float ascendPitch = -Mathf.Clamp(Mathf.Atan2(dy, Mathf.Max(0.001f, dz)) * Mathf.Rad2Deg, 0f, sprintEndBikeMaxAscendPitch);
                bike.transform.rotation = startRot * Quaternion.Euler(ascendPitch, 0f, 0f);

                // Holds size while launching upward, then shrinks FAST right at the end (accelerating snap to 0)
                float scaleFactor = 1f;
                if (u > sprintEndBikeShrinkStart)
                {
                    float su = Mathf.InverseLerp(sprintEndBikeShrinkStart, 1f, u);
                    scaleFactor = 1f - Mathf.Pow(su, 2.6f);
                }
                bike.transform.localScale = Vector3.one * (startScale * scaleFactor);

                if (!stoppedEmission && scaleFactor < 0.25f && systems != null)
                {
                    stoppedEmission = true;
                    for (int i = 0; i < systems.Length; i++)
                    {
                        if (systems[i] != null)
                            systems[i].Stop(true, ParticleSystemStopBehavior.StopEmitting);
                    }
                }

                yield return null;
            }

            if (bike != null)
            {
                _departingSprintBikes.Remove(bike);
                Destroy(bike);
            }
        }

        private void StopSprintVfx()
        {
            if (_activeSprintVfx != null)
            {
                Destroy(_activeSprintVfx);
                _activeSprintVfx = null;
            }
            _activeSprintVfxAnimator = null;
        }

        private void StopDanceVfx()
        {
            if (_activeDanceVfx != null)
            {
                Destroy(_activeDanceVfx);
                _activeDanceVfx = null;
            }
            if (_actionSource != null && _actionSource.isPlaying &&
                (_actionSource.clip == sfxDance01 || _actionSource.clip == sfxDance02 || _actionSource.clip == sfxDance15009))
            {
                _actionSource.Stop();
            }
        }

        private void CacheWeaponEffects()
        {
            _defaultWeaponFx.Clear();
            _empoweredWeaponFx.Clear();
            _extraCombatWeaponFx.Clear();
            Transform[] all = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                string n = all[i].name;
                if (n == "EF_weap_fire_L_1" || n == "EF_weap_fire_R_1")
                    _defaultWeaponFx.Add(all[i].gameObject);
                else if (n == "EF_weap_fire_L_2" || n == "EF_weap_fire_R_2")
                    _empoweredWeaponFx.Add(all[i].gameObject);
                else if (n == "EF_spark" || n == "EF_spark_2" || n == "EF_weap_swing_L" || n == "EF_weap_swing_R")
                    _extraCombatWeaponFx.Add(all[i].gameObject);
            }
        }

        private void RefreshWeaponFireState()
        {
            bool showWeapons = (_isInCombat || isTargetDummy) && !IsSwimming;
            bool sheathedInIdleRest = _isInCombat && _locoPhase == LocomotionPhase.CombatExitIdleRest && _locoPhaseElapsed >= 0.12f;
            bool showWeaponFx = showWeapons && !sheathedInIdleRest;

            if (_showDriver == null)
                _showDriver = GetComponent<AoVShowBattleModelDriver>();
            if (_showDriver != null)
            {
                _showDriver.forceHideWeapons = !showWeapons || sheathedInIdleRest;
                _showDriver.forceBattleHandWeapons = showWeapons;
                _showDriver.forceWeaponGripFingers = showWeapons && !sheathedInIdleRest;
            }

            bool showEmpowered = (_spell2EmpowerTimer > 0f) || (vfxFormMode == NakrothVfxFormMode.Form2_Red);
            for (int i = 0; i < _defaultWeaponFx.Count; i++)
            {
                if (_defaultWeaponFx[i] != null)
                    _defaultWeaponFx[i].SetActive(showWeaponFx && !showEmpowered);
            }
            for (int i = 0; i < _empoweredWeaponFx.Count; i++)
            {
                if (_empoweredWeaponFx[i] != null)
                    _empoweredWeaponFx[i].SetActive(showWeaponFx && showEmpowered);
            }
            for (int i = 0; i < _extraCombatWeaponFx.Count; i++)
            {
                if (_extraCombatWeaponFx[i] != null)
                    _extraCombatWeaponFx[i].SetActive(showWeaponFx);
            }
        }

        // ==================== AUDIO SYSTEM (AoV 3-Bus: SFX / Priority VO / Action) ====================

        private void SetupAudioSources()
        {
            _sfxSource = CreateRuntimeAudioSource("AoV_Audio_SFX", sfxVolume);
            _voSource = CreateRuntimeAudioSource("AoV_Audio_VO", voVolume);
            _actionSource = CreateRuntimeAudioSource("AoV_Audio_Action", actionAudioVolume);
        }

        private AudioSource CreateRuntimeAudioSource(string childName, float volume)
        {
            Transform existing = transform.Find(childName);
            GameObject go = existing != null ? existing.gameObject : new GameObject(childName);
            if (existing == null)
            {
                go.transform.SetParent(transform, false);
                go.transform.localPosition = Vector3.zero;
            }

            AudioSource src = go.GetComponent<AudioSource>();
            if (src == null)
                src = go.AddComponent<AudioSource>();

            src.playOnAwake = false;
            src.loop = false;
            src.volume = volume;
            src.spatialBlend = audioSpatialBlend;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 4f;
            src.maxDistance = 35f;
            return src;
        }

        private void PlaySfxOneShot(AudioClip clip, float volumeScale = 1f, float pitchJitter = 0f)
        {
            if (clip == null || _sfxSource == null) return;
            _sfxSource.volume = sfxVolume;
            _sfxSource.spatialBlend = audioSpatialBlend;
            _sfxSource.pitch = pitchJitter > 0.0001f ? 1f + Random.Range(-pitchJitter, pitchJitter) : 1f;
            _sfxSource.PlayOneShot(clip, Mathf.Clamp(volumeScale, 0f, 1.5f));
        }

        private bool IsVoPlaying()
        {
            if (_voSource == null) return false;
            if (!_voSource.isPlaying)
                _currentVoPriority = 0;
            return _voSource.isPlaying;
        }

        private bool PlayVo(AudioClip clip, int priority)
        {
            if (clip == null || _voSource == null) return false;
            if (IsVoPlaying() && (priority < _currentVoPriority || (priority == _currentVoPriority && priority <= 2)))
                return false;

            _voSource.Stop();
            _voSource.clip = clip;
            _voSource.volume = voVolume;
            _voSource.spatialBlend = audioSpatialBlend;
            _voSource.pitch = 1f;
            _voSource.Play();
            _currentVoPriority = priority;
            return true;
        }

        private void TryPlayAttackGrunt(bool heavy, float chanceOverride = -1f)
        {
            if (Time.time - _lastAttackGruntTime < attackGruntMinGap) return;
            float chance = chanceOverride >= 0f ? chanceOverride : attackGruntChance;
            if (Random.value > chance) return;

            AudioClip clip = heavy
                ? PickNonRepeating(voAttackHeavy, ref _lastHeavyGruntIdx)
                : PickNonRepeating(voAttackLight, ref _lastLightGruntIdx);

            if (PlayVo(clip, priority: 2))
                _lastAttackGruntTime = Time.time;
        }

        private void PlayActionAudio(AudioClip clip)
        {
            if (clip == null || _actionSource == null) return;
            _actionSource.Stop();
            _actionSource.clip = clip;
            _actionSource.volume = actionAudioVolume;
            _actionSource.spatialBlend = audioSpatialBlend;
            _actionSource.pitch = 1f;
            _actionSource.Play();
        }

        private void StopActionAudio()
        {
            if (_actionSource != null && _actionSource.isPlaying)
                _actionSource.Stop();
        }

        private void UpdateMoveDialogue(float dt)
        {
            if (voMove == null || voMove.Length == 0) return;
            if (IsVoPlaying() || _isPerformingAction || _isRecalling) return;

            _moveVoCountdown -= dt;
            if (_moveVoCountdown > 0f) return;

            AudioClip line = DrawShuffledMoveVo();
            if (PlayVo(line, priority: 1))
            {
                float minInt = Mathf.Max(3f, moveVoIntervalMin);
                float maxInt = Mathf.Max(minInt, moveVoIntervalMax);
                _moveVoCountdown = Random.Range(minInt, maxInt);
            }
        }

        private AudioClip DrawShuffledMoveVo()
        {
            if (voMove == null || voMove.Length == 0) return null;
            if (_moveVoDeck.Count == 0)
            {
                for (int i = 0; i < voMove.Length; i++)
                {
                    if (voMove[i] != null)
                        _moveVoDeck.Add(i);
                }
                for (int i = _moveVoDeck.Count - 1; i > 0; i--)
                {
                    int j = Random.Range(0, i + 1);
                    int tmp = _moveVoDeck[i];
                    _moveVoDeck[i] = _moveVoDeck[j];
                    _moveVoDeck[j] = tmp;
                }
            }
            if (_moveVoDeck.Count == 0) return null;
            int last = _moveVoDeck.Count - 1;
            int idx = _moveVoDeck[last];
            _moveVoDeck.RemoveAt(last);
            return voMove[idx];
        }

        private static AudioClip PickNonRepeating(AudioClip[] clips, ref int lastIndex)
        {
            if (clips == null || clips.Length == 0) return null;
            if (clips.Length == 1)
            {
                lastIndex = 0;
                return clips[0];
            }

            int idx = Random.Range(0, clips.Length);
            if (idx == lastIndex)
                idx = (idx + 1 + Random.Range(0, clips.Length - 1)) % clips.Length;
            lastIndex = idx;
            return clips[idx];
        }

        // Public combat impact & death audio hooks (ready for hitboxes / enemy targets)
        public void PlayAttackHitSfx(int comboStep = 0)
        {
            if (comboStep >= 3 && sfxAttack2Hit != null)
                PlaySfxOneShot(sfxAttack2Hit, 1.0f, 0.03f);
            else if (comboStep == 1 && sfxAttack3Hit != null && sfxAttack3Hit.Length > 0)
                PlaySfxOneShot(sfxAttack3Hit[Random.Range(0, sfxAttack3Hit.Length)], 0.95f, 0.03f);
            else if (sfxAttack1Hit != null && sfxAttack1Hit.Length > 0)
                PlaySfxOneShot(sfxAttack1Hit[Random.Range(0, sfxAttack1Hit.Length)], 0.95f, 0.03f);
        }

        public void PlaySkillAHitSfx()
        {
            if (sfxSkillAHit != null && sfxSkillAHit.Length > 0)
                PlaySfxOneShot(sfxSkillAHit[Random.Range(0, sfxSkillAHit.Length)], 1.0f, 0.02f);
        }

        public void PlaySkillBHitSfx()
        {
            PlaySfxOneShot(sfxSkillBHit, 1.0f, 0.02f);
        }

        public void PlaySkillCHitSfx(bool isFinal = false)
        {
            if (sfxSkillCHit == null || sfxSkillCHit.Length == 0) return;
            if (isFinal && sfxSkillCHit.Length >= 3 && sfxSkillCHit[2] != null)
            {
                PlaySfxOneShot(sfxSkillCHit[2], 1.1f, 0.0f);
                return;
            }
            int nonFinalCount = sfxSkillCHit.Length >= 3 ? 2 : sfxSkillCHit.Length;
            PlaySfxOneShot(sfxSkillCHit[Random.Range(0, nonFinalCount)], 1.0f, 0.02f);
        }

        public void PlayDeadVo()
        {
            if (voDead != null && voDead.Length > 0)
                PlayVo(voDead[Random.Range(0, voDead.Length)], priority: 4);
        }

        public void PlaySpecialTauntVo()
        {
            PlayVo(voSpecialTaunt, priority: 3);
        }

        // ==================== COMBAT HITBOX DETECTION & TARGET DUMMY ====================

        private void UpdateTargetDummy(float dt)
        {
            if (_dummyStunTimer > 0f)
            {
                _dummyStunTimer -= dt;
                if (_dummyStunTimer <= 0f)
                    PlayBaseState(HashIdle, returnToIdleFadeDuration, "Target Dummy (Idle)");
            }

            if (_dummyHitFlashTimer > 0f)
            {
                _dummyHitFlashTimer = Mathf.Max(0f, _dummyHitFlashTimer - dt);
                if (_dummyHasBasePos)
                {
                    float t = _dummyHitFlashTimer / 0.16f;
                    float recoil = Mathf.Sin(t * Mathf.PI) * 0.14f;
                    Vector3 targetPos = _dummyBasePos + _dummyRecoilDir * recoil;
                    transform.position = new Vector3(targetPos.x, transform.position.y, targetPos.z);
                }
            }
            else if (_dummyHasBasePos)
            {
                Vector3 p = transform.position;
                Vector3 back = Vector3.Lerp(p, new Vector3(_dummyBasePos.x, p.y, _dummyBasePos.z), Mathf.Clamp01(dt * 12f));
                transform.position = back;
            }

            ApplyGravityOnly(dt);
        }

        public void OnReceiveHit(Vector3 attackerPos, bool heavyKnockup)
        {
            Vector3 push = transform.position - attackerPos;
            push.y = 0f;
            _dummyRecoilDir = push.sqrMagnitude > 0.0001f ? push.normalized : -transform.forward;
            _dummyHitFlashTimer = 0.16f;

            if (isTargetDummy && heavyKnockup && animator != null && animator.HasState(0, HashStun))
            {
                _dummyStunTimer = 0.65f;
                PlayBaseState(HashStun, combatActionFadeDuration, "Target Dummy (Stunned)");
            }
        }

        private void ScheduleArcHit(float delay, float range, float halfAngleDeg, float forwardOffset,
            GameObject hurtPrefab, HitSoundKind soundKind, int comboStep, bool heavyKnockup, float vfxScaleMul = 1f,
            string abilityKey = null, float fallbackAdRatio = 1.0f, float damageScale = 1.0f)
        {
            StartCoroutine(DelayedArcHitRoutine(delay, range, halfAngleDeg, forwardOffset, hurtPrefab, soundKind, comboStep, heavyKnockup, vfxScaleMul, abilityKey, fallbackAdRatio, damageScale));
        }

        private IEnumerator DelayedArcHitRoutine(float delay, float range, float halfAngleDeg, float forwardOffset,
            GameObject hurtPrefab, HitSoundKind soundKind, int comboStep, bool heavyKnockup, float vfxScaleMul,
            string abilityKey, float fallbackAdRatio, float damageScale)
        {
            if (delay > 0f)
                yield return new WaitForSeconds(delay);
            if (_isMatchManaged && _entity != null && (!_entity.IsAlive || _entity.IsStunned))
                yield break;
            PerformArcHit(range, halfAngleDeg, forwardOffset, hurtPrefab, soundKind, comboStep, heavyKnockup, vfxScaleMul, abilityKey, fallbackAdRatio, damageScale);
        }

        private void ScheduleCircleHit(float delay, Vector3 worldCenter, float radius,
            GameObject hurtPrefab, HitSoundKind soundKind, int comboStep, bool heavyKnockup, float vfxScaleMul = 1f,
            string abilityKey = null, float fallbackAdRatio = 1.0f, float damageScale = 1.0f,
            float knockupHeight = 0f, float knockupDuration = 0f, System.Action onExecute = null)
        {
            StartCoroutine(DelayedCircleHitRoutine(delay, worldCenter, radius, hurtPrefab, soundKind, comboStep, heavyKnockup, vfxScaleMul, abilityKey, fallbackAdRatio, damageScale, knockupHeight, knockupDuration, onExecute));
        }

        private IEnumerator DelayedCircleHitRoutine(float delay, Vector3 worldCenter, float radius,
            GameObject hurtPrefab, HitSoundKind soundKind, int comboStep, bool heavyKnockup, float vfxScaleMul,
            string abilityKey, float fallbackAdRatio, float damageScale,
            float knockupHeight, float knockupDuration, System.Action onExecute)
        {
            if (delay > 0f)
                yield return new WaitForSeconds(delay);
            if (_isMatchManaged && _entity != null && (!_entity.IsAlive || _entity.IsStunned))
                yield break;
            if (IsSwimming)
                yield break;
            onExecute?.Invoke();
            PerformCircleHit(worldCenter, radius, hurtPrefab, soundKind, comboStep, heavyKnockup, vfxScaleMul, abilityKey, fallbackAdRatio, damageScale, knockupHeight, knockupDuration);
        }

        private void PerformArcHit(float range, float halfAngleDeg, float forwardOffset,
            GameObject hurtPrefab, HitSoundKind soundKind, int comboStep, bool heavyKnockup, float vfxScaleMul,
            string abilityKey = null, float fallbackAdRatio = 1.0f, float damageScale = 1.0f,
            float knockupHeight = 0f, float knockupDuration = 0f)
        {
            Vector3 origin = transform.position;
            Vector3 fwd = transform.forward;
            Vector3 sphereCenter = origin + fwd * forwardOffset + Vector3.up * 1.0f;
            Collider[] cols = Physics.OverlapSphere(sphereCenter, range, hitTargetLayers, QueryTriggerInteraction.Collide);
            ApplyHitsToColliders(cols, origin, fwd, halfAngleDeg, checkAngle: true, hurtPrefab, soundKind, comboStep, heavyKnockup, vfxScaleMul, abilityKey, fallbackAdRatio, damageScale, knockupHeight, knockupDuration);
        }

        private void PerformCircleHit(Vector3 worldCenter, float radius,
            GameObject hurtPrefab, HitSoundKind soundKind, int comboStep, bool heavyKnockup, float vfxScaleMul,
            string abilityKey = null, float fallbackAdRatio = 1.0f, float damageScale = 1.0f,
            float knockupHeight = 0f, float knockupDuration = 0f)
        {
            Collider[] cols = Physics.OverlapSphere(worldCenter + Vector3.up * 1.0f, radius, hitTargetLayers, QueryTriggerInteraction.Collide);
            ApplyHitsToColliders(cols, worldCenter, transform.forward, 180f, checkAngle: false, hurtPrefab, soundKind, comboStep, heavyKnockup, vfxScaleMul, abilityKey, fallbackAdRatio, damageScale, knockupHeight, knockupDuration);
        }

        private void ApplyHitsToColliders(Collider[] cols, Vector3 origin, Vector3 fwd, float halfAngleDeg, bool checkAngle,
            GameObject hurtPrefab, HitSoundKind soundKind, int comboStep, bool heavyKnockup, float vfxScaleMul,
            string abilityKey, float fallbackAdRatio, float damageScale,
            float knockupHeight = 0f, float knockupDuration = 0f)
        {
            if (cols == null || cols.Length == 0) return;

            var hitRoots = new HashSet<Transform>();
            var hitEntities = _entity != null ? new HashSet<PlayerEntity>() : null;
            bool hitAny = false;
            float cosLimit = Mathf.Cos(halfAngleDeg * Mathf.Deg2Rad);

            // Evaluate damage once per swing from Nakroth-damage.json (or AD ratio fallback)
            int computedDamage = 0;
            PlayerDamageType damageType = PlayerDamageType.Physical;
            if (_entity != null)
            {
                int fallbackRaw = Mathf.Max(1, Mathf.RoundToInt(_entity.Stats.ad * fallbackAdRatio));
                string key = string.IsNullOrEmpty(abilityKey) ? "attack1" : abilityKey;
                int baseRaw = _entity.CalculateAbilityDamage(key, out damageType, PlayerDamageType.Physical, fallbackRaw);
                computedDamage = Mathf.Max(1, Mathf.RoundToInt(baseRaw * Mathf.Max(0.1f, damageScale)));
            }

            for (int i = 0; i < cols.Length; i++)
            {
                Collider col = cols[i];
                if (col == null || !col.enabled) continue;
                Transform targetRoot = col.transform.root;
                if (targetRoot == transform.root) continue;
                if (IsGroundLikeCollider(col)) continue;

                PlayerEntity targetEntity = null;
                if (_entity != null)
                {
                    if (!PlayerEntity.TryGetEntityByCollider(col, out targetEntity))
                        targetEntity = col.GetComponentInParent<PlayerEntity>();

                    if (targetEntity == null || targetEntity == _entity)
                        continue;
                    if (!_entity.IsHostileTo(targetEntity))
                        continue;
                    if (!targetEntity.IsAlive || targetEntity.IsInvulnerable || targetEntity.IsSpawnHidden)
                        continue;
                    if (!hitEntities.Add(targetEntity))
                        continue;
                }
                else
                {
                    if (!hitRoots.Add(targetRoot)) continue;
                }

                Vector3 targetCenter = col.bounds.center;
                if (checkAngle)
                {
                    Vector3 toTarget = targetCenter - origin;
                    toTarget.y = 0f;
                    float dist = toTarget.magnitude;
                    if (dist > 1.45f)
                    {
                        Vector3 dir = toTarget / dist;
                        if (Vector3.Dot(fwd, dir) < cosLimit)
                            continue;
                    }
                }

                hitAny = true;

                Vector3 toAttacker = origin - targetCenter;
                toAttacker.y = 0f;
                Vector3 frontOffset = toAttacker.sqrMagnitude > 0.001f ? toAttacker.normalized * 0.25f : -fwd * 0.25f;
                Vector3 spawnPos = targetCenter + frontOffset;

                if (_entity != null && targetEntity != null && computedDamage > 0)
                {
                    targetEntity.ApplyDamage(computedDamage, _entity, abilityKey ?? "NakrothAttack", damageType, hitPosition: spawnPos);
                    if (targetEntity.IsAlive)
                    {
                        if (knockupHeight > 0.05f && knockupDuration > 0.05f)
                            targetEntity.ApplyKnockup(knockupHeight, knockupDuration, _entity, abilityKey ?? "NakrothKnockup");
                        else if (heavyKnockup)
                            targetEntity.ApplyStun(0.55f);
                    }
                }

                // Spawn original AoV Hurt VFX (Hanxin_hurt_01/02/03) on front chest surface of target
                GameObject fx = hurtPrefab != null ? hurtPrefab : vfxHurtNormal;
                if (fx != null)
                {
                    Quaternion spawnRot = toAttacker.sqrMagnitude > 0.001f
                        ? Quaternion.LookRotation(toAttacker.normalized, Vector3.up)
                        : Quaternion.LookRotation(-fwd, Vector3.up);
                    SpawnVfx(fx, spawnPos, spawnRot, 0.85f, attachToSelf: false, scaleMultiplier: hurtVfxScale * vfxScaleMul);
                }

                // Trigger hit reaction / Stun on dummy Nakroth (or any NakrothBattleController target)
                NakrothBattleController targetCtrl = targetRoot.GetComponentInChildren<NakrothBattleController>();
                if (targetCtrl != null && targetCtrl != this && targetEntity == null)
                    targetCtrl.OnReceiveHit(origin, heavyKnockup);
            }

            if (hitAny)
            {
                switch (soundKind)
                {
                    case HitSoundKind.Attack:      PlayAttackHitSfx(comboStep); break;
                    case HitSoundKind.SkillA:      PlaySkillAHitSfx(); break;
                    case HitSoundKind.SkillB:      PlaySkillBHitSfx(); break;
                    case HitSoundKind.SkillC:      PlaySkillCHitSfx(false); break;
                    case HitSoundKind.SkillCFinal: PlaySkillCHitSfx(true); break;
                }
            }
        }

        private static bool IsGroundLikeCollider(Collider col)
        {
            if (col is TerrainCollider) return true;
            string n = col.gameObject.name;
            if (n.IndexOf("Terrain", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Ground", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Floor", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Plane", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Vector3 sz = col.bounds.size;
                if (sz.x > 12f && sz.z > 12f) return true;
            }
            Vector3 b = col.bounds.size;
            return b.x > 25f && b.z > 25f && b.y < 2.0f;
        }

        // ==================== INPUT LAYER (Unity 6 New Input System + Legacy Fallback) ====================

        private static Vector2 ReadMoveInput()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb == null) return Vector2.zero;
            float x = 0f;
            float y = 0f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) x -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) x += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) y -= 1f;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) y += 1f;
            return new Vector2(x, y);
#else
            return new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
#endif
        }

        private static bool ReadSprintHeld()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            return kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed);
#else
            return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
#endif
        }

        private static bool ReadWalkHeld()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            return kb != null && (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed);
#else
            return Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
#endif
        }

        private static bool ReadJumpPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Space);
#endif
        }

        private static bool ReadKeyPressedC()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.cKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.C);
#endif
        }

        private static bool ReadAttackPressed()
        {
#if ENABLE_INPUT_SYSTEM
            Mouse m = Mouse.current;
            return m != null && m.leftButton.wasPressedThisFrame;
#else
            return Input.GetMouseButtonDown(0);
#endif
        }

        private static Vector2 ReadMousePosition()
        {
#if ENABLE_INPUT_SYSTEM
            Mouse m = Mouse.current;
            return m != null ? m.position.ReadValue() : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
#else
            return Input.mousePosition;
#endif
        }

        private static bool ReadKeyPressedQ()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.qKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Q);
#endif
        }

        private static bool ReadKeyPressedE()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.E);
#endif
        }

        private static bool ReadKeyPressedR()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.R);
#endif
        }

        private static bool ReadKeyPressedB()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.bKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.B);
#endif
        }

        private static bool ReadKeyPressed1()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.digit1Key.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Alpha1);
#endif
        }

        private static bool ReadKeyPressed2()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.digit2Key.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Alpha2);
#endif
        }

        private static bool ReadKeyPressed3()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.digit3Key.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Alpha3);
#endif
        }

        private static bool ReadKeyPressedTab()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Tab);
#endif
        }

        private static bool ReadKeyPressedV()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.vKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.V);
#endif
        }

        private static bool ReadRightClickDashPressed()
        {
#if ENABLE_INPUT_SYSTEM
            Mouse m = Mouse.current;
            return m != null && m.rightButton.wasPressedThisFrame;
#else
            return Input.GetMouseButtonDown(1);
#endif
        }

        // ==================== WATER / SWIM & CAMERA ZOOM / SCREEN SHAKE ====================

        private float GetWadingSpeedFactor()
        {
            if (!IsInWater || IsSwimming || swimEnterDepth <= 0.01f)
                return 1f;
            float t = Mathf.Clamp01(CurrentWaterDepth / swimEnterDepth);
            return Mathf.Lerp(1f, wadingMinSpeedFactor, t);
        }

        private void UpdateWaterState()
        {
            bool hasWater = TryGetWaterSurface(out _waterSurfaceY);
            _hasValidWaterSurface = hasWater;
            float depth = hasWater ? (_waterSurfaceY - transform.position.y) : float.NegativeInfinity;
            CurrentWaterDepth = depth;
            IsInWater = hasWater && depth > 0.05f;

            bool wasSwimming = IsSwimming;
            if (!IsSwimming && depth > swimEnterDepth)
            {
                IsSwimming = true;
            }
            else if (IsSwimming && (depth < swimExitDepth || (characterController != null && characterController.isGrounded && depth < 0.95f)))
            {
                IsSwimming = false;
            }

            if (!wasSwimming && IsSwimming)
            {
                CancelActiveActionsForInterrupt();
                StopSprintVfx();
                _locoPhase = LocomotionPhase.Idle;
                _locoPhaseElapsed = 0f;
                _locoPhaseDuration = 0f;
                _verticalVelocity = 0f;
                _swimPlanarVelocity = _lastPlanarVelocity * 0.4f;
                RefreshWeaponFireState();
                if (_entity == null || !_entity.IsStunned)
                {
                    PlayBaseState(HashDance5, locomotionFadeDuration, "Swimming (Dance05)");
                    UpdateSwimCloneVfx(true);
                }
            }
            else if (wasSwimming && !IsSwimming)
            {
                _verticalVelocity = 0f;
                _swimPlanarVelocity = Vector3.zero;
                StopSwimCloneVfx();
                RestoreAnimatorSpeedIfNeeded();
                RefreshWeaponFireState();
                if (_entity == null || !_entity.IsStunned)
                    PlayIdleForCurrentStance(returnToIdleFadeDuration);
            }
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
                if (_sharedWaterSurface == null && Time.unscaledTime >= _nextSharedWaterLookupTime)
                {
                    _nextSharedWaterLookupTime = Time.unscaledTime + 2f;
                    _sharedWaterSurface = FindAnyObjectByType<WaterSurface>();
                }
                waterSurface = _sharedWaterSurface;
            }

            bool isLocal = !_isMatchManaged || (_entity != null && _entity.IsLocalPlayer);

            if (waterSurface != null && waterSurface.isActiveAndEnabled)
            {
                float baseWaterY = waterSurface.transform.position.y;
                float posY = transform.position.y;

                if (!IsInWater && !IsSwimming && posY > baseWaterY + 8f)
                {
                    surfaceY = baseWaterY;
                    _sampledWaterY = baseWaterY;
                    _hasSampledWaterY = true;
                    return true;
                }

                float now = Time.unscaledTime;
                if (_hasSampledWaterY && now < _nextWaterQueryTime)
                {
                    surfaceY = _sampledWaterY;
                    return true;
                }

                bool nearWater = IsInWater || IsSwimming || posY <= baseWaterY + 2.5f;
                _nextWaterQueryTime = isLocal
                    ? (nearWater ? 0f : now + 0.1f)
                    : (nearWater ? now + 0.15f : now + 0.45f);

                Vector3 candidate = (Vector3)_waterSearchResult.candidateLocationWS;
                _waterSearchParameters.startPositionWS = candidate.sqrMagnitude > 0.001f ? candidate : transform.position;
                _waterSearchParameters.targetPositionWS = transform.position;
                _waterSearchParameters.error = isLocal ? 0.01f : 0.05f;
                _waterSearchParameters.maxIterations = isLocal ? 8 : 4;
                _waterSearchParameters.includeDeformation = isLocal && nearWater;
                _waterSearchParameters.excludeSimulation = false;

                if (waterSurface.ProjectPointOnWaterSurface(_waterSearchParameters, out _waterSearchResult))
                {
                    surfaceY = _waterSearchResult.projectedPositionWS.y;
                    _sampledWaterY = surfaceY;
                    _hasSampledWaterY = true;
                    return true;
                }

                surfaceY = baseWaterY;
                _sampledWaterY = baseWaterY;
                _hasSampledWaterY = true;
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

            float tNow = Time.unscaledTime;
            if (!isLocal && _hasSampledWaterY && tNow < _nextWaterQueryTime)
            {
                surfaceY = _sampledWaterY;
                return true;
            }
            if (!isLocal)
                _nextWaterQueryTime = tNow + (IsInWater || IsSwimming ? 0.15f : 0.45f);

            float[] h = _suimonoModule.SuimonoGetHeightAll(transform.position);
            if (h == null || h.Length < 5 || h[4] < 0.5f) return false;

            surfaceY = h[0];
            _sampledWaterY = surfaceY;
            _hasSampledWaterY = true;
            return true;
        }

        private void HandleSwim(Vector3 desiredMoveDir, bool hasMove, bool sprintHeld, bool walkHeld, float dt)
        {
            StopSprintVfx();
            bool swimMoving = hasMove && desiredMoveDir.sqrMagnitude > 0.001f;

            if (swimMoving)
            {
                Quaternion tr = Quaternion.LookRotation(desiredMoveDir, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, tr, turnSpeed * 0.65f * dt);
            }

            // Maintain fixed float depth under water surface (exact match with HsinMovement)
            float floatY = _waterSurfaceY - swimFloatDepth;
            float y = transform.position.y;
            float desiredVy = Mathf.Clamp((floatY - y) * 4f, -swimVerticalSpeed, swimVerticalSpeed);
            _verticalVelocity = Mathf.Lerp(_verticalVelocity, desiredVy, 8f * dt);

            bool exhausted = _stamina != null && _stamina.IsSystemActive && _stamina.IsExhausted;
            bool fastSwim = swimMoving && sprintHeld && !exhausted && (_stamina == null || _stamina.CanSprint);
            _stamina?.Tick(dt, fastSwim);
            exhausted = _stamina != null && _stamina.IsSystemActive && _stamina.IsExhausted;
            if (exhausted) fastSwim = false;

            float speedMultiplier = (walkHeld || exhausted)
                ? swimSlowMultiplier
                : (fastSwim ? swimFastMultiplier : 1f);
            float speed = swimSpeed * speedMultiplier;

            Vector3 targetHoriz = swimMoving ? desiredMoveDir * speed : Vector3.zero;
            float accelRate = swimMoving ? swimAcceleration : swimDeceleration;
            _swimPlanarVelocity = Vector3.MoveTowards(_swimPlanarVelocity, targetHoriz, accelRate * dt);
            ReportPlanarVelocity(_swimPlanarVelocity);
            _currentNetworkGait = !swimMoving ? (byte)0 : (fastSwim ? (byte)3 : (byte)2);

            if (_currentBaseHash != HashDance5 || !IsAnimatorInOrEnteringState(HashDance5))
            {
                PlayBaseState(HashDance5, locomotionFadeDuration, "Swimming (Dance05)");
            }
            if (animator != null)
            {
                animator.speed = fastSwim ? 1.25f : (swimMoving ? 1.0f : 0.72f);
                _swimAnimSpeedModified = true;
            }
            UpdateSwimCloneVfx(true);

            if (characterController != null && characterController.enabled)
                characterController.Move((_swimPlanarVelocity + Vector3.up * _verticalVelocity) * dt);
            else
                transform.position += (_swimPlanarVelocity + Vector3.up * _verticalVelocity) * dt;
        }

        private void UpdateSwimCloneVfx(bool active)
        {
            if (!active || _visualsHidden || vfxDance05Clone == null)
            {
                StopSwimCloneVfx();
                return;
            }

            if (_activeSwimCloneVfx == null)
            {
                _activeSwimCloneVfx = SpawnVfx(vfxDance05Clone, transform.position, transform.rotation, 0f, attachToSelf: true);
                _activeSwimCloneAnimator = _activeSwimCloneVfx != null
                    ? _activeSwimCloneVfx.GetComponentInChildren<Animator>(true)
                    : null;
            }

            if (_activeSwimCloneVfx == null)
                return;

            Transform ct = _activeSwimCloneVfx.transform;
            ct.localPosition = Vector3.zero;
            ct.localRotation = Quaternion.identity;
            ct.localScale = Vector3.one;

            if (_activeSwimCloneAnimator != null && _activeSwimCloneAnimator.runtimeAnimatorController != null && animator != null)
            {
                float heroNorm = -1f;
                float heroStateSpeed = 1f;
                if (animator.IsInTransition(0))
                {
                    AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(0);
                    if (next.shortNameHash == HashDance5)
                    {
                        heroNorm = Mathf.Repeat(next.normalizedTime, 1f);
                        heroStateSpeed = Mathf.Max(0.05f, Mathf.Abs(next.speed * next.speedMultiplier));
                    }
                }
                if (heroNorm < 0f)
                {
                    AnimatorStateInfo cur = animator.GetCurrentAnimatorStateInfo(0);
                    if (cur.shortNameHash == HashDance5)
                    {
                        heroNorm = Mathf.Repeat(cur.normalizedTime, 1f);
                        heroStateSpeed = Mathf.Max(0.05f, Mathf.Abs(cur.speed * cur.speedMultiplier));
                    }
                }

                _activeSwimCloneAnimator.speed = animator.speed * heroStateSpeed;
                if (heroNorm >= 0f)
                {
                    float cloneNorm = Mathf.Repeat(_activeSwimCloneAnimator.GetCurrentAnimatorStateInfo(0).normalizedTime, 1f);
                    float phaseDiff = Mathf.Abs(Mathf.DeltaAngle(cloneNorm * 360f, heroNorm * 360f)) / 360f;
                    if (phaseDiff > 0.015f)
                    {
                        _activeSwimCloneAnimator.Play(HashSwimCloneState, 0, heroNorm);
                        _activeSwimCloneAnimator.Update(0f);
                    }
                }
            }
        }

        private void StopSwimCloneVfx()
        {
            if (_activeSwimCloneVfx != null)
            {
                Destroy(_activeSwimCloneVfx);
                _activeSwimCloneVfx = null;
            }
            _activeSwimCloneAnimator = null;
        }

        private void ActivateSpell3CameraZoom(float duration)
        {
            bool isLocal = !_isMatchManaged || (_entity != null && _entity.IsLocalPlayer);
            if (!isLocal || spell3CameraZoomOutOffset <= 0.01f)
                return;

            ThirdPersonOrbitCamera orbit = ResolveOrbitCamera();
            if (orbit == null)
                return;

            _zoomedOrbitCamera = orbit;
            _spell3CameraZoomActive = true;
            _spell3CameraZoomTimer = Mathf.Max(0.4f, duration);
            orbit.SetTemporaryDistanceOffset(spell3CameraZoomOutOffset, spell3CameraZoomOutSpeed);
        }

        private void ClearSpell3CameraZoom()
        {
            if (!_spell3CameraZoomActive && _zoomedOrbitCamera == null)
                return;

            _spell3CameraZoomActive = false;
            _spell3CameraZoomTimer = 0f;
            if (_zoomedOrbitCamera != null)
            {
                _zoomedOrbitCamera.ClearTemporaryDistanceOffset(spell3CameraZoomReturnSpeed);
                _zoomedOrbitCamera = null;
            }
        }

        private ThirdPersonOrbitCamera ResolveOrbitCamera()
        {
            if (gameplayCamera != null)
            {
                var orbit = gameplayCamera.GetComponent<ThirdPersonOrbitCamera>();
                if (orbit != null) return orbit;
            }
            Camera main = Camera.main;
            if (main != null)
            {
                var orbit = main.GetComponent<ThirdPersonOrbitCamera>();
                if (orbit != null) return orbit;
            }
            return null;
        }

        private void TriggerLightScreenShake()
        {
            if (lightShakeDuration <= 0f || (lightShakeAmplitude <= 0f && lightShakeRotation <= 0f))
                return;

            int shaken = ThirdPersonOrbitCamera.TriggerShakeForTarget(
                transform,
                lightShakeAmplitude,
                lightShakeDuration,
                26f,
                lightShakeRotation);

            bool isLocal = !_isMatchManaged || (_entity != null && _entity.IsLocalPlayer);
            if (shaken == 0 && isLocal)
            {
                ThirdPersonOrbitCamera orbit = ResolveOrbitCamera();
                if (orbit != null && (orbit.target == null || orbit.target == transform))
                {
                    orbit.AddShake(lightShakeAmplitude, lightShakeDuration, 26f, lightShakeRotation);
                }
            }
        }

        private void TriggerStrongWorldShake(Vector3 worldOrigin)
        {
            if (strongShakeDuration <= 0f || (strongShakeAmplitude <= 0f && strongShakeRotation <= 0f))
                return;

            ThirdPersonOrbitCamera.BroadcastWorldShake(
                worldOrigin,
                maxRadius: 24f,
                maxPositionAmplitude: strongShakeAmplitude,
                duration: strongShakeDuration,
                frequency: 22f,
                maxRotationAmplitude: strongShakeRotation,
                requireLookingAt: false);
        }

        // ==================== MATCH INTEGRATION: LIFECYCLE / BOT AI / HUD / P2P / VFX PREWARM ====================

        private void HandleEntityDied(PlayerEntity deadEntity)
        {
            _wasDeadState = true;
            CancelActiveActionsForInterrupt();
            StopSprintVfx();
            StopSwimCloneVfx();
            if (voDead != null && voDead.Length > 0)
                PlayVo(voDead[Random.Range(0, voDead.Length)], priority: 5);
            SetVisualRenderersHidden(true);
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
            _skillAim?.CancelAim(markCancelledKeyWaitRelease: false);
            ClearSpell3CameraZoom();
            CancelRecall();
            StopDanceVfx();
            _stamina?.CancelDash();
            RestoreAnimatorSpeedIfNeeded();
        }

        private void BroadcastMatchCombatEvent(byte eventKind, byte attackIndex)
        {
            if (!_isMatchManaged || _entity == null || _entity.IsRemoteNetworkPlayer)
                return;
            if (P2PNetworkManager.Instance != null && P2PNetworkManager.Instance.IsOnlineMatchActive && _entity.NetworkSlotIndex >= 0)
            {
                P2PNetworkManager.Instance.BroadcastCombatEvent(_entity.NetworkSlotIndex, eventKind, attackIndex);
            }
        }

        // --- IChampionLifecycleDriver ---
        public byte CurrentNetworkGait => _currentNetworkGait;
        public bool IsNetworkGrounded => !IsSwimming && (characterController == null || characterController.isGrounded);
        public bool IsNetworkDashing => _isDashing || (_stamina != null && _stamina.IsDashing);

        public void SetVisualRenderersHidden(bool hidden)
        {
            _visualsHidden = hidden;
            if (_showDriver == null)
                _showDriver = GetComponent<AoVShowBattleModelDriver>();
            if (_showDriver != null)
                _showDriver.SetVisualRenderersHidden(hidden);

            Renderer[] ownRenderers = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < ownRenderers.Length; i++)
            {
                if (ownRenderers[i] != null)
                    ownRenderers[i].forceRenderingOff = hidden;
            }

            if (_activeSprintVfx != null)
                _activeSprintVfx.SetActive(!hidden);
            if (_activeSwimCloneVfx != null)
                _activeSwimCloneVfx.SetActive(!hidden);
        }

        public void BeginSpawnDropPose(Vector3 elevatedPosition)
        {
            CancelActiveActionsForInterrupt();
            StopSprintVfx();
            StopSwimCloneVfx();
            if (characterController != null)
            {
                bool prev = characterController.enabled;
                characterController.enabled = false;
                transform.position = elevatedPosition;
                characterController.enabled = prev;
            }
            else
            {
                transform.position = elevatedPosition;
            }

            _verticalVelocity = 0f;
            _spawnDropFalling = true;
            _locoPhase = LocomotionPhase.Idle;
            _isInCombat = false;
            RefreshWeaponFireState();
            PlayBaseState(HashJumpNormal, 0.05f, "Spawn Drop (Jump)");
        }

        public void ReviveAtPosition(Vector3 spawnPosition)
        {
            CancelActiveActionsForInterrupt();
            StopSprintVfx();
            StopSwimCloneVfx();

            if (characterController != null)
            {
                characterController.enabled = false;
                transform.position = spawnPosition;
                characterController.enabled = true;
            }
            else
            {
                transform.position = spawnPosition;
            }

            _wasDeadState = false;
            _wasStunnedState = false;
            _spawnDropFalling = false;
            IsSwimming = false;
            IsInWater = false;
            _swimPlanarVelocity = Vector3.zero;
            _verticalVelocity = 0f;
            _spell1CdTimer = 0f;
            _spell1Stage2Timer = 0f;
            _spell2CdTimer = 0f;
            _spell2EmpowerTimer = 0f;
            _spell3CdTimer = 0f;

            if (animator != null)
                animator.SetBool(HashParamStun, false);

            if (_entity != null)
            {
                _entity.ClearStun();
                _entity.ClearKnockup();
                _entity.ClearKnockback();
                _entity.SetHealth(_entity.MaxHealth, allowRevive: true);
                _entity.SetCollisionEnabled(true);
            }
            _stamina?.ResetFull();

            _isInCombat = false;
            RefreshWeaponFireState();
            PlayIdleForCurrentStance(0f);
            SetVisualRenderersHidden(false);
        }

        public void ApplyRemoteNetworkState(byte gait, bool grounded, bool swimming, bool dashing)
        {
            if (_remoteCombatPending) return;
            if (_entity != null && (!_entity.IsAlive || _entity.IsStunned)) return;

            IsSwimming = swimming;
            if (swimming)
            {
                StopSprintVfx();
                if (_currentBaseHash != HashDance5)
                    PlayBaseState(HashDance5, locomotionFadeDuration, "Remote Swim (Dance05)");
                if (animator != null)
                    animator.speed = gait >= 3 ? 1.25f : (gait > 0 ? 1.0f : 0.72f);
                UpdateSwimCloneVfx(true);
                return;
            }
            StopSwimCloneVfx();

            if (!grounded && _currentBaseHash != HashJumpNormal && _currentBaseHash != HashJumpCombat)
            {
                StopSprintVfx();
                PlayBaseState(_isInCombat ? HashJumpCombat : HashJumpNormal, jumpFadeDuration, "Remote Jump");
                return;
            }

            if (dashing || gait >= 3)
            {
                if (_isInCombat)
                {
                    StopSprintVfx();
                    if (_currentBaseHash != HashSprintCombat)
                        EnterCombatMove(sprintHeld: true, isWalk: false, fadeDuration: locomotionFadeDuration);
                }
                else
                {
                    if (_currentBaseHash != HashSprint && _currentBaseHash != HashSprintCome)
                        PlayBaseState(HashSprint, sprintFadeDuration, "Remote Sprint");
                    UpdateSprintVfx(true);
                }
                if (animator != null) animator.speed = dashing ? 1.85f : 1f;
                return;
            }

            StopSprintVfx();
            if (animator != null && !Mathf.Approximately(animator.speed, 1f))
                animator.speed = 1f;

            if (gait == 0)
            {
                if (_currentBaseHash != HashIdle && _currentBaseHash != HashIdleShow)
                    PlayIdleForCurrentStance(returnToIdleFadeDuration);
            }
            else if (gait == 1)
            {
                if (_isInCombat)
                {
                    if (_currentBaseHash != HashWalkCombat)
                        EnterCombatMove(sprintHeld: false, isWalk: true, fadeDuration: locomotionFadeDuration);
                }
                else if (_currentBaseHash != HashWalkNormal)
                {
                    EnterNormalWalk();
                }
            }
            else
            {
                if (_isInCombat)
                {
                    if (_currentBaseHash != HashRunCombat)
                        EnterCombatMove(sprintHeld: false, isWalk: false, fadeDuration: locomotionFadeDuration);
                }
                else if (_currentBaseHash != HashRunNormal)
                {
                    EnterNormalRun();
                }
            }
        }

        public void TriggerRemoteNetworkCombat(byte eventKind, byte attackIndex)
        {
            EnterCombat();
            _remoteCombatPending = true;
            switch (eventKind)
            {
                case 1: // Basic Attack 1..4
                    int idx = Mathf.Clamp(attackIndex - 1, 0, AttackHashes.Length - 1);
                    PlayBaseState(AttackHashes[idx], combatActionFadeDuration, $"Remote Atk{idx + 1}");
                    _remoteCombatHoldTimer = 0.45f;
                    break;
                case 2: // Spell 1 Stage 1 or 2
                    PlayBaseState(attackIndex == 2 ? HashSpell1_2 : HashSpell1_1, combatActionFadeDuration, "Remote Spell1");
                    _remoteCombatHoldTimer = 0.55f;
                    break;
                case 3: // Spell 2 Backstep or Empowered Sweep
                    int s2Hash = attackIndex == 3 ? HashSpell2_3 : (attackIndex == 2 ? HashSpell2_2 : HashSpell2_1);
                    PlayBaseState(s2Hash, combatActionFadeDuration, "Remote Spell2");
                    _remoteCombatHoldTimer = 0.50f;
                    break;
                case 4: // Spell 3 Ultimate
                    PlayBaseState(HashSpell3, combatActionFadeDuration, "Remote Spell3");
                    _remoteCombatHoldTimer = 1.85f;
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
                case 0: // Q - Spell 1 (2-stage dash)
                    if (_spell1Stage2Timer > 0.01f)
                    {
                        remaining = _spell1Stage2Timer;
                        totalDuration = Mathf.Max(0.1f, spell1Stage2Window);
                        isActiveState = true;
                    }
                    else
                    {
                        remaining = Mathf.Max(0f, _spell1CdTimer);
                        totalDuration = Mathf.Max(0.1f, spell1Cooldown);
                        isActiveState = false;
                    }
                    break;
                case 1: // E - Spell 2 (Backstep + Empower LMB)
                    if (_spell2EmpowerTimer > 0.01f)
                    {
                        remaining = _spell2EmpowerTimer;
                        totalDuration = Mathf.Max(0.1f, spell2EmpowerDuration);
                        isActiveState = true;
                    }
                    else
                    {
                        remaining = Mathf.Max(0f, _spell2CdTimer);
                        totalDuration = Mathf.Max(0.1f, spell2Cooldown);
                        isActiveState = false;
                    }
                    break;
                case 2: // R - Spell 3 Ultimate
                    remaining = Mathf.Max(0f, _spell3CdTimer);
                    totalDuration = Mathf.Max(0.1f, spell3Cooldown);
                    isActiveState = false;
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
            if (_spell2EmpowerTimer > 0.05f)
            {
                statusColor = new Color(1f, 0.86f, 0.30f);
                return $"⚡ ĐÒN ĐÁNH CƯỜNG HÓA SẴN SÀNG ({_spell2EmpowerTimer:F1}s) — Click trái để chém sóng ngang!";
            }
            if (_spell1Stage2Timer > 0.05f)
            {
                statusColor = new Color(0.45f, 0.90f, 1f);
                return $"⚡ Q LẦN 2 SẴN SÀNG ({_spell1Stage2Timer:F1}s) — Giữ Q chọn điểm đáp để nhảy đập!";
            }

            string qStr = _spell1CdTimer > 0.05f ? $"Q: Hồi {_spell1CdTimer:F1}s" : "Q: Hất tung (2 lần)";
            string eStr = _spell2CdTimer > 0.05f ? $"E: Hồi {_spell2CdTimer:F1}s" : "E: Lùi định hướng";
            string rStr = _spell3CdTimer > 0.05f ? $"R: Hồi {_spell3CdTimer:F1}s" : "R: 3 Nhát Chém";
            statusColor = Color.white;
            return $"{qStr} | {eStr} | {rStr} | Chuột trái: Đánh | Chuột phải: Lướt / Hủy chiêu";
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
            Vector3 dirToTarget = dist > 0.001f ? toTarget / dist : transform.forward;

            directive.HasFacingOverride = true;
            directive.FacingDirection = dirToTarget;

            if (_isDashing || _actionLockTimer > 0f)
            {
                directive.PauseStuckDetection = true;
                return true;
            }

            // 1. Cast Ultimate R when in close-mid range
            if (_spell3CdTimer <= 0f && dist <= 5.8f)
            {
                transform.rotation = Quaternion.LookRotation(dirToTarget, Vector3.up);
                TriggerSpell3(skipAutoFacing: true);
                directive.PauseStuckDetection = true;
                return true;
            }

            // 2. If Spell 2 Empowered LMB is ready and in sweep range -> unleash wide sweep!
            if (_spell2EmpowerTimer > 0f && dist <= 5.0f)
            {
                transform.rotation = Quaternion.LookRotation(dirToTarget, Vector3.up);
                TriggerAttack(skipAutoFacing: true);
                directive.PauseStuckDetection = true;
                return true;
            }

            // 3. Cast Q (Stage 1 dash-uppercut or Stage 2 crater slam) to engage / burst
            float maxQRange = _spell1Stage2Timer > 0f ? spell1Stage2DashDistance : spell1DashDistance;
            if ((_spell1Stage2Timer > 0f || _spell1CdTimer <= 0f) && dist <= maxQRange + 1.5f && dist >= 1.5f)
            {
                transform.rotation = Quaternion.LookRotation(dirToTarget, Vector3.up);
                TriggerSpell1(skipAutoFacing: true, dashDistanceOverride: Mathf.Clamp(dist, 1.0f, maxQRange));
                directive.PauseStuckDetection = true;
                return true;
            }

            // 4. Cast E (Backstep + Empower): face away from distant enemy to gap-close backward, or face enemy at melee to weave
            if (_spell2CdTimer <= 0f && _spell2EmpowerTimer <= 0f && dist <= 7.2f && dist >= 2.2f)
            {
                Vector3 castFace = dist > 4.2f ? -dirToTarget : dirToTarget;
                transform.rotation = Quaternion.LookRotation(castFace, Vector3.up);
                TriggerSpell2(skipAutoFacing: true);
                directive.PauseStuckDetection = true;
                return true;
            }

            // 5. Melee 4-hit Attack combo
            float meleeRange = Mathf.Max(2.8f, _entity.AttackRange);
            if (dist <= meleeRange && _botAttackCooldownGuard <= 0f)
            {
                transform.rotation = Quaternion.LookRotation(dirToTarget, Vector3.up);
                TriggerAttack(skipAutoFacing: true);
                _botAttackCooldownGuard = 0.12f;
                directive.PauseStuckDetection = true;
                return true;
            }

            // 6. Chase target
            directive.WantsMoveToTarget = true;
            directive.PreferSprint = dist > 4.8f && (_stamina == null || _stamina.CanSprint);
            return false;
        }

        public void OnBotTargetChanged(PlayerEntity newTarget)
        {
            _botAttackCooldownGuard = 0f;
        }

        public void OnBotCombatReset()
        {
            _botAttackCooldownGuard = 0f;
        }

        // --- IVfxPrewarmProvider ---
        public void CollectVfxPrefabs(List<GameObject> prefabs)
        {
            if (prefabs == null) return;
            void AddIfNotNull(GameObject go) { if (go != null) prefabs.Add(go); }

            AddIfNotNull(vfxAttack1);
            AddIfNotNull(vfxAttack2);
            AddIfNotNull(vfxAttack3);
            AddIfNotNull(vfxAttack4);
            AddIfNotNull(vfxSpell1Stage1Slash);
            AddIfNotNull(vfxSpell1Stage1Impact);
            AddIfNotNull(vfxSpell1Stage2Crater);
            AddIfNotNull(vfxDashSmokeTrail);
            AddIfNotNull(vfxSpell2Fade);
            AddIfNotNull(vfxSpell2Cast);
            AddIfNotNull(vfxSpell2EmpoweredWave1);
            AddIfNotNull(vfxSpell2EmpoweredWave2);
            AddIfNotNull(vfxSpell2Attack);
            AddIfNotNull(vfxSpell2AttackB);
            AddIfNotNull(vfxSpell3Main);
            AddIfNotNull(vfxSpell3Slash1);
            AddIfNotNull(vfxSpell3Slash2);
            AddIfNotNull(vfxSpell3Slash3);
            AddIfNotNull(vfxSpell3Slash4);
            AddIfNotNull(vfxSpell3MainB);
            AddIfNotNull(vfxSpell3Slash1B);
            AddIfNotNull(vfxSpell3Slash2B);
            AddIfNotNull(vfxSpell3Slash3B);
            AddIfNotNull(vfxSpell3Slash4B);
            AddIfNotNull(vfxDance05Clone);
            AddIfNotNull(vfxHurtNormal);
            AddIfNotNull(vfxHurtSkill);
            AddIfNotNull(vfxHurtUltimate);
        }

        // ==================== MINIMAL DEBUG HUD ====================

        private void OnGUI()
        {
            if (!showDebugHUD || isTargetDummy || _isMatchManaged) return;

            string formTag = vfxFormMode switch
            {
                NakrothVfxFormMode.Form1_Blue => "FORM 1: BLUE RIFT",
                NakrothVfxFormMode.Form2_Red => "FORM 2: RED SHATTER",
                _ => _nextSpell3IsRed ? "AUTO (Next R: RED)" : "AUTO (Next R: BLUE)",
            };

            string stanceTag;
            if (!_isInCombat)
                stanceTag = "NORMAL";
            else if (_locoPhase == LocomotionPhase.CombatExitIdleRest)
                stanceTag = $"COMBAT -> NORMAL ({Mathf.Max(0f, _locoPhaseDuration - _locoPhaseElapsed):F1}s)";
            else if (_locoPhase != LocomotionPhase.Idle || _isPerformingAction || _isDashing)
                stanceTag = "COMBAT (Active)";
            else
                stanceTag = combatTimeout > 0f ? $"COMBAT IDLE ({Mathf.Max(0f, _combatTimer):F1}s)" : "COMBAT IDLE";

            GUI.Box(new Rect(14, 14, 420, 224), $"Nakroth (15010) [{stanceTag}] [{formTag}]");
            int y = 40;
            GUI.Label(new Rect(26, y, 400, 20), $"State: {_currentActionLabel}");
            y += 22;
            string moveHint = _isInCombat
                ? "WASD: Run-Combat | Ctrl: Walk-Combat | Shift: Sprint-Combat | Space: Jump"
                : "WASD: Run | Ctrl: Walk | Shift: Sprint (Moto) | Shift+Space: Wheelie Jump";
            GUI.Label(new Rect(26, y, 440, 20), moveHint);
            y += 20;
            string atkStatus = _spell2EmpowerTimer > 0f
                ? $"LMB: EMPOWERED WAVE READY ({_spell2EmpowerTimer:F1}s)!"
                : $"LMB: Attack Combo (Next: Atk{_attackComboIndex + 1})";
            GUI.Label(new Rect(26, y, 370, 20), atkStatus);
            y += 20;
            string qStatus = _spell1Stage2Timer > 0f
                ? $"Q [Spell 1]: STAGE 2 CRATER SLAM READY ({_spell1Stage2Timer:F1}s)"
                : (_spell1CdTimer > 0f ? $"Q [Spell 1]: CD {_spell1CdTimer:F1}s" : "Q [Spell 1]: Ready (Stage 1 Uppercut)");
            GUI.Label(new Rect(26, y, 370, 20), qStatus);
            y += 20;
            string eStatus = _spell2CdTimer > 0f ? $"E [Spell 2]: CD {_spell2CdTimer:F1}s" : "E [Spell 2]: Ready (Backstep -> Empower LMB)";
            GUI.Label(new Rect(26, y, 370, 20), eStatus);
            y += 20;
            string rStatus = _spell3CdTimer > 0f ? $"R [Spell 3]: CD {_spell3CdTimer:F1}s" : $"R [Spell 3]: Ready ({formTag})";
            GUI.Label(new Rect(26, y, 370, 20), rStatus);
            y += 20;
            GUI.Label(new Rect(26, y, 370, 20), "Tab: Cycle R/E Form (Auto / Blue / Red)  |  B: Recall");
            y += 20;
            GUI.Label(new Rect(26, y, 370, 20), "1/2/3: Dance  |  RMB Drag / Scroll: Camera");
        }
    }
}
