using Game.Wad;
using UnityEngine;

/// <summary>
/// Runtime asset manifest stored under Resources so banner prefabs, textures, and shaders
/// are guaranteed to be included and loadable in both Editor and standalone builds.
/// </summary>
[CreateAssetMenu(fileName = "BannerRuntimeAssets", menuName = "Game/Banner Runtime Assets")]
public class BannerRuntimeAssets : ScriptableObject
{
    public const string ResourcePath = "BannerRuntimeAssets";

    [Header("Banner Prefab")]
    public GameObject bannerPrefab;

    [Header("Banner Cloth Textures (lambert2SG)")]
    public Texture2D neutralClothTexture;
    public Texture2D redClothTexture;
    public Texture2D blueClothTexture;

    [Header("Billboard Flag Textures")]
    public Texture2D neutralFlagTexture;
    public Texture2D redFlagTexture;
    public Texture2D blueFlagTexture;

    [Header("VFX Shaders")]
    public Shader captureRingShader;
    public Shader captureAuraShader;
    public Shader billboardShader;

    private static BannerRuntimeAssets cached;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        cached = null;
    }

    public static BannerRuntimeAssets Load()
    {
        if (cached == null && WadContentManager.IsWadModeActive)
        {
            cached = WadContentManager.GetBannerRuntimeAssets();
        }
        if (cached == null)
        {
            cached = Resources.Load<BannerRuntimeAssets>(ResourcePath);
        }
        return cached;
    }

    public static void SetCached(BannerRuntimeAssets asset)
    {
        if (asset != null)
            cached = asset;
    }

    public static void ClearCache()
    {
        cached = null;
    }
}
