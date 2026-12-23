using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MagicaCloth2;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Tối ưu Mesh_Cloth của Hsin theo phương án 2 (giữ chất lượng chống xuyên chân của Mesh_Cloth
/// nhưng giảm mạnh tải CPU/runtime startup):
/// 1) Bật Mesh_Cloth, tắt Bone_Cloth và dọn các object test Bone_Cloth_Front / Bone_Cloth_Ribbons.
/// 2) Đặt Reduction Setting -> Simple Distance = 0.0085 (giữ nguyên toàn bộ paint SelectionData đã vẽ).
/// 3) Tắt Self Collision (FullMesh -> None) — tiết kiệm CPU lớn nhất.
/// 4) Tăng nhẹ Radius từ 0.002 -> 0.005 m để giữ an toàn chống xuyên chân ở lưới giảm đỉnh.
/// 5) Bật Distance Culling (30 m) và bake sẵn Pre-Build cho toàn bộ MagicaCloth đang bật trên Hsin.
/// 6) Thêm/cập nhật MagicaSettings (60 Hz, Max Simulation Count Per Frame = 2) vào scene đang mở.
/// </summary>
[InitializeOnLoad]
public static class HsinMeshClothOptimizer
{
    public const string HsinPrefabPath = "Assets/Champions/Hsin/Hsin.prefab";
    public const string PreBuildAssetPath = "Assets/Champions/Hsin/Data/Hsin_MagicaPreBuild.asset";
    private const string RunOnceFlagPath = "Temp/run_hsin_meshcloth_opt.flag";
    private const string BackupPath = "Logs/Hsin.prefab.before_meshcloth_opt.bak";
    private const string LogPath = "Logs/HsinMeshClothOpt.log";

    public const float TargetSimpleDistance = 0.0085f;
    public const float TargetShapeDistance = 0.0f;
    public const float TargetMeshClothRadius = 0.005f;
    public const float TargetDistanceCulling = 30.0f;
    public const int TargetSimulationFrequency = 60;
    public const int TargetMaxSimCountPerFrame = 2;

    static HsinMeshClothOptimizer()
    {
        EditorApplication.delayCall += OnEditorDelayCall;
    }

    private static void OnEditorDelayCall()
    {
        if (!File.Exists(RunOnceFlagPath))
            return;

        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorApplication.delayCall += OnEditorDelayCall;
            return;
        }

        try
        {
            File.Delete(RunOnceFlagPath);
        }
        catch
        {
            // Ignore cleanup errors
        }

        OptimizeMeshCloth();
    }

    [MenuItem("Tools/Hsin/Optimize Mesh_Cloth (SimpleDist 0.0085)")]
    public static void OptimizeMeshCloth()
    {
        var log = new StringBuilder();
        log.AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] Optimizing Hsin Mesh_Cloth (Simple Distance = {TargetSimpleDistance:F4})...");

        // Backup 1 lần trước khi sửa
        try
        {
            if (!File.Exists(BackupPath) && File.Exists(HsinPrefabPath))
            {
                string dir = Path.GetDirectoryName(BackupPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.Copy(HsinPrefabPath, BackupPath, overwrite: false);
                log.AppendLine($"Created backup at: {BackupPath}");
            }
        }
        catch (Exception ex)
        {
            log.AppendLine($"WARNING: Could not create backup: {ex.Message}");
        }

        var prefabStage = PrefabStageUtility.GetCurrentPrefabStage();
        bool editingOpenStage = prefabStage != null && string.Equals(prefabStage.assetPath, HsinPrefabPath, StringComparison.OrdinalIgnoreCase);

        GameObject root = editingOpenStage
            ? prefabStage.prefabContentsRoot
            : PrefabUtility.LoadPrefabContents(HsinPrefabPath);

        if (root == null)
        {
            string err = $"[HsinMeshClothOptimizer] Cannot load prefab at {HsinPrefabPath}";
            Debug.LogError(err);
            WriteLog(err);
            return;
        }

        try
        {
            // 1) Dọn object test Bone_Cloth_Front / Bone_Cloth_Ribbons và tắt Bone_Cloth
            DestroyChildIfExists(root.transform, "Bone_Cloth_Front", log);
            DestroyChildIfExists(root.transform, "Bone_Cloth_Ribbons", log);

            var boneClothTr = root.transform.Find("Bone_Cloth");
            if (boneClothTr != null)
            {
                boneClothTr.gameObject.SetActive(false);
                log.AppendLine("Disabled Bone_Cloth.");
            }

            // 2) Tối ưu Mesh_Cloth
            var meshClothTr = root.transform.Find("Mesh_Cloth");
            if (meshClothTr == null)
            {
                throw new InvalidOperationException("Không tìm thấy GameObject con 'Mesh_Cloth' trong Hsin.prefab.");
            }

            meshClothTr.gameObject.SetActive(true);
            var meshCloth = meshClothTr.GetComponent<MagicaCloth>();
            if (meshCloth == null)
            {
                throw new InvalidOperationException("Không tìm thấy component MagicaCloth trên 'Mesh_Cloth'.");
            }

            meshCloth.enabled = true;
            var sdata = meshCloth.SerializeData;
            sdata.clothType = ClothProcess.ClothType.MeshCloth;
            sdata.reductionSetting.simpleDistance = TargetSimpleDistance;
            sdata.reductionSetting.shapeDistance = TargetShapeDistance;

            // Tắt Self Collision (FullMesh -> None) để giảm tải CPU lớn nhất
            sdata.selfCollisionConstraint.selfMode = SelfCollisionConstraint.SelfCollisionMode.None;
            sdata.selfCollisionConstraint.syncMode = SelfCollisionConstraint.SelfCollisionMode.None;

            // Tăng nhẹ Radius từ 0.002 -> 0.005 m để giữ chống xuyên tốt ở mật độ lưới 0.0085
            sdata.radius.SetValue(TargetMeshClothRadius);

            // Giữ Point mode (nhanh hơn Edge 2-3x vì lưới 0.0085 vẫn rất mịn) và giữ toàn bộ 13 collider cho cả váy + tay áo
            sdata.colliderCollisionConstraint.mode = ColliderCollisionConstraint.Mode.Point;
            sdata.DataValidate();
            EditorUtility.SetDirty(meshCloth);

            log.AppendLine($"Configured Mesh_Cloth: simpleDistance={TargetSimpleDistance:F4}, shapeDistance={TargetShapeDistance:F4}, selfCollision=None, radius={TargetMeshClothRadius:F3}m, colMode=Point (colliders={sdata.colliderCollisionConstraint.colliderList.Count}).");

            // 3) Chuẩn bị PreBuildScriptableObject chung cho Hsin
            var preBuildAsset = GetOrCreatePreBuildAsset();

            // 4) Bật Distance Culling (30m) + bake Pre-Build cho tất cả MagicaCloth đang active trên Hsin
            var allCloths = root.GetComponentsInChildren<MagicaCloth>(true);
            var usedBuildIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cloth in allCloths)
            {
                if (cloth == null) continue;

                // Bật Distance Culling cho mọi cloth component trên Hsin
                cloth.SerializeData.cullingSettings.cameraCullingMode = CullingSettings.CameraCullingMode.AnimatorLinkage;
                cloth.SerializeData.cullingSettings.distanceCullingLength.SetValue(true, TargetDistanceCulling);
                cloth.SerializeData.cullingSettings.distanceCullingFadeRatio = 0.2f;
                cloth.SerializeData.DataValidate();

                var pb = cloth.GetSerializeData2().preBuildData;
                if (!cloth.gameObject.activeInHierarchy || !cloth.enabled)
                {
                    pb.enabled = false;
                    EditorUtility.SetDirty(cloth);
                    continue;
                }

                // Đảm bảo buildId không rỗng và không trùng nhau giữa các component
                if (string.IsNullOrEmpty(pb.buildId) || !usedBuildIds.Add(pb.buildId))
                {
                    string newId;
                    do
                    {
                        newId = PreBuildSerializeData.GenerateBuildID();
                    } while (!usedBuildIds.Add(newId));
                    pb.buildId = newId;
                }

                pb.preBuildScriptableObject = preBuildAsset;
                pb.enabled = true;

                var pbResult = PreBuildDataCreation.CreatePreBuildData(cloth, useNewSaveDialog: false);
                if (pbResult.IsSuccess())
                {
                    var shareData = preBuildAsset.GetPreBuildData(pb.buildId);
                    int vCount = shareData?.proxyMesh?.localPositions?.count ?? -1;
                    int tCount = shareData?.proxyMesh?.triangles?.count ?? -1;
                    log.AppendLine($"  [Pre-Build OK] {cloth.name} (id={pb.buildId}): proxyVerts={vCount}, proxyTris={tCount}");
                }
                else
                {
                    pb.enabled = false;
                    log.AppendLine($"  [Pre-Build WARN] {cloth.name}: {pbResult.GetResultString()} (fallback runtime build)");
                }

                EditorUtility.SetDirty(cloth);
            }

            EditorUtility.SetDirty(preBuildAsset);

            if (editingOpenStage)
            {
                EditorSceneManager.MarkSceneDirty(prefabStage.scene);
                AssetDatabase.SaveAssets();
                log.AppendLine("Applied directly to open Prefab Stage (nhớ bấm Ctrl+S để lưu Hsin.prefab nếu chưa bật Auto Save).");
            }
            else
            {
                PrefabUtility.SaveAsPrefabAsset(root, HsinPrefabPath);
                AssetDatabase.SaveAssets();
                log.AppendLine($"Saved updated prefab: {HsinPrefabPath}");
            }

            // 5) Thêm/cập nhật MagicaSettings (60 Hz, Max 2 steps/frame) cho scene đang mở (nếu có)
            EnsureMagicaSettingsInLoadedScenes(log);

            Debug.Log(log.ToString());
            WriteLog(log.ToString());
        }
        catch (Exception ex)
        {
            log.AppendLine($"ERROR: {ex}");
            Debug.LogError($"[HsinMeshClothOptimizer] {ex}");
            WriteLog(log.ToString());
        }
        finally
        {
            if (!editingOpenStage)
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }

    [MenuItem("Tools/Hsin/Add MagicaSettings (60Hz) to Open Scene")]
    public static void AddMagicaSettingsMenu()
    {
        var log = new StringBuilder();
        EnsureMagicaSettingsInLoadedScenes(log);
        Debug.Log(log.ToString());
    }

    [MenuItem("Tools/Hsin/Revert Mesh_Cloth Backup")]
    public static void RevertMeshClothBackup()
    {
        if (!File.Exists(BackupPath))
        {
            Debug.LogWarning($"[HsinMeshClothOptimizer] Không tìm thấy file backup tại {BackupPath}");
            return;
        }

        File.Copy(BackupPath, HsinPrefabPath, overwrite: true);
        AssetDatabase.ImportAsset(HsinPrefabPath, ImportAssetOptions.ForceUpdate);
        AssetDatabase.Refresh();
        Debug.Log($"[HsinMeshClothOptimizer] Đã khôi phục {HsinPrefabPath} từ {BackupPath}");
    }

    private static void EnsureMagicaSettingsInLoadedScenes(StringBuilder log)
    {
        int sceneCount = SceneManager.sceneCount;
        bool updatedAny = false;
        for (int i = 0; i < sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded || string.IsNullOrEmpty(scene.path) || !scene.path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                continue;

            MagicaSettings settings = null;
            foreach (var rootGo in scene.GetRootGameObjects())
            {
                settings = rootGo.GetComponentInChildren<MagicaSettings>(true);
                if (settings != null) break;
            }

            if (settings == null)
            {
                var go = new GameObject("MagicaSettings");
                SceneManager.MoveGameObjectToScene(go, scene);
                settings = go.AddComponent<MagicaSettings>();
                log.AppendLine($"Added MagicaSettings GameObject to scene '{scene.path}'.");
            }

            settings.refreshMode = MagicaSettings.RefreshMode.OnAwake;
            settings.simulationFrequency = TargetSimulationFrequency;
            settings.maxSimulationCountPerFrame = TargetMaxSimCountPerFrame;
            settings.splitProxyMeshVertexCount = 300;
            EditorUtility.SetDirty(settings);
            EditorSceneManager.MarkSceneDirty(scene);
            log.AppendLine($"Configured MagicaSettings in '{scene.name}': freq={TargetSimulationFrequency}Hz, maxSimPerFrame={TargetMaxSimCountPerFrame}, splitVerts=300.");
            updatedAny = true;
        }

        if (!updatedAny)
        {
            log.AppendLine("No loaded .unity scene found for MagicaSettings (bạn có thể chạy Tools -> Hsin -> Add MagicaSettings (60Hz) to Open Scene khi mở scene).");
        }
    }

    private static PreBuildScriptableObject GetOrCreatePreBuildAsset()
    {
        var asset = AssetDatabase.LoadAssetAtPath<PreBuildScriptableObject>(PreBuildAssetPath);
        if (asset != null)
            return asset;

        string dir = Path.GetDirectoryName(PreBuildAssetPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        asset = ScriptableObject.CreateInstance<PreBuildScriptableObject>();
        AssetDatabase.CreateAsset(asset, PreBuildAssetPath);
        AssetDatabase.SaveAssets();
        return asset;
    }

    private static void DestroyChildIfExists(Transform parent, string childName, StringBuilder log)
    {
        var child = parent.Find(childName);
        if (child != null)
        {
            UnityEngine.Object.DestroyImmediate(child.gameObject);
            log.AppendLine($"Removed temporary child '{childName}'.");
        }
    }

    private static void WriteLog(string content)
    {
        try
        {
            string dir = Path.GetDirectoryName(LogPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(LogPath, content, Encoding.UTF8);
        }
        catch
        {
            // Ignore logging errors
        }
    }
}
