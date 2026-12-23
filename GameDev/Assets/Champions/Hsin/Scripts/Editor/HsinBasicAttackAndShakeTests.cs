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
using UnityEngine;

namespace Game.Champions.Hsin.EditorTests
{
    /// <summary>
    /// Kiểm tra toàn bộ tính năng mới cho nhân vật Hsin:
    /// - VFX Hit khi mục tiêu trúng đòn đánh thường & prewarm trong VfxPool.
    /// - Vùng đánh:
    ///   + Attack1 & Attack2: 120° và 2.5m phía trước (100% AD).
    ///   + Attack3: bán kính 2.5m quanh Hsin (100% AD).
    ///   + Attack4: chữ nhật trước mặt 3m, rộng 1m mỗi bên (100% AD) + đẩy lùi nhẹ.
    ///   + Jump-Attack: khi đáp xuống đất đánh trúng bán kính 2m có tâm 1m phía trước (115% AD).
    /// - Rung màn hình:
    ///   + Jump-Attack đáp đất: rung nhẹ màn hình của player điều khiển Hsin.
    ///   + Chiêu R (Spell3) trúng mục tiêu: rung màn hình tất cả player trong bán kính 25m đang nhìn vào, giảm tỷ lệ theo khoảng cách.
    /// </summary>
    [InitializeOnLoad]
    [TestFixture]
    public static class HsinBasicAttackAndShakeTests
    {
        private const string HsinPrefabPath = "Assets/Champions/Hsin/Hsin.prefab";
        private const string FlagPath       = "Temp/run_hsin_combat_shake_verify.flag";
        private const string LogPath        = "Logs/HsinBasicAttackAndShakeVerification.log";

        static HsinBasicAttackAndShakeTests()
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

        [MenuItem("Tools/Hsin/Run Basic Attack & Shake Verification")]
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

            sb.AppendLine("=== Hsin Basic Attack, Hit VFX & Screen Shake Verification ===");
            sb.AppendLine($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

            RunCase(nameof(Test_HitVfx_WiredOnPrefab_Prewarmed_AndSpawnedOnBasicAttackHit), Test_HitVfx_WiredOnPrefab_Prewarmed_AndSpawnedOnBasicAttackHit);
            RunCase(nameof(Test_Attack1And2_Hit120DegAnd25mInFront_Deal100PercentAd), Test_Attack1And2_Hit120DegAnd25mInFront_Deal100PercentAd);
            RunCase(nameof(Test_Attack3_HitsAllTargetsWithin25mRadius_Deals100PercentAd), Test_Attack3_HitsAllTargetsWithin25mRadius_Deals100PercentAd);
            RunCase(nameof(Test_Attack4_Hits3mBy1mEachSide_Deals100PercentAd_AndKnocksBackLightly), Test_Attack4_Hits3mBy1mEachSide_Deals100PercentAd_AndKnocksBackLightly);
            RunCase(nameof(Test_JumpAttack_HitsOnLanding2mAt1mForward_Deals115PercentAd_AndLightlyShakesPlayerCamera), Test_JumpAttack_HitsOnLanding2mAt1mForward_Deals115PercentAd_AndLightlyShakesPlayerCamera);
            RunCase(nameof(Test_JumpAttack_SpamClickInAir_NeverRepeats_AndLocksAllActionsUntilFinishedAndLanded), Test_JumpAttack_SpamClickInAir_NeverRepeats_AndLocksAllActionsUntilFinishedAndLanded);
            RunCase(nameof(Test_Spell3_R_ShakesAllLookingPlayersWithin25m_ProportionalToDistance), Test_Spell3_R_ShakesAllLookingPlayersWithin25m_ProportionalToDistance);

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
        public static void Test_HitVfx_WiredOnPrefab_Prewarmed_AndSpawnedOnBasicAttackHit()
        {
            HsinSkillSetupTool.ApplyAll();

            var cleanup = new List<GameObject>();
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
                Assert.NotNull(prefab, $"Missing {HsinPrefabPath}");
                var prefabMovement = prefab.GetComponent<HsinMovement>();
                Assert.NotNull(prefabMovement);
                Assert.NotNull(prefabMovement.hitVFXPrefab, "Hsin.prefab must serialize hitVFXPrefab (Hit.prefab).");
                Assert.AreEqual("Hit", prefabMovement.hitVFXPrefab.name);

                var hsin = InstantiateRealHsin(Vector3.zero, ad: 100, cleanup, out _, out _);
                var neutralCam = CreateOffworldCamera(cleanup);
                var prewarmRequests = VfxPool.BuildPrewarmRequests(new[] { hsin.gameObject });
                bool hasHitPrewarm = false;
                for (int i = 0; i < prewarmRequests.Count; i++)
                {
                    if (prewarmRequests[i].Key != null && prewarmRequests[i].Key.name == "Hit")
                    {
                        hasHitPrewarm = true;
                        Assert.GreaterOrEqual(prewarmRequests[i].Value, 3, "Hit VFX should prewarm multiple pooled instances.");
                        break;
                    }
                }
                Assert.IsTrue(hasHitPrewarm, "VfxPool prewarm requests must include Hit.prefab.");

                var hitVfxEvents = new List<(GameObject fx, Vector3 pos)>();
                hsin.BasicAttackHitVfxSpawned += (fx, pos) =>
                {
                    if (fx != null) cleanup.Add(fx);
                    hitVfxEvents.Add((fx, pos));
                };

                var enemy = CreateDummyEntity("HitVfxEnemy", new Vector3(0f, 0f, 1.5f), teamId: 2, hp: 1000, cleanup);
                CreateDummyEntity("HitVfxAlly", new Vector3(0f, 0f, 1.0f), teamId: 1, hp: 1000, cleanup);
                CreateDummyEntity("HitVfxFar", new Vector3(0f, 0f, 6.0f), teamId: 2, hp: 1000, cleanup);

                hsin.ForceEndAttackLockForTest();
                hsin.currentAttackIndex = 4; // next = Attack1 (frame 0)
                hsin.lastAttackTime = Time.time;
                hsin.StepCombatAndMovementForTest(Vector2.zero, attackDown: true, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: true);

                Assert.AreEqual(1, hitVfxEvents.Count, "Exactly 1 Hit VFX must spawn for the 1 struck enemy.");
                Assert.NotNull(hitVfxEvents[0].fx);
                Assert.IsTrue(hitVfxEvents[0].fx.name.StartsWith("Hit"), $"Unexpected Hit VFX name: {hitVfxEvents[0].fx.name}");
                Assert.Less(Vector3.Distance(hitVfxEvents[0].pos, enemy.GetAimWorldPosition()), 0.05f,
                    "Hit VFX must spawn at the struck target's aim position.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_Attack1And2_Hit120DegAnd25mInFront_Deal100PercentAd()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var hsin = InstantiateRealHsin(new Vector3(0f, 500f, 0f), ad: 100, cleanup, out _, out _);
                var neutralCam = CreateOffworldCamera(cleanup);
                var hitVfxPositions = new List<Vector3>();
                hsin.BasicAttackHitVfxSpawned += (fx, pos) =>
                {
                    if (fx != null) cleanup.Add(fx);
                    hitVfxPositions.Add(pos);
                };

                // Hsin hướng +Z. Góc 120° phía trước = ±60° quanh +Z, tầm 2.5m.
                Vector3 origin = hsin.transform.position;
                Vector3 DirAtAngle(float deg, float dist)
                {
                    float rad = deg * Mathf.Deg2Rad;
                    return origin + new Vector3(Mathf.Sin(rad) * dist, 0f, Mathf.Cos(rad) * dist);
                }

                var inFront     = CreateDummyEntity("Front_0deg_2.4m",   DirAtAngle(0f, 2.4f),   2, 1000, cleanup);
                var inLeftEdge  = CreateDummyEntity("Left_55deg_2.4m",   DirAtAngle(-55f, 2.4f), 2, 1000, cleanup);
                var inRightEdge = CreateDummyEntity("Right_55deg_2.4m",  DirAtAngle(55f, 2.4f),  2, 1000, cleanup);
                var outAngle    = CreateDummyEntity("Out_70deg_1.5m",    DirAtAngle(70f, 1.5f),  2, 1000, cleanup);
                var outBehind   = CreateDummyEntity("Out_Behind_0.8m",   DirAtAngle(180f, 0.8f), 2, 1000, cleanup);
                var outFar      = CreateDummyEntity("Out_Far_2.7m",      DirAtAngle(0f, 2.7f),   2, 1000, cleanup);
                var allyInCone  = CreateDummyEntity("Ally_Front_1.2m",   DirAtAngle(0f, 1.2f),   1, 1000, cleanup);

                // Attack1
                hitVfxPositions.Clear();
                hsin.ForceEndAttackLockForTest();
                hsin.currentAttackIndex = 4; // next = 1
                hsin.lastAttackTime = Time.time;
                hsin.StepCombatAndMovementForTest(Vector2.zero, attackDown: true, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: true);
                Assert.AreEqual(1, hsin.currentAttackIndex);

                Assert.AreEqual(900, inFront.CurrentHealth, "Attack1 must deal 100% AD (100) to front target.");
                Assert.AreEqual(900, inLeftEdge.CurrentHealth, "Attack1 must hit target at -55 deg within 120 deg cone.");
                Assert.AreEqual(900, inRightEdge.CurrentHealth, "Attack1 must hit target at +55 deg within 120 deg cone.");
                Assert.AreEqual(1000, outAngle.CurrentHealth, "Attack1 must NOT hit target at 70 deg (outside 120 deg cone).");
                Assert.AreEqual(1000, outBehind.CurrentHealth, "Attack1 must NOT hit target behind Hsin.");
                Assert.AreEqual(1000, outFar.CurrentHealth, "Attack1 must NOT hit target beyond 2.5m.");
                Assert.AreEqual(1000, allyInCone.CurrentHealth, "Attack1 must NOT hit allies.");
                Assert.AreEqual(3, hitVfxPositions.Count, "Attack1 must spawn Hit VFX on all 3 hit targets.");

                // Attack2
                hitVfxPositions.Clear();
                hsin.ForceEndAttackLockForTest();
                hsin.currentAttackIndex = 1; // next = 2
                hsin.lastAttackTime = Time.time;
                hsin.StepCombatAndMovementForTest(Vector2.zero, attackDown: true, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: true);
                Assert.AreEqual(2, hsin.currentAttackIndex);

                Assert.AreEqual(800, inFront.CurrentHealth, "Attack2 must deal 100% AD (100) to front target.");
                Assert.AreEqual(800, inLeftEdge.CurrentHealth, "Attack2 must hit target at -55 deg.");
                Assert.AreEqual(800, inRightEdge.CurrentHealth, "Attack2 must hit target at +55 deg.");
                Assert.AreEqual(1000, outAngle.CurrentHealth, "Attack2 must NOT hit target outside 120 deg cone.");
                Assert.AreEqual(1000, outBehind.CurrentHealth, "Attack2 must NOT hit target behind Hsin.");
                Assert.AreEqual(1000, outFar.CurrentHealth, "Attack2 must NOT hit target beyond 2.5m.");
                Assert.AreEqual(3, hitVfxPositions.Count, "Attack2 must spawn Hit VFX on all 3 hit targets.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_Attack3_HitsAllTargetsWithin25mRadius_Deals100PercentAd()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var hsin = InstantiateRealHsin(new Vector3(0f, 500f, 0f), ad: 100, cleanup, out _, out _);
                var neutralCam = CreateOffworldCamera(cleanup);
                Vector3 origin = hsin.transform.position;
                int hitVfxCount = 0;
                hsin.BasicAttackHitVfxSpawned += (fx, _) =>
                {
                    if (fx != null) cleanup.Add(fx);
                    hitVfxCount++;
                };

                var front  = CreateDummyEntity("A3_Front",  origin + new Vector3(0f, 0f, 2.4f),  2, 1000, cleanup);
                var back   = CreateDummyEntity("A3_Back",   origin + new Vector3(0f, 0f, -2.4f), 2, 1000, cleanup);
                var left   = CreateDummyEntity("A3_Left",   origin + new Vector3(-2.4f, 0f, 0f), 2, 1000, cleanup);
                var right  = CreateDummyEntity("A3_Right",  origin + new Vector3(2.4f, 0f, 0f),  2, 1000, cleanup);
                var outFar = CreateDummyEntity("A3_OutFar", origin + new Vector3(0f, 0f, -2.7f), 2, 1000, cleanup);

                hsin.ForceEndAttackLockForTest();
                hsin.currentAttackIndex = 2; // next = Attack3 (frame 6 = 0.2s)
                hsin.lastAttackTime = Time.time;
                hsin.StepCombatAndMovementForTest(Vector2.zero, attackDown: true, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: true);
                Assert.AreEqual(3, hsin.currentAttackIndex);

                // Tiến thời gian qua frame 6 (~0.2s)
                for (int i = 0; i < 20; i++)
                    hsin.StepCombatAndMovementForTest(Vector2.zero, attackDown: false, dt: 0.02f, overrideCamera: neutralCam, forceGrounded: true);

                Assert.AreEqual(900, front.CurrentHealth, "Attack3 must hit front target within 2.5m for 100% AD.");
                Assert.AreEqual(900, back.CurrentHealth, "Attack3 must hit behind target within 2.5m for 100% AD.");
                Assert.AreEqual(900, left.CurrentHealth, "Attack3 must hit left target within 2.5m for 100% AD.");
                Assert.AreEqual(900, right.CurrentHealth, "Attack3 must hit right target within 2.5m for 100% AD.");
                Assert.AreEqual(1000, outFar.CurrentHealth, "Attack3 must NOT hit target outside 2.5m radius.");
                Assert.AreEqual(4, hitVfxCount, "Attack3 must spawn Hit VFX on all 4 hit targets.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_Attack4_Hits3mBy1mEachSide_Deals100PercentAd_AndKnocksBackLightly()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ground.name = "TestGround_Attack4";
                ground.transform.position = new Vector3(0f, 499.5f, 0f);
                ground.transform.localScale = new Vector3(100f, 1f, 100f);
                cleanup.Add(ground);
                Physics.SyncTransforms();

                Vector3 origin = new Vector3(0f, 500f, 0f);
                var hsin = InstantiateRealHsin(origin, ad: 100, cleanup, out _, out _);
                var neutralCam = CreateOffworldCamera(cleanup);
                int hitVfxCount = 0;
                hsin.BasicAttackHitVfxSpawned += (fx, _) =>
                {
                    if (fx != null) cleanup.Add(fx);
                    hitVfxCount++;
                };

                // Trong vùng chữ nhật: trước mặt 0..3m, rộng -1..+1m về 2 bên
                var botVictim = InstantiateRealHsin(origin + new Vector3(0f, 0.05f, 1.8f), ad: 0, cleanup, out var botEntity, out _, isLocal: false, teamId: 2, startingHealth: 1000);
                var inFarFront = CreateDummyEntity("A4_InFarFront", origin + new Vector3(0f, 0f, 2.95f),    2, 1000, cleanup);
                var inLeft     = CreateDummyEntity("A4_InLeft",     origin + new Vector3(-0.95f, 0f, 1.2f), 2, 1000, cleanup);
                var inRight    = CreateDummyEntity("A4_InRight",    origin + new Vector3(0.95f, 0f, 2.8f),  2, 1000, cleanup);

                // Ngoài vùng chữ nhật
                var outWide   = CreateDummyEntity("A4_OutWide",   origin + new Vector3(1.15f, 0f, 1.5f), 2, 1000, cleanup);
                var outTooFar = CreateDummyEntity("A4_OutTooFar", origin + new Vector3(0f, 0f, 3.15f),   2, 1000, cleanup);
                var outBehind = CreateDummyEntity("A4_OutBehind", origin + new Vector3(0f, 0f, -0.3f),   2, 1000, cleanup);

                Vector3 botStartPos = botVictim.transform.position;
                Vector3 dummyStartPos = inFarFront.transform.position;

                hsin.ForceEndAttackLockForTest();
                hsin.currentAttackIndex = 3; // next = Attack4 (frame 13 ~ 0.433s)
                hsin.lastAttackTime = Time.time;
                hsin.StepCombatAndMovementForTest(Vector2.zero, attackDown: true, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: true);
                Assert.AreEqual(4, hsin.currentAttackIndex);

                // Tiến thời gian qua frame 13 để tung đòn Attack4
                for (int i = 0; i < 35; i++)
                    hsin.StepCombatAndMovementForTest(Vector2.zero, attackDown: false, dt: 0.02f, overrideCamera: neutralCam, forceGrounded: true);

                Assert.AreEqual(900, botEntity.CurrentHealth, "Attack4 must deal 100% AD to bot inside 3m x 2m box.");
                Assert.AreEqual(900, inFarFront.CurrentHealth, "Attack4 must hit target at 2.95m in front.");
                Assert.AreEqual(900, inLeft.CurrentHealth, "Attack4 must hit target at -0.95m lateral.");
                Assert.AreEqual(900, inRight.CurrentHealth, "Attack4 must hit target at +0.95m lateral, 2.8m front.");
                Assert.AreEqual(1000, outWide.CurrentHealth, "Attack4 must NOT hit target wider than 1m to the side.");
                Assert.AreEqual(1000, outTooFar.CurrentHealth, "Attack4 must NOT hit target beyond 3m in front.");
                Assert.AreEqual(1000, outBehind.CurrentHealth, "Attack4 must NOT hit target behind Hsin.");
                Assert.AreEqual(4, hitVfxCount, "Attack4 must spawn Hit VFX on all 4 struck targets.");

                Assert.IsTrue(botEntity.IsBeingKnockedBack, "Attack4 must apply light knockback to CharacterController target.");
                Assert.IsTrue(inFarFront.IsBeingKnockedBack, "Attack4 must apply light knockback to dummy target.");
                Assert.IsFalse(outWide.IsBeingKnockedBack, "Missed targets must NOT be knocked back.");

                // Chạy bước mô phỏng đẩy lùi cho cả bot (CharacterController + HsinMovement) và dummy (PlayerEntity fallback)
                for (int i = 0; i < 25; i++)
                {
                    botVictim.StepCombatAndMovementForTest(Vector2.zero, attackDown: false, dt: 0.02f, forceGrounded: true);
                    inFarFront.TickStatusEffects(0.02f);
                }

                float botPushedZ = botVictim.transform.position.z - botStartPos.z;
                float dummyPushedZ = inFarFront.transform.position.z - dummyStartPos.z;

                Assert.Greater(botPushedZ, hsin.attack4KnockbackDistance * 0.75f,
                    $"Bot victim should be knocked back along +Z (~{hsin.attack4KnockbackDistance:F2}m, got {botPushedZ:F2}m).");
                Assert.LessOrEqual(botPushedZ, hsin.attack4KnockbackDistance + 0.15f,
                    $"Knockback should stay light (~{hsin.attack4KnockbackDistance:F2}m, got {botPushedZ:F2}m).");
                Assert.AreEqual(hsin.attack4KnockbackDistance, dummyPushedZ, 0.05f,
                    "Dummy target must move smoothly by attack4KnockbackDistance along +Z.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_JumpAttack_HitsOnLanding2mAt1mForward_Deals115PercentAd_AndLightlyShakesPlayerCamera()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ground.name = "TestGround_JumpAttack";
                ground.transform.position = new Vector3(0f, 499.5f, 0f);
                ground.transform.localScale = new Vector3(100f, 1f, 100f);
                cleanup.Add(ground);
                Physics.SyncTransforms();

                var hsin = InstantiateRealHsin(new Vector3(0f, 500.05f, 0f), ad: 100, cleanup, out _, out _);
                var neutralCam = CreateOffworldCamera(cleanup);
                hsin.gravity = -15f;

                // Camera của player điều khiển Hsin và camera của một người chơi khác (không được rung theo Jump-Attack của Hsin)
                var playerCam = CreateOrbitCamera("LocalPlayerCam", hsin.transform, yaw: 180f, pitch: 75f, cleanup);
                hsin.cameraTransform = playerCam.transform;

                var otherPlayer = CreateDummyEntity("OtherPlayer", new Vector3(5f, 500f, 0f), teamId: 1, hp: 1000, cleanup);
                var otherCam = CreateOrbitCamera("OtherPlayerCam", otherPlayer.transform, yaw: 180f, pitch: 75f, cleanup);

                // Ổn định trên mặt đất trước khi nhảy
                for (int i = 0; i < 15; i++)
                    hsin.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: null);

                Vector3 basePos = hsin.transform.position;
                Vector3 fwd = hsin.transform.forward;
                Vector3 right = hsin.transform.right;
                Vector3 center = basePos + fwd * 1.0f; // tâm 1m phía trước, bán kính 2m

                var inFrontEdge = CreateDummyEntity("JA_InFront",  center + fwd * 1.9f,   2, 1000, cleanup); // 2.9m trước Hsin
                var inSideEdge  = CreateDummyEntity("JA_InSide",   center + right * 1.9f, 2, 1000, cleanup); // 1.9m bên phải tâm
                var inBackEdge  = CreateDummyEntity("JA_InBack",   center - fwd * 1.9f,   2, 1000, cleanup); // 0.9m sau Hsin
                var outFront    = CreateDummyEntity("JA_OutFront", center + fwd * 2.15f,  2, 1000, cleanup); // 3.15m trước Hsin
                var outBack     = CreateDummyEntity("JA_OutBack",  center - fwd * 2.15f,  2, 1000, cleanup); // 1.15m sau Hsin

                int hitVfxCount = 0;
                hsin.BasicAttackHitVfxSpawned += (fx, _) =>
                {
                    if (fx != null) cleanup.Add(fx);
                    hitVfxCount++;
                };

                int landedEvents = 0;
                hsin.JumpAttackLanded += _ => landedEvents++;

                // 1. Nhảy lên không trung
                hsin.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, jumpDown: true, overrideCamera: neutralCam, forceGrounded: null);
                for (int i = 0; i < 10; i++)
                    hsin.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: null);

                Assert.Greater(hsin.transform.position.y, basePos.y + 0.35f, "Hsin must be airborne before triggering Jump-Attack.");

                // 2. Bấm đánh trên không -> kích hoạt Jump-Attack; lúc đang ở trên không CHƯA được gây sát thương hay rung màn hình!
                hsin.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: true, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: null);
                Assert.IsTrue(hsin.HasPendingJumpAttackLandingImpact, "Jump-Attack must wait for landing to deal damage & shake.");
                Assert.AreEqual(1000, inFrontEdge.CurrentHealth, "Jump-Attack must NOT damage targets while still airborne.");
                Assert.AreEqual(0, hitVfxCount, "Jump-Attack must NOT spawn Hit VFX before landing.");
                Assert.AreEqual(0, playerCam.ShakeTriggerCount, "Player screen must NOT shake before landing.");

                // 3. Tiếp tục chạy đến khi Hsin rơi nhanh và đáp xuống đất
                bool observedLanding = false;
                for (int i = 0; i < 180; i++)
                {
                    hsin.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: null);
                    if (landedEvents > 0)
                    {
                        observedLanding = true;
                        break;
                    }
                }

                Assert.IsTrue(observedLanding,
                    $"Jump-Attack must fire landing impact upon touching the ground (y={hsin.transform.position.y:F2}, baseY={basePos.y:F2}, pending={hsin.HasPendingJumpAttackLandingImpact}, locked={hsin.IsAttackLocked}).");
                Assert.AreEqual(1, landedEvents, "Jump-Attack landing impact must trigger once.");
                Assert.AreEqual(885, inFrontEdge.CurrentHealth, "Jump-Attack must deal 115% AD (115) to front target within 2m of 1m-forward center.");
                Assert.AreEqual(885, inSideEdge.CurrentHealth, "Jump-Attack must deal 115% AD (115) to side target within 2m of center.");
                Assert.AreEqual(885, inBackEdge.CurrentHealth, "Jump-Attack must deal 115% AD (115) to target 0.9m behind Hsin (1.9m from center).");
                Assert.AreEqual(1000, outFront.CurrentHealth, "Jump-Attack must NOT hit target beyond 2m radius in front of center.");
                Assert.AreEqual(1000, outBack.CurrentHealth, "Jump-Attack must NOT hit target beyond 2m radius behind center.");
                Assert.AreEqual(3, hitVfxCount, "Jump-Attack landing must spawn Hit VFX on all 3 struck targets.");

                // 4. Màn hình của player rung nhẹ và tắt dần sau khi hết thời lượng rung
                Assert.AreEqual(1, playerCam.ShakeTriggerCount, "Local player camera must trigger light shake on Jump-Attack landing.");
                Assert.IsTrue(playerCam.IsShaking, "Local player camera must be actively shaking immediately after landing.");
                Assert.AreEqual(0, otherCam.ShakeTriggerCount, "Other player's camera must NOT shake from another Hsin's Jump-Attack.");

                playerCam.StepCameraImmediateForTest(1f / 60f);
                Assert.Greater(playerCam.LastShakeLocalPositionOffset.magnitude, 0.001f,
                    "Camera must exhibit visible position shake offset while shaking.");

                // Tiến hết thời lượng rung -> trở về trạng thái không rung
                for (int i = 0; i < 30; i++)
                    playerCam.StepCameraImmediateForTest(0.02f);
                Assert.IsFalse(playerCam.IsShaking, "Camera shake must stop cleanly after duration.");
                Assert.AreEqual(0f, playerCam.LastShakeLocalPositionOffset.magnitude, 0.0001f);
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_JumpAttack_SpamClickInAir_NeverRepeats_AndLocksAllActionsUntilFinishedAndLanded()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ground.name = "TestGround_JumpAttackLock";
                ground.transform.position = new Vector3(0f, 499.5f, 0f);
                ground.transform.localScale = new Vector3(100f, 1f, 100f);
                cleanup.Add(ground);
                Physics.SyncTransforms();

                var neutralCam = CreateOffworldCamera(cleanup);
                int jumpAttackHash = Animator.StringToHash("Jump-Attack");

                // ── Trường hợp A: Nhảy bình thường trên mặt phẳng rồi click liên tục mỗi frame + bấm di chuyển / nhảy / Q / E / R ──
                {
                    var hsin = InstantiateRealHsin(new Vector3(0f, 500.05f, 0f), ad: 100, cleanup, out _, out var combat);
                    hsin.gravity = -15f;
                    var cc = hsin.GetComponent<CharacterController>();

                    for (int i = 0; i < 15; i++)
                        hsin.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: null);

                    int landedEvents = 0;
                    hsin.JumpAttackLanded += _ => landedEvents++;

                    // Nhảy lên không trung (~0.17s sau khi nhảy -> đúng cửa sổ trước đây gây lặp Jump-Attack trên không)
                    hsin.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, jumpDown: true, overrideCamera: neutralCam, forceGrounded: null);
                    for (int i = 0; i < 10; i++)
                        hsin.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: null);

                    float startX = hsin.transform.position.x;

                    // Click kích hoạt Jump-Attack lần đầu
                    hsin.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: true, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: null);
                    Assert.AreEqual(1, hsin.ExecutedAttackCount, "[Case A] First air click must trigger exactly 1 Jump-Attack.");
                    Assert.IsTrue(hsin.IsJumpAttackLocked, "[Case A] Must enter Jump-Attack lock immediately.");
                    Assert.IsFalse(combat.CanCastSpell2(), "[Case A] Spell2 (E) must be blocked during Jump-Attack.");
                    Assert.IsFalse(combat.CanCastSpell3(), "[Case A] Spell3 (R) must be blocked during Jump-Attack.");

                    // Click liên tục MỖI FRAME + giữ di chuyển + bấm nhảy + bấm Q trong suốt thời gian khóa
                    bool unlockedAfterFinishAndLand = false;
                    for (int i = 0; i < 180; i++)
                    {
                        hsin.StepFullFrameWithAnimatorForTest(
                            moveInput: new Vector2(1f, 0f),
                            attackDown: true,
                            dt: 1f / 60f,
                            jumpDown: true,
                            spell1Down: true,
                            overrideCamera: neutralCam,
                            forceGrounded: null);

                        if (hsin.IsJumpAttackLocked)
                        {
                            Assert.AreEqual(1, hsin.ExecutedAttackCount,
                                $"[Case A] Spam clicking must NOT re-trigger Jump-Attack while locked (step={i}).");
                            Assert.IsFalse(hsin.HasBufferedAttack, "[Case A] Clicks during Jump-Attack must not buffer.");
                            Assert.IsFalse(hsin.HasBufferedSpell1, "[Case A] Q during Jump-Attack must not buffer.");
                            Assert.IsFalse(hsin.isFoxForm, "[Case A] Q must not activate during Jump-Attack.");
                            Assert.IsFalse(combat.CanCastSpell2(), "[Case A] E must remain blocked while Jump-Attack is locked.");
                            Assert.IsFalse(combat.CanCastSpell3(), "[Case A] R must remain blocked while Jump-Attack is locked.");
                            Assert.Less(Mathf.Abs(hsin.transform.position.x - startX), 0.02f,
                                $"[Case A] Player must not move horizontally during Jump-Attack (step={i}).");
                        }
                        else
                        {
                            unlockedAfterFinishAndLand = true;
                            Assert.IsTrue(cc.isGrounded, "[Case A] Must only unlock after landing on the ground.");
                            Assert.AreEqual(1, landedEvents, "[Case A] Landing impact must have fired before/at unlock.");
                            break;
                        }
                    }

                    Assert.IsTrue(unlockedAfterFinishAndLand, "[Case A] Jump-Attack must unlock once finished and landed.");
                    Assert.IsTrue(combat.CanCastSpell2(), "[Case A] E must become available again after Jump-Attack finishes and lands.");
                    Assert.IsTrue(combat.CanCastSpell3(), "[Case A] R must become available again after Jump-Attack finishes and lands.");

                    // Sau khi kết thúc Jump-Attack và tiếp đất: di chuyển hoạt động lại bình thường
                    float postLandX = hsin.transform.position.x;
                    for (int i = 0; i < 15; i++)
                        hsin.StepFullFrameWithAnimatorForTest(new Vector2(1f, 0f), attackDown: false, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: null);
                    Assert.Greater(hsin.transform.position.x - postLandX, 0.20f,
                        "[Case A] Player must be able to move normally after Jump-Attack finishes and lands.");

                    // Sau khi tiếp đất: click đánh thường sẽ thực hiện đòn trên mặt đất (không phải Jump-Attack)
                    int countBeforeGroundClick = hsin.ExecutedAttackCount;
                    hsin.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: true, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: null);
                    Assert.AreEqual(countBeforeGroundClick + 1, hsin.ExecutedAttackCount,
                        "[Case A] Clicking after landing must trigger a normal ground attack.");
                    Assert.IsFalse(hsin.IsJumpAttackLocked,
                        "[Case A] Attacking after landing must NOT trigger Jump-Attack.");
                }

                // ── Trường hợp B: Nhảy từ trên cao (animation Jump-Attack kết thúc TRƯỚC khi chạm đất) + spam click liên tục ──
                {
                    var hsinHigh = InstantiateRealHsin(new Vector3(15f, 506.0f, 0f), ad: 100, cleanup, out _, out var combatHigh);
                    hsinHigh.gravity = -15f;
                    var ccHigh = hsinHigh.GetComponent<CharacterController>();

                    // Rơi vài frame để chắc chắn đang ở trên không
                    for (int i = 0; i < 12; i++)
                        hsinHigh.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: null);
                    Assert.Greater(hsinHigh.transform.position.y, 504.0f);

                    int highLandedEvents = 0;
                    hsinHigh.JumpAttackLanded += _ => highLandedEvents++;
                    float highStartX = hsinHigh.transform.position.x;

                    hsinHigh.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: true, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: null);
                    Assert.AreEqual(1, hsinHigh.ExecutedAttackCount);
                    Assert.IsTrue(hsinHigh.IsJumpAttackLocked);

                    bool sawAnimEndWhileStillAirborne = false;
                    bool highUnlockedOnGround = false;
                    for (int i = 0; i < 240; i++)
                    {
                        hsinHigh.StepFullFrameWithAnimatorForTest(
                            moveInput: new Vector2(1f, 0f),
                            attackDown: true,
                            dt: 1f / 60f,
                            jumpDown: true,
                            spell1Down: true,
                            overrideCamera: neutralCam,
                            forceGrounded: null);

                        var cur = hsinHigh.animator.GetCurrentAnimatorStateInfo(0);
                        bool inTrans = hsinHigh.animator.IsInTransition(0);
                        var next = inTrans ? hsinHigh.animator.GetNextAnimatorStateInfo(0) : cur;
                        bool inJumpAttackState = inTrans ? next.shortNameHash == jumpAttackHash : cur.shortNameHash == jumpAttackHash;

                        if (!inJumpAttackState && i > 20 && !ccHigh.isGrounded && hsinHigh.transform.position.y > 500.5f)
                        {
                            sawAnimEndWhileStillAirborne = true;
                            Assert.IsTrue(hsinHigh.IsJumpAttackLocked,
                                $"[Case B] Must STAY locked after Jump-Attack animation finishes while still airborne (y={hsinHigh.transform.position.y:F2}).");
                            Assert.AreEqual(1, hsinHigh.ExecutedAttackCount,
                                "[Case B] Spam clicking after animation ends mid-air must NOT start a second Jump-Attack.");
                            Assert.IsFalse(combatHigh.CanCastSpell2(), "[Case B] E must stay blocked until landed.");
                            Assert.IsFalse(combatHigh.CanCastSpell3(), "[Case B] R must stay blocked until landed.");
                            Assert.Less(Mathf.Abs(hsinHigh.transform.position.x - highStartX), 0.02f,
                                "[Case B] Must not move horizontally before touching the ground.");
                        }

                        if (!hsinHigh.IsJumpAttackLocked)
                        {
                            highUnlockedOnGround = true;
                            Assert.IsTrue(ccHigh.isGrounded, "[Case B] Unlock must happen only after landing.");
                            Assert.AreEqual(1, highLandedEvents, "[Case B] Landing impact must fire upon ground contact.");
                            Assert.AreEqual(1, hsinHigh.ExecutedAttackCount, "[Case B] Only 1 Jump-Attack must occur during the entire fall.");
                            break;
                        }
                    }

                    Assert.IsTrue(sawAnimEndWhileStillAirborne, "[Case B] Expected Jump-Attack animation to finish before touching ground from 6m height.");
                    Assert.IsTrue(highUnlockedOnGround, "[Case B] Jump-Attack must unlock once Hsin lands on the ground.");
                }

                // ── Trường hợp C: Tiếp đất TRƯỚC khi animation Jump-Attack kết thúc -> vẫn khóa cho tới hết animation Jump-Attack ──
                {
                    var hsinLow = InstantiateRealHsin(new Vector3(-15f, 500.05f, 0f), ad: 100, cleanup, out _, out var combatLow);
                    hsinLow.gravity = -15f;
                    var ccLow = hsinLow.GetComponent<CharacterController>();

                    for (int i = 0; i < 15; i++)
                        hsinLow.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: null);

                    int lowLandedEvents = 0;
                    hsinLow.JumpAttackLanded += _ => lowLandedEvents++;

                    // Nhảy rồi đợi rơi gần sát mặt đất (< 0.35m) mới bấm Jump-Attack (đồng thời giảm dropFrame để rơi chạm đất rất sớm trước khi hết animation)
                    hsinLow.jumpAttackDropFrame = 3;
                    hsinLow.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, jumpDown: true, overrideCamera: neutralCam, forceGrounded: null);
                    for (int i = 0; i < 45; i++)
                    {
                        hsinLow.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: null);
                        if (hsinLow.VerticalVelocity < -2.0f && hsinLow.transform.position.y <= 500.45f)
                            break;
                    }
                    Assert.IsFalse(ccLow.isGrounded, "[Case C] Hsin must still be airborne right before low Jump-Attack.");

                    float lowStartX = hsinLow.transform.position.x;
                    hsinLow.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: true, dt: 1f / 60f, overrideCamera: neutralCam, forceGrounded: null);
                    Assert.AreEqual(1, hsinLow.ExecutedAttackCount);
                    Assert.IsTrue(hsinLow.IsJumpAttackLocked);

                    bool sawGroundedWhileStillLockedForAnim = false;
                    bool lowUnlockedAfterAnimFinished = false;
                    for (int i = 0; i < 180; i++)
                    {
                        hsinLow.StepFullFrameWithAnimatorForTest(
                            moveInput: new Vector2(1f, 0f),
                            attackDown: true,
                            dt: 1f / 60f,
                            jumpDown: true,
                            spell1Down: true,
                            overrideCamera: neutralCam,
                            forceGrounded: null);

                        var cur = hsinLow.animator.GetCurrentAnimatorStateInfo(0);
                        bool inTrans = hsinLow.animator.IsInTransition(0);
                        if (ccLow.isGrounded && !inTrans && cur.shortNameHash == jumpAttackHash && cur.normalizedTime < 0.85f)
                        {
                            sawGroundedWhileStillLockedForAnim = true;
                            Assert.IsTrue(hsinLow.IsJumpAttackLocked,
                                $"[Case C] Even after touching ground, must stay locked until Jump-Attack animation finishes (norm={cur.normalizedTime:F2}).");
                            Assert.AreEqual(1, hsinLow.ExecutedAttackCount, "[Case C] Must not attack before Jump-Attack animation ends.");
                            Assert.IsFalse(combatLow.CanCastSpell2(), "[Case C] E must stay blocked until Jump-Attack animation ends.");
                            Assert.IsFalse(combatLow.CanCastSpell3(), "[Case C] R must stay blocked until Jump-Attack animation ends.");
                            Assert.Less(Mathf.Abs(hsinLow.transform.position.x - lowStartX), 0.02f,
                                "[Case C] Must not move until Jump-Attack animation ends.");
                        }

                        if (!hsinLow.IsJumpAttackLocked)
                        {
                            lowUnlockedAfterAnimFinished = true;
                            Assert.AreEqual(1, lowLandedEvents);
                            break;
                        }
                    }

                    Assert.IsTrue(sawGroundedWhileStillLockedForAnim, "[Case C] Expected Hsin to land before Jump-Attack animation finished.");
                    Assert.IsTrue(lowUnlockedAfterAnimFinished, "[Case C] Jump-Attack must unlock once animation finishes on the ground.");
                }
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_Spell3_R_ShakesAllLookingPlayersWithin25m_ProportionalToDistance()
        {
            var cleanup = new List<GameObject>();
            try
            {
                Vector3 origin = new Vector3(0f, 500f, 0f);
                var hsin = InstantiateRealHsin(origin, ad: 0, cleanup, out _, out var combat);
                combat.Spell3TrailsSpawned += (fx, _) => { if (fx != null) cleanup.Add(fx); };
                combat.Spell3HitVfxSpawned += (fx, _) => { if (fx != null) cleanup.Add(fx); };

                // Đặt mục tiêu R tại origin + (0, 0, 10) -> vị trí trúng (aimPos) khoảng origin + (0, 1.05, 10)
                var enemy = CreateDummyEntity("Spell3Target", origin + new Vector3(0f, 0f, 10f), teamId: 2, hp: 1000, cleanup);
                Vector3 expectedHitPos = enemy.GetAimWorldPosition();

                // Tạo 6 người chơi với camera ở các khoảng cách và hướng nhìn khác nhau quanh vị trí R trúng:
                // 1. Gần (5m), đang nhìn vào -> rung ~80%
                var nearPlayer = CreateDummyEntity("Observer_5m_Looking", expectedHitPos + new Vector3(0f, -1.05f, -5f), 1, 1000, cleanup);
                var nearCam = CreateCameraLookingAt("Cam_5m_Looking", nearPlayer.transform, expectedHitPos, cleanup);

                // 2. Trung bình (15m), đang nhìn vào -> rung ~40% (bằng đúng 1/2 người ở 5m)
                var midPlayer = CreateDummyEntity("Observer_15m_Looking", expectedHitPos + new Vector3(0f, -1.05f, -15f), 1, 1000, cleanup);
                var midCam = CreateCameraLookingAt("Cam_15m_Looking", midPlayer.transform, expectedHitPos, cleanup);

                // 3. Rìa bán kính (24m), đang nhìn vào -> rung nhẹ ~4%
                var edgePlayer = CreateDummyEntity("Observer_24m_Looking", expectedHitPos + new Vector3(24f, -1.05f, 0f), 1, 1000, cleanup);
                var edgeCam = CreateCameraLookingAt("Cam_24m_Looking", edgePlayer.transform, expectedHitPos, cleanup);

                // 4. Rất gần (5m) nhưng quay lưng (nhìn ngược hướng) -> KHÔNG rung
                var awayPlayer = CreateDummyEntity("Observer_5m_Away", expectedHitPos + new Vector3(0f, -1.05f, -5f), 1, 1000, cleanup);
                var awayCam = CreateCameraLookingAt("Cam_5m_Away", awayPlayer.transform, expectedHitPos + new Vector3(0f, 0f, -30f), cleanup);

                // 5. Gần (8m) nhưng nhìn lệch ngang 90° (ngoài khung hình) -> KHÔNG rung
                var sidePlayer = CreateDummyEntity("Observer_8m_Side", expectedHitPos + new Vector3(0f, -1.05f, -8f), 1, 1000, cleanup);
                var sideCam = CreateCameraLookingAt("Cam_8m_Side", sidePlayer.transform, expectedHitPos + new Vector3(30f, 0f, -8f), cleanup);

                // 6. Quá xa (26m > 25m) dù đang nhìn thẳng vào -> KHÔNG rung
                var farPlayer = CreateDummyEntity("Observer_26m_Looking", expectedHitPos + new Vector3(0f, -1.05f, -26f), 1, 1000, cleanup);
                var farCam = CreateCameraLookingAt("Cam_26m_Looking", farPlayer.transform, expectedHitPos, cleanup);

                Assert.IsTrue(nearCam.IsLookingAtWorldPosition(expectedHitPos), "NearCam must be looking at impact point.");
                Assert.IsTrue(midCam.IsLookingAtWorldPosition(expectedHitPos), "MidCam must be looking at impact point.");
                Assert.IsTrue(edgeCam.IsLookingAtWorldPosition(expectedHitPos), "EdgeCam must be looking at impact point.");
                Assert.IsFalse(awayCam.IsLookingAtWorldPosition(expectedHitPos), "AwayCam must NOT be looking at impact point.");
                Assert.IsFalse(sideCam.IsLookingAtWorldPosition(expectedHitPos), "SideCam must NOT be looking at impact point.");
                Assert.IsTrue(farCam.IsLookingAtWorldPosition(expectedHitPos), "FarCam is looking at impact point but beyond 25m.");

                // Thi triển chiêu R thật của Hsin
                HsinSpell3Projectile spawnedProj = null;
                combat.Spell3ProjectileSpawned += p => spawnedProj = p;

                hsin.animator.ResetTrigger("Spell3");
                hsin.animator.Play("Idle", 0, 0f);
                hsin.animator.Update(0f);

                IEnumerator routine = combat.CreateSpell3RoutineForTest(enemy);
                for (int i = 0; i < 180; i++)
                {
                    hsin.StepFullFrameWithAnimatorForTest(Vector2.zero, attackDown: false, dt: 1f / 60f, forceGrounded: true);
                    if (!routine.MoveNext())
                        break;
                }

                Assert.NotNull(spawnedProj, "Spell3 must spawn projectile.");
                Assert.AreEqual(0, nearCam.ShakeTriggerCount, "Shake must NOT trigger before R hits target.");

                for (int i = 0; i < 120 && spawnedProj != null && !spawnedProj.IsCompleted; i++)
                    spawnedProj.Step(0.02f);

                // Kiểm tra các camera ĐƯỢC rung và KHÔNG ĐƯỢC rung
                Assert.AreEqual(1, nearCam.ShakeTriggerCount, "Player at 5m looking at R hit must shake.");
                Assert.AreEqual(1, midCam.ShakeTriggerCount, "Player at 15m looking at R hit must shake.");
                Assert.AreEqual(1, edgeCam.ShakeTriggerCount, "Player at 24m looking at R hit must shake.");
                Assert.AreEqual(0, awayCam.ShakeTriggerCount, "Player looking away from R hit must NOT shake.");
                Assert.AreEqual(0, sideCam.ShakeTriggerCount, "Player looking 90 deg off-screen must NOT shake.");
                Assert.AreEqual(0, farCam.ShakeTriggerCount, "Player beyond 25m must NOT shake even when looking at R hit.");

                // Kiểm tra độ rung giảm tỷ lệ tuyến tính theo khoảng cách (1 - d/25)
                float nearAmp = nearCam.LastShakeEvent.PositionAmplitude;
                float midAmp  = midCam.LastShakeEvent.PositionAmplitude;
                float edgeAmp = edgeCam.LastShakeEvent.PositionAmplitude;

                Assert.AreEqual(0.80f, nearCam.LastShakeEvent.DistanceFactor, 0.02f, "5m / 25m -> factor 0.80.");
                Assert.AreEqual(0.40f, midCam.LastShakeEvent.DistanceFactor, 0.02f, "15m / 25m -> factor 0.40.");
                Assert.AreEqual(0.04f, edgeCam.LastShakeEvent.DistanceFactor, 0.02f, "24m / 25m -> factor 0.04.");

                Assert.Greater(nearAmp, midAmp, "Closer player must experience stronger shake than mid-distance player.");
                Assert.Greater(midAmp, edgeAmp, "Mid-distance player must experience stronger shake than edge-distance player.");
                Assert.AreEqual(2.0f, nearAmp / midAmp, 0.05f, "Shake intensity at 5m (0.8) must be 2x intensity at 15m (0.4).");

                // Kiểm tra biên độ rung thực tế của camera khi cập nhật khung hình
                nearCam.StepCameraImmediateForTest(1f / 60f);
                midCam.StepCameraImmediateForTest(1f / 60f);
                Assert.Greater(nearCam.LastShakeLocalPositionOffset.magnitude, 0.01f);
                Assert.Greater(midCam.LastShakeLocalPositionOffset.magnitude, 0.005f);
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        // ═════════════════════════ Helpers ═════════════════════════

        private static HsinMovement InstantiateRealHsin(
            Vector3 pos,
            int ad,
            List<GameObject> cleanup,
            out PlayerEntity entity,
            out HsinCombat combat,
            bool isLocal = true,
            int teamId = 1,
            int startingHealth = 500)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
            Assert.NotNull(prefab, $"Missing {HsinPrefabPath}");
            GameObject go = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity);
            cleanup.Add(go);
            go.SetActive(true);

            var movement = go.GetComponent<HsinMovement>();
            entity = go.GetComponent<PlayerEntity>();
            combat = go.GetComponent<HsinCombat>();
            var audio = go.GetComponent<HsinAudio>();
            if (audio == null) audio = go.AddComponent<HsinAudio>();

            var customStats = new PlayerStatsDefinition
            {
                hp = Mathf.Max(100, startingHealth),
                ad = ad,
                ap = 100,
                armor = 0,
                magicArmor = 0,
                attackRange = 2.5f,
                moveSpeed = 6f,
                walkSpeed = 1.5f,
                sprintSpeed = 8f
            };
            var jsonAsset = new TextAsset(JsonUtility.ToJson(customStats)) { hideFlags = HideFlags.DontSave };
            var configField = typeof(PlayerEntity).GetField("championConfigJson", BindingFlags.Instance | BindingFlags.NonPublic);
            configField?.SetValue(entity, jsonAsset);

            InvokeNonPublic(entity, "Awake");
            InvokeNonPublic(audio, "Awake");
            InvokeNonPublic(movement, "Awake");
            InvokeNonPublic(combat, "Awake");
            InvokeNonPublic(movement, "Start");
            entity.Configure(isLocal ? "HsinTestLocal" : "HsinTestBot", teamId, localPlayer: isLocal, startingHealth: startingHealth);
            return movement;
        }

        private static PlayerEntity CreateDummyEntity(string name, Vector3 pos, int teamId, int hp, List<GameObject> cleanup)
        {
            var go = new GameObject(name);
            go.transform.position = pos;
            cleanup.Add(go);

            var entity = go.AddComponent<PlayerEntity>();
            var stats = new PlayerStatsDefinition { hp = hp, armor = 0, magicArmor = 0, attackRange = 2.5f };
            var jsonAsset = new TextAsset(JsonUtility.ToJson(stats)) { hideFlags = HideFlags.DontSave };
            var field = typeof(PlayerEntity).GetField("championConfigJson", BindingFlags.Instance | BindingFlags.NonPublic);
            field?.SetValue(entity, jsonAsset);
            entity.Configure(name, teamId, localPlayer: false, startingHealth: hp);
            return entity;
        }

        private static Camera CreateOffworldCamera(List<GameObject> cleanup)
        {
            var go = new GameObject("OffworldNeutralTestCamera");
            go.transform.position = new Vector3(0f, -5000f, 0f);
            go.transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            cleanup.Add(go);
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 60f;
            cam.aspect = 16f / 9f;
            return cam;
        }

        private static ThirdPersonOrbitCamera CreateOrbitCamera(
            string name,
            Transform target,
            float yaw,
            float pitch,
            List<GameObject> cleanup)
        {
            var go = new GameObject(name);
            cleanup.Add(go);

            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 60f;
            cam.aspect = 16f / 9f;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 300f;

            var orbit = go.AddComponent<ThirdPersonOrbitCamera>();
            orbit.target = target;
            orbit.enableCollision = false;
            orbit.lockCursor = false;
            InvokeNonPublic(orbit, "Awake");
            orbit.SetRotationInstant(yaw, pitch);
            return orbit;
        }

        private static ThirdPersonOrbitCamera CreateCameraLookingAt(
            string name,
            Transform target,
            Vector3 lookTargetWorldPos,
            List<GameObject> cleanup)
        {
            var orbit = CreateOrbitCamera(name, target, yaw: 0f, pitch: 85f, cleanup);
            Vector3 pivot = target.position + orbit.targetOffset;
            Vector3 dirFromPivotToLook = lookTargetWorldPos - pivot;
            if (dirFromPivotToLook.sqrMagnitude > 0.0001f)
            {
                // Đặt camera ở phía sau pivot so với lookTargetWorldPos để nhìn xuyên qua pivot về lookTargetWorldPos
                Vector3 dirFromPivotToCam = -dirFromPivotToLook.normalized;
                float pitch = Mathf.Acos(Mathf.Clamp(dirFromPivotToCam.y, -1f, 1f)) * Mathf.Rad2Deg;
                float yaw = Mathf.Repeat(Mathf.Atan2(dirFromPivotToCam.x, dirFromPivotToCam.z) * Mathf.Rad2Deg, 360f);
                orbit.SetRotationInstant(yaw, Mathf.Clamp(pitch, orbit.minPitch, orbit.maxPitch));
            }
            return orbit;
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
