#if UNITY_EDITOR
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
    public static class UIRedesignVerificationTests
    {
        private const string FlagPath = "Temp/run_ui_redesign_verify.flag";
        private const string LogPath = "Logs/UIRedesignVerification.log";

        static UIRedesignVerificationTests()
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

            GameDev.EditorTools.UIAssetImportPostprocessor.ReimportAllUISprites();
            RunAllChecksToLog();
        }

        [MenuItem("Tools/UI/Run UI Redesign Verification")]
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

            sb.AppendLine("=== UI Redesign Verification ===");
            sb.AppendLine($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

            RunCase(nameof(Test_AllGeneratedUIAssetsAndFontsLoadCleanly), Test_AllGeneratedUIAssetsAndFontsLoadCleanly);
            RunCase(nameof(Test_SkillCooldownHudLoadsChampionSkillIcons), Test_SkillCooldownHudLoadsChampionSkillIcons);
            RunCase(nameof(Test_SettingsOverlayAndMatchHudBuildCleanly), Test_SettingsOverlayAndMatchHudBuildCleanly);

            sb.AppendLine($"Summary: passed={passed}, failed={failed}");

            string dir = Path.GetDirectoryName(LogPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(LogPath, sb.ToString());

            if (failed > 0) Debug.LogError(sb.ToString());
            else Debug.Log(sb.ToString());
        }

        [Test]
        public static void Test_AllGeneratedUIAssetsAndFontsLoadCleanly()
        {
            Assert.NotNull(GameUITheme.DisplayFont, "DisplayFont (Raleway-Medium) must load.");
            Assert.NotNull(GameUITheme.BodyFont, "BodyFont (Roboto-Medium) must load.");

            string[] requiredSprites =
            {
                GameUITheme.BgAuthLobby,
                GameUITheme.BgRoomVs,
                GameUITheme.BgLoadingBattlefield,
                GameUITheme.CardLockedMystery,
                GameUITheme.CrestVsEmblem,
                GameUITheme.CrestVictoryEmblem,
                GameUITheme.FrameMinimapOrnate,
                GameUITheme.FrameHeroPortrait,
                GameUITheme.FrameSkillSlot,
                GameUITheme.HeaderScoreboard,
                GameUITheme.PanelObsidianGold,
                GameUITheme.PanelSubcard,
                GameUITheme.PanelTeamBlue,
                GameUITheme.PanelTeamRed,
                GameUITheme.BtnGoldPrimary,
                GameUITheme.BtnAzureAction,
                GameUITheme.BtnEmeraldConfirm,
                GameUITheme.BtnCrimsonDanger,
                GameUITheme.BtnSlateSecondary,
                GameUITheme.InputRecessed,
                GameUITheme.BarTrack,
                GameUITheme.BarFillGloss,
                GameUITheme.PillBadge,
                GameUITheme.ToggleTrack,
                GameUITheme.ToggleKnob,
                GameUITheme.SliderHandleDiamond,
                GameUITheme.DividerGold,
                GameUITheme.IconBannerPip,
                GameUITheme.IconSettingsGear,
                GameUITheme.IconCrown
            };

            foreach (string path in requiredSprites)
            {
                Sprite sp = GameUITheme.LoadSprite(path);
                Assert.NotNull(sp, $"UI Sprite failed to load from Resources: '{path}'");
            }

            foreach (string hero in new[] { "Hsin", "Nakroth" })
            {
                for (int slot = 0; slot < 3; slot++)
                {
                    Sprite skillSp = GameUITheme.LoadChampionSkillIcon(hero, slot);
                    Assert.NotNull(skillSp, $"Missing champion skill icon for {hero} slot {slot}");
                }
            }
        }

        [Test]
        public static void Test_SkillCooldownHudLoadsChampionSkillIcons()
        {
            var cleanup = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            try
            {
                MatchManager.SetMatchLoading(false);

                var playerGo = new GameObject("UiVerifyPlayer");
                cleanup.Add(playerGo);
                var ent = playerGo.AddComponent<PlayerEntity>();
                ent.HeroId = "Nakroth";
                ent.Configure("VerifyNakroth", 1, true, 1000);

                var hudGo = new GameObject("UiVerifySkillHud");
                cleanup.Add(hudGo);
                var hud = hudGo.AddComponent<SkillCooldownHUD>();
                hud.overrideLocalPlayer = ent;
                hud.RefreshImmediate();

                Image[] imgs = hud.SkillCanvas.GetComponentsInChildren<Image>(true);
                bool foundNakrothSkill = false;
                for (int i = 0; i < imgs.Length; i++)
                {
                    if (imgs[i].name == "SkillIcon" && imgs[i].sprite != null && imgs[i].sprite.name.IndexOf("nakroth", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        foundNakrothSkill = true;
                        break;
                    }
                }
                Assert.IsTrue(foundNakrothSkill, "SkillCooldownHUD must dynamically load Nakroth skill icons when HeroId is Nakroth.");
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                Cleanup(cleanup);
            }
        }

        [Test]
        public static void Test_SettingsOverlayAndMatchHudBuildCleanly()
        {
            var cleanup = new List<GameObject>();
            try
            {
                var mmGo = new GameObject("UiVerifyMatchManager");
                cleanup.Add(mmGo);
                var match = mmGo.AddComponent<MatchManager>();
                Assert.NotNull(match.TopRightHudGroupRect);
                Assert.NotNull(match.KdaPanelRect);
                Assert.NotNull(match.MinimapHUD);
                Assert.NotNull(match.SkillCooldownHUD);
                Assert.NotNull(match.RespawnController);

                var canvasGo = new GameObject("UiVerifySettingsCanvas", typeof(Canvas));
                cleanup.Add(canvasGo);
                var settings = SettingsOverlayUI.Create(canvasGo.transform, GameUITheme.BodyFont, "ĐÓNG", null);
                Assert.NotNull(settings);
                settings.Show();
                Assert.IsTrue(settings.Root.activeSelf);
                settings.Hide();
                Assert.IsFalse(settings.Root.activeSelf);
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
#endif
