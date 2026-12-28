using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Game.Wad
{
    /// <summary>
    /// League-of-Legends-style runtime WAD package manager.
    /// Auto-discovers DATA/FINAL/*.wad packages next to the executable (or in Editor Simulation mode),
    /// reads fast raw metadata/portraits for Lobby without mounting 3D AssetBundles,
    /// mounts Shared/Map/Champion .wad bundles lazily via zero-copy AssetBundle.LoadFromFileAsync(..., offset),
    /// and unloads match bundles cleanly when returning to Lobby.
    /// </summary>
    public static class WadContentManager
    {
        public const string EditorSimulatePrefKey = "GameDev_Wad_EditorSimulate";
        public const string EditorWadRootPrefKey = "GameDev_Wad_EditorRootPath";

        public sealed class WadPackageRecord
        {
            public string PackageId;
            public string DisplayName;
            public WadPackageCategory Category;
            public string FilePath;
            public WadFileHeader Header;
            public WadPackageMetadata Metadata;
            public List<WadTocEntry> TocEntries;
            public AssetBundle MountedBundle;
            public bool IsMounted => MountedBundle != null;

            public WadTocEntry FindTocEntry(string name)
            {
                if (string.IsNullOrEmpty(name) || TocEntries == null)
                    return null;
                for (int i = 0; i < TocEntries.Count; i++)
                {
                    if (string.Equals(TocEntries[i].name, name, StringComparison.OrdinalIgnoreCase))
                        return TocEntries[i];
                }
                return null;
            }
        }

        private static bool initialized;
        private static bool wadModeActive;
        private static string wadRootDirectory = string.Empty;
        private static WadManifest activeManifest;

        private static readonly Dictionary<string, WadPackageRecord> PackagesById =
            new Dictionary<string, WadPackageRecord>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, WadPackageRecord> ChampionsById =
            new Dictionary<string, WadPackageRecord>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, WadPackageRecord> MapsById =
            new Dictionary<string, WadPackageRecord>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<WadPackageRecord> SharedPackages = new List<WadPackageRecord>();

        private static readonly Dictionary<string, Texture2D> SplashTextureCache =
            new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Texture2D> IconTextureCache =
            new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, TextAsset> ConfigTextCache =
            new Dictionary<string, TextAsset>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, TextAsset> DamageTextCache =
            new Dictionary<string, TextAsset>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Shader> SharedShaderCache =
            new Dictionary<string, Shader>(StringComparer.OrdinalIgnoreCase);

        private static BannerRuntimeAssets cachedBannerAssets;
        private static GameObject cachedSharedHitVfx;
        private static GameObject cachedSpawnDropVfx;

        public static bool IsInitialized => initialized;
        public static bool IsWadModeActive
        {
            get
            {
                EnsureInitialized();
                return wadModeActive;
            }
        }

        public static string WadRootDirectory
        {
            get
            {
                EnsureInitialized();
                return wadRootDirectory;
            }
        }

        public static WadManifest ActiveManifest
        {
            get
            {
                EnsureInitialized();
                return activeManifest;
            }
        }

        public static IReadOnlyDictionary<string, WadPackageRecord> AllPackages
        {
            get
            {
                EnsureInitialized();
                return PackagesById;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            ShutdownAndUnloadAll();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoInitializeOnBoot()
        {
            EnsureInitialized();
        }

        public static void EnsureInitialized()
        {
            if (initialized)
                return;

            string resolvedRoot = ResolveDefaultWadRoot();
            if (!string.IsNullOrEmpty(resolvedRoot) && Directory.Exists(resolvedRoot))
            {
                InitializeFromDirectory(resolvedRoot);
            }
            else
            {
                initialized = true;
                wadModeActive = false;
                wadRootDirectory = string.Empty;
            }
        }

        public static bool InitializeFromDirectory(string directoryPath)
        {
            ShutdownAndUnloadAll();

            initialized = true;
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            {
                wadModeActive = false;
                wadRootDirectory = string.Empty;
                return false;
            }

            wadRootDirectory = Path.GetFullPath(directoryPath);
            string manifestPath = Path.Combine(wadRootDirectory, WadArchiveFormat.DefaultManifestFileName);

            if (File.Exists(manifestPath))
            {
                try
                {
                    string json = File.ReadAllText(manifestPath, Encoding.UTF8);
                    activeManifest = JsonUtility.FromJson<WadManifest>(json);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[WadContentManager] Lỗi đọc manifest '{manifestPath}': {ex.Message}");
                    activeManifest = null;
                }
            }

            var discoveredPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Register files referenced by wad_manifest.json first
            if (activeManifest != null && activeManifest.packages != null)
            {
                for (int i = 0; i < activeManifest.packages.Count; i++)
                {
                    WadManifestEntry entry = activeManifest.packages[i];
                    if (entry == null || string.IsNullOrEmpty(entry.relativePath))
                        continue;

                    string fullPath = Path.GetFullPath(Path.Combine(wadRootDirectory, entry.relativePath.Replace('/', Path.DirectorySeparatorChar)));
                    if (File.Exists(fullPath) && discoveredPaths.Add(fullPath))
                    {
                        TryIndexWadFile(fullPath);
                    }
                }
            }

            // 2. Also scan directory recursively for any dropped-in .wad / .wad.client files (LoL-style auto discovery)
            try
            {
                string[] files = Directory.GetFiles(wadRootDirectory, "*.wad*", SearchOption.AllDirectories);
                for (int i = 0; i < files.Length; i++)
                {
                    string f = files[i];
                    if (f.EndsWith(".manifest", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string fullPath = Path.GetFullPath(f);
                    if (discoveredPaths.Add(fullPath))
                    {
                        TryIndexWadFile(fullPath);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[WadContentManager] Lỗi quét thư mục WAD '{wadRootDirectory}': {ex.Message}");
            }

            wadModeActive = PackagesById.Count > 0;
            if (wadModeActive)
            {
                Debug.Log($"[WadContentManager] Đã kích hoạt chế độ WAD từ '{wadRootDirectory}': " +
                          $"{PackagesById.Count} gói ({SharedPackages.Count} Shared, {MapsById.Count} Maps, {ChampionsById.Count} Champions).");
            }
            return wadModeActive;
        }

        private static void TryIndexWadFile(string fullPath)
        {
            if (!WadArchiveFormat.TryReadHeaderAndMetadata(fullPath, out WadFileHeader header, out WadPackageMetadata metadata, out List<WadTocEntry> toc, out string err))
            {
                Debug.LogWarning($"[WadContentManager] Bỏ qua file không hợp lệ '{fullPath}': {err}");
                return;
            }

            string pkgId = !string.IsNullOrEmpty(metadata.packageId)
                ? metadata.packageId.Trim().ToLowerInvariant()
                : Path.GetFileNameWithoutExtension(fullPath).ToLowerInvariant();
            string displayName = !string.IsNullOrEmpty(metadata.displayName)
                ? metadata.displayName.Trim()
                : Path.GetFileNameWithoutExtension(fullPath);

            var record = new WadPackageRecord
            {
                PackageId = pkgId,
                DisplayName = displayName,
                Category = metadata.GetCategoryEnum(),
                FilePath = fullPath,
                Header = header,
                Metadata = metadata,
                TocEntries = toc ?? new List<WadTocEntry>()
            };

            PackagesById[pkgId] = record;

            switch (record.Category)
            {
                case WadPackageCategory.Shared:
                    SharedPackages.Add(record);
                    break;
                case WadPackageCategory.Map:
                    MapsById[displayName] = record;
                    MapsById[pkgId] = record;
                    break;
                case WadPackageCategory.Champion:
                    ChampionsById[displayName] = record;
                    ChampionsById[pkgId] = record;
                    break;
            }
        }

        private static string ResolveDefaultWadRoot()
        {
            // 1. Command-line override: -wadDir "C:\path\to\DATA\FINAL"
            string cliDir = TryGetCommandLineArg("-wadDir");
            if (!string.IsNullOrEmpty(cliDir) && Directory.Exists(cliDir))
                return cliDir;

#if UNITY_EDITOR
            // 2. Editor Simulation Mode (optional toggle in WAD Build Tool window)
            if (UnityEditor.EditorPrefs.GetBool(EditorSimulatePrefKey, false))
            {
                string simPath = UnityEditor.EditorPrefs.GetString(EditorWadRootPrefKey, string.Empty);
                if (!string.IsNullOrEmpty(simPath) && Directory.Exists(simPath))
                    return simPath;
            }
            return string.Empty;
#else
            // 2.5. Custom WAD directory configured by LoL-style Setup Installer in server_config.json
            string customWadDir = Game.Networking.GameServerConfig.CustomWadDirectory;
            if (!string.IsNullOrEmpty(customWadDir) && Directory.Exists(customWadDir))
                return customWadDir;

            // 3. Standalone player: <BuildRoot>/DATA/FINAL next to GameDev.exe
            string dataParent = Directory.GetParent(Application.dataPath)?.FullName;
            if (!string.IsNullOrEmpty(dataParent))
            {
                string candidate = Path.Combine(dataParent, "DATA", "FINAL");
                if (Directory.Exists(candidate))
                    return candidate;
            }

            // 4. StreamingAssets fallback
            string streamingCandidate = Path.Combine(Application.streamingAssetsPath, "DATA", "FINAL");
            if (Directory.Exists(streamingCandidate))
                return streamingCandidate;

            return string.Empty;
#endif
        }

        private static string TryGetCommandLineArg(string argName)
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length - 1; i++)
                {
                    if (string.Equals(args[i], argName, StringComparison.OrdinalIgnoreCase))
                        return args[i + 1];
                }
            }
            catch
            {
                // Ignore command-line inspection errors on restricted platforms
            }
            return null;
        }

        // ═════════════════════════ Discovery & Quick Metadata (Zero Bundle Mount) ═════════════════════════

        public static List<string> GetAvailableChampionIds()
        {
            EnsureInitialized();
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in PackagesById)
            {
                if (kv.Value.Category == WadPackageCategory.Champion && seen.Add(kv.Value.DisplayName))
                    result.Add(kv.Value.DisplayName);
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        public static List<string> GetAvailableMapNames()
        {
            EnsureInitialized();
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in PackagesById)
            {
                if (kv.Value.Category == WadPackageCategory.Map && seen.Add(kv.Value.DisplayName))
                    result.Add(kv.Value.DisplayName);
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        public static bool HasMapPackage(string mapName)
        {
            EnsureInitialized();
            return TryGetMapRecord(mapName, out _);
        }

        public static bool HasChampionPackage(string heroId)
        {
            EnsureInitialized();
            return TryGetChampionRecord(heroId, out _);
        }

        public static bool TryGetMapRecord(string mapName, out WadPackageRecord record)
        {
            EnsureInitialized();
            record = null;
            if (string.IsNullOrEmpty(mapName)) return false;
            if (MapsById.TryGetValue(mapName, out record)) return true;
            return MapsById.TryGetValue($"maps/{mapName}", out record);
        }

        public static bool TryGetChampionRecord(string heroId, out WadPackageRecord record)
        {
            EnsureInitialized();
            record = null;
            if (string.IsNullOrEmpty(heroId)) return false;
            if (ChampionsById.TryGetValue(heroId, out record)) return true;
            return ChampionsById.TryGetValue($"champions/{heroId}", out record);
        }

        /// <summary>
        /// Reads champion Splash Art directly from the .wad raw TOC entry in &lt;1ms without mounting the 3D AssetBundle.
        /// </summary>
        public static Texture2D GetChampionSplashArt(string heroId)
        {
            EnsureInitialized();
            if (!wadModeActive || string.IsNullOrEmpty(heroId))
                return null;

            if (SplashTextureCache.TryGetValue(heroId, out Texture2D cached) && cached != null)
                return cached;

            if (!TryGetChampionRecord(heroId, out WadPackageRecord rec))
                return null;

            string entryName = !string.IsNullOrEmpty(rec.Metadata.splashEntryName) ? rec.Metadata.splashEntryName : "splash";
            Texture2D tex = LoadTextureFromRawEntry(rec, entryName, $"{heroId}_SplashArt");
            if (tex != null)
            {
                SplashTextureCache[heroId] = tex;
                return tex;
            }

            if (rec.IsMounted)
            {
                tex = LoadAssetCaseInsensitive<Texture2D>(rec.MountedBundle, $"Assets/Champions/{heroId}/Portraits/Splash art.png");
                if (tex != null) SplashTextureCache[heroId] = tex;
            }
            return tex;
        }

        /// <summary>
        /// Reads champion Icon directly from the .wad raw TOC entry in &lt;1ms without mounting the 3D AssetBundle.
        /// </summary>
        public static Texture2D GetChampionIcon(string heroId)
        {
            EnsureInitialized();
            if (!wadModeActive || string.IsNullOrEmpty(heroId))
                return null;

            if (IconTextureCache.TryGetValue(heroId, out Texture2D cached) && cached != null)
                return cached;

            if (!TryGetChampionRecord(heroId, out WadPackageRecord rec))
                return null;

            string entryName = !string.IsNullOrEmpty(rec.Metadata.iconEntryName) ? rec.Metadata.iconEntryName : "icon";
            Texture2D tex = LoadTextureFromRawEntry(rec, entryName, $"{heroId}_Icon");
            if (tex != null)
            {
                IconTextureCache[heroId] = tex;
                return tex;
            }

            if (rec.IsMounted)
            {
                tex = LoadAssetCaseInsensitive<Texture2D>(rec.MountedBundle, $"Assets/Champions/{heroId}/Portraits/icon.png");
                if (tex != null) IconTextureCache[heroId] = tex;
            }
            return tex;
        }

        public static TextAsset GetChampionConfigJson(string heroId)
        {
            EnsureInitialized();
            if (!wadModeActive || string.IsNullOrEmpty(heroId))
                return null;

            if (ConfigTextCache.TryGetValue(heroId, out TextAsset cached) && cached != null)
                return cached;

            if (!TryGetChampionRecord(heroId, out WadPackageRecord rec))
                return null;

            string entryName = !string.IsNullOrEmpty(rec.Metadata.configEntryName) ? rec.Metadata.configEntryName : "config";
            TextAsset asset = LoadTextAssetFromRawEntry(rec, entryName, $"{heroId}-config");
            if (asset == null && rec.IsMounted && !string.IsNullOrEmpty(rec.Metadata.configAssetPath))
                asset = LoadAssetCaseInsensitive<TextAsset>(rec.MountedBundle, rec.Metadata.configAssetPath);

            if (asset != null)
                ConfigTextCache[heroId] = asset;
            return asset;
        }

        public static TextAsset GetChampionDamageJson(string heroId)
        {
            EnsureInitialized();
            if (!wadModeActive || string.IsNullOrEmpty(heroId))
                return null;

            if (DamageTextCache.TryGetValue(heroId, out TextAsset cached) && cached != null)
                return cached;

            if (!TryGetChampionRecord(heroId, out WadPackageRecord rec))
                return null;

            string entryName = !string.IsNullOrEmpty(rec.Metadata.damageEntryName) ? rec.Metadata.damageEntryName : "damage";
            TextAsset asset = LoadTextAssetFromRawEntry(rec, entryName, $"{heroId}-damage");
            if (asset == null && rec.IsMounted && !string.IsNullOrEmpty(rec.Metadata.damageAssetPath))
                asset = LoadAssetCaseInsensitive<TextAsset>(rec.MountedBundle, rec.Metadata.damageAssetPath);

            if (asset != null)
                DamageTextCache[heroId] = asset;
            return asset;
        }

        private static Texture2D LoadTextureFromRawEntry(WadPackageRecord rec, string entryName, string textureName)
        {
            WadTocEntry tocEntry = rec.FindTocEntry(entryName);
            if (tocEntry == null || tocEntry.length == 0)
                return null;

            try
            {
                byte[] bytes = WadArchiveFormat.ReadRawEntry(rec.FilePath, tocEntry, verifyCrc: true);
                if (bytes == null || bytes.Length == 0)
                    return null;

                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false)
                {
                    name = textureName,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                if (ImageConversion.LoadImage(tex, bytes, markNonReadable: true))
                    return tex;

                DestroyUnityObject(tex);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[WadContentManager] Lỗi nạp ảnh raw '{entryName}' từ '{rec.FilePath}': {ex.Message}");
            }
            return null;
        }

        private static TextAsset LoadTextAssetFromRawEntry(WadPackageRecord rec, string entryName, string assetName)
        {
            WadTocEntry tocEntry = rec.FindTocEntry(entryName);
            if (tocEntry == null || tocEntry.length == 0)
                return null;

            try
            {
                byte[] bytes = WadArchiveFormat.ReadRawEntry(rec.FilePath, tocEntry, verifyCrc: true);
                if (bytes == null || bytes.Length == 0)
                    return null;

                string text = Encoding.UTF8.GetString(bytes);
                var ta = new TextAsset(text) { name = assetName };
                return ta;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[WadContentManager] Lỗi đọc text raw '{entryName}' từ '{rec.FilePath}': {ex.Message}");
                return null;
            }
        }

        // ═════════════════════════ Zero-Copy AssetBundle Mounting (Sync & Async) ═════════════════════════

        public static bool EnsureSharedPackagesMounted()
        {
            EnsureInitialized();
            if (!wadModeActive) return false;

            bool allOk = true;
            for (int i = 0; i < SharedPackages.Count; i++)
            {
                if (!MountRecordSync(SharedPackages[i]))
                    allOk = false;
            }
            PopulateSharedCaches();
            return allOk;
        }

        public static IEnumerator MountSharedPackagesAsync(Action<float> onProgress = null)
        {
            EnsureInitialized();
            if (!wadModeActive || SharedPackages.Count == 0)
            {
                onProgress?.Invoke(1f);
                yield break;
            }

            for (int i = 0; i < SharedPackages.Count; i++)
            {
                int idx = i;
                yield return MountRecordAsync(SharedPackages[i], p =>
                {
                    onProgress?.Invoke((idx + p) / SharedPackages.Count);
                });
            }
            PopulateSharedCaches();
            onProgress?.Invoke(1f);
        }

        /// <summary>
        /// Mounts Shared packages + Map .wad asynchronously and outputs the Unity scene path inside the mounted bundle.
        /// </summary>
        public static IEnumerator MountMapAsync(string mapName, Action<bool, string, string> onCompleted, Action<float> onProgress = null)
        {
            EnsureInitialized();
            if (!wadModeActive)
            {
                onCompleted?.Invoke(false, null, "WAD mode is not active.");
                yield break;
            }

            if (!TryGetMapRecord(mapName, out WadPackageRecord mapRecord))
            {
                onCompleted?.Invoke(false, null, $"Không tìm thấy gói bản đồ '{mapName}.wad' trong '{wadRootDirectory}'.");
                yield break;
            }

            yield return MountSharedPackagesAsync(p => onProgress?.Invoke(p * 0.25f));
            yield return MountDependenciesAsync(mapRecord, p => onProgress?.Invoke(0.25f + p * 0.15f));
            yield return MountRecordAsync(mapRecord, p => onProgress?.Invoke(0.40f + p * 0.60f));

            if (!mapRecord.IsMounted)
            {
                onCompleted?.Invoke(false, null, $"Không thể mount AssetBundle từ '{mapRecord.FilePath}'.");
                yield break;
            }

            string scenePath = ResolveScenePathInBundle(mapRecord);
            if (string.IsNullOrEmpty(scenePath))
            {
                onCompleted?.Invoke(false, null, $"Gói '{mapRecord.FilePath}' không chứa scene hợp lệ.");
                yield break;
            }

            onProgress?.Invoke(1f);
            onCompleted?.Invoke(true, scenePath, string.Empty);
        }

        public static IEnumerator MountChampionAsync(string heroId, Action<bool> onCompleted = null, Action<float> onProgress = null)
        {
            EnsureInitialized();
            if (!wadModeActive)
            {
                onCompleted?.Invoke(false);
                yield break;
            }

            if (!TryGetChampionRecord(heroId, out WadPackageRecord champRecord))
            {
                Debug.LogError($"[WadContentManager] Không tìm thấy gói tướng '{heroId}.wad'.");
                onCompleted?.Invoke(false);
                yield break;
            }

            yield return MountSharedPackagesAsync(p => onProgress?.Invoke(p * 0.2f));
            yield return MountDependenciesAsync(champRecord, p => onProgress?.Invoke(0.2f + p * 0.2f));
            yield return MountRecordAsync(champRecord, p => onProgress?.Invoke(0.4f + p * 0.6f));

            onProgress?.Invoke(1f);
            onCompleted?.Invoke(champRecord.IsMounted);
        }

        public static bool EnsureChampionMounted(string heroId)
        {
            EnsureInitialized();
            if (!wadModeActive) return false;
            if (!TryGetChampionRecord(heroId, out WadPackageRecord rec))
                return false;

            EnsureSharedPackagesMounted();
            MountDependenciesSync(rec);
            return MountRecordSync(rec);
        }

        public static GameObject GetChampionPrefab(string heroId)
        {
            EnsureInitialized();
            if (!wadModeActive || !TryGetChampionRecord(heroId, out WadPackageRecord rec))
                return null;

            if (!rec.IsMounted && !EnsureChampionMounted(heroId))
                return null;

            if (!string.IsNullOrEmpty(rec.Metadata.primaryAssetPath))
            {
                var prefab = LoadAssetCaseInsensitive<GameObject>(rec.MountedBundle, rec.Metadata.primaryAssetPath);
                if (prefab != null) return prefab;
            }

            var fallback = LoadAssetCaseInsensitive<GameObject>(rec.MountedBundle, $"Assets/Champions/{heroId}/{heroId}.prefab");
            if (fallback != null) return fallback;

            GameObject[] allPrefabs = rec.MountedBundle.LoadAllAssets<GameObject>();
            return allPrefabs != null && allPrefabs.Length > 0 ? allPrefabs[0] : null;
        }

        public static GameObject GetChampionSecondaryFormPrefab(string heroId)
        {
            EnsureInitialized();
            if (!wadModeActive || !TryGetChampionRecord(heroId, out WadPackageRecord rec))
                return null;

            if (!rec.IsMounted && !EnsureChampionMounted(heroId))
                return null;

            if (!string.IsNullOrEmpty(rec.Metadata.secondaryAssetPath))
            {
                return LoadAssetCaseInsensitive<GameObject>(rec.MountedBundle, rec.Metadata.secondaryAssetPath);
            }
            return null;
        }

        public static BannerRuntimeAssets GetBannerRuntimeAssets()
        {
            EnsureInitialized();
            if (!wadModeActive) return null;

            if (cachedBannerAssets == null)
            {
                EnsureSharedPackagesMounted();
            }
            return cachedBannerAssets;
        }

        public static GameObject GetSharedHitVfxPrefab()
        {
            EnsureInitialized();
            if (!wadModeActive) return null;

            if (cachedSharedHitVfx == null)
                EnsureSharedPackagesMounted();
            return cachedSharedHitVfx;
        }

        public static GameObject GetSpawnDropVfxPrefab()
        {
            EnsureInitialized();
            if (!wadModeActive) return null;

            if (cachedSpawnDropVfx == null)
                EnsureSharedPackagesMounted();
            return cachedSpawnDropVfx;
        }

        public static Shader FindShader(string shaderName)
        {
            if (string.IsNullOrEmpty(shaderName))
                return null;

            Shader builtIn = Shader.Find(shaderName);
            if (builtIn != null)
                return builtIn;

            EnsureInitialized();
            if (!wadModeActive)
                return null;

            if (SharedShaderCache.TryGetValue(shaderName, out Shader cached) && cached != null)
                return cached;

            EnsureSharedPackagesMounted();
            return SharedShaderCache.TryGetValue(shaderName, out Shader afterMount) ? afterMount : null;
        }

        private static void PopulateSharedCaches()
        {
            for (int i = 0; i < SharedPackages.Count; i++)
            {
                WadPackageRecord rec = SharedPackages[i];
                if (!rec.IsMounted) continue;

                if (cachedBannerAssets == null)
                {
                    BannerRuntimeAssets[] banners = rec.MountedBundle.LoadAllAssets<BannerRuntimeAssets>();
                    if (banners != null && banners.Length > 0)
                    {
                        cachedBannerAssets = banners[0];
                        BannerRuntimeAssets.SetCached(cachedBannerAssets);
                    }
                }

                if (cachedSharedHitVfx == null)
                    cachedSharedHitVfx = LoadAssetCaseInsensitive<GameObject>(rec.MountedBundle, "Assets/Champions/Hsin/VFX/Hit.prefab");

                if (cachedSpawnDropVfx == null)
                    cachedSpawnDropVfx = LoadAssetCaseInsensitive<GameObject>(rec.MountedBundle, "Assets/Eric VFX Studio/Free Game VFX/Prefab/FX_LootDrop_Blue.prefab");

                Shader[] shaders = rec.MountedBundle.LoadAllAssets<Shader>();
                if (shaders != null)
                {
                    for (int s = 0; s < shaders.Length; s++)
                    {
                        if (shaders[s] != null && !string.IsNullOrEmpty(shaders[s].name))
                            SharedShaderCache[shaders[s].name] = shaders[s];
                    }
                }
            }
        }

        private static string ResolveScenePathInBundle(WadPackageRecord mapRecord)
        {
            if (mapRecord == null || !mapRecord.IsMounted)
                return null;

            string[] scenePaths = mapRecord.MountedBundle.GetAllScenePaths();
            if (scenePaths == null || scenePaths.Length == 0)
                return null;

            if (!string.IsNullOrEmpty(mapRecord.Metadata.scenePath))
            {
                for (int i = 0; i < scenePaths.Length; i++)
                {
                    if (string.Equals(scenePaths[i], mapRecord.Metadata.scenePath, StringComparison.OrdinalIgnoreCase))
                        return scenePaths[i];
                }
            }

            return scenePaths[0];
        }

        private static void MountDependenciesSync(WadPackageRecord record)
        {
            if (record?.Metadata?.dependencies == null)
                return;

            for (int i = 0; i < record.Metadata.dependencies.Count; i++)
            {
                string depId = record.Metadata.dependencies[i];
                if (PackagesById.TryGetValue(depId, out WadPackageRecord depRec) && !depRec.IsMounted)
                    MountRecordSync(depRec);
            }
        }

        private static IEnumerator MountDependenciesAsync(WadPackageRecord record, Action<float> onProgress = null)
        {
            if (record?.Metadata?.dependencies == null || record.Metadata.dependencies.Count == 0)
            {
                onProgress?.Invoke(1f);
                yield break;
            }

            List<string> deps = record.Metadata.dependencies;
            for (int i = 0; i < deps.Count; i++)
            {
                int idx = i;
                if (PackagesById.TryGetValue(deps[i], out WadPackageRecord depRec) && !depRec.IsMounted)
                {
                    yield return MountRecordAsync(depRec, p => onProgress?.Invoke((idx + p) / deps.Count));
                }
            }
            onProgress?.Invoke(1f);
        }

        private static bool MountRecordSync(WadPackageRecord record)
        {
            if (record == null) return false;
            if (record.IsMounted) return true;
            if (!record.Header.HasAssetBundle) return false;

            try
            {
                // Zero-copy native AssetBundle mount directly at Header.BundleOffset inside the .wad file!
                record.MountedBundle = AssetBundle.LoadFromFile(record.FilePath, 0u, record.Header.BundleOffset);
                if (record.MountedBundle == null)
                {
                    Debug.LogError($"[WadContentManager] AssetBundle.LoadFromFile trả về null cho '{record.FilePath}' (offset={record.Header.BundleOffset}).");
                    return false;
                }
                Debug.Log($"[WadContentManager] Đã mount đồng bộ '{record.PackageId}' từ '{Path.GetFileName(record.FilePath)}' (offset={record.Header.BundleOffset}).");
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[WadContentManager] Lỗi mount '{record.FilePath}': {ex.Message}");
                return false;
            }
        }

        private static IEnumerator MountRecordAsync(WadPackageRecord record, Action<float> onProgress = null)
        {
            if (record == null)
            {
                onProgress?.Invoke(1f);
                yield break;
            }
            if (record.IsMounted)
            {
                onProgress?.Invoke(1f);
                yield break;
            }
            if (!record.Header.HasAssetBundle)
            {
                onProgress?.Invoke(1f);
                yield break;
            }

            AssetBundleCreateRequest req = AssetBundle.LoadFromFileAsync(record.FilePath, 0u, record.Header.BundleOffset);
            if (req == null)
            {
                Debug.LogError($"[WadContentManager] LoadFromFileAsync trả về null cho '{record.FilePath}'.");
                onProgress?.Invoke(1f);
                yield break;
            }

            while (!req.isDone)
            {
                onProgress?.Invoke(req.progress);
                yield return null;
            }

            record.MountedBundle = req.assetBundle;
            if (record.MountedBundle == null)
            {
                Debug.LogError($"[WadContentManager] Không thể mount async '{record.FilePath}' (offset={record.Header.BundleOffset}).");
            }
            else
            {
                Debug.Log($"[WadContentManager] Đã mount async '{record.PackageId}' từ '{Path.GetFileName(record.FilePath)}'.");
            }
            onProgress?.Invoke(1f);
        }

        private static T LoadAssetCaseInsensitive<T>(AssetBundle bundle, string assetPath) where T : UnityEngine.Object
        {
            if (bundle == null || string.IsNullOrEmpty(assetPath))
                return null;

            T direct = bundle.LoadAsset<T>(assetPath);
            if (direct != null) return direct;

            string lower = assetPath.ToLowerInvariant();
            direct = bundle.LoadAsset<T>(lower);
            if (direct != null) return direct;

            string[] allNames = bundle.GetAllAssetNames();
            if (allNames != null)
            {
                for (int i = 0; i < allNames.Length; i++)
                {
                    if (string.Equals(allNames[i], assetPath, StringComparison.OrdinalIgnoreCase))
                        return bundle.LoadAsset<T>(allNames[i]);
                }
            }
            return null;
        }

        // ═════════════════════════ Memory Management & Cleanup ═════════════════════════

        /// <summary>
        /// Unloads mounted Map and Champion .wad bundles after returning from a match to Lobby,
        /// freeing memory cleanly while keeping Shared/Common and Lobby raw portrait caches intact.
        /// </summary>
        public static void UnloadMatchPackages()
        {
            if (!wadModeActive) return;

            int unloaded = 0;
            foreach (var kv in PackagesById)
            {
                WadPackageRecord rec = kv.Value;
                if (rec == null || !rec.IsMounted) continue;
                if (rec.Category == WadPackageCategory.Map || rec.Category == WadPackageCategory.Champion)
                {
                    rec.MountedBundle.Unload(unloadAllLoadedObjects: false);
                    rec.MountedBundle = null;
                    unloaded++;
                }
            }

            if (unloaded > 0)
            {
                Debug.Log($"[WadContentManager] Đã giải phóng {unloaded} gói Map/Champion .wad khi quay về Lobby.");
            }
        }

        public static void ShutdownAndUnloadAll()
        {
            foreach (var kv in PackagesById)
            {
                if (kv.Value != null && kv.Value.MountedBundle != null)
                {
                    kv.Value.MountedBundle.Unload(unloadAllLoadedObjects: true);
                    kv.Value.MountedBundle = null;
                }
            }

            foreach (var kv in SplashTextureCache) DestroyUnityObject(kv.Value);
            foreach (var kv in IconTextureCache) DestroyUnityObject(kv.Value);
            foreach (var kv in ConfigTextCache) DestroyUnityObject(kv.Value);
            foreach (var kv in DamageTextCache) DestroyUnityObject(kv.Value);

            SplashTextureCache.Clear();
            IconTextureCache.Clear();
            ConfigTextCache.Clear();
            DamageTextCache.Clear();
            SharedShaderCache.Clear();

            PackagesById.Clear();
            ChampionsById.Clear();
            MapsById.Clear();
            SharedPackages.Clear();

            if (cachedBannerAssets != null)
                BannerRuntimeAssets.ClearCache();
            cachedBannerAssets = null;
            cachedSharedHitVfx = null;
            cachedSpawnDropVfx = null;
            activeManifest = null;
            wadRootDirectory = string.Empty;
            wadModeActive = false;
            initialized = false;
        }

        private static void DestroyUnityObject(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }
    }
}
