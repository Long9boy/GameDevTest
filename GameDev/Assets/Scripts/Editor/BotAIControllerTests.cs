using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.AI;
using Game.Champions.Hsin;
using Game.Entity.Player;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.EditorTests
{
    /// <summary>
    /// Kiểm thử tự động (EditMode) cho BotAIController:
    /// 1. Không có địch trong 50m -> chạy tới cờ gần nhất chưa bị chiếm (Neutral) hoặc cờ của đội đối địch (bỏ qua cờ đội mình).
    /// 2. Tới vòng chiếm cờ -> dừng chiếm, chiếm xong tự chuyển sang cờ tiếp theo.
    /// 3. Có địch trong 50m -> bỏ cờ chuyển sang đuổi & tấn công địch (bỏ qua đồng đội và địch > 50m).
    /// 4. Tấn công sử dụng toàn bộ tài nguyên của Hsin: Chiêu R (Spell3), Chiêu E (Spell2), Đánh thường (gây sát thương thật), Chiêu Q (Hóa Cáo).
    /// 5. Không lãng phí chiêu vào mục tiêu đang bất tử và ưu tiên mục tiêu có thể gây sát thương.
    /// 6. Dừng sạch khi loading / bị choáng / đã chết.
    /// 7. Né vật cản phía trước khi di chuyển (không cần NavMesh).
    /// </summary>
    [InitializeOnLoad]
    [TestFixture]
    public static class BotAIControllerTests
    {
        private const string HsinPrefabPath = "Assets/Champions/Hsin/Hsin.prefab";
        private const string FlagPath       = "Temp/run_bot_ai_verify.flag";
        private const string LogPath        = "Logs/BotAIVerification.log";

        static BotAIControllerTests()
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

        [MenuItem("Tools/AI/Run Bot AI Verification")]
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

            sb.AppendLine("=== Bot AI Controller Verification ===");
            sb.AppendLine($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

            RunCase(nameof(Test_NoEnemyWithin50m_MovesToNearestNeutralOrEnemyBanner_IgnoresOwnBanner), Test_NoEnemyWithin50m_MovesToNearestNeutralOrEnemyBanner_IgnoresOwnBanner);
            RunCase(nameof(Test_ArrivesInsideBannerCaptureRadius_StopsToCapture_ThenMovesToNextBanner), Test_ArrivesInsideBannerCaptureRadius_StopsToCapture_ThenMovesToNextBanner);
            RunCase(nameof(Test_EnemyWithin50m_OverridesBannerObjective_AndIgnoresTeammates), Test_EnemyWithin50m_OverridesBannerObjective_AndIgnoresTeammates);
            RunCase(nameof(Test_Combat_UsesAllHsinResources_Spell3_Spell2_BasicAttack_AndSpell1FoxForm), Test_Combat_UsesAllHsinResources_Spell3_Spell2_BasicAttack_AndSpell1FoxForm);
            RunCase(nameof(Test_InvulnerableEnemy_DoesNotWasteCooldowns_PrefersVulnerableEnemy), Test_InvulnerableEnemy_DoesNotWasteCooldowns_PrefersVulnerableEnemy);
            RunCase(nameof(Test_DeadStunnedOrLoading_StopsBotAI), Test_DeadStunnedOrLoading_StopsBotAI);
            RunCase(nameof(Test_ObstacleAvoidance_SteersAroundBlockingWall), Test_ObstacleAvoidance_SteersAroundBlockingWall);
            RunCase(nameof(Test_CustomChampion_ImplementsIBotCombatController_WorksWithoutEditingBotAI), Test_CustomChampion_ImplementsIBotCombatController_WorksWithoutEditingBotAI);
            RunCase(nameof(Test_DamageNumberDisplay_OnlyShowsWhenSourceIsLocalPlayer), Test_DamageNumberDisplay_OnlyShowsWhenSourceIsLocalPlayer);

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
        public static void Test_NoEnemyWithin50m_MovesToNearestNeutralOrEnemyBanner_IgnoresOwnBanner()
        {
            var created = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            MatchManager.SetMatchLoading(false);
            try
            {
                GameObject botGo = CreateSimpleBot("Bot_Blue", Vector3.zero, teamId: 1, created);
                BotAIController ai = botGo.GetComponent<BotAIController>();
                ai.EnableObstacleAvoidance = false;

                BannerCapturePoint ownBanner = CreateTestBanner("Banner_OwnBlue_10m", new Vector3(10f, 0f, 0f), BannerCapturePoint.Team.Blue, created);
                BannerCapturePoint neutralBanner = CreateTestBanner("Banner_Neutral_25m", new Vector3(25f, 0f, 0f), BannerCapturePoint.Team.Neutral, created);
                BannerCapturePoint enemyBanner = CreateTestBanner("Banner_EnemyRed_35m", new Vector3(35f, 0f, 0f), BannerCapturePoint.Team.Red, created);

                // Địch ở 60m (> 50m) -> không kích hoạt chiến đấu
                CreateSimpleEntity("Enemy_Red_60m", new Vector3(60f, 0f, 0f), teamId: 2, isLocal: false, created);

                ai.TickAI(0.02f);

                Assert.IsNull(ai.CurrentEnemyTarget, "Địch ở 60m (> 50m) không được làm mục tiêu chiến đấu.");
                Assert.AreSame(neutralBanner, ai.CurrentBannerTarget, "Phải chọn cờ gần nhất chưa bị chiếm (25m), bỏ qua cờ đội mình (10m).");
                Assert.AreEqual(BotAIState.MoveToBanner, ai.CurrentState);
                Assert.Greater(ai.LastCommand.WorldMoveDirection.x, 0.85f, "Bot phải di chuyển về hướng cờ Neutral (+X).");
                Assert.IsTrue(ai.LastCommand.Sprint, "Bot nên Sprint khi chạy tới cờ xa.");

                // Khi cờ Neutral đã bị đội Xanh chiếm -> bot lập tức chuyển sang cờ của đội Đỏ gần nhất
                neutralBanner.SetOwnershipImmediate(BannerCapturePoint.Team.Blue);
                ai.TickAI(0.02f);

                Assert.AreSame(enemyBanner, ai.CurrentBannerTarget, "Sau khi cờ Neutral thuộc đội mình, bot phải chuyển sang cờ của đội đối địch.");
                Assert.AreNotSame(ownBanner, ai.CurrentBannerTarget);
                Assert.AreEqual(BotAIState.MoveToBanner, ai.CurrentState);
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                Cleanup(created);
            }
        }

        [Test]
        public static void Test_ArrivesInsideBannerCaptureRadius_StopsToCapture_ThenMovesToNextBanner()
        {
            var created = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            MatchManager.SetMatchLoading(false);
            try
            {
                GameObject botGo = CreateSimpleBot("Bot_Red", new Vector3(24f, 0f, 0f), teamId: 2, created);
                BotAIController ai = botGo.GetComponent<BotAIController>();
                ai.EnableObstacleAvoidance = false;

                BannerCapturePoint nearBanner = CreateTestBanner("Banner_1", new Vector3(25f, 0f, 0f), BannerCapturePoint.Team.Neutral, created);
                BannerCapturePoint farBanner = CreateTestBanner("Banner_2", new Vector3(90f, 0f, 0f), BannerCapturePoint.Team.Blue, created);

                ai.TickAI(0.02f);

                Assert.AreSame(nearBanner, ai.CurrentBannerTarget);
                Assert.AreEqual(BotAIState.CaptureBanner, ai.CurrentState, "Đã ở trong vùng chiếm cờ phải dừng lại để chiếm.");
                Assert.AreEqual(Vector3.zero, ai.LastCommand.WorldMoveDirection, "Trong vùng chiếm cờ bot phải đứng yên chiếm.");

                // Mô phỏng chiếm cờ hoàn tất cho đội Đỏ
                nearBanner.StepCapture(blueCount: 0, redCount: 1, deltaTime: nearBanner.captureTime + 0.5f);
                Assert.AreEqual(BannerCapturePoint.Team.Red, nearBanner.ownerTeam);

                ai.TickAI(0.02f);

                Assert.AreSame(farBanner, ai.CurrentBannerTarget, "Chiếm xong cờ 1 phải tự chạy sang cờ đội đối địch tiếp theo.");
                Assert.AreEqual(BotAIState.MoveToBanner, ai.CurrentState);
                Assert.Greater(ai.LastCommand.WorldMoveDirection.x, 0.85f);
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                Cleanup(created);
            }
        }

        [Test]
        public static void Test_EnemyWithin50m_OverridesBannerObjective_AndIgnoresTeammates()
        {
            var created = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            MatchManager.SetMatchLoading(false);
            try
            {
                GameObject botGo = CreateSimpleBot("Bot_Blue", Vector3.zero, teamId: 1, created);
                BotAIController ai = botGo.GetComponent<BotAIController>();
                ai.EnableObstacleAvoidance = false;

                BannerCapturePoint neutralBanner = CreateTestBanner("Banner_Neutral_15m", new Vector3(15f, 0f, 0f), BannerCapturePoint.Team.Neutral, created);
                CreateSimpleEntity("Teammate_Blue_5m", new Vector3(5f, 0f, 0f), teamId: 1, isLocal: true, created);
                GameObject enemyGo = CreateSimpleEntity("Enemy_Red", new Vector3(0f, 0f, 51f), teamId: 2, isLocal: false, created);
                PlayerEntity enemyEntity = enemyGo.GetComponent<PlayerEntity>();

                // Địch ở 51m (> 50m) và có đồng đội ở 5m -> vẫn bỏ qua đồng đội và đi chiếm cờ
                ai.TickAI(0.02f);
                Assert.IsNull(ai.CurrentEnemyTarget, "Không được chọn đồng đội hoặc địch > 50m.");
                Assert.AreSame(neutralBanner, ai.CurrentBannerTarget);
                Assert.AreEqual(BotAIState.MoveToBanner, ai.CurrentState);

                // Địch tiến vào 48m (<= 50m) -> lập tức bỏ cờ quay sang truy đuổi địch
                enemyGo.transform.position = new Vector3(0f, 0f, 48f);
                ai.ForceRefreshTargets();
                ai.TickAI(0.02f);

                Assert.AreSame(enemyEntity, ai.CurrentEnemyTarget, "Phải phát hiện ngay địch trong bán kính 50m.");
                Assert.IsNull(ai.CurrentBannerTarget, "Khi đang có địch trong 50m thì ưu tiên đánh địch thay vì cờ.");
                Assert.AreEqual(BotAIState.ChaseEnemy, ai.CurrentState);
                Assert.Greater(ai.LastCommand.WorldMoveDirection.z, 0.9f, "Phải chạy về phía địch (+Z).");
                Assert.IsTrue(ai.LastCommand.Sprint);
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                Cleanup(created);
            }
        }

        [Test]
        public static void Test_Combat_UsesAllHsinResources_Spell3_Spell2_BasicAttack_AndSpell1FoxForm()
        {
            var created = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            MatchManager.SetMatchLoading(false);
            try
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
                Assert.NotNull(prefab, "Không tìm thấy Assets/Champions/Hsin/Hsin.prefab.");

                GameObject botGo = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
                botGo.name = "Bot_Hsin_Blue";
                created.Add(botGo);

                HsinMovement hsinMovement = botGo.GetComponent<HsinMovement>();
                HsinCombat hsinCombat = botGo.GetComponent<HsinCombat>();
                PlayerEntity botEntity = botGo.GetComponent<PlayerEntity>();
                Assert.NotNull(hsinMovement);
                Assert.NotNull(hsinCombat);
                Assert.NotNull(botEntity);

                hsinMovement.ConfigureAsPlayer("Bot_Hsin", 1, localPlayer: false, startingHealth: botEntity.MaxHealth);
                hsinMovement.useManualWaterLevel = true;
                hsinMovement.manualWaterLevel = -100f;

                BotAIController ai = botGo.AddComponent<BotAIController>();
                ai.EnableObstacleAvoidance = false;

                GameObject enemyGo = UnityEngine.Object.Instantiate(prefab, new Vector3(0f, 0f, 11f), Quaternion.Euler(0f, 180f, 0f));
                enemyGo.name = "Enemy_Hsin_Red";
                created.Add(enemyGo);
                HsinMovement enemyMove = enemyGo.GetComponent<HsinMovement>();
                PlayerEntity enemyEntity = enemyGo.GetComponent<PlayerEntity>();
                enemyMove.ConfigureAsPlayer("Enemy_Hsin", 2, localPlayer: false, startingHealth: enemyEntity.MaxHealth);
                enemyMove.useManualWaterLevel = true;
                enemyMove.manualWaterLevel = -100f;

                // 1. Địch ở 11m (trong tầm R = 12m, ngoài tầm E = 10m) -> bot phải tung Chiêu R (Spell3)
                ai.TickAI(0.02f);
                Assert.AreSame(enemyEntity, ai.CurrentEnemyTarget);
                Assert.AreEqual(BotAIState.AttackEnemy, ai.CurrentState);
                Assert.Greater(hsinCombat.Spell3CooldownRemaining, 0f, "Bot phải kích hoạt chiêu R (Spell3) khi địch trong 12m.");
                Assert.IsTrue(hsinCombat.IsCastingSpell3, "HsinCombat phải đang vận chiêu R.");

                // Dừng coroutine Spell3 để mô phỏng vận chiêu xong (R vẫn đang hồi chiêu)
                hsinCombat.CancelAllSkillsOnDeath();
                Assert.Greater(hsinCombat.Spell3CooldownRemaining, 0f, "Chiêu R vẫn giữ cooldown sau khi hủy coroutine.");

                // 2. Địch ở 8m (trong tầm E = 10m) -> bot phải tung Chiêu E (Spell2)
                enemyGo.transform.position = new Vector3(0f, 0f, 8f);
                ai.TickAI(0.02f);
                Assert.Greater(hsinCombat.Spell2CooldownRemaining, 0f, "Bot phải kích hoạt chiêu E (Spell2) khi địch trong 10m.");
                Assert.IsTrue(hsinCombat.IsCastingSpell2, "HsinCombat phải đang thi triển chiêu E.");

                // Mô phỏng kết thúc chiêu E (E và R đều đang hồi chiêu)
                hsinCombat.CancelAllSkillsOnDeath();
                hsinMovement.StopBackstepDash();

                // 3. Địch ở 1.8m (trong tầm đánh thường = 2.5m) -> bot phải xoay mặt & đánh thường gây sát thương thật
                enemyGo.transform.position = new Vector3(0f, 0f, 1.8f);
                int hpBeforeBasic = enemyEntity.CurrentHealth;
                int attacksBefore = hsinMovement.ExecutedAttackCount;

                ai.TickAI(0.02f);
                Assert.AreEqual(BotAIState.AttackEnemy, ai.CurrentState);
                Assert.IsTrue(ai.LastCommand.HasFacingOverride, "Bot phải xoay mặt về phía mục tiêu khi cận chiến.");

                // Bước vài frame HsinMovement để đòn đánh thường phát ra & chạm hitbox (kể cả Attack3/4 có delay vài frame)
                for (int step = 0; step < 30; step++)
                {
                    hsinMovement.StepBotControlFrameForTest(1f / 30f, forceGrounded: true);
                    if (enemyEntity.CurrentHealth < hpBeforeBasic)
                        break;
                }

                Assert.Greater(hsinMovement.ExecutedAttackCount, attacksBefore, "Bot phải thực thi đòn đánh thường trên HsinMovement.");
                Assert.Less(enemyEntity.CurrentHealth, hpBeforeBasic, "Đòn đánh thường của bot phải gây sát thương lên mục tiêu đối địch.");

                // 4. Bot bị mất máu xuống 40% khi E & R đang hồi chiêu -> bot phải kích hoạt chiêu Q (Hóa Cáo bất tử)
                hsinMovement.ForceEndAttackLockForTest();
                botEntity.SetHealth(Mathf.RoundToInt(botEntity.MaxHealth * 0.40f));
                ai.TickAI(0.02f);
                Assert.AreEqual(BotAIState.AttackEnemy, ai.CurrentState);

                hsinMovement.StepBotControlFrameForTest(0.02f, forceGrounded: true);
                Assert.IsTrue(hsinMovement.isFoxForm, "HsinMovement phải chuyển sang trạng thái Hóa Cáo (isFoxForm = true).");
                Assert.IsTrue(botEntity.IsInvulnerable, "Bot phải nhận trạng thái bất tử từ chiêu Q.");
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                Cleanup(created);
            }
        }

        [Test]
        public static void Test_InvulnerableEnemy_DoesNotWasteCooldowns_PrefersVulnerableEnemy()
        {
            var created = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            MatchManager.SetMatchLoading(false);
            try
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
                Assert.NotNull(prefab);

                GameObject botGo = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
                created.Add(botGo);
                HsinMovement hsinMovement = botGo.GetComponent<HsinMovement>();
                HsinCombat hsinCombat = botGo.GetComponent<HsinCombat>();
                PlayerEntity botEntity = botGo.GetComponent<PlayerEntity>();
                hsinMovement.ConfigureAsPlayer("Bot_Blue", 1, localPlayer: false, startingHealth: botEntity.MaxHealth);
                hsinMovement.useManualWaterLevel = true;
                hsinMovement.manualWaterLevel = -100f;

                BotAIController ai = botGo.AddComponent<BotAIController>();
                ai.EnableObstacleAvoidance = false;

                // Địch 1 ở 6m đang bất tử (Hóa Cáo) -> bot bám theo nhưng KHÔNG xả chiêu E/R/đánh thường
                GameObject invulnEnemyGo = CreateSimpleEntity("Enemy_Invuln_6m", new Vector3(0f, 0f, 6f), teamId: 2, isLocal: false, created);
                PlayerEntity invulnEnemy = invulnEnemyGo.GetComponent<PlayerEntity>();
                invulnEnemy.SetInvulnerable(true);

                ai.TickAI(0.02f);
                hsinMovement.StepBotControlFrameForTest(0.02f, forceGrounded: true);
                Assert.AreSame(invulnEnemy, ai.CurrentEnemyTarget);
                Assert.AreEqual(0f, hsinCombat.Spell3CooldownRemaining, "Không được xả chiêu R vào mục tiêu đang bất tử.");
                Assert.AreEqual(0f, hsinCombat.Spell2CooldownRemaining, "Không được xả chiêu E vào mục tiêu đang bất tử.");
                Assert.AreEqual(0, hsinMovement.ExecutedAttackCount, "Không được đánh thường mục tiêu đang bất tử.");

                // Địch 2 xuất hiện ở 9m và KHÔNG bất tử -> bot đổi ngay sang địch 2 và tung chiêu R
                GameObject vulnEnemyGo = CreateSimpleEntity("Enemy_Vuln_9m", new Vector3(0f, 0f, 9f), teamId: 2, isLocal: false, created);
                PlayerEntity vulnEnemy = vulnEnemyGo.GetComponent<PlayerEntity>();

                ai.ForceRefreshTargets();
                ai.TickAI(0.02f);

                Assert.AreSame(vulnEnemy, ai.CurrentEnemyTarget, "Phải ưu tiên mục tiêu đối địch có thể gây sát thương.");
                Assert.Greater(hsinCombat.Spell3CooldownRemaining, 0f, "Phải tung chiêu R ngay vào mục tiêu không bất tử.");
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                Cleanup(created);
            }
        }

        [Test]
        public static void Test_DeadStunnedOrLoading_StopsBotAI()
        {
            var created = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            try
            {
                GameObject botGo = CreateSimpleBot("Bot_Blue", Vector3.zero, teamId: 1, created);
                PlayerEntity botEntity = botGo.GetComponent<PlayerEntity>();
                BotAIController ai = botGo.GetComponent<BotAIController>();
                ai.EnableObstacleAvoidance = false;

                CreateTestBanner("Banner_Neutral", new Vector3(25f, 0f, 0f), BannerCapturePoint.Team.Neutral, created);

                // 1. Đang loading -> đứng yên
                MatchManager.SetMatchLoading(true);
                ai.TickAI(0.02f);
                Assert.AreEqual(BotAIState.Idle, ai.CurrentState);
                Assert.AreEqual(Vector3.zero, ai.LastCommand.WorldMoveDirection);

                // 2. Bị choáng -> đứng yên
                MatchManager.SetMatchLoading(false);
                botEntity.ApplyStun(2.0f);
                ai.TickAI(0.02f);
                Assert.AreEqual(Vector3.zero, ai.LastCommand.WorldMoveDirection);
                botEntity.ClearStun();

                // 3. Chạy bình thường
                ai.TickAI(0.02f);
                Assert.AreEqual(BotAIState.MoveToBanner, ai.CurrentState);
                Assert.Greater(ai.LastCommand.WorldMoveDirection.sqrMagnitude, 0.5f);

                // 4. Bị hạ gục -> xóa mục tiêu & dừng mọi hành động
                botEntity.SetHealth(0);
                ai.TickAI(0.02f);
                Assert.AreEqual(BotAIState.Idle, ai.CurrentState);
                Assert.IsNull(ai.CurrentBannerTarget);
                Assert.AreEqual(Vector3.zero, ai.LastCommand.WorldMoveDirection);
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                Cleanup(created);
            }
        }

        [Test]
        public static void Test_ObstacleAvoidance_SteersAroundBlockingWall()
        {
            var created = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            MatchManager.SetMatchLoading(false);
            try
            {
                GameObject botGo = CreateSimpleBot("Bot_Blue", Vector3.zero, teamId: 1, created);
                BotAIController ai = botGo.GetComponent<BotAIController>();
                ai.EnableObstacleAvoidance = true;

                CreateTestBanner("Banner_Target", new Vector3(30f, 0f, 0f), BannerCapturePoint.Team.Neutral, created);

                // Dựng tường đá chặn trực diện hướng +X cách bot 1.5m
                GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.name = "TestBlockingRock";
                wall.transform.position = new Vector3(1.5f, 1.0f, 0f);
                wall.transform.localScale = new Vector3(0.8f, 3.0f, 2.0f);
                created.Add(wall);
                Physics.SyncTransforms();

                ai.TickAI(0.02f);

                Assert.AreEqual(BotAIState.MoveToBanner, ai.CurrentState);
                Vector3 dir = ai.LastCommand.WorldMoveDirection;
                Assert.Greater(dir.sqrMagnitude, 0.5f, "Bot vẫn phải tiếp tục di chuyển né tường.");
                Assert.Greater(Mathf.Abs(dir.z), 0.25f, $"Hướng di chuyển phải rẽ ngang né vật cản phía trước, nhận được: {dir}");
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                Cleanup(created);
            }
        }

        private sealed class MockFutureChampionCombat : MonoBehaviour, IBotCombatController
        {
            public int CastCount { get; private set; }
            public PlayerEntity LastTarget { get; private set; }

            public bool UpdateBotCombat(PlayerEntity target, float deltaTime, float combatTimeOnTarget, out BotCombatDirective directive)
            {
                directive = default;
                LastTarget = target;
                CastCount++;
                directive.PauseStuckDetection = true;
                return true;
            }

            public void OnBotTargetChanged(PlayerEntity newTarget) { }
            public void OnBotCombatReset() { }
        }

        [Test]
        public static void Test_CustomChampion_ImplementsIBotCombatController_WorksWithoutEditingBotAI()
        {
            var created = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            MatchManager.SetMatchLoading(false);
            try
            {
                GameObject botGo = CreateSimpleBot("FutureHero_Bot", Vector3.zero, teamId: 1, created);
                var customCombat = botGo.AddComponent<MockFutureChampionCombat>();
                BotAIController ai = botGo.GetComponent<BotAIController>();
                ai.EnableObstacleAvoidance = false;
                ai.RefreshChampionAdapters();

                GameObject enemyGo = CreateSimpleEntity("Enemy_Red_10m", new Vector3(0f, 0f, 10f), teamId: 2, isLocal: false, created);
                PlayerEntity enemyEntity = enemyGo.GetComponent<PlayerEntity>();

                ai.TickAI(0.02f);

                Assert.AreSame(enemyEntity, ai.CurrentEnemyTarget);
                Assert.AreSame(enemyEntity, customCombat.LastTarget);
                Assert.AreEqual(1, customCombat.CastCount, "BotAIController phải tự động gọi IBotCombatController của tướng mới mà không cần sửa BotAIController.");
                Assert.AreEqual(BotAIState.AttackEnemy, ai.CurrentState);
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                Cleanup(created);
            }
        }

        [Test]
        public static void Test_DamageNumberDisplay_OnlyShowsWhenSourceIsLocalPlayer()
        {
            var created = new List<GameObject>();
            try
            {
                PlayerEntity localPlayer = CreateSimpleEntity("LocalPlayer", Vector3.zero, teamId: 1, isLocal: true, created).GetComponent<PlayerEntity>();
                PlayerEntity allyBot = CreateSimpleEntity("AllyBot", new Vector3(3f, 0f, 0f), teamId: 1, isLocal: false, created).GetComponent<PlayerEntity>();
                PlayerEntity enemyBot = CreateSimpleEntity("EnemyBot", new Vector3(6f, 0f, 0f), teamId: 2, isLocal: false, created).GetComponent<PlayerEntity>();

                var fromLocal = new PlayerDamage(localPlayer, 120, "BasicAttack");
                var fromAllyBot = new PlayerDamage(allyBot, 120, "BasicAttack");
                var fromEnemyBot = new PlayerDamage(enemyBot, 120, "Spell2");
                var fromEnvironment = new PlayerDamage(null, 120, "Hazard");

                Assert.IsTrue(
                    DamageNumberDisplay.ShouldDisplayDamageNumber(enemyBot, fromLocal, 120),
                    "Phải hiện số sát thương khi chính người chơi local gây sát thương.");
                Assert.IsFalse(
                    DamageNumberDisplay.ShouldDisplayDamageNumber(enemyBot, fromAllyBot, 120),
                    "Không được hiện số sát thương khi bot đồng đội gây sát thương.");
                Assert.IsFalse(
                    DamageNumberDisplay.ShouldDisplayDamageNumber(localPlayer, fromEnemyBot, 120),
                    "Không được hiện số sát thương nổi khi bot địch gây sát thương lên người chơi.");
                Assert.IsFalse(
                    DamageNumberDisplay.ShouldDisplayDamageNumber(allyBot, fromEnemyBot, 120),
                    "Không được hiện số sát thương khi bot đánh nhau.");
                Assert.IsFalse(
                    DamageNumberDisplay.ShouldDisplayDamageNumber(enemyBot, fromEnvironment, 120),
                    "Không được hiện số sát thương khi nguồn gây sát thương không phải người chơi (null/môi trường).");
            }
            finally
            {
                Cleanup(created);
            }
        }

        // ═════════════════════════ Helpers ═════════════════════════
        private static GameObject CreateSimpleBot(string name, Vector3 pos, int teamId, List<GameObject> created)
        {
            GameObject go = new GameObject(name);
            go.transform.position = pos;
            var cc = go.AddComponent<CharacterController>();
            cc.height = 1.7f;
            cc.radius = 0.35f;
            cc.center = new Vector3(0f, 0.85f, 0f);

            var entity = go.AddComponent<PlayerEntity>();
            entity.Configure(name, teamId, localPlayer: false, startingHealth: 100);
            go.AddComponent<PlayerMovementController>();
            go.AddComponent<BotAIController>();
            created.Add(go);
            return go;
        }

        private static GameObject CreateSimpleEntity(string name, Vector3 pos, int teamId, bool isLocal, List<GameObject> created)
        {
            GameObject go = new GameObject(name);
            go.transform.position = pos;
            var entity = go.AddComponent<PlayerEntity>();
            entity.Configure(name, teamId, localPlayer: isLocal, startingHealth: 100);
            created.Add(go);
            return go;
        }

        private static BannerCapturePoint CreateTestBanner(string name, Vector3 pos, BannerCapturePoint.Team owner, List<GameObject> created)
        {
            GameObject go = new GameObject(name);
            go.transform.position = pos;
            var banner = go.AddComponent<BannerCapturePoint>();
            banner.SetOwnershipImmediate(owner);
            created.Add(go);
            return banner;
        }

        private static void Cleanup(List<GameObject> created)
        {
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i] != null)
                    UnityEngine.Object.DestroyImmediate(created[i]);
            }
            created.Clear();

            // Dọn các projectile tạm nếu HsinCombat sinh ra trong test
            foreach (var p2 in UnityEngine.Object.FindObjectsByType<HsinSpell2MagicProjectile>())
            {
                if (p2 != null) UnityEngine.Object.DestroyImmediate(p2.gameObject);
            }
            foreach (var p3 in UnityEngine.Object.FindObjectsByType<HsinSpell3Projectile>())
            {
                if (p3 != null) UnityEngine.Object.DestroyImmediate(p3.gameObject);
            }
        }
    }
}
