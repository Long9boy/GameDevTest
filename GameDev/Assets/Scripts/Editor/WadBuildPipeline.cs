using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Game.Networking;
using Game.Wad;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace Game.Wad.Editor
{
    public class BuiltWadPackageInfo
    {
        public string PackageId;
        public string DisplayName;
        public WadPackageCategory Category;
        public string RelativePath;
        public string FullPath;
        public long TotalSizeBytes;
        public ulong BundleSizeBytes;
        public int RawEntryCount;
        public string Sha256;
        public List<string> Dependencies = new List<string>();
    }

    public class WadBuildReport
    {
        public bool Succeeded;
        public string ErrorMessage = string.Empty;
        public double ElapsedSeconds;
        public bool ClientBuilt;
        public string ClientExePath = string.Empty;
        public long ClientBuildSizeBytes;
        public string WadRootPath = string.Empty;
        public string ManifestPath = string.Empty;
        public List<BuiltWadPackageInfo> BuiltPackages = new List<BuiltWadPackageInfo>();

        public long TotalWadBytes
        {
            get
            {
                long sum = 0;
                for (int i = 0; i < BuiltPackages.Count; i++)
                    sum += BuiltPackages[i].TotalSizeBytes;
                return sum;
            }
        }
    }

    public class WadFolderVerificationSummary
    {
        public bool AllValid;
        public string ManifestPath = string.Empty;
        public int TotalChecked;
        public int PassedCount;
        public int FailedCount;
        public List<string> Details = new List<string>();
    }

    /// <summary>
    /// Core League-of-Legends-style build pipeline:
    ///   - Builds lightweight Client executable (only Lobby scene + core scripts/UI, excluding heavy Resources catalogs).
    ///   - Builds modular .wad archives into DATA/FINAL/Shared, DATA/FINAL/Maps, DATA/FINAL/Champions, and Custom.
    ///   - Supports full release build, Client-only patch, All-WADs build, and selective single-WAD patching.
    ///   - Includes automatic Editor crash recovery for temporarily moved Resources assets.
    /// </summary>
    [InitializeOnLoad]
    public static class WadBuildPipeline
    {
        private const string TempExcludedFolder = "Assets/_WadBuildTempExcluded";
        private static readonly string[] ResourcesAssetsToStripDuringClientBuild =
        {
            "Assets/Resources/ChampionCatalog.asset",
            "Assets/Resources/BannerRuntimeAssets.asset"
        };

        static WadBuildPipeline()
        {
            EditorApplication.delayCall += RecoverTemporarilyExcludedAssetsIfNeeded;
        }

        public static void RecoverTemporarilyExcludedAssetsIfNeeded()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return;

            if (!AssetDatabase.IsValidFolder(TempExcludedFolder))
                return;

            bool changedAny = false;
            for (int i = 0; i < ResourcesAssetsToStripDuringClientBuild.Length; i++)
            {
                string originalPath = ResourcesAssetsToStripDuringClientBuild[i];
                string fileName = Path.GetFileName(originalPath);
                string parkedPath = $"{TempExcludedFolder}/{fileName}";
                if (!WadBuildConfig.AssetExists(parkedPath))
                    continue;

                if (WadBuildConfig.AssetExists(originalPath))
                {
                    // Bản gốc đã tồn tại trong Assets/Resources -> xóa bản trùng còn sót ở TempExcluded
                    if (AssetDatabase.DeleteAsset(parkedPath))
                    {
                        changedAny = true;
                        Debug.LogWarning($"[WadBuildPipeline] Đã dọn bản trùng còn sót '{parkedPath}' (vì '{originalPath}' đã tồn tại).");
                    }
                    continue;
                }

                if (!AssetDatabase.IsValidFolder("Assets/Resources"))
                    AssetDatabase.CreateFolder("Assets", "Resources");

                string moveErr = AssetDatabase.MoveAsset(parkedPath, originalPath);
                if (string.IsNullOrEmpty(moveErr))
                {
                    changedAny = true;
                    Debug.LogWarning($"[WadBuildPipeline] Đã tự động khôi phục '{originalPath}' từ lần build bị gián đoạn trước.");
                }
                else
                {
                    Debug.LogError($"[WadBuildPipeline] Không thể khôi phục '{parkedPath}' -> '{originalPath}': {moveErr}");
                }
            }

            TryDeleteEmptyTempExcludedFolder();
            if (changedAny)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
        }

        private class PackageBuildSpec
        {
            public string PackageId;
            public string DisplayName;
            public WadPackageCategory Category;
            public string OutputSubfolder;
            public string FileBaseName;
            public bool IsSceneBundle;
            public bool ShouldEmitToOutput;
            public string PrimaryAssetPath = string.Empty;
            public string SecondaryAssetPath = string.Empty;
            public string ScenePath = string.Empty;
            public string ConfigAssetPath = string.Empty;
            public string DamageAssetPath = string.Empty;
            public string SplashSourcePath = string.Empty;
            public string IconSourcePath = string.Empty;
            public List<string> BundleAssetPaths = new List<string>();
        }

        /// <summary>
        /// Đảm bảo Project Settings > Graphics > Shader Stripping bật "BatchRendererGroup Variants = Keep All"
        /// và "Instancing Variants = Keep All" khi dự án dùng HDRP GPU Resident Drawer.
        /// Nếu để StripAll/StripUnused, toàn bộ biến thể DOTS_INSTANCING_ON sẽ bị cắt khỏi .wad khiến các model tĩnh
        /// dùng HDRP/Lit (như tàn tích, cầu đá, đá...) bị tàng hình hoàn toàn trong bản build!
        /// </summary>
        public static bool EnsureGpuResidentDrawerShaderSettings(out string statusMessage)
        {
            statusMessage = string.Empty;
            try
            {
                UnityEngine.Object graphicsSettingsAsset = GraphicsSettings.GetGraphicsSettings();
                if (graphicsSettingsAsset == null)
                    return false;

                var so = new SerializedObject(graphicsSettingsAsset);
                SerializedProperty brgProp = so.FindProperty("m_BrgStripping");
                SerializedProperty instProp = so.FindProperty("m_InstancingStripping");

                const int keepAllValue = (int)BatchRendererGroupStrippingMode.KeepAll; // 2
                bool changed = false;

                if (brgProp != null && brgProp.intValue != keepAllValue)
                {
                    brgProp.intValue = keepAllValue;
                    changed = true;
                }
                if (instProp != null && instProp.intValue != 2)
                {
                    instProp.intValue = 2; // InstancingStrippingMode.KeepAll
                    changed = true;
                }

                if (changed)
                {
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(graphicsSettingsAsset);
                    AssetDatabase.SaveAssets();
                    statusMessage = "Đã tự động chuyển BatchRendererGroup Variants & Instancing Variants sang 'Keep All' để tránh mất model HDRP/Lit (GPU Resident Drawer).";
                    Debug.Log($"[WadBuildPipeline] {statusMessage}");
                }
                return changed;
            }
            catch (Exception ex)
            {
                statusMessage = $"Không thể kiểm tra/cập nhật GraphicsSettings stripping: {ex.Message}";
                Debug.LogWarning($"[WadBuildPipeline] {statusMessage}");
                return false;
            }
        }

        // ═════════════════════════ Public Build APIs ═════════════════════════

        public static WadBuildReport BuildAll(WadBuildConfig config, bool forceRebuildWads = false)
        {
            var sw = Stopwatch.StartNew();
            var combined = new WadBuildReport
            {
                WadRootPath = config != null ? config.GetWadRootFullPath() : string.Empty
            };

            if (config == null)
            {
                combined.ErrorMessage = "WadBuildConfig is null.";
                return combined;
            }

            // 1. Build all .wad packages FIRST while Resources catalogs are at their original paths
            WadBuildReport wadReport = BuildWadPackages(config, onlyPackageIds: null, forceRebuild: forceRebuildWads);
            combined.BuiltPackages.AddRange(wadReport.BuiltPackages);
            combined.ManifestPath = wadReport.ManifestPath;

            if (!wadReport.Succeeded)
            {
                sw.Stop();
                combined.ElapsedSeconds = sw.Elapsed.TotalSeconds;
                combined.Succeeded = false;
                combined.ErrorMessage = wadReport.ErrorMessage;
                return combined;
            }

            // 2. Build thin Client executable
            WadBuildReport clientReport = BuildClientOnly(config);
            combined.ClientBuilt = clientReport.ClientBuilt;
            combined.ClientExePath = clientReport.ClientExePath;
            combined.ClientBuildSizeBytes = clientReport.ClientBuildSizeBytes;
            combined.Succeeded = clientReport.Succeeded;
            combined.ErrorMessage = clientReport.ErrorMessage;

            sw.Stop();
            combined.ElapsedSeconds = sw.Elapsed.TotalSeconds;

            if (combined.Succeeded)
            {
                Debug.Log($"[WadBuildPipeline] === BUILD TOÀN BỘ THÀNH CÔNG ({combined.ElapsedSeconds:F1}s) ===\n" +
                          $"  Client : {combined.ClientExePath} ({FormatBytes(combined.ClientBuildSizeBytes)})\n" +
                          $"  WADs   : {combined.BuiltPackages.Count} gói ({FormatBytes(combined.TotalWadBytes)}) tại {combined.WadRootPath}\n" +
                          $"  Manifest: {combined.ManifestPath}");
            }
            return combined;
        }

        public static WadBuildReport BuildClientOnly(WadBuildConfig config)
        {
            var sw = Stopwatch.StartNew();
            var report = new WadBuildReport();

            if (config == null)
            {
                report.ErrorMessage = "WadBuildConfig is null.";
                return report;
            }

            string[] scenes = CollectValidClientScenes(config);
            if (scenes.Length == 0)
            {
                report.ErrorMessage = "Không có scene Client hợp lệ nào (cần tối thiểu Assets/Scenes/Lobby.unity).";
                Debug.LogError($"[WadBuildPipeline] {report.ErrorMessage}");
                return report;
            }

            if (string.IsNullOrWhiteSpace(config.outputDirectory))
            {
                report.ErrorMessage = "Thư mục đầu ra (outputDirectory) đang trống.";
                return report;
            }

            Directory.CreateDirectory(config.outputDirectory);
            string exePath = config.GetClientExeFullPath();
            report.ClientExePath = exePath;
            report.WadRootPath = config.GetWadRootFullPath();

            var parkedAssets = new List<KeyValuePair<string, string>>();
            bool savedStripEngineCode = PlayerSettings.stripEngineCode;
            bool modifiedStripEngineCode = false;

            try
            {
                // Dọn/khôi phục mọi asset bị kẹt từ lần build trước bị hủy ngang trước khi sync & park lại
                RecoverTemporarilyExcludedAssetsIfNeeded();
                EnsureGpuResidentDrawerShaderSettings(out _);

                if (config.syncChampionCatalogBeforeBuild)
                {
                    ChampionCatalog.EnsureCatalogAsset();
                }

                // Tạm di chuyển ChampionCatalog & BannerRuntimeAssets ra khỏi Assets/Resources
                // để Unity KHÔNG đóng gói toàn bộ prefab tướng & banner vào file Client GameDev_Data!
                if (config.stripCatalogResourcesFromClient)
                {
                    if (!ParkResourcesAssetsForClientBuild(parkedAssets, out string parkError))
                    {
                        report.Succeeded = false;
                        report.ErrorMessage = parkError;
                        Debug.LogError($"[WadBuildPipeline] {parkError}");
                        return report;
                    }
                }

                // Tắt stripEngineCode tạm thời cho bản IL2CPP thin-client để giữ đủ các Unity Engine module
                // (Terrain, Water, MagicaCloth, Audio, Animation...) cho gói World.wad & Champion .wad tải động.
                if (config.disableEngineCodeStrippingForClient && PlayerSettings.stripEngineCode)
                {
                    PlayerSettings.stripEngineCode = false;
                    modifiedStripEngineCode = true;
                }

                BuildOptions buildOptions = ResolveClientBuildOptions(config);
                var playerOptions = new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = exePath,
                    target = config.buildTarget,
                    options = buildOptions
                };

                Debug.Log($"[WadBuildPipeline] Bắt đầu build Thin Client ({scenes.Length} scene: {string.Join(", ", scenes)}) -> {exePath}");
                BuildReport unityReport = BuildPipeline.BuildPlayer(playerOptions);
                BuildSummary summary = unityReport.summary;

                report.ClientBuildSizeBytes = (long)summary.totalSize;
                report.ClientBuilt = summary.result == BuildResult.Succeeded;
                report.Succeeded = report.ClientBuilt;

                if (!report.Succeeded)
                {
                    var errSb = new StringBuilder();
                    errSb.AppendLine($"Build Client thất bại ({summary.result}, {summary.totalErrors} lỗi).");
                    if (unityReport.steps != null)
                    {
                        foreach (var step in unityReport.steps)
                        {
                            foreach (var msg in step.messages)
                            {
                                if (msg.type == LogType.Error || msg.type == LogType.Exception)
                                {
                                    Debug.LogError($"[WadBuildPipeline][ClientError] {msg.content}");
                                    errSb.AppendLine(msg.content);
                                }
                            }
                        }
                    }
                    report.ErrorMessage = errSb.ToString().Trim();
                }
                else
                {
                    WriteServerConfigToOutput(config);
                    Debug.Log($"[WadBuildPipeline] Build Thin Client THÀNH CÔNG! Dung lượng: {FormatBytes(report.ClientBuildSizeBytes)} ({sw.Elapsed.TotalSeconds:F1}s).");
                }
            }
            catch (Exception ex)
            {
                report.Succeeded = false;
                report.ErrorMessage = $"Exception khi build Client: {ex.Message}";
                Debug.LogException(ex);
            }
            finally
            {
                if (modifiedStripEngineCode)
                {
                    PlayerSettings.stripEngineCode = savedStripEngineCode;
                }

                RestoreParkedResourcesAssets(parkedAssets);
                sw.Stop();
                report.ElapsedSeconds = sw.Elapsed.TotalSeconds;
            }

            return report;
        }

        /// <summary>
        /// Builds all enabled .wad packages (or only the specified packageIds for fast incremental single-WAD patching).
        /// </summary>
        public static WadBuildReport BuildWadPackages(
            WadBuildConfig config,
            ISet<string> onlyPackageIds = null,
            bool forceRebuild = false,
            string stagingDirectoryOverride = null)
        {
            var sw = Stopwatch.StartNew();
            var report = new WadBuildReport();

            if (config == null)
            {
                report.ErrorMessage = "WadBuildConfig is null.";
                return report;
            }

            try
            {
                EnsureGpuResidentDrawerShaderSettings(out _);

                if (config.syncChampionCatalogBeforeBuild)
                {
                    ChampionCatalog.EnsureCatalogAsset();
                }

                string wadRootDir = config.GetWadRootFullPath();
                Directory.CreateDirectory(wadRootDir);
                report.WadRootPath = wadRootDir;

                string stagingDir = !string.IsNullOrWhiteSpace(stagingDirectoryOverride)
                    ? Path.GetFullPath(stagingDirectoryOverride)
                    : config.GetStagingCacheDirectory();

                string libraryFull = Path.GetFullPath("Library").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string assetsFull = Path.GetFullPath("Assets").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string normalizedStaging = stagingDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (normalizedStaging.StartsWith(libraryFull, StringComparison.OrdinalIgnoreCase)
                    || normalizedStaging.StartsWith(assetsFull, StringComparison.OrdinalIgnoreCase))
                {
                    report.Succeeded = false;
                    report.ErrorMessage = $"Unity cấm xuất AssetBundle vào thư mục Library/ hoặc Assets/: '{stagingDir}'.";
                    Debug.LogError($"[WadBuildPipeline] {report.ErrorMessage}");
                    return report;
                }

                Directory.CreateDirectory(stagingDir);

                bool isSelectivePatch = onlyPackageIds != null && onlyPackageIds.Count > 0;
                List<PackageBuildSpec> specs = BuildPackageSpecs(config, onlyPackageIds, isSelectivePatch);

                if (specs.Count == 0)
                {
                    report.Succeeded = false;
                    report.ErrorMessage = "Không có gói .wad hợp lệ nào được bật để đóng gói.";
                    return report;
                }

                // Prepare Unity AssetBundleBuild list
                var bundleBuilds = new List<AssetBundleBuild>(specs.Count);
                for (int i = 0; i < specs.Count; i++)
                {
                    PackageBuildSpec spec = specs[i];
                    if (spec.BundleAssetPaths.Count == 0)
                        continue;

                    bundleBuilds.Add(new AssetBundleBuild
                    {
                        assetBundleName = spec.PackageId,
                        assetNames = spec.BundleAssetPaths.ToArray()
                    });
                }

                if (bundleBuilds.Count == 0)
                {
                    report.Succeeded = false;
                    report.ErrorMessage = "Tất cả gói .wad đều rỗng (không tìm thấy asset nguồn).";
                    return report;
                }

                BuildAssetBundleOptions abOptions = ResolveAssetBundleOptions(config, forceRebuild);
                Debug.Log($"[WadBuildPipeline] Đang đóng gói {bundleBuilds.Count} AssetBundle -> staging '{stagingDir}' ({abOptions})...");

                AssetBundleManifest unityManifest = BuildPipeline.BuildAssetBundles(
                    stagingDir,
                    bundleBuilds.ToArray(),
                    abOptions,
                    config.buildTarget);

                if (unityManifest == null)
                {
                    report.Succeeded = false;
                    report.ErrorMessage = "BuildPipeline.BuildAssetBundles trả về null (kiểm tra Console để xem chi tiết lỗi biên dịch asset/shader).";
                    return report;
                }

                // Load existing manifest so selective patches & incremental reuse preserve up-to-date entries
                string manifestPath = Path.Combine(wadRootDir, WadArchiveFormat.DefaultManifestFileName);
                WadManifest previousManifest = File.Exists(manifestPath)
                    ? TryLoadExistingManifest(manifestPath)
                    : null;
                WadManifest wadManifest = isSelectivePatch && previousManifest != null
                    ? previousManifest
                    : new WadManifest();

                wadManifest.schemaVersion = 1;
                wadManifest.buildVersion = string.IsNullOrWhiteSpace(config.buildVersion) ? "1.0.0" : config.buildVersion.Trim();
                wadManifest.unityVersion = Application.unityVersion;
                wadManifest.buildTarget = config.buildTarget.ToString();
                wadManifest.buildTimestampUtc = DateTime.UtcNow.ToString("O");
                wadManifest.wadExtension = config.GetNormalizedExtension();

                WadArchiveFlags extraFlags = config.wadCompression == WadCompressionMode.ChunkBasedLZ4
                    ? WadArchiveFlags.ChunkBasedLZ4
                    : WadArchiveFlags.None;

                for (int i = 0; i < specs.Count; i++)
                {
                    PackageBuildSpec spec = specs[i];
                    string relativeWadPath = config.GetRelativeWadPath(spec.OutputSubfolder, spec.FileBaseName);
                    string finalWadPath = Path.Combine(wadRootDir, relativeWadPath.Replace('/', Path.DirectorySeparatorChar));

                    // In selective patch mode, skip emitting Shared/Common if it was only included as a dependency baseline
                    // AND Common.wad already exists in the output directory.
                    if (!spec.ShouldEmitToOutput && File.Exists(finalWadPath))
                        continue;

                    string stagedBundlePath = Path.Combine(stagingDir, spec.PackageId.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(stagedBundlePath))
                    {
                        report.Succeeded = false;
                        report.ErrorMessage = $"Không tìm thấy AssetBundle đã build tại '{stagedBundlePath}'.";
                        return report;
                    }

                    string[] deps = unityManifest.GetAllDependencies(spec.PackageId) ?? Array.Empty<string>();
                    var depList = new List<string>(deps.Length);
                    for (int d = 0; d < deps.Length; d++)
                    {
                        if (!string.IsNullOrEmpty(deps[d]) && !string.Equals(deps[d], spec.PackageId, StringComparison.OrdinalIgnoreCase))
                            depList.Add(deps[d]);
                    }

                    // Tái sử dụng ngay file .wad đã có trên đĩa nếu không Force Rebuild, bundle staging & file raw không mới hơn,
                    // và header/manifest hiện tại vẫn khớp (tránh chép/hash lại file World.wad ~1GB vô ích).
                    if (!forceRebuild && TryReuseUnchangedWad(finalWadPath, stagedBundlePath, spec, wadManifest.buildVersion, previousManifest, out WadManifestEntry reusedEntry, out int reusedRawCount))
                    {
                        reusedEntry.dependencies = new List<string>(depList);
                        wadManifest.Upsert(reusedEntry);
                        report.BuiltPackages.Add(new BuiltWadPackageInfo
                        {
                            PackageId = spec.PackageId,
                            DisplayName = spec.DisplayName,
                            Category = spec.Category,
                            RelativePath = relativeWadPath,
                            FullPath = finalWadPath,
                            TotalSizeBytes = reusedEntry.fileSizeBytes,
                            BundleSizeBytes = reusedEntry.bundleLength,
                            RawEntryCount = reusedRawCount,
                            Sha256 = reusedEntry.sha256,
                            Dependencies = depList
                        });
                        Debug.Log($"[WadBuildPipeline] Giữ nguyên '{relativeWadPath}' (đã có & không đổi, {FormatBytes(reusedEntry.fileSizeBytes)}).");
                        continue;
                    }

                    List<WadRawEntryInput> rawEntries = BuildRawEntriesForPackage(spec, out string splashEntry, out string iconEntry, out string configEntry, out string damageEntry);

                    var metadata = new WadPackageMetadata
                    {
                        packageId = spec.PackageId,
                        displayName = spec.DisplayName,
                        category = spec.Category.ToString(),
                        version = wadManifest.buildVersion,
                        unityVersion = Application.unityVersion,
                        buildTarget = config.buildTarget.ToString(),
                        buildTimestampUtc = wadManifest.buildTimestampUtc,
                        isSceneBundle = spec.IsSceneBundle,
                        primaryAssetPath = spec.PrimaryAssetPath,
                        secondaryAssetPath = spec.SecondaryAssetPath,
                        scenePath = spec.ScenePath,
                        configAssetPath = spec.ConfigAssetPath,
                        damageAssetPath = spec.DamageAssetPath,
                        splashEntryName = splashEntry,
                        iconEntryName = iconEntry,
                        configEntryName = configEntry,
                        damageEntryName = damageEntry,
                        dependencies = depList,
                        assetPaths = new List<string>(spec.BundleAssetPaths)
                    };

                    WadWriteResult writeResult = WadArchiveFormat.WriteArchive(
                        finalWadPath,
                        metadata,
                        rawEntries,
                        stagedBundlePath,
                        extraFlags);

                    var manifestEntry = new WadManifestEntry
                    {
                        packageId = spec.PackageId,
                        displayName = spec.DisplayName,
                        category = spec.Category.ToString(),
                        relativePath = relativeWadPath,
                        version = metadata.version,
                        fileSizeBytes = writeResult.TotalFileSize,
                        bundleOffset = writeResult.Header.BundleOffset,
                        bundleLength = writeResult.Header.BundleLength,
                        payloadHash64 = writeResult.Header.PayloadHash64,
                        sha256 = writeResult.Sha256Hex,
                        isSceneBundle = spec.IsSceneBundle,
                        primaryAssetPath = spec.PrimaryAssetPath,
                        secondaryAssetPath = spec.SecondaryAssetPath,
                        scenePath = spec.ScenePath,
                        dependencies = new List<string>(depList)
                    };
                    wadManifest.Upsert(manifestEntry);

                    report.BuiltPackages.Add(new BuiltWadPackageInfo
                    {
                        PackageId = spec.PackageId,
                        DisplayName = spec.DisplayName,
                        Category = spec.Category,
                        RelativePath = relativeWadPath,
                        FullPath = finalWadPath,
                        TotalSizeBytes = writeResult.TotalFileSize,
                        BundleSizeBytes = writeResult.Header.BundleLength,
                        RawEntryCount = rawEntries.Count,
                        Sha256 = writeResult.Sha256Hex,
                        Dependencies = depList
                    });

                    Debug.Log($"[WadBuildPipeline] Đã tạo '{relativeWadPath}' ({FormatBytes(writeResult.TotalFileSize)}, rawEntries={rawEntries.Count}, deps=[{string.Join(", ", depList)}]).");
                }

                string manifestJson = JsonUtility.ToJson(wadManifest, prettyPrint: true);
                File.WriteAllText(manifestPath, manifestJson, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

                WriteServerConfigToOutput(config);

                report.ManifestPath = manifestPath;
                report.Succeeded = true;
            }
            catch (Exception ex)
            {
                report.Succeeded = false;
                report.ErrorMessage = $"Exception khi đóng gói .wad: {ex.Message}";
                Debug.LogException(ex);
            }
            finally
            {
                sw.Stop();
                report.ElapsedSeconds = sw.Elapsed.TotalSeconds;
            }

            return report;
        }

        public static string WriteServerConfigToOutput(WadBuildConfig config)
        {
            if (config == null || string.IsNullOrWhiteSpace(config.outputDirectory))
                return string.Empty;

            string serverUrl = string.IsNullOrWhiteSpace(config.serverBaseUrl)
                ? GameServerConfig.DefaultServerUrl
                : config.serverBaseUrl;
            GameServerConfig.WriteConfigFile(
                config.outputDirectory,
                serverUrl,
                config.buildVersion,
                config.autoUpdateEnabled);

            string writtenPath = Path.Combine(config.outputDirectory, GameServerConfig.ConfigFileName);
            Debug.Log($"[WadBuildPipeline] Đã ghi cấu hình Dedicated Server -> '{writtenPath}' ({GameServerConfig.NormalizeBaseUrl(serverUrl)}).");
            return writtenPath;
        }

        public static WadFolderVerificationSummary VerifyBuildDirectory(string wadRootDir)
        {
            var summary = new WadFolderVerificationSummary();
            if (string.IsNullOrWhiteSpace(wadRootDir) || !Directory.Exists(wadRootDir))
            {
                summary.AllValid = false;
                summary.Details.Add($"[FAIL] Thư mục WAD không tồn tại: '{wadRootDir}'");
                return summary;
            }

            string manifestPath = Path.Combine(wadRootDir, WadArchiveFormat.DefaultManifestFileName);
            summary.ManifestPath = manifestPath;

            var expectedShaByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(manifestPath))
            {
                try
                {
                    WadManifest manifest = JsonUtility.FromJson<WadManifest>(File.ReadAllText(manifestPath, Encoding.UTF8));
                    if (manifest != null && manifest.packages != null)
                    {
                        for (int i = 0; i < manifest.packages.Count; i++)
                        {
                            WadManifestEntry e = manifest.packages[i];
                            if (e == null || string.IsNullOrEmpty(e.relativePath)) continue;
                            string full = Path.GetFullPath(Path.Combine(wadRootDir, e.relativePath.Replace('/', Path.DirectorySeparatorChar)));
                            expectedShaByPath[full] = e.sha256;
                            if (!File.Exists(full))
                            {
                                summary.TotalChecked++;
                                summary.FailedCount++;
                                summary.Details.Add($"[FAIL] Thiếu file theo manifest: {e.relativePath}");
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    summary.FailedCount++;
                    summary.Details.Add($"[FAIL] Lỗi đọc wad_manifest.json: {ex.Message}");
                }
            }
            else
            {
                summary.Details.Add("[WARN] Không tìm thấy wad_manifest.json, chỉ kiểm tra trực tiếp từng file .wad.");
            }

            string[] files = Directory.GetFiles(wadRootDir, "*.wad*", SearchOption.AllDirectories);
            for (int i = 0; i < files.Length; i++)
            {
                string f = files[i];
                if (f.EndsWith(".manifest", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    continue;

                string full = Path.GetFullPath(f);
                expectedShaByPath.TryGetValue(full, out string expectedSha);
                WadVerificationResult vr = WadArchiveFormat.VerifyArchive(full, expectedSha);
                summary.TotalChecked++;

                string rel = full.Substring(Path.GetFullPath(wadRootDir).Length).TrimStart(Path.DirectorySeparatorChar, '/');
                if (vr.IsValid && vr.AssetBundleSignatureValid)
                {
                    summary.PassedCount++;
                    summary.Details.Add($"[PASS] {rel} | pkg={vr.Metadata.packageId} | ver={vr.Metadata.version} | raw={vr.TocEntries.Count} | bundle={FormatBytes((long)vr.Header.BundleLength)} | UnityFS=OK");
                }
                else
                {
                    summary.FailedCount++;
                    string reason = !vr.IsValid ? vr.ErrorMessage : "Chữ ký AssetBundle (UnityFS) tại BundleOffset không hợp lệ.";
                    summary.Details.Add($"[FAIL] {rel}: {reason}");
                }
            }

            summary.AllValid = summary.FailedCount == 0 && summary.TotalChecked > 0;
            return summary;
        }

        // ═════════════════════════ Batchmode / CLI Entry Points ═════════════════════════

        public static void BuildAllBatchmode()
        {
            WadBuildConfig config = CreateBatchmodeConfigCopy();
            WadBuildReport report = BuildAll(config, forceRebuildWads: HasCliFlag("-wadForce"));
            ExitIfBatchMode(report.Succeeded ? 0 : 1);
        }

        public static void BuildClientOnlyBatchmode()
        {
            WadBuildConfig config = CreateBatchmodeConfigCopy();
            WadBuildReport report = BuildClientOnly(config);
            ExitIfBatchMode(report.Succeeded ? 0 : 1);
        }

        public static void BuildAllWadsBatchmode()
        {
            WadBuildConfig config = CreateBatchmodeConfigCopy();
            WadBuildReport report = BuildWadPackages(config, onlyPackageIds: null, forceRebuild: HasCliFlag("-wadForce"));
            ExitIfBatchMode(report.Succeeded ? 0 : 1);
        }

        public static void BuildSelectedWadsBatchmode()
        {
            WadBuildConfig config = CreateBatchmodeConfigCopy();
            string onlyArg = GetCliArgValue("-wadOnly");
            var filter = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(onlyArg))
            {
                string[] parts = onlyArg.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                    filter.Add(parts[i].Trim());
            }

            WadBuildReport report = BuildWadPackages(config, filter.Count > 0 ? filter : null, forceRebuild: HasCliFlag("-wadForce"));
            ExitIfBatchMode(report.Succeeded ? 0 : 1);
        }

        private static WadBuildConfig CreateBatchmodeConfigCopy()
        {
            WadBuildConfig baseConfig = WadBuildConfig.LoadOrCreate();
            WadBuildConfig runtimeCopy = UnityEngine.Object.Instantiate(baseConfig);

            string outOverride = GetCliArgValue("-wadOutput");
            if (!string.IsNullOrWhiteSpace(outOverride))
                runtimeCopy.outputDirectory = outOverride;

            string verOverride = GetCliArgValue("-wadVersion");
            if (!string.IsNullOrWhiteSpace(verOverride))
                runtimeCopy.buildVersion = verOverride;

            string extOverride = GetCliArgValue("-wadExt");
            if (!string.IsNullOrWhiteSpace(extOverride))
                runtimeCopy.wadFileExtension = extOverride;

            return runtimeCopy;
        }

        private static void ExitIfBatchMode(int exitCode)
        {
            if (Application.isBatchMode)
                EditorApplication.Exit(exitCode);
        }

        private static bool HasCliFlag(string flag)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string GetCliArgValue(string argName)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], argName, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return null;
        }

        // ═════════════════════════ Internal Helpers ═════════════════════════

        private static List<PackageBuildSpec> BuildPackageSpecs(
            WadBuildConfig config,
            ISet<string> onlyFilter,
            bool isSelectivePatch)
        {
            var specs = new List<PackageBuildSpec>();

            bool MatchesFilter(string packageId, string displayName)
            {
                if (!isSelectivePatch) return true;
                return onlyFilter.Contains(packageId) || onlyFilter.Contains(displayName);
            }

            // 1. Shared / Common package (always included in AssetBundleBuild list when enabled so dependencies deduplicate cleanly)
            if (config.sharedPackage != null && config.sharedPackage.enabled)
            {
                var sharedSpec = new PackageBuildSpec
                {
                    PackageId = string.IsNullOrWhiteSpace(config.sharedPackage.packageId) ? "shared/common" : config.sharedPackage.packageId.Trim().ToLowerInvariant(),
                    DisplayName = string.IsNullOrWhiteSpace(config.sharedPackage.displayName) ? "Common" : config.sharedPackage.displayName.Trim(),
                    Category = WadPackageCategory.Shared,
                    OutputSubfolder = config.sharedPackage.outputSubfolder,
                    FileBaseName = string.IsNullOrWhiteSpace(config.sharedPackage.fileName) ? "Common" : config.sharedPackage.fileName.Trim(),
                    IsSceneBundle = false
                };
                sharedSpec.ShouldEmitToOutput = MatchesFilter(sharedSpec.PackageId, sharedSpec.DisplayName);

                var dedup = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (config.sharedPackage.assetPaths != null)
                {
                    for (int i = 0; i < config.sharedPackage.assetPaths.Count; i++)
                    {
                        string p = NormalizeAssetPath(config.sharedPackage.assetPaths[i]);
                        if (WadBuildConfig.AssetExists(p) && !p.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) && dedup.Add(p))
                            sharedSpec.BundleAssetPaths.Add(p);
                    }
                }
                if (sharedSpec.BundleAssetPaths.Count > 0)
                    specs.Add(sharedSpec);
            }

            // 2. Map packages (Scene AssetBundles)
            if (config.mapPackages != null)
            {
                for (int i = 0; i < config.mapPackages.Count; i++)
                {
                    MapPackageConfig map = config.mapPackages[i];
                    if (map == null || !map.enabled) continue;

                    string scenePath = NormalizeAssetPath(map.scenePath);
                    if (!WadBuildConfig.AssetExists(scenePath) || !scenePath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                    {
                        Debug.LogWarning($"[WadBuildPipeline] Bỏ qua Map '{map.mapName}' vì scene không tồn tại: '{map.scenePath}'.");
                        continue;
                    }

                    string pkgId = map.PackageId;
                    if (!MatchesFilter(pkgId, map.mapName))
                        continue;

                    specs.Add(new PackageBuildSpec
                    {
                        PackageId = pkgId,
                        DisplayName = map.mapName,
                        Category = WadPackageCategory.Map,
                        OutputSubfolder = string.IsNullOrWhiteSpace(map.outputSubfolder) ? "Maps" : map.outputSubfolder,
                        FileBaseName = map.mapName,
                        IsSceneBundle = true,
                        ShouldEmitToOutput = true,
                        ScenePath = scenePath,
                        BundleAssetPaths = new List<string> { scenePath }
                    });
                }
            }

            // 3. Champion packages (Regular AssetBundles + Fast Raw TOC entries for Splash/Icon/Config/Damage)
            if (config.championPackages != null)
            {
                for (int i = 0; i < config.championPackages.Count; i++)
                {
                    ChampionPackageConfig champ = config.championPackages[i];
                    if (champ == null || !champ.enabled || string.IsNullOrWhiteSpace(champ.heroId))
                        continue;

                    string pkgId = champ.PackageId;
                    if (!MatchesFilter(pkgId, champ.heroId))
                        continue;

                    var spec = new PackageBuildSpec
                    {
                        PackageId = pkgId,
                        DisplayName = champ.heroId.Trim(),
                        Category = WadPackageCategory.Champion,
                        OutputSubfolder = string.IsNullOrWhiteSpace(champ.outputSubfolder) ? "Champions" : champ.outputSubfolder,
                        FileBaseName = champ.heroId.Trim(),
                        IsSceneBundle = false,
                        ShouldEmitToOutput = true,
                        PrimaryAssetPath = NormalizeAssetPath(champ.primaryPrefabPath),
                        SecondaryAssetPath = NormalizeAssetPath(champ.secondaryFormPrefabPath),
                        ConfigAssetPath = NormalizeAssetPath(champ.configJsonPath),
                        DamageAssetPath = NormalizeAssetPath(champ.damageJsonPath),
                        SplashSourcePath = NormalizeAssetPath(champ.splashArtPath),
                        IconSourcePath = NormalizeAssetPath(champ.iconPath)
                    };

                    var dedup = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    void AddIfValid(string path)
                    {
                        string n = NormalizeAssetPath(path);
                        if (WadBuildConfig.AssetExists(n) && !n.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) && !n.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && dedup.Add(n))
                            spec.BundleAssetPaths.Add(n);
                    }

                    AddIfValid(spec.PrimaryAssetPath);
                    AddIfValid(spec.SecondaryAssetPath);
                    AddIfValid(spec.ConfigAssetPath);
                    AddIfValid(spec.DamageAssetPath);
                    if (champ.extraAssetPaths != null)
                    {
                        for (int e = 0; e < champ.extraAssetPaths.Count; e++)
                            AddIfValid(champ.extraAssetPaths[e]);
                    }

                    if (spec.BundleAssetPaths.Count == 0)
                    {
                        Debug.LogWarning($"[WadBuildPipeline] Bỏ qua tướng '{champ.heroId}' vì không có prefab/asset hợp lệ.");
                        continue;
                    }

                    specs.Add(spec);
                }
            }

            // 4. Custom packages
            if (config.customPackages != null)
            {
                for (int i = 0; i < config.customPackages.Count; i++)
                {
                    CustomPackageConfig custom = config.customPackages[i];
                    if (custom == null || !custom.enabled || string.IsNullOrWhiteSpace(custom.displayName))
                        continue;

                    string pkgId = custom.PackageId;
                    if (!MatchesFilter(pkgId, custom.displayName))
                        continue;

                    var assetList = CollectCustomPackageAssets(custom, out bool isSceneOnly);
                    if (assetList.Count == 0)
                    {
                        Debug.LogWarning($"[WadBuildPipeline] Bỏ qua gói tùy chỉnh '{custom.displayName}' vì không tìm thấy asset.");
                        continue;
                    }

                    specs.Add(new PackageBuildSpec
                    {
                        PackageId = pkgId,
                        DisplayName = custom.displayName.Trim(),
                        Category = WadPackageCategory.Custom,
                        OutputSubfolder = string.IsNullOrWhiteSpace(custom.outputSubfolder) ? "Custom" : custom.outputSubfolder,
                        FileBaseName = custom.displayName.Trim(),
                        IsSceneBundle = isSceneOnly,
                        ShouldEmitToOutput = true,
                        ScenePath = isSceneOnly ? assetList[0] : string.Empty,
                        PrimaryAssetPath = !isSceneOnly ? assetList[0] : string.Empty,
                        BundleAssetPaths = assetList
                    });
                }
            }

            return specs;
        }

        private static List<string> CollectCustomPackageAssets(CustomPackageConfig custom, out bool isSceneOnly)
        {
            var regular = new List<string>();
            var scenes = new List<string>();
            var dedup = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void ConsiderPath(string rawPath)
            {
                string p = NormalizeAssetPath(rawPath);
                if (!WadBuildConfig.AssetExists(p) || AssetDatabase.IsValidFolder(p))
                    return;
                if (p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                    || p.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase)
                    || p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    return;
                if (!dedup.Add(p))
                    return;

                if (p.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                    scenes.Add(p);
                else
                    regular.Add(p);
            }

            if (!string.IsNullOrWhiteSpace(custom.sourceFolderPath))
            {
                string folder = NormalizeAssetPath(custom.sourceFolderPath);
                if (AssetDatabase.IsValidFolder(folder))
                {
                    string[] guids = AssetDatabase.FindAssets("", new[] { folder });
                    for (int i = 0; i < guids.Length; i++)
                        ConsiderPath(AssetDatabase.GUIDToAssetPath(guids[i]));
                }
            }

            if (custom.explicitAssetPaths != null)
            {
                for (int i = 0; i < custom.explicitAssetPaths.Count; i++)
                    ConsiderPath(custom.explicitAssetPaths[i]);
            }

            if (scenes.Count > 0 && regular.Count == 0)
            {
                isSceneOnly = true;
                return scenes;
            }

            if (scenes.Count > 0 && regular.Count > 0)
            {
                Debug.LogWarning($"[WadBuildPipeline] Gói tùy chỉnh '{custom.displayName}' chứa cả scene (.unity) và asset thường. Unity không cho phép trộn chung 1 AssetBundle -> bỏ qua scene, chỉ đóng gói asset thường.");
            }
            isSceneOnly = false;
            return regular;
        }

        private static List<WadRawEntryInput> BuildRawEntriesForPackage(
            PackageBuildSpec spec,
            out string splashEntry,
            out string iconEntry,
            out string configEntry,
            out string damageEntry)
        {
            splashEntry = string.Empty;
            iconEntry = string.Empty;
            configEntry = string.Empty;
            damageEntry = string.Empty;

            var entries = new List<WadRawEntryInput>();
            if (spec.Category != WadPackageCategory.Champion)
                return entries;

            byte[] splashBytes = ReadImageBytesForRawEntry(spec.SplashSourcePath);
            if (splashBytes != null && splashBytes.Length > 0)
            {
                splashEntry = "splash";
                entries.Add(new WadRawEntryInput(splashEntry, splashBytes));
            }

            byte[] iconBytes = ReadImageBytesForRawEntry(spec.IconSourcePath);
            if (iconBytes != null && iconBytes.Length > 0)
            {
                iconEntry = "icon";
                entries.Add(new WadRawEntryInput(iconEntry, iconBytes));
            }

            byte[] cfgBytes = ReadRawFileBytes(spec.ConfigAssetPath);
            if (cfgBytes != null && cfgBytes.Length > 0)
            {
                configEntry = "config";
                entries.Add(new WadRawEntryInput(configEntry, cfgBytes));
            }

            byte[] dmgBytes = ReadRawFileBytes(spec.DamageAssetPath);
            if (dmgBytes != null && dmgBytes.Length > 0)
            {
                damageEntry = "damage";
                entries.Add(new WadRawEntryInput(damageEntry, dmgBytes));
            }

            return entries;
        }

        private static byte[] ReadRawFileBytes(string assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath))
                return null;
            string full = Path.GetFullPath(assetPath);
            return File.Exists(full) ? File.ReadAllBytes(full) : null;
        }

        private static byte[] ReadImageBytesForRawEntry(string assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath))
                return null;

            string full = Path.GetFullPath(assetPath);
            if (!File.Exists(full))
                return null;

            string ext = Path.GetExtension(full);
            if (string.Equals(ext, ".png", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".jpg", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".jpeg", StringComparison.OrdinalIgnoreCase))
            {
                return File.ReadAllBytes(full);
            }

            // Convert non-PNG/JPG source textures (e.g. TGA/PSD) to PNG bytes via Texture2D
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            if (tex != null)
            {
                try
                {
                    if (tex.isReadable)
                        return tex.EncodeToPNG();

                    RenderTexture rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32);
                    RenderTexture prev = RenderTexture.active;
                    try
                    {
                        Graphics.Blit(tex, rt);
                        RenderTexture.active = rt;
                        var readable = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false);
                        readable.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
                        readable.Apply();
                        byte[] png = readable.EncodeToPNG();
                        UnityEngine.Object.DestroyImmediate(readable);
                        return png;
                    }
                    finally
                    {
                        RenderTexture.active = prev;
                        RenderTexture.ReleaseTemporary(rt);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[WadBuildPipeline] Không thể chuyển ảnh '{assetPath}' sang PNG: {ex.Message}");
                }
            }

            return null;
        }

        private static bool TryReuseUnchangedWad(
            string finalWadPath,
            string stagedBundlePath,
            PackageBuildSpec spec,
            string targetVersion,
            WadManifest previousManifest,
            out WadManifestEntry reusedEntry,
            out int rawEntryCount)
        {
            reusedEntry = null;
            rawEntryCount = 0;

            if (previousManifest == null || !File.Exists(finalWadPath) || !File.Exists(stagedBundlePath))
                return false;

            WadManifestEntry prev = previousManifest.FindByPackageId(spec.PackageId);
            if (prev == null || string.IsNullOrEmpty(prev.sha256))
                return false;

            if (!string.Equals(prev.version, targetVersion, StringComparison.OrdinalIgnoreCase))
                return false;

            var wadFi = new FileInfo(finalWadPath);
            var stagedFi = new FileInfo(stagedBundlePath);
            if (wadFi.Length != prev.fileSizeBytes || (ulong)stagedFi.Length != prev.bundleLength)
                return false;

            // Nếu AssetBundle staging mới hơn file .wad thì phải đóng gói lại
            if (stagedFi.LastWriteTimeUtc > wadFi.LastWriteTimeUtc)
                return false;

            // Kiểm tra các file raw TOC (splash/icon/config/damage) có bị sửa mới hơn .wad không
            string[] rawSources = { spec.SplashSourcePath, spec.IconSourcePath, spec.ConfigAssetPath, spec.DamageAssetPath };
            for (int i = 0; i < rawSources.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(rawSources[i])) continue;
                string fullSrc = Path.GetFullPath(rawSources[i]);
                if (File.Exists(fullSrc) && File.GetLastWriteTimeUtc(fullSrc) > wadFi.LastWriteTimeUtc)
                    return false;
            }

            if (!WadArchiveFormat.TryReadHeader(finalWadPath, out WadFileHeader header, out _))
                return false;

            if (header.BundleOffset != prev.bundleOffset
                || header.BundleLength != prev.bundleLength
                || header.PayloadHash64 != prev.payloadHash64)
            {
                return false;
            }

            rawEntryCount = (int)header.TocEntryCount;
            reusedEntry = prev;
            return true;
        }

        private static bool ParkResourcesAssetsForClientBuild(List<KeyValuePair<string, string>> parkedAssets, out string error)
        {
            error = string.Empty;
            bool anyToMove = false;
            for (int i = 0; i < ResourcesAssetsToStripDuringClientBuild.Length; i++)
            {
                if (WadBuildConfig.AssetExists(ResourcesAssetsToStripDuringClientBuild[i]))
                {
                    anyToMove = true;
                    break;
                }
            }
            if (!anyToMove) return true;

            if (!AssetDatabase.IsValidFolder(TempExcludedFolder))
                AssetDatabase.CreateFolder("Assets", Path.GetFileName(TempExcludedFolder));

            for (int i = 0; i < ResourcesAssetsToStripDuringClientBuild.Length; i++)
            {
                string src = ResourcesAssetsToStripDuringClientBuild[i];
                if (!WadBuildConfig.AssetExists(src)) continue;

                string dst = $"{TempExcludedFolder}/{Path.GetFileName(src)}";
                if (WadBuildConfig.AssetExists(dst))
                {
                    AssetDatabase.DeleteAsset(dst);
                }

                string err = AssetDatabase.MoveAsset(src, dst);
                if (string.IsNullOrEmpty(err))
                {
                    parkedAssets.Add(new KeyValuePair<string, string>(src, dst));
                }
                else
                {
                    error = $"Không thể tạm tách '{src}' ra khỏi Assets/Resources trước khi build Client: {err}";
                    return false;
                }
            }

            if (parkedAssets.Count > 0)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            return true;
        }

        private static void RestoreParkedResourcesAssets(List<KeyValuePair<string, string>> parkedAssets)
        {
            if (parkedAssets == null || parkedAssets.Count == 0)
                return;

            for (int i = 0; i < parkedAssets.Count; i++)
            {
                string original = parkedAssets[i].Key;
                string parked = parkedAssets[i].Value;
                if (WadBuildConfig.AssetExists(parked))
                {
                    string err = AssetDatabase.MoveAsset(parked, original);
                    if (!string.IsNullOrEmpty(err))
                        Debug.LogError($"[WadBuildPipeline] Lỗi khôi phục '{parked}' -> '{original}': {err}");
                }
            }

            TryDeleteEmptyTempExcludedFolder();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        private static void TryDeleteEmptyTempExcludedFolder()
        {
            if (!AssetDatabase.IsValidFolder(TempExcludedFolder))
                return;

            string[] remaining = AssetDatabase.FindAssets("", new[] { TempExcludedFolder });
            if (remaining == null || remaining.Length == 0)
            {
                AssetDatabase.DeleteAsset(TempExcludedFolder);
            }
        }

        private static string[] CollectValidClientScenes(WadBuildConfig config)
        {
            var result = new List<string>();
            if (config.clientScenes != null)
            {
                for (int i = 0; i < config.clientScenes.Count; i++)
                {
                    string s = NormalizeAssetPath(config.clientScenes[i]);
                    if (WadBuildConfig.AssetExists(s) && s.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                        result.Add(s);
                }
            }
            return result.ToArray();
        }

        private static BuildOptions ResolveClientBuildOptions(WadBuildConfig config)
        {
            BuildOptions opts = BuildOptions.None;
            switch (config.clientCompression)
            {
                case ClientCompressionMode.LZ4HC:
                    opts |= BuildOptions.CompressWithLz4HC;
                    break;
                case ClientCompressionMode.LZ4:
                    opts |= BuildOptions.CompressWithLz4;
                    break;
            }
            if (config.developmentBuild)
                opts |= BuildOptions.Development;
            return opts;
        }

        private static BuildAssetBundleOptions ResolveAssetBundleOptions(WadBuildConfig config, bool forceRebuild)
        {
            BuildAssetBundleOptions opts = BuildAssetBundleOptions.StrictMode;
            switch (config.wadCompression)
            {
                case WadCompressionMode.ChunkBasedLZ4:
                    opts |= BuildAssetBundleOptions.ChunkBasedCompression;
                    break;
                case WadCompressionMode.Uncompressed:
                    opts |= BuildAssetBundleOptions.UncompressedAssetBundle;
                    break;
                case WadCompressionMode.LZMA:
                    // Default Unity AssetBundle compression is LZMA
                    break;
            }
            if (forceRebuild)
                opts |= BuildAssetBundleOptions.ForceRebuildAssetBundle;
            return opts;
        }

        private static WadManifest TryLoadExistingManifest(string manifestPath)
        {
            try
            {
                WadManifest loaded = JsonUtility.FromJson<WadManifest>(File.ReadAllText(manifestPath, Encoding.UTF8));
                return loaded ?? new WadManifest();
            }
            catch
            {
                return new WadManifest();
            }
        }

        private static string NormalizeAssetPath(string path)
        {
            return string.IsNullOrWhiteSpace(path) ? string.Empty : path.Trim().Replace('\\', '/');
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) return "0 B";
            const double kb = 1024.0;
            const double mb = kb * 1024.0;
            const double gb = mb * 1024.0;

            if (bytes >= gb) return $"{bytes / gb:F2} GB";
            if (bytes >= mb) return $"{bytes / mb:F2} MB";
            if (bytes >= kb) return $"{bytes / kb:F1} KB";
            return $"{bytes} B";
        }
    }
}
