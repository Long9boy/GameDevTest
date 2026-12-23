#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace GameDev.EditorTools
{
    /// <summary>
    /// Tự động cấu hình TextureImporter chuẩn Sprite + 9-slice border cho toàn bộ ảnh UI trong Assets/Resources/UI/
    /// để hiển thị sắc nét tuyệt đối cả trong Unity Editor lẫn bản build Standalone.
    /// </summary>
    public sealed class UIAssetImportPostprocessor : AssetPostprocessor
    {
        private const string UIResourcesRoot = "Assets/Resources/UI/";

        private void OnPreprocessTexture()
        {
            if (string.IsNullOrEmpty(assetPath) || !assetPath.StartsWith(UIResourcesRoot, StringComparison.OrdinalIgnoreCase))
                return;

            var importer = assetImporter as TextureImporter;
            if (importer == null)
                return;

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.mipmapEnabled = false;
            importer.sRGBTexture = true;
            importer.alphaIsTransparency = true;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.npotScale = TextureImporterNPOTScale.None;

            string fileName = System.IO.Path.GetFileNameWithoutExtension(assetPath).ToLowerInvariant();

            if (assetPath.IndexOf("/Backgrounds/", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                importer.maxTextureSize = 2048;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.alphaIsTransparency = false;
            }
            else if (assetPath.IndexOf("/Crests/", StringComparison.OrdinalIgnoreCase) >= 0
                  || assetPath.IndexOf("/Frames/", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                importer.maxTextureSize = 1024;
            }
            else
            {
                importer.maxTextureSize = 512;
            }

            // Cấu hình 9-slice borders chính xác cho bộ UI Kit
            Vector4 border = ResolveNineSliceBorder(fileName);
            if (border != Vector4.zero)
            {
                importer.spriteBorder = border;
            }
        }

        private static Vector4 ResolveNineSliceBorder(string fileName)
        {
            switch (fileName)
            {
                case "panel_obsidian_gold":
                    return new Vector4(48f, 48f, 48f, 48f);
                case "panel_subcard":
                    return new Vector4(32f, 32f, 32f, 32f);
                case "panel_team_blue":
                case "panel_team_red":
                    return new Vector4(44f, 44f, 44f, 44f);
                case "btn_gold_primary":
                case "btn_azure_action":
                case "btn_emerald_confirm":
                case "btn_crimson_danger":
                case "btn_slate_secondary":
                    return new Vector4(32f, 20f, 32f, 20f);
                case "input_recessed":
                    return new Vector4(24f, 16f, 24f, 16f);
                case "bar_track":
                    return new Vector4(16f, 10f, 16f, 10f);
                case "bar_fill_gloss":
                    return new Vector4(12f, 8f, 12f, 8f);
                case "pill_badge":
                    return new Vector4(28f, 16f, 28f, 16f);
                case "toggle_track":
                    return new Vector4(28f, 28f, 28f, 28f);
                default:
                    return Vector4.zero;
            }
        }

        [MenuItem("Tools/UI/Reimport All UI Sprites")]
        public static void ReimportAllUISprites()
        {
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/Resources/UI" });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[UIAssetImportPostprocessor] Đã reimport {guids.Length} sprite UI.");
        }
    }
}
#endif
