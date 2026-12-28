using System;
using System.Collections.Generic;
using System.IO;
using Game.Wad;
using UnityEngine;

/// <summary>
/// Danh mục tham chiếu trực tiếp prefab tướng, Splash art và icon đặt trong Assets/Resources/ChampionCatalog.asset
/// để Unity đóng gói đầy đủ vào cả Editor lẫn bản build Standalone,
/// đồng thời hỗ trợ Resources.LoadAsync khi người chơi rảnh ở Lobby.
/// </summary>
[CreateAssetMenu(fileName = "ChampionCatalog", menuName = "Game/Champion Catalog")]
public class ChampionCatalog : ScriptableObject
{
    public const string ResourcePath = "ChampionCatalog";
    public const string AssetPath = "Assets/Resources/ChampionCatalog.asset";
    public const string HsinSplashArtAssetPath = "Assets/Champions/Hsin/Portraits/Splash art.png";
    public const string HsinIconAssetPath = "Assets/Champions/Hsin/Portraits/icon.png";
    public const string HsinConfigJsonAssetPath = "Assets/Champions/Hsin/Data/Hsin-config.json";
    public const string HsinDamageJsonAssetPath = "Assets/Champions/Hsin/Data/Hsin-damage.json";
    public const string NakrothPrefabAssetPath = "Assets/Champions/Nakroth/Prefab/Player/15010_HanXin_BattlePlayer.prefab";
    public const string NakrothShowPrefabAssetPath = "Assets/Champions/Nakroth/Prefab/Show/15010_HanXin_Show1.prefab";
    public const string NakrothSplashArtAssetPath = "Assets/Champions/Nakroth/Portraits/Splash art.png";
    public const string NakrothIconAssetPath = "Assets/Champions/Nakroth/Portraits/icon.png";
    public const string NakrothConfigJsonAssetPath = "Assets/Champions/Nakroth/Data/Nakroth-config.json";
    public const string NakrothDamageJsonAssetPath = "Assets/Champions/Nakroth/Data/Nakroth-damage.json";
    public const string DrMundoPrefabAssetPath = "Assets/Champions/Dr.Mundo/Dr.Mundo.prefab";
    public const string DrMundoSplashArtAssetPath = "Assets/Champions/Dr.Mundo/Portraits/Splash art.png";
    public const string DrMundoIconAssetPath = "Assets/Champions/Dr.Mundo/Portraits/icon.png";
    public const string DrMundoConfigJsonAssetPath = "Assets/Champions/Dr.Mundo/Data/Dr.Mundo-config.json";
    public const string DrMundoDamageJsonAssetPath = "Assets/Champions/Dr.Mundo/Data/Dr.Mundo-damage.json";

    [Serializable]
    public class Entry
    {
        public string heroId;
        public GameObject prefab;
        public GameObject secondaryFormPrefab;
        public Texture2D splashArt;
        public Texture2D icon;
        public TextAsset configJson;
        public TextAsset damageJson;
    }

    [Header("Danh sách tướng có thể chọn")]
    public List<Entry> entries = new List<Entry>();

    [Header("VFX dùng chung (đảm bảo đóng gói & prewarm ở bản Standalone)")]
    public GameObject sharedHitVfxPrefab;
    public GameObject spawnDropVfxPrefab;

    private static ChampionCatalog cached;
    private static readonly Dictionary<string, Texture2D> RuntimeFallbackTextureCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        cached = null;
        RuntimeFallbackTextureCache.Clear();
    }

    public static ChampionCatalog Load()
    {
        if (cached == null)
        {
            cached = Resources.Load<ChampionCatalog>(ResourcePath);
        }
        return cached;
    }

    public static void SetCached(ChampionCatalog catalog)
    {
        if (catalog != null)
            cached = catalog;
    }

    public static void ClearCache()
    {
        cached = null;
    }

    public GameObject GetPrefab(string heroId)
    {
        Entry entry = FindEntry(heroId);
        return entry != null ? entry.prefab : null;
    }

    public GameObject GetSecondaryFormPrefab(string heroId)
    {
        Entry entry = FindEntry(heroId);
        return entry != null ? entry.secondaryFormPrefab : null;
    }

    public Texture2D GetSplashArt(string heroId)
    {
        Entry entry = FindEntry(heroId);
        return entry != null ? entry.splashArt : null;
    }

    public Texture2D GetIcon(string heroId)
    {
        Entry entry = FindEntry(heroId);
        return entry != null ? entry.icon : null;
    }

    public TextAsset GetConfigJson(string heroId)
    {
        Entry entry = FindEntry(heroId);
        return entry != null ? entry.configJson : null;
    }

    public TextAsset GetDamageJson(string heroId)
    {
        Entry entry = FindEntry(heroId);
        return entry != null ? entry.damageJson : null;
    }

    public static GameObject ResolveHeroPrefab(string heroId)
    {
        if (string.IsNullOrEmpty(heroId))
            return null;

        if (WadContentManager.IsWadModeActive)
        {
            GameObject wadPrefab = WadContentManager.GetChampionPrefab(heroId);
            if (wadPrefab != null) return wadPrefab;
        }

        ChampionCatalog catalog = Load();
        return catalog != null ? catalog.GetPrefab(heroId) : null;
    }

    public static GameObject ResolveHeroSecondaryFormPrefab(string heroId)
    {
        if (string.IsNullOrEmpty(heroId))
            return null;

        if (WadContentManager.IsWadModeActive)
        {
            GameObject wadSecondary = WadContentManager.GetChampionSecondaryFormPrefab(heroId);
            if (wadSecondary != null) return wadSecondary;
        }

        ChampionCatalog catalog = Load();
        return catalog != null ? catalog.GetSecondaryFormPrefab(heroId) : null;
    }

    public static TextAsset ResolveHeroConfigJson(string heroId)
    {
        if (string.IsNullOrEmpty(heroId))
            return null;

        if (WadContentManager.IsWadModeActive)
        {
            TextAsset wadConfig = WadContentManager.GetChampionConfigJson(heroId);
            if (wadConfig != null) return wadConfig;
        }

        ChampionCatalog catalog = Load();
        return catalog != null ? catalog.GetConfigJson(heroId) : null;
    }

    public static TextAsset ResolveHeroDamageJson(string heroId)
    {
        if (string.IsNullOrEmpty(heroId))
            return null;

        if (WadContentManager.IsWadModeActive)
        {
            TextAsset wadDamage = WadContentManager.GetChampionDamageJson(heroId);
            if (wadDamage != null) return wadDamage;
        }

        ChampionCatalog catalog = Load();
        return catalog != null ? catalog.GetDamageJson(heroId) : null;
    }

    public static GameObject ResolveSharedHitVfxPrefab()
    {
        if (WadContentManager.IsWadModeActive)
        {
            GameObject wadVfx = WadContentManager.GetSharedHitVfxPrefab();
            if (wadVfx != null) return wadVfx;
        }

        ChampionCatalog catalog = Load();
        return catalog != null ? catalog.sharedHitVfxPrefab : null;
    }

    public static GameObject ResolveSpawnDropVfxPrefab()
    {
        if (WadContentManager.IsWadModeActive)
        {
            GameObject wadVfx = WadContentManager.GetSpawnDropVfxPrefab();
            if (wadVfx != null) return wadVfx;
        }

        ChampionCatalog catalog = Load();
        return catalog != null ? catalog.spawnDropVfxPrefab : null;
    }

    public static Texture2D ResolveHeroSplashArt(string heroId)
    {
        if (string.IsNullOrEmpty(heroId))
            return null;

        if (WadContentManager.IsWadModeActive)
        {
            Texture2D wadSplash = WadContentManager.GetChampionSplashArt(heroId);
            if (wadSplash != null) return wadSplash;
        }

        ChampionCatalog catalog = Load();
        Texture2D tex = catalog != null ? catalog.GetSplashArt(heroId) : null;
        if (tex != null) return tex;

        string assetPath = $"Assets/Champions/{heroId}/Portraits/Splash art.png";
        return LoadTextureFallback(assetPath);
    }

    public static Texture2D ResolveHeroIcon(string heroId)
    {
        if (string.IsNullOrEmpty(heroId))
            return null;

        if (WadContentManager.IsWadModeActive)
        {
            Texture2D wadIcon = WadContentManager.GetChampionIcon(heroId);
            if (wadIcon != null) return wadIcon;
        }

        ChampionCatalog catalog = Load();
        Texture2D tex = catalog != null ? catalog.GetIcon(heroId) : null;
        if (tex != null) return tex;

        string assetPath = $"Assets/Champions/{heroId}/Portraits/icon.png";
        return LoadTextureFallback(assetPath);
    }

    private static Texture2D LoadTextureFallback(string assetRelativePath)
    {
        if (string.IsNullOrEmpty(assetRelativePath))
            return null;

        if (RuntimeFallbackTextureCache.TryGetValue(assetRelativePath, out Texture2D cachedTex) && cachedTex != null)
            return cachedTex;

#if UNITY_EDITOR
        Texture2D editorTex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(assetRelativePath);
        if (editorTex != null)
        {
            RuntimeFallbackTextureCache[assetRelativePath] = editorTex;
            return editorTex;
        }
#endif

        try
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            if (!string.IsNullOrEmpty(projectRoot))
            {
                string diskPath = Path.Combine(projectRoot, assetRelativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(diskPath))
                {
                    byte[] bytes = File.ReadAllBytes(diskPath);
                    var loaded = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                    {
                        name = Path.GetFileNameWithoutExtension(assetRelativePath),
                        wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Bilinear
                    };
                    if (ImageConversion.LoadImage(loaded, bytes, markNonReadable: true))
                    {
                        RuntimeFallbackTextureCache[assetRelativePath] = loaded;
                        return loaded;
                    }
                    if (Application.isPlaying) Destroy(loaded);
                    else DestroyImmediate(loaded);
                }
            }
        }
        catch
        {
            // Bỏ qua lỗi đọc tệp dự phòng
        }

        return null;
    }

    private Entry FindEntry(string heroId)
    {
        if (string.IsNullOrEmpty(heroId) || entries == null)
            return null;

        for (int i = 0; i < entries.Count; i++)
        {
            Entry entry = entries[i];
            if (entry != null && string.Equals(entry.heroId, heroId, StringComparison.OrdinalIgnoreCase))
                return entry;
        }
        return null;
    }

#if UNITY_EDITOR
    [UnityEditor.MenuItem("Tools/Champions/Sync Champion Catalog")]
    public static void SyncCatalogMenu()
    {
        EnsureCatalogAsset();
    }

    public static ChampionCatalog EnsureCatalogAsset()
    {
        if (!UnityEditor.AssetDatabase.IsValidFolder("Assets/Resources"))
            UnityEditor.AssetDatabase.CreateFolder("Assets", "Resources");

        ChampionCatalog catalog = UnityEditor.AssetDatabase.LoadAssetAtPath<ChampionCatalog>(AssetPath);
        if (catalog == null)
        {
            catalog = CreateInstance<ChampionCatalog>();
            UnityEditor.AssetDatabase.CreateAsset(catalog, AssetPath);
        }

        if (catalog.entries == null)
            catalog.entries = new List<Entry>();

        Entry hsinEntry = catalog.FindEntry("Hsin");
        if (hsinEntry == null)
        {
            hsinEntry = new Entry { heroId = "Hsin" };
            catalog.entries.Add(hsinEntry);
        }

        hsinEntry.prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Champions/Hsin/Hsin.prefab");
        hsinEntry.secondaryFormPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Champions/Hsin/Hsin-Fox.prefab");
        ConfigurePortraitTextureImporter(HsinSplashArtAssetPath);
        ConfigurePortraitTextureImporter(HsinIconAssetPath);
        hsinEntry.splashArt = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(HsinSplashArtAssetPath);
        hsinEntry.icon = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(HsinIconAssetPath);
        hsinEntry.configJson = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(HsinConfigJsonAssetPath);
        hsinEntry.damageJson = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(HsinDamageJsonAssetPath);

        Entry nakrothEntry = catalog.FindEntry("Nakroth");
        if (nakrothEntry == null)
        {
            nakrothEntry = new Entry { heroId = "Nakroth" };
            catalog.entries.Add(nakrothEntry);
        }

        nakrothEntry.prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(NakrothPrefabAssetPath);
        nakrothEntry.secondaryFormPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(NakrothShowPrefabAssetPath);
        ConfigurePortraitTextureImporter(NakrothSplashArtAssetPath);
        ConfigurePortraitTextureImporter(NakrothIconAssetPath);
        nakrothEntry.splashArt = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(NakrothSplashArtAssetPath);
        nakrothEntry.icon = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(NakrothIconAssetPath);
        nakrothEntry.configJson = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(NakrothConfigJsonAssetPath);
        nakrothEntry.damageJson = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(NakrothDamageJsonAssetPath);

        Entry mundoEntry = catalog.FindEntry("Dr.Mundo");
        if (mundoEntry == null)
        {
            mundoEntry = new Entry { heroId = "Dr.Mundo" };
            catalog.entries.Add(mundoEntry);
        }

        mundoEntry.prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(DrMundoPrefabAssetPath);
        ConfigurePortraitTextureImporter(DrMundoSplashArtAssetPath);
        ConfigurePortraitTextureImporter(DrMundoIconAssetPath);
        mundoEntry.splashArt = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(DrMundoSplashArtAssetPath);
        mundoEntry.icon = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(DrMundoIconAssetPath);
        mundoEntry.configJson = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(DrMundoConfigJsonAssetPath);
        mundoEntry.damageJson = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(DrMundoDamageJsonAssetPath);

        catalog.sharedHitVfxPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Champions/Hsin/VFX/Hit.prefab");
        catalog.spawnDropVfxPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Eric VFX Studio/Free Game VFX/Prefab/FX_LootDrop_Blue.prefab");

        UnityEditor.EditorUtility.SetDirty(catalog);
        UnityEditor.AssetDatabase.SaveAssets();
        cached = catalog;
        Debug.Log($"[ChampionCatalog] Đã đồng bộ '{AssetPath}' (Hsin={(hsinEntry.prefab != null)}, Nakroth={(nakrothEntry.prefab != null)}, Dr.Mundo={(mundoEntry.prefab != null)}, HitVfx={(catalog.sharedHitVfxPrefab != null)}, SpawnDropVfx={(catalog.spawnDropVfxPrefab != null)}).");
        return catalog;
    }

    private static void ConfigurePortraitTextureImporter(string assetPath)
    {
        var importer = UnityEditor.AssetImporter.GetAtPath(assetPath) as UnityEditor.TextureImporter;
        if (importer == null) return;

        bool changed = false;
        if (importer.textureType != UnityEditor.TextureImporterType.Sprite)
        {
            importer.textureType = UnityEditor.TextureImporterType.Sprite;
            changed = true;
        }
        if (importer.spriteImportMode != UnityEditor.SpriteImportMode.Single)
        {
            importer.spriteImportMode = UnityEditor.SpriteImportMode.Single;
            changed = true;
        }
        if (importer.mipmapEnabled)
        {
            importer.mipmapEnabled = false;
            changed = true;
        }
        if (!importer.isReadable)
        {
            importer.isReadable = true;
            changed = true;
        }
        if (changed)
            importer.SaveAndReimport();
    }
#endif
}
