#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace Nakroth15010.Editor
{
    [InitializeOnLoad]
    public static class NakrothHdrpSetupTool
    {
        private const string NakrothRoot = "Assets/Champions/Nakroth";
        private const string FlagFilePath = "Temp/run_nakroth_hdrp_verify.flag";
        private const string ReportLogPath = "Logs/NakrothHdrpVerification.log";

        static NakrothHdrpSetupTool()
        {
            if (File.Exists(FlagFilePath))
            {
                EditorApplication.delayCall += RunFlagTriggeredVerification;
            }
        }

        private static void RunFlagTriggeredVerification()
        {
            if (!File.Exists(FlagFilePath))
                return;

            try
            {
                File.Delete(FlagFilePath);
            }
            catch
            {
                // Ignore if already deleted
            }

            ValidateAndFinalizeHdrpAssets(interactive: false);
        }

        [MenuItem("Tools/Nakroth 15010/Validate & Finalize HDRP Assets", false, 50)]
        public static void ValidateAndFinalizeMenu()
        {
            ValidateAndFinalizeHdrpAssets(interactive: true);
        }

        public static void ValidateAndFinalizeHdrpAssets(bool interactive)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"[Nakroth HDRP Verification] {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"Root: {NakrothRoot}");

            int totalMaterials = 0;
            int validatedHdrpStandard = 0;
            int customHdrpAoV = 0;
            int errorMaterials = 0;
            var distinctShaders = new HashSet<Shader>();
            var shaderCompileErrors = new List<string>();
            var badMaterials = new List<string>();

            // 1. Validate all materials under Assets/Champions/Nakroth/Material
            string[] matGuids = AssetDatabase.FindAssets("t:Material", new[] { NakrothRoot + "/Material" });
            foreach (string guid in matGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null) continue;
                totalMaterials++;

                Shader sh = mat.shader;
                if (sh == null)
                {
                    errorMaterials++;
                    badMaterials.Add($"{path} -> NULL shader");
                    continue;
                }

                distinctShaders.Add(sh);
                string shName = sh.name ?? string.Empty;

                if (shName.Contains("InternalErrorShader") ||
                    shName.StartsWith("Universal Render Pipeline", StringComparison.OrdinalIgnoreCase) ||
                    shName.StartsWith("AoV/URP", StringComparison.OrdinalIgnoreCase))
                {
                    errorMaterials++;
                    badMaterials.Add($"{path} -> Incompatible shader: {shName}");
                    continue;
                }

                if (shName == "HDRP/Lit" || shName == "HDRP/Unlit")
                {
                    if (HDMaterial.ValidateMaterial(mat))
                    {
                        EditorUtility.SetDirty(mat);
                        validatedHdrpStandard++;
                    }
                }
                else if (shName.StartsWith("AoV/HDRP", StringComparison.Ordinal))
                {
                    customHdrpAoV++;
                }
            }

            // 2. Check every referenced shader for compile errors
            foreach (Shader sh in distinctShaders)
            {
                if (sh != null && ShaderUtil.ShaderHasError(sh))
                {
                    shaderCompileErrors.Add($"{sh.name} ({AssetDatabase.GetAssetPath(sh)})");
                }
            }

            // 3. Validate all prefabs for missing scripts & ensure HDRP Camera/Light additional data
            string[] prefabGuids = AssetDatabase.FindAssets("t:Prefab", new[] { NakrothRoot + "/Prefab" });
            int totalPrefabs = 0;
            int prefabsWithMissingScripts = 0;
            int updatedHdrpComponents = 0;
            var missingScriptPrefabs = new List<string>();

            foreach (string guid in prefabGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                GameObject prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefabAsset == null) continue;
                totalPrefabs++;

                int missingCount = CountMissingScriptsRecursive(prefabAsset);
                if (missingCount > 0)
                {
                    prefabsWithMissingScripts++;
                    missingScriptPrefabs.Add($"{path} ({missingCount} missing scripts)");
                }

                bool hasLight = prefabAsset.GetComponentInChildren<Light>(true) != null;
                bool hasCamera = prefabAsset.GetComponentInChildren<Camera>(true) != null;
                if (hasLight || hasCamera)
                {
                    GameObject contents = PrefabUtility.LoadPrefabContents(path);
                    bool modified = false;
                    try
                    {
                        foreach (Light light in contents.GetComponentsInChildren<Light>(true))
                        {
                            if (light.GetComponent<HDAdditionalLightData>() == null)
                            {
                                light.gameObject.AddComponent<HDAdditionalLightData>();
                                modified = true;
                                updatedHdrpComponents++;
                            }
                        }

                        foreach (Camera cam in contents.GetComponentsInChildren<Camera>(true))
                        {
                            if (cam.GetComponent<HDAdditionalCameraData>() == null)
                            {
                                cam.gameObject.AddComponent<HDAdditionalCameraData>();
                                modified = true;
                                updatedHdrpComponents++;
                            }
                        }

                        if (modified)
                        {
                            PrefabUtility.SaveAsPrefabAsset(contents, path);
                            sb.AppendLine($"Updated HDRP Light/Camera data in prefab: {path}");
                        }
                    }
                    finally
                    {
                        PrefabUtility.UnloadPrefabContents(contents);
                    }
                }
            }

            if (validatedHdrpStandard > 0 || updatedHdrpComponents > 0)
            {
                AssetDatabase.SaveAssets();
            }

            ChampionCatalog.EnsureCatalogAsset();

            sb.AppendLine($"Materials scanned: {totalMaterials}");
            sb.AppendLine($"  - AoV/HDRP custom shaders: {customHdrpAoV}");
            sb.AppendLine($"  - HDRP/Lit & HDRP/Unlit validated: {validatedHdrpStandard}");
            sb.AppendLine($"  - Incompatible/error materials: {errorMaterials}");
            sb.AppendLine($"Distinct shaders used: {distinctShaders.Count}");
            foreach (Shader sh in distinctShaders)
            {
                bool hasErr = ShaderUtil.ShaderHasError(sh);
                sb.AppendLine($"  - {sh.name} [compileError={hasErr}]");
            }
            sb.AppendLine($"Shader compile errors: {shaderCompileErrors.Count}");
            sb.AppendLine($"Prefabs scanned: {totalPrefabs}");
            sb.AppendLine($"  - Prefabs with missing scripts: {prefabsWithMissingScripts}");
            sb.AppendLine($"  - HDRP Light/Camera components added: {updatedHdrpComponents}");

            if (badMaterials.Count > 0)
            {
                sb.AppendLine("Bad materials:");
                foreach (string b in badMaterials) sb.AppendLine("  * " + b);
            }
            if (shaderCompileErrors.Count > 0)
            {
                sb.AppendLine("Shader compile errors:");
                foreach (string e in shaderCompileErrors) sb.AppendLine("  * " + e);
            }
            if (missingScriptPrefabs.Count > 0)
            {
                sb.AppendLine("Prefabs with missing scripts:");
                foreach (string m in missingScriptPrefabs) sb.AppendLine("  * " + m);
            }

            string reportText = sb.ToString();
            try
            {
                string logDir = Path.GetDirectoryName(ReportLogPath);
                if (!string.IsNullOrEmpty(logDir) && !Directory.Exists(logDir))
                    Directory.CreateDirectory(logDir);
                File.WriteAllText(ReportLogPath, reportText, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Nakroth HDRP] Could not write report log: {ex.Message}");
            }

            if (errorMaterials == 0 && shaderCompileErrors.Count == 0 && prefabsWithMissingScripts == 0)
            {
                Debug.Log($"[Nakroth HDRP] Verification PASSED: {totalMaterials} materials ({customHdrpAoV} AoV/HDRP + {validatedHdrpStandard} HDRP/Lit&Unlit), {totalPrefabs} prefabs, 0 shader errors, 0 missing scripts.");
            }
            else
            {
                Debug.LogError($"[Nakroth HDRP] Verification found issues! BadMats={errorMaterials}, ShaderErrors={shaderCompileErrors.Count}, MissingScripts={prefabsWithMissingScripts}. See {ReportLogPath}");
            }

            if (interactive)
            {
                EditorUtility.DisplayDialog(
                    "Nakroth 15010 HDRP Verification",
                    $"Materials: {totalMaterials} (AoV/HDRP: {customHdrpAoV}, HDRP Lit/Unlit: {validatedHdrpStandard}, Errors: {errorMaterials})\n" +
                    $"Shader Compile Errors: {shaderCompileErrors.Count}\n" +
                    $"Prefabs: {totalPrefabs} (Missing Scripts: {prefabsWithMissingScripts})\n" +
                    $"HDRP Light/Camera Components Added: {updatedHdrpComponents}\n\n" +
                    $"Chi tiết lưu tại: {ReportLogPath}",
                    "OK"
                );
            }
        }

        private static int CountMissingScriptsRecursive(GameObject root)
        {
            int count = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(root);
            foreach (Transform child in root.transform)
            {
                count += CountMissingScriptsRecursive(child.gameObject);
            }
            return count;
        }
    }
}
#endif
