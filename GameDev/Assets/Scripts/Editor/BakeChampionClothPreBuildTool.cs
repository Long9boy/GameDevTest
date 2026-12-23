using System.Collections.Generic;
using System.IO;
using System.Text;
using MagicaCloth2;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Công cụ Editor giúp bake sẵn dữ liệu PreBuild cho MagicaCloth2 của tướng (Hsin &amp; Hsin-Fox)
/// vào một <see cref="PreBuildScriptableObject"/> dùng chung, đồng thời bật sẵn Distance Culling 50m
/// ở chế độ KeepMesh + CameraCulling Keep (tránh giật khi qua ranh giới 50m/100m).
/// Tích hợp bộ kiểm tra bắt buộc trước &amp; sau khi bake:
/// - Cấm trùng lặp xương (race-write) giữa các BoneCloth trong cùng prefab.
/// - Bảo vệ tuyệt đối giá trị <c>reductionSetting.simpleDistance</c> (Mesh_Cloth = 0.0085, mọi BoneCloth = 0).
/// </summary>
public static class BakeChampionClothPreBuildTool
{
    private const string HsinPrefabPath = "Assets/Champions/Hsin/Hsin.prefab";
    private const string HsinFoxPrefabPath = "Assets/Champions/Hsin/Hsin-Fox.prefab";
    private const string PreBuildAssetPath = "Assets/Champions/Hsin/Data/Hsin_MagicaPreBuild.asset";

    public const float ExpectedHsinMeshClothSimpleDistance = 0.0085f;
    public const float ExpectedBoneClothSimpleDistance = 0f;
    private const float SimpleDistanceTolerance = 1e-6f;

    [MenuItem("Tools/Performance/Validate Hsin MagicaCloth Setup")]
    public static void ValidateHsinMagicaClothSetup()
    {
        bool hsinOk = ValidatePrefabAtPath(HsinPrefabPath);
        bool foxOk = ValidatePrefabAtPath(HsinFoxPrefabPath);
        if (hsinOk && foxOk)
        {
            Debug.Log("[BakeChampionClothPreBuildTool] Xác minh Hsin & Hsin-Fox ĐẠT: 0 xương BoneCloth trùng lặp và 100% simpleDistance đúng chuẩn.");
        }
    }

    [MenuItem("Tools/Performance/Bake Hsin MagicaCloth PreBuild (50m Culling)")]
    public static void BakeHsinPreBuild()
    {
        EnsureDirectory(Path.GetDirectoryName(PreBuildAssetPath));

        PreBuildScriptableObject sharedAsset = AssetDatabase.LoadAssetAtPath<PreBuildScriptableObject>(PreBuildAssetPath);
        if (sharedAsset == null)
        {
            sharedAsset = ScriptableObject.CreateInstance<PreBuildScriptableObject>();
            AssetDatabase.CreateAsset(sharedAsset, PreBuildAssetPath);
        }

        int totalCloths = 0;
        int succeededCloths = 0;

        bool hsinBaked = BakePrefab(HsinPrefabPath, sharedAsset, ref totalCloths, ref succeededCloths);
        bool foxBaked = BakePrefab(HsinFoxPrefabPath, sharedAsset, ref totalCloths, ref succeededCloths);

        if (hsinBaked || foxBaked)
        {
            EditorUtility.SetDirty(sharedAsset);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        Debug.Log($"[BakeChampionClothPreBuildTool] Hoàn tất bake MagicaCloth PreBuild: {succeededCloths}/{totalCloths} cloth đang bật thành công. Asset: {PreBuildAssetPath}");
    }

    /// <summary>
    /// Kiểm tra toàn bộ BoneCloth / BoneSpring đang bật trong prefab không có rootBone bị khai báo trùng
    /// và không có bất kỳ Transform con nào bị 2 BoneCloth cùng mô phỏng (gây race-write).
    /// </summary>
    public static bool ValidateNoDuplicateBoneClothTransforms(GameObject root, string prefabPath, out string errorReport)
    {
        errorReport = string.Empty;
        if (root == null)
        {
            errorReport = $"Prefab root null: '{prefabPath}'.";
            return false;
        }

        MagicaCloth[] cloths = root.GetComponentsInChildren<MagicaCloth>(true);
        var boneOwners = new Dictionary<Transform, string>(256);
        var sb = new StringBuilder();
        int errorCount = 0;

        for (int i = 0; i < cloths.Length; i++)
        {
            MagicaCloth cloth = cloths[i];
            if (cloth == null || !cloth.gameObject.activeInHierarchy || !cloth.enabled)
                continue;

            ClothSerializeData sdata = cloth.SerializeData;
            if (sdata == null)
                continue;

            bool isBoneCloth = sdata.clothType == ClothProcess.ClothType.BoneCloth
                               || sdata.clothType == ClothProcess.ClothType.BoneSpring;
            if (!isBoneCloth)
                continue;

            List<Transform> roots = sdata.rootBones;
            if (roots == null || roots.Count == 0)
                continue;

            var seenInSameCloth = new HashSet<Transform>();
            var stack = new Stack<Transform>(32);

            for (int r = 0; r < roots.Count; r++)
            {
                Transform rootBone = roots[r];
                if (rootBone == null)
                    continue;

                if (!seenInSameCloth.Add(rootBone))
                {
                    errorCount++;
                    sb.AppendLine($"  - [{cloth.name}] rootBone bị lặp trong cùng component: '{GetTransformPath(root.transform, rootBone)}'");
                    continue;
                }

                stack.Clear();
                stack.Push(rootBone);
                while (stack.Count > 0)
                {
                    Transform current = stack.Pop();
                    if (current == null) continue;

                    if (boneOwners.TryGetValue(current, out string previousOwner))
                    {
                        errorCount++;
                        sb.AppendLine($"  - Xương trùng lặp '{GetTransformPath(root.transform, current)}': thuộc cả '{previousOwner}' và '{cloth.name}'");
                    }
                    else
                    {
                        boneOwners.Add(current, cloth.name);
                    }

                    int childCount = current.childCount;
                    for (int c = childCount - 1; c >= 0; c--)
                        stack.Push(current.GetChild(c));
                }
            }
        }

        if (errorCount > 0)
        {
            errorReport = $"[BakeChampionClothPreBuildTool] Phát hiện {errorCount} lỗi trùng xương BoneCloth trong '{prefabPath}':\n{sb}";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Xác minh bất biến <c>reductionSetting.simpleDistance</c> không bị thay đổi:
    /// - <c>Mesh_Cloth</c> trên Hsin.prefab phải giữ đúng 0.0085.
    /// - Toàn bộ BoneCloth / BoneSpring phải giữ đúng 0.
    /// </summary>
    public static bool ValidateSimpleDistanceBaseline(GameObject root, string prefabPath, out string errorReport)
    {
        errorReport = string.Empty;
        if (root == null)
        {
            errorReport = $"Prefab root null: '{prefabPath}'.";
            return false;
        }

        MagicaCloth[] cloths = root.GetComponentsInChildren<MagicaCloth>(true);
        var sb = new StringBuilder();
        int errorCount = 0;

        for (int i = 0; i < cloths.Length; i++)
        {
            MagicaCloth cloth = cloths[i];
            if (cloth == null || cloth.SerializeData == null || cloth.SerializeData.reductionSetting == null)
                continue;

            float actual = cloth.SerializeData.reductionSetting.simpleDistance;
            if (cloth.SerializeData.clothType == ClothProcess.ClothType.MeshCloth && cloth.name == "Mesh_Cloth")
            {
                if (Mathf.Abs(actual - ExpectedHsinMeshClothSimpleDistance) > SimpleDistanceTolerance)
                {
                    errorCount++;
                    sb.AppendLine($"  - [{cloth.name}] simpleDistance={actual} khác mốc chuẩn {ExpectedHsinMeshClothSimpleDistance}");
                }
            }
            else if (cloth.SerializeData.clothType == ClothProcess.ClothType.BoneCloth
                     || cloth.SerializeData.clothType == ClothProcess.ClothType.BoneSpring)
            {
                if (Mathf.Abs(actual - ExpectedBoneClothSimpleDistance) > SimpleDistanceTolerance)
                {
                    errorCount++;
                    sb.AppendLine($"  - [{cloth.name}] simpleDistance={actual} khác mốc chuẩn {ExpectedBoneClothSimpleDistance}");
                }
            }
        }

        if (errorCount > 0)
        {
            errorReport = $"[BakeChampionClothPreBuildTool] Vi phạm bảo vệ simpleDistance trong '{prefabPath}':\n{sb}";
            return false;
        }

        return true;
    }

    private static bool ValidatePrefabAtPath(string prefabPath)
    {
        if (string.IsNullOrEmpty(prefabPath) || AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null)
        {
            Debug.LogWarning($"[BakeChampionClothPreBuildTool] Không tìm thấy prefab: {prefabPath}");
            return false;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            bool noDup = ValidateNoDuplicateBoneClothTransforms(root, prefabPath, out string dupError);
            if (!noDup) Debug.LogError(dupError);

            bool sdOk = ValidateSimpleDistanceBaseline(root, prefabPath, out string sdError);
            if (!sdOk) Debug.LogError(sdError);

            return noDup && sdOk;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static bool BakePrefab(string prefabPath, PreBuildScriptableObject sharedAsset, ref int total, ref int succeeded)
    {
        if (string.IsNullOrEmpty(prefabPath) || AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null)
        {
            Debug.LogWarning($"[BakeChampionClothPreBuildTool] Không tìm thấy prefab: {prefabPath}");
            return false;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            if (!ValidateNoDuplicateBoneClothTransforms(root, prefabPath, out string dupError))
            {
                Debug.LogError($"{dupError}Hủy bake '{prefabPath}' để tránh lưu PreBuild chứa xương xung đột.");
                return false;
            }

            if (!ValidateSimpleDistanceBaseline(root, prefabPath, out string sdError))
            {
                Debug.LogError($"{sdError}Hủy bake '{prefabPath}' để bảo vệ simpleDistance.");
                return false;
            }

            MagicaCloth[] cloths = root.GetComponentsInChildren<MagicaCloth>(true);
            var simpleDistanceSnapshot = new Dictionary<MagicaCloth, float>(cloths.Length);
            for (int i = 0; i < cloths.Length; i++)
            {
                if (cloths[i] != null && cloths[i].SerializeData?.reductionSetting != null)
                    simpleDistanceSnapshot[cloths[i]] = cloths[i].SerializeData.reductionSetting.simpleDistance;
            }

            for (int i = 0; i < cloths.Length; i++)
            {
                MagicaCloth cloth = cloths[i];
                if (cloth == null || !cloth.gameObject.activeInHierarchy || !cloth.enabled)
                    continue;
                total++;

                // Bật sẵn Distance Culling 50m ở chế độ KeepMesh + CameraCulling Keep trong prefab.
                CullingSettings culling = cloth.SerializeData.cullingSettings;
                if (culling != null)
                {
                    culling.distanceCullingLength.SetValue(true, ChampionClothUtility.ClothSimulationRadius);
                    culling.distanceCullingFadeRatio = ChampionClothUtility.DefaultDistanceFadeRatio;
                    culling.distanceCullingKeepMesh = true;
                    culling.cameraCullingMode = CullingSettings.CameraCullingMode.Keep;
                }

                PreBuildSerializeData preBuild = cloth.GetSerializeData2().preBuildData;
                preBuild.enabled = true;
                preBuild.preBuildScriptableObject = sharedAsset;
                if (string.IsNullOrEmpty(preBuild.buildId))
                    preBuild.buildId = PreBuildSerializeData.GenerateBuildID();

                ResultCode result = PreBuildDataCreation.CreatePreBuildData(cloth, useNewSaveDialog: false);
                if (result.IsSuccess())
                {
                    succeeded++;
                }
                else
                {
                    preBuild.enabled = false;
                    Debug.LogError($"[BakeChampionClothPreBuildTool] Lỗi bake '{cloth.name}' trong '{prefabPath}': {result.GetResultString()}");
                }
            }

            // Bảo vệ hậu kiểm: đảm bảo không có bất kỳ cloth nào bị thay đổi simpleDistance trong lúc bake.
            foreach (KeyValuePair<MagicaCloth, float> kv in simpleDistanceSnapshot)
            {
                float after = kv.Key.SerializeData.reductionSetting.simpleDistance;
                if (Mathf.Abs(after - kv.Value) > SimpleDistanceTolerance)
                {
                    Debug.LogError($"[BakeChampionClothPreBuildTool] simpleDistance của '{kv.Key.name}' trong '{prefabPath}' bị lệch ({kv.Value} -> {after}). Hủy lưu prefab!");
                    return false;
                }
            }

            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static string GetTransformPath(Transform root, Transform target)
    {
        if (target == null) return "(null)";
        if (root == null || target == root) return target.name;

        var parts = new List<string>(8);
        Transform current = target;
        while (current != null && current != root)
        {
            parts.Add(current.name);
            current = current.parent;
        }
        parts.Reverse();
        return string.Join("/", parts);
    }

    private static void EnsureDirectory(string assetDir)
    {
        if (string.IsNullOrEmpty(assetDir) || AssetDatabase.IsValidFolder(assetDir))
            return;

        string normalized = assetDir.Replace('\\', '/');
        string[] parts = normalized.Split('/');
        string current = parts[0];
        for (int i = 1; i < parts.Length; i++)
        {
            string next = current + "/" + parts[i];
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(current, parts[i]);
            current = next;
        }
    }
}
