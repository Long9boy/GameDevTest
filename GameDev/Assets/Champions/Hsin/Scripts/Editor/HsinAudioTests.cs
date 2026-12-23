using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Game.Champions.Hsin;
using Game.Champions.Hsin.EditorTools;
using Game.Entity.Player;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Game.Champions.Hsin.EditorTests
{
    /// <summary>
    /// Kiểm tra toàn bộ hệ thống âm thanh & hành vi liên quan của tướng Hsin:
    /// - Âm lượng +25% cho attack_grunt1..5 (1.125) và spell2 (1.25).
    /// - Attack4 chỉ phát attack3; Attack1/2/3 phát ngẫu nhiên attack1/2; Jump-Attack phát jump-attack;
    ///   mục tiêu bị tấn công bằng đòn đánh thường phát attack-hit; tỷ lệ attack_grunt1..5.
    /// - Di chuyển phát footsteps với tốc độ phát tỷ lệ tốc độ di chuyển; nhảy phát jump-grunt; chạm đất phát footsteps.
    /// - Khi chết phát animation Death, giữ frame cuối 3 giây rồi xóa model và phát âm thanh death1/2.
    /// - Chiêu Q (Spell1), Chiêu E (Spell2 + 5 tia chakram chồng liên tục + hit + voice), Chiêu R (Spell3).
    /// </summary>
    [InitializeOnLoad]
    [TestFixture]
    public static class HsinAudioTests
    {
        private const string HsinPrefabPath      = "Assets/Champions/Hsin/Hsin.prefab";
        private const string HumanControllerPath = "Assets/Champions/Hsin/Hsin_AnimatorController.controller";
        private const string FlagPath            = "Temp/run_hsin_audio_verify.flag";
        private const string LogPath             = "Logs/HsinAudioVerification.log";

        static HsinAudioTests()
        {
            if (File.Exists(FlagPath))
            {
                EditorApplication.delayCall += RunFlagTriggeredVerification;
            }
        }

        private static void RunFlagTriggeredVerification()
        {
            if (!File.Exists(FlagPath)) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += RunFlagTriggeredVerification;
                return;
            }
            if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                EditorApplication.playModeStateChanged += OnPlayModeChanged;
                return;
            }

            try { File.Delete(FlagPath); } catch { }

            RunAllChecksToLog();
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                EditorApplication.delayCall += RunFlagTriggeredVerification;
            }
        }

        [MenuItem("Tools/Hsin/Run Audio Verification")]
        public static void RunAllChecksToLog()
        {
            var sb = new StringBuilder();
            int passed = 0;
            int failed = 0;

            void RunCase(string caseName, Action action)
            {
                try
                {
                    action();
                    passed++;
                    sb.AppendLine($"[PASS] {caseName}");
                }
                catch (Exception ex)
                {
                    failed++;
                    sb.AppendLine($"[FAIL] {caseName}: {ex}");
                }
            }

            sb.AppendLine("=== Hsin Audio Verification ===");
            sb.AppendLine($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

            RunCase(nameof(Test_HsinPrefab_HasHsinAudioAllClipsAndBoostedVolumes), Test_HsinPrefab_HasHsinAudioAllClipsAndBoostedVolumes);
            RunCase(nameof(Test_BasicAttack_Attack4PlaysAttack3_Attack123PlayRandomAttack12_AttackHit_AndGrunts), Test_BasicAttack_Attack4PlaysAttack3_Attack123PlayRandomAttack12_AttackHit_AndGrunts);
            RunCase(nameof(Test_MovementFootstepsSpeedScaled_JumpGrunt_AndLandingFootsteps), Test_MovementFootstepsSpeedScaled_JumpGrunt_AndLandingFootsteps);
            RunCase(nameof(Test_Death_PlaysDeathAnimation_HoldsLastFrame3Seconds_DeletesModel_AndPlaysDeathSound), Test_Death_PlaysDeathAnimation_HoldsLastFrame3Seconds_DeletesModel_AndPlaysDeathSound);
            RunCase(nameof(Test_Spell1_Q_PlaysSpell1AtFinalFrameOfHumanFoxTransformAndFoxHumanTransform), Test_Spell1_Q_PlaysSpell1AtFinalFrameOfHumanFoxTransformAndFoxHumanTransform);
            RunCase(nameof(Test_Spell2_E_PlaysSpell2_ContinuousOverlappingChakramsOn5Projectiles_Hit_AndProbabilisticVoice), Test_Spell2_E_PlaysSpell2_ContinuousOverlappingChakramsOn5Projectiles_Hit_AndProbabilisticVoice);
            RunCase(nameof(Test_Spell3_R_PlaysTrailsOnCast_Spell3OnLaunchFrame15_HitAtExplosion_AndProbabilisticVoice), Test_Spell3_R_PlaysTrailsOnCast_Spell3OnLaunchFrame15_HitAtExplosion_AndProbabilisticVoice);
            RunCase(nameof(Test_WaterAudio_HeavyPlunge_GentleEnterAndExit_Wading_AndSpeedScaledSwimming), Test_WaterAudio_HeavyPlunge_GentleEnterAndExit_Wading_AndSpeedScaledSwimming);

            sb.AppendLine($"Summary: passed={passed}, failed={failed}");

            string dir = Path.GetDirectoryName(LogPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(LogPath, sb.ToString());

            if (failed > 0)
                Debug.LogError(sb.ToString());
            else
                Debug.Log(sb.ToString());
        }

        [Test]
        public static void Test_HsinPrefab_HasHsinAudioAllClipsAndBoostedVolumes()
        {
            HsinSkillSetupTool.ApplyAll();

            var hsinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
            Assert.NotNull(hsinPrefab, $"Missing {HsinPrefabPath}");

            var audio = hsinPrefab.GetComponent<HsinAudio>();
            Assert.NotNull(audio, "Hsin.prefab must have HsinAudio component.");

            var movement = hsinPrefab.GetComponent<HsinMovement>();
            Assert.NotNull(movement, "Hsin.prefab missing HsinMovement.");
            Assert.AreSame(audio, movement.hsinAudio, "HsinMovement.hsinAudio must reference HsinAudio on Hsin.prefab.");
            Assert.AreEqual(3.0f, movement.deathHoldDuration, 0.001f, "deathHoldDuration on Hsin.prefab must be 3 seconds.");

            var combat = hsinPrefab.GetComponent<HsinCombat>();
            Assert.NotNull(combat, "Hsin.prefab missing HsinCombat.");
            var soCombat = new SerializedObject(combat);
            var audioProp = soCombat.FindProperty("hsinAudio");
            Assert.NotNull(audioProp);
            Assert.AreSame(audio, audioProp.objectReferenceValue, "HsinCombat.hsinAudio must reference HsinAudio on Hsin.prefab.");

            // +25% volume cho attack_grunt1..5 (0.90 -> 1.125) và spell2 (1.00 -> 1.25)
            Assert.AreEqual(1.125f, audio.AttackGruntVolume, 0.001f, "attackGruntVolume must be increased by 25% to 1.125.");
            Assert.AreEqual(1.25f, audio.Spell2Volume, 0.001f, "spell2Volume must be increased by 25% to 1.25.");

            // Attack1/2/3 -> attack1, attack2; Attack4 -> attack3
            Assert.NotNull(audio.BasicAttackClips);
            Assert.AreEqual(2, audio.BasicAttackClips.Length);
            Assert.AreEqual("attack1", audio.BasicAttackClips[0]?.name);
            Assert.AreEqual("attack2", audio.BasicAttackClips[1]?.name);
            Assert.AreEqual("attack3", audio.Attack4Clip?.name);

            Assert.AreEqual("jump-attack", audio.JumpAttackClip?.name);
            Assert.AreEqual("attack-hit", audio.AttackHitClip?.name);

            Assert.NotNull(audio.AttackGruntClips);
            Assert.AreEqual(5, audio.AttackGruntClips.Length);
            for (int i = 0; i < 5; i++)
                Assert.AreEqual($"attack_grunt{i + 1}", audio.AttackGruntClips[i]?.name);

            Assert.AreEqual("footsteps", audio.FootstepsClip?.name);
            Assert.AreEqual("jump-grunt", audio.JumpGruntClip?.name);
            Assert.NotNull(audio.DeathClips);
            Assert.AreEqual(2, audio.DeathClips.Length);
            Assert.AreEqual("death1", audio.DeathClips[0]?.name);
            Assert.AreEqual("death2", audio.DeathClips[1]?.name);

            Assert.AreEqual("Spell1", audio.Spell1Clip?.name);
            Assert.AreEqual("spell2", audio.Spell2Clip?.name);
            Assert.AreEqual("spell2-chackram", audio.Spell2ChakramClip?.name);
            Assert.AreEqual("spell2-hit", audio.Spell2HitClip?.name);

            Assert.NotNull(audio.Spell2VoiceClips);
            Assert.AreEqual(2, audio.Spell2VoiceClips.Length);
            Assert.AreEqual("spell2-voice1", audio.Spell2VoiceClips[0]?.name);
            Assert.AreEqual("spell2-voice2", audio.Spell2VoiceClips[1]?.name);

            Assert.AreEqual("spell3-trails", audio.Spell3TrailsClip?.name);
            Assert.AreEqual("spell3", audio.Spell3Clip?.name);
            Assert.AreEqual("spell3-hit", audio.Spell3HitClip?.name);
            Assert.AreEqual("spell3-voice", audio.Spell3VoiceClip?.name);

            // Kiểm tra âm thanh mặt nước & bơi đã được gán trên HsinAudio và HsinWaterInteraction của Hsin.prefab
            Assert.AreEqual("water_bigsplash", audio.WaterBigSplashClip?.name);
            Assert.NotNull(audio.WaterSplashClips);
            Assert.AreEqual(3, audio.WaterSplashClips.Length);
            Assert.AreEqual("water_splash01", audio.WaterSplashClips[0]?.name);
            Assert.AreEqual("water_splash02", audio.WaterSplashClips[1]?.name);
            Assert.AreEqual("water_splash03", audio.WaterSplashClips[2]?.name);

            var waterInteraction = hsinPrefab.GetComponent<HsinWaterInteraction>();
            Assert.NotNull(waterInteraction, "Hsin.prefab must have HsinWaterInteraction component wired for builds.");
            Assert.AreSame(audio, waterInteraction.hsinAudio, "HsinWaterInteraction.hsinAudio must reference HsinAudio on Hsin.prefab.");
            Assert.AreEqual("water_bigsplash", waterInteraction.bigSplashSound?.name);
            Assert.NotNull(waterInteraction.normalSplashSounds);
            Assert.AreEqual(3, waterInteraction.normalSplashSounds.Length);
            Assert.NotNull(waterInteraction.swimStrokeSounds);
            Assert.AreEqual(3, waterInteraction.swimStrokeSounds.Length);

            // Kiểm tra Death animation clip không loop để giữ nguyên frame cuối
            var humanCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(HumanControllerPath);
            Assert.NotNull(humanCtrl);
            AnimatorState deathState = null;
            foreach (var cs in humanCtrl.layers[0].stateMachine.states)
            {
                if (cs.state.name == "Death") { deathState = cs.state; break; }
            }
            Assert.NotNull(deathState, "Hsin_AnimatorController missing Death state.");
            var deathClip = deathState.motion as AnimationClip;
            Assert.NotNull(deathClip, "Death state must have valid AnimationClip.");
            Assert.IsFalse(deathClip.isLooping, "Death clip must NOT loop so it holds on last frame.");
        }

        [Test]
        public static void Test_BasicAttack_Attack4PlaysAttack3_Attack123PlayRandomAttack12_AttackHit_AndGrunts()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var movement = InstantiateRealHsin(Vector3.zero, cleanup, out _, out _, out var audio);
                Assert.Greater(audio.AttackGruntChance, 0f, "Default AttackGruntChance must be > 0.");
                Assert.Less(audio.AttackGruntChance, 1f, "Default AttackGruntChance must be < 1 (probabilistic).");

                var events = new List<HsinAudioEvent>();
                audio.AudioPlayed += e => events.Add(e);
                movement.BasicAttackHitVfxSpawned += (fx, _) => { if (fx != null) cleanup.Add(fx); };

                // 1. Combo tuần tự 1 -> 2 -> 3 -> 4 lặp lại:
                //    - Attack1/2/3 CHỈ phát ngẫu nhiên attack1/attack2 (KHÔNG phát attack3)
                //    - Attack4 CHỈ phát attack3 (KHÔNG phát attack1/attack2)
                audio.AttackGruntChance = 0f;
                var seenAttack123Clips = new HashSet<string>();
                int attack4Count = 0;
                int attack123Count = 0;

                // Giữ trong comboWindow để chắc chắn đi qua đủ các index 1, 2, 3, 4
                movement.currentAttackIndex = 4;
                movement.lastAttackTime = Time.time;

                for (int i = 0; i < 40; i++)
                {
                    events.Clear();
                    movement.ForceEndAttackLockForTest();
                    movement.lastAttackTime = Time.time; // luôn trong comboWindow -> tuần tự 1, 2, 3, 4
                    movement.StepCombatAndMovementForTest(Vector2.zero, attackDown: true, dt: 1f / 60f, forceGrounded: true);

                    int idx = movement.currentAttackIndex;
                    Assert.AreEqual(1, CountCategory(events, HsinAudioCategory.BasicAttack),
                        $"Expected 1 BasicAttack sound for Attack{idx}.");
                    var ev = FindFirst(events, HsinAudioCategory.BasicAttack);

                    if (idx == 4)
                    {
                        attack4Count++;
                        Assert.AreEqual("attack3", ev.Clip?.name, "Animation Attack4 MUST only play sound attack3.");
                    }
                    else
                    {
                        attack123Count++;
                        Assert.IsTrue(ev.Clip?.name == "attack1" || ev.Clip?.name == "attack2",
                            $"Animation Attack{idx} must randomly play attack1 or attack2 (got '{ev.Clip?.name}').");
                        seenAttack123Clips.Add(ev.Clip.name);
                    }
                }

                Assert.AreEqual(10, attack4Count, "Should have executed 10 Attack4 swings.");
                Assert.AreEqual(30, attack123Count, "Should have executed 30 Attack1/2/3 swings.");
                Assert.AreEqual(2, seenAttack123Clips.Count, "Attack1/2/3 must randomly cover both attack1 and attack2.");

                // 2. Jump-Attack -> phát jump-attack
                events.Clear();
                movement.ForceEndAttackLockForTest();
                movement.StepCombatAndMovementForTest(Vector2.zero, attackDown: true, dt: 1f / 60f, forceGrounded: false);
                Assert.AreEqual(1, CountCategory(events, HsinAudioCategory.JumpAttack));
                Assert.AreEqual("jump-attack", FindFirst(events, HsinAudioCategory.JumpAttack).Clip?.name);

                // 3. Mục tiêu bị tấn công bằng đòn đánh thường -> phát attack-hit đúng mục tiêu địch trong tầm
                Vector3 hsinPos = movement.transform.position;
                Vector3 hsinFwd = movement.transform.forward;
                var nearEnemy = CreateDummyEnemy("NearEnemy", hsinPos + hsinFwd * 1.6f, teamId: 2, cleanup);
                CreateDummyEnemy("FarEnemy", hsinPos + hsinFwd * 9.0f, teamId: 2, cleanup);
                CreateDummyEnemy("NearAlly", hsinPos + hsinFwd * 1.4f + movement.transform.right * 0.5f, teamId: 1, cleanup);

                // Đòn Attack1 (frame 0 -> trúng ngay)
                events.Clear();
                movement.ForceEndAttackLockForTest();
                movement.currentAttackIndex = 4; // đòn tiếp theo sẽ là Attack1
                movement.lastAttackTime = Time.time;
                movement.StepCombatAndMovementForTest(Vector2.zero, attackDown: true, dt: 1f / 60f, forceGrounded: true);
                Assert.AreEqual(1, movement.currentAttackIndex);
                Assert.AreEqual(1, CountCategory(events, HsinAudioCategory.AttackHit),
                    "Only the in-range hostile enemy must trigger attack-hit on basic attack.");
                var hitEv = FindFirst(events, HsinAudioCategory.AttackHit);
                Assert.AreEqual("attack-hit", hitEv.Clip?.name);
                Assert.Less(Vector3.Distance(hitEv.WorldPosition, nearEnemy.GetAimWorldPosition()), 0.2f,
                    "attack-hit must play at the struck enemy's position.");

                // Đòn Attack4 (frame 13 -> trúng sau delay frame 13)
                events.Clear();
                movement.ForceEndAttackLockForTest();
                movement.currentAttackIndex = 3; // đòn tiếp theo sẽ là Attack4
                movement.lastAttackTime = Time.time;
                movement.StepCombatAndMovementForTest(Vector2.zero, attackDown: true, dt: 1f / 60f, forceGrounded: true);
                Assert.AreEqual(4, movement.currentAttackIndex);
                Assert.AreEqual("attack3", FindFirst(events, HsinAudioCategory.BasicAttack).Clip?.name);
                Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.AttackHit),
                    "Attack4 hit check should wait until slash frame 13.");

                // Tiến thời gian qua frame 13 (~0.45s) -> attack-hit phát
                for (int s = 0; s < 35; s++)
                    movement.StepCombatAndMovementForTest(Vector2.zero, attackDown: false, dt: 0.02f, forceGrounded: true);
                Assert.AreEqual(1, CountCategory(events, HsinAudioCategory.AttackHit),
                    "Attack4 must trigger attack-hit on the target at slash frame 13.");

                // 4. Tỷ lệ phát ngẫu nhiên attack_grunt1..5 với âm lượng tăng 25% (1.125)
                events.Clear();
                audio.AttackGruntChance = 1f;
                var seenGrunts = new HashSet<string>();
                for (int i = 0; i < 60; i++)
                {
                    movement.ForceEndAttackLockForTest();
                    movement.StepCombatAndMovementForTest(Vector2.zero, attackDown: true, dt: 1f / 60f, forceGrounded: true);
                }
                int gruntCount = 0;
                foreach (var ev in events)
                {
                    if (ev.Category == HsinAudioCategory.AttackGrunt)
                    {
                        gruntCount++;
                        Assert.AreEqual(1.125f, ev.Volume, 0.001f, "attack_grunt playback volume must be +25% (1.125).");
                        seenGrunts.Add(ev.Clip.name);
                    }
                }
                Assert.AreEqual(60, gruntCount);
                Assert.AreEqual(5, seenGrunts.Count, "Random grunts must cover all 5 clips attack_grunt1..5.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_MovementFootstepsSpeedScaled_JumpGrunt_AndLandingFootsteps()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ground.name = "TestGround_Footsteps";
                ground.transform.position = new Vector3(0f, -0.5f, 0f);
                ground.transform.localScale = new Vector3(200f, 1f, 200f);
                cleanup.Add(ground);
                Physics.SyncTransforms();

                var movement = InstantiateRealHsin(new Vector3(0f, 0.05f, 0f), cleanup, out _, out _, out var audio);
                movement.gravity = -15f;
                movement.toggleWalk = false; // giữ Ctrl = đi bộ, thả Ctrl = chạy, giữ Shift = chạy nhanh

                // Đứng yên cho chạm đất hẳn
                for (int i = 0; i < 20; i++)
                    movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, forceGrounded: null);

                var events = new List<HsinAudioEvent>();
                audio.AudioPlayed += e => events.Add(e);
                movement.BasicAttackHitVfxSpawned += (fx, _) => { if (fx != null) cleanup.Add(fx); };

                // 0. Đứng yên -> không phát footsteps
                for (int i = 0; i < 60; i++)
                    movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, forceGrounded: null);
                Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.Footstep), "Standing still must NOT play footsteps.");

                // 1. Đi bộ (Ctrl held, tốc độ chậm) trong 2.5s
                events.Clear();
                for (int i = 0; i < 150; i++)
                    movement.StepFullFrameWithAnimatorForTest(new Vector2(0f, 1f), attackDown: false, dt: 1f / 60f, forceGrounded: null, ctrlHeld: true);
                int walkSteps = CountCategory(events, HsinAudioCategory.Footstep);
                Assert.Greater(walkSteps, 2, $"Walking must play footsteps (got {walkSteps}).");
                Assert.AreEqual("footsteps", FindFirst(events, HsinAudioCategory.Footstep).Clip?.name);

                // 2. Chạy bình thường (Run) trong 2.5s -> tốc độ phát bước chân nhanh hơn đi bộ
                events.Clear();
                for (int i = 0; i < 150; i++)
                    movement.StepFullFrameWithAnimatorForTest(new Vector2(0f, 1f), attackDown: false, dt: 1f / 60f, forceGrounded: null);
                int runSteps = CountCategory(events, HsinAudioCategory.Footstep);
                Assert.Greater(runSteps, walkSteps, $"Running footsteps ({runSteps}) must play faster than walking ({walkSteps}).");

                // 3. Chạy nhanh (Shift held / Sprint) trong 2.5s -> tốc độ phát bước chân nhanh hơn chạy thường
                events.Clear();
                for (int i = 0; i < 150; i++)
                    movement.StepFullFrameWithAnimatorForTest(new Vector2(0f, 1f), attackDown: false, dt: 1f / 60f, forceGrounded: null, shiftHeld: true);
                int sprintSteps = CountCategory(events, HsinAudioCategory.Footstep);
                Assert.Greater(sprintSteps, runSteps, $"Sprinting footsteps ({sprintSteps}) must play faster than running ({runSteps}).");

                // 4. Dừng lại ổn định trên mặt đất rồi bấm Nhảy -> phát jump-grunt; rơi xuống chạm đất -> phát footsteps
                for (int i = 0; i < 30; i++)
                    movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, forceGrounded: null);

                events.Clear();
                movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, jumpDown: true, forceGrounded: null);
                Assert.AreEqual(1, CountCategory(events, HsinAudioCategory.JumpGrunt), "Jumping must play jump-grunt immediately.");
                Assert.AreEqual("jump-grunt", FindFirst(events, HsinAudioCategory.JumpGrunt).Clip?.name);
                Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.LandingFootstep), "Landing footstep must not fire on takeoff.");

                bool observedAirborne = false;
                bool observedLanding = false;
                for (int i = 0; i < 150; i++)
                {
                    movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, forceGrounded: null);
                    if (movement.transform.position.y > 0.35f)
                    {
                        observedAirborne = true;
                        Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.Footstep), "Must not play walking footsteps while airborne.");
                    }
                    if (observedAirborne && CountCategory(events, HsinAudioCategory.LandingFootstep) > 0)
                    {
                        observedLanding = true;
                        break;
                    }
                }

                Assert.IsTrue(observedAirborne, "Hsin must jump into the air.");
                Assert.IsTrue(observedLanding, "Landing on the ground after jumping must play footsteps.");
                Assert.AreEqual("footsteps", FindFirst(events, HsinAudioCategory.LandingFootstep).Clip?.name);

                // 5. Ở trạng thái Fox: di chuyển (Walk/Run/Sprint) không phát footsteps, nhảy không phát jump-grunt, chạm đất không phát footsteps
                for (int i = 0; i < 20; i++)
                    movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, forceGrounded: null);

                movement.isFoxForm = true;
                events.Clear();

                for (int i = 0; i < 90; i++)
                    movement.StepFullFrameWithAnimatorForTest(new Vector2(0f, 1f), attackDown: false, dt: 1f / 60f, forceGrounded: null, ctrlHeld: true);
                for (int i = 0; i < 90; i++)
                    movement.StepFullFrameWithAnimatorForTest(new Vector2(0f, 1f), attackDown: false, dt: 1f / 60f, forceGrounded: null, shiftHeld: true);

                Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.Footstep),
                    "Fox form must NOT play footsteps while walking/running/sprinting.");

                movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, jumpDown: true, forceGrounded: null);
                Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.JumpGrunt),
                    "Fox form must NOT play jump-grunt when jumping.");

                for (int i = 0; i < 120; i++)
                    movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, forceGrounded: null);

                Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.LandingFootstep),
                    "Fox form must NOT play landing footsteps when touching the ground.");
                Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.Footstep),
                    "Fox form must NOT play any footsteps.");
                movement.isFoxForm = false;
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_Death_PlaysDeathAnimation_HoldsLastFrame3Seconds_DeletesModel_AndPlaysDeathSound()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var movement = InstantiateRealHsin(Vector3.zero, cleanup, out var entity, out _, out var audio);
                Assert.AreEqual(3.0f, movement.deathHoldDuration, 0.001f);

                var events = new List<HsinAudioEvent>();
                audio.AudioPlayed += e => events.Add(e);
                movement.BasicAttackHitVfxSpawned += (fx, _) => { if (fx != null) cleanup.Add(fx); };

                // Kiểm tra ngẫu nhiên death1 & death2
                var seenDeaths = new HashSet<string>();
                for (int i = 0; i < 30; i++)
                {
                    events.Clear();
                    audio.PlayDeath();
                    Assert.AreEqual(1, CountCategory(events, HsinAudioCategory.Death));
                    string clipName = FindFirst(events, HsinAudioCategory.Death).Clip?.name;
                    Assert.IsTrue(clipName == "death1" || clipName == "death2", $"Unexpected death clip '{clipName}'.");
                    seenDeaths.Add(clipName);
                }
                Assert.AreEqual(2, seenDeaths.Count, "Death sound should randomly cover both death1 and death2.");

                // Bắt đầu test chết thật trên Hsin
                events.Clear();
                int deathHash = Animator.StringToHash("Death");

                entity.ApplyDamage(9999, null, "LethalTest");
                Assert.IsFalse(entity.IsAlive, "Entity must be dead after lethal damage.");
                Assert.IsTrue(movement.IsDead, "HsinMovement.IsDead must be true on death.");
                Assert.AreEqual(1, CountCategory(events, HsinAudioCategory.Death), "Death sound must play immediately upon dying.");

                IEnumerator deathRoutine = movement.CreateDeathRoutineForTest();

                // Pha 1: chạy animation Death tới frame cuối -> bước vào trạng thái giữ frame cuối (hold on last frame)
                bool enteredDeathState = false;
                bool reachedHold = false;
                for (int i = 0; i < 300; i++)
                {
                    float dt = 1f / 60f;
                    movement.animator.Update(dt);
                    bool more = deathRoutine.MoveNext();

                    Assert.IsTrue(movement != null, "Model must NOT be destroyed before finishing Death animation + 3s hold.");
                    var st = movement.animator.GetCurrentAnimatorStateInfo(0);
                    if (st.shortNameHash == deathHash)
                        enteredDeathState = true;

                    if (movement.IsDeathHoldingLastFrame)
                    {
                        reachedHold = true;
                        break;
                    }
                    if (!more) break;
                }

                Assert.IsTrue(enteredDeathState, "Animator must enter Death state on death.");
                Assert.IsTrue(reachedHold, "DeathSequenceRoutine must reach last-frame hold phase.");
                Assert.AreEqual(0f, movement.animator.speed, 0.0001f, "Animator must freeze (speed=0) to hold on last frame.");
                Assert.AreEqual(deathHash, movement.animator.GetCurrentAnimatorStateInfo(0).shortNameHash,
                    "Animator must remain in Death state during last-frame hold.");
                Assert.GreaterOrEqual(movement.animator.GetCurrentAnimatorStateInfo(0).normalizedTime, 0.99f,
                    "Animator must hold at the final frame of Death animation.");

                // Pha 2: giữ đúng 3.0 giây ở frame cuối -> trước 3 giây KHÔNG xóa, sau 3 giây MỚI xóa model!
                float heldTime = 0f;
                bool verifiedStillAliveAt28s = false;
                bool deletedAfter3s = false;
                for (int i = 0; i < 240; i++)
                {
                    float dt = 1f / 60f;
                    if (movement != null && movement.animator != null)
                        movement.animator.Update(dt);

                    bool more = deathRoutine.MoveNext();
                    heldTime += dt;

                    if (heldTime >= 2.75f && heldTime <= 2.92f)
                    {
                        Assert.IsTrue(movement != null, $"Model was deleted too early at hold={heldTime:F2}s (must hold 3.0s).");
                        Assert.AreEqual(deathHash, movement.animator.GetCurrentAnimatorStateInfo(0).shortNameHash);
                        verifiedStillAliveAt28s = true;
                    }

                    if (!more)
                    {
                        deletedAfter3s = (movement == null);
                        break;
                    }
                }

                Assert.IsTrue(verifiedStillAliveAt28s, "Model must still exist at ~2.8s of the 3-second last-frame hold.");
                Assert.IsTrue(deletedAfter3s, "Model GameObject must be destroyed after holding last frame of Death for 3 seconds.");
                Assert.GreaterOrEqual(heldTime, 2.98f, $"Hold duration must be at least ~3.0s (got {heldTime:F2}s).");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_Spell1_Q_PlaysSpell1AtFinalFrameOfHumanFoxTransformAndFoxHumanTransform()
        {
            var cleanup = new List<GameObject>();
            var spawnedVfx = new List<GameObject>();
            try
            {
                var movement = InstantiateRealHsin(Vector3.zero, cleanup, out _, out _, out var audio);
                var events = new List<HsinAudioEvent>();
                audio.AudioPlayed += e => events.Add(e);
                movement.BasicAttackHitVfxSpawned += (fx, _) => { if (fx != null) cleanup.Add(fx); };

                int sHumanMorphIn  = Animator.StringToHash("Spell1-Fox-Transform");
                int sFoxHumanMorph = Animator.StringToHash("Spell1-Human-Transform");

                var routineMi = typeof(HsinMovement).GetMethod("FoxTransformRoutine", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(routineMi);
                var routine = (IEnumerator)routineMi.Invoke(movement, new object[] { 1.2f });

                Assert.IsTrue(routine.MoveNext());
                Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.Spell1Transform));

                bool observedMidHumanMorph = false;
                bool playedAtEndOfHumanMorph = false;
                bool switchedToFox = false;

                for (int i = 0; i < 120; i++)
                {
                    float dt = 1f / 120f;
                    movement.animator.Update(dt);
                    Assert.IsTrue(routine.MoveNext());

                    var curInfo = movement.animator.GetCurrentAnimatorStateInfo(0);
                    bool inTrans = movement.animator.IsInTransition(0);
                    if (!inTrans && curInfo.shortNameHash == sHumanMorphIn && curInfo.normalizedTime < 0.85f)
                    {
                        observedMidHumanMorph = true;
                        Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.Spell1Transform));
                    }

                    int spell1Count = CountCategory(events, HsinAudioCategory.Spell1Transform);
                    if (!playedAtEndOfHumanMorph && spell1Count == 1)
                    {
                        playedAtEndOfHumanMorph = true;
                        Assert.IsFalse(movement.foxModelInstance.activeSelf);
                        continue;
                    }

                    if (playedAtEndOfHumanMorph && movement.foxModelInstance.activeSelf)
                    {
                        switchedToFox = true;
                        break;
                    }
                }

                Assert.IsTrue(observedMidHumanMorph);
                Assert.IsTrue(playedAtEndOfHumanMorph);
                Assert.IsTrue(switchedToFox);

                bool enteredFoxHumanMorph = false;
                bool observedMidFoxHumanMorph = false;
                bool playedAtEndOfFoxMorph = false;
                bool revertedToHuman = false;

                for (int i = 0; i < 240; i++)
                {
                    float dt = 1f / 60f;
                    if (movement.foxAnimator != null && movement.foxModelInstance.activeInHierarchy)
                        movement.foxAnimator.Update(dt);

                    bool hasMore = routine.MoveNext();

                    if (movement.foxModelInstance.activeSelf && movement.foxAnimator != null)
                    {
                        var foxInfo = movement.foxAnimator.GetCurrentAnimatorStateInfo(0);
                        bool foxInTrans = movement.foxAnimator.IsInTransition(0);
                        if (foxInfo.shortNameHash == sFoxHumanMorph)
                        {
                            enteredFoxHumanMorph = true;
                            if (!foxInTrans && foxInfo.normalizedTime < 0.85f)
                            {
                                observedMidFoxHumanMorph = true;
                                Assert.AreEqual(1, CountCategory(events, HsinAudioCategory.Spell1Transform));
                            }
                        }
                    }

                    int spell1Count = CountCategory(events, HsinAudioCategory.Spell1Transform);
                    if (enteredFoxHumanMorph && !playedAtEndOfFoxMorph && spell1Count == 2)
                    {
                        playedAtEndOfFoxMorph = true;
                        Assert.IsTrue(movement.foxModelInstance.activeSelf);
                        continue;
                    }

                    if (playedAtEndOfFoxMorph && !movement.foxModelInstance.activeSelf && !movement.isFoxForm)
                    {
                        revertedToHuman = true;
                        break;
                    }

                    if (!hasMore) break;
                }

                Assert.IsTrue(enteredFoxHumanMorph);
                Assert.IsTrue(observedMidFoxHumanMorph);
                Assert.IsTrue(playedAtEndOfFoxMorph);
                Assert.IsTrue(revertedToHuman);
                Assert.AreEqual(2, CountCategory(events, HsinAudioCategory.Spell1Transform));
            }
            finally
            {
                foreach (var tr in Resources.FindObjectsOfTypeAll<Transform>())
                {
                    if (tr != null && tr.parent == null && tr.gameObject.scene.IsValid() && tr.name == "Spell1(Clone)")
                        spawnedVfx.Add(tr.gameObject);
                }
                Cleanup(spawnedVfx);
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_Spell2_E_PlaysSpell2_ContinuousOverlappingChakramsOn5Projectiles_Hit_AndProbabilisticVoice()
        {
            var cleanup = new List<GameObject>();
            var spawnedExtras = new List<GameObject>();
            try
            {
                var movement = InstantiateRealHsin(Vector3.zero, cleanup, out _, out var combat, out var audio);
                Assert.Greater(audio.Spell2VoiceChance, 0f);
                Assert.Less(audio.Spell2VoiceChance, 1f);

                var enemy = CreateDummyEnemy("Spell2AudioEnemy", new Vector3(0f, 0f, 7f), teamId: 2, cleanup);

                var events = new List<HsinAudioEvent>();
                audio.AudioPlayed += e => events.Add(e);
                movement.BasicAttackHitVfxSpawned += (fx, _) => { if (fx != null) cleanup.Add(fx); };

                var spawnedProjectiles = new List<HsinSpell2MagicProjectile>();
                combat.Spell2MagicSpawned += p => { if (p != null) spawnedProjectiles.Add(p); };
                combat.Spell2FlashSpawned += fx => { if (fx != null) spawnedExtras.Add(fx); };
                combat.Spell2HitVfxSpawned += (fx, pos) => { if (fx != null) spawnedExtras.Add(fx); };

                IEnumerator routine = combat.CreateSpell2RoutineForTest(enemy);

                Assert.IsTrue(routine.MoveNext());
                Assert.AreEqual(1, CountCategory(events, HsinAudioCategory.Spell2Cast));
                var castEv = FindFirst(events, HsinAudioCategory.Spell2Cast);
                Assert.AreEqual("spell2", castEv.Clip?.name);
                Assert.AreEqual(1.25f, castEv.Volume, 0.001f, "spell2 cast volume must be +25% (1.25).");

                for (int i = 0; i < 120; i++)
                {
                    bool more = routine.MoveNext();
                    movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, forceGrounded: true);
                    if (!more) break;
                }

                Assert.AreEqual(5, spawnedProjectiles.Count);
                Assert.AreEqual(5, CountCategory(events, HsinAudioCategory.Spell2ChakramStart));

                foreach (var proj in spawnedProjectiles)
                {
                    var chakram = proj.GetComponent<HsinContinuousOverlapAudio>();
                    Assert.NotNull(chakram);
                    Assert.AreEqual("spell2-chackram", chakram.Clip?.name);
                    Assert.IsTrue(chakram.Source.loop);
                    Assert.Less(chakram.EffectiveRepeatInterval, chakram.Clip.length);
                    Assert.AreEqual(1, chakram.TriggerCount);

                    float subClipStep = chakram.EffectiveRepeatInterval + 0.02f;
                    proj.Step(subClipStep);
                    chakram.Step(subClipStep);
                    Assert.GreaterOrEqual(chakram.TriggerCount, 2);

                    for (int step = 0; step < 120 && proj != null && !proj.IsCompleted; step++)
                        proj.Step(0.02f);
                    Assert.IsTrue(chakram.IsStopped);
                }

                Assert.AreEqual(5, CountCategory(events, HsinAudioCategory.Spell2Hit));

                events.Clear();
                audio.Spell2VoiceChance = 1f;
                var seenVoices = new HashSet<string>();
                for (int i = 0; i < 30; i++) audio.PlaySpell2Cast();
                foreach (var ev in events)
                {
                    if (ev.Category == HsinAudioCategory.Spell2Voice)
                        seenVoices.Add(ev.Clip.name);
                }
                Assert.AreEqual(2, seenVoices.Count);
            }
            finally
            {
                Cleanup(spawnedExtras);
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_Spell3_R_PlaysTrailsOnCast_Spell3OnLaunchFrame15_HitAtExplosion_AndProbabilisticVoice()
        {
            var cleanup = new List<GameObject>();
            var spawnedExtras = new List<GameObject>();
            try
            {
                var movement = InstantiateRealHsin(Vector3.zero, cleanup, out _, out var combat, out var audio);
                var enemy = CreateDummyEnemy("Spell3AudioEnemy", new Vector3(0f, 0f, 8.5f), teamId: 2, cleanup);

                var events = new List<HsinAudioEvent>();
                audio.AudioPlayed += e => events.Add(e);
                movement.BasicAttackHitVfxSpawned += (fx, _) => { if (fx != null) cleanup.Add(fx); };

                HsinSpell3Projectile spawnedProj = null;
                Vector3 hitVfxPos = Vector3.zero;
                int launchAudioCountAtProjSpawn = -1;

                combat.Spell3TrailsSpawned += (fx, bone) => { if (fx != null) spawnedExtras.Add(fx); };
                combat.Spell3ProjectileSpawned += p =>
                {
                    spawnedProj = p;
                    launchAudioCountAtProjSpawn = CountCategory(events, HsinAudioCategory.Spell3Launch);
                };
                combat.Spell3HitVfxSpawned += (fx, pos) => { hitVfxPos = pos; if (fx != null) spawnedExtras.Add(fx); };

                movement.animator.ResetTrigger("Spell3");
                movement.animator.Play("Idle", 0, 0f);
                movement.animator.Update(0f);

                IEnumerator routine = combat.CreateSpell3RoutineForTest(enemy);

                Assert.IsTrue(routine.MoveNext());
                Assert.AreEqual(1, CountCategory(events, HsinAudioCategory.Spell3Trails));
                Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.Spell3Launch));

                for (int i = 0; i < 180; i++)
                {
                    movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, forceGrounded: true);
                    if (!routine.MoveNext())
                        break;
                }

                Assert.NotNull(spawnedProj);
                Assert.AreEqual(1, launchAudioCountAtProjSpawn);
                Assert.AreEqual("spell3", FindFirst(events, HsinAudioCategory.Spell3Launch).Clip?.name);

                for (int step = 0; step < 120 && spawnedProj != null && !spawnedProj.IsCompleted; step++)
                    spawnedProj.Step(0.02f);

                Assert.AreEqual(1, CountCategory(events, HsinAudioCategory.Spell3Hit));
                var hitEv = FindFirst(events, HsinAudioCategory.Spell3Hit);
                Assert.AreEqual("spell3-hit", hitEv.Clip?.name);
                Assert.Less(Vector3.Distance(hitEv.WorldPosition, hitVfxPos), 0.05f);
            }
            finally
            {
                Cleanup(spawnedExtras);
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_WaterAudio_HeavyPlunge_GentleEnterAndExit_Wading_AndSpeedScaledSwimming()
        {
            var cleanup = new List<GameObject>();
            try
            {
                // ── 1. Rơi mạnh từ trên cao xuống nước sâu -> WaterBigSplash (water_bigsplash) ──
                {
                    var movement = InstantiateRealHsin(new Vector3(0f, 506.0f, 0f), cleanup, out _, out _, out var audio);
                    movement.gravity = -15f;
                    movement.useManualWaterLevel = true;
                    movement.manualWaterLevel = 500.0f;

                    var water = movement.GetComponent<HsinWaterInteraction>();
                    Assert.NotNull(water);
                    InvokeNonPublic(water, "Awake");
                    InvokeNonPublic(water, "Start");

                    var events = new List<HsinAudioEvent>();
                    audio.AudioPlayed += e => events.Add(e);

                    bool plunged = false;
                    for (int i = 0; i < 120; i++)
                    {
                        movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, forceGrounded: null);
                        if (CountCategory(events, HsinAudioCategory.WaterBigSplash) > 0)
                        {
                            plunged = true;
                            break;
                        }
                    }

                    Assert.IsTrue(plunged, "Falling hard from height into deep water must play WaterBigSplash.");
                    Assert.AreEqual(1, CountCategory(events, HsinAudioCategory.WaterBigSplash));
                    Assert.AreEqual("water_bigsplash", FindFirst(events, HsinAudioCategory.WaterBigSplash).Clip?.name);
                    Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.WaterEnterSoft),
                        "Heavy plunge must NOT also play gentle enter sound.");
                    Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.LandingFootstep),
                        "Plunging into water must NOT play dry landing footstep.");
                }

                // ── 2. Rơi mạnh từ trên cao xuống vùng nước nông (có đáy biển) -> vẫn phải phát WaterBigSplash ──
                {
                    var seabed = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    seabed.name = "TestShallowSeabed";
                    seabed.transform.position = new Vector3(40f, 499.1f, 0f); // mặt trên y = 499.6 (độ sâu nước = 0.4m)
                    seabed.transform.localScale = new Vector3(30f, 1f, 30f);
                    cleanup.Add(seabed);
                    Physics.SyncTransforms();

                    var movement = InstantiateRealHsin(new Vector3(40f, 505.0f, 0f), cleanup, out _, out _, out var audio);
                    movement.gravity = -15f;
                    movement.useManualWaterLevel = true;
                    movement.manualWaterLevel = 500.0f;

                    var water = movement.GetComponent<HsinWaterInteraction>();
                    InvokeNonPublic(water, "Awake");
                    InvokeNonPublic(water, "Start");

                    var events = new List<HsinAudioEvent>();
                    audio.AudioPlayed += e => events.Add(e);

                    for (int i = 0; i < 120; i++)
                    {
                        movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, forceGrounded: null);
                        if (CountCategory(events, HsinAudioCategory.WaterBigSplash) > 0)
                            break;
                    }

                    Assert.AreEqual(1, CountCategory(events, HsinAudioCategory.WaterBigSplash),
                        "Falling hard into shallow water must still capture pre-clamp velocity and play WaterBigSplash.");
                    Assert.AreEqual("water_bigsplash", FindFirst(events, HsinAudioCategory.WaterBigSplash).Clip?.name);
                    Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.LandingFootstep),
                        "Falling into shallow water must NOT play dry ground landing footsteps.");
                }

                // ── 3. Xuống nước từ từ -> lội nước nông -> bơi (đứng nước / chậm / thường / nhanh) -> rời khỏi nước ──
                {
                    var shoreFloor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    shoreFloor.name = "TestShoreFloor";
                    shoreFloor.transform.position = new Vector3(-40f, 499.5f, 0f); // mặt trên y = 500.0
                    shoreFloor.transform.localScale = new Vector3(200f, 1f, 200f);
                    cleanup.Add(shoreFloor);
                    Physics.SyncTransforms();

                    var movement = InstantiateRealHsin(new Vector3(-40f, 500.05f, 0f), cleanup, out _, out _, out var audio);
                    movement.gravity = -15f;
                    movement.toggleWalk = false;
                    movement.useManualWaterLevel = true;
                    movement.manualWaterLevel = 499.0f; // Bắt đầu trên bờ khô (depth = -1.0m)

                    var water = movement.GetComponent<HsinWaterInteraction>();
                    InvokeNonPublic(water, "Awake");
                    InvokeNonPublic(water, "Start");

                    // Ổn định trên bờ khô
                    for (int i = 0; i < 15; i++)
                        movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, forceGrounded: null);

                    var events = new List<HsinAudioEvent>();
                    audio.AudioPlayed += e => events.Add(e);

                    // 3a. Bước xuống nước từ từ (mực nước tăng dần từ 499.9 -> 500.35 khi nhân vật đi chậm trên mặt đất)
                    for (int i = 0; i < 40; i++)
                    {
                        movement.manualWaterLevel = Mathf.Lerp(499.95f, 500.35f, i / 39f);
                        movement.StepFullFrameWithAnimatorForTest(new Vector2(0f, 1f), attackDown: false, dt: 1f / 60f, forceGrounded: null, ctrlHeld: true);
                    }

                    Assert.AreEqual(1, CountCategory(events, HsinAudioCategory.WaterEnterSoft),
                        "Walking slowly into water must play WaterEnterSoft once.");
                    Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.WaterBigSplash),
                        "Walking slowly into water must NOT play WaterBigSplash.");
                    string enterClip = FindFirst(events, HsinAudioCategory.WaterEnterSoft).Clip?.name;
                    Assert.IsTrue(enterClip != null && enterClip.StartsWith("water_splash"),
                        $"Unexpected gentle water enter clip: '{enterClip}'.");

                    // 3b. Lội di chuyển trong nước nông (depth ~0.35m) -> phát WaterWade, KHÔNG phát footsteps đất khô
                    events.Clear();
                    movement.manualWaterLevel = 500.35f;
                    for (int i = 0; i < 90; i++)
                        movement.StepFullFrameWithAnimatorForTest(new Vector2(0f, 1f), attackDown: false, dt: 1f / 60f, forceGrounded: null);

                    Assert.Greater(CountCategory(events, HsinAudioCategory.WaterWade), 1,
                        "Moving in shallow water must play rhythmic WaterWade sounds.");
                    Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.Footstep),
                        "Wading in water must suppress dry ground footsteps.");

                    // 3c. Tiến vào nước sâu -> IsSwimming = true: đứng nước (SwimTread) vs bơi chậm (Ctrl) vs thường vs nhanh (Shift)
                    movement.manualWaterLevel = 501.35f; // depth = 1.35m (> swimEnterDepth 1.1m), floatY = 500.15m
                    for (int i = 0; i < 30; i++)
                        movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, forceGrounded: null);
                    Assert.IsTrue(movement.IsSwimming, "Hsin must enter swimming state in deep water.");

                    // Đứng yên trong nước sâu 2.5s -> chỉ phát SwimTread nhẹ, KHÔNG phát SwimStroke
                    events.Clear();
                    for (int i = 0; i < 150; i++)
                        movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, forceGrounded: null);
                    Assert.GreaterOrEqual(CountCategory(events, HsinAudioCategory.SwimTread), 1,
                        "Treading water while idle in deep water should play gentle SwimTread.");
                    Assert.AreEqual(0, CountCategory(events, HsinAudioCategory.SwimStroke),
                        "Standing still in water must NOT play active SwimStroke.");

                    // Bơi chậm (Ctrl) 6.0s (sau khi đạt tốc độ ổn định)
                    for (int i = 0; i < 20; i++)
                        movement.StepFullFrameWithAnimatorForTest(new Vector2(0f, 1f), attackDown: false, dt: 1f / 60f, forceGrounded: null, ctrlHeld: true);
                    events.Clear();
                    for (int i = 0; i < 360; i++)
                        movement.StepFullFrameWithAnimatorForTest(new Vector2(0f, 1f), attackDown: false, dt: 1f / 60f, forceGrounded: null, ctrlHeld: true);
                    int slowSwimStrokes = CountCategory(events, HsinAudioCategory.SwimStroke);
                    Assert.GreaterOrEqual(slowSwimStrokes, 5, $"Slow swimming must play SwimStroke sounds (got {slowSwimStrokes}).");

                    // Bơi thường 6.0s -> nhiều nhịp hơn bơi chậm
                    for (int i = 0; i < 20; i++)
                        movement.StepFullFrameWithAnimatorForTest(new Vector2(0f, 1f), attackDown: false, dt: 1f / 60f, forceGrounded: null);
                    events.Clear();
                    for (int i = 0; i < 360; i++)
                        movement.StepFullFrameWithAnimatorForTest(new Vector2(0f, 1f), attackDown: false, dt: 1f / 60f, forceGrounded: null);
                    int normalSwimStrokes = CountCategory(events, HsinAudioCategory.SwimStroke);
                    Assert.Greater(normalSwimStrokes, slowSwimStrokes,
                        $"Normal swimming ({normalSwimStrokes}) must play faster strokes than slow swimming ({slowSwimStrokes}).");

                    // Bơi nhanh (Shift) 6.0s -> nhiều nhịp hơn bơi thường
                    for (int i = 0; i < 20; i++)
                        movement.StepFullFrameWithAnimatorForTest(new Vector2(0f, 1f), attackDown: false, dt: 1f / 60f, forceGrounded: null, shiftHeld: true);
                    events.Clear();
                    for (int i = 0; i < 360; i++)
                        movement.StepFullFrameWithAnimatorForTest(new Vector2(0f, 1f), attackDown: false, dt: 1f / 60f, forceGrounded: null, shiftHeld: true);
                    int fastSwimStrokes = CountCategory(events, HsinAudioCategory.SwimStroke);
                    Assert.Greater(fastSwimStrokes, normalSwimStrokes,
                        $"Fast swimming ({fastSwimStrokes}) must play faster strokes than normal swimming ({normalSwimStrokes}).");

                    // 3d. Rời khỏi nước lên bờ khô -> phát WaterExit một lần, rồi tiếng bước chân đất khô hoạt động lại
                    events.Clear();
                    movement.manualWaterLevel = 500.55f; // vẫn ngập 0.40..0.55m (wasInWater giữ true) nhưng thoát chế độ bơi (< swimExitDepth 0.8m)
                    for (int i = 0; i < 20; i++)
                        movement.StepFullFrameWithAnimatorForTest(new Vector2(0f, 1f), attackDown: false, dt: 1f / 60f, forceGrounded: null);
                    Assert.IsFalse(movement.IsSwimming, "Hsin must exit swimming in shallow shore water.");
                    Assert.IsTrue(water.IsWaterStateActive, "Hsin must still be in shallow water before stepping onto dry shore.");

                    // Đợi qua cooldown rồi bước hẳn lên bờ khô (depth <= 0)
                    for (int i = 0; i < 35; i++)
                        movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, forceGrounded: null);
                    events.Clear();

                    movement.manualWaterLevel = 499.0f;
                    for (int i = 0; i < 45; i++)
                        movement.StepFullFrameWithAnimatorForTest(new Vector2(0f, 1f), attackDown: false, dt: 1f / 60f, forceGrounded: null);

                    Assert.AreEqual(1, CountCategory(events, HsinAudioCategory.WaterExit),
                        "Leaving water onto dry land must play WaterExit once.");
                    string exitClip = FindFirst(events, HsinAudioCategory.WaterExit).Clip?.name;
                    Assert.IsTrue(exitClip != null && exitClip.StartsWith("water_splash"),
                        $"Unexpected water exit clip: '{exitClip}'.");
                    Assert.Greater(CountCategory(events, HsinAudioCategory.Footstep), 0,
                        "Dry land footsteps must resume after exiting water.");
                }
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        // ═════════════════════════ Helpers ═════════════════════════

        private static HsinMovement InstantiateRealHsin(
            Vector3 pos,
            List<GameObject> cleanup,
            out PlayerEntity entity,
            out HsinCombat combat,
            out HsinAudio audio)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
            Assert.NotNull(prefab, $"Missing {HsinPrefabPath}");
            GameObject go = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity);
            cleanup.Add(go);
            go.SetActive(true);

            var movement = go.GetComponent<HsinMovement>();
            entity = go.GetComponent<PlayerEntity>();
            combat = go.GetComponent<HsinCombat>();
            audio = go.GetComponent<HsinAudio>();
            if (audio == null) audio = go.AddComponent<HsinAudio>();

            Assert.NotNull(movement);
            Assert.NotNull(entity);
            Assert.NotNull(combat);

            InvokeNonPublic(entity, "Awake");
            InvokeNonPublic(audio, "Awake");
            InvokeNonPublic(movement, "Awake");
            InvokeNonPublic(combat, "Awake");
            InvokeNonPublic(movement, "Start");
            entity.Configure("HsinAudioTest", 1, localPlayer: true, startingHealth: 500);
            return movement;
        }

        private static PlayerEntity CreateDummyEnemy(string name, Vector3 pos, int teamId, List<GameObject> cleanup)
        {
            var go = new GameObject(name);
            go.transform.position = pos;
            cleanup.Add(go);

            var entity = go.AddComponent<PlayerEntity>();
            var stats = new PlayerStatsDefinition { hp = 1000, attackRange = 2f };
            var jsonAsset = new TextAsset(JsonUtility.ToJson(stats)) { hideFlags = HideFlags.DontSave };
            var field = typeof(PlayerEntity).GetField("championConfigJson", BindingFlags.Instance | BindingFlags.NonPublic);
            field?.SetValue(entity, jsonAsset);
            entity.Configure(name, teamId, false, 1000);
            return entity;
        }

        private static int CountCategory(List<HsinAudioEvent> events, HsinAudioCategory cat)
        {
            int count = 0;
            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].Category == cat)
                    count++;
            }
            return count;
        }

        private static HsinAudioEvent FindFirst(List<HsinAudioEvent> events, HsinAudioCategory cat)
        {
            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].Category == cat)
                    return events[i];
            }
            Assert.Fail($"No HsinAudioEvent found with category {cat}.");
            return default;
        }

        private static void InvokeNonPublic(object target, string methodName)
        {
            var mi = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(mi, $"Missing method {target.GetType().Name}.{methodName}");
            mi.Invoke(target, null);
        }

        private static void Cleanup(List<GameObject> objects)
        {
            for (int i = objects.Count - 1; i >= 0; i--)
            {
                if (objects[i] != null)
                    UnityEngine.Object.DestroyImmediate(objects[i]);
            }
            objects.Clear();
        }
    }
}
