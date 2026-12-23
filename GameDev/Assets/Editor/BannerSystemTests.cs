using System;
using System.IO;
using System.Text;
using Game.Entity.Player;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.EditorTests
{
    [InitializeOnLoad]
    [TestFixture]
    public static class BannerSystemTests
    {
        private const string FlagPath = "Temp/run_banner_verify.flag";
        private const string LogPath = "Logs/BannerSystemVerification.log";
        private const string WorldScenePath = "Assets/Scenes/World.unity";
        private const string BannerPrefabGuid = "15b4ccc87473d7d4b9afb88937b0b327";

        static BannerSystemTests()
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

        [MenuItem("Tools/Banner/Run Banner System Verification")]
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

            sb.AppendLine("=== BannerSystem Verification ===");
            sb.AppendLine($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

            RunCase(nameof(Test_WorldSceneHasNoPreplacedBanners), Test_WorldSceneHasNoPreplacedBanners);
            RunCase(nameof(Test_RuntimeAssetsAndShadersAreValid), Test_RuntimeAssetsAndShadersAreValid);
            RunCase(nameof(Test_SpawnPositionsAreSixTruncatedIntegers), Test_SpawnPositionsAreSixTruncatedIntegers);
            RunCase(nameof(Test_BannerMaterialsUpdateAllLODsWithoutTouchingPole), Test_BannerMaterialsUpdateAllLODsWithoutTouchingPole);
            RunCase(nameof(Test_CaptureStateMachine_Clockwise_Equal_Reverse_Ownership), Test_CaptureStateMachine_Clockwise_Equal_Reverse_Ownership);
            RunCase(nameof(Test_CaptureRadiusIsFiveMetersAndFiltersDeadPlayers), Test_CaptureRadiusIsFiveMetersAndFiltersDeadPlayers);
            RunCase(nameof(Test_BillboardTexturesFacingAnd15mSmoothShrink), Test_BillboardTexturesFacingAnd15mSmoothShrink);
            RunCase(nameof(Test_ResetBannerSynchronizesAllState), Test_ResetBannerSynchronizesAllState);

            sb.AppendLine($"Summary: {passed} passed, {failed} failed.");

            Directory.CreateDirectory(Path.GetDirectoryName(LogPath) ?? "Logs");
            File.WriteAllText(LogPath, sb.ToString());
            Debug.Log(sb.ToString());
        }

        [Test]
        public static void Test_WorldSceneHasNoPreplacedBanners()
        {
            string fullPath = Path.GetFullPath(WorldScenePath);
            Assert.IsTrue(File.Exists(fullPath), "World.unity not found.");
            string content = File.ReadAllText(fullPath);
            Assert.IsFalse(content.Contains(BannerPrefabGuid), "World.unity still references banner.prefab GUID!");
        }

        [Test]
        public static void Test_RuntimeAssetsAndShadersAreValid()
        {
            BannerSetup.EnsureRuntimeAssetsAsset();
            BannerRuntimeAssets.ClearCache();

            BannerRuntimeAssets manifest = BannerRuntimeAssets.Load();
            Assert.IsNotNull(manifest, "BannerRuntimeAssets failed to load from Resources.");
            Assert.IsNotNull(manifest.bannerPrefab, "bannerPrefab missing.");
            Assert.IsNotNull(manifest.neutralClothTexture, "neutralClothTexture missing.");
            Assert.IsNotNull(manifest.redClothTexture, "redClothTexture missing.");
            Assert.IsNotNull(manifest.blueClothTexture, "blueClothTexture missing.");
            Assert.IsNotNull(manifest.neutralFlagTexture, "neutralFlagTexture missing.");
            Assert.IsNotNull(manifest.redFlagTexture, "redFlagTexture missing.");
            Assert.IsNotNull(manifest.blueFlagTexture, "blueFlagTexture missing.");
            Assert.IsNotNull(manifest.captureRingShader, "captureRingShader missing.");
            Assert.IsNotNull(manifest.captureAuraShader, "captureAuraShader missing.");
            Assert.IsNotNull(manifest.billboardShader, "billboardShader missing.");

            Assert.AreEqual("lambert2SG_BaseColor_Lightyellow", manifest.neutralClothTexture.name);
            Assert.AreEqual("lambert2SG_BaseColor_Red", manifest.redClothTexture.name);
            Assert.AreEqual("lambert2SG_BaseColor_Blue", manifest.blueClothTexture.name);
            Assert.AreEqual("flag_yellow", manifest.neutralFlagTexture.name);
            Assert.AreEqual("flag_red", manifest.redFlagTexture.name);
            Assert.AreEqual("flag_blue", manifest.blueFlagTexture.name);
            Assert.AreEqual("Custom/BannerCaptureRing", manifest.captureRingShader.name);
            Assert.AreEqual("Custom/BannerCaptureAura", manifest.captureAuraShader.name);
            Assert.AreEqual("Custom/XRayBillboardIcon", manifest.billboardShader.name);

            Assert.IsFalse(ShaderUtil.ShaderHasError(manifest.captureRingShader), "BannerCaptureRing.shader has compile errors!");
            Assert.IsFalse(ShaderUtil.ShaderHasError(manifest.captureAuraShader), "BannerCaptureAura.shader has compile errors!");
            Assert.IsFalse(ShaderUtil.ShaderHasError(manifest.billboardShader), "XRayBillboardIcon.shader has compile errors!");
        }

        [Test]
        public static void Test_SpawnPositionsAreSixTruncatedIntegers()
        {
            Assert.AreEqual(new Vector3(75f, 26f, 221f), MatchManager.TruncateToIntPosition(new Vector3(75.28421f, 26.98238f, 221.89851f)));
            Assert.AreEqual(new Vector3(-131f, 26f, -268f), MatchManager.TruncateToIntPosition(new Vector3(-131.30167f, 26.220863f, -268.86728f)));

            var go = new GameObject("TempMatchManagerForTest");
            try
            {
                go.SetActive(false);
                var mm = go.AddComponent<MatchManager>();
                Assert.AreEqual(6, mm.bannerSpawnPositions.Length, "Expected 6 banner spawn positions.");

                Vector3[] expected =
                {
                    new Vector3(-210f, 29f,   89f),
                    new Vector3(-131f, 26f, -268f),
                    new Vector3( 130f, 23f, -256f),
                    new Vector3(  75f, 26f,  221f),
                    new Vector3(-197f, 31f,  -47f),
                    new Vector3( 154f, 31f,   10f)
                };

                for (int i = 0; i < expected.Length; i++)
                {
                    Assert.AreEqual(expected[i], mm.bannerSpawnPositions[i], $"Position mismatch at index {i}.");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public static void Test_BannerMaterialsUpdateAllLODsWithoutTouchingPole()
        {
            BannerRuntimeAssets manifest = BannerRuntimeAssets.Load();
            Assert.IsNotNull(manifest?.bannerPrefab);

            GameObject bannerGo = UnityEngine.Object.Instantiate(manifest.bannerPrefab, Vector3.zero, Quaternion.identity);
            try
            {
                var cp = bannerGo.AddComponent<BannerCapturePoint>();
                cp.EnsureInitialized();

                Assert.AreEqual(3, cp.ClothSlotCount, "Expected 3 cloth material slots across LOD0/LOD1/LOD2.");
                AssertAllLodClothTexture(bannerGo, "lambert2SG_BaseColor_Lightyellow");

                cp.SetOwnershipImmediate(BannerCapturePoint.Team.Blue);
                AssertAllLodClothTexture(bannerGo, "lambert2SG_BaseColor_Blue");

                cp.SetOwnershipImmediate(BannerCapturePoint.Team.Red);
                AssertAllLodClothTexture(bannerGo, "lambert2SG_BaseColor_Red");

                cp.SetOwnershipImmediate(BannerCapturePoint.Team.Neutral);
                AssertAllLodClothTexture(bannerGo, "lambert2SG_BaseColor_Lightyellow");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(bannerGo);
            }
        }

        private static void AssertAllLodClothTexture(GameObject bannerGo, string expectedTexName)
        {
            int clothChecked = 0;
            int poleChecked = 0;
            foreach (Renderer r in bannerGo.GetComponentsInChildren<Renderer>(true))
            {
                if (r.name == "CaptureRing_VFX" || r.name == "CaptureRingAura_VFX" || r.name == "OverheadFlag_Icon") continue;
                foreach (Material m in r.sharedMaterials)
                {
                    Assert.IsNotNull(m);
                    if (m.name.StartsWith("initialShadingGroup", StringComparison.OrdinalIgnoreCase))
                    {
                        poleChecked++;
                    }
                    else
                    {
                        clothChecked++;
                        Texture tex = m.HasProperty("_BaseColorMap") ? m.GetTexture("_BaseColorMap") : m.mainTexture;
                        Assert.IsNotNull(tex, $"Cloth texture null on {r.name}/{m.name}");
                        Assert.AreEqual(expectedTexName, tex.name, $"Unexpected cloth texture on {r.name}");
                    }
                }
            }
            Assert.AreEqual(3, clothChecked, "Expected 3 LOD cloth materials.");
            Assert.AreEqual(3, poleChecked, "Expected 3 LOD pole materials to remain untouched.");
        }

        [Test]
        public static void Test_CaptureStateMachine_Clockwise_Equal_Reverse_Ownership()
        {
            BannerRuntimeAssets manifest = BannerRuntimeAssets.Load();
            GameObject bannerGo = UnityEngine.Object.Instantiate(manifest.bannerPrefab, Vector3.zero, Quaternion.identity);
            try
            {
                var cp = bannerGo.AddComponent<BannerCapturePoint>();
                cp.captureTime = 4.0f;
                cp.EnsureInitialized();

                // 1. Default Neutral (Yellow), radius 5m + synced rising aura
                Assert.AreEqual(5.0f, cp.captureRadius, 0.001f);
                Assert.IsNotNull(cp.auraObject, "CaptureRingAura_VFX should be created.");
                Assert.IsNotNull(cp.auraMaterial, "auraMaterial should be created.");
                Assert.AreEqual(BannerCapturePoint.Team.Neutral, cp.ownerTeam);
                Assert.AreEqual(0f, cp.captureProgress, 0.001f);
                Assert.AreEqual(0f, cp.ringMaterial.GetFloat("_Progress"), 0.001f);
                Assert.AreEqual(0f, cp.auraMaterial.GetFloat("_Progress"), 0.001f);

                // 2. Blue outnumbers Red (2 vs 1) for 2s -> 50% Blue, still Neutral, aura synced
                cp.StepCapture(2, 1, 2.0f);
                Assert.AreEqual(BannerCapturePoint.Team.Neutral, cp.ownerTeam);
                Assert.AreEqual(BannerCapturePoint.Team.Blue, cp.capturingTeam);
                Assert.AreEqual(0.5f, cp.captureProgress, 0.001f);
                Assert.AreEqual(0.5f, cp.ringMaterial.GetFloat("_Progress"), 0.001f);
                Assert.AreEqual(0.5f, cp.auraMaterial.GetFloat("_Progress"), 0.001f);
                Assert.AreEqual(cp.ringMaterial.GetColor("_FillColor"), cp.auraMaterial.GetColor("_FillColor"));

                // 3. Equal teams (2 vs 2) -> hold progress unchanged
                cp.StepCapture(2, 2, 3.0f);
                Assert.AreEqual(BannerCapturePoint.Team.Neutral, cp.ownerTeam);
                Assert.AreEqual(BannerCapturePoint.Team.Blue, cp.capturingTeam);
                Assert.AreEqual(0.5f, cp.captureProgress, 0.001f);

                // 4. Blue finishes capture (+2s) -> 100% Blue -> Blue owns banner
                cp.StepCapture(1, 0, 2.0f);
                Assert.AreEqual(BannerCapturePoint.Team.Blue, cp.ownerTeam);
                Assert.AreEqual(1.0f, cp.captureProgress, 0.001f);
                Assert.AreEqual("flag_blue", cp.flagIconMaterial.mainTexture.name);
                AssertAllLodClothTexture(bannerGo, "lambert2SG_BaseColor_Blue");

                // 5. Red outnumbers Blue (2 vs 1) for 2s -> reverses Blue back toward Yellow (0.5 Blue left, still Blue owned)
                cp.StepCapture(1, 2, 2.0f);
                Assert.AreEqual(BannerCapturePoint.Team.Blue, cp.ownerTeam);
                Assert.AreEqual(BannerCapturePoint.Team.Blue, cp.capturingTeam);
                Assert.AreEqual(0.5f, cp.captureProgress, 0.001f);

                // 6. Red continues for 2s -> reaches 0 (Yellow) -> loses Blue ownership -> becomes Neutral!
                cp.StepCapture(0, 1, 2.0f);
                Assert.AreEqual(BannerCapturePoint.Team.Neutral, cp.ownerTeam);
                Assert.AreEqual(BannerCapturePoint.Team.Neutral, cp.capturingTeam);
                Assert.AreEqual(0f, cp.captureProgress, 0.001f);
                Assert.AreEqual("flag_yellow", cp.flagIconMaterial.mainTexture.name);
                AssertAllLodClothTexture(bannerGo, "lambert2SG_BaseColor_Lightyellow");

                // 7. Red continues for 4s -> fills Red 0 -> 1.0 -> Red owns banner!
                cp.StepCapture(0, 1, 2.0f);
                Assert.AreEqual(BannerCapturePoint.Team.Neutral, cp.ownerTeam);
                Assert.AreEqual(BannerCapturePoint.Team.Red, cp.capturingTeam);
                Assert.AreEqual(0.5f, cp.captureProgress, 0.001f);

                cp.StepCapture(0, 1, 2.0f);
                Assert.AreEqual(BannerCapturePoint.Team.Red, cp.ownerTeam);
                Assert.AreEqual(BannerCapturePoint.Team.Red, cp.capturingTeam);
                Assert.AreEqual(1.0f, cp.captureProgress, 0.001f);
                Assert.AreEqual("flag_red", cp.flagIconMaterial.mainTexture.name);
                AssertAllLodClothTexture(bannerGo, "lambert2SG_BaseColor_Red");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(bannerGo);
            }
        }

        [Test]
        public static void Test_CaptureRadiusIsFiveMetersAndFiltersDeadPlayers()
        {
            var bannerGo = new GameObject("TestBannerRadius");
            var blueInside = new GameObject("BlueInside");
            var blueOutside = new GameObject("BlueOutside");
            var redDeadInside = new GameObject("RedDeadInside");
            try
            {
                bannerGo.transform.position = new Vector3(10f, 0f, 10f);
                var cp = bannerGo.AddComponent<BannerCapturePoint>();
                cp.EnsureInitialized();

                blueInside.transform.position = new Vector3(14.9f, 0f, 10f); // 4.9m (inside 5m)
                var e1 = blueInside.AddComponent<PlayerEntity>();
                e1.Configure("B1", 1, true, 100);

                blueOutside.transform.position = new Vector3(15.1f, 0f, 10f); // 5.1m (outside 5m)
                var e2 = blueOutside.AddComponent<PlayerEntity>();
                e2.Configure("B2", 1, false, 100);

                redDeadInside.transform.position = new Vector3(11.5f, 0f, 10f); // 1.5m but dead
                var e3 = redDeadInside.AddComponent<PlayerEntity>();
                e3.Configure("R1", 2, false, 0);

                cp.CountPlayersInZone(out int blueCount, out int redCount);
                Assert.AreEqual(1, blueCount, "Only alive blue player within 5m should count.");
                Assert.AreEqual(0, redCount, "Dead red player should not count.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(redDeadInside);
                UnityEngine.Object.DestroyImmediate(blueOutside);
                UnityEngine.Object.DestroyImmediate(blueInside);
                UnityEngine.Object.DestroyImmediate(bannerGo);
            }
        }

        [Test]
        public static void Test_BillboardTexturesFacingAnd15mSmoothShrink()
        {
            BannerRuntimeAssets manifest = BannerRuntimeAssets.Load();
            GameObject bannerGo = UnityEngine.Object.Instantiate(manifest.bannerPrefab, Vector3.zero, Quaternion.identity);
            var camGo = new GameObject("TestCam");
            try
            {
                var cam = camGo.AddComponent<Camera>();
                camGo.transform.position = new Vector3(0f, 5f, -25f);
                camGo.transform.rotation = Quaternion.Euler(25f, 40f, 0f);

                var cp = bannerGo.AddComponent<BannerCapturePoint>();
                cp.EnsureInitialized();

                Assert.AreEqual("flag_yellow", cp.flagIconMaterial.mainTexture.name);
                Assert.AreEqual(15.0f, cp.billboardHideDistance, 0.001f);

                // Farther than 15m (25m) -> visible & faces camera
                cp.UpdateBillboardVisual(new Vector3(0f, 0f, 25f), cam, 0f, instant: true);
                Assert.IsTrue(cp.IsBillboardVisible, "Billboard should be visible when player is > 15m away.");
                Assert.AreEqual(1f, cp.BillboardScaleFactor, 0.001f);
                Assert.Less(Quaternion.Angle(cam.transform.rotation, cp.overheadFlagObject.transform.rotation), 0.1f, "Billboard must face camera.");

                // Approach within 15m (15m or closer) -> shrinks gradually over deltaTime, then disappears
                cp.UpdateBillboardVisual(new Vector3(0f, 0f, 15f), cam, 0.15f, instant: false);
                Assert.Greater(cp.BillboardScaleFactor, 0f, "Billboard should shrink gradually, not snap immediately.");
                Assert.Less(cp.BillboardScaleFactor, 1f, "Billboard should be shrinking when player approaches <= 15m.");
                Assert.IsTrue(cp.IsBillboardVisible, "Still visible while mid-shrink.");

                cp.UpdateBillboardVisual(new Vector3(0f, 0f, 10f), cam, 1.0f, instant: false);
                Assert.AreEqual(0f, cp.BillboardScaleFactor, 0.001f, "Billboard should reach scale 0 inside 15m.");
                Assert.IsFalse(cp.IsBillboardVisible, "Billboard should disappear once shrunk to 0 inside 15m.");

                // Move farther than 15m (e.g. 18m) -> appears again smoothly
                cp.UpdateBillboardVisual(new Vector3(0f, 0f, 18f), cam, 0.15f, instant: false);
                Assert.IsTrue(cp.IsBillboardVisible, "Billboard should reappear when player moves > 15m away.");
                Assert.Greater(cp.BillboardScaleFactor, 0f);

                cp.UpdateBillboardVisual(new Vector3(0f, 0f, 18f), cam, 1.0f, instant: false);
                Assert.AreEqual(1f, cp.BillboardScaleFactor, 0.001f);

                // Camera directly overhead looking straight down -> still faces camera without gimbal flip
                camGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                cp.UpdateBillboardVisual(new Vector3(0f, 0f, 25f), cam, 0.016f, instant: false);
                Assert.Less(Quaternion.Angle(cam.transform.rotation, cp.overheadFlagObject.transform.rotation), 0.1f);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(camGo);
                UnityEngine.Object.DestroyImmediate(bannerGo);
            }
        }

        [Test]
        public static void Test_ResetBannerSynchronizesAllState()
        {
            BannerRuntimeAssets manifest = BannerRuntimeAssets.Load();
            GameObject bannerGo = UnityEngine.Object.Instantiate(manifest.bannerPrefab, Vector3.zero, Quaternion.identity);
            try
            {
                var cp = bannerGo.AddComponent<BannerCapturePoint>();
                cp.EnsureInitialized();

                cp.SetOwnershipImmediate(BannerCapturePoint.Team.Red);
                Assert.AreEqual(BannerCapturePoint.Team.Red, cp.ownerTeam);
                Assert.AreEqual(1f, cp.captureProgress, 0.001f);
                Assert.AreEqual("flag_red", cp.flagIconMaterial.mainTexture.name);

                cp.ResetBanner();
                Assert.AreEqual(BannerCapturePoint.Team.Neutral, cp.ownerTeam);
                Assert.AreEqual(BannerCapturePoint.Team.Neutral, cp.capturingTeam);
                Assert.AreEqual(0f, cp.captureProgress, 0.001f);
                Assert.AreEqual(0f, cp.ringMaterial.GetFloat("_Progress"), 0.001f);
                Assert.AreEqual(0f, cp.auraMaterial.GetFloat("_Progress"), 0.001f);
                Assert.AreEqual("flag_yellow", cp.flagIconMaterial.mainTexture.name);
                AssertAllLodClothTexture(bannerGo, "lambert2SG_BaseColor_Lightyellow");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(bannerGo);
            }
        }
    }
}
