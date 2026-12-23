using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.Champions.Hsin;
using Game.Entity.Player;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Entity.Player.EditorTests
{
    [InitializeOnLoad]
    [TestFixture]
    public static class PlayerAimAssistTests
    {
        private const string FlagPath = "Temp/run_aim_assist_verify.flag";
        private const string LogPath = "Logs/PlayerAimAssistVerification.log";

        static PlayerAimAssistTests()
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

            try
            {
                File.Delete(FlagPath);
            }
            catch
            {
                // Ignore transient lock
            }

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

        [MenuItem("Tools/Player/Run Aim Assist Verification")]
        public static void RunAllChecksToLog()
        {
            var sb = new StringBuilder();
            int passed = 0;
            int failed = 0;

            void RunCase(string name, Action action)
            {
                try
                {
                    action();
                    passed++;
                    sb.AppendLine($"[PASS] {name}");
                }
                catch (Exception ex)
                {
                    failed++;
                    sb.AppendLine($"[FAIL] {name}: {ex}");
                }
            }

            sb.AppendLine("=== PlayerAimAssist Verification ===");
            sb.AppendLine($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

            RunCase(nameof(Test_PriorityModes_SelectCorrectTargets), Test_PriorityModes_SelectCorrectTargets);
            RunCase(nameof(Test_Eligibility_FiltersAlliesDeadInvulnerableAndOffscreen), Test_Eligibility_FiltersAlliesDeadInvulnerableAndOffscreen);
            RunCase(nameof(Test_AttackRangePlusFiveMetersRule_AndHsinConfig), Test_AttackRangePlusFiveMetersRule_AndHsinConfig);
            RunCase(nameof(Test_LockDurationExpiresAfterThreeSeconds), Test_LockDurationExpiresAfterThreeSeconds);
            RunCase(nameof(Test_MidLockSwitchAndTieBreaker), Test_MidLockSwitchAndTieBreaker);
            RunCase(nameof(Test_CameraTurnsNonLinearlyFastToSlow_YieldsToPan_AndSlowlyReturns), Test_CameraTurnsNonLinearlyFastToSlow_YieldsToPan_AndSlowlyReturns);
            RunCase(nameof(Test_AimAssistStrengthSlider_ZeroSkipsCamera_LowerIsSlower), Test_AimAssistStrengthSlider_ZeroSkipsCamera_LowerIsSlower);
            RunCase(nameof(Test_IndicatorCreatesPillarAndArrowAndHidesOnUnlock), Test_IndicatorCreatesPillarAndArrowAndHidesOnUnlock);
            RunCase(nameof(Test_SettingsOverlayUI_UpdatesPriorityAndStrengthSlider), Test_SettingsOverlayUI_UpdatesPriorityAndStrengthSlider);
            RunCase(nameof(Test_CustomIAimAssistTarget_AndHsinCombatBridge), Test_CustomIAimAssistTarget_AndHsinCombatBridge);
            RunCase(nameof(Test_OutOfRangeBasicAttack_ApproachesToAttackRangeBeforeSwinging), Test_OutOfRangeBasicAttack_ApproachesToAttackRangeBeforeSwinging);
            RunCase(nameof(Test_OutOfRangeTargetedSkill_ApproachesToSkillRangeThenFires), Test_OutOfRangeTargetedSkill_ApproachesToSkillRangeThenFires);
            RunCase(nameof(Test_ManualMoveAwayCancelsAutoApproach), Test_ManualMoveAwayCancelsAutoApproach);
            RunCase(nameof(Test_RapidClickWithMovement_MovesBrieflyBeforeNextAttack), Test_RapidClickWithMovement_MovesBrieflyBeforeNextAttack);
            RunCase(nameof(Test_RapidClickWhileStandingStill_DoesNotWaitForMoveStep), Test_RapidClickWhileStandingStill_DoesNotWaitForMoveStep);
            RunCase(nameof(Test_AllAttackAnimations_UnlockAtHalfProgress_ForMoveAndOtherActions), Test_AllAttackAnimations_UnlockAtHalfProgress_ForMoveAndOtherActions);
            RunCase(nameof(Test_HalfAnimationUnlock_ChainsStandingAttackAndMovingStepWithRealAnimator), Test_HalfAnimationUnlock_ChainsStandingAttackAndMovingStepWithRealAnimator);
            RunCase(nameof(Test_TargetedSkill_TapSelectsAimedOrInRange_HoldShowsGoldenPointer), Test_TargetedSkill_TapSelectsAimedOrInRange_HoldShowsGoldenPointer);
            RunCase(nameof(Test_HsinQ_NineSecondDuration_EarlyRecast_AndTwentyFourSecondCooldown), Test_HsinQ_NineSecondDuration_EarlyRecast_AndTwentyFourSecondCooldown);
            RunCase(nameof(Test_HsinE_Spell2_Backsteps_FiresFiveBezierSpell2MagicWithVfxAnd35PercentAdDamage), Test_HsinE_Spell2_Backsteps_FiresFiveBezierSpell2MagicWithVfxAnd35PercentAdDamage);
            RunCase(nameof(Test_HsinR_Spell3_StandsStill_SpawnsTrailsAtWeaponProp_Stuns125sAndDeals225PercentAdAoE15m), Test_HsinR_Spell3_StandsStill_SpawnsTrailsAtWeaponProp_Stuns125sAndDeals225PercentAdAoE15m);
            RunCase(nameof(Test_HsinEAndR_FaceTargetAndPersistPastLateUpdate), Test_HsinEAndR_FaceTargetAndPersistPastLateUpdate);
            RunCase(nameof(Test_SkillAnimations_HaveSmoothExitTransitions), Test_SkillAnimations_HaveSmoothExitTransitions);
            RunCase(nameof(Test_StunBlocksMovementAndCombat), Test_StunBlocksMovementAndCombat);

            sb.AppendLine($"Summary: passed={passed}, failed={failed}");

            string dir = Path.GetDirectoryName(LogPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(LogPath, sb.ToString());

            if (failed > 0)
                Debug.LogError(sb.ToString());
            else
                Debug.Log(sb.ToString());
        }

        private sealed class DummyTarget : IAimAssistTarget
        {
            public GameObject Go;
            public Transform TargetTransform => Go != null ? Go.transform : null;
            public Vector3 AimWorldPosition => Go != null ? Go.transform.position + Vector3.up * 1.1f : Vector3.zero;
            public int CurrentHealth { get; set; } = 50;
            public int MaxHealth { get; set; } = 100;
            public bool IsAlive => CurrentHealth > 0;
            public bool Hostile { get; set; } = true;

            public bool CanBeTargetedBy(PlayerEntity attacker, bool ignoreInvulnerable) => Hostile && IsAlive && Go != null && Go.activeInHierarchy;

            public void GetIndicatorExtents(out Vector3 baseWorldPosition, out float height, out float radius)
            {
                baseWorldPosition = Go != null ? Go.transform.position : Vector3.zero;
                height = 1.8f;
                radius = 0.5f;
            }
        }

        private static PlayerEntity CreatePlayerEntity(string name, Vector3 pos, int teamId, bool isLocal, int hp, int maxHp, List<GameObject> cleanup, float attackRange = 2.0f)
        {
            var go = new GameObject(name);
            go.transform.position = pos;
            cleanup.Add(go);

            var entity = go.AddComponent<PlayerEntity>();
            var stats = new PlayerStatsDefinition { hp = maxHp, attackRange = attackRange };
            var jsonAsset = new TextAsset(JsonUtility.ToJson(stats));
            jsonAsset.hideFlags = HideFlags.DontSave;
            var field = typeof(PlayerEntity).GetField("championConfigJson", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            field?.SetValue(entity, jsonAsset);

            entity.Configure(name, teamId, isLocal, hp);
            return entity;
        }

        private static Camera CreateTestCamera(Vector3 pos, Quaternion rot, List<GameObject> cleanup, out ThirdPersonOrbitCamera orbitCam)
        {
            var camGo = new GameObject("TestAimCamera");
            camGo.transform.SetPositionAndRotation(pos, rot);
            cleanup.Add(camGo);

            var cam = camGo.AddComponent<Camera>();
            cam.pixelRect = new Rect(0, 0, 1280, 720);
            cam.fieldOfView = 60f;
            orbitCam = camGo.AddComponent<ThirdPersonOrbitCamera>();
            orbitCam.lockCursor = false;
            return cam;
        }

        [Test]
        public static void Test_PriorityModes_SelectCorrectTargets()
        {
            var cleanup = new List<GameObject>();
            var originalPriority = GameSettings.AimAssistPriority;
            try
            {
                var player = CreatePlayerEntity("LocalPlayer", Vector3.zero, 1, true, 100, 100, cleanup);
                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;

                var aimAssist = player.EnsureAimAssist();
                aimAssist.SetCameraOverride(cam, orbitCam);

                // Target A: nearest (2.5m), 80/100 HP (80%)
                var targetA = CreatePlayerEntity("EnemyA", new Vector3(-0.3f, 0f, 2.5f), 2, false, 80, 100, cleanup);
                // Target B: medium (3.5m), 60/200 HP (30% -> lowest %HP)
                var targetB = CreatePlayerEntity("EnemyB", new Vector3(0.1f, 0f, 3.5f), 2, false, 60, 200, cleanup);
                // Target C: farthest within 7m (4.5m), 40/100 HP (40% -> lowest flat HP)
                var targetC = CreatePlayerEntity("EnemyC", new Vector3(0.4f, 0f, 4.5f), 2, false, 40, 100, cleanup);

                // Option 1: Nearest to player -> EnemyA (2.5m)
                GameSettings.AimAssistPriority = AimAssistTargetPriority.NearestToPlayer;
                Assert.IsTrue(aimAssist.TriggerAimAssist(true, cam));
                Assert.AreSame(targetA, aimAssist.CurrentTargetPlayerEntity, "Option 1 must select nearest target (EnemyA).");

                // Option 2: Lowest flat HP -> EnemyC (40 HP)
                GameSettings.AimAssistPriority = AimAssistTargetPriority.LowestHealth;
                Assert.IsTrue(aimAssist.TriggerAimAssist(true, cam));
                Assert.AreSame(targetC, aimAssist.CurrentTargetPlayerEntity, "Option 2 must select lowest flat HP target (EnemyC).");

                // Option 3: Lowest HP % -> EnemyB (30%)
                GameSettings.AimAssistPriority = AimAssistTargetPriority.LowestHealthPercent;
                Assert.IsTrue(aimAssist.TriggerAimAssist(true, cam));
                Assert.AreSame(targetB, aimAssist.CurrentTargetPlayerEntity, "Option 3 must select lowest HP% target (EnemyB).");
            }
            finally
            {
                GameSettings.AimAssistPriority = originalPriority;
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_Eligibility_FiltersAlliesDeadInvulnerableAndOffscreen()
        {
            var cleanup = new List<GameObject>();
            var originalPriority = GameSettings.AimAssistPriority;
            try
            {
                GameSettings.AimAssistPriority = AimAssistTargetPriority.NearestToPlayer;
                var player = CreatePlayerEntity("LocalPlayer", Vector3.zero, 1, true, 100, 100, cleanup);
                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                var aimAssist = player.EnsureAimAssist();
                aimAssist.SetCameraOverride(cam, orbitCam);

                // Ally (same team 1)
                CreatePlayerEntity("Ally", new Vector3(0f, 0f, 3f), 1, false, 10, 100, cleanup);
                // Dead enemy
                CreatePlayerEntity("DeadEnemy", new Vector3(0f, 0f, 4f), 2, false, 0, 100, cleanup);
                // Invulnerable enemy
                var foxEnemy = CreatePlayerEntity("InvulnEnemy", new Vector3(0f, 0f, 4.5f), 2, false, 20, 100, cleanup);
                foxEnemy.SetInvulnerable(true);
                // Off-screen enemy (behind camera)
                CreatePlayerEntity("BehindEnemy", new Vector3(0f, 0f, -10f), 2, false, 20, 100, cleanup);
                // Far out-of-screen-radius enemy (within 7m range, but far off to the right edge > 0.62 radius)
                CreatePlayerEntity("EdgeEnemy", new Vector3(5.5f, 0f, 3.5f), 2, false, 20, 100, cleanup);
                // Out-of-range enemy (> AttackRange 2m + 5m = 7m)
                CreatePlayerEntity("TooFarEnemy", new Vector3(0f, 0f, 7.4f), 2, false, 20, 100, cleanup);

                Assert.IsFalse(aimAssist.TriggerAimAssist(true, cam), "No eligible target should be locked.");
                Assert.IsFalse(aimAssist.IsLocked);

                // Valid enemy inside enlarged screen center radius (screenDist ~ 0.48 <= 0.62) and <= 7m
                var validEnemy = CreatePlayerEntity("ValidEnemy", new Vector3(2.5f, 0f, 5.0f), 2, false, 100, 100, cleanup);
                Assert.IsTrue(aimAssist.TriggerAimAssist(true, cam), "Target within enlarged screen assist radius (0.62) should be locked.");
                Assert.AreSame(validEnemy, aimAssist.CurrentTargetPlayerEntity);
            }
            finally
            {
                GameSettings.AimAssistPriority = originalPriority;
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_AttackRangePlusFiveMetersRule_AndHsinConfig()
        {
            var cleanup = new List<GameObject>();
            try
            {
                // Verify Hsin prefab & Hsin-config.json attackRange = 2m -> AimAssist max range = 7m
                var hsinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Champions/Hsin/Hsin.prefab");
                Assert.NotNull(hsinPrefab, "Missing Hsin.prefab");
                var hsinEntity = hsinPrefab.GetComponent<PlayerEntity>();
                Assert.NotNull(hsinEntity, "Hsin.prefab missing PlayerEntity");
                Assert.AreEqual(2.0f, hsinEntity.AttackRange, 0.001f, "Hsin AttackRange must be 2m.");

                // Verify center reticle OnGUI was removed
                Assert.IsNull(typeof(PlayerAimAssist).GetMethod("OnGUI", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public),
                    "Center screen dot (OnGUI) must be removed.");

                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);

                // Player with Hsin attackRange = 2m -> assist limit = 7m
                var shortRangePlayer = CreatePlayerEntity("HsinPlayer", Vector3.zero, 1, true, 100, 100, cleanup, attackRange: 2.0f);
                orbitCam.target = shortRangePlayer.transform;
                var shortAssist = shortRangePlayer.EnsureAimAssist();
                shortAssist.SetCameraOverride(cam, orbitCam);
                Assert.AreEqual(7.0f, shortAssist.MaxAssistRange, 0.001f);

                var enemyOut = CreatePlayerEntity("EnemyOut72", new Vector3(0f, 0f, 7.2f), 2, false, 100, 100, cleanup);
                Assert.IsFalse(shortAssist.TriggerAimAssist(true, cam), "Enemy at 7.2m must NOT be aimed when AttackRange=2m.");

                enemyOut.transform.position = new Vector3(0f, 0f, 6.9f);
                Assert.IsTrue(shortAssist.TriggerAimAssist(true, cam), "Enemy at 6.9m (<= 2m + 5m) MUST be aimed.");

                // Player with custom attackRange = 6m -> assist limit = 11m
                shortRangePlayer.gameObject.SetActive(false);
                var longRangePlayer = CreatePlayerEntity("RangedPlayer", Vector3.zero, 1, true, 100, 100, cleanup, attackRange: 6.0f);
                orbitCam.target = longRangePlayer.transform;
                var longAssist = longRangePlayer.EnsureAimAssist();
                longAssist.SetCameraOverride(cam, orbitCam);
                Assert.AreEqual(11.0f, longAssist.MaxAssistRange, 0.001f);

                enemyOut.transform.position = new Vector3(0f, 0f, 11.3f);
                Assert.IsFalse(longAssist.TriggerAimAssist(true, cam), "Enemy at 11.3m must NOT be aimed when AttackRange=6m.");

                enemyOut.transform.position = new Vector3(0f, 0f, 10.8f);
                Assert.IsTrue(longAssist.TriggerAimAssist(true, cam), "Enemy at 10.8m (<= 6m + 5m) MUST be aimed.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_LockDurationExpiresAfterThreeSeconds()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var player = CreatePlayerEntity("LocalPlayer", Vector3.zero, 1, true, 100, 100, cleanup);
                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                var aimAssist = player.EnsureAimAssist();
                aimAssist.SetCameraOverride(cam, orbitCam);

                var enemy = CreatePlayerEntity("Enemy", new Vector3(0f, 0f, 4.0f), 2, false, 100, 100, cleanup);
                Assert.IsTrue(aimAssist.TriggerAimAssist(true, cam));
                Assert.IsTrue(aimAssist.IsLocked);
                Assert.AreEqual(3.0f, aimAssist.LockTimeRemaining, 0.01f);

                aimAssist.TickAimAssist(1.5f, cam);
                Assert.IsTrue(aimAssist.IsLocked);
                Assert.AreEqual(1.5f, aimAssist.LockTimeRemaining, 0.01f);

                aimAssist.TickAimAssist(1.6f, cam);
                Assert.IsFalse(aimAssist.IsLocked, "Lock must end after 3 seconds.");
                Assert.IsNull(aimAssist.CurrentTarget);

                // Re-lock and kill target mid-lock -> immediately unlocks
                Assert.IsTrue(aimAssist.TriggerAimAssist(true, cam));
                Assert.IsTrue(aimAssist.IsLocked);
                enemy.SetHealth(0);
                aimAssist.TickAimAssist(0.1f, cam);
                Assert.IsFalse(aimAssist.IsLocked, "Lock must clear immediately if locked target dies.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_MidLockSwitchAndTieBreaker()
        {
            var cleanup = new List<GameObject>();
            var originalPriority = GameSettings.AimAssistPriority;
            try
            {
                GameSettings.AimAssistPriority = AimAssistTargetPriority.NearestToPlayer;
                var player = CreatePlayerEntity("LocalPlayer", Vector3.zero, 1, true, 100, 100, cleanup);
                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                var aimAssist = player.EnsureAimAssist();
                aimAssist.SetCameraOverride(cam, orbitCam);

                var enemyA = CreatePlayerEntity("EnemyA", new Vector3(0.35f, 0f, 4.5f), 2, false, 100, 100, cleanup);
                var enemyB = CreatePlayerEntity("EnemyB", new Vector3(-0.1f, 0f, 4.5f), 2, false, 100, 100, cleanup);

                // Equal distance -> tie breaker picks EnemyB (closer to center of screen)
                Assert.IsTrue(aimAssist.TriggerAimAssist(true, cam));
                Assert.AreSame(enemyB, aimAssist.CurrentTargetPlayerEntity, "Tie-breaker should pick target closer to screen center.");

                // EnemyA moves substantially closer to player (2.2m vs 4.5m) -> after switch cooldown, switches to EnemyA
                enemyA.transform.position = new Vector3(0f, 0f, 2.2f);
                aimAssist.TickAimAssist(0.3f, cam);
                Assert.AreSame(enemyA, aimAssist.CurrentTargetPlayerEntity, "Mid-lock should switch to nearer target under NearestToPlayer.");
            }
            finally
            {
                GameSettings.AimAssistPriority = originalPriority;
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_CameraTurnsNonLinearlyFastToSlow_YieldsToPan_AndSlowlyReturns()
        {
            var cleanup = new List<GameObject>();
            var originalPriority = GameSettings.AimAssistPriority;
            var originalStrength = GameSettings.AimAssistStrength;
            try
            {
                GameSettings.AimAssistPriority = AimAssistTargetPriority.NearestToPlayer;
                GameSettings.AimAssistStrength = 100f;
                var player = CreatePlayerEntity("LocalPlayer", Vector3.zero, 1, true, 100, 100, cleanup);
                var cam = CreateTestCamera(new Vector3(0f, 2f, -3.5f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                orbitCam.SetRotationInstant(180f, 80f); // Facing +Z

                var aimAssist = player.EnsureAimAssist();
                aimAssist.SetCameraOverride(cam, orbitCam);

                // Place enemy inside <= 7m and within screen-center assist radius, off-center to the right
                var enemy = CreatePlayerEntity("EnemyRight", new Vector3(1.6f, 0f, 4.3f), 2, false, 100, 100, cleanup);
                Assert.IsTrue(aimAssist.TriggerAimAssist(true, cam));
                Assert.AreSame(enemy, aimAssist.CurrentTargetPlayerEntity);

                // Verify fast-start -> gradual deceleration (non-linear ease-out) over 3 equal time windows
                float step1 = 0f, step2 = 0f, step3 = 0f;
                for (int i = 0; i < 15; i++)
                {
                    float prev = orbitCam.CurrentYaw;
                    aimAssist.TickAimAssist(0.02f, cam);
                    orbitCam.StepCameraImmediateForTest(0.02f);
                    float d = Mathf.Abs(Mathf.DeltaAngle(prev, orbitCam.CurrentYaw));
                    if (i < 5) step1 += d;
                    else if (i < 10) step2 += d;
                    else step3 += d;
                }

                Assert.Greater(step1, step2, $"Camera should start fast then slow down (win1={step1:F2} vs win2={step2:F2}).");
                Assert.Greater(step2, step3, $"Camera should keep decelerating (win2={step2:F2} vs win3={step3:F2}).");

                // Finish converging
                for (int i = 0; i < 20; i++)
                {
                    aimAssist.TickAimAssist(0.02f, cam);
                    orbitCam.StepCameraImmediateForTest(0.02f);
                }

                orbitCam.ComputeAimAssistAngles(player.transform.position + orbitCam.targetOffset, enemy.GetAimWorldPosition(), out float targetDesiredYaw, out _);
                float engagedError = Mathf.Abs(Mathf.DeltaAngle(orbitCam.CurrentYaw, targetDesiredYaw));
                Assert.Less(engagedError, 2.0f, $"Camera did not turn toward locked target (yaw error {engagedError:F2} deg).");

                // Player manually pans mouse away (+20 delta -> +50 deg yaw)
                orbitCam.ApplyManualMouseDelta(new Vector2(20f, 0f), 0.02f);
                Assert.IsTrue(orbitCam.IsAimAssistManualPanActive, "Manual pan flag should activate when player moves mouse.");
                float pannedYaw = orbitCam.TargetYaw;
                float pannedError = Mathf.Abs(Mathf.DeltaAngle(pannedYaw, targetDesiredYaw));
                Assert.Greater(pannedError, 25.0f, "Camera failed to pan away under player mouse input.");

                // While inside manualPanReturnDelay, camera must NOT fight player mouse
                orbitCam.StepCameraImmediateForTest(0.05f);
                Assert.AreEqual(pannedYaw, orbitCam.TargetYaw, 0.5f, "Camera must yield to mouse during manualPanReturnDelay.");

                // Wait out manualPanReturnDelay (0.35s) with no mouse movement -> camera enters slow return
                for (int i = 0; i < 20; i++)
                {
                    orbitCam.ApplyManualMouseDelta(Vector2.zero, 0.02f);
                    aimAssist.TickAimAssist(0.02f, cam);
                    orbitCam.StepCameraImmediateForTest(0.02f);
                }

                Assert.IsTrue(orbitCam.IsAimAssistReturningFromPan, "Camera should slowly pan back to locked target after mouse stops.");
                float midReturnError = Mathf.Abs(Mathf.DeltaAngle(orbitCam.CurrentYaw, targetDesiredYaw));
                Assert.Less(midReturnError, pannedError - 5f, "Camera did not start panning back toward target.");

                // Continue stepping -> continues smoothly returning back to locked target
                for (int i = 0; i < 80; i++)
                {
                    aimAssist.TickAimAssist(0.02f, cam);
                    orbitCam.StepCameraImmediateForTest(0.02f);
                }

                float finalReturnError = Mathf.Abs(Mathf.DeltaAngle(orbitCam.CurrentYaw, targetDesiredYaw));
                Assert.Less(finalReturnError, 2.0f, $"Camera did not finish returning to target (remaining error {finalReturnError:F2} deg).");
            }
            finally
            {
                GameSettings.AimAssistPriority = originalPriority;
                GameSettings.AimAssistStrength = originalStrength;
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_AimAssistStrengthSlider_ZeroSkipsCamera_LowerIsSlower()
        {
            var cleanup = new List<GameObject>();
            var originalStrength = GameSettings.AimAssistStrength;
            try
            {
                var player = CreatePlayerEntity("LocalPlayer", Vector3.zero, 1, true, 100, 100, cleanup);
                var cam = CreateTestCamera(new Vector3(0f, 2f, -3.5f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                orbitCam.SetRotationInstant(180f, 80f);

                var aimAssist = player.EnsureAimAssist();
                aimAssist.SetCameraOverride(cam, orbitCam);

                var enemy = CreatePlayerEntity("EnemyRight", new Vector3(1.6f, 0f, 4.3f), 2, false, 100, 100, cleanup);

                // 1. Strength = 0: target is still selected & locked, indicator shows, camera does NOT rotate
                GameSettings.AimAssistStrength = 0f;
                Assert.IsTrue(aimAssist.TriggerAimAssist(true, cam));
                Assert.AreSame(enemy, aimAssist.CurrentTargetPlayerEntity);
                float initialYaw = orbitCam.CurrentYaw;
                for (int i = 0; i < 10; i++)
                {
                    orbitCam.StepCameraImmediateForTest(0.02f);
                }
                Assert.AreEqual(initialYaw, orbitCam.CurrentYaw, 0.001f, "At strength 0, camera must NOT rotate to pin target.");

                // 2. Strength = 20 vs 100: lower slider value rotates strictly slower than 100
                GameSettings.AimAssistStrength = 20f;
                orbitCam.SetRotationInstant(180f, 80f);
                Assert.IsTrue(aimAssist.TriggerAimAssist(true, cam));
                for (int i = 0; i < 5; i++)
                {
                    orbitCam.StepCameraImmediateForTest(0.02f);
                }
                float movedAt20 = Mathf.Abs(Mathf.DeltaAngle(180f, orbitCam.CurrentYaw));

                GameSettings.AimAssistStrength = 100f;
                orbitCam.SetRotationInstant(180f, 80f);
                Assert.IsTrue(aimAssist.TriggerAimAssist(true, cam));
                for (int i = 0; i < 5; i++)
                {
                    orbitCam.StepCameraImmediateForTest(0.02f);
                }
                float movedAt100 = Mathf.Abs(Mathf.DeltaAngle(180f, orbitCam.CurrentYaw));

                Assert.Greater(movedAt20, 0.5f, "Strength 20 should still rotate camera slowly.");
                Assert.Greater(movedAt100, movedAt20 * 2.0f, $"Strength 100 ({movedAt100:F2}) should be noticeably faster than 20 ({movedAt20:F2}).");
            }
            finally
            {
                GameSettings.AimAssistStrength = originalStrength;
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_IndicatorCreatesPillarAndArrowAndHidesOnUnlock()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var player = CreatePlayerEntity("LocalPlayer", Vector3.zero, 1, true, 100, 100, cleanup);
                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                var aimAssist = player.EnsureAimAssist();
                aimAssist.SetCameraOverride(cam, orbitCam);

                var enemy = CreatePlayerEntity("Enemy", new Vector3(0f, 0f, 4.0f), 2, false, 100, 100, cleanup);
                Assert.IsTrue(aimAssist.TriggerAimAssist(true, cam));

                aimAssist.RefreshLockIndicator(0.016f, cam);
                var indicator = UnityEngine.Object.FindAnyObjectByType<AimAssistLockIndicator>();
                Assert.NotNull(indicator, "AimAssistLockIndicator was not created.");
                Assert.IsTrue(indicator.IsVisible, "Indicator must be visible when locked.");
                Assert.NotNull(indicator.transform.Find("AimAssist_LightPillar"), "Missing red light pillar visual.");
                Assert.IsNull(indicator.transform.Find("AimAssist_LockArrow"), "Lock arrow must be removed from AimAssist indicator.");
                Assert.NotNull(indicator.transform.Find("AimAssist_LockRing"), "Missing red lock countdown ring visual.");

                aimAssist.ClearLock();
                Assert.IsFalse(indicator.IsVisible, "Indicator must hide when lock is cleared.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_SettingsOverlayUI_UpdatesPriorityAndStrengthSlider()
        {
            var cleanup = new List<GameObject>();
            var originalPriority = GameSettings.AimAssistPriority;
            var originalStrength = GameSettings.AimAssistStrength;
            try
            {
                var canvasGo = new GameObject("TestCanvas", typeof(Canvas));
                cleanup.Add(canvasGo);

                var overlay = SettingsOverlayUI.Create(canvasGo.transform, null, "ĐÓNG", () => { });
                overlay.Show();

                var btnNearest = overlay.transform.Find("SettingsCard/AimAssistPriorityRow/BtnAimPriority_NearestToPlayer")?.GetComponent<Button>();
                var btnLowestHp = overlay.transform.Find("SettingsCard/AimAssistPriorityRow/BtnAimPriority_LowestHealth")?.GetComponent<Button>();
                var btnLowestPct = overlay.transform.Find("SettingsCard/AimAssistPriorityRow/BtnAimPriority_LowestHealthPercent")?.GetComponent<Button>();
                var strengthSlider = overlay.transform.Find("SettingsCard/AimAssistStrengthRow/Slider_AimAssistStrength")?.GetComponent<Slider>();

                Assert.NotNull(btnNearest, "Missing option 1 button in SettingsOverlayUI.");
                Assert.NotNull(btnLowestHp, "Missing option 2 button in SettingsOverlayUI.");
                Assert.NotNull(btnLowestPct, "Missing option 3 button in SettingsOverlayUI.");
                Assert.NotNull(strengthSlider, "Missing Aim Assist 0..100 slider in SettingsOverlayUI.");
                Assert.AreEqual(0f, strengthSlider.minValue, 0.001f);
                Assert.AreEqual(100f, strengthSlider.maxValue, 0.001f);

                btnLowestHp.onClick.Invoke();
                Assert.AreEqual(AimAssistTargetPriority.LowestHealth, GameSettings.AimAssistPriority);

                btnLowestPct.onClick.Invoke();
                Assert.AreEqual(AimAssistTargetPriority.LowestHealthPercent, GameSettings.AimAssistPriority);

                btnNearest.onClick.Invoke();
                Assert.AreEqual(AimAssistTargetPriority.NearestToPlayer, GameSettings.AimAssistPriority);

                strengthSlider.value = 0f;
                Assert.AreEqual(0f, GameSettings.AimAssistStrength, 0.001f);

                strengthSlider.value = 45f;
                Assert.AreEqual(45f, GameSettings.AimAssistStrength, 0.001f);

                strengthSlider.value = 100f;
                Assert.AreEqual(100f, GameSettings.AimAssistStrength, 0.001f);
            }
            finally
            {
                GameSettings.AimAssistPriority = originalPriority;
                GameSettings.AimAssistStrength = originalStrength;
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_CustomIAimAssistTarget_AndHsinCombatBridge()
        {
            var cleanup = new List<GameObject>();
            DummyTarget custom = null;
            try
            {
                var player = CreatePlayerEntity("LocalHsin", Vector3.zero, 1, true, 100, 100, cleanup);
                var combat = player.gameObject.AddComponent<HsinCombat>();
                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                var aimAssist = player.EnsureAimAssist();
                aimAssist.SetCameraOverride(cam, orbitCam);

                var dummyGo = new GameObject("TrainingDummy");
                dummyGo.transform.position = new Vector3(0f, 0f, 4.2f);
                cleanup.Add(dummyGo);

                custom = new DummyTarget { Go = dummyGo, CurrentHealth = 25, MaxHealth = 100, Hostile = true };
                AimAssistTargetRegistry.Register(custom);

                Assert.IsTrue(combat.TriggerTargetedAbilityAimAssist("Spell2"));
                Assert.IsTrue(aimAssist.IsLocked);
                Assert.AreSame(custom, aimAssist.CurrentTarget);
            }
            finally
            {
                if (custom != null) AimAssistTargetRegistry.Unregister(custom);
                Cleanup(cleanup);
            }
        }

        private static HsinMovement CreateHsinTestActor(Vector3 pos, List<GameObject> cleanup, out PlayerEntity entity, out PlayerAimAssist aimAssist, float attackRange = 2.0f)
        {
            var go = new GameObject("HsinTestActor");
            go.transform.position = pos;
            cleanup.Add(go);

            var cc = go.AddComponent<CharacterController>();
            cc.height = 1.7f;
            cc.radius = 0.35f;
            cc.center = new Vector3(0f, 0.85f, 0f);

            entity = go.AddComponent<PlayerEntity>();
            var stats = new PlayerStatsDefinition { hp = 100, moveSpeed = 6.0f, attackRange = attackRange };
            var jsonAsset = new TextAsset(JsonUtility.ToJson(stats));
            jsonAsset.hideFlags = HideFlags.DontSave;
            var field = typeof(PlayerEntity).GetField("championConfigJson", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            field?.SetValue(entity, jsonAsset);
            entity.Configure("HsinTestActor", 1, true, 100);

            aimAssist = entity.EnsureAimAssist();
            var movement = go.AddComponent<HsinMovement>();
            movement.gravity = 0f; // Keep planar test deterministic without requiring ground collider
            return movement;
        }

        [Test]
        public static void Test_OutOfRangeBasicAttack_ApproachesToAttackRangeBeforeSwinging()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var movement = CreateHsinTestActor(Vector3.zero, cleanup, out var player, out var aimAssist, attackRange: 2.0f);
                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                movement.cameraTransform = cam.transform;
                aimAssist.SetCameraOverride(cam, orbitCam);

                // Enemy at 5.0m: inside AimAssist (7m), outside AttackRange (2m)
                var enemy = CreatePlayerEntity("Enemy5m", new Vector3(0f, 0f, 5.0f), 2, false, 100, 100, cleanup);

                // Click attack -> locks enemy and starts running toward enemy instead of swinging early
                movement.StepCombatAndMovementForTest(Vector2.zero, attackDown: true, dt: 0.02f, overrideCamera: cam);
                Assert.IsTrue(aimAssist.IsLocked, "Enemy within 7m should be locked by Aim Assist.");
                Assert.AreSame(enemy, aimAssist.CurrentTargetPlayerEntity);
                Assert.IsTrue(aimAssist.IsApproachingTarget, "Hsin should start auto-approaching when target is outside 2m attack range.");
                Assert.AreEqual(0, movement.ExecutedAttackCount, "Must NOT execute basic attack while still 5m away.");

                // Step frames -> Hsin runs forward toward enemy until <= 2m, then executes attack
                for (int i = 0; i < 60 && movement.ExecutedAttackCount == 0; i++)
                {
                    aimAssist.TickAimAssist(0.02f, cam);
                    movement.StepCombatAndMovementForTest(Vector2.zero, attackDown: false, dt: 0.02f, overrideCamera: cam);
                }

                float finalDist = Vector3.Distance(player.transform.position, enemy.transform.position);
                Assert.AreEqual(1, movement.ExecutedAttackCount, "Hsin must execute basic attack once entering attack range.");
                Assert.LessOrEqual(finalDist, 2.05f, $"Hsin should have approached within attack range (dist={finalDist:F2}m).");
                Assert.IsFalse(aimAssist.IsApproachingTarget, "Approach state must clear once attack executes.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_OutOfRangeTargetedSkill_ApproachesToSkillRangeThenFires()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var movement = CreateHsinTestActor(Vector3.zero, cleanup, out var player, out var aimAssist, attackRange: 2.0f);
                var combat = player.gameObject.AddComponent<HsinCombat>();
                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                movement.cameraTransform = cam.transform;
                aimAssist.SetCameraOverride(cam, orbitCam);

                var enemy = CreatePlayerEntity("Enemy55m", new Vector3(0f, 0f, 5.5f), 2, false, 100, 100, cleanup);

                IAimAssistTarget firedTarget = null;
                AimAssistActionResult result = combat.RequestTargetedAbilityAimAssist(
                    "Spell2",
                    abilityRange: 2.5f,
                    onReadyToExecute: t => firedTarget = t,
                    overrideCamera: cam);

                Assert.AreEqual(AimAssistActionResult.Approaching, result, "Out-of-range targeted skill must enter Approaching.");
                Assert.IsNull(firedTarget, "Skill callback must NOT fire before entering 2.5m skill range.");
                Assert.IsTrue(aimAssist.IsApproachingTarget);

                for (int i = 0; i < 60 && firedTarget == null; i++)
                {
                    aimAssist.TickAimAssist(0.02f, cam);
                    movement.StepCombatAndMovementForTest(Vector2.zero, attackDown: false, dt: 0.02f, overrideCamera: cam);
                }

                float finalDist = Vector3.Distance(player.transform.position, enemy.transform.position);
                Assert.AreSame(enemy, firedTarget, "Targeted skill must fire once Hsin runs into skill range.");
                Assert.LessOrEqual(finalDist, 2.55f, $"Hsin should have reached skill range 2.5m (dist={finalDist:F2}m).");
                Assert.IsFalse(aimAssist.IsApproachingTarget);
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_ManualMoveAwayCancelsAutoApproach()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var movement = CreateHsinTestActor(Vector3.zero, cleanup, out var player, out var aimAssist, attackRange: 2.0f);
                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                movement.cameraTransform = cam.transform;
                aimAssist.SetCameraOverride(cam, orbitCam);

                CreatePlayerEntity("Enemy5m", new Vector3(0f, 0f, 5.0f), 2, false, 100, 100, cleanup);

                movement.StepCombatAndMovementForTest(Vector2.zero, attackDown: true, dt: 0.02f, overrideCamera: cam);
                Assert.IsTrue(aimAssist.IsApproachingTarget);

                // Player presses S (backward away from enemy) without clicking -> cancels auto-approach
                movement.StepCombatAndMovementForTest(new Vector2(0f, -1f), attackDown: false, dt: 0.02f, overrideCamera: cam);
                Assert.IsFalse(aimAssist.IsApproachingTarget, "Pressing movement away from target must cancel auto-approach.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_RapidClickWithMovement_MovesBrieflyBeforeNextAttack()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var movement = CreateHsinTestActor(Vector3.zero, cleanup, out var player, out var aimAssist, attackRange: 2.0f);
                movement.moveStepBetweenAttacksDuration = 0.25f;
                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                movement.cameraTransform = cam.transform;
                aimAssist.SetCameraOverride(cam, orbitCam);

                // Enemy within attack range (1.5m)
                CreatePlayerEntity("CloseEnemy", new Vector3(0f, 0f, 1.5f), 2, false, 100, 100, cleanup);

                // Attack 1 executes immediately
                movement.StepCombatAndMovementForTest(Vector2.zero, attackDown: true, dt: 0.02f, overrideCamera: cam);
                Assert.AreEqual(1, movement.ExecutedAttackCount);
                movement.ForceBeginAttackLockForTest(inAir: false);

                // During Attack 1, player holds Right (D) and clicks rapidly -> click is buffered, does NOT immediately chain Attack 2
                for (int i = 0; i < 5; i++)
                {
                    movement.StepCombatAndMovementForTest(new Vector2(1f, 0f), attackDown: true, dt: 0.02f, overrideCamera: cam);
                }
                Assert.AreEqual(1, movement.ExecutedAttackCount, "Rapid click while holding move during Attack 1 must buffer instead of blocking movement.");
                Assert.IsTrue(movement.HasBufferedAttack);

                // Attack 1 finishes -> opens short movement window (0.25s)
                movement.ForceEndAttackLockForTest();
                Assert.Greater(movement.InterAttackMoveRemaining, 0.20f);

                float startX = player.transform.position.x;
                // Keep holding Right + spamming click for 0.16s (< 0.25s): character MUST move right without firing Attack 2 yet
                for (int i = 0; i < 8; i++)
                {
                    movement.StepCombatAndMovementForTest(new Vector2(1f, 0f), attackDown: true, dt: 0.02f, overrideCamera: cam);
                }
                Assert.AreEqual(1, movement.ExecutedAttackCount, "Must finish brief movement step before launching Attack 2.");
                Assert.Greater(player.transform.position.x - startX, 0.20f, "Player must actually move during the inter-attack movement step.");

                // Continue for another 0.16s (past 0.25s total) -> buffered Attack 2 executes
                for (int i = 0; i < 8 && movement.ExecutedAttackCount < 2; i++)
                {
                    movement.StepCombatAndMovementForTest(new Vector2(1f, 0f), attackDown: true, dt: 0.02f, overrideCamera: cam);
                }
                Assert.AreEqual(2, movement.ExecutedAttackCount, "Buffered Attack 2 must execute right after the brief movement step completes.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_RapidClickWhileStandingStill_DoesNotWaitForMoveStep()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var movement = CreateHsinTestActor(Vector3.zero, cleanup, out var player, out var aimAssist, attackRange: 2.0f);
                movement.moveStepBetweenAttacksDuration = 0.25f;
                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                movement.cameraTransform = cam.transform;
                aimAssist.SetCameraOverride(cam, orbitCam);

                CreatePlayerEntity("CloseEnemy", new Vector3(0f, 0f, 1.5f), 2, false, 100, 100, cleanup);

                movement.StepCombatAndMovementForTest(Vector2.zero, attackDown: true, dt: 0.02f, overrideCamera: cam);
                Assert.AreEqual(1, movement.ExecutedAttackCount);
                movement.ForceBeginAttackLockForTest(inAir: false);
                movement.ForceEndAttackLockForTest();

                // Standing still (no WASD): clicking executes Attack 2 immediately without waiting for moveStepBetweenAttacksDuration
                movement.StepCombatAndMovementForTest(Vector2.zero, attackDown: true, dt: 0.02f, overrideCamera: cam);
                Assert.AreEqual(2, movement.ExecutedAttackCount, "Standing-still clicks must chain immediately without artificial move delay.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        private static HsinMovement InstantiateRealHsinForTest(Vector3 pos, List<GameObject> cleanup, out PlayerEntity entity, out PlayerAimAssist aimAssist)
        {
            var hsinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Champions/Hsin/Hsin.prefab");
            Assert.NotNull(hsinPrefab, "Missing Assets/Champions/Hsin/Hsin.prefab.");

            GameObject go = UnityEngine.Object.Instantiate(hsinPrefab, pos, Quaternion.identity);
            go.SetActive(true);
            cleanup.Add(go);

            var movement = go.GetComponent<HsinMovement>();
            Assert.NotNull(movement, "Hsin.prefab missing HsinMovement.");

            var awakeMi = typeof(HsinMovement).GetMethod("Awake", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var startMi = typeof(HsinMovement).GetMethod("Start", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            awakeMi?.Invoke(movement, null);
            startMi?.Invoke(movement, null);

            movement.ConfigureAsPlayer("HsinRealTest", 1, true, 100);
            movement.gravity = 0f;

            entity = movement.Entity;
            Assert.NotNull(entity, "HsinMovement missing PlayerEntity.");
            aimAssist = entity.EnsureAimAssist();
            Assert.NotNull(movement.animator, "HsinMovement missing real Animator.");
            return movement;
        }

        private static void TeleportActorForTest(HsinMovement movement, Vector3 pos)
        {
            var cc = movement.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            movement.transform.position = pos;
            if (cc != null) cc.enabled = true;
        }

        [Test]
        public static void Test_AllAttackAnimations_UnlockAtHalfProgress_ForMoveAndOtherActions()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var movement = InstantiateRealHsinForTest(Vector3.zero, cleanup, out var player, out var aimAssist);
                movement.attackCancelNormalizedTime = 0.5f;
                Assert.AreEqual(0.28f, movement.attackMovePauseDuration, 0.01f, "Hsin.prefab attackMovePauseDuration should be increased to ~0.28s.");
                Assert.LessOrEqual(movement.attackMovePauseSpeedRatio, 0.05f, "Hsin.prefab attackMovePauseSpeedRatio should sharply brake speed during the hitch.");
                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                movement.cameraTransform = cam.transform;
                aimAssist.SetCameraOverride(cam, orbitCam);

                var groundAttacks = new[] { "Attack1", "Attack2", "Attack3", "Attack4" };
                int runHash = Animator.StringToHash("Run");

                foreach (string stateName in groundAttacks)
                {
                    int stateHash = Animator.StringToHash(stateName);
                    Assert.IsTrue(movement.animator.HasState(0, stateHash), $"Animator missing attack state '{stateName}'.");

                    // Đặt nhân vật về trạng thái bắt đầu animation đánh này (normalizedTime = 0)
                    TeleportActorForTest(movement, Vector3.zero);
                    movement.animator.ResetTrigger("Attack");
                    movement.animator.SetBool("Grounded", true);
                    movement.animator.SetInteger("Gait", 0);
                    movement.animator.SetBool("IsMoving", false);
                    movement.animator.Play(stateHash, 0, 0f);
                    movement.animator.Update(0f);
                    movement.ForceBeginAttackLockForTest(inAir: false);

                    float startX = movement.transform.position.x;
                    bool verifiedBriefHitch = false;
                    float unlockedAtTime = -1f;
                    float elapsed = 0f;

                    for (int step = 0; step < 80; step++)
                    {
                        elapsed += 0.02f;
                        movement.StepFullFrameWithAnimatorForTest(
                            moveInput: new Vector2(1f, 0f),
                            attackDown: false,
                            dt: 0.02f,
                            overrideCamera: cam,
                            forceGrounded: true);

                        if (movement.IsAttackMovePaused)
                        {
                            if (elapsed <= 0.24f)
                                verifiedBriefHitch = true;
                        }
                        else
                        {
                            unlockedAtTime = elapsed;
                            break;
                        }
                    }

                    Assert.IsTrue(verifiedBriefHitch, $"[{stateName}] Should hitch clearly at attack start.");
                    Assert.GreaterOrEqual(unlockedAtTime, 0.24f, $"[{stateName}] Attack hitch ended too early ({unlockedAtTime:F2}s).");
                    Assert.LessOrEqual(unlockedAtTime, 0.34f, $"[{stateName}] Attack hitch lasted too long ({unlockedAtTime:F2}s); should resume moving right after ~0.28s.");
                    Assert.IsTrue(movement.IsAttackCooldownActive, $"[{stateName}] Attack chain cooldown (1/2 anim) should still prevent instant attack spam right after micro-hitch.");

                    // Tiếp tục giữ di chuyển vài frame ngay sau khoảnh khắc khựng ->
                    // nhân vật di chuyển tiếp ngay lập tức NHƯNG animation đánh vẫn tiếp tục phát (không bị cắt ngang!)
                    for (int step = 0; step < 8; step++)
                    {
                        movement.StepFullFrameWithAnimatorForTest(
                            moveInput: new Vector2(1f, 0f),
                            attackDown: false,
                            dt: 0.02f,
                            overrideCamera: cam,
                            forceGrounded: true);
                    }

                    Assert.Greater(movement.transform.position.x - startX, 0.20f,
                        $"[{stateName}] Player must continue moving right after the brief micro-hitch.");

                    var curMidAttack = movement.animator.GetCurrentAnimatorStateInfo(0);
                    Assert.AreEqual(stateHash, curMidAttack.shortNameHash,
                        $"[{stateName}] Attack animation must keep playing (not cut short) while player resumes moving.");
                    Assert.IsFalse(movement.animator.IsInTransition(0),
                        $"[{stateName}] Attack animation should not prematurely transition away before finishing.");

                    // Tiếp tục chạy đến khi animation đánh phát hết (exitTime = 0.92) -> tự chuyển mượt sang AttackN-To-Run / Run
                    bool finishedAttackNaturally = false;
                    for (int step = 0; step < 80; step++)
                    {
                        movement.StepFullFrameWithAnimatorForTest(
                            moveInput: new Vector2(1f, 0f),
                            attackDown: false,
                            dt: 0.02f,
                            overrideCamera: cam,
                            forceGrounded: true);

                        var curLater = movement.animator.GetCurrentAnimatorStateInfo(0);
                        bool inTransLater = movement.animator.IsInTransition(0);
                        if (curLater.shortNameHash != stateHash || inTransLater)
                        {
                            finishedAttackNaturally = true;
                            break;
                        }
                    }

                    Assert.IsTrue(finishedAttackNaturally,
                        $"[{stateName}] Attack animation should finish naturally and transition out to movement.");
                    Assert.AreNotEqual(0, runHash);
                }

                // Kiểm tra Jump-Attack KHÔNG áp dụng mở khóa ở mốc 1/2: phải khóa qua 0.5..0.85,
                // tiếp tục khóa nếu animation đã hết mà vẫn đang trên không (không lặp Jump-Attack khi spam click),
                // và chỉ mở khóa khi ĐÃ kết thúc animation Jump-Attack VÀ ĐÃ tiếp đất.
                int jumpAttackHash = Animator.StringToHash("Jump-Attack");
                Assert.IsTrue(movement.animator.HasState(0, jumpAttackHash), "Animator missing 'Jump-Attack'.");
                TeleportActorForTest(movement, Vector3.zero);
                movement.animator.ResetTrigger("Attack");
                movement.animator.SetBool("Grounded", false);
                movement.animator.SetInteger("Gait", 0);
                movement.animator.SetBool("IsMoving", false);
                movement.animator.Play(jumpAttackHash, 0, 0f);
                movement.animator.Update(0f);
                movement.ForceBeginAttackLockForTest(inAir: true);

                int attackCountBeforeJumpAttack = movement.ExecutedAttackCount;
                float jumpStartX = movement.transform.position.x;
                bool verifiedStillLockedPastHalf = false;
                bool verifiedStillLockedAfterAnimWhileAirborne = false;
                bool jumpAttackUnlockedAfterLanding = false;
                int airbornePostAnimSteps = 0;
                for (int step = 0; step < 300; step++)
                {
                    bool simulateLanded = verifiedStillLockedAfterAnimWhileAirborne && airbornePostAnimSteps >= 10;
                    movement.StepFullFrameWithAnimatorForTest(
                        moveInput: new Vector2(1f, 0f),
                        attackDown: !simulateLanded,
                        dt: 0.02f,
                        overrideCamera: cam,
                        forceGrounded: simulateLanded);

                    var st = movement.animator.GetCurrentAnimatorStateInfo(0);
                    bool inTrans = movement.animator.IsInTransition(0);
                    var nextSt = inTrans ? movement.animator.GetNextAnimatorStateInfo(0) : st;
                    bool inJumpAttack = inTrans ? nextSt.shortNameHash == jumpAttackHash : st.shortNameHash == jumpAttackHash;

                    if (!inTrans && st.shortNameHash == jumpAttackHash && st.normalizedTime >= 0.55f && st.normalizedTime <= 0.85f)
                    {
                        verifiedStillLockedPastHalf = true;
                        Assert.IsTrue(movement.IsAttackLocked,
                            $"[Jump-Attack] Must NOT unlock at 1/2 animation (norm={st.normalizedTime:F2}).");
                        Assert.IsTrue(movement.IsJumpAttackLocked,
                            $"[Jump-Attack] IsJumpAttackLocked must remain true (norm={st.normalizedTime:F2}).");
                        Assert.Less(Mathf.Abs(movement.transform.position.x - jumpStartX), 0.01f,
                            $"[Jump-Attack] Must NOT move during second half of Jump-Attack (norm={st.normalizedTime:F2}).");
                        Assert.IsFalse(movement.HasBufferedAttack,
                            "[Jump-Attack] Clicks during Jump-Attack should be ignored, not buffered.");
                        Assert.AreEqual(attackCountBeforeJumpAttack, movement.ExecutedAttackCount,
                            "[Jump-Attack] Spam clicks during Jump-Attack must not re-trigger attack.");
                    }

                    if (verifiedStillLockedPastHalf && !inJumpAttack && !simulateLanded)
                    {
                        verifiedStillLockedAfterAnimWhileAirborne = true;
                        airbornePostAnimSteps++;
                        Assert.IsTrue(movement.IsAttackLocked,
                            "[Jump-Attack] Must remain locked after animation finishes while still airborne.");
                        Assert.IsTrue(movement.IsJumpAttackLocked,
                            "[Jump-Attack] IsJumpAttackLocked must stay true until landing.");
                        Assert.AreEqual(attackCountBeforeJumpAttack, movement.ExecutedAttackCount,
                            "[Jump-Attack] Spam clicks after animation ends mid-air must NOT chain another Jump-Attack.");
                        Assert.Less(Mathf.Abs(movement.transform.position.x - jumpStartX), 0.01f,
                            "[Jump-Attack] Must NOT move before landing on the ground.");
                    }

                    if (simulateLanded && !movement.IsAttackLocked)
                    {
                        jumpAttackUnlockedAfterLanding = true;
                        break;
                    }
                }

                Assert.IsTrue(verifiedStillLockedPastHalf, "[Jump-Attack] Did not verify lock staying active past 0.55..0.85 normalizedTime.");
                Assert.IsTrue(verifiedStillLockedAfterAnimWhileAirborne, "[Jump-Attack] Did not verify lock staying active after animation finished while still airborne.");
                Assert.IsTrue(jumpAttackUnlockedAfterLanding, "[Jump-Attack] Should unlock once the Jump-Attack animation finishes AND the player lands.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_HalfAnimationUnlock_ChainsStandingAttackAndMovingStepWithRealAnimator()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var movement = InstantiateRealHsinForTest(Vector3.zero, cleanup, out var player, out var aimAssist);
                movement.attackCancelNormalizedTime = 0.5f;
                movement.moveStepBetweenAttacksDuration = 0.25f;
                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                movement.cameraTransform = cam.transform;
                aimAssist.SetCameraOverride(cam, orbitCam);

                CreatePlayerEntity("CloseEnemy", new Vector3(0f, 0f, 1.5f), 2, false, 100, 100, cleanup);

                // 1. Đứng yên bấm đánh đòn 1 -> vào AttackN
                movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: true, dt: 0.02f, overrideCamera: cam, forceGrounded: true);
                Assert.AreEqual(1, movement.ExecutedAttackCount);
                Assert.IsTrue(movement.IsAttackLocked);

                // Đợi vào state đánh (~0.15..0.35 normalizedTime), bấm click tiếp khi đứng yên -> buffer, CHƯA đánh trước 1/2
                bool bufferedDuringFirstHalf = false;
                float chainedAtNorm = -1f;
                for (int i = 0; i < 200; i++)
                {
                    var stBefore = movement.animator.GetCurrentAnimatorStateInfo(0);
                    bool inTransBefore = movement.animator.IsInTransition(0);
                    bool clickNow = !bufferedDuringFirstHalf && !inTransBefore && stBefore.IsTag("Attack") && stBefore.normalizedTime >= 0.15f && stBefore.normalizedTime < 0.40f;

                    movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: clickNow, dt: 0.02f, overrideCamera: cam, forceGrounded: true);

                    if (clickNow)
                    {
                        bufferedDuringFirstHalf = true;
                        Assert.AreEqual(1, movement.ExecutedAttackCount, "Second attack must NOT fire before 1/2 of first attack.");
                        Assert.IsTrue(movement.HasBufferedAttack, "Click during first half should buffer.");
                    }

                    if (movement.ExecutedAttackCount == 2)
                    {
                        chainedAtNorm = stBefore.normalizedTime;
                        break;
                    }
                }

                Assert.IsTrue(bufferedDuringFirstHalf, "Did not observe first half of Attack 1.");
                Assert.AreEqual(2, movement.ExecutedAttackCount, "Buffered Attack 2 must execute right at 1/2 of Attack 1.");
                Assert.GreaterOrEqual(chainedAtNorm, 0.45f, $"Attack 2 fired too early (norm={chainedAtNorm:F2}).");
                Assert.Less(chainedAtNorm, 0.70f, $"Attack 2 waited too long (norm={chainedAtNorm:F2}); expected right around 0.5.");
                Assert.IsTrue(movement.IsAttackLocked, "Attack 2 must re-lock for its own first half (< 0.5).");

                // 2. Trong lúc đang phát đòn 2: vừa giữ phím D (sang phải) vừa click liên tục ->
                //    đợi đủ 1/2 đòn 2 -> mở khóa, bước di chuyển ngắn 0.25s -> rồi mới đánh đòn 3!
                float startX = player.transform.position.x;
                bool movedBeforeAttack3 = false;
                for (int i = 0; i < 250 && movement.ExecutedAttackCount < 3; i++)
                {
                    movement.StepFullFrameWithAnimatorForTest(new Vector2(1f, 0f), attackDown: true, dt: 0.02f, overrideCamera: cam, forceGrounded: true);
                    if (movement.ExecutedAttackCount == 2 && player.transform.position.x - startX > 0.20f)
                    {
                        movedBeforeAttack3 = true;
                    }
                }

                Assert.IsTrue(movedBeforeAttack3, "After 1/2 of Attack 2, Hsin must take a brief movement step while holding D + spam clicking.");
                Assert.AreEqual(3, movement.ExecutedAttackCount, "Attack 3 must fire after the brief movement step completes.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        private static void SetEntityStatsForTest(PlayerEntity entity, int hp, int ap, int ad = 0, float attackRange = 2f)
        {
            var stats = new PlayerStatsDefinition { hp = hp, ap = ap, ad = ad, moveSpeed = 6f, walkSpeed = 1.5f, sprintSpeed = 8f, attackRange = attackRange };
            var jsonAsset = new TextAsset(JsonUtility.ToJson(stats)) { hideFlags = HideFlags.DontSave };
            var jsonField = typeof(PlayerEntity).GetField("championConfigJson", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var loadedField = typeof(PlayerEntity).GetField("statsLoaded", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            jsonField?.SetValue(entity, jsonAsset);
            loadedField?.SetValue(entity, false);
            entity.SetHealth(hp, allowRevive: true);
        }

        [Test]
        public static void Test_TargetedSkill_TapSelectsAimedOrInRange_HoldShowsGoldenPointer()
        {
            var cleanup = new List<GameObject>();
            var savedPriority = GameSettings.AimAssistPriority;
            try
            {
                GameSettings.AimAssistPriority = AimAssistTargetPriority.NearestToPlayer;
                var player = CreatePlayerEntity("LocalCaster", Vector3.zero, 1, true, 100, 100, cleanup);
                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                var aimAssist = player.EnsureAimAssist();
                aimAssist.SetCameraOverride(cam, orbitCam);

                // EnemyCenter nằm ngay trung tâm màn hình (5m), EnemySide nằm ngoài tâm màn hình nhưng trong tầm chiêu 10m (3m phía sau/bên cạnh)
                var enemyCenter = CreatePlayerEntity("EnemyCenter", new Vector3(0f, 0f, 5.0f), 2, false, 100, 100, cleanup);
                var enemySide = CreatePlayerEntity("EnemySide", new Vector3(-3.0f, 0f, -1.0f), 2, false, 100, 100, cleanup);

                // 1. Bấm nhanh (Tap) khi CHƯA aim vào ai -> chọn mục tiêu tốt nhất trong tầm 10m (EnemySide gần nhất 3.16m)
                IAimAssistTarget tapExecuted = null;
                AimAssistActionResult tapRes1 = aimAssist.CommitTargetedSkill(
                    "Spell2",
                    abilityRangeOverride: 10f,
                    onReadyToExecute: t => tapExecuted = t,
                    fromHoldPreview: false,
                    overrideCamera: cam);
                Assert.AreEqual(AimAssistActionResult.ReadyToExecute, tapRes1);
                Assert.AreSame(enemySide, tapExecuted, "Tap without prior aim must pick best valid enemy in range.");

                // 2. Đang aim vào EnemyCenter -> Bấm nhanh (Tap) phải chọn chính EnemyCenter đang aim
                aimAssist.ClearLock();
                aimAssist.RequestTargetedAbilityOnTarget("AimLock", enemyCenter, 10f, null, cam, allowAutoApproach: false);
                Assert.AreSame(enemyCenter, aimAssist.CurrentTargetPlayerEntity);

                tapExecuted = null;
                AimAssistActionResult tapRes2 = aimAssist.CommitTargetedSkill(
                    "Spell2",
                    abilityRangeOverride: 10f,
                    onReadyToExecute: t => tapExecuted = t,
                    fromHoldPreview: false,
                    overrideCamera: cam);
                Assert.AreEqual(AimAssistActionResult.ReadyToExecute, tapRes2);
                Assert.AreSame(enemyCenter, tapExecuted, "Tap while aiming at a target must select the currently aimed target.");

                // 3. Giữ nút chiêu (Hold preview): EnemyCenter nằm trong bán kính trung tâm màn hình -> hiện con trỏ vàng trên đầu EnemyCenter
                aimAssist.ClearLock();
                IAimAssistTarget hovered = aimAssist.BeginTargetedSkillPreview("Spell2", 10f, cam);
                Assert.AreSame(enemyCenter, hovered, "Hold preview must pick target inside center screen radius.");
                Assert.IsTrue(aimAssist.IsPreviewingTargetedSkill);
                Assert.NotNull(aimAssist.PreviewPointer, "Golden pointer object must be created during hold preview.");
                Assert.IsTrue(aimAssist.PreviewPointer.IsVisible, "Golden pointer must be visible above target model.");
                Color gold = aimAssist.PreviewPointer.PointerColor;
                Assert.Greater(gold.r, 0.85f, "Pointer color must be golden (high R).");
                Assert.Greater(gold.g, 0.70f, "Pointer color must be golden (high G).");
                Assert.Less(gold.b, 0.35f, "Pointer color must be golden (low B).");

                // Kiểm tra dáng mũi tên dài (chiều cao > 2x chiều rộng) và tự phóng lớn khi nhìn từ xa
                Vector2 meshSize = aimAssist.PreviewPointer.PointerMeshSize;
                Assert.Greater(meshSize.y, meshSize.x * 2.0f, "Golden pointer arrow must be elongated (height > 2x width).");
                float nearScaleY = aimAssist.PreviewPointer.PointerLocalScale.y;
                float nearDistScale = aimAssist.PreviewPointer.LastDistanceScale;
                Vector3 savedCamPos = cam.transform.position;
                cam.transform.position = new Vector3(0f, 3.0f, -18f);
                aimAssist.PreviewPointer.ShowAndUpdate(enemyCenter, cam, 1f / 60f);
                float farScaleY = aimAssist.PreviewPointer.PointerLocalScale.y;
                float farDistScale = aimAssist.PreviewPointer.LastDistanceScale;
                Assert.Greater(farScaleY, nearScaleY * 1.5f, "Golden pointer must scale up significantly at far camera distances for readability.");
                Assert.Greater(farDistScale, nearDistScale * 1.5f, "LastDistanceScale must grow with camera distance.");
                cam.transform.position = savedCamPos;
                aimAssist.PreviewPointer.ShowAndUpdate(enemyCenter, cam, 1f / 60f);

                // Thả nút sau khi giữ -> ẩn con trỏ vàng và thi triển lên mục tiêu đã chọn
                IAimAssistTarget holdCommitted = null;
                AimAssistActionResult holdRes = aimAssist.CommitTargetedSkill(
                    "Spell2",
                    abilityRangeOverride: 10f,
                    onReadyToExecute: t => holdCommitted = t,
                    fromHoldPreview: true,
                    overrideCamera: cam);
                Assert.AreEqual(AimAssistActionResult.ReadyToExecute, holdRes);
                Assert.AreSame(enemyCenter, holdCommitted, "Releasing held skill must cast on golden-pointer target.");
                Assert.IsFalse(aimAssist.IsPreviewingTargetedSkill);
                Assert.IsFalse(aimAssist.PreviewPointer.IsVisible, "Golden pointer must hide after releasing skill.");
            }
            finally
            {
                GameSettings.AimAssistPriority = savedPriority;
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_HsinQ_NineSecondDuration_EarlyRecast_AndTwentyFourSecondCooldown()
        {
            var cleanup = new List<GameObject>();
            var spawnedVfx = new List<GameObject>();
            try
            {
                var hsinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Champions/Hsin/Hsin.prefab");
                Assert.NotNull(hsinPrefab);
                var prefabMove = hsinPrefab.GetComponent<HsinMovement>();
                Assert.NotNull(prefabMove);
                Assert.AreEqual(9.0f, prefabMove.foxDuration, 0.01f, "Hsin.prefab foxDuration must be 9s.");
                Assert.AreEqual(24.0f, prefabMove.foxCooldown, 0.01f, "Hsin.prefab foxCooldown must be 24s.");
                Assert.Greater(prefabMove.foxTransformJumpHeight, 0.2f, "Hsin.prefab foxTransformJumpHeight must be > 0 for Q hop.");
                Assert.Greater(prefabMove.foxTransformForwardDistance, 0.3f, "Hsin.prefab foxTransformForwardDistance must be > 0 for Q forward hop.");

                // Tạo mặt đất để test nhảy thật với trọng lực -15
                var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ground.name = "TestGround_Q";
                ground.transform.position = new Vector3(0f, -0.5f, 0f);
                ground.transform.localScale = new Vector3(40f, 1f, 40f);
                cleanup.Add(ground);
                Physics.SyncTransforms();

                var movement = InstantiateRealHsinForTest(Vector3.zero, cleanup, out _, out _);
                movement.gravity = -15f;
                Assert.AreEqual(9.0f, movement.foxDuration, 0.01f);
                Assert.AreEqual(24.0f, movement.foxCooldown, 0.01f);

                var routineMi = typeof(HsinMovement).GetMethod("FoxTransformRoutine", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.NotNull(routineMi);
                var routine = (IEnumerator)routineMi.Invoke(movement, new object[] { 9.0f });

                float enterStartY = movement.transform.position.y;
                float enterStartZ = movement.transform.position.z;
                float enterMaxY = enterStartY;
                float enterMaxVy = 0f;
                bool verifiedNoCooldownDuringFox = false;

                bool requestedEarlyExit = false;
                float exitStartY = 0f;
                float exitStartZ = 0f;
                float exitMaxY = 0f;
                float exitMaxVy = 0f;
                bool returnedToHumanEarly = false;
                float simElapsed = 0f;

                for (int i = 0; i < 360; i++)
                {
                    float dt = 1f / 60f;
                    bool hasMore = routine.MoveNext();
                    movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: dt, forceGrounded: null);
                    if (movement.foxModelInstance != null && movement.foxModelInstance.activeInHierarchy && movement.foxAnimator != null)
                        movement.foxAnimator.Update(dt);

                    simElapsed += dt;

                    if (!requestedEarlyExit)
                    {
                        enterMaxY = Mathf.Max(enterMaxY, movement.transform.position.y);
                        enterMaxVy = Mathf.Max(enterMaxVy, movement.VerticalVelocity);
                    }
                    else
                    {
                        exitMaxY = Mathf.Max(exitMaxY, movement.transform.position.y);
                        exitMaxVy = Mathf.Max(exitMaxVy, movement.VerticalVelocity);
                    }

                    if (!requestedEarlyExit && movement.CanRecastFoxExit)
                    {
                        // Trong khi đang ở dạng cáo: thời gian hồi chiêu CHƯA bắt đầu đếm ngược!
                        Assert.IsFalse(movement.IsFoxOnCooldown, "Q cooldown must NOT start while still in Fox form.");
                        Assert.AreEqual(0f, movement.FoxCooldownRemaining, 0.001f, "Q cooldown remaining must stay 0 during Fox form.");
                        movement.TickCooldownsForTest(5f);
                        Assert.AreEqual(0f, movement.FoxCooldownRemaining, 0.001f);
                        verifiedNoCooldownDuringFox = true;

                        // Cho nhân vật chạm đất xong trước khi bấm Q biến lại về Human để đo chính xác cú nhảy lần 2
                        for (int settle = 0; settle < 40; settle++)
                        {
                            movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: dt, forceGrounded: null);
                        }
                        exitStartY = movement.transform.position.y;
                        exitStartZ = movement.transform.position.z;
                        exitMaxY = exitStartY;

                        Assert.IsTrue(movement.RequestEarlyExitFoxForm(), "Recasting Q while in Fox form must succeed.");
                        requestedEarlyExit = true;
                    }

                    if (requestedEarlyExit && !movement.isFoxForm)
                    {
                        returnedToHumanEarly = true;
                        break;
                    }

                    if (!hasMore) break;
                }

                // Kiểm tra cú nhảy lên + tiến nhẹ về trước lúc kích hoạt Q (Human -> Fox)
                Assert.Greater(enterMaxVy, 2.0f, $"Activating Q must jump upward (maxVy={enterMaxVy:F2}).");
                Assert.Greater(enterMaxY - enterStartY, 0.25f, $"Activating Q must lift Hsin upward (deltaY={enterMaxY - enterStartY:F2}m).");
                Assert.Greater(exitStartZ - enterStartZ, 0.8f, $"Activating Q must move Hsin slightly forward (deltaZ={exitStartZ - enterStartZ:F2}m).");

                Assert.IsTrue(verifiedNoCooldownDuringFox, "Never verified cooldown staying inactive during Fox form.");
                Assert.IsTrue(requestedEarlyExit, "Never reached recastable Fox state.");
                Assert.IsTrue(returnedToHumanEarly, "Early recast Q must revert Hsin back to Human form.");
                Assert.Less(simElapsed, 4.5f, $"Early recast should revert well before 9s (took {simElapsed:F2}s).");

                // Kiểm tra cú nhảy lên + tiến nhẹ về trước lúc biến trở lại thành Human (Fox -> Human)
                Assert.Greater(exitMaxVy, 2.0f, $"Reverting from Fox to Human must also jump upward (exitMaxVy={exitMaxVy:F2}).");
                Assert.Greater(exitMaxY - exitStartY, 0.25f, $"Reverting to Human must lift Hsin upward (deltaY={exitMaxY - exitStartY:F2}m).");
                Assert.Greater(movement.transform.position.z - exitStartZ, 0.8f, $"Reverting to Human must move Hsin slightly forward (deltaZ={movement.transform.position.z - exitStartZ:F2}m).");

                // Thời gian hồi chiêu 24s chỉ bắt đầu đếm ngược NGAY KHI kết thúc dạng cáo
                Assert.IsTrue(movement.IsFoxOnCooldown, "Q cooldown must start once Fox form ends.");
                Assert.AreEqual(24.0f, movement.FoxCooldownRemaining, 0.05f, "Q cooldown must start at full 24s when Fox form ends.");

                movement.TickCooldownsForTest(10f);
                Assert.AreEqual(14.0f, movement.FoxCooldownRemaining, 0.05f, "Cooldown must tick down smoothly after returning to Human.");
                movement.TickCooldownsForTest(15f);
                Assert.IsFalse(movement.IsFoxOnCooldown, "Cooldown must expire after 24s.");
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
        public static void Test_HsinE_Spell2_Backsteps_FiresFiveBezierSpell2MagicWithVfxAnd35PercentAdDamage()
        {
            var cleanup = new List<GameObject>();
            var spawnedExtras = new List<GameObject>();
            try
            {
                var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ground.name = "TestGround_E";
                ground.transform.position = new Vector3(0f, -0.5f, 0f);
                ground.transform.localScale = new Vector3(40f, 1f, 40f);
                cleanup.Add(ground);
                Physics.SyncTransforms();

                var movement = InstantiateRealHsinForTest(Vector3.zero, cleanup, out var player, out var aimAssist);
                movement.gravity = -15f;
                SetEntityStatsForTest(player, hp: 100, ap: 0, ad: 100, attackRange: 2f);
                var combat = movement.GetComponent<HsinCombat>();
                Assert.NotNull(combat, "Hsin.prefab must have HsinCombat.");

                // Kiểm tra cấu hình mới của Spell2 trên Hsin.prefab
                Assert.AreEqual(7.0f, combat.Spell2Cooldown, 0.01f, "Spell2 (E) cooldown must be 7 seconds.");
                Assert.Greater(combat.Spell2BackstepDistance, 4.0f, "Spell2 (E) backstep distance must be further than previous 3m.");
                Assert.Greater(combat.Spell2BackstepJumpHeight, 0.2f, "Spell2 (E) must have upward jump height.");
                Assert.NotNull(combat.Spell2ProjectilePrefab, "Spell2 (E) must reference Assets/Champions/Hsin/spell2.prefab.");
                Assert.Greater(combat.Spell2ProjectilePrefab.GetComponentsInChildren<MeshRenderer>(true).Length, 0,
                    "spell2.prefab must contain MeshRenderers from spell2.fbx.");
                Assert.NotNull(combat.Spell2HitVfxPrefab, "Spell2 (E) must reference Spell2-Hit VFX prefab.");

                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                movement.cameraTransform = cam.transform;
                aimAssist.SetCameraOverride(cam, orbitCam);

                var enemy = CreatePlayerEntity("Spell2Target", new Vector3(0f, 0f, 7.0f), 2, false, 1000, 1000, cleanup);

                // Kiểm tra CastSpell2 đặt hồi chiêu 7 giây
                combat.CastSpell2(enemy);
                Assert.AreEqual(7.0f, combat.Spell2CooldownRemaining, 0.05f, "Casting E must trigger 7s cooldown.");
                Assert.IsFalse(combat.CanCastSpell2(), "E must not be castable while on 7s cooldown.");
                combat.TickCooldownsForTest(4.0f);
                Assert.AreEqual(3.0f, combat.Spell2CooldownRemaining, 0.05f);
                combat.TickCooldownsForTest(3.5f);
                Assert.AreEqual(0f, combat.Spell2CooldownRemaining, 0.001f);

                // Dừng coroutine EditMode trước khi chạy tay CreateSpell2RoutineForTest
                var stopMi = typeof(HsinCombat).GetMethod("StopAllSkillRoutines", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                stopMi?.Invoke(combat, null);

                var spawnedProjectiles = new List<HsinSpell2MagicProjectile>();
                int flashCount = 0;
                int hitVfxCount = 0;
                combat.Spell2MagicSpawned += p => { if (p != null) spawnedProjectiles.Add(p); };
                combat.Spell2FlashSpawned += fx => { flashCount++; if (fx != null) spawnedExtras.Add(fx); };
                combat.Spell2HitVfxSpawned += (fx, pos) => { hitVfxCount++; if (fx != null) spawnedExtras.Add(fx); };

                IEnumerator routine = combat.CreateSpell2RoutineForTest(enemy);
                float startY = player.transform.position.y;
                float startZ = player.transform.position.z;
                float maxY = startY;
                float maxVy = 0f;
                int jumpHash = Animator.StringToHash("Jump");

                for (int i = 0; i < 120; i++)
                {
                    bool more = routine.MoveNext();
                    movement.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, overrideCamera: cam, forceGrounded: null);
                    maxY = Mathf.Max(maxY, player.transform.position.y);
                    maxVy = Mathf.Max(maxVy, movement.VerticalVelocity);
                    Assert.AreNotEqual(jumpHash, movement.animator.GetCurrentAnimatorStateInfo(0).shortNameHash,
                        "Spell2 backward jump must NOT be interrupted by generic Jump animation.");
                    if (!more) break;
                }

                // 1. Nhảy lên và lùi xa hơn hiện tại (trước đây là 3m phẳng)
                Assert.Greater(maxVy, 2.0f, $"Hsin E (Spell2) must jump upward while leaping back (maxVy={maxVy:F2}).");
                Assert.Greater(maxY - startY, 0.25f, $"Hsin E (Spell2) must rise into the air (deltaY={maxY - startY:F2}m).");
                Assert.Less(player.transform.position.z - startZ, -4.5f,
                    $"Hsin E (Spell2) must backstep further than old 3m (actual deltaZ={player.transform.position.z - startZ:F2}m).");

                // 2. Bắn lần lượt 5 prefab spell2 (tên "Spell2-magic"), phát Spell2-Flash ở vị trí xuất hiện, VFX Spell2 loop bên trong
                Assert.AreEqual(5, spawnedProjectiles.Count, "Spell2 must spawn exactly 5 Spell2-magic projectiles.");
                Assert.AreEqual(5, flashCount, "Spell2 must spawn Spell2-Flash VFX at each of the 5 spawn points.");

                int impactedCount = 0;
                foreach (var proj in spawnedProjectiles)
                {
                    Assert.NotNull(proj);
                    Assert.AreEqual("Spell2-magic", proj.gameObject.name, "Each Spell2 projectile must be named 'Spell2-magic'.");

                    // Kiểm tra prefab spell2.fbx có MeshRenderer thật (không còn là empty!)
                    var meshes = proj.GetComponentsInChildren<MeshRenderer>(true);
                    Assert.Greater(meshes.Length, 0, "Spell2-magic must be instantiated from spell2.prefab (contains MeshRenderers, not an empty).");

                    // Kiểm tra VFX Spell2 được gắn theo đạn và chạy lặp/liên tục
                    var childParticles = proj.GetComponentsInChildren<ParticleSystem>(true);
                    var childTrails = proj.GetComponentsInChildren<TrailRenderer>(true);
                    var childAudios = proj.GetComponentsInChildren<AudioSource>(true);
                    Assert.Greater(childParticles.Length + childTrails.Length, 0,
                        "Spell2-magic must contain Spell2 VFX visual components (TrailRenderer or ParticleSystem).");
                    foreach (var ps in childParticles)
                        Assert.IsTrue(ps.main.loop, $"ParticleSystem '{ps.name}' on Spell2-magic must loop during flight.");
                    foreach (var tr in childTrails)
                        Assert.IsTrue(tr.emitting, $"TrailRenderer '{tr.name}' on Spell2-magic must emit during flight.");
                    foreach (var aud in childAudios)
                        Assert.IsTrue(aud.loop, $"AudioSource '{aud.name}' on Spell2-magic must loop during flight.");

                    // Kiểm tra đường bay Bezier uốn lượn
                    Vector3 p0 = proj.transform.position;
                    Vector3 p3 = enemy.GetAimWorldPosition();
                    Vector3 midBezier = HsinSpell2MagicProjectile.EvaluateCubicBezier(p0, proj.ControlPoint1World, proj.ControlPoint2World, p3, 0.5f);
                    Vector3 midStraight = Vector3.Lerp(p0, p3, 0.5f);
                    Assert.Greater(Vector3.Distance(midBezier, midStraight), 0.15f, "Spell2-magic Bezier path must curve rather than fly straight.");

                    // Cho bay tới đích -> phát VFX Spell2-Hit, gây 35% AD (35 physical damage) và tự xóa đạn
                    for (int step = 0; step < 120 && proj != null && !proj.IsCompleted; step++)
                    {
                        proj.Step(0.02f);
                    }
                    Assert.IsTrue(proj == null || proj.IsCompleted, "Spell2-magic must complete and destroy itself upon hitting target.");
                    impactedCount++;
                }

                Assert.AreEqual(5, impactedCount);
                Assert.AreEqual(5, hitVfxCount, "Each of 5 Spell2 projectiles must spawn Spell2-Hit VFX on impact.");
                // 5 * (35% * 100 AD) = 175 physical damage -> 1000 - 175 = 825 HP
                Assert.AreEqual(825, enemy.CurrentHealth, "Each of 5 Spell2 projectiles must deal 35% AD (35) physical damage (total 175).");
            }
            finally
            {
                Cleanup(spawnedExtras);
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_HsinR_Spell3_StandsStill_SpawnsTrailsAtWeaponProp_Stuns125sAndDeals225PercentAdAoE15m()
        {
            var cleanup = new List<GameObject>();
            var spawnedExtras = new List<GameObject>();
            try
            {
                var movement = InstantiateRealHsinForTest(Vector3.zero, cleanup, out var player, out var aimAssist);
                SetEntityStatsForTest(player, hp: 100, ap: 0, ad: 100, attackRange: 2f);
                var combat = movement.GetComponent<HsinCombat>();
                Assert.NotNull(combat);

                // Kiểm tra cấu hình hồi chiêu 35s và frame bắn = 15
                Assert.AreEqual(35.0f, combat.Spell3Cooldown, 0.01f, "Spell3 (R) cooldown must be 35 seconds.");
                Assert.AreEqual(15, combat.Spell3LaunchFrame, "Spell3 (R) must launch VFX Spell3 at frame 15.");

                // Kiểm tra VFX Spell3-Hit: tất cả particle xuất hiện cùng lúc (startDelay=0, burst time=0)
                var spell3HitPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Champions/Hsin/VFX/Spell3-Hit.prefab");
                Assert.NotNull(spell3HitPrefab);
                foreach (var ps in spell3HitPrefab.GetComponentsInChildren<ParticleSystem>(true))
                {
                    Assert.AreEqual(0f, ps.main.startDelay.constant, 0.001f, $"Spell3-Hit PS '{ps.name}' startDelay must be 0.");
                    var em = ps.emission;
                    if (em.burstCount > 0)
                    {
                        var bursts = new ParticleSystem.Burst[em.burstCount];
                        em.GetBursts(bursts);
                        for (int b = 0; b < bursts.Length; b++)
                        {
                            Assert.AreEqual(0f, bursts[b].time, 0.001f, $"Spell3-Hit PS '{ps.name}' burst[{b}] time must be 0 so all particles emit simultaneously.");
                        }
                    }
                }

                Transform weaponProp = combat.ResolveWeaponPropTransform();
                Assert.NotNull(weaponProp, "Hsin.prefab model must contain bone 'ORG-WeaponProp016'.");

                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                movement.cameraTransform = cam.transform;
                aimAssist.SetCameraOverride(cam, orbitCam);

                var primaryEnemy = CreatePlayerEntity("Spell3Primary", new Vector3(0f, 0f, 8.0f), 2, false, 500, 500, cleanup);
                var nearbyEnemy = CreatePlayerEntity("Spell3Nearby12m", new Vector3(1.2f, 0f, 8.0f), 2, false, 500, 500, cleanup);
                var farEnemy = CreatePlayerEntity("Spell3Far25m", new Vector3(2.5f, 0f, 8.0f), 2, false, 500, 500, cleanup);

                // Kiểm tra CastSpell3 đặt hồi chiêu 35s
                combat.CastSpell3(primaryEnemy);
                Assert.AreEqual(35.0f, combat.Spell3CooldownRemaining, 0.05f, "Casting R must trigger 35s cooldown.");
                Assert.IsFalse(combat.CanCastSpell3(), "R must not be castable while on 35s cooldown.");
                var stopMi = typeof(HsinCombat).GetMethod("StopAllSkillRoutines", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                stopMi?.Invoke(combat, null);
                combat.ResetCooldownsForTest();

                // Đưa Animator về Idle sạch trước khi test frame 15 của Spell3
                movement.animator.ResetTrigger("Spell3");
                movement.animator.Play("Idle", 0, 0f);
                movement.animator.Update(0f);

                GameObject spawnedTrails = null;
                Transform trailsParent = null;
                HsinSpell3Projectile spawnedProj = null;
                GameObject spawnedHit = null;
                float launchedAtAnimFrame = -1f;
                int spell3Hash = Animator.StringToHash("Spell3");

                combat.Spell3TrailsSpawned += (fx, bone) => { spawnedTrails = fx; trailsParent = bone; if (fx != null) spawnedExtras.Add(fx); };
                combat.Spell3ProjectileSpawned += p =>
                {
                    spawnedProj = p;
                    var st = movement.animator.GetCurrentAnimatorStateInfo(0);
                    var clips = movement.animator.GetCurrentAnimatorClipInfo(0);
                    if (st.shortNameHash == spell3Hash && clips.Length > 0 && clips[0].clip != null)
                        launchedAtAnimFrame = st.normalizedTime * clips[0].clip.length * clips[0].clip.frameRate;
                };
                combat.Spell3HitVfxSpawned += (fx, pos) => { spawnedHit = fx; if (fx != null) spawnedExtras.Add(fx); };

                IEnumerator routine = combat.CreateSpell3RoutineForTest(primaryEnemy);
                Vector3 castStartPos = player.transform.position;

                // Frame 1: bắt đầu thi triển -> đứng yên và phát Spell3-Trails tại ORG-WeaponProp016 KHÔNG bị scale lên
                Assert.IsTrue(routine.MoveNext(), "Spell3 routine should run past frame 1.");
                Assert.IsTrue(movement.IsExternallyActionLocked, "Hsin must stand still (locked) while casting Spell3.");
                Assert.NotNull(spawnedTrails, "Spell3 must spawn Spell3-Trails VFX at frame 1.");
                Assert.AreSame(weaponProp, trailsParent, "Spell3-Trails must spawn at bone 'ORG-WeaponProp016'.");

                var spell3TrailsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Champions/Hsin/VFX/Spell3-Trails.prefab");
                Assert.NotNull(spell3TrailsPrefab);
                Vector3 expectedDefaultScale = spell3TrailsPrefab.transform.localScale;
                Assert.AreEqual(expectedDefaultScale.x, spawnedTrails.transform.localScale.x, 0.001f, "Spell3-Trails localScale X must match prefab default.");
                Assert.AreEqual(expectedDefaultScale.y, spawnedTrails.transform.localScale.y, 0.001f, "Spell3-Trails localScale Y must match prefab default.");
                Assert.AreEqual(expectedDefaultScale.z, spawnedTrails.transform.localScale.z, 0.001f, "Spell3-Trails localScale Z must match prefab default.");
                Assert.AreEqual(expectedDefaultScale.x, spawnedTrails.transform.lossyScale.x, 0.001f, "Spell3-Trails lossyScale X must NOT be scaled up by 100x bone.");
                Assert.AreEqual(expectedDefaultScale.y, spawnedTrails.transform.lossyScale.y, 0.001f, "Spell3-Trails lossyScale Y must NOT be scaled up by 100x bone.");
                Assert.AreEqual(expectedDefaultScale.z, spawnedTrails.transform.lossyScale.z, 0.001f, "Spell3-Trails lossyScale Z must NOT be scaled up by 100x bone.");
                Assert.NotNull(spawnedTrails.GetComponent<HsinTransformFollower>(), "Spell3-Trails should track ORG-WeaponProp016 via HsinTransformFollower.");

                // Trong suốt quá trình thi triển, cố bấm di chuyển phải (D) -> Hsin vẫn phải đứng yên tại chỗ
                // đồng thời xác minh Spell3 CHƯA bắn trước frame 15 và chỉ bắn đúng tại frame 15!
                bool observedPreFrame15NotLaunched = false;
                for (int i = 0; i < 180; i++)
                {
                    movement.StepFullFrameWithAnimatorForTest(new Vector2(1f, 0f), attackDown: false, dt: 1f / 60f, overrideCamera: cam, forceGrounded: true);
                    Vector2 planarOffset = new Vector2(player.transform.position.x - castStartPos.x, player.transform.position.z - castStartPos.z);
                    Assert.Less(planarOffset.magnitude, 0.01f, "Hsin must remain completely still (zero planar movement) while casting Spell3.");

                    var curSt = movement.animator.GetCurrentAnimatorStateInfo(0);
                    var curClips = movement.animator.GetCurrentAnimatorClipInfo(0);
                    if (!movement.animator.IsInTransition(0) && curSt.shortNameHash == spell3Hash && curClips.Length > 0 && curClips[0].clip != null)
                    {
                        float curFrame = curSt.normalizedTime * curClips[0].clip.length * curClips[0].clip.frameRate;
                        if (curFrame >= 5f && curFrame < 14.5f)
                        {
                            observedPreFrame15NotLaunched = true;
                            Assert.IsNull(spawnedProj, $"Spell3 VFX must NOT fire before frame 15 (fired at frame {curFrame:F2}).");
                        }
                    }

                    if (!routine.MoveNext())
                        break;
                }

                Assert.IsTrue(observedPreFrame15NotLaunched, "Did not observe Spell3 animation frames 5..14 before launching.");
                Assert.IsFalse(movement.IsExternallyActionLocked, "Hsin must unlock movement after Spell3 cast finishes.");
                Assert.NotNull(spawnedProj, "Spell3 must fire VFX Spell3 projectile toward the target.");
                Assert.GreaterOrEqual(launchedAtAnimFrame, 14.9f, $"Spell3 projectile launched too early (frame {launchedAtAnimFrame:F2}, expected 15).");
                Assert.LessOrEqual(launchedAtAnimFrame, 16.0f, $"Spell3 projectile launched too late (frame {launchedAtAnimFrame:F2}, expected 15).");

                // Cho đạn Spell3 bay tới mục tiêu
                for (int step = 0; step < 120 && spawnedProj != null && !spawnedProj.IsCompleted; step++)
                {
                    spawnedProj.Step(0.02f);
                }

                Assert.NotNull(spawnedHit, "Spell3 impact must spawn VFX 'Spell3-Hit' at hit position.");

                // Mục tiêu chính + mục tiêu đứng cách 1.2m (<= 1.5m): chịu 225% AD (225) sát thương phép + choáng 1.25s
                Assert.AreEqual(275, primaryEnemy.CurrentHealth, "Primary target must take 225% AD (225) magic damage.");
                Assert.AreEqual(275, nearbyEnemy.CurrentHealth, "Hostile within 1.5m must also take 225% AD (225) magic damage.");
                Assert.IsTrue(primaryEnemy.IsStunned, "Primary target must be stunned.");
                Assert.IsTrue(nearbyEnemy.IsStunned, "Hostile within 1.5m must also be stunned.");
                Assert.AreEqual(1.25f, primaryEnemy.StunTimeRemaining, 0.05f, "Stun duration must be 1.25s.");
                Assert.AreEqual(1.25f, nearbyEnemy.StunTimeRemaining, 0.05f, "AoE stun duration must be 1.25s.");

                // Mục tiêu cách 2.5m (> 1.5m): không dính sát thương, không bị choáng
                Assert.AreEqual(500, farEnemy.CurrentHealth, "Enemy outside 1.5m radius must take 0 damage.");
                Assert.IsFalse(farEnemy.IsStunned, "Enemy outside 1.5m radius must NOT be stunned.");

                // Kiểm tra đếm ngược choáng 1.25s
                primaryEnemy.TickStatusEffects(1.0f);
                Assert.IsTrue(primaryEnemy.IsStunned, "Target must still be stunned at 1.0s (< 1.25s).");
                primaryEnemy.TickStatusEffects(0.30f);
                Assert.IsFalse(primaryEnemy.IsStunned, "Target must recover from stun after 1.25s.");
            }
            finally
            {
                Cleanup(spawnedExtras);
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_SkillAnimations_HaveSmoothExitTransitions()
        {
            var humanCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/Champions/Hsin/Hsin_AnimatorController.controller");
            Assert.NotNull(humanCtrl, "Missing Hsin_AnimatorController.controller.");

            var stateMap = new Dictionary<string, AnimatorState>(StringComparer.Ordinal);
            foreach (var cs in humanCtrl.layers[0].stateMachine.states)
                stateMap[cs.state.name] = cs.state;

            // Kiểm tra Spell2 dùng clip mới xuất từ Hsin.blend (45 frame ~ 0.733s @ 60fps)
            Assert.IsTrue(stateMap.TryGetValue("Spell2", out var spell2State));
            var spell2Clip = spell2State.motion as AnimationClip;
            Assert.NotNull(spell2Clip, "Spell2 state motion must be a valid AnimationClip.");
            Assert.GreaterOrEqual(spell2Clip.length * spell2Clip.frameRate, 43f,
                $"Re-exported Spell2 clip should have ~44-45 frames (got {spell2Clip.length * spell2Clip.frameRate:F1}).");

            // Mọi state kỹ năng khi kết thúc phải có độ chuyển mượt sang Idle / Walk / Run / Run-Hash
            string[] humanSkillStates = { "Spell1-Human-Transform", "Spell2", "Spell3" };
            foreach (string sName in humanSkillStates)
            {
                Assert.IsTrue(stateMap.TryGetValue(sName, out var st), $"Missing skill state '{sName}'.");
                bool hasIdle = false, hasWalk = false, hasRun = false, hasRunHash = false;
                foreach (var t in st.transitions)
                {
                    Assert.IsTrue(t.hasExitTime, $"[{sName}] exit transition to {t.destinationState?.name} must have hasExitTime=true.");
                    Assert.GreaterOrEqual(t.duration, 0.15f, $"[{sName}] -> {t.destinationState?.name} must have smooth blend duration >= 0.15s (got {t.duration:F2}s).");
                    string dst = t.destinationState != null ? t.destinationState.name : string.Empty;
                    if (dst == "Idle") hasIdle = true;
                    else if (dst == "Walk") { hasWalk = true; Assert.Greater(t.conditions.Length, 0, $"[{sName}] -> Walk must have Gait condition."); }
                    else if (dst == "Run") { hasRun = true; Assert.Greater(t.conditions.Length, 0, $"[{sName}] -> Run must have Gait condition."); }
                    else if (dst == "Run-Hash") { hasRunHash = true; Assert.Greater(t.conditions.Length, 0, $"[{sName}] -> Run-Hash must have Gait condition."); }
                }
                Assert.IsTrue(hasIdle && hasWalk && hasRun && hasRunHash,
                    $"[{sName}] must smoothly transition to Idle, Walk, Run, and Run-Hash on completion.");
            }

            // Kiểm tra Fox Animator cũng có độ chuyển mượt khi kết thúc skill
            var foxCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/Champions/Hsin/HsinFox_AnimatorController.controller");
            Assert.NotNull(foxCtrl, "Missing HsinFox_AnimatorController.controller.");
            foreach (var cs in foxCtrl.layers[0].stateMachine.states)
            {
                if (cs.state.name == "Spell1-Fox-Transform" || cs.state.name == "Spell1-Human-Transform")
                {
                    Assert.Greater(cs.state.transitions.Length, 0, $"Fox state '{cs.state.name}' must have exit transitions.");
                    foreach (var t in cs.state.transitions)
                    {
                        Assert.GreaterOrEqual(t.duration, 0.12f, $"Fox [{cs.state.name}] -> {t.destinationState?.name} must have smooth blend duration >= 0.12s.");
                    }
                }
            }
        }

        [Test]
        public static void Test_HsinEAndR_FaceTargetAndPersistPastLateUpdate()
        {
            var cleanup = new List<GameObject>();
            var spawnedExtras = new List<GameObject>();
            try
            {
                var movement = InstantiateRealHsinForTest(Vector3.zero, cleanup, out var player, out var aimAssist);
                var combat = movement.GetComponent<HsinCombat>();
                Assert.NotNull(combat);

                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                movement.cameraTransform = cam.transform;
                aimAssist.SetCameraOverride(cam, orbitCam);

                // Mục tiêu nằm chéo phía sau/bên phải (6, 0, 6); Hsin ban đầu quay lưng hoàn toàn về (-1, 0, -1)
                var enemy = CreatePlayerEntity("FacingEnemy", new Vector3(6.0f, 0f, 6.0f), 2, false, 500, 500, cleanup);
                Vector3 expectedDir = new Vector3(6.0f, 0f, 6.0f).normalized;

                var lateUpdateMi = typeof(HsinMovement).GetMethod("LateUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var expectedPosFi = typeof(HsinMovement).GetField("expectedPos", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var expectedRotFi = typeof(HsinMovement).GetField("expectedRot", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var hasExpectedFi = typeof(HsinMovement).GetField("hasExpectedPos", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.NotNull(lateUpdateMi);

                combat.Spell2FlashSpawned += fx => { if (fx != null) spawnedExtras.Add(fx); };
                combat.Spell2HitVfxSpawned += (fx, pos) => { if (fx != null) spawnedExtras.Add(fx); };
                combat.Spell3TrailsSpawned += (fx, bone) => { if (fx != null) spawnedExtras.Add(fx); };

                // 1. Test Chiêu E (Spell2): mô phỏng HsinMovement.Update() đã lưu expectedRot cũ (quay lưng) trước khi kích hoạt E
                Quaternion awayRot = Quaternion.LookRotation(-expectedDir, Vector3.up);
                movement.transform.rotation = awayRot;
                expectedPosFi?.SetValue(movement, movement.transform.position);
                expectedRotFi?.SetValue(movement, awayRot);
                hasExpectedFi?.SetValue(movement, true);

                IEnumerator eRoutine = combat.CreateSpell2RoutineForTest(enemy);
                Assert.IsTrue(eRoutine.MoveNext(), "Spell2 routine should start.");

                // Gọi LateUpdate ngay sau khi Spell2 quay mặt -> KHÔNG được xoay ngược về awayRot!
                lateUpdateMi.Invoke(movement, null);
                float angleE = Vector3.Angle(movement.transform.forward, expectedDir);
                Assert.Less(angleE, 1.5f, $"Hsin model must face target on E activation and persist past LateUpdate (angle={angleE:F2} deg).");

                // Dọn coroutine E
                var stopMi = typeof(HsinCombat).GetMethod("StopAllSkillRoutines", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                stopMi?.Invoke(combat, null);
                movement.StopBackstepDash();

                // 2. Test Chiêu R (Spell3): đặt lại hướng quay lưng sang trái (-X), lưu expectedRot cũ rồi kích hoạt R
                TeleportActorForTest(movement, Vector3.zero);
                Quaternion sideAwayRot = Quaternion.LookRotation(Vector3.left, Vector3.up);
                movement.transform.rotation = sideAwayRot;
                expectedPosFi?.SetValue(movement, movement.transform.position);
                expectedRotFi?.SetValue(movement, sideAwayRot);
                hasExpectedFi?.SetValue(movement, true);

                IEnumerator rRoutine = combat.CreateSpell3RoutineForTest(enemy);
                Assert.IsTrue(rRoutine.MoveNext(), "Spell3 routine should start.");

                // Gọi LateUpdate ngay sau khi Spell3 quay mặt -> KHÔNG được xoay ngược về sideAwayRot!
                lateUpdateMi.Invoke(movement, null);
                float angleR = Vector3.Angle(movement.transform.forward, expectedDir);
                Assert.Less(angleR, 1.5f, $"Hsin model must face target on R activation and persist past LateUpdate (angle={angleR:F2} deg).");

                // Kiểm tra tiếp nhiều frame khi mục tiêu di chuyển sang hướng khác (-6, 0, 6)
                enemy.transform.position = new Vector3(-6.0f, 0f, 6.0f);
                Vector3 movedDir = new Vector3(-6.0f, 0f, 6.0f).normalized;
                Assert.IsTrue(rRoutine.MoveNext());
                lateUpdateMi.Invoke(movement, null);
                float angleRMoved = Vector3.Angle(movement.transform.forward, movedDir);
                Assert.Less(angleRMoved, 1.5f, $"Hsin model must keep facing target during R windup past LateUpdate (angle={angleRMoved:F2} deg).");

                stopMi?.Invoke(combat, null);
            }
            finally
            {
                Cleanup(spawnedExtras);
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_StunBlocksMovementAndCombat()
        {
            var cleanup = new List<GameObject>();
            try
            {
                // Kiểm tra clip Stun.fbx phải loop và state Stun trong Hsin_AnimatorController có motion hợp lệ + ưu tiên cao
                var humanCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/Champions/Hsin/Hsin_AnimatorController.controller");
                Assert.NotNull(humanCtrl);
                AnimatorState stunState = null;
                foreach (var cs in humanCtrl.layers[0].stateMachine.states)
                {
                    if (cs.state.name == "Stun") { stunState = cs.state; break; }
                }
                Assert.NotNull(stunState, "Hsin_AnimatorController missing 'Stun' state.");
                var stunClip = stunState.motion as AnimationClip;
                Assert.NotNull(stunClip, "Stun state must have a valid AnimationClip from Stun.fbx.");
                Assert.IsTrue(stunClip.isLooping, "Stun animation clip must be looping so it plays continuously for the entire stun duration.");

                var movement = InstantiateRealHsinForTest(Vector3.zero, cleanup, out var player, out var aimAssist);
                var cam = CreateTestCamera(new Vector3(0f, 1.5f, -4f), Quaternion.identity, cleanup, out var orbitCam);
                orbitCam.target = player.transform;
                movement.cameraTransform = cam.transform;
                aimAssist.SetCameraOverride(cam, orbitCam);

                int stunHash = Animator.StringToHash("Stun");
                Assert.IsTrue(player.ApplyStun(1.25f, null, "Spell3"));
                float startX = player.transform.position.x;

                // Chạy 0.90s (> 0.65s độ dài 1 vòng clip Stun) để xác minh animation Stun thực sự phát và lặp mượt
                for (int i = 0; i < 45; i++)
                {
                    movement.StepFullFrameWithAnimatorForTest(new Vector2(1f, 0f), attackDown: true, dt: 0.02f, overrideCamera: cam, forceGrounded: true);
                }

                Assert.Less(Mathf.Abs(player.transform.position.x - startX), 0.01f, "Stunned Hsin must not move.");
                Assert.AreEqual(0, movement.ExecutedAttackCount, "Stunned Hsin must not basic attack.");
                Assert.IsTrue(movement.animator.GetBool("Stunned"), "Animator Stunned bool must be true while stunned.");
                var stunStateInfo = movement.animator.GetCurrentAnimatorStateInfo(0);
                Assert.AreEqual(stunHash, stunStateInfo.shortNameHash, "Hsin Animator must actually enter and play the 'Stun' state when stunned.");
                Assert.Greater(stunStateInfo.normalizedTime, 1.0f, "Stun animation should loop seamlessly past 1 full cycle during 1.25s stun.");

                // Kiểm tra bot Hsin bị choáng (không phải local player) cũng phát đúng animation Stun
                var botMove = InstantiateRealHsinForTest(new Vector3(3f, 0f, 0f), cleanup, out var botEntity, out _);
                botMove.ConfigureAsPlayer("BotHsinStun", 2, false, 100);
                Assert.IsTrue(botEntity.ApplyStun(1.25f, player, "Spell3"));
                for (int i = 0; i < 15; i++)
                {
                    botMove.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 0.02f, forceGrounded: true);
                }
                Assert.AreEqual(stunHash, botMove.animator.GetCurrentAnimatorStateInfo(0).shortNameHash,
                    "Enemy Hsin bot must also play 'Stun' animation when stunned.");

                player.TickStatusEffects(1.30f);
                Assert.IsFalse(player.IsStunned);

                for (int i = 0; i < 20; i++)
                {
                    movement.StepFullFrameWithAnimatorForTest(new Vector2(1f, 0f), attackDown: false, dt: 0.02f, overrideCamera: cam, forceGrounded: true);
                }

                Assert.Greater(player.transform.position.x - startX, 0.25f, "Hsin must resume moving after stun expires.");
                Assert.IsFalse(movement.animator.GetBool("Stunned"), "Animator Stunned bool must clear after stun expires.");
                Assert.AreNotEqual(stunHash, movement.animator.GetCurrentAnimatorStateInfo(0).shortNameHash,
                    "Hsin Animator must exit 'Stun' state smoothly after stun expires.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        private static void Cleanup(List<GameObject> cleanup)
        {
            for (int i = cleanup.Count - 1; i >= 0; i--)
            {
                if (cleanup[i] != null)
                    UnityEngine.Object.DestroyImmediate(cleanup[i]);
            }
        }
    }
}
