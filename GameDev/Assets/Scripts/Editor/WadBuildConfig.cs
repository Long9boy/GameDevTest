using System;
using System.Collections.Generic;
using System.IO;
using Game.Wad;
using UnityEditor;
using UnityEngine;

namespace Game.Wad.Editor
{
    public enum ClientCompressionMode
    {
        LZ4HC = 0,
        LZ4 = 1,
        None = 2
    }

    public enum WadCompressionMode
    {
        ChunkBasedLZ4 = 0,
        LZMA = 1,
        Uncompressed = 2
    }

    [Serializable]
    public class SharedPackageConfig
    {
        public bool enabled = true;
        public string packageId = "shared/common";
        public string displayName = "Common";
        public string outputSubfolder = "Shared";
        public string fileName = "Common";
        public List<string> assetPaths = new List<string>();
    }

    [Serializable]
    public class MapPackageConfig
    {
        public bool enabled = true;
        public string mapName = "World";
        public string outputSubfolder = "Maps";
        public string scenePath = "Assets/Scenes/World.unity";

        public string PackageId => $"maps/{(string.IsNullOrWhiteSpace(mapName) ? "unknown" : mapName.Trim().ToLowerInvariant())}";
    }

    [Serializable]
    public class ChampionPackageConfig
    {
        public bool enabled = true;
        public string heroId = string.Empty;
        public string outputSubfolder = "Champions";
        public string primaryPrefabPath = string.Empty;
        public string secondaryFormPrefabPath = string.Empty;
        public string splashArtPath = string.Empty;
        public string iconPath = string.Empty;
        public string configJsonPath = string.Empty;
        public string damageJsonPath = string.Empty;
        public List<string> extraAssetPaths = new List<string>();

        public string PackageId => $"champions/{(string.IsNullOrWhiteSpace(heroId) ? "unknown" : heroId.Trim().ToLowerInvariant())}";
    }

    [Serializable]
    public class CustomPackageConfig
    {
        public bool enabled = true;
        public string displayName = "Extra";
        public string outputSubfolder = "Custom";
        public string sourceFolderPath = string.Empty;
        public List<string> explicitAssetPaths = new List<string>();

        public string PackageId
        {
            get
            {
                string sub = string.IsNullOrWhiteSpace(outputSubfolder) ? "custom" : outputSubfolder.Trim().Replace('\\', '/').Trim('/').ToLowerInvariant();
                string name = string.IsNullOrWhiteSpace(displayName) ? "extra" : displayName.Trim().ToLowerInvariant();
                return $"{sub}/{name}";
            }
        }
    }

    /// <summary>
    /// Cấu hình lưu trữ cho công cụ build game kiểu Liên Minh Huyền Thoại (Client nhẹ + thư mục DATA/FINAL chứa các gói .wad).
    /// </summary>
    [CreateAssetMenu(fileName = "WadBuildConfig", menuName = "Game/WAD Build Config")]
    public class WadBuildConfig : ScriptableObject
    {
        public const string DefaultAssetPath = "Assets/Settings/WadBuildConfig.asset";

        [Header("Đầu ra Client & Thư mục .wad")]
        public string outputDirectory = @"C:\Users\ACER\Documents\GameDev_Build";
        public string executableName = "GameDev.exe";
        public string wadRootRelativePath = WadArchiveFormat.DefaultWadRootRelativePath;
        public string wadFileExtension = WadArchiveFormat.DefaultWadExtension;
        public string buildVersion = "1.0.0";
        public BuildTarget buildTarget = BuildTarget.StandaloneWindows64;

        [Header("Tùy chọn Nén & Tối ưu Client")]
        public ClientCompressionMode clientCompression = ClientCompressionMode.LZ4HC;
        public WadCompressionMode wadCompression = WadCompressionMode.ChunkBasedLZ4;
        public bool developmentBuild = false;
        public bool stripCatalogResourcesFromClient = true;
        public bool disableEngineCodeStrippingForClient = true;
        public bool syncChampionCatalogBeforeBuild = true;

        [Header("Dedicated Server & Auto-Update (LoL-Style)")]
        public string serverBaseUrl = "https://long9boy.expsolution.io";
        public bool autoUpdateEnabled = true;
        public string sshHostAlias = "lily";
        public string remotePatchDir = "/opt/gamedev-server/patches/current";
        public string patchAdminToken = "gamedev-patch-admin";
        public string releaseNotes = "Cap nhat noi dung game moi nhat.";

        [Header("Scene đóng gói trong Client (mặc định chỉ Lobby)")]
        public List<string> clientScenes = new List<string>
        {
            "Assets/Scenes/Lobby.unity"
        };

        [Header("Gói Tài nguyên Dùng chung (DATA/FINAL/Shared/Common.wad)")]
        public SharedPackageConfig sharedPackage = new SharedPackageConfig();

        [Header("Gói Bản đồ (DATA/FINAL/Maps/<Map>.wad)")]
        public List<MapPackageConfig> mapPackages = new List<MapPackageConfig>();

        [Header("Gói Tướng (DATA/FINAL/Champions/<Hero>.wad)")]
        public List<ChampionPackageConfig> championPackages = new List<ChampionPackageConfig>();

        [Header("Gói Tùy chỉnh (Skins / Audio / Custom .wad)")]
        public List<CustomPackageConfig> customPackages = new List<CustomPackageConfig>();

        public string GetNormalizedExtension()
        {
            string ext = string.IsNullOrWhiteSpace(wadFileExtension) ? ".wad" : wadFileExtension.Trim();
            if (!ext.StartsWith(".", StringComparison.Ordinal))
                ext = "." + ext;
            return ext;
        }

        public string FormatWadFileName(string baseName)
        {
            string clean = string.IsNullOrWhiteSpace(baseName) ? "Package" : baseName.Trim();
            string ext = GetNormalizedExtension();
            if (clean.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                return clean;
            return clean + ext;
        }

        public string GetClientExeFullPath()
        {
            string exe = string.IsNullOrWhiteSpace(executableName) ? "GameDev.exe" : executableName.Trim();
            if (buildTarget == BuildTarget.StandaloneWindows || buildTarget == BuildTarget.StandaloneWindows64)
            {
                if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    exe += ".exe";
            }
            return Path.Combine(outputDirectory, exe);
        }

        public string GetWadRootFullPath()
        {
            string rel = string.IsNullOrWhiteSpace(wadRootRelativePath)
                ? WadArchiveFormat.DefaultWadRootRelativePath
                : wadRootRelativePath.Trim();
            return Path.Combine(outputDirectory, rel.Replace('/', Path.DirectorySeparatorChar));
        }

        public string GetStagingCacheDirectory()
        {
            // Unity 6 forbids BuildPipeline.BuildAssetBundles outputting inside Library/ or Assets/.
            // Keep persistent incremental AssetBundle cache at project root: <ProjectRoot>/WadBuildCache/<Target>.
            return Path.GetFullPath(Path.Combine("WadBuildCache", buildTarget.ToString()));
        }

        public string GetRelativeWadPath(string subfolder, string baseName)
        {
            string fileName = FormatWadFileName(baseName);
            if (string.IsNullOrWhiteSpace(subfolder))
                return fileName;
            string cleanSub = subfolder.Trim().Replace('\\', '/').Trim('/');
            return $"{cleanSub}/{fileName}";
        }

        public static WadBuildConfig LoadOrCreate()
        {
            WadBuildConfig config = AssetDatabase.LoadAssetAtPath<WadBuildConfig>(DefaultAssetPath);
            if (config != null)
            {
                config.EnsureServerDefaults();
                return config;
            }

            EnsureAssetFolder("Assets/Settings");
            config = CreateInstance<WadBuildConfig>();
            config.PopulateProjectDefaults();
            config.EnsureServerDefaults();
            AssetDatabase.CreateAsset(config, DefaultAssetPath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[WadBuildConfig] Đã tạo cấu hình mặc định tại '{DefaultAssetPath}'.");
            return config;
        }

        public void EnsureServerDefaults()
        {
            if (string.IsNullOrWhiteSpace(serverBaseUrl))
                serverBaseUrl = "https://long9boy.expsolution.io";
            if (string.IsNullOrWhiteSpace(sshHostAlias))
                sshHostAlias = "lily";
            if (string.IsNullOrWhiteSpace(remotePatchDir))
                remotePatchDir = "/opt/gamedev-server/patches/current";
            if (string.IsNullOrWhiteSpace(patchAdminToken))
                patchAdminToken = "gamedev-patch-admin";
            if (string.IsNullOrWhiteSpace(releaseNotes))
                releaseNotes = "Cap nhat noi dung game moi nhat.";
        }

        public void PopulateProjectDefaults()
        {
            if (clientScenes == null || clientScenes.Count == 0)
            {
                clientScenes = new List<string> { "Assets/Scenes/Lobby.unity" };
            }

            PopulateDefaultSharedAssets();
            RefreshMapsFromProject(preserveExistingSelection: false);
            RefreshChampionsFromProject(preserveExistingSelection: false);
        }

        public void PopulateDefaultSharedAssets()
        {
            if (sharedPackage == null)
                sharedPackage = new SharedPackageConfig();

            sharedPackage.packageId = "shared/common";
            sharedPackage.displayName = "Common";
            sharedPackage.outputSubfolder = "Shared";
            sharedPackage.fileName = "Common";

            var defaults = new[]
            {
                "Assets/Resources/BannerRuntimeAssets.asset",
                "Assets/Champions/Hsin/VFX/Hit.prefab",
                "Assets/Eric VFX Studio/Free Game VFX/Prefab/FX_LootDrop_Blue.prefab",
                "Assets/Shaders/BannerCaptureAura.shader",
                "Assets/Shaders/BannerCaptureRing.shader",
                "Assets/Shaders/SkillAimIndicator.shader",
                "Assets/Shaders/XRayBillboardIcon.shader",
                "Assets/Shaders/XRayOverlay.shader"
            };

            if (sharedPackage.assetPaths == null)
                sharedPackage.assetPaths = new List<string>();
            sharedPackage.assetPaths.Clear();

            for (int i = 0; i < defaults.Length; i++)
            {
                if (AssetExists(defaults[i]))
                    sharedPackage.assetPaths.Add(defaults[i]);
            }
        }

        public void RefreshMapsFromProject(bool preserveExistingSelection = true)
        {
            var existingByScene = new Dictionary<string, MapPackageConfig>(StringComparer.OrdinalIgnoreCase);
            if (preserveExistingSelection && mapPackages != null)
            {
                for (int i = 0; i < mapPackages.Count; i++)
                {
                    if (mapPackages[i] != null && !string.IsNullOrEmpty(mapPackages[i].scenePath))
                        existingByScene[mapPackages[i].scenePath] = mapPackages[i];
                }
            }

            var clientSceneSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (clientScenes != null)
            {
                for (int i = 0; i < clientScenes.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(clientScenes[i]))
                        clientSceneSet.Add(clientScenes[i].Replace('\\', '/'));
                }
            }

            var refreshed = new List<MapPackageConfig>();
            if (AssetDatabase.IsValidFolder("Assets/Scenes"))
            {
                string[] guids = AssetDatabase.FindAssets("t:Scene", new[] { "Assets/Scenes" });
                for (int i = 0; i < guids.Length; i++)
                {
                    string scenePath = AssetDatabase.GUIDToAssetPath(guids[i]).Replace('\\', '/');
                    if (string.IsNullOrEmpty(scenePath) || clientSceneSet.Contains(scenePath))
                        continue;

                    string sceneName = Path.GetFileNameWithoutExtension(scenePath);
                    if (existingByScene.TryGetValue(scenePath, out MapPackageConfig existing))
                    {
                        refreshed.Add(existing);
                    }
                    else
                    {
                        bool defaultEnabled = !string.Equals(sceneName, "Demo", StringComparison.OrdinalIgnoreCase);
                        refreshed.Add(new MapPackageConfig
                        {
                            enabled = defaultEnabled,
                            mapName = sceneName,
                            outputSubfolder = "Maps",
                            scenePath = scenePath
                        });
                    }
                }
            }

            refreshed.Sort((a, b) => string.Compare(a.mapName, b.mapName, StringComparison.OrdinalIgnoreCase));
            mapPackages = refreshed;
        }

        public void RefreshChampionsFromProject(bool preserveExistingSelection = true)
        {
            var existingByHero = new Dictionary<string, ChampionPackageConfig>(StringComparer.OrdinalIgnoreCase);
            if (preserveExistingSelection && championPackages != null)
            {
                for (int i = 0; i < championPackages.Count; i++)
                {
                    if (championPackages[i] != null && !string.IsNullOrEmpty(championPackages[i].heroId))
                        existingByHero[championPackages[i].heroId] = championPackages[i];
                }
            }

            ChampionCatalog catalog = AssetDatabase.LoadAssetAtPath<ChampionCatalog>(ChampionCatalog.AssetPath);
            var catalogMap = new Dictionary<string, ChampionCatalog.Entry>(StringComparer.OrdinalIgnoreCase);
            if (catalog != null && catalog.entries != null)
            {
                for (int i = 0; i < catalog.entries.Count; i++)
                {
                    ChampionCatalog.Entry e = catalog.entries[i];
                    if (e != null && !string.IsNullOrEmpty(e.heroId))
                        catalogMap[e.heroId] = e;
                }
            }

            var heroIds = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. From ChampionCatalog entries
            foreach (var kv in catalogMap)
            {
                if (seen.Add(kv.Key))
                    heroIds.Add(kv.Key);
            }

            // 2. Auto-discover subfolders under Assets/Champions/<HeroName>
            if (AssetDatabase.IsValidFolder("Assets/Champions"))
            {
                string[] subFolders = AssetDatabase.GetSubFolders("Assets/Champions");
                for (int i = 0; i < subFolders.Length; i++)
                {
                    string heroName = Path.GetFileName(subFolders[i]);
                    if (!string.IsNullOrEmpty(heroName) && seen.Add(heroName))
                        heroIds.Add(heroName);
                }
            }

            var refreshed = new List<ChampionPackageConfig>();
            for (int i = 0; i < heroIds.Count; i++)
            {
                string heroId = heroIds[i];
                ChampionPackageConfig entry = existingByHero.TryGetValue(heroId, out ChampionPackageConfig prev)
                    ? prev
                    : new ChampionPackageConfig { enabled = true, heroId = heroId, outputSubfolder = "Champions" };

                catalogMap.TryGetValue(heroId, out ChampionCatalog.Entry catEntry);
                AutoPopulateChampionPaths(entry, catEntry);
                refreshed.Add(entry);
            }

            refreshed.Sort((a, b) => string.Compare(a.heroId, b.heroId, StringComparison.OrdinalIgnoreCase));
            championPackages = refreshed;
        }

        private static void AutoPopulateChampionPaths(ChampionPackageConfig cfg, ChampionCatalog.Entry catEntry)
        {
            string heroId = cfg.heroId;
            string root = $"Assets/Champions/{heroId}";

            if (catEntry != null)
            {
                if (catEntry.prefab != null)
                    cfg.primaryPrefabPath = AssetDatabase.GetAssetPath(catEntry.prefab);
                if (catEntry.secondaryFormPrefab != null)
                    cfg.secondaryFormPrefabPath = AssetDatabase.GetAssetPath(catEntry.secondaryFormPrefab);
                if (catEntry.splashArt != null)
                    cfg.splashArtPath = AssetDatabase.GetAssetPath(catEntry.splashArt);
                if (catEntry.icon != null)
                    cfg.iconPath = AssetDatabase.GetAssetPath(catEntry.icon);
                if (catEntry.configJson != null)
                    cfg.configJsonPath = AssetDatabase.GetAssetPath(catEntry.configJson);
                if (catEntry.damageJson != null)
                    cfg.damageJsonPath = AssetDatabase.GetAssetPath(catEntry.damageJson);
            }

            // Convention-based fallbacks for newly added champion folders
            if (!AssetExists(cfg.primaryPrefabPath))
            {
                string standardPrefab = $"{root}/{heroId}.prefab";
                if (AssetExists(standardPrefab))
                {
                    cfg.primaryPrefabPath = standardPrefab;
                }
                else if (string.Equals(heroId, "Nakroth", StringComparison.OrdinalIgnoreCase) && AssetExists(ChampionCatalog.NakrothPrefabAssetPath))
                {
                    cfg.primaryPrefabPath = ChampionCatalog.NakrothPrefabAssetPath;
                }
                else if (AssetDatabase.IsValidFolder(root))
                {
                    string[] prefabs = AssetDatabase.FindAssets("t:Prefab", new[] { root });
                    for (int p = 0; p < prefabs.Length; p++)
                    {
                        string path = AssetDatabase.GUIDToAssetPath(prefabs[p]);
                        if (path.IndexOf("/VFX/", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            cfg.primaryPrefabPath = path;
                            break;
                        }
                    }
                }
            }

            if (!AssetExists(cfg.secondaryFormPrefabPath))
            {
                if (string.Equals(heroId, "Hsin", StringComparison.OrdinalIgnoreCase) && AssetExists($"{root}/Hsin-Fox.prefab"))
                    cfg.secondaryFormPrefabPath = $"{root}/Hsin-Fox.prefab";
                else if (string.Equals(heroId, "Nakroth", StringComparison.OrdinalIgnoreCase) && AssetExists(ChampionCatalog.NakrothShowPrefabAssetPath))
                    cfg.secondaryFormPrefabPath = ChampionCatalog.NakrothShowPrefabAssetPath;
            }

            if (!AssetExists(cfg.splashArtPath))
            {
                string[] candidates = { $"{root}/Portraits/Splash art.png", $"{root}/Portraits/Splash.png", $"{root}/Portraits/splash.png" };
                for (int c = 0; c < candidates.Length; c++)
                {
                    if (AssetExists(candidates[c])) { cfg.splashArtPath = candidates[c]; break; }
                }
            }

            if (!AssetExists(cfg.iconPath))
            {
                string[] candidates = { $"{root}/Portraits/icon.png", $"{root}/Portraits/Icon.png" };
                for (int c = 0; c < candidates.Length; c++)
                {
                    if (AssetExists(candidates[c])) { cfg.iconPath = candidates[c]; break; }
                }
            }

            if (!AssetExists(cfg.configJsonPath))
            {
                string path = $"{root}/Data/{heroId}-config.json";
                if (AssetExists(path)) cfg.configJsonPath = path;
            }

            if (!AssetExists(cfg.damageJsonPath))
            {
                string path = $"{root}/Data/{heroId}-damage.json";
                if (AssetExists(path)) cfg.damageJsonPath = path;
            }

            if (cfg.extraAssetPaths == null)
                cfg.extraAssetPaths = new List<string>();
        }

        public static bool AssetExists(string assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath))
                return false;
            return !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(assetPath));
        }

        private static void EnsureAssetFolder(string assetDir)
        {
            if (AssetDatabase.IsValidFolder(assetDir))
                return;

            string[] parts = assetDir.Replace('\\', '/').Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }
    }
}
