using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.Entity.Player;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Game.EditorTests
{
    [InitializeOnLoad]
    [TestFixture]
    public static class DamageScreenBorderHUDTests
    {
        private const string FlagPath = "Temp/run_damage_border_verify.flag";
        private const string LogPath = "Logs/DamageScreenBorderHUDVerification.log";

        static DamageScreenBorderHUDTests()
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

        [MenuItem("Tools/HUD/Run Damage Screen Border Verification")]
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

            sb.AppendLine("=== DamageScreenBorderHUD Verification ===");
            sb.AppendLine($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

            RunCase(nameof(Test_DamageOnLocalPlayerTriggersRedBorderAndIgnoresOthers), Test_DamageOnLocalPlayerTriggersRedBorderAndIgnoresOthers);
            RunCase(nameof(Test_LowerHealthProducesStrictlyWiderRedBorder), Test_LowerHealthProducesStrictlyWiderRedBorder);
            RunCase(nameof(Test_Below20PercentHealthBlinksContinuouslyAndRespectsBoundary), Test_Below20PercentHealthBlinksContinuouslyAndRespectsBoundary);
            RunCase(nameof(Test_Below20PercentContinuesBlinkingEvenUnderContinuousDamage), Test_Below20PercentContinuesBlinkingEvenUnderContinuousDamage);
            RunCase(nameof(Test_LethalDamageFlashesThenClearsWithoutInfiniteBlinking), Test_LethalDamageFlashesThenClearsWithoutInfiniteBlinking);
            RunCase(nameof(Test_CanvasConfigurationVignetteTexelsSuppressionAndCleanup), Test_CanvasConfigurationVignetteTexelsSuppressionAndCleanup);

            sb.AppendLine($"Summary: {passed} passed, {failed} failed.");

            Directory.CreateDirectory(Path.GetDirectoryName(LogPath) ?? "Logs");
            File.WriteAllText(LogPath, sb.ToString());
            Debug.Log(sb.ToString());
        }

        [Test]
        public static void Test_DamageOnLocalPlayerTriggersRedBorderAndIgnoresOthers()
        {
            var cleanup = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            try
            {
                MatchManager.SetMatchLoading(false);
                DamageScreenBorderHUD hud = CreateHud(cleanup);
                PlayerEntity local = CreateEntity("LocalPlayer", 1, true, 100, cleanup);
                PlayerEntity teammate = CreateEntity("Teammate", 1, false, 100, cleanup);
                PlayerEntity enemy = CreateEntity("Enemy", 2, false, 100, cleanup);

                hud.RefreshImmediate();
                Assert.IsFalse(hud.IsBorderVisible, "Border must be hidden at 100% HP.");
                Assert.AreEqual(0f, hud.CurrentAlpha, 0.0001f);

                // Đồng đội hoặc kẻ địch nhận sát thương không được bật viền đỏ của người chơi local.
                teammate.ApplyDamage(30, enemy, "BasicAttack", PlayerDamageType.True);
                enemy.ApplyDamage(40, local, "BasicAttack", PlayerDamageType.True);
                Assert.IsFalse(hud.IsBorderVisible, "Damage on non-local entities must not trigger local red border.");
                Assert.AreEqual(0f, hud.CurrentHitFlash, 0.0001f);

                // Đánh khi bất tử (vd: dạng Cáo) không được bật viền đỏ.
                local.SetInvulnerable(true);
                local.ApplyDamage(25, enemy, "Spell2", PlayerDamageType.True);
                Assert.IsFalse(hud.IsBorderVisible, "Invulnerable local player must not trigger red border.");
                local.SetInvulnerable(false);

                // Local player nhận sát thương thực sự -> viền màn hình lập tức chớp đỏ trong suốt rõ ràng.
                local.ApplyDamage(10, enemy, "BasicAttack", PlayerDamageType.True);
                Assert.IsTrue(hud.IsBorderVisible, "Local player taking damage must immediately show red border.");
                Assert.AreEqual(1f, hud.CurrentHitFlash, 0.001f, "Hit flash must spike to 1.0 on impact.");
                Assert.GreaterOrEqual(hud.CurrentAlpha, 0.35f, "Hit flash alpha must be clearly visible on impact.");
                Assert.LessOrEqual(hud.CurrentAlpha, 0.65f, "Hit flash alpha must stay translucent rather than opaque.");

                Color applied = hud.BorderImage.color;
                Assert.Greater(applied.r, 0.80f, "Border color must have strong red channel.");
                Assert.Less(applied.g, 0.25f, "Border color must keep low green channel so it stays red.");
                Assert.Less(applied.b, 0.25f, "Border color must keep low blue channel so it stays red.");

                // Sau thời gian hitFlashDuration, chớp đỏ dịu xuống mức duy trì nhẹ ở 90% HP.
                float alphaAtImpact = hud.CurrentAlpha;
                hud.StepSimulation(hud.hitFlashDuration + 0.1f);
                Assert.AreEqual(0f, hud.CurrentHitFlash, 0.001f, "Hit flash must decay back to 0.");
                Assert.Less(hud.CurrentAlpha, alphaAtImpact, "Alpha must calm down after impact flash fades.");
                Assert.Greater(hud.CurrentAlpha, 0.05f, "Damaged player at 90% HP should keep subtle red border.");

                // Hồi đầy 100% HP -> viền đỏ biến mất hoàn toàn.
                local.Heal(10);
                hud.RefreshImmediate();
                Assert.IsFalse(hud.IsBorderVisible, "Healing back to 100% HP must hide the red border.");
                Assert.AreEqual(0f, hud.CurrentAlpha, 0.0001f);
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                CleanupObjects(cleanup);
            }
        }

        [Test]
        public static void Test_LowerHealthProducesStrictlyWiderRedBorder()
        {
            var cleanup = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            try
            {
                MatchManager.SetMatchLoading(false);
                DamageScreenBorderHUD hud = CreateHud(cleanup);
                PlayerEntity local = CreateEntity("LocalPlayer", 1, true, 100, cleanup);

                int[] hpLevels = { 90, 70, 50, 30, 20, 10, 5 };
                float prevWidth = 0f;
                float prevPpuMultiplier = float.MaxValue;

                for (int i = 0; i < hpLevels.Length; i++)
                {
                    local.SetHealth(hpLevels[i], allowRevive: true);
                    hud.ResetVisualState();
                    hud.RefreshImmediate();

                    float width = hud.CurrentBorderWidthPx;
                    float ppu = hud.BorderImage.pixelsPerUnitMultiplier;

                    Assert.IsTrue(hud.IsBorderVisible, $"Border should be visible at {hpLevels[i]}% HP.");
                    Assert.Greater(width, prevWidth,
                        $"Lower HP ({hpLevels[i]}%) must produce strictly wider border than previous level (prev={prevWidth:F1}px, cur={width:F1}px).");
                    Assert.Less(ppu, prevPpuMultiplier,
                        $"Lower HP ({hpLevels[i]}%) must lower 9-slice pixelsPerUnitMultiplier to expand rendered border width.");

                    prevWidth = width;
                    prevPpuMultiplier = ppu;
                }

                // Kiểm tra thêm: khi trúng đòn tại cùng mức máu thấp (40% HP), độ rộng chớp đỏ còn bung thêm tức thời rồi dịu về mức ổn định.
                local.SetHealth(50, allowRevive: true);
                hud.ResetVisualState();
                hud.RefreshImmediate();

                local.ApplyDamage(10, null, "TestHit", PlayerDamageType.True); // 40% HP
                float hitImpactWidth = hud.CurrentBorderWidthPx;
                hud.StepSimulation(hud.hitFlashDuration + 0.1f);
                float settledWidth = hud.CurrentBorderWidthPx;

                Assert.Greater(hitImpactWidth, settledWidth, "Damage impact should briefly widen border beyond settled width.");
                Assert.Greater(settledWidth, hud.EvaluateBaseBorderWidthPx(0.90f), "40% HP settled width must remain much wider than 90% HP.");

                // Đảm bảo viền đủ rộng để chuyển mượt nhưng không che quá nhiều màn hình ngay cả khi <20% máu + vừa trúng đòn.
                local.SetHealth(5, allowRevive: true);
                hud.ResetVisualState();
                hud.RefreshImmediate();
                local.ApplyDamage(1, null, "TestHit", PlayerDamageType.True); // 4% HP + hitFlash + critical blink peak
                Assert.LessOrEqual(hud.CurrentBorderWidthPx, 320f,
                    $"Worst-case critical + hit flash border width ({hud.CurrentBorderWidthPx:F1}px) must stay balanced and not obscure the center viewport.");
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                CleanupObjects(cleanup);
            }
        }

        [Test]
        public static void Test_Below20PercentHealthBlinksContinuouslyAndRespectsBoundary()
        {
            var cleanup = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            try
            {
                MatchManager.SetMatchLoading(false);
                DamageScreenBorderHUD hud = CreateHud(cleanup);
                PlayerEntity local = CreateEntity("LocalPlayer", 1, true, 100, cleanup);

                // Đúng mốc 20% máu (20/100) -> KHÔNG nhấp nháy (vì yêu cầu là DƯỚI 20%).
                local.SetHealth(20, allowRevive: true);
                hud.ResetVisualState();
                hud.RefreshImmediate();
                Assert.IsFalse(hud.IsCriticalLowHealth, "Exactly 20% HP must not trigger critical blinking.");

                float alphaAt20Min = hud.CurrentAlpha;
                float alphaAt20Max = hud.CurrentAlpha;
                for (int i = 0; i < 25; i++)
                {
                    hud.StepSimulation(0.04f);
                    alphaAt20Min = Mathf.Min(alphaAt20Min, hud.CurrentAlpha);
                    alphaAt20Max = Mathf.Max(alphaAt20Max, hud.CurrentAlpha);
                }
                Assert.Less(alphaAt20Max - alphaAt20Min, 0.01f, "At 20% HP without damage, border alpha must remain steady (no blinking).");

                // Tụt xuống 19% máu (dưới 20%) -> PHẢI nhấp nháy liên tục.
                local.ApplyDamage(1, null, "BasicAttack", PlayerDamageType.True); // 19 / 100
                Assert.IsTrue(hud.IsCriticalLowHealth, "19% HP (< 20%) must activate critical blinking.");

                // Cho chớp đòn ban đầu dịu hết rồi đo 2 chu kỳ nhấp nháy liên tiếp.
                for (int i = 0; i < 20; i++)
                {
                    hud.StepSimulation(0.04f);
                }
                Assert.AreEqual(0f, hud.CurrentHitFlash, 0.001f);

                float minBlinkAlpha = 1f;
                float maxBlinkAlpha = 0f;
                int directionFlips = 0;
                float prevAlpha = hud.CurrentAlpha;
                int prevDir = 0;

                for (int i = 0; i < 45; i++)
                {
                    hud.StepSimulation(0.035f);
                    float a = hud.CurrentAlpha;
                    minBlinkAlpha = Mathf.Min(minBlinkAlpha, a);
                    maxBlinkAlpha = Mathf.Max(maxBlinkAlpha, a);

                    int dir = a > prevAlpha + 0.002f ? 1 : (a < prevAlpha - 0.002f ? -1 : prevDir);
                    if (prevDir != 0 && dir != prevDir)
                    {
                        directionFlips++;
                    }
                    prevDir = dir;
                    prevAlpha = a;
                }

                Assert.LessOrEqual(minBlinkAlpha, 0.05f, "Blinking red border must visibly turn off/dim clearly at troughs.");
                Assert.GreaterOrEqual(maxBlinkAlpha, 0.50f, "Blinking red border must visibly pulse red at peaks.");
                Assert.LessOrEqual(maxBlinkAlpha, 0.70f, "Blinking peak must remain softly translucent instead of solid red.");
                Assert.GreaterOrEqual(maxBlinkAlpha - minBlinkAlpha, 0.48f, "Blinking contrast must remain clearly readable in HDRP Linear space.");
                Assert.GreaterOrEqual(directionFlips, 3, "Border must repeatedly oscillate up and down (blink) while below 20% HP.");

                // Hồi máu vượt lên 25% -> dừng nhấp nháy ngay và thu hẹp độ rộng.
                float lowHpBaseWidth = hud.EvaluateBaseBorderWidthPx(0.19f);
                local.Heal(6); // 25 / 100
                hud.RefreshImmediate();
                Assert.IsFalse(hud.IsCriticalLowHealth, "Healing back to >= 20% HP must stop blinking.");
                Assert.Less(hud.CurrentBorderWidthPx, lowHpBaseWidth, "Healing from 19% to 25% must narrow the red border.");
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                CleanupObjects(cleanup);
            }
        }

        [Test]
        public static void Test_Below20PercentContinuesBlinkingEvenUnderContinuousDamage()
        {
            var cleanup = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            try
            {
                MatchManager.SetMatchLoading(false);
                DamageScreenBorderHUD hud = CreateHud(cleanup);
                PlayerEntity local = CreateEntity("LocalPlayer", 1, true, 100, cleanup);

                // Tụt từ 25% xuống 18% ngay khi trúng đòn trong giao tranh.
                local.SetHealth(25, allowRevive: true);
                hud.RefreshImmediate();
                local.ApplyDamage(7, null, "BasicAttack", PlayerDamageType.True); // 18% HP
                Assert.IsTrue(hud.IsCriticalLowHealth, "18% HP must immediately enter critical blinking.");
                Assert.GreaterOrEqual(hud.CurrentAlpha, 0.50f, "First frame below 20% must visibly pulse red.");

                // Mô phỏng bị đánh liên tục mỗi 0.21s trong khi máu vẫn < 20% (18 -> 16 -> 14 -> 12 -> 10 -> 8 -> 6).
                float minAlpha = 1f;
                float maxAlpha = 0f;
                int directionFlips = 0;
                float prevAlpha = hud.CurrentAlpha;
                int prevDir = 0;
                float hitTimer = 0f;

                for (int i = 0; i < 45; i++)
                {
                    const float dt = 0.03f; // Tổng 1.35s (~3 chu kỳ nhấp nháy ở 2.25 Hz)
                    hitTimer += dt;
                    if (hitTimer >= 0.21f && local.CurrentHealth > 3)
                    {
                        hitTimer = 0f;
                        local.ApplyDamage(2, null, "BasicAttack", PlayerDamageType.True);
                    }

                    hud.StepSimulation(dt);
                    float a = hud.CurrentAlpha;
                    minAlpha = Mathf.Min(minAlpha, a);
                    maxAlpha = Mathf.Max(maxAlpha, a);

                    int dir = a > prevAlpha + 0.002f ? 1 : (a < prevAlpha - 0.002f ? -1 : prevDir);
                    if (prevDir != 0 && dir != prevDir)
                    {
                        directionFlips++;
                    }
                    prevDir = dir;
                    prevAlpha = a;
                }

                Assert.IsTrue(hud.IsCriticalLowHealth, "Still alive and below 20% HP.");
                Assert.LessOrEqual(minAlpha, 0.05f,
                    "Even while taking continuous hits below 20% HP, hitFlash must NOT mask the blink troughs.");
                Assert.GreaterOrEqual(maxAlpha, 0.50f,
                    "Even while taking continuous hits below 20% HP, blink peaks must stay clearly visible.");
                Assert.GreaterOrEqual(directionFlips, 3,
                    "Border must still blink ON and OFF repeatedly during continuous combat below 20% HP.");
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                CleanupObjects(cleanup);
            }
        }

        [Test]
        public static void Test_LethalDamageFlashesThenClearsWithoutInfiniteBlinking()
        {
            var cleanup = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            try
            {
                MatchManager.SetMatchLoading(false);
                DamageScreenBorderHUD hud = CreateHud(cleanup);
                PlayerEntity local = CreateEntity("LocalPlayer", 1, true, 100, cleanup);

                local.SetHealth(15, allowRevive: true);
                hud.RefreshImmediate();
                Assert.IsTrue(hud.IsCriticalLowHealth, "Alive player at 15% HP should be in critical blinking state.");

                // Nhận đòn kết liễu về 0 HP.
                local.ApplyDamage(500, null, "Spell3", PlayerDamageType.True);
                Assert.IsFalse(local.IsAlive);
                Assert.IsFalse(hud.IsCriticalLowHealth, "Dead player must not stay in critical blinking state.");
                Assert.IsTrue(hud.IsBorderVisible, "Lethal hit should still produce an impact red flash.");
                Assert.GreaterOrEqual(hud.CurrentAlpha, 0.50f);

                // Sau khi chớp đỏ dịu đi -> viền biến mất hoàn toàn.
                hud.StepSimulation(hud.hitFlashDuration + 0.1f);
                Assert.IsFalse(hud.IsBorderVisible, "After lethal hit flash fades, border must hide instead of blinking forever.");
                Assert.AreEqual(0f, hud.CurrentAlpha, 0.0001f);

                // Hồi sinh đầy máu -> vẫn sạch sẽ.
                local.SetHealth(100, allowRevive: true);
                hud.RefreshImmediate();
                Assert.IsFalse(hud.IsBorderVisible);
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                CleanupObjects(cleanup);
            }
        }

        [Test]
        public static void Test_CanvasConfigurationVignetteTexelsSuppressionAndCleanup()
        {
            var cleanup = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            try
            {
                MatchManager.SetMatchLoading(false);
                DamageScreenBorderHUD hud = CreateHud(cleanup);
                PlayerEntity local = CreateEntity("LocalPlayer", 1, true, 100, cleanup);
                hud.RefreshImmediate();

                // Kiểm tra Canvas & Image setup.
                Assert.IsNotNull(hud.BorderCanvas, "BorderCanvas must be created.");
                Assert.AreEqual(RenderMode.ScreenSpaceOverlay, hud.BorderCanvas.renderMode);
                Assert.Greater(hud.BorderCanvas.sortingOrder, 450, "BorderCanvas should render above TeammateIndicatorHUD (450).");
                Assert.Less(hud.BorderCanvas.sortingOrder, 500, "BorderCanvas must render below MatchHUDCanvas (500).");
                Assert.IsNull(hud.BorderCanvas.GetComponent<GraphicRaycaster>(), "BorderCanvas must never intercept pointer clicks.");

                Assert.IsNotNull(hud.BorderImage, "BorderImage must be created.");
                Assert.AreEqual(Image.Type.Sliced, hud.BorderImage.type);
                Assert.IsFalse(hud.BorderImage.fillCenter, "Center of 9-slice vignette should be skipped to save fillrate.");
                Assert.IsFalse(hud.BorderImage.raycastTarget);
                Assert.IsNotNull(hud.BorderImage.sprite);
                Assert.AreEqual(new Vector4(124f, 124f, 124f, 124f), hud.BorderImage.sprite.border);

                // Kiểm tra chất lượng texture vignette thủ tục (không viền xám, mờ dần mượt từ viền vào, không đường ghép 9-slice).
                Color centerPx = DamageScreenBorderHUD.EvaluateVignetteTexel(128, 128, 256);
                Color edgeMidPx = DamageScreenBorderHUD.EvaluateVignetteTexel(128, 0, 256);
                Color edgeQuarterInPx = DamageScreenBorderHUD.EvaluateVignetteTexel(128, 30, 256);
                Color edgeHalfInPx = DamageScreenBorderHUD.EvaluateVignetteTexel(128, 61, 256);
                Color edgeThreeQuarterInPx = DamageScreenBorderHUD.EvaluateVignetteTexel(128, 91, 256);
                Color cornerPx = DamageScreenBorderHUD.EvaluateVignetteTexel(0, 0, 256);
                Color cornerHalfInPx = DamageScreenBorderHUD.EvaluateVignetteTexel(61, 61, 256);
                Color seamLeftPx = DamageScreenBorderHUD.EvaluateVignetteTexel(123, 20, 256);
                Color seamRightPx = DamageScreenBorderHUD.EvaluateVignetteTexel(124, 20, 256);

                Assert.AreEqual(0f, centerPx.a, 0.0001f, "Center texel must be fully transparent.");
                Assert.Greater(centerPx.r, 0.9f, "Transparent texel RGB should stay bright to avoid dark bilinear fringes.");
                Assert.Greater(edgeMidPx.a, 0.30f, "Screen edge midpoint must still be visibly tinted.");
                Assert.Less(edgeMidPx.a, 0.50f, "Outer screen edge must stay softly translucent rather than solid opaque.");
                Assert.GreaterOrEqual(cornerPx.a, edgeMidPx.a, "Screen corners should have at least as strong vignette as edges.");
                Assert.Less(cornerPx.a, 0.72f, "Screen corners must stay softly translucent rather than opaque.");
                Assert.AreEqual(seamLeftPx.a, seamRightPx.a, 0.0001f, "9-slice corner/edge seam must be completely seamless.");

                // Kiểm tra mờ dần đơn điệu & mượt vào trong (không tạo viền đặc dày ở giữa hoặc ở 4 góc).
                Assert.Greater(edgeMidPx.a, edgeQuarterInPx.a, "Vignette must fade inward from outer edge to 25% depth.");
                Assert.Greater(edgeQuarterInPx.a, edgeHalfInPx.a, "Vignette must fade inward from 25% to 50% depth.");
                Assert.Greater(edgeHalfInPx.a, edgeThreeQuarterInPx.a, "Vignette must fade inward from 50% to 75% depth.");
                Assert.Greater(edgeThreeQuarterInPx.a, centerPx.a, "Vignette must remain smoothly positive before reaching transparent center.");
                Assert.Less(edgeHalfInPx.a, 0.12f, "Edge midpoint half-way inward must already be softly feathered.");
                Assert.Less(edgeThreeQuarterInPx.a, 0.02f, "Edge at 75% inward must fade to near-transparent.");
                Assert.Less(cornerHalfInPx.a, 0.20f, "Corner half-way inward must also stay softly feathered instead of a heavy solid block.");

                // Kiểm tra ẩn khi đang tải trận (IsMatchLoading = true).
                local.SetHealth(15, allowRevive: true);
                hud.RefreshImmediate();
                Assert.IsTrue(hud.IsBorderVisible, "Critical HP border should be visible during active gameplay.");

                MatchManager.SetMatchLoading(true);
                hud.RefreshImmediate();
                Assert.IsFalse(hud.IsBorderVisible, "Border must hide while match is loading.");

                MatchManager.SetMatchLoading(false);
                hud.RefreshImmediate();
                Assert.IsTrue(hud.IsBorderVisible, "Border must reappear when match loading finishes.");

                // Hủy HUD phải dọn sạch Canvas con.
                GameObject canvasGo = hud.BorderCanvas.gameObject;
                GameObject hudGo = hud.gameObject;
                cleanup.Remove(hudGo);
                hud.DetachListeners();
                UnityEngine.Object.DestroyImmediate(hudGo);
                Assert.IsTrue(canvasGo == null, "Destroying DamageScreenBorderHUD must destroy its owned canvas.");
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                CleanupObjects(cleanup);
            }
        }

        private static DamageScreenBorderHUD CreateHud(List<GameObject> cleanup)
        {
            var go = new GameObject("TestDamageScreenBorderHUD");
            cleanup.Add(go);
            return go.AddComponent<DamageScreenBorderHUD>();
        }

        private static PlayerEntity CreateEntity(string displayName, int teamId, bool isLocal, int startingHp, List<GameObject> cleanup)
        {
            var go = new GameObject($"TestEntity_{displayName}");
            cleanup.Add(go);
            var entity = go.AddComponent<PlayerEntity>();
            entity.Configure(displayName, teamId, isLocal, startingHp);
            return entity;
        }

        private static void CleanupObjects(List<GameObject> objects)
        {
            for (int i = objects.Count - 1; i >= 0; i--)
            {
                if (objects[i] != null)
                {
                    var hud = objects[i].GetComponent<DamageScreenBorderHUD>();
                    if (hud != null)
                        hud.DetachListeners();
                    UnityEngine.Object.DestroyImmediate(objects[i]);
                }
            }
            objects.Clear();
        }
    }
}
