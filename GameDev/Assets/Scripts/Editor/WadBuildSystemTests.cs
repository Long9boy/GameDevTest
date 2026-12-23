using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.Wad;
using Game.Wad.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.EditorTests
{
    /// <summary>
    /// Bộ kiểm thử tự động xác minh toàn bộ hệ thống Build & Runtime .wad kiểu Liên Minh:
    /// 1. Định dạng nhị phân GDW1 (.wad): ghi/đọc header, metadata JSON, raw TOC + CRC32, căn lề 16-byte, phát hiện hỏng byte.
    /// 2. WadBuildConfig auto-discovery: nhận diện Lobby (Client), World (Map), Hsin &amp; Nakroth (Champions), Shared/Common.
    /// 3. Kiểm thử end-to-end với Unity AssetBundle thật nhúng trong file .wad:
    ///    - Đóng gói bằng WadBuildPipeline -> xác minh UnityFS &amp; SHA-256 -> đọc Splash/Icon/JSON không cần mount bundle
    ///    - Zero-copy AssetBundle.LoadFromFile(wadPath, 0, BundleOffset) -> nạp Prefab thật -> giải phóng bộ nhớ sạch sẽ.
    /// </summary>
    [InitializeOnLoad]
    [TestFixture]
    public static class WadBuildSystemTests
    {
        private const string FlagPath = "Temp/run_wad_verify.flag";
        private const string LogPath = "Logs/WadBuildSystemVerification.log";

        static WadBuildSystemTests()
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
            RunAllChecksToLog();
        }

        [MenuItem("Tools/Verify/Run WAD Build System Verification")]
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

            sb.AppendLine("=== WAD Build & Runtime System Verification (LoL-Style Modular Build) ===");
            sb.AppendLine($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"Unity: {Application.unityVersion}");

            RunCase(nameof(Test_WadArchiveFormat_WriteReadVerify_AndDetectCorruption), Test_WadArchiveFormat_WriteReadVerify_AndDetectCorruption);
            RunCase(nameof(Test_WadBuildConfig_AutoDiscovery_FindsWorldHsinNakrothAndShared), Test_WadBuildConfig_AutoDiscovery_FindsWorldHsinNakrothAndShared);
            RunCase(nameof(Test_RealUnityAssetBundleInsideWad_ZeroCopyMountAndRuntimeResolution), Test_RealUnityAssetBundleInsideWad_ZeroCopyMountAndRuntimeResolution);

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
        public static void Test_WadArchiveFormat_WriteReadVerify_AndDetectCorruption()
        {
            string tempDir = Path.Combine(Path.GetFullPath("Temp"), "WadFormatUnitTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                string fakeBundlePath = Path.Combine(tempDir, "fake_bundle.bin");
                byte[] fakeBundleBytes = Encoding.ASCII.GetBytes("UnityFS\0FAKE_PAYLOAD_FOR_ALIGNMENT_TEST_1234567890");
                File.WriteAllBytes(fakeBundlePath, fakeBundleBytes);

                var metadata = new WadPackageMetadata
                {
                    packageId = "champions/testhero",
                    displayName = "TestHero",
                    category = WadPackageCategory.Champion.ToString(),
                    version = "1.2.3",
                    unityVersion = Application.unityVersion,
                    buildTarget = "StandaloneWindows64",
                    splashEntryName = "splash",
                    configEntryName = "config",
                    dependencies = new List<string> { "shared/common" }
                };

                byte[] rawSplash = { 137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3, 4 };
                byte[] rawConfig = Encoding.UTF8.GetBytes("{\"hp\": 2500, \"ad\": 120}");

                string wadPath = Path.Combine(tempDir, "TestHero.wad");
                WadWriteResult writeRes = WadArchiveFormat.WriteArchive(
                    wadPath,
                    metadata,
                    new List<WadRawEntryInput>
                    {
                        new WadRawEntryInput("splash", rawSplash),
                        new WadRawEntryInput("config", rawConfig)
                    },
                    fakeBundlePath,
                    WadArchiveFlags.ChunkBasedLZ4);

                Assert.IsTrue(File.Exists(wadPath), "WAD file must be created.");
                Assert.AreEqual(0UL, writeRes.Header.BundleOffset % 16UL, "BundleOffset must be 16-byte aligned.");
                Assert.AreEqual((ulong)fakeBundleBytes.Length, writeRes.Header.BundleLength, "BundleLength must match source.");
                Assert.IsFalse(string.IsNullOrEmpty(writeRes.Sha256Hex), "SHA-256 must be computed.");

                WadVerificationResult verify = WadArchiveFormat.VerifyArchive(wadPath, writeRes.Sha256Hex);
                Assert.IsTrue(verify.IsValid, $"WAD archive must verify cleanly: {verify.ErrorMessage}");
                Assert.IsTrue(verify.AssetBundleSignatureValid, "UnityFS signature must be detected at BundleOffset.");
                Assert.AreEqual("champions/testhero", verify.Metadata.packageId);
                Assert.AreEqual(2, verify.TocEntries.Count);

                byte[] readCfg = WadArchiveFormat.ReadRawEntryByName(wadPath, "config", verifyCrc: true);
                Assert.AreEqual("{\"hp\": 2500, \"ad\": 120}", Encoding.UTF8.GetString(readCfg));

                // Flip 1 byte in the payload and verify corruption detection catches it
                byte[] allBytes = File.ReadAllBytes(wadPath);
                allBytes[allBytes.Length - 1] ^= 0xFF;
                File.WriteAllBytes(wadPath, allBytes);

                WadVerificationResult corruptVerify = WadArchiveFormat.VerifyArchive(wadPath, writeRes.Sha256Hex);
                Assert.IsFalse(corruptVerify.IsValid, "Corrupted .wad archive must fail integrity verification.");
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Test]
        public static void Test_WadBuildConfig_AutoDiscovery_FindsWorldHsinNakrothAndShared()
        {
            WadBuildConfig cfg = ScriptableObject.CreateInstance<WadBuildConfig>();
            try
            {
                cfg.PopulateProjectDefaults();

                string staging = cfg.GetStagingCacheDirectory();
                string libraryRoot = Path.GetFullPath("Library");
                string assetsRoot = Path.GetFullPath("Assets");
                Assert.IsFalse(staging.StartsWith(libraryRoot, StringComparison.OrdinalIgnoreCase), "Staging cache must NOT be inside Library/ (forbidden by Unity 6).");
                Assert.IsFalse(staging.StartsWith(assetsRoot, StringComparison.OrdinalIgnoreCase), "Staging cache must NOT be inside Assets/.");

                Assert.IsTrue(cfg.clientScenes.Contains("Assets/Scenes/Lobby.unity"), "Client scenes must contain Lobby.unity.");
                Assert.IsFalse(cfg.clientScenes.Contains("Assets/Scenes/World.unity"), "Client scenes must NOT contain World.unity.");

                Assert.IsTrue(cfg.sharedPackage.enabled, "Shared/Common package must be enabled by default.");
                Assert.IsTrue(cfg.sharedPackage.assetPaths.Contains("Assets/Resources/BannerRuntimeAssets.asset"), "Shared must contain BannerRuntimeAssets.");

                MapPackageConfig worldMap = cfg.mapPackages.Find(m => string.Equals(m.mapName, "World", StringComparison.OrdinalIgnoreCase));
                Assert.IsNotNull(worldMap, "World map must be discovered in mapPackages.");
                Assert.IsTrue(worldMap.enabled, "World map must be enabled.");
                Assert.AreEqual("Assets/Scenes/World.unity", worldMap.scenePath);

                ChampionPackageConfig hsin = cfg.championPackages.Find(c => string.Equals(c.heroId, "Hsin", StringComparison.OrdinalIgnoreCase));
                Assert.IsNotNull(hsin, "Hsin champion must be discovered.");
                Assert.IsTrue(WadBuildConfig.AssetExists(hsin.primaryPrefabPath), "Hsin primary prefab must exist.");
                Assert.IsTrue(WadBuildConfig.AssetExists(hsin.secondaryFormPrefabPath), "Hsin secondary prefab (Hsin-Fox) must exist.");
                Assert.IsTrue(WadBuildConfig.AssetExists(hsin.splashArtPath), "Hsin splash art must exist.");
                Assert.IsTrue(WadBuildConfig.AssetExists(hsin.iconPath), "Hsin icon must exist.");
                Assert.IsTrue(WadBuildConfig.AssetExists(hsin.configJsonPath), "Hsin config JSON must exist.");
                Assert.IsTrue(WadBuildConfig.AssetExists(hsin.damageJsonPath), "Hsin damage JSON must exist.");

                ChampionPackageConfig nakroth = cfg.championPackages.Find(c => string.Equals(c.heroId, "Nakroth", StringComparison.OrdinalIgnoreCase));
                Assert.IsNotNull(nakroth, "Nakroth champion must be discovered.");
                Assert.IsTrue(WadBuildConfig.AssetExists(nakroth.primaryPrefabPath), "Nakroth primary prefab must exist.");
                Assert.IsTrue(WadBuildConfig.AssetExists(nakroth.splashArtPath), "Nakroth splash art must exist.");
                Assert.IsTrue(WadBuildConfig.AssetExists(nakroth.iconPath), "Nakroth icon must exist.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cfg);
            }
        }

        [Test]
        public static void Test_RealUnityAssetBundleInsideWad_ZeroCopyMountAndRuntimeResolution()
        {
            string tempOutDir = Path.Combine(Path.GetFullPath("Temp"), "WadE2ETest_" + Guid.NewGuid().ToString("N"));
            string tempAssetFolder = "Assets/_TempWadUnitTestAsset";
            string tempPrefabPath = $"{tempAssetFolder}/WadTestHero.prefab";
            WadBuildConfig testConfig = null;

            try
            {
                // Create a tiny real Prefab asset so AssetBundle building finishes in ~1-2 seconds
                if (!AssetDatabase.IsValidFolder(tempAssetFolder))
                    AssetDatabase.CreateFolder("Assets", "_TempWadUnitTestAsset");

                var tempGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                tempGo.name = "WadTestHero";
                try
                {
                    PrefabUtility.SaveAsPrefabAsset(tempGo, tempPrefabPath);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tempGo);
                }
                AssetDatabase.Refresh();

                testConfig = ScriptableObject.CreateInstance<WadBuildConfig>();
                testConfig.outputDirectory = tempOutDir;
                testConfig.wadRootRelativePath = "DATA/FINAL";
                testConfig.wadFileExtension = ".wad";
                testConfig.buildVersion = "0.9.9-test";
                testConfig.buildTarget = EditorUserBuildSettings.activeBuildTarget;
                testConfig.wadCompression = WadCompressionMode.ChunkBasedLZ4;
                testConfig.syncChampionCatalogBeforeBuild = false;
                testConfig.sharedPackage = new SharedPackageConfig { enabled = false };
                testConfig.mapPackages = new List<MapPackageConfig>();
                testConfig.customPackages = new List<CustomPackageConfig>();
                testConfig.championPackages = new List<ChampionPackageConfig>
                {
                    new ChampionPackageConfig
                    {
                        enabled = true,
                        heroId = "WadTestHero",
                        outputSubfolder = "Champions",
                        primaryPrefabPath = tempPrefabPath,
                        splashArtPath = ChampionCatalog.HsinSplashArtAssetPath,
                        iconPath = ChampionCatalog.HsinIconAssetPath,
                        configJsonPath = ChampionCatalog.HsinConfigJsonAssetPath,
                        damageJsonPath = ChampionCatalog.HsinDamageJsonAssetPath
                    }
                };

                string isolatedStaging = Path.Combine(tempOutDir, "_StagingCache");
                WadBuildReport buildReport = WadBuildPipeline.BuildWadPackages(
                    testConfig,
                    onlyPackageIds: null,
                    forceRebuild: true,
                    stagingDirectoryOverride: isolatedStaging);
                Assert.IsTrue(buildReport.Succeeded, $"WAD pipeline build failed: {buildReport.ErrorMessage}");
                Assert.AreEqual(1, buildReport.BuiltPackages.Count, "Expected exactly 1 built champion .wad package.");

                string wadRoot = testConfig.GetWadRootFullPath();
                string expectedWadFile = Path.Combine(wadRoot, "Champions", "WadTestHero.wad");
                Assert.IsTrue(File.Exists(expectedWadFile), $"Expected .wad file at {expectedWadFile}");
                Assert.IsTrue(File.Exists(Path.Combine(wadRoot, WadArchiveFormat.DefaultManifestFileName)), "wad_manifest.json must exist.");

                // Verify integrity (GDW1 header + CRC + SHA-256 + UnityFS signature)
                WadFolderVerificationSummary verify = WadBuildPipeline.VerifyBuildDirectory(wadRoot);
                Assert.IsTrue(verify.AllValid, "VerifyBuildDirectory failed:\n" + string.Join("\n", verify.Details));
                Assert.AreEqual(1, verify.PassedCount);

                // Test runtime WadContentManager against the real built .wad!
                bool initOk = WadContentManager.InitializeFromDirectory(wadRoot);
                Assert.IsTrue(initOk && WadContentManager.IsWadModeActive, "WadContentManager must activate from DATA/FINAL.");

                List<string> heroes = WadContentManager.GetAvailableChampionIds();
                Assert.IsTrue(heroes.Contains("WadTestHero"), "WadTestHero must be auto-discovered from Champions/WadTestHero.wad.");

                // 1. Read Splash/Icon/JSON WITHOUT mounting the Unity AssetBundle!
                Assert.IsTrue(WadContentManager.TryGetChampionRecord("WadTestHero", out var rec));
                Assert.IsFalse(rec.IsMounted, "Bundle must NOT be mounted before prefab access.");

                Texture2D splash = WadContentManager.GetChampionSplashArt("WadTestHero");
                Texture2D icon = WadContentManager.GetChampionIcon("WadTestHero");
                TextAsset cfgJson = WadContentManager.GetChampionConfigJson("WadTestHero");
                TextAsset dmgJson = WadContentManager.GetChampionDamageJson("WadTestHero");

                Assert.IsNotNull(splash, "Splash art must load directly from raw WAD TOC.");
                Assert.Greater(splash.width, 16, "Loaded splash art must have valid dimensions.");
                Assert.IsNotNull(icon, "Icon must load directly from raw WAD TOC.");
                Assert.IsNotNull(cfgJson, "Config JSON must load directly from raw WAD TOC.");
                Assert.IsNotNull(dmgJson, "Damage JSON must load directly from raw WAD TOC.");
                Assert.IsFalse(rec.IsMounted, "Reading Lobby portraits/JSON must NOT mount the 3D AssetBundle!");

                // 2. Zero-copy native AssetBundle mount directly at BundleOffset inside WadTestHero.wad!
                GameObject loadedPrefab = WadContentManager.GetChampionPrefab("WadTestHero");
                Assert.IsNotNull(loadedPrefab, "Zero-copy AssetBundle.LoadFromFile(wadPath, 0, BundleOffset) must load the real prefab.");
                Assert.IsTrue(rec.IsMounted, "Champion bundle must now be mounted.");
                Assert.AreEqual("WadTestHero", loadedPrefab.name);

                // 3. Unload match packages cleanly
                WadContentManager.UnloadMatchPackages();
                Assert.IsFalse(rec.IsMounted, "UnloadMatchPackages must unmount Champion .wad cleanly.");
            }
            finally
            {
                WadContentManager.ShutdownAndUnloadAll();
                if (testConfig != null)
                    UnityEngine.Object.DestroyImmediate(testConfig);
                if (AssetDatabase.IsValidFolder(tempAssetFolder))
                {
                    AssetDatabase.DeleteAsset(tempAssetFolder);
                    AssetDatabase.Refresh();
                }
                if (Directory.Exists(tempOutDir))
                    Directory.Delete(tempOutDir, recursive: true);
            }
        }
    }
}
