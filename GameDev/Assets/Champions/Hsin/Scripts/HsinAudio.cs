using System;
using System.Collections.Generic;
using Game.Entity.Player;
using UnityEngine;

namespace Game.Champions.Hsin
{
    public enum HsinAudioCategory
    {
        BasicAttack = 0,
        JumpAttack = 1,
        AttackGrunt = 2,
        AttackHit = 3,
        Spell1Transform = 4,
        Spell2Cast = 5,
        Spell2Voice = 6,
        Spell2ChakramStart = 7,
        Spell2Hit = 8,
        Spell3Trails = 9,
        Spell3Voice = 10,
        Spell3Launch = 11,
        Spell3Hit = 12,
        Footstep = 13,
        LandingFootstep = 14,
        JumpGrunt = 15,
        Death = 16,
        WaterBigSplash = 17,
        WaterEnterSoft = 18,
        WaterExit = 19,
        SwimStroke = 20,
        SwimTread = 21,
        WaterWade = 22
    }

    public readonly struct HsinAudioEvent
    {
        public readonly HsinAudioCategory Category;
        public readonly AudioClip Clip;
        public readonly Vector3 WorldPosition;
        public readonly float Volume;
        public readonly GameObject SourceObject;

        public HsinAudioEvent(
            HsinAudioCategory category,
            AudioClip clip,
            Vector3 worldPosition,
            float volume,
            GameObject sourceObject)
        {
            Category = category;
            Clip = clip;
            WorldPosition = worldPosition;
            Volume = volume;
            SourceObject = sourceObject;
        }
    }

    /// <summary>
    /// Quản lý toàn bộ âm thanh SFX & Voice cho tướng Hsin:
    /// - Đánh thường: Attack1/2/3 phát ngẫu nhiên attack1/2; Attack4 chỉ phát attack3; Jump-Attack phát jump-attack;
    ///   kèm tỷ lệ phát ngẫu nhiên attack_grunt1..5; mục tiêu trúng đánh thường phát attack-hit.
    /// - Di chuyển / Nhảy / Chạm đất: footsteps theo tốc độ di chuyển; jump-grunt khi nhảy; footsteps khi chạm đất.
    /// - Chiêu Q (Spell1): phát Spell1 ở frame cuối Spell1-Fox-Transform (Human) và frame cuối Spell1-Human-Transform (Fox).
    /// - Chiêu E (Spell2): phát spell2 khi dùng chiêu + tỷ lệ phát ngẫu nhiên spell2-voice1/2;
    ///   5 đạn bắn ra mang âm thanh spell2-chackram bám theo và phát chồng liên tục không đợi hết clip;
    ///   mục tiêu trúng phát spell2-hit.
    /// - Chiêu R (Spell3): phát spell3-trails khi thi triển + tỷ lệ phát spell3-voice;
    ///   phát spell3 cùng lúc khi bắn đạn ở frame 15; phát spell3-hit tại vị trí phát nổ.
    /// - Chết (Death): phát ngẫu nhiên death1/2.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HsinAudio : MonoBehaviour
    {
        public const string SoundsFolder = "Assets/Champions/Hsin/Sounds/";

        public static readonly string[] BasicAttack123ClipFiles =
        {
            "attack1.mp3",
            "attack2.mp3"
        };

        public const string Attack4ClipFile = "attack3.mp3";
        public const string JumpAttackClipFile = "jump-attack.mp3";
        public const string AttackHitClipFile = "attack-hit.mp3";

        public static readonly string[] AttackGruntClipFiles =
        {
            "attack_grunt1.mp3",
            "attack_grunt2.mp3",
            "attack_grunt3.mp3",
            "attack_grunt4.mp3",
            "attack_grunt5.mp3"
        };

        public const string FootstepsClipFile = "footsteps.mp3";
        public const string JumpGruntClipFile = "jump-grunt.mp3";

        public static readonly string[] DeathClipFiles =
        {
            "death1.mp3",
            "death2.mp3"
        };

        public const string Spell1ClipFile = "Spell1.mp3";
        public const string Spell2ClipFile = "spell2.mp3";
        public const string Spell2ChakramClipFile = "spell2-chackram.mp3";
        public const string Spell2HitClipFile = "spell2-hit.mp3";

        public static readonly string[] Spell2VoiceClipFiles =
        {
            "spell2-voice1.mp3",
            "spell2-voice2.mp3"
        };

        public const string Spell3TrailsClipFile = "spell3-trails.mp3";
        public const string Spell3ClipFile = "spell3.mp3";
        public const string Spell3HitClipFile = "spell3-hit.mp3";
        public const string Spell3VoiceClipFile = "spell3-voice.mp3";

        public const string WaterSoundsFolder = SoundsFolder;
        public const string WaterBigSplashClipPath = WaterSoundsFolder + "water_bigsplash.wav";
        public static readonly string[] WaterSplashClipPaths =
        {
            WaterSoundsFolder + "water_splash01.wav",
            WaterSoundsFolder + "water_splash02.wav",
            WaterSoundsFolder + "water_splash03.wav"
        };

        public const float DefaultAttackGruntVolume = 1.125f; // +25% so với 0.90f ban đầu
        public const float DefaultSpell2Volume = 1.25f;       // +25% so với 1.00f ban đầu

        [Header("Đòn đánh thường & Jump-Attack")]
        [Tooltip("Âm thanh ngẫu nhiên cho animation Attack1, Attack2, Attack3 (attack1 / attack2).")]
        [SerializeField] private AudioClip[] basicAttackClips = new AudioClip[2];
        [Tooltip("Âm thanh chỉ phát riêng cho animation Attack4 (attack3).")]
        [SerializeField] private AudioClip attack4Clip;
        [SerializeField] private AudioClip jumpAttackClip;
        [Tooltip("Âm thanh phát trên mục tiêu khi bị trúng đòn đánh thường (attack-hit).")]
        [SerializeField] private AudioClip attackHitClip;
        [SerializeField] private AudioClip[] attackGruntClips = new AudioClip[5];
        [Tooltip("Tỷ lệ phát ngẫu nhiên attack_grunt1..5 khi tấn công thường (0..1).")]
        [SerializeField, Range(0f, 1f)] private float attackGruntChance = 0.35f;
        [Tooltip("Cho phép tỷ lệ phát attack_grunt khi dùng Jump-Attack.")]
        [SerializeField] private bool playGruntOnJumpAttack = true;

        [Header("Di chuyển, Nhảy & Chết")]
        [SerializeField] private AudioClip footstepsClip;
        [SerializeField] private AudioClip jumpGruntClip;
        [SerializeField] private AudioClip[] deathClips = new AudioClip[2];
        [Tooltip("Tốc độ di chuyển ngang tối thiểu để phát bước chân (m/s).")]
        [SerializeField, Min(0.05f)] private float footstepMinSpeed = 0.35f;
        [Tooltip("Tốc độ chạy nhanh tham chiếu để đạt nhịp bước nhanh nhất (m/s).")]
        [SerializeField, Min(1f)] private float footstepReferenceFastSpeed = 8.0f;
        [Tooltip("Khoảng cách thời gian giữa 2 bước chân khi đi chậm (giây).")]
        [SerializeField, Min(0.1f)] private float footstepSlowInterval = 0.56f;
        [Tooltip("Khoảng cách thời gian giữa 2 bước chân khi chạy nhanh/sprint (giây).")]
        [SerializeField, Min(0.08f)] private float footstepFastInterval = 0.24f;

        [Header("Chiêu Q (Spell1 - Biến hình Cáo / Người)")]
        [SerializeField] private AudioClip spell1Clip;

        [Header("Chiêu E (Spell2 - 5 tia Chakram)")]
        [SerializeField] private AudioClip spell2Clip;
        [SerializeField] private AudioClip spell2ChakramClip;
        [SerializeField] private AudioClip spell2HitClip;
        [SerializeField] private AudioClip[] spell2VoiceClips = new AudioClip[2];
        [Tooltip("Tỷ lệ phát ngẫu nhiên spell2-voice1/2 khi dùng chiêu E (0..1).")]
        [SerializeField, Range(0f, 1f)] private float spell2VoiceChance = 0.50f;
        [Tooltip("Chu kỳ phát lại liên tục của spell2-chackram trên mỗi tia (giây). Luôn nhỏ hơn độ dài clip để phát chồng liền mạch không bị ngắt quãng.")]
        [SerializeField, Min(0.05f)] private float spell2ChakramRepeatInterval = 0.18f;

        [Header("Chiêu R (Spell3)")]
        [SerializeField] private AudioClip spell3TrailsClip;
        [SerializeField] private AudioClip spell3Clip;
        [SerializeField] private AudioClip spell3HitClip;
        [SerializeField] private AudioClip spell3VoiceClip;
        [Tooltip("Tỷ lệ phát spell3-voice khi thi triển chiêu R (0..1).")]
        [SerializeField, Range(0f, 1f)] private float spell3VoiceChance = 0.65f;

        [Header("Âm thanh mặt nước & Bơi")]
        [Tooltip("Âm thanh khi rơi/nhảy mạnh xuống nước (water_bigsplash).")]
        [SerializeField] private AudioClip waterBigSplashClip;
        [Tooltip("Các clip toé nước dùng cho xuống nước từ từ, rời khỏi nước, lội nước và bơi (water_splash01..03).")]
        [SerializeField] private AudioClip[] waterSplashClips = new AudioClip[3];
        [Tooltip("Khoảng cách thời gian giữa 2 nhịp quạt tay khi bơi chậm (Ctrl, giây).")]
        [SerializeField, Min(0.15f)] private float swimStrokeSlowInterval = 0.95f;
        [Tooltip("Khoảng cách thời gian giữa 2 nhịp quạt tay khi bơi nhanh (Shift, giây).")]
        [SerializeField, Min(0.15f)] private float swimStrokeFastInterval = 0.46f;

        [Header("Âm lượng (Volume)")]
        [SerializeField, Range(0f, 2f)] private float attackVolume = 1.0f;
        [SerializeField, Range(0f, 2f)] private float jumpAttackVolume = 1.0f;
        [SerializeField, Range(0f, 2f)] private float attackHitVolume = 1.0f;
        [SerializeField, Range(0f, 2f)] private float attackGruntVolume = DefaultAttackGruntVolume;
        [SerializeField, Range(0f, 2f)] private float footstepVolume = 0.70f;
        [SerializeField, Range(0f, 2f)] private float landingFootstepVolume = 0.90f;
        [SerializeField, Range(0f, 2f)] private float jumpGruntVolume = 0.95f;
        [SerializeField, Range(0f, 2f)] private float deathVolume = 1.0f;
        [SerializeField, Range(0f, 2f)] private float spell1Volume = 1.0f;
        [SerializeField, Range(0f, 2f)] private float spell2Volume = DefaultSpell2Volume;
        [SerializeField, Range(0f, 2f)] private float spell2ChakramVolume = 0.45f;
        [SerializeField, Range(0f, 2f)] private float spell2HitVolume = 0.85f;
        [SerializeField, Range(0f, 2f)] private float spell2VoiceVolume = 1.0f;
        [SerializeField, Range(0f, 2f)] private float spell3TrailsVolume = 1.0f;
        [SerializeField, Range(0f, 2f)] private float spell3Volume = 1.0f;
        [SerializeField, Range(0f, 2f)] private float spell3HitVolume = 1.0f;
        [SerializeField, Range(0f, 2f)] private float spell3VoiceVolume = 1.0f;
        [SerializeField, Range(0f, 2f)] private float waterBigSplashVolume = 1.0f;
        [SerializeField, Range(0f, 2f)] private float waterEnterSoftVolume = 0.78f;
        [SerializeField, Range(0f, 2f)] private float waterExitVolume = 0.70f;
        [SerializeField, Range(0f, 2f)] private float swimStrokeVolume = 0.75f;
        [SerializeField, Range(0f, 2f)] private float swimTreadVolume = 0.28f;
        [SerializeField, Range(0f, 2f)] private float waterWadeVolume = 0.62f;

        [Header("Âm thanh không gian 3D")]
        [SerializeField, Range(0f, 1f)] private float spatialBlend = 1.0f;
        [SerializeField, Min(0.5f)] private float characterMinDistance = 8.0f;
        [SerializeField, Min(1f)] private float characterMaxDistance = 35.0f;
        [SerializeField, Min(0.5f)] private float chakramMinDistance = 6.0f;
        [SerializeField, Min(1f)] private float chakramMaxDistance = 32.0f;
        [SerializeField, Min(0.5f)] private float impactMinDistance = 10.0f;
        [SerializeField, Min(1f)] private float impactMaxDistance = 45.0f;

        private AudioSource sfxSource;
        private AudioSource voiceSource;
        private AudioSource footstepSource;
        private AudioSource waterSource;
        private PlayerEntity cachedOwnerEntity;
        private bool ownerEntitySearched;
#if UNITY_EDITOR
        private bool editorClipsEnsured;
#endif
        private static Camera cachedAudioCamera;
        private float voicePlayingUntilTime;
        private int lastAttackGruntIndex = -1;
        private int lastWaterSplashIndex = -1;

        private bool IsLocalOwner()
        {
            if (cachedOwnerEntity == null && !ownerEntitySearched)
            {
                ownerEntitySearched = true;
                cachedOwnerEntity = GetComponent<PlayerEntity>();
            }
            return cachedOwnerEntity != null && cachedOwnerEntity.IsLocalPlayer;
        }

        private bool IsWithinPlayModeAudioRange(Vector3 worldPos, float maxDist)
        {
            if (!Application.isPlaying || IsLocalOwner())
                return true;

            Camera cam = cachedAudioCamera;
            if (cam == null || !cam.isActiveAndEnabled)
            {
                cam = Camera.main;
                cachedAudioCamera = cam;
            }
            if (cam == null)
                return true;

            float cullDist = maxDist + 5f;
            return (worldPos - cam.transform.position).sqrMagnitude <= cullDist * cullDist;
        }

        public AudioClip[] BasicAttackClips => basicAttackClips;
        public AudioClip Attack4Clip => attack4Clip;
        public AudioClip JumpAttackClip => jumpAttackClip;
        public AudioClip AttackHitClip => attackHitClip;
        public AudioClip[] AttackGruntClips => attackGruntClips;
        public AudioClip FootstepsClip => footstepsClip;
        public AudioClip JumpGruntClip => jumpGruntClip;
        public AudioClip[] DeathClips => deathClips;
        public AudioClip Spell1Clip => spell1Clip;
        public AudioClip Spell2Clip => spell2Clip;
        public AudioClip Spell2ChakramClip => spell2ChakramClip;
        public AudioClip Spell2HitClip => spell2HitClip;
        public AudioClip[] Spell2VoiceClips => spell2VoiceClips;
        public AudioClip Spell3TrailsClip => spell3TrailsClip;
        public AudioClip Spell3Clip => spell3Clip;
        public AudioClip Spell3HitClip => spell3HitClip;
        public AudioClip Spell3VoiceClip => spell3VoiceClip;
        public AudioClip WaterBigSplashClip => waterBigSplashClip;
        public AudioClip[] WaterSplashClips => waterSplashClips;

        public float AttackGruntVolume => attackGruntVolume;
        public float Spell2Volume => spell2Volume;
        public float FootstepMinSpeed => footstepMinSpeed;
        public float FootstepSlowInterval => footstepSlowInterval;
        public float FootstepFastInterval => footstepFastInterval;
        public float SwimStrokeSlowInterval => swimStrokeSlowInterval;
        public float SwimStrokeFastInterval => swimStrokeFastInterval;
        public float WaterBigSplashVolume => waterBigSplashVolume;
        public float WaterEnterSoftVolume => waterEnterSoftVolume;
        public float WaterExitVolume => waterExitVolume;
        public float SwimStrokeVolume => swimStrokeVolume;
        public float SwimTreadVolume => swimTreadVolume;
        public float WaterWadeVolume => waterWadeVolume;

        public float AttackGruntChance
        {
            get => attackGruntChance;
            set => attackGruntChance = Mathf.Clamp01(value);
        }

        public float Spell2VoiceChance
        {
            get => spell2VoiceChance;
            set => spell2VoiceChance = Mathf.Clamp01(value);
        }

        public float Spell3VoiceChance
        {
            get => spell3VoiceChance;
            set => spell3VoiceChance = Mathf.Clamp01(value);
        }

        public float Spell2ChakramRepeatInterval
        {
            get => spell2ChakramRepeatInterval;
            set => spell2ChakramRepeatInterval = Mathf.Max(0.05f, value);
        }

        public AudioSource SfxSource => sfxSource;
        public AudioSource VoiceSource => voiceSource;
        public AudioSource FootstepSource => footstepSource;
        public AudioSource WaterSource => waterSource;

        public event Action<HsinAudioEvent> AudioPlayed;

        /// <summary>Kích hoạt nạp dữ liệu âm thanh (loadInBackground) 1 lần cho mỗi prefab tướng trong giai đoạn loading.</summary>
        public static void PrewarmPrefabAudio(GameObject prefab)
        {
            if (prefab == null)
                return;

            HsinAudio audio = prefab.GetComponent<HsinAudio>();
            if (audio == null)
                audio = prefab.GetComponentInChildren<HsinAudio>(true);
            if (audio != null)
                audio.PreloadAudioClips();
        }

        private void Awake()
        {
            EnsureClipsInEditor();
            EnsureAudioSources();
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (!Application.isPlaying)
                EnsureClipsInEditor();
        }
#endif

        private void EnsureClipsIfNeededInEditMode()
        {
#if UNITY_EDITOR
            if (!Application.isPlaying && !editorClipsEnsured)
                EnsureClipsInEditor();
#endif
        }

        private void OnDisable()
        {
            if (voiceSource != null)
                voiceSource.Stop();
            voicePlayingUntilTime = 0f;
        }

        // ═════════════════════════ Public Playback API ═════════════════════════

        /// <summary>
        /// Phát âm thanh tấn công thường:
        /// - Trên không (Jump-Attack): phát jump-attack.
        /// - Animation Attack4: chỉ phát attack3.
        /// - Animation Attack1/2/3: chọn ngẫu nhiên attack1/2.
        /// - Kèm tỷ lệ phát ngẫu nhiên attack_grunt1..5.
        /// </summary>
        public void PlayBasicAttack(bool isJumpAttack, int attackIndex = 1)
        {
            EnsureClipsIfNeededInEditMode();
            EnsureAudioSources();

            if (isJumpAttack)
            {
                if (jumpAttackClip != null)
                {
                    PlayCharacterOneShot(jumpAttackClip, jumpAttackVolume, HsinAudioCategory.JumpAttack);
                }
            }
            else if (attackIndex == 4)
            {
                if (attack4Clip != null)
                {
                    PlayCharacterOneShot(attack4Clip, attackVolume, HsinAudioCategory.BasicAttack);
                }
            }
            else
            {
                int dummyLast = -1;
                AudioClip clip = PickRandomClip(basicAttackClips, ref dummyLast, avoidImmediateRepeat: false);
                if (clip != null)
                {
                    PlayCharacterOneShot(clip, attackVolume, HsinAudioCategory.BasicAttack);
                }
            }

            if (!isJumpAttack || playGruntOnJumpAttack)
            {
                TryPlayAttackGrunt();
            }
        }

        /// <summary>Phát âm thanh attack-hit tại mục tiêu bị trúng đòn đánh thường.</summary>
        public void PlayAttackHit(Vector3 targetWorldPosition, Transform followTarget = null)
        {
            EnsureClipsIfNeededInEditMode();
            if (attackHitClip == null)
                return;

            PlayWorldOneShot(
                attackHitClip,
                targetWorldPosition,
                attackHitVolume,
                impactMinDistance,
                impactMaxDistance,
                HsinAudioCategory.AttackHit,
                followTarget);
        }

        /// <summary>
        /// Tính chu kỳ phát bước chân (giây) dựa theo tốc độ di chuyển ngang (m/s).
        /// Di chuyển càng nhanh thì khoảng thời gian giữa 2 bước chân càng ngắn.
        /// </summary>
        public float ComputeFootstepInterval(float horizontalSpeed)
        {
            float speedNorm = ComputeFootstepSpeedNormalized(horizontalSpeed);
            return Mathf.Lerp(footstepSlowInterval, footstepFastInterval, speedNorm);
        }

        /// <summary>Phát âm thanh bước chân footsteps với pitch nhẹ tỷ lệ theo tốc độ di chuyển.</summary>
        public void PlayFootstep(float horizontalSpeed)
        {
            EnsureClipsIfNeededInEditMode();
            EnsureAudioSources();

            if (footstepsClip == null)
                return;

            float speedNorm = ComputeFootstepSpeedNormalized(horizontalSpeed);
            if (Application.isPlaying && footstepSource != null && isActiveAndEnabled && IsWithinPlayModeAudioRange(transform.position, characterMaxDistance))
            {
                float basePitch = Mathf.Lerp(0.92f, 1.15f, speedNorm);
                footstepSource.pitch = Mathf.Clamp(basePitch + UnityEngine.Random.Range(-0.03f, 0.03f), 0.75f, 1.35f);
                footstepSource.PlayOneShot(footstepsClip, Mathf.Clamp(footstepVolume, 0f, 2f));
            }

            NotifyPlayed(
                HsinAudioCategory.Footstep,
                footstepsClip,
                transform.position,
                footstepVolume,
                footstepSource != null ? footstepSource.gameObject : gameObject);
        }

        /// <summary>Phát âm thanh footsteps khi chạm đất sau khi nhảy/rơi.</summary>
        public void PlayLandingFootstep()
        {
            EnsureClipsIfNeededInEditMode();
            EnsureAudioSources();

            if (footstepsClip == null)
                return;

            if (Application.isPlaying && footstepSource != null && isActiveAndEnabled && IsWithinPlayModeAudioRange(transform.position, characterMaxDistance))
            {
                footstepSource.pitch = 0.96f;
                footstepSource.PlayOneShot(footstepsClip, Mathf.Clamp(landingFootstepVolume, 0f, 2f));
            }

            NotifyPlayed(
                HsinAudioCategory.LandingFootstep,
                footstepsClip,
                transform.position,
                landingFootstepVolume,
                footstepSource != null ? footstepSource.gameObject : gameObject);
        }

        /// <summary>Phát âm thanh jump-grunt khi nhân vật nhảy.</summary>
        public void PlayJumpGrunt()
        {
            EnsureClipsIfNeededInEditMode();
            EnsureAudioSources();

            if (jumpGruntClip == null)
                return;

            if (Application.isPlaying && voiceSource != null && isActiveAndEnabled && IsWithinPlayModeAudioRange(transform.position, characterMaxDistance))
            {
                voiceSource.PlayOneShot(jumpGruntClip, Mathf.Clamp(jumpGruntVolume, 0f, 2f));
            }

            NotifyPlayed(
                HsinAudioCategory.JumpGrunt,
                jumpGruntClip,
                transform.position,
                jumpGruntVolume,
                voiceSource != null ? voiceSource.gameObject : gameObject);
        }

        /// <summary>Phát ngẫu nhiên âm thanh death1/death2 khi nhân vật chết (không bị cắt nếu model bị xóa).</summary>
        public void PlayDeath()
        {
            EnsureClipsIfNeededInEditMode();
            EnsureAudioSources();

            int dummyLast = -1;
            AudioClip clip = PickRandomClip(deathClips, ref dummyLast, avoidImmediateRepeat: false);
            if (clip == null)
                return;

            if (voiceSource != null)
                voiceSource.Stop();
            voicePlayingUntilTime = 0f;

            PlayWorldOneShot(
                clip,
                transform.position + Vector3.up * 1.2f,
                deathVolume,
                characterMinDistance,
                characterMaxDistance,
                HsinAudioCategory.Death,
                null);
        }

        /// <summary>
        /// Phát âm thanh Spell1 ở frame cuối Spell1-Fox-Transform (Human)
        /// và ở frame cuối Spell1-Human-Transform (Fox).
        /// </summary>
        public void PlaySpell1Transform()
        {
            EnsureClipsIfNeededInEditMode();
            EnsureAudioSources();

            if (spell1Clip != null)
            {
                PlayCharacterOneShot(spell1Clip, spell1Volume, HsinAudioCategory.Spell1Transform);
            }
        }

        /// <summary>
        /// Phát âm thanh khi dùng chiêu E (Spell2): spell2 + tỷ lệ phát ngẫu nhiên spell2-voice1/2.
        /// </summary>
        public void PlaySpell2Cast()
        {
            EnsureClipsIfNeededInEditMode();
            EnsureAudioSources();

            if (spell2Clip != null)
            {
                PlayCharacterOneShot(spell2Clip, spell2Volume, HsinAudioCategory.Spell2Cast);
            }

            TryPlaySpell2Voice();
        }

        /// <summary>
        /// Gắn âm thanh spell2-chackram bám theo từng tia Spell2-magic,
        /// phát chồng liên tục không đợi hết clip mới lặp lại.
        /// </summary>
        public HsinContinuousOverlapAudio AttachSpell2ChakramAudio(GameObject projectileGo, int projectileIndex, int totalCount)
        {
            if (projectileGo == null)
                return null;

            EnsureClipsIfNeededInEditMode();
            if (spell2ChakramClip == null)
                return null;

            HsinSpell2MagicProjectile spell2Proj = projectileGo.GetComponent<HsinSpell2MagicProjectile>();
            HsinContinuousOverlapAudio overlap = spell2Proj != null
                ? spell2Proj.CachedOverlapAudio
                : projectileGo.GetComponent<HsinContinuousOverlapAudio>();

            // Khi bot dùng E trong PlayMode: chỉ phát âm thanh Chakram trên tia đầu tiên (tránh 9 bot x 5 tia = 45 AudioSource chồng nhau)
            // và bỏ qua nếu nằm ngoài tầm nghe 3D.
            if (Application.isPlaying && !IsLocalOwner())
            {
                if (projectileIndex > 0 || !IsWithinPlayModeAudioRange(projectileGo.transform.position, chakramMaxDistance))
                {
                    if (overlap != null) overlap.StopPlayback();
                    return null;
                }
            }

            if (overlap == null)
            {
                overlap = projectileGo.GetComponent<HsinContinuousOverlapAudio>();
                if (overlap == null)
                    overlap = projectileGo.AddComponent<HsinContinuousOverlapAudio>();
                if (spell2Proj != null)
                    spell2Proj.CachedOverlapAudio = overlap;
            }

            // Tạo độ lệch pitch rất nhẹ giữa 5 tia để âm thanh dày, xoáy và tự nhiên hơn thay vì trùng pha.
            float centered = totalCount > 1 ? ((float)projectileIndex / (totalCount - 1)) - 0.5f : 0f;
            float pitch = 1.0f + centered * 0.08f;

            overlap.ConfigureAndStart(
                spell2ChakramClip,
                spell2ChakramRepeatInterval,
                spell2ChakramVolume,
                pitch,
                spatialBlend,
                chakramMinDistance,
                chakramMaxDistance);

            NotifyPlayed(HsinAudioCategory.Spell2ChakramStart, spell2ChakramClip, projectileGo.transform.position, spell2ChakramVolume, projectileGo);
            return overlap;
        }

        /// <summary>Phát âm thanh spell2-hit tại mục tiêu khi trúng đạn Spell2.</summary>
        public void PlaySpell2Hit(Vector3 impactWorldPosition, Transform followTarget = null)
        {
            EnsureClipsIfNeededInEditMode();
            if (spell2HitClip == null)
                return;

            PlayWorldOneShot(
                spell2HitClip,
                impactWorldPosition,
                spell2HitVolume,
                impactMinDistance,
                impactMaxDistance,
                HsinAudioCategory.Spell2Hit,
                followTarget);
        }

        /// <summary>
        /// Phát âm thanh khi thi triển chiêu R (Spell3):
        /// phát spell3-trails tại vũ khí/nhân vật + tỷ lệ phát spell3-voice.
        /// </summary>
        public void PlaySpell3Cast(Transform weaponPropTransform = null)
        {
            EnsureClipsIfNeededInEditMode();
            EnsureAudioSources();

            if (spell3TrailsClip != null)
            {
                Vector3 pos = weaponPropTransform != null ? weaponPropTransform.position : transform.position;
                PlayWorldOneShot(
                    spell3TrailsClip,
                    pos,
                    spell3TrailsVolume,
                    characterMinDistance,
                    characterMaxDistance,
                    HsinAudioCategory.Spell3Trails,
                    weaponPropTransform != null ? weaponPropTransform : transform);
            }

            TryPlaySpell3Voice();
        }

        /// <summary>Phát âm thanh spell3 cùng lúc khi bắn đạn Spell3 ở frame 15.</summary>
        public void PlaySpell3Launch(Vector3 launchWorldPosition)
        {
            EnsureClipsIfNeededInEditMode();
            EnsureAudioSources();

            if (spell3Clip == null)
                return;

            PlayWorldOneShot(
                spell3Clip,
                launchWorldPosition,
                spell3Volume,
                characterMinDistance,
                characterMaxDistance,
                HsinAudioCategory.Spell3Launch,
                null);
        }

        /// <summary>Phát âm thanh spell3-hit tại đúng vị trí phát nổ của Spell3.</summary>
        public void PlaySpell3Hit(Vector3 explosionWorldPosition)
        {
            EnsureClipsIfNeededInEditMode();
            if (spell3HitClip == null)
                return;

            PlayWorldOneShot(
                spell3HitClip,
                explosionWorldPosition,
                spell3HitVolume,
                impactMinDistance,
                impactMaxDistance,
                HsinAudioCategory.Spell3Hit,
                null);
        }

        // ═════════════════════════ Water & Swimming Playback API ═════════════════════════

        /// <summary>
        /// Tính chu kỳ phát nhịp bơi (giây) tỷ lệ theo tốc độ bơi (Ctrl chậm -> thường -> Shift nhanh).
        /// </summary>
        public float ComputeSwimStrokeInterval(float currentSwimSpeed, float slowSpeed = 1.1f, float fastSpeed = 3.2f)
        {
            float span = Mathf.Max(0.25f, fastSpeed - slowSpeed);
            float t = Mathf.Clamp01((currentSwimSpeed - slowSpeed) / span);
            return Mathf.Lerp(swimStrokeSlowInterval, swimStrokeFastInterval, t);
        }

        /// <summary>Phát âm thanh rơi mạnh xuống nước (water_bigsplash) với âm lượng/pitch tỷ lệ theo lực rơi.</summary>
        public void PlayWaterBigSplash(Vector3 surfaceWorldPosition, float impactSpeed = 6.0f)
        {
            EnsureClipsIfNeededInEditMode();
            EnsureAudioSources();

            AudioClip clip = waterBigSplashClip != null
                ? waterBigSplashClip
                : PickRandomClip(waterSplashClips, ref lastWaterSplashIndex, avoidImmediateRepeat: true);
            if (clip == null)
                return;

            float intensity = Mathf.Clamp01((impactSpeed - 4.0f) / 10.0f);
            float volume = Mathf.Clamp(waterBigSplashVolume * Mathf.Lerp(0.88f, 1.15f, intensity), 0f, 2f);
            float pitch = Mathf.Clamp(Mathf.Lerp(1.00f, 0.86f, intensity) + UnityEngine.Random.Range(-0.03f, 0.03f), 0.75f, 1.25f);

            PlayWaterOneShot(clip, surfaceWorldPosition, volume, pitch, HsinAudioCategory.WaterBigSplash, useWorldEmitter: true);
        }

        /// <summary>Phát âm thanh xuống nước từ từ (bước/trượt chậm vào mặt nước).</summary>
        public void PlayWaterEnterSoft(Vector3 surfaceWorldPosition)
        {
            EnsureClipsIfNeededInEditMode();
            EnsureAudioSources();

            AudioClip clip = PickRandomClip(waterSplashClips, ref lastWaterSplashIndex, avoidImmediateRepeat: true);
            if (clip == null)
                return;

            float volume = Mathf.Clamp(waterEnterSoftVolume, 0f, 2f);
            float pitch = Mathf.Clamp(1.00f + UnityEngine.Random.Range(-0.06f, 0.06f), 0.80f, 1.25f);
            PlayWaterOneShot(clip, surfaceWorldPosition, volume, pitch, HsinAudioCategory.WaterEnterSoft, useWorldEmitter: true);
        }

        /// <summary>Phát âm thanh rời khỏi nước (bước lên bờ hoặc nhảy ra khỏi mặt nước).</summary>
        public void PlayWaterExit(Vector3 surfaceWorldPosition)
        {
            EnsureClipsIfNeededInEditMode();
            EnsureAudioSources();

            AudioClip clip = PickRandomClip(waterSplashClips, ref lastWaterSplashIndex, avoidImmediateRepeat: true);
            if (clip == null)
                return;

            float volume = Mathf.Clamp(waterExitVolume, 0f, 2f);
            float pitch = Mathf.Clamp(1.12f + UnityEngine.Random.Range(-0.05f, 0.06f), 0.85f, 1.35f);
            PlayWaterOneShot(clip, surfaceWorldPosition, volume, pitch, HsinAudioCategory.WaterExit, useWorldEmitter: true);
        }

        /// <summary>Phát âm thanh quạt tay bơi tỷ lệ theo tốc độ bơi (chậm / thường / nhanh).</summary>
        public void PlaySwimStroke(float currentSwimSpeed, float slowSpeed = 1.1f, float fastSpeed = 3.2f)
        {
            EnsureClipsIfNeededInEditMode();
            EnsureAudioSources();

            AudioClip clip = PickRandomClip(waterSplashClips, ref lastWaterSplashIndex, avoidImmediateRepeat: true);
            if (clip == null)
                return;

            float span = Mathf.Max(0.25f, fastSpeed - slowSpeed);
            float speedNorm = Mathf.Clamp01((currentSwimSpeed - slowSpeed) / span);
            float volume = Mathf.Clamp(swimStrokeVolume * Mathf.Lerp(0.85f, 1.20f, speedNorm), 0f, 2f);
            float pitch = Mathf.Clamp(Mathf.Lerp(0.92f, 1.14f, speedNorm) + UnityEngine.Random.Range(-0.04f, 0.04f), 0.80f, 1.30f);

            PlayWaterOneShot(clip, transform.position, volume, pitch, HsinAudioCategory.SwimStroke, useWorldEmitter: false);
        }

        /// <summary>Phát âm thanh gợn nước nhẹ khi đứng nước tại chỗ (Swim-Idle).</summary>
        public void PlaySwimTread()
        {
            EnsureClipsIfNeededInEditMode();
            EnsureAudioSources();

            AudioClip clip = PickRandomClip(waterSplashClips, ref lastWaterSplashIndex, avoidImmediateRepeat: true);
            if (clip == null)
                return;

            float volume = Mathf.Clamp(swimTreadVolume, 0f, 2f);
            float pitch = Mathf.Clamp(0.90f + UnityEngine.Random.Range(-0.05f, 0.05f), 0.75f, 1.15f);
            PlayWaterOneShot(clip, transform.position, volume, pitch, HsinAudioCategory.SwimTread, useWorldEmitter: false);
        }

        /// <summary>Phát âm thanh lội nước khi đi/chạy ở vùng nước nông.</summary>
        public void PlayWaterWade(float horizontalSpeed)
        {
            EnsureClipsIfNeededInEditMode();
            EnsureAudioSources();

            AudioClip clip = PickRandomClip(waterSplashClips, ref lastWaterSplashIndex, avoidImmediateRepeat: true);
            if (clip == null)
                return;

            float speedNorm = ComputeFootstepSpeedNormalized(horizontalSpeed);
            float volume = Mathf.Clamp(waterWadeVolume * Mathf.Lerp(0.82f, 1.15f, speedNorm), 0f, 2f);
            float pitch = Mathf.Clamp(Mathf.Lerp(0.98f, 1.16f, speedNorm) + UnityEngine.Random.Range(-0.04f, 0.04f), 0.80f, 1.35f);
            PlayWaterOneShot(clip, transform.position, volume, pitch, HsinAudioCategory.WaterWade, useWorldEmitter: false);
        }

        private void PlayWaterOneShot(
            AudioClip clip,
            Vector3 worldPos,
            float volume,
            float pitch,
            HsinAudioCategory category,
            bool useWorldEmitter)
        {
            if (clip == null)
                return;

            float clampedVol = Mathf.Clamp(volume, 0f, 2f);
            GameObject sourceObj = waterSource != null ? waterSource.gameObject : gameObject;

            if (Application.isPlaying && isActiveAndEnabled && IsWithinPlayModeAudioRange(worldPos, characterMaxDistance))
            {
                if (useWorldEmitter)
                {
                    GameObject emitter = HsinWorldAudioPool.Play(
                        clip,
                        worldPos,
                        clampedVol,
                        spatialBlend,
                        characterMinDistance,
                        characterMaxDistance,
                        null,
                        pitch);
                    if (emitter != null)
                        sourceObj = emitter;
                }
                else if (waterSource != null)
                {
                    waterSource.pitch = pitch;
                    waterSource.volume = 1f;
                    waterSource.PlayOneShot(clip, clampedVol);
                }
            }

            NotifyPlayed(category, clip, worldPos, clampedVol, sourceObj);
        }

        // ═════════════════════════ Voice / Random Helpers ═════════════════════════

        private float ComputeFootstepSpeedNormalized(float horizontalSpeed)
        {
            float span = Mathf.Max(0.5f, footstepReferenceFastSpeed - footstepMinSpeed);
            return Mathf.Clamp01((horizontalSpeed - footstepMinSpeed) / span);
        }

        private void TryPlayAttackGrunt()
        {
            if (attackGruntChance <= 0f)
                return;
            if (attackGruntChance < 1f && UnityEngine.Random.value >= attackGruntChance)
                return;

            AudioClip grunt = PickRandomClip(attackGruntClips, ref lastAttackGruntIndex, avoidImmediateRepeat: true);
            if (grunt == null)
                return;

            // Không để tiếng rên đánh thường cắt ngang câu thoại kỹ năng hoặc chồng giọng lên nhau.
            if (Application.isPlaying && Time.unscaledTime < voicePlayingUntilTime)
                return;

            PlayVoiceClip(grunt, attackGruntVolume, HsinAudioCategory.AttackGrunt);
        }

        private void TryPlaySpell2Voice()
        {
            if (spell2VoiceChance <= 0f)
                return;
            if (spell2VoiceChance < 1f && UnityEngine.Random.value >= spell2VoiceChance)
                return;

            int dummyLast = -1;
            AudioClip voice = PickRandomClip(spell2VoiceClips, ref dummyLast, avoidImmediateRepeat: false);
            if (voice == null)
                return;

            PlayVoiceClip(voice, spell2VoiceVolume, HsinAudioCategory.Spell2Voice);
        }

        private void TryPlaySpell3Voice()
        {
            if (spell3VoiceClip == null || spell3VoiceChance <= 0f)
                return;
            if (spell3VoiceChance < 1f && UnityEngine.Random.value >= spell3VoiceChance)
                return;

            PlayVoiceClip(spell3VoiceClip, spell3VoiceVolume, HsinAudioCategory.Spell3Voice);
        }

        private void PlayVoiceClip(AudioClip clip, float volume, HsinAudioCategory category)
        {
            if (clip == null)
                return;

            EnsureAudioSources();

            float clampedVol = Mathf.Clamp(volume, 0f, 2f);
            if (Application.isPlaying && voiceSource != null && isActiveAndEnabled && IsWithinPlayModeAudioRange(transform.position, characterMaxDistance))
            {
                voiceSource.Stop();
                voiceSource.volume = 1f;
                // Dùng PlayOneShot để hỗ trợ khuếch đại > 1.0 (VD: +25% cho attack_grunt) thay vì bị AudioSource.volume giới hạn ở 1.0.
                voiceSource.PlayOneShot(clip, clampedVol);
                voicePlayingUntilTime = Time.unscaledTime + Mathf.Max(0.1f, clip.length);
            }

            NotifyPlayed(category, clip, transform.position, clampedVol, voiceSource != null ? voiceSource.gameObject : gameObject);
        }

        private void PlayCharacterOneShot(AudioClip clip, float volume, HsinAudioCategory category)
        {
            if (clip == null)
                return;

            EnsureAudioSources();
            float clampedVol = Mathf.Clamp(volume, 0f, 2f);
            if (Application.isPlaying && sfxSource != null && isActiveAndEnabled && IsWithinPlayModeAudioRange(transform.position, characterMaxDistance))
            {
                sfxSource.volume = 1f;
                sfxSource.PlayOneShot(clip, clampedVol);
            }

            NotifyPlayed(category, clip, transform.position, clampedVol, sfxSource != null ? sfxSource.gameObject : gameObject);
        }

        private void PlayWorldOneShot(
            AudioClip clip,
            Vector3 worldPos,
            float volume,
            float minDist,
            float maxDist,
            HsinAudioCategory category,
            Transform followTarget)
        {
            if (clip == null)
                return;

            float clampedVol = Mathf.Clamp(volume, 0f, 2f);
            GameObject emitter = null;
            if (Application.isPlaying && IsWithinPlayModeAudioRange(worldPos, maxDist))
            {
                emitter = HsinWorldAudioPool.Play(
                    clip,
                    worldPos,
                    clampedVol,
                    spatialBlend,
                    minDist,
                    maxDist,
                    followTarget);
            }

            NotifyPlayed(category, clip, worldPos, clampedVol, emitter != null ? emitter : gameObject);
        }

        private void NotifyPlayed(HsinAudioCategory category, AudioClip clip, Vector3 worldPos, float volume, GameObject sourceObject)
        {
            AudioPlayed?.Invoke(new HsinAudioEvent(category, clip, worldPos, volume, sourceObject));
        }

        private static AudioClip PickRandomClip(AudioClip[] clips, ref int lastIndex, bool avoidImmediateRepeat)
        {
            if (clips == null || clips.Length == 0)
                return null;

            int validCount = 0;
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i] != null)
                    validCount++;
            }
            if (validCount == 0)
                return null;

            if (validCount == 1)
            {
                for (int i = 0; i < clips.Length; i++)
                {
                    if (clips[i] != null)
                    {
                        lastIndex = i;
                        return clips[i];
                    }
                }
            }

            bool skipLast = avoidImmediateRepeat && validCount >= 3 && lastIndex >= 0 && lastIndex < clips.Length && clips[lastIndex] != null;
            int poolSize = skipLast ? validCount - 1 : validCount;
            int pick = UnityEngine.Random.Range(0, poolSize);

            int seen = 0;
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i] == null)
                    continue;
                if (skipLast && i == lastIndex)
                    continue;
                if (seen == pick)
                {
                    lastIndex = i;
                    return clips[i];
                }
                seen++;
            }

            return clips[0];
        }

        // ═════════════════════════ AudioSource Setup & Editor Fallback ═════════════════════════

        private void EnsureAudioSources()
        {
            if (sfxSource == null)
            {
                Transform child = transform.Find("Hsin_SfxAudio");
                if (child != null)
                    sfxSource = child.GetComponent<AudioSource>();

                if (sfxSource == null)
                {
                    var go = new GameObject("Hsin_SfxAudio");
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = new Vector3(0f, 1.2f, 0f);
                    sfxSource = go.AddComponent<AudioSource>();
                }
                Configure3DSource(sfxSource, spatialBlend, characterMinDistance, characterMaxDistance, loop: false);
            }

            if (voiceSource == null)
            {
                Transform child = transform.Find("Hsin_VoiceAudio");
                if (child != null)
                    voiceSource = child.GetComponent<AudioSource>();

                if (voiceSource == null)
                {
                    var go = new GameObject("Hsin_VoiceAudio");
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = new Vector3(0f, 1.45f, 0f);
                    voiceSource = go.AddComponent<AudioSource>();
                }
                Configure3DSource(voiceSource, spatialBlend, characterMinDistance, characterMaxDistance, loop: false);
            }

            if (footstepSource == null)
            {
                Transform child = transform.Find("Hsin_FootstepAudio");
                if (child != null)
                    footstepSource = child.GetComponent<AudioSource>();

                if (footstepSource == null)
                {
                    var go = new GameObject("Hsin_FootstepAudio");
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = new Vector3(0f, 0.1f, 0f);
                    footstepSource = go.AddComponent<AudioSource>();
                }
                Configure3DSource(footstepSource, spatialBlend, characterMinDistance, characterMaxDistance, loop: false);
            }

            if (waterSource == null)
            {
                Transform child = transform.Find("Hsin_WaterAudio");
                if (child != null)
                    waterSource = child.GetComponent<AudioSource>();

                if (waterSource == null)
                {
                    var go = new GameObject("Hsin_WaterAudio");
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = new Vector3(0f, 0.4f, 0f);
                    waterSource = go.AddComponent<AudioSource>();
                }
                Configure3DSource(waterSource, spatialBlend, characterMinDistance, characterMaxDistance, loop: false);
            }
        }

        internal static void Configure3DSource(AudioSource src, float blend, float minDist, float maxDist, bool loop)
        {
            if (src == null) return;
            src.playOnAwake = false;
            src.loop = loop;
            src.spatialBlend = Mathf.Clamp01(blend);
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.minDistance = Mathf.Max(0.5f, minDist);
            src.maxDistance = Mathf.Max(src.minDistance + 1f, maxDist);
            src.dopplerLevel = 0f;
            src.volume = 1f;
            src.pitch = 1f;
        }

        private void PreloadAudioClips()
        {
            if (!Application.isPlaying)
                return;

            PreloadArray(basicAttackClips);
            PreloadClip(attack4Clip);
            PreloadClip(jumpAttackClip);
            PreloadClip(attackHitClip);
            PreloadArray(attackGruntClips);
            PreloadClip(footstepsClip);
            PreloadClip(jumpGruntClip);
            PreloadArray(deathClips);
            PreloadClip(spell1Clip);
            PreloadClip(spell2Clip);
            PreloadClip(spell2ChakramClip);
            PreloadClip(spell2HitClip);
            PreloadArray(spell2VoiceClips);
            PreloadClip(spell3TrailsClip);
            PreloadClip(spell3Clip);
            PreloadClip(spell3HitClip);
            PreloadClip(spell3VoiceClip);
            PreloadClip(waterBigSplashClip);
            PreloadArray(waterSplashClips);
        }

        private static void PreloadArray(AudioClip[] clips)
        {
            if (clips == null) return;
            for (int i = 0; i < clips.Length; i++)
                PreloadClip(clips[i]);
        }

        private static void PreloadClip(AudioClip clip)
        {
            if (clip != null && clip.loadState == AudioDataLoadState.Unloaded)
                clip.LoadAudioData();
        }

        public void EnsureClipsInEditor()
        {
#if UNITY_EDITOR
            editorClipsEnsured = true;
            EnsureClipArrayInEditor(ref basicAttackClips, BasicAttack123ClipFiles);
            if (attack4Clip == null)
                attack4Clip = LoadSoundInEditor(Attack4ClipFile);
            if (jumpAttackClip == null)
                jumpAttackClip = LoadSoundInEditor(JumpAttackClipFile);
            if (attackHitClip == null)
                attackHitClip = LoadSoundInEditor(AttackHitClipFile);
            EnsureClipArrayInEditor(ref attackGruntClips, AttackGruntClipFiles);

            if (footstepsClip == null)
                footstepsClip = LoadSoundInEditor(FootstepsClipFile);
            if (jumpGruntClip == null)
                jumpGruntClip = LoadSoundInEditor(JumpGruntClipFile);
            EnsureClipArrayInEditor(ref deathClips, DeathClipFiles);

            if (spell1Clip == null)
                spell1Clip = LoadSoundInEditor(Spell1ClipFile);

            if (spell2Clip == null)
                spell2Clip = LoadSoundInEditor(Spell2ClipFile);
            if (spell2ChakramClip == null)
                spell2ChakramClip = LoadSoundInEditor(Spell2ChakramClipFile);
            if (spell2HitClip == null)
                spell2HitClip = LoadSoundInEditor(Spell2HitClipFile);
            EnsureClipArrayInEditor(ref spell2VoiceClips, Spell2VoiceClipFiles);

            if (spell3TrailsClip == null)
                spell3TrailsClip = LoadSoundInEditor(Spell3TrailsClipFile);
            if (spell3Clip == null)
                spell3Clip = LoadSoundInEditor(Spell3ClipFile);
            if (spell3HitClip == null)
                spell3HitClip = LoadSoundInEditor(Spell3HitClipFile);
            if (spell3VoiceClip == null)
                spell3VoiceClip = LoadSoundInEditor(Spell3VoiceClipFile);

            if (waterBigSplashClip == null)
                waterBigSplashClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(WaterBigSplashClipPath);
            EnsureClipArrayByPathInEditor(ref waterSplashClips, WaterSplashClipPaths);
#endif
        }

#if UNITY_EDITOR
        private static void EnsureClipArrayByPathInEditor(ref AudioClip[] array, string[] assetPaths)
        {
            if (array == null || array.Length != assetPaths.Length)
                Array.Resize(ref array, assetPaths.Length);

            for (int i = 0; i < assetPaths.Length; i++)
            {
                if (array[i] == null)
                    array[i] = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(assetPaths[i]);
            }
        }
        private static void EnsureClipArrayInEditor(ref AudioClip[] array, string[] fileNames)
        {
            if (array == null || array.Length != fileNames.Length)
                Array.Resize(ref array, fileNames.Length);

            for (int i = 0; i < fileNames.Length; i++)
            {
                if (array[i] == null)
                    array[i] = LoadSoundInEditor(fileNames[i]);
            }
        }

        private static AudioClip LoadSoundInEditor(string fileName)
        {
            return UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(SoundsFolder + fileName);
        }
#endif
    }

    /// <summary>
    /// Gắn lên từng tia đạn Spell2-magic để phát âm thanh spell2-chackram bám theo đường bay của đạn
    /// và phát chồng liên tục theo chu kỳ ngắn hơn độ dài clip (không đợi phát hết mới lặp lại).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HsinContinuousOverlapAudio : MonoBehaviour
    {
        private AudioSource source;
        private AudioClip clip;
        private float repeatInterval = 0.18f;
        private float volume = 0.45f;
        private float timer;
        private bool active;
        private bool stopped;
        private int triggerCount;

        public AudioSource Source => source;
        public AudioClip Clip => clip;
        public float EffectiveRepeatInterval => repeatInterval;
        public bool IsActive => active && !stopped;
        public bool IsStopped => stopped;
        public int TriggerCount => triggerCount;

        public void ConfigureAndStart(
            AudioClip audioClip,
            float requestedRepeatInterval,
            float playVolume,
            float pitch,
            float spatialBlend,
            float minDistance,
            float maxDistance)
        {
            clip = audioClip;
            volume = Mathf.Clamp(playVolume, 0f, 2f);

            float maxAllowedInterval = (clip != null && clip.length > 0.08f)
                ? Mathf.Max(0.05f, clip.length * 0.80f)
                : 0.18f;
            repeatInterval = Mathf.Clamp(requestedRepeatInterval, 0.05f, maxAllowedInterval);

            if (source == null)
                source = GetComponent<AudioSource>();
            if (source == null)
                source = gameObject.AddComponent<AudioSource>();

            HsinAudio.Configure3DSource(source, spatialBlend, minDistance, maxDistance, loop: true);
            source.clip = clip;
            source.pitch = Mathf.Clamp(pitch, 0.5f, 2f);

            timer = 0f;
            triggerCount = 0;
            stopped = false;
            active = clip != null;

            if (active)
            {
                TriggerOverlapPlay();
            }
        }

        private void Update()
        {
            if (!active || stopped)
                return;

            Step(Time.deltaTime);
        }

        /// <summary>Cập nhật bộ đếm phát chồng (hỗ trợ cả PlayMode và EditMode test).</summary>
        public void Step(float deltaTime)
        {
            if (!active || stopped || clip == null)
                return;

            float dt = Mathf.Max(0f, deltaTime);
            if (dt <= 0f)
                return;

            timer += dt;
            while (timer >= repeatInterval)
            {
                timer -= repeatInterval;
                TriggerOverlapPlay();
            }
        }

        public void StopPlayback()
        {
            if (stopped)
                return;

            stopped = true;
            active = false;
            if (source != null)
            {
                source.Stop();
            }
        }

        private void OnDisable()
        {
            StopPlayback();
        }

        private void OnDestroy()
        {
            StopPlayback();
        }

        private void TriggerOverlapPlay()
        {
            if (clip == null)
                return;

            triggerCount++;
            if (Application.isPlaying && source != null && source.enabled && gameObject.activeInHierarchy)
            {
                source.PlayOneShot(clip, volume);
            }
        }
    }

    /// <summary>
    /// Pool nhẹ cho các âm thanh 3D one-shot ở world space (attack-hit, death, spell2-hit, spell3-hit, spell3-trails, spell3),
    /// giúp tái sử dụng AudioSource không phát sinh GC/Instantiate mỗi lần trúng chiêu và không bị cắt tiếng
    /// khi mục tiêu hoặc đạn bị hủy.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    internal sealed class HsinWorldAudioPool : MonoBehaviour
    {
        private const int MaxPooledEmitters = 24;
        private const int MaxActiveEmitters = 16;

        private sealed class Emitter
        {
            public GameObject Go;
            public AudioSource Source;
            public HsinTransformFollower Follower;
            public float ReleaseTime;
        }

        private static HsinWorldAudioPool instance;
        private readonly Stack<Emitter> freeEmitters = new Stack<Emitter>(8);
        private readonly List<Emitter> activeEmitters = new List<Emitter>(12);

        private static HsinWorldAudioPool EnsureInstance()
        {
            if (instance == null && Application.isPlaying)
            {
                var go = new GameObject("[HsinWorldAudioPool]");
                instance = go.AddComponent<HsinWorldAudioPool>();
            }
            return instance;
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;
        }

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;
        }

        public static GameObject Play(
            AudioClip clip,
            Vector3 worldPos,
            float volume,
            float spatialBlend,
            float minDist,
            float maxDist,
            Transform followTarget,
            float pitch = 1f)
        {
            if (clip == null || !Application.isPlaying)
                return null;

            HsinWorldAudioPool pool = EnsureInstance();
            return pool != null ? pool.PlayInternal(clip, worldPos, volume, spatialBlend, minDist, maxDist, followTarget, pitch) : null;
        }

        private GameObject PlayInternal(
            AudioClip clip,
            Vector3 worldPos,
            float volume,
            float spatialBlend,
            float minDist,
            float maxDist,
            Transform followTarget,
            float pitch)
        {
            if (activeEmitters.Count >= MaxActiveEmitters)
                return null;

            Emitter emitter = Acquire();
            emitter.Go.transform.position = worldPos;
            emitter.Go.SetActive(true);

            if (followTarget != null)
            {
                emitter.Follower.enabled = true;
                emitter.Follower.Follow(followTarget, followRotation: false);
            }
            else
            {
                emitter.Follower.ClearTarget();
                emitter.Follower.enabled = false;
            }

            HsinAudio.Configure3DSource(emitter.Source, spatialBlend, minDist, maxDist, loop: false);
            emitter.Source.pitch = Mathf.Clamp(pitch, 0.5f, 2f);
            emitter.Source.volume = 1f;
            emitter.Source.PlayOneShot(clip, Mathf.Clamp(volume, 0f, 2f));

            emitter.ReleaseTime = Time.unscaledTime + Mathf.Max(0.15f, clip.length) + 0.1f;
            activeEmitters.Add(emitter);
            return emitter.Go;
        }

        private Emitter Acquire()
        {
            while (freeEmitters.Count > 0)
            {
                Emitter e = freeEmitters.Pop();
                if (e != null && e.Go != null && e.Source != null)
                    return e;
            }

            var go = new GameObject("HsinWorldAudioEmitter");
            go.transform.SetParent(transform, false);
            var src = go.AddComponent<AudioSource>();
            var follower = go.AddComponent<HsinTransformFollower>();
            follower.enabled = false;
            go.SetActive(false);

            return new Emitter
            {
                Go = go,
                Source = src,
                Follower = follower
            };
        }

        private void Update()
        {
            if (activeEmitters.Count == 0)
                return;

            float now = Time.unscaledTime;
            for (int i = activeEmitters.Count - 1; i >= 0; i--)
            {
                Emitter e = activeEmitters[i];
                if (e == null || e.Go == null || e.Source == null)
                {
                    activeEmitters.RemoveAt(i);
                    continue;
                }

                if (now < e.ReleaseTime)
                    continue;

                activeEmitters.RemoveAt(i);
                e.Source.Stop();
                e.Source.clip = null;
                e.Follower.ClearTarget();
                e.Follower.enabled = false;
                e.Go.SetActive(false);

                if (freeEmitters.Count < MaxPooledEmitters)
                    freeEmitters.Push(e);
                else
                    Destroy(e.Go);
            }
        }
    }
}
