using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Game.Champions.Hsin;
using Game.Champions.Hsin.EditorTools;
using Game.Entity.Player;
using Game.Networking;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Game.EditorTests
{
    /// <summary>
    /// Bộ kiểm thử tổng hợp tự động xác minh 5 hệ thống mới:
    /// 1. Champion Damage JSON (Hsin-damage.json + công thức "% ad", "% ap", flat, type).
    /// 2. Thể lực (Shift drain -> 0 tụt về Walk 3s rồi mới hồi, Chuột phải Dash nhanh hơn Shift + CD 1.5s, StaminaArcHUD tự ẩn/hiện).
    /// 3. SpawnPointFinder (đúng 100m quanh cờ ngẫu nhiên, không nước, không kẹt) + Drop-in 1.5s / Jump / FX_LootDrop_Blue không loop / 5s mở khóa.
    /// 4. Hồi sinh tăng dần (5s -> +2s -> tối đa 24s) + Camera theo dõi đồng đội (click đổi đồng đội, hết đồng đội giữ nguyên vị trí bị hạ).
    /// 5. Firebase RTDB Auth/Room serialization + STUN RFC 5389 + kết nối UDP P2P thực tế trên loopback.
    /// </summary>
    [InitializeOnLoad]
    [TestFixture]
    public static class NewSystemsVerificationTests
    {
        private const string FlagPath = "Temp/run_new_systems_verify.flag";
        private const string LogPath  = "Logs/NewSystemsVerification.log";

        static NewSystemsVerificationTests()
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
                EditorApplication.delayCall += RunFlagTriggeredVerification;
                return;
            }

            try { File.Delete(FlagPath); } catch { }

            // Đồng bộ prefab Hsin & ChampionCatalog trước khi kiểm thử
            HsinSkillSetupTool.ApplyAll();
            ChampionCatalog.EnsureCatalogAsset();
            RunAllChecksToLog();
        }

        [MenuItem("Tools/Verify/Run All New Systems Verification")]
        public static void RunAllChecksToLog()
        {
            var sb = new StringBuilder();
            int passed = 0;
            int failed = 0;

            void RunCase(string name, Action test)
            {
                try
                {
                    test();
                    passed++;
                    sb.AppendLine($"[PASS] {name}");
                }
                catch (Exception ex)
                {
                    failed++;
                    sb.AppendLine($"[FAIL] {name}: {ex}");
                }
            }

            sb.AppendLine("=== New Systems Verification (Firebase Auth, P2P, Damage JSON, Stamina/Dash, Spawn/Respawn/Spectator) ===");
            sb.AppendLine($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

            RunCase(nameof(Test_DamageJson_ParsesCustomFormulas_AndDrivesHsinCombat), Test_DamageJson_ParsesCustomFormulas_AndDrivesHsinCombat);
            RunCase(nameof(Test_Stamina_ShiftDrain_ExhaustedWalk3s_ThenRegen_AndRightClickDash15sCd), Test_Stamina_ShiftDrain_ExhaustedWalk3s_ThenRegen_AndRightClickDash15sCd);
            RunCase(nameof(Test_StaminaArcHud_AppearsOnDrain_AndFadesOutWhenFullIdle), Test_StaminaArcHud_AppearsOnDrain_AndFadesOutWhenFullIdle);
            RunCase(nameof(Test_SpawnPointFinder_Exact100mFromRandomBanner_RejectsStuckAndWater), Test_SpawnPointFinder_Exact100mFromRandomBanner_RejectsStuckAndWater);
            RunCase(nameof(Test_SpawnSequence_Hidden15s_DropWithNonLoopLootDropBlue_UnlockAt5s), Test_SpawnSequence_Hidden15s_DropWithNonLoopLootDropBlue_UnlockAt5s);
            RunCase(nameof(Test_SpawnCameraAnchoredAtLandingPoint_AndRestoresOnLanding), Test_SpawnCameraAnchoredAtLandingPoint_AndRestoresOnLanding);
            RunCase(nameof(Test_RespawnTimerScaling_5To24s_AndSpectatorCameraCycling), Test_RespawnTimerScaling_5To24s_AndSpectatorCameraCycling);
            RunCase(nameof(Test_WhiteTeammateName_HudScaleSetting_AndBottomLeftMinimapAllEntities), Test_WhiteTeammateName_HudScaleSetting_AndBottomLeftMinimapAllEntities);
            RunCase(nameof(Test_RightKda_MinimapVisionCone_AndBottomRightSkillCooldownHud), Test_RightKda_MinimapVisionCone_AndBottomRightSkillCooldownHud);
            RunCase(nameof(Test_Banner10Points_1000Target_KdaAssistTracking_AndWinningTeamMvp), Test_Banner10Points_1000Target_KdaAssistTracking_AndWinningTeamMvp);
            RunCase(nameof(Test_OutOfCombatHealthRegen_StartsAt9s_ResetsOnCombat_HealsToFull), Test_OutOfCombatHealthRegen_StartsAt9s_ResetsOnCombat_HealsToFull);
            RunCase(nameof(Test_FirebaseAuthRoomHelpers_StunParser_AndLiveP2PUdpLoopback), Test_FirebaseAuthRoomHelpers_StunParser_AndLiveP2PUdpLoopback);
            RunCase(nameof(Test_RemoteHsinMovesSmoothly_WithoutLateUpdateSnapBack_AndPerSlotEntitySeq), Test_RemoteHsinMovesSmoothly_WithoutLateUpdateSnapBack_AndPerSlotEntitySeq);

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
        public static void Test_DamageJson_ParsesCustomFormulas_AndDrivesHsinCombat()
        {
            var stats = new PlayerStatsDefinition { ad = 200, ap = 100, hp = 2000 };
            stats.Normalize();

            // Kiểm tra JSON chuẩn và cả cú pháp viết gọn không dấu ngoặc kép theo ví dụ user
            var cfg = ChampionDamageConfig.Parse("{ spell1: 200% ad, \"attack2\": \"170% ad\", \"spell3\": \"50 + 225% ad magic\" }");
            Assert.IsTrue(cfg.TryEvaluate("spell1", stats, out int s1Dmg, out PlayerDamageType s1Type));
            Assert.AreEqual(400, s1Dmg, "spell1 = 200% ad (200 * 2.0 = 400)");
            Assert.AreEqual(PlayerDamageType.Physical, s1Type);

            Assert.IsTrue(cfg.TryEvaluate("attack2", stats, out int a2Dmg, out _));
            Assert.AreEqual(340, a2Dmg, "attack2 = 170% ad (200 * 1.7 = 340)");

            Assert.IsTrue(cfg.TryEvaluate("spell3", stats, out int s3Dmg, out PlayerDamageType s3Type));
            Assert.AreEqual(500, s3Dmg, "spell3 = 50 + 225% ad = 500");
            Assert.AreEqual(PlayerDamageType.Magical, s3Type);

            // Kiểm tra Hsin-damage.json tồn tại & đã gắn trên Hsin.prefab
            var hsinDamageAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(HsinSkillSetupTool.HsinDamageJsonPath);
            Assert.NotNull(hsinDamageAsset, "Missing Hsin-damage.json");

            var hsinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinSkillSetupTool.HsinPrefabPath);
            Assert.NotNull(hsinPrefab);
            var prefabEntity = hsinPrefab.GetComponent<PlayerEntity>();
            Assert.NotNull(prefabEntity);
            Assert.AreEqual(hsinDamageAsset, prefabEntity.ChampionDamageJson, "Hsin.prefab must serialize Hsin-damage.json on PlayerEntity.");

            // Kiểm tra áp dụng thực tế lên PlayerEntity với custom JSON { attack2: 170% ad }
            var cleanup = new List<GameObject>();
            try
            {
                var go = new GameObject("DamageJsonTestPlayer");
                cleanup.Add(go);
                var ent = go.AddComponent<PlayerEntity>();
                ent.Stats.ad = 100;
                ent.SetChampionDamageJsonText("{ \"attack2\": \"170% ad\", \"spell1\": \"200% ad\" }");
                Assert.AreEqual(170, ent.CalculateAbilityDamage("attack2"), "PlayerEntity must compute 170% AD from JSON.");
                Assert.AreEqual(200, ent.CalculateAbilityDamage("spell1"), "PlayerEntity must compute 200% AD from JSON.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_Stamina_ShiftDrain_ExhaustedWalk3s_ThenRegen_AndRightClickDash15sCd()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var go = new GameObject("StaminaTestPlayer");
                cleanup.Add(go);
                var ent = go.AddComponent<PlayerEntity>();
                ent.Configure("Local", 1, localPlayer: true, startingHealth: 1000);
                var stamina = go.AddComponent<PlayerStamina>();
                stamina.ResetFull();

                Assert.AreEqual(200f, stamina.CurrentStamina, 0.01f, "Stamina pool must be increased to 200.");
                Assert.IsFalse(stamina.IsExhausted);

                // 1. Giữ Shift chạy nhanh liên tục -> tiêu hao thể lực tới 0
                for (int i = 0; i < 120; i++)
                {
                    stamina.Tick(0.1f, isActivelySprinting: true);
                    if (stamina.IsExhausted) break;
                }

                Assert.AreEqual(0f, stamina.CurrentStamina, 0.01f, "Stamina must reach 0 after continuous sprint.");
                Assert.IsTrue(stamina.IsExhausted, "Must enter exhausted Walk penalty when stamina reaches 0.");
                Assert.AreEqual(3.0f, stamina.ExhaustedTimeRemaining, 0.15f, "Exhausted Walk penalty must last 3 seconds.");
                Assert.IsFalse(stamina.CanSprint, "Cannot sprint while exhausted.");
                Assert.IsFalse(stamina.CanDash, "Cannot dash while exhausted.");

                // 2. Trong suốt 2.5s đầu của trạng thái kiệt sức: thể lực vẫn giữ 0, chưa hồi
                for (int i = 0; i < 25; i++)
                    stamina.Tick(0.1f, isActivelySprinting: false);
                Assert.IsTrue(stamina.IsExhausted, "Still exhausted at 2.5s.");
                Assert.AreEqual(0f, stamina.CurrentStamina, 0.01f, "Stamina must stay 0 during the 3s walk penalty.");

                // 3. Sau 3.0s: hết kiệt sức Walk và thể lực bắt đầu hồi, NHƯNG vẫn khóa Shift & Chuột phải cho đến khi hồi ĐẦY 100%
                for (int i = 0; i < 20; i++)
                    stamina.Tick(0.1f, isActivelySprinting: false);
                Assert.IsFalse(stamina.IsExhausted, "Exhaustion Walk penalty must clear after 3 seconds.");
                Assert.IsTrue(stamina.IsWaitingForFullRecovery, "Must stay locked until stamina refills to 100%.");
                Assert.Greater(stamina.CurrentStamina, 20f, "Stamina must gradually regenerate after 3s penalty ends.");
                Assert.Less(stamina.CurrentStamina, stamina.MaxStamina, "Stamina should still be partially recovering.");
                Assert.IsFalse(stamina.CanSprint, "Cannot Shift/Sprint before stamina refills to 100%.");
                Assert.IsFalse(stamina.CanDash, "Cannot Right-Click/Dash before stamina refills to 100%.");
                Assert.IsFalse(stamina.TryStartDash(Vector3.forward, out _), "Dash must be rejected while waiting for full recovery.");

                // Chờ hồi đầy 100% (200 / 200) -> mở khóa cả Shift lẫn Chuột phải
                for (int i = 0; i < 100 && stamina.CurrentStamina < stamina.MaxStamina; i++)
                    stamina.Tick(0.1f, isActivelySprinting: false);
                Assert.AreEqual(stamina.MaxStamina, stamina.CurrentStamina, 0.01f, "Stamina must refill to 100%.");
                Assert.IsFalse(stamina.IsWaitingForFullRecovery, "Full recovery lock must clear once stamina is 100%.");
                Assert.IsTrue(stamina.CanSprint, "Sprint must unlock once stamina is full.");
                Assert.IsTrue(stamina.CanDash, "Dash must unlock once stamina is full.");

                // 3.5. Bot (không phải local player) cũng có thanh thể lực hoạt động giống hệt người chơi
                var botGo = new GameObject("StaminaTestBot");
                cleanup.Add(botGo);
                var botEnt = botGo.AddComponent<PlayerEntity>();
                botEnt.Configure("Bot1", 2, localPlayer: false, startingHealth: 1000);
                var botStamina = botGo.AddComponent<PlayerStamina>();
                botStamina.ResetFull();
                Assert.IsTrue(botStamina.IsSystemActive, "Bots must have active stamina system.");
                botStamina.Tick(1.0f, isActivelySprinting: true);
                Assert.Less(botStamina.CurrentStamina, botStamina.MaxStamina, "Bot must consume stamina when sprinting.");

                // 4. Chuột phải Dash: tốn nhiều thể lực, cooldown đúng 1.5s, nhanh hơn Shift
                stamina.ResetFull();
                bool dashed = stamina.TryStartDash(Vector3.forward, out Vector3 dashDir);
                Assert.IsTrue(dashed, "Dash should succeed at full stamina.");
                Assert.Less(stamina.CurrentStamina, 170f, "Dash must consume a large chunk of stamina.");
                Assert.AreEqual(1.5f, stamina.DashCooldownRemaining, 0.01f, "Dash cooldown must be 1.5s.");
                Assert.Greater(stamina.DashSpeedMultiplier, 1.3f, "Dash speed must be faster than sprint.");
                Assert.Greater(stamina.DashAnimSpeedMultiplier, 1.3f, "Dash animation speed must be faster than sprint.");

                // Không thể dash tiếp khi đang cooldown (sau 0.5s vẫn bị chặn)
                for (int i = 0; i < 5; i++) stamina.Tick(0.1f, false);
                Assert.IsFalse(stamina.TryStartDash(Vector3.forward, out _), "Dash must be blocked during 1.5s cooldown.");

                // Sau tổng 1.6s -> hết cooldown -> dash lại thành công
                for (int i = 0; i < 11; i++) stamina.Tick(0.1f, false);
                Assert.IsTrue(stamina.TryStartDash(Vector3.forward, out _), "Dash must be ready after 1.5s cooldown.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_StaminaArcHud_AppearsOnDrain_AndFadesOutWhenFullIdle()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var playerGo = new GameObject("ArcHudPlayer");
                cleanup.Add(playerGo);
                var ent = playerGo.AddComponent<PlayerEntity>();
                ent.Configure("Local", 1, true, 1000);
                var stamina = playerGo.AddComponent<PlayerStamina>();
                stamina.ResetFull();

                var hudGo = new GameObject("TestStaminaArcHUD");
                cleanup.Add(hudGo);
                var hud = hudGo.AddComponent<StaminaArcHUD>();
                hud.overrideLocalPlayer = ent;
                hud.RefreshImmediate();

                // Đầy & không tương tác -> ẩn
                Assert.IsFalse(hud.IsArcVisible, "Arc HUD must start hidden when stamina is full with no interaction.");

                // Tiêu hao thể lực -> hiện lên mờ nhẹ (không che màn hình)
                stamina.Tick(0.5f, isActivelySprinting: true);
                for (int i = 0; i < 15; i++) hud.StepVisual(0.05f);
                Assert.IsTrue(hud.IsArcVisible, "Arc HUD must become visible when stamina drains.");
                Assert.Greater(hud.CurrentAlpha, 0.35f, "Arc HUD must be visibly rendered when stamina drains.");
                Assert.LessOrEqual(hud.CurrentAlpha, 0.60f, "Arc HUD must stay translucent so it does not obstruct the view.");

                // Hồi đầy và chờ quá idleHideDelay -> tự mờ biến mất
                stamina.ResetFull();
                for (int i = 0; i < 40; i++) hud.StepVisual(0.05f);
                Assert.IsFalse(hud.IsArcVisible, "Arc HUD must fade out and hide when full with no interaction.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_SpawnPointFinder_Exact100mFromRandomBanner_RejectsStuckAndWater()
        {
            var cleanup = new List<GameObject>();
            try
            {
                // Tạo mặt đất phẳng cực rộng ở độ cao y = 2000 (tránh đụng scene hiện có)
                var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cleanup.Add(ground);
                ground.name = "TestFlatGround";
                ground.transform.position = new Vector3(5000f, 1999.5f, 5000f);
                ground.transform.localScale = new Vector3(400f, 1f, 400f);

                // Đặt 1 vật cản lớn chặn một điểm trên vòng tròn 100m để kiểm tra tránh kẹt
                var blocker = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cleanup.Add(blocker);
                blocker.name = "TestObstacleBlocker";
                blocker.transform.position = new Vector3(5100f, 2002f, 5000f);
                blocker.transform.localScale = new Vector3(6f, 6f, 6f);

                Physics.SyncTransforms();

                Vector3 bannerPos = new Vector3(5000f, 2000f, 5000f);
                var banners = new List<Vector3> { bannerPos };
                var used = new List<Vector3>();

                // Điểm bên trong khối cản phải bị từ chối
                bool blockedValid = SpawnPointFinder.ValidateCandidateXZ(
                    new Vector3(5100f, 2000f, 5000f),
                    used,
                    4f,
                    null,
                    null,
                    null,
                    out _);
                Assert.IsFalse(blockedValid, "Candidate overlapping solid obstacle must be rejected.");

                // Tìm spawn quanh cờ ở đúng bán kính 100m
                bool found = SpawnPointFinder.TryFindRandomSpawnAroundBanner(
                    banners,
                    used,
                    out Vector3 spawnPoint,
                    out int bannerIdx,
                    waterSurface: null,
                    suimono: null,
                    targetRadius: 100f,
                    minPlayerSpacing: 4f,
                    deterministicRng: new System.Random(42));

                Assert.IsTrue(found, "Must find a valid spawn point 100m from banner on open flat ground.");
                Assert.AreEqual(0, bannerIdx);

                float distXZ = Vector2.Distance(new Vector2(spawnPoint.x, spawnPoint.z), new Vector2(bannerPos.x, bannerPos.z));
                Assert.AreEqual(100f, distXZ, 0.05f, $"Spawn point must be exactly 100m from chosen banner (actual={distXZ:F2}m).");
                Assert.AreEqual(2000.08f, spawnPoint.y, 0.15f, "Spawn point must rest cleanly on top of ground.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_SpawnSequence_Hidden15s_DropWithNonLoopLootDropBlue_UnlockAt5s()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var vfxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerSpawnSequence.SpawnVfxAssetPath);
                Assert.NotNull(vfxPrefab, $"Missing VFX prefab at {PlayerSpawnSequence.SpawnVfxAssetPath}");

                var catalog = ChampionCatalog.Load();
                Assert.NotNull(catalog);
                Assert.AreEqual(vfxPrefab, catalog.spawnDropVfxPrefab, "ChampionCatalog must reference FX_LootDrop_Blue.prefab.");
                Assert.NotNull(ChampionCatalog.ResolveHeroSplashArt("Hsin"), "Hsin Splash art.png must load.");
                Assert.NotNull(ChampionCatalog.ResolveHeroIcon("Hsin"), "Hsin icon.png must load.");

                var playerGo = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                cleanup.Add(playerGo);
                var ent = playerGo.AddComponent<PlayerEntity>();
                ent.Configure("DropTest", 1, true, 1000);
                var seq = playerGo.AddComponent<PlayerSpawnSequence>();
                var renderer = playerGo.GetComponent<Renderer>();

                GameObject spawnedVfx = null;
                seq.SpawnVfxTriggered += (_, fx) =>
                {
                    spawnedVfx = fx;
                    if (fx != null) cleanup.Add(fx);
                };

                Vector3 groundPos = new Vector3(10f, 5f, 10f);
                seq.BeginInitialMatchSpawn(groundPos, 1.5f, 5.0f, vfxPrefab);

                // t = 0..1.4s: model ẩn, khóa di chuyển, chưa phát VFX
                seq.Step(1.4f);
                Assert.IsTrue(seq.IsModelHidden, "Model must remain hidden before 1.5s.");
                Assert.IsTrue(renderer.forceRenderingOff, "Renderer must be hidden before 1.5s.");
                Assert.IsTrue(seq.IsControlLocked, "Control must be locked before 5s.");
                Assert.IsNull(spawnedVfx, "VFX must not spawn before 1.5s.");

                // t = 1.55s: hiện trên cao + phát VFX FX_LootDrop_Blue không loop
                seq.Step(0.15f);
                Assert.IsFalse(seq.IsModelHidden, "Model must become visible at 1.5s.");
                Assert.IsFalse(renderer.forceRenderingOff, "Renderer must be visible at 1.5s.");
                Assert.Greater(playerGo.transform.position.y, groundPos.y + 4f, "Model must appear elevated above spawn point.");
                Assert.NotNull(spawnedVfx, "FX_LootDrop_Blue must spawn at 1.5s.");

                var systems = spawnedVfx.GetComponentsInChildren<ParticleSystem>(true);
                Assert.Greater(systems.Length, 0, "FX_LootDrop_Blue must contain ParticleSystems.");
                for (int i = 0; i < systems.Length; i++)
                {
                    Assert.IsFalse(systems[i].main.loop, $"ParticleSystem '{systems[i].name}' in FX_LootDrop_Blue must NOT loop.");
                }

                // t = 4.9s: vẫn bị khóa di chuyển
                seq.Step(3.35f);
                Assert.IsTrue(seq.IsControlLocked, "Player must still be locked before 5.0s.");

                // t = 5.05s: mở khóa di chuyển
                seq.Step(0.15f);
                Assert.IsFalse(seq.IsControlLocked, "Player must unlock movement at 5.0s.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_RespawnTimerScaling_5To24s_AndSpectatorCameraCycling()
        {
            // Kiểm tra công thức thời gian hồi sinh: 5, 7, 9, ..., 23, 24, 24
            Assert.AreEqual(5f, PlayerRespawnAndSpectatorController.ComputeRespawnDuration(1), 0.001f);
            Assert.AreEqual(7f, PlayerRespawnAndSpectatorController.ComputeRespawnDuration(2), 0.001f);
            Assert.AreEqual(9f, PlayerRespawnAndSpectatorController.ComputeRespawnDuration(3), 0.001f);
            Assert.AreEqual(23f, PlayerRespawnAndSpectatorController.ComputeRespawnDuration(10), 0.001f);
            Assert.AreEqual(24f, PlayerRespawnAndSpectatorController.ComputeRespawnDuration(11), 0.001f);
            Assert.AreEqual(24f, PlayerRespawnAndSpectatorController.ComputeRespawnDuration(15), 0.001f);

            var cleanup = new List<GameObject>();
            try
            {
                var ctrlGo = new GameObject("TestRespawnCtrl");
                cleanup.Add(ctrlGo);
                var ctrl = ctrlGo.AddComponent<PlayerRespawnAndSpectatorController>();

                var camGo = new GameObject("TestOrbitCam");
                cleanup.Add(camGo);
                camGo.AddComponent<Camera>();
                var orbit = camGo.AddComponent<ThirdPersonOrbitCamera>();
                ctrl.SetOrbitCameraForTest(orbit);

                var localGo = new GameObject("LocalHero");
                cleanup.Add(localGo);
                localGo.transform.position = new Vector3(12f, 3f, 24f);
                var local = localGo.AddComponent<PlayerEntity>();
                local.Configure("LocalHero", 1, true, 100);

                var mate1Go = new GameObject("Mate1");
                cleanup.Add(mate1Go);
                mate1Go.transform.position = new Vector3(30f, 3f, 20f);
                var mate1 = mate1Go.AddComponent<PlayerEntity>();
                mate1.Configure("Mate1", 1, false, 100);

                var mate2Go = new GameObject("Mate2");
                cleanup.Add(mate2Go);
                mate2Go.transform.position = new Vector3(45f, 3f, 15f);
                var mate2 = mate2Go.AddComponent<PlayerEntity>();
                mate2.Configure("Mate2", 1, false, 100);

                ctrl.RegisterAllActiveEntities();
                orbit.target = local.transform;

                // Local player chết lần 1 -> hồi sinh 5s, camera chuyển sang đồng đội 1
                local.ApplyDamage(999, null, "TestKill", PlayerDamageType.True);
                Assert.IsFalse(local.IsAlive);
                Assert.IsTrue(ctrl.IsSpectating);
                Assert.AreEqual(5f, ctrl.GetPendingRespawnRemaining(local), 0.05f);
                Assert.AreEqual(mate1.transform, orbit.target, "Camera must switch to first alive teammate on death.");

                // Click chuột -> chuyển camera sang đồng đội 2
                ctrl.StepForTest(0.1f, simulateMouseClick: true);
                Assert.AreEqual(mate2.transform, orbit.target, "Mouse click must cycle camera to next teammate.");

                // Cả 2 đồng đội đều chết -> camera giữ nguyên tại vị trí local player bị hạ
                mate1.ApplyDamage(999, null, "TestKill", PlayerDamageType.True);
                mate2.ApplyDamage(999, null, "TestKill", PlayerDamageType.True);
                ctrl.StepForTest(0.1f, simulateMouseClick: false);
                Assert.IsNull(ctrl.CurrentSpectatedTeammate);
                Assert.AreEqual(ctrl.SpectatorDeathAnchor, orbit.target, "Camera must hold at elimination anchor when no teammates survive.");
                Assert.Less(Vector3.Distance(ctrl.SpectatorDeathAnchor.position, new Vector3(12f, 3f, 24f)), 0.05f);

                // Hết 5s -> local player hồi sinh: trong khi đang rơi trên không, camera neo ở điểm đáp đất; khi tiếp đất trả về local player
                ctrl.StepForTest(5.0f, simulateMouseClick: false);
                Assert.IsTrue(local.IsAlive, "Local player must revive after 5s.");
                var seq = local.GetComponent<PlayerSpawnSequence>();
                Assert.NotNull(seq);
                Assert.IsTrue(seq.IsCameraAnchoredToLanding, "Camera must stay anchored at landing spot during respawn drop-in.");
                Assert.AreEqual(seq.LandingCameraAnchor, orbit.target, "Camera target must be the landing anchor while player drops in.");
                for (int i = 0; i < 30 && seq.IsSequenceActive; i++)
                    seq.Step(0.1f);
                Assert.IsFalse(seq.IsCameraAnchoredToLanding, "Camera anchor must release once player lands.");
                Assert.AreEqual(local.transform, orbit.target, "Camera must return to local player after landing.");

                // Chết lần 2 -> hồi sinh tăng lên 7s
                local.SetInvulnerable(false);
                local.ApplyDamage(999, null, "TestKill2", PlayerDamageType.True);
                Assert.AreEqual(7f, ctrl.GetPendingRespawnRemaining(local), 0.05f, "Second death respawn timer must increase by +2s to 7s.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_SpawnCameraAnchoredAtLandingPoint_AndRestoresOnLanding()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var camGo = new GameObject("LandingAnchorCam");
                cleanup.Add(camGo);
                camGo.AddComponent<Camera>();
                var orbit = camGo.AddComponent<ThirdPersonOrbitCamera>();

                var playerGo = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                cleanup.Add(playerGo);
                var ent = playerGo.AddComponent<PlayerEntity>();
                ent.Configure("SpawnCamPlayer", 1, true, 1000);
                var seq = playerGo.AddComponent<PlayerSpawnSequence>();
                seq.SetOrbitCameraOverrideForTest(orbit);

                Vector3 landingPos = new Vector3(42f, 10f, -18f);
                seq.BeginInitialMatchSpawn(landingPos, 1.5f, 5.0f, null);

                Assert.IsTrue(seq.IsCameraAnchoredToLanding, "Camera must anchor to landing spot immediately on spawn.");
                Assert.AreEqual(seq.LandingCameraAnchor, orbit.target);
                Assert.Less(Vector3.Distance(seq.LandingCameraAnchor.position, landingPos), 0.01f);

                // Tại t = 1.6s, player đang ở trên cao (+6.5m) nhưng camera vẫn neo đúng tại mặt đất landingPos
                seq.Step(1.6f);
                Assert.Greater(playerGo.transform.position.y, landingPos.y + 4f, "Player model must be elevated above landing spot.");
                Assert.AreEqual(seq.LandingCameraAnchor, orbit.target, "Camera must NOT rise into the sky with the player.");
                Assert.Less(Vector3.Distance(orbit.target.position, landingPos), 0.01f, "Camera anchor must stay at landingPos.");

                // Khi player tiếp đất xong, camera bàn giao mượt về player.transform
                for (int i = 0; i < 40 && seq.IsCameraAnchoredToLanding; i++)
                    seq.Step(0.1f);
                Assert.IsFalse(seq.IsCameraAnchoredToLanding, "Camera must un-anchor after player touches down.");
                Assert.AreEqual(playerGo.transform, orbit.target, "Camera must follow player after landing.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_WhiteTeammateName_HudScaleSetting_AndBottomLeftMinimapAllEntities()
        {
            float prevHudScale = GameSettings.HudScalePercent;
            bool prevLoading = MatchManager.IsMatchLoading;
            var cleanup = new List<GameObject>();
            try
            {
                MatchManager.SetMatchLoading(false);

                // 1. Cài đặt kích thước HUD clamp 50%..150%
                GameSettings.HudScalePercent = 200f;
                Assert.AreEqual(150f, GameSettings.HudScalePercent, 0.01f);
                Assert.AreEqual(1.5f, GameSettings.HudScale, 0.001f);
                GameSettings.HudScalePercent = 20f;
                Assert.AreEqual(50f, GameSettings.HudScalePercent, 0.01f);
                Assert.AreEqual(0.5f, GameSettings.HudScale, 0.001f);
                GameSettings.HudScalePercent = 125f;
                Assert.AreEqual(1.25f, GameSettings.HudScale, 0.001f);

                // 2. Tạo camera + local player + đồng đội + đối địch ở xa (> 150m)
                var camGo = new GameObject("MinimapTestCam");
                cleanup.Add(camGo);
                var cam = camGo.AddComponent<Camera>();
                camGo.transform.position = new Vector3(0f, 3f, -10f);
                camGo.transform.LookAt(new Vector3(0f, 1.5f, 10f));

                var localGo = new GameObject("LocalUnit");
                cleanup.Add(localGo);
                localGo.transform.position = new Vector3(0f, 0f, 0f);
                var local = localGo.AddComponent<PlayerEntity>();
                local.Configure("LocalUnit", 1, true, 1000);

                var allyGo = new GameObject("AllyUnit");
                cleanup.Add(allyGo);
                allyGo.transform.position = new Vector3(0f, 0f, 15f);
                var ally = allyGo.AddComponent<PlayerEntity>();
                ally.Configure("AllyUnit", 1, false, 1000);

                var enemyGo = new GameObject("FarEnemyUnit");
                cleanup.Add(enemyGo);
                enemyGo.transform.position = new Vector3(220f, 0f, -180f);
                var enemy = enemyGo.AddComponent<PlayerEntity>();
                enemy.Configure("FarEnemyUnit", 2, false, 1000);

                // 3. Tên đồng đội phải có màu trắng (Color.white)
                var tmHudGo = new GameObject("TestTeammateIndicatorHUD");
                cleanup.Add(tmHudGo);
                var tmHud = tmHudGo.AddComponent<TeammateIndicatorHUD>();
                tmHud.overrideCamera = cam;
                tmHud.RefreshImmediate();
                Text[] tmTexts = tmHud.IndicatorCanvas.GetComponentsInChildren<Text>(true);
                Text allyNameText = null;
                for (int i = 0; i < tmTexts.Length; i++)
                {
                    if (tmTexts[i].text == "AllyUnit")
                    {
                        allyNameText = tmTexts[i];
                        break;
                    }
                }
                Assert.NotNull(allyNameText, "TeammateIndicatorHUD must display ally name.");
                Assert.AreEqual(Color.white, allyNameText.color, "Teammate name color must be white.");

                // 4. Minimap góc dưới trái hiển thị TOÀN BỘ thực thể & theo đúng HudScale
                var mmGo = new GameObject("TestMinimapHUD");
                cleanup.Add(mmGo);
                var mm = mmGo.AddComponent<MinimapHUD>();
                mm.RefreshImmediate();
                Assert.NotNull(mm.MinimapCanvas);
                Assert.AreEqual(1.25f, mm.CurrentAppliedScale, 0.001f, "Minimap must apply GameSettings.HudScale.");
                Assert.GreaterOrEqual(mm.DisplayedEntityCount, 3, "Minimap must display ALL living entities (local + ally + far enemy).");
                Assert.IsTrue(mm.IsVisionConeVisible, "Minimap must display white vision cone for local entity.");
                Assert.AreEqual(Color.white, mm.VisionConeIcon.color, "Minimap vision cone must be white.");
            }
            finally
            {
                GameSettings.HudScalePercent = prevHudScale;
                MatchManager.SetMatchLoading(prevLoading);
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_RightKda_MinimapVisionCone_AndBottomRightSkillCooldownHud()
        {
            float prevHudScale = GameSettings.HudScalePercent;
            bool prevLoading = MatchManager.IsMatchLoading;
            var cleanup = new List<GameObject>();
            try
            {
                MatchManager.SetMatchLoading(false);
                GameSettings.HudScalePercent = 110f;

                var camGo = new GameObject("VisionConeTestCam");
                cleanup.Add(camGo);
                var cam = camGo.AddComponent<Camera>();
                camGo.transform.rotation = Quaternion.Euler(0f, 90f, 0f); // nhìn về hướng Đông (+X)

                var playerGo = new GameObject("SkillHudLocalPlayer");
                cleanup.Add(playerGo);
                var ent = playerGo.AddComponent<PlayerEntity>();
                ent.Configure("LocalSkillTester", 1, true, 1000);
                var stamina = playerGo.AddComponent<PlayerStamina>();
                stamina.ResetFull();

                var mmGo = new GameObject("TestMatchManagerLayout");
                cleanup.Add(mmGo);
                var match = mmGo.AddComponent<MatchManager>();

                // 1. KDA phải nằm bên phải (anchorMin.x == 1)
                Assert.NotNull(match.TopRightHudGroupRect);
                Assert.NotNull(match.KdaPanelRect);
                Assert.AreEqual(1f, match.TopRightHudGroupRect.anchorMin.x, 0.001f, "TopRightHudGroup must anchor to the right side.");
                Assert.AreEqual(1f, match.KdaPanelRect.anchorMin.x, 0.001f, "KDA panel must be anchored on the right side.");

                // 2. Hình nón tầm nhìn màu trắng & icon tướng hình tròn trên Minimap
                match.MinimapHUD.overrideCamera = cam;
                match.MinimapHUD.RefreshImmediate();
                Assert.IsTrue(match.MinimapHUD.IsVisionConeVisible, "Minimap vision cone must be visible.");
                Assert.AreEqual(Color.white, match.MinimapHUD.VisionConeIcon.color);
                Assert.AreEqual(new Vector2(0.5f, 0f), match.MinimapHUD.VisionConeIcon.rectTransform.pivot);
                float coneAngleDelta = Mathf.Abs(Mathf.DeltaAngle(match.MinimapHUD.VisionConeIcon.rectTransform.localEulerAngles.z, -90f));
                Assert.Less(coneAngleDelta, 1.0f, "Vision cone must orient to camera look yaw (90° East -> -90° Z).");
                Assert.IsTrue(match.MinimapHUD.HasCircularChampionIcon, "Minimap must build circular champion portrait icon.");
                Assert.NotNull(match.MinimapHUD.LocalChampionPortraitIcon);
                Assert.IsTrue(match.MinimapHUD.LocalChampionPortraitIcon.enabled, "Local minimap marker must display circular champion portrait.");

                // 3. Khung 3 chiêu (Q, E, R — đã bỏ RMB) ở góc dưới bên phải + overlay nền tối Radial360 quay ngược
                var skillHud = match.SkillCooldownHUD;
                Assert.NotNull(skillHud);
                skillHud.overrideLocalPlayer = ent;
                skillHud.RefreshImmediate();

                Assert.AreEqual(new Vector2(1f, 0f), skillHud.ContainerRect.anchorMin, "Skill bar must be anchored at bottom-right.");
                Assert.AreEqual(new Vector2(1f, 0f), skillHud.ContainerRect.anchorMax, "Skill bar must be anchored at bottom-right.");
                Assert.AreEqual(3, skillHud.SlotCount, "Skill bar must contain 3 slots (Q, E, R) without RMB.");
                Assert.AreEqual(1.1f, skillHud.CurrentAppliedScale, 0.001f);

                for (int slotIdx = 0; slotIdx < 3; slotIdx++)
                {
                    Image overlay = skillHud.GetSlotCooldownOverlay(slotIdx);
                    Assert.NotNull(overlay);
                    Assert.NotNull(overlay.sprite, "Radial360 filled Image requires a non-null Sprite.");
                    Assert.AreEqual(Image.Type.Filled, overlay.type);
                    Assert.AreEqual(Image.FillMethod.Radial360, overlay.fillMethod);
                    Assert.AreEqual((int)Image.Origin360.Top, overlay.fillOrigin);
                    Assert.IsTrue(overlay.fillClockwise, "Overlay must sweep counter-clockwise as fillAmount decreases from 1 to 0.");
                    Assert.AreEqual(0f, skillHud.GetSlotCooldownFill(slotIdx), 0.001f);
                    Assert.AreEqual(string.Empty, skillHud.GetSlotCooldownText(slotIdx));
                }
            }
            finally
            {
                GameSettings.HudScalePercent = prevHudScale;
                MatchManager.SetMatchLoading(prevLoading);
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_Banner10Points_1000Target_KdaAssistTracking_AndWinningTeamMvp()
        {
            var cleanup = new List<GameObject>();
            try
            {
                // 1. Mỗi cờ cộng 10 điểm mỗi lần tick
                var bannerGo = new GameObject("TestScoreBanner");
                cleanup.Add(bannerGo);
                var banner = bannerGo.AddComponent<BannerCapturePoint>();
                Assert.AreEqual(10, banner.pointsPerTick, "Each banner tick must grant 10 points.");

                // 2. MatchManager mục tiêu 1000 điểm + K/D/A + MVP đội chiến thắng
                var mmGo = new GameObject("TestMatchManagerMvp");
                cleanup.Add(mmGo);
                var match = mmGo.AddComponent<MatchManager>();
                Assert.AreEqual(1000, match.targetScore, "Target winning score must be 1000.");

                var blueMvpGo = new GameObject("BlueAce");
                cleanup.Add(blueMvpGo);
                var blueAce = blueMvpGo.AddComponent<PlayerEntity>();
                blueAce.Configure("BlueAce", 1, true, 1000);

                var blueSupGo = new GameObject("BlueSup");
                cleanup.Add(blueSupGo);
                var blueSup = blueSupGo.AddComponent<PlayerEntity>();
                blueSup.Configure("BlueSup", 1, false, 1000);

                var redEnemyGo = new GameObject("RedTarget");
                cleanup.Add(redEnemyGo);
                var redEnemy = redEnemyGo.AddComponent<PlayerEntity>();
                redEnemy.Configure("RedTarget", 2, false, 200);

                match.StartMatch(null, null);
                match.KdaTracker.SetTestTime(10f);

                // BlueSup đánh trước 80 sát thương (hỗ trợ), BlueAce kết liễu 150 sát thương -> BlueAce +1 Kill, BlueSup +1 Assist, RedTarget +1 Death
                redEnemy.ApplyDamage(80, blueSup, "Spell2", PlayerDamageType.Physical);
                match.KdaTracker.SetTestTime(14f);
                redEnemy.ApplyDamage(150, blueAce, "Spell1", PlayerDamageType.Physical);

                Assert.AreEqual(1, blueAce.Kills, "Last hostile attacker must get +1 Kill.");
                Assert.AreEqual(0, blueAce.Deaths);
                Assert.AreEqual(0, blueAce.Assists);
                Assert.AreEqual(1, blueSup.Assists, "Previous hostile contributor within 12s must get +1 Assist.");
                Assert.AreEqual(0, blueSup.Kills);
                Assert.AreEqual(1, redEnemy.Deaths, "Eliminated target must get +1 Death.");
                Assert.AreEqual(120, blueAce.TotalDamageDealt, "Applied damage (clamped to remaining 120 HP) must be recorded.");
                Assert.AreEqual(80, blueSup.TotalDamageDealt);

                // Cộng 500 điểm chưa được thắng (chỉ thắng khi đạt 1000 điểm)
                match.AddScore(BannerCapturePoint.Team.Blue, 500);
                Assert.IsFalse(match.isGameOver, "500 points must NOT end the match anymore.");

                // Cộng thêm 500 -> đủ 1000 điểm -> Đội Xanh thắng & hiện MVP BlueAce
                match.AddScore(BannerCapturePoint.Team.Blue, 500);
                Assert.IsTrue(match.isGameOver, "Reaching 1000 points must end the match.");
                Assert.AreEqual(BannerCapturePoint.Team.Blue, match.LastWinningTeam);
                Assert.IsTrue(match.HasLastMatchMvp, "Winning team MVP must be computed.");
                Assert.AreEqual("BlueAce", match.LastMatchMvp.PlayerName, "BlueAce must be selected as winning team MVP.");
                Assert.IsTrue(match.GameOverMvpNameText.text.Contains("BlueAce"), "MVP UI must display MVP player name.");
                Assert.IsTrue(match.GameOverMvpStatsText.text.Contains("1 / 0 / 0"), "MVP UI must display MVP K/D/A.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_OutOfCombatHealthRegen_StartsAt9s_ResetsOnCombat_HealsToFull()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var heroGo = new GameObject("RegenHero");
                cleanup.Add(heroGo);
                var hero = heroGo.AddComponent<PlayerEntity>();
                hero.Stats.hp = 1000;
                hero.Stats.armor = 0;
                hero.Configure("RegenHero", 1, true, 1000);

                var enemyGo = new GameObject("RegenEnemy");
                cleanup.Add(enemyGo);
                var enemy = enemyGo.AddComponent<PlayerEntity>();
                enemy.Stats.hp = 1000;
                enemy.Stats.armor = 0;
                enemy.Configure("RegenEnemy", 2, false, 1000);

                Assert.AreEqual(9.0f, hero.OutOfCombatRegenDelay, 0.001f);

                // Nhận 500 sát thương -> HP còn 500
                hero.ApplyDamage(500, enemy, "Basic", PlayerDamageType.True);
                Assert.AreEqual(500, hero.CurrentHealth);
                Assert.IsTrue(hero.IsInCombat);

                // 8.5 giây trôi qua -> CHƯA đủ 9s, máu chưa được hồi
                for (int i = 0; i < 85; i++)
                    hero.TickStatusEffects(0.1f);
                Assert.AreEqual(500, hero.CurrentHealth, "Health must NOT regenerate before 9s out of combat.");
                Assert.IsFalse(hero.IsOutOfCombatRegenerating);

                // Gây sát thương lên kẻ địch ở giây 8.5 -> tính là vẫn giao tranh -> reset đồng hồ 9s!
                enemy.ApplyDamage(100, hero, "Basic", PlayerDamageType.True);
                Assert.AreEqual(0f, hero.OutOfCombatElapsed, 0.001f, "Dealing damage must reset the 9s out-of-combat timer.");

                // Chờ thêm 8.9s sau đòn đánh -> vẫn chưa hồi
                for (int i = 0; i < 89; i++)
                    hero.TickStatusEffects(0.1f);
                Assert.AreEqual(500, hero.CurrentHealth, "Health must still not regenerate at 8.9s after last combat action.");

                // Qua mốc 9s -> bắt đầu hồi máu từ từ (1s sau mốc 9s hồi khoảng 8% MaxHP = 80 HP)
                for (int i = 0; i < 11; i++)
                    hero.TickStatusEffects(0.1f);
                Assert.IsTrue(hero.IsOutOfCombatRegenerating, "Must be actively regenerating after 9s out of combat.");
                Assert.Greater(hero.CurrentHealth, 550, "Health must gradually regenerate after 9s.");
                Assert.Less(hero.CurrentHealth, 1000, "Health must regenerate gradually, not instantaneously.");

                // Chờ tiếp cho đến khi hồi đầy cây 1000 / 1000
                for (int i = 0; i < 150 && hero.CurrentHealth < hero.MaxHealth; i++)
                    hero.TickStatusEffects(0.1f);
                Assert.AreEqual(1000, hero.CurrentHealth, "Health must regenerate all the way back to full.");
                Assert.IsFalse(hero.IsOutOfCombatRegenerating, "Regen flag must turn off once full.");
            }
            finally
            {
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_FirebaseAuthRoomHelpers_StunParser_AndLiveP2PUdpLoopback()
        {
            // 1. Firebase URL & Password Hashing
            Assert.AreEqual(
                "https://chessgame-2b11c-default-rtdb.asia-southeast1.firebasedatabase.app/accounts/player01.json",
                FirebaseRestClient.BuildUrl("accounts/player01"));

            string salt = FirebaseRestClient.GenerateSalt();
            string h1 = FirebaseRestClient.ComputePasswordHash(salt, "Secret123!");
            string h2 = FirebaseRestClient.ComputePasswordHash(salt, "Secret123!");
            string hWrong = FirebaseRestClient.ComputePasswordHash(salt, "WrongPass");
            Assert.IsTrue(FirebaseRestClient.ConstantTimeEquals(h1, h2));
            Assert.IsFalse(FirebaseRestClient.ConstantTimeEquals(h1, hWrong));

            Assert.IsTrue(FirebaseAuthService.ValidateCredentials("hero_01", "123456", true, "Hero 01", "123456", out _));
            Assert.IsFalse(FirebaseAuthService.ValidateCredentials("ab", "123456", false, "", "", out _));
            Assert.IsFalse(FirebaseAuthService.ValidateCredentials("hero_01", "123456", true, "Hero", "654321", out _));

            // 1.5. Tự động nhớ phiên đăng nhập cho lần mở game tiếp theo & xóa khi Đăng xuất
            bool hadPrevSaved = FirebaseAuthService.HasSavedSession;
            string prevUid = PlayerPrefs.GetString("FirebaseAuth_SavedSession_Uid", string.Empty);
            string prevUser = PlayerPrefs.GetString("FirebaseAuth_SavedSession_Username", string.Empty);
            string prevDisp = PlayerPrefs.GetString("FirebaseAuth_SavedSession_DisplayName", string.Empty);
            string prevHash = PlayerPrefs.GetString("FirebaseAuth_SavedSession_Hash", string.Empty);
            string prevLast = FirebaseAuthService.LastSavedUsername;
            try
            {
                FirebaseAuthService.SaveSessionForTest("u_persist_1", "persist_hero", "Persist Hero", h1);
                Assert.IsTrue(FirebaseAuthService.HasSavedSession, "Logged-in session must be persisted.");

                // Giả lập tắt và mở lại game (xóa phiên trong RAM)
                FirebaseAuthService.ResetInMemorySessionForTest();
                Assert.IsFalse(FirebaseAuthService.CurrentSession.isLoggedIn);

                // Mở lại game -> tự khôi phục phiên mà không cần đăng nhập lại
                Assert.IsTrue(FirebaseAuthService.TryRestoreSavedSessionImmediate(), "Must restore saved session automatically on next launch.");
                Assert.IsTrue(FirebaseAuthService.CurrentSession.isLoggedIn);
                Assert.AreEqual("u_persist_1", FirebaseAuthService.CurrentSession.uid);
                Assert.AreEqual("persist_hero", FirebaseAuthService.CurrentSession.username);
                Assert.AreEqual("Persist Hero", FirebaseAuthService.CurrentSession.displayName);

                // Đăng xuất -> xóa phiên đã lưu
                FirebaseAuthService.Logout();
                Assert.IsFalse(FirebaseAuthService.HasSavedSession, "Logout must clear persisted session.");
                Assert.IsFalse(FirebaseAuthService.TryRestoreSavedSessionImmediate(), "Must NOT auto-login after explicit logout.");
            }
            finally
            {
                if (hadPrevSaved)
                    FirebaseAuthService.SaveSessionForTest(prevUid, prevUser, prevDisp, prevHash);
                else
                    FirebaseAuthService.Logout();
                if (!string.IsNullOrEmpty(prevLast))
                    PlayerPrefs.SetString("FirebaseAuth_LastUsername", prevLast);
                PlayerPrefs.Save();
            }

            // 2. Firebase Room Snapshot Parsing
            var hostSession = new FirebaseAuthService.UserSession { isLoggedIn = true, uid = "u_host", username = "host", displayName = "HostPlayer" };
            var roomState = FirebaseRoomService.CreateInitialRoomState("654321", hostSession);
            roomState.redSlots[0].isOccupied = true;
            roomState.redSlots[0].isBot = false;
            roomState.redSlots[0].uid = "u_guest";
            roomState.redSlots[0].playerName = "GuestPlayer";
            string rawRoomJson = $"{{\"state\":{JsonUtility.ToJson(roomState)},\"peers\":{{\"u_host\":{{\"uid\":\"u_host\",\"localIp\":\"127.0.0.1\",\"localPort\":55001,\"isLoaded\":true}}}},\"readyPeers\":{{\"u_host\":true,\"u_guest\":true}}}}";
            var parsedSnap = FirebaseRoomService.ParseRoomSnapshot(rawRoomJson);
            Assert.NotNull(parsedSnap);
            Assert.AreEqual("654321", parsedSnap.state.roomId);
            Assert.AreEqual(2, parsedSnap.HumanSlotCount);
            Assert.AreEqual(2, parsedSnap.CountLoadedHumans());

            // 3. STUN RFC 5389 XOR-MAPPED-ADDRESS parser
            byte[] tx = new byte[12] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };
            byte[] fakeResp = new byte[32];
            fakeResp[0] = 0x01; fakeResp[1] = 0x01; // Binding Success Response
            fakeResp[2] = 0x00; fakeResp[3] = 0x0C; // length 12
            fakeResp[4] = 0x21; fakeResp[5] = 0x12; fakeResp[6] = 0xA4; fakeResp[7] = 0x42; // Magic Cookie
            Buffer.BlockCopy(tx, 0, fakeResp, 8, 12);
            fakeResp[20] = 0x00; fakeResp[21] = 0x20; // XOR-MAPPED-ADDRESS
            fakeResp[22] = 0x00; fakeResp[23] = 0x08; // attr len 8
            fakeResp[25] = 0x01; // IPv4
            ushort expectedPort = 51234;
            ushort xPort = (ushort)(expectedPort ^ 0x2112);
            fakeResp[26] = (byte)(xPort >> 8);
            fakeResp[27] = (byte)(xPort & 0xFF);
            // IP 203.0.113.42 XOR 0x2112A442
            fakeResp[28] = (byte)(203 ^ 0x21);
            fakeResp[29] = (byte)(0 ^ 0x12);
            fakeResp[30] = (byte)(113 ^ 0xA4);
            fakeResp[31] = (byte)(42 ^ 0x42);
            Assert.IsTrue(StunClient.TryParseBindingResponse(fakeResp, tx, out string parsedIp, out int parsedPort));
            Assert.AreEqual("203.0.113.42", parsedIp);
            Assert.AreEqual(51234, parsedPort);

            // 4. Kết nối UDP P2P trực tiếp giữa 2 Peer trên 127.0.0.1 (Hole Punch + Reliable Packet)
            using (var peerA = new P2PTransport())
            using (var peerB = new P2PTransport())
            {
                Assert.IsTrue(peerA.StartImmediateLoopback("peer_A"));
                Assert.IsTrue(peerB.StartImmediateLoopback("peer_B"));

                peerA.RegisterOrUpdatePeer("peer_B", 1, "127.0.0.1", peerB.LocalPort, "127.0.0.1", peerB.LocalPort);
                peerB.RegisterOrUpdatePeer("peer_A", 0, "127.0.0.1", peerA.LocalPort, "127.0.0.1", peerA.LocalPort);

                bool bReceivedReliable = false;
                byte receivedAttackIdx = 0;
                peerB.PacketReceived += (_, pktType, buf, off, len) =>
                {
                    if (pktType == P2PPacketType.CombatEvent && len >= 3)
                    {
                        bReceivedReliable = true;
                        receivedAttackIdx = buf[off + 2];
                    }
                };

                // Bắt tay UDP P2P
                for (int step = 0; step < 30 && (peerA.ConnectedPeerCount == 0 || peerB.ConnectedPeerCount == 0); step++)
                {
                    peerA.Poll();
                    peerB.Poll();
                    Thread.Sleep(20);
                }

                Assert.AreEqual(1, peerA.ConnectedPeerCount, "Peer A must connect directly to Peer B via UDP.");
                Assert.AreEqual(1, peerB.ConnectedPeerCount, "Peer B must connect directly to Peer A via UDP.");

                // Gửi gói CombatEvent Reliable từ A -> B
                peerA.Broadcast(P2PPacketType.CombatEvent, new byte[] { 0, 1, 3 }, reliable: true);
                for (int step = 0; step < 30 && !bReceivedReliable; step++)
                {
                    peerA.Poll();
                    peerB.Poll();
                    Thread.Sleep(15);
                }

                Assert.IsTrue(bReceivedReliable, "Peer B must receive reliable CombatEvent packet from Peer A.");
                Assert.AreEqual(3, receivedAttackIdx);
            }
        }

        [Test]
        public static void Test_RemoteHsinMovesSmoothly_WithoutLateUpdateSnapBack_AndPerSlotEntitySeq()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var hsinAwake = typeof(HsinMovement).GetMethod("Awake", flags);
                var hsinUpdate = typeof(HsinMovement).GetMethod("Update", flags);
                var hsinLateUpdate = typeof(HsinMovement).GetMethod("LateUpdate", flags);
                var proxyLateUpdate = typeof(P2PRemotePlayerProxy).GetMethod("LateUpdate", flags);
                Assert.NotNull(hsinAwake);
                Assert.NotNull(hsinUpdate);
                Assert.NotNull(hsinLateUpdate);
                Assert.NotNull(proxyLateUpdate);

                // 1. Remote Hsin: HsinMovement.Update + P2PRemotePlayerProxy + HsinMovement.LateUpdate MUST NOT freeze position
                var remoteGo = new GameObject("RemoteHsinMoveTest");
                cleanup.Add(remoteGo);
                remoteGo.transform.position = new Vector3(0f, 10f, 0f);
                var remoteCc = remoteGo.AddComponent<CharacterController>();
                remoteCc.enabled = true;
                var remoteEnt = remoteGo.AddComponent<PlayerEntity>();
                remoteEnt.Configure("RemotePlayer", 2, localPlayer: false, startingHealth: 1000);
                remoteEnt.IsRemoteNetworkPlayer = true;
                var remoteHsin = remoteGo.AddComponent<HsinMovement>();
                hsinAwake.Invoke(remoteHsin, null);
                var proxy = remoteGo.AddComponent<P2PRemotePlayerProxy>();

                // Snapshot #1 (xa > 12m -> teleport tức thì)
                hsinUpdate.Invoke(remoteHsin, null);
                Vector3 initialRemotePos = new Vector3(50f, 10f, 30f);
                proxy.ApplySnapshot(initialRemotePos, 90f, Vector3.zero, gait: 0, grounded: true, swimming: false, dashing: false, foxForm: false, isDead: false, spawnHidden: false);
                proxy.StepInterpolation(0.05f);
                hsinLateUpdate.Invoke(remoteHsin, null);
                proxyLateUpdate.Invoke(proxy, null);
                Assert.Less(Vector3.Distance(remoteGo.transform.position, initialRemotePos), 0.1f,
                    "Remote Hsin initial teleport must NOT be snapped back by HsinMovement.LateUpdate.");

                // Snapshot #2..#20: người chơi từ xa chạy về hướng +X (6 m/s)
                Vector3 movedPos = initialRemotePos;
                for (int frame = 0; frame < 20; frame++)
                {
                    movedPos += new Vector3(0.3f, 0f, 0f);
                    hsinUpdate.Invoke(remoteHsin, null);
                    proxy.ApplySnapshot(movedPos, 90f, new Vector3(6f, 0f, 0f), gait: 2, grounded: true, swimming: false, dashing: false, foxForm: false, isDead: false, spawnHidden: false);
                    proxy.StepInterpolation(0.05f);
                    hsinLateUpdate.Invoke(remoteHsin, null);
                    proxyLateUpdate.Invoke(proxy, null);
                }

                Assert.Greater(remoteGo.transform.position.x, initialRemotePos.x + 4.5f,
                    "Remote Hsin position must advance smoothly along networked snapshots instead of running in place.");
                Assert.Less(Mathf.Abs(Mathf.DeltaAngle(remoteGo.transform.eulerAngles.y, 90f)), 5f,
                    "Remote Hsin yaw rotation must follow networked facing direction.");

                // Giả lập clip Blender root-curve kéo lệch vị trí giữa Update và LateUpdate -> P2PRemotePlayerProxy.LateUpdate phải giữ lại
                Vector3 beforeAnimatorDrift = remoteGo.transform.position;
                remoteCc.enabled = false;
                remoteGo.transform.position = Vector3.zero;
                remoteCc.enabled = true;
                hsinLateUpdate.Invoke(remoteHsin, null);
                proxyLateUpdate.Invoke(proxy, null);
                Assert.Less(Vector3.Distance(remoteGo.transform.position, beforeAnimatorDrift), 0.001f,
                    "P2PRemotePlayerProxy.LateUpdate must protect remote player from Animator root-position curve drift.");

                // 2. Local Hsin: PlayerSpawnSequence teleport KHÔNG được bị HsinMovement.LateUpdate kéo ngược về vị trí cũ
                var localGo = new GameObject("LocalHsinSpawnTeleportTest");
                cleanup.Add(localGo);
                localGo.transform.position = new Vector3(-80f, 20f, -300f);
                var localCc = localGo.AddComponent<CharacterController>();
                localCc.enabled = true;
                var localEnt = localGo.AddComponent<PlayerEntity>();
                localEnt.Configure("LocalPlayer", 1, localPlayer: true, startingHealth: 1000);
                var localHsin = localGo.AddComponent<HsinMovement>();
                hsinAwake.Invoke(localHsin, null);
                var localSeq = localGo.AddComponent<PlayerSpawnSequence>();

                hsinUpdate.Invoke(localHsin, null);
                Vector3 hostSpawn = new Vector3(90f, 30f, 120f);
                localSeq.BeginInitialMatchSpawn(hostSpawn, 1.5f, 5.0f, null);
                hsinLateUpdate.Invoke(localHsin, null);
                Assert.Less(Vector3.Distance(localGo.transform.position, hostSpawn), 0.05f,
                    "PlayerSpawnSequence teleport must sync HsinMovement.expectedPos so LateUpdate never snaps local player back.");

                // 3. P2PTransport: EntityState theo dõi sequence riêng từng slot (gói Bot đến sau không làm rớt gói Player)
                using (var hostT = new P2PTransport())
                using (var clientT = new P2PTransport())
                {
                    Assert.IsTrue(hostT.StartImmediateLoopback("host_seq"));
                    Assert.IsTrue(clientT.StartImmediateLoopback("client_seq"));
                    hostT.RegisterOrUpdatePeer("client_seq", 5, "127.0.0.1", clientT.LocalPort, "127.0.0.1", clientT.LocalPort);
                    clientT.RegisterOrUpdatePeer("host_seq", 0, "127.0.0.1", hostT.LocalPort, "127.0.0.1", hostT.LocalPort);

                    var receivedSlots = new HashSet<byte>();
                    clientT.PacketReceived += (_, pktType, buf, off, len) =>
                    {
                        if (pktType == P2PPacketType.EntityState && len >= 1)
                            receivedSlots.Add(buf[off]);
                    };

                    for (int step = 0; step < 30 && (hostT.ConnectedPeerCount == 0 || clientT.ConnectedPeerCount == 0); step++)
                    {
                        hostT.Poll();
                        clientT.Poll();
                        Thread.Sleep(15);
                    }
                    Assert.AreEqual(1, hostT.ConnectedPeerCount);
                    Assert.AreEqual(1, clientT.ConnectedPeerCount);

                    hostT.Broadcast(P2PPacketType.EntityState, new byte[] { 0, 1, 2, 3 }, reliable: false);
                    hostT.Broadcast(P2PPacketType.EntityState, new byte[] { 1, 4, 5, 6 }, reliable: false);
                    for (int step = 0; step < 30 && receivedSlots.Count < 2; step++)
                    {
                        hostT.Poll();
                        clientT.Poll();
                        Thread.Sleep(15);
                    }
                    Assert.IsTrue(receivedSlots.Contains(0), "Client must receive Host player EntityState (slot 0).");
                    Assert.IsTrue(receivedSlots.Contains(1), "Client must receive Bot EntityState (slot 1).");
                }
            }
            finally
            {
                Cleanup(cleanup);
            }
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
