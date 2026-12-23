using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Công cụ tối ưu thời gian tải scene World.unity hoàn toàn không làm giảm đồ họa và không thay đổi va chạm:
/// 1. Thay thế các tham chiếu *_Collider.asset dạng YAML text TRÙNG HỆT 100% HÌNH HỌC (đối chiếu từng đỉnh & từng tam giác)
///    bằng mesh nhị phân của chính FBX (bao gồm 5 prefab Ruins và 6 prefab RockFREE LOD0 — tuyệt đối không hạ sang LOD2
///    và tuyệt đối không thay thế collider có hình học khác).
/// 2. Tạo biến thể prototype không có MeshCollider cho 8 loại cành khô/đá cuội trên Terrain (21,231 instance),
///    loại bỏ hoàn toàn 8 cảnh báo "TerrainCollider: MeshCollider is not supported on terrain" và tăng tốc khởi tạo TerrainCollider
///    mà không ảnh hưởng bất kỳ prefab nào đặt trực tiếp trong scene và KHÔNG xóa BoxCollider của đá sỏi.
/// </summary>
public static class WorldLoadOptimizerTool
{
    private const string WorldScenePath = "Assets/Scenes/World.unity";
    private const string TerrainTreeNoColliderDir = "Assets/Settings/TerrainTreeVariants";
    private const float VertexPositionTolerance = 1e-4f;
    private const float VertexPositionToleranceSqr = VertexPositionTolerance * VertexPositionTolerance;
    private const float QuantizeScale = 2000f; // 0.5mm bucket for canonical triangle ordering

    private static readonly string[] TargetPrefabPaths =
    {
        "Assets/My Collection/ruins/abbey_wall_ruins/Prefabs/abbey_wall_ruins.prefab",
        "Assets/My Collection/ruins/ancient_ruins_modular/Prefabs/ancient_ruins_modular.prefab",
        "Assets/My Collection/ruins/ancient_ruins_pack/Prefabs/ancient_ruins_pack.prefab",
        "Assets/My Collection/ruins/old_church_ruins/Prefabs/old_church_ruins.prefab",
        "Assets/My Collection/ruins/stone_bridge/Prefabs/stone_bridge.prefab",
        "Assets/RockFREE/LODGroups/rock1_LOD0.prefab",
        "Assets/RockFREE/LODGroups/rock2_LOD0.prefab",
        "Assets/RockFREE/LODGroups/rock3_LOD0.prefab",
        "Assets/RockFREE/LODGroups/rock4_LOD0.prefab",
        "Assets/RockFREE/LODGroups/rock5_LOD0.prefab",
        "Assets/RockFREE/LODGroups/rock6_LOD0.prefab"
    };

    private struct QuantizedVertex : IComparable<QuantizedVertex>
    {
        public long x;
        public long y;
        public long z;

        public static QuantizedVertex From(Vector3 v)
        {
            return new QuantizedVertex
            {
                x = (long)Math.Round(v.x * QuantizeScale),
                y = (long)Math.Round(v.y * QuantizeScale),
                z = (long)Math.Round(v.z * QuantizeScale)
            };
        }

        public int CompareTo(QuantizedVertex other)
        {
            int c = x.CompareTo(other.x);
            if (c != 0) return c;
            c = y.CompareTo(other.y);
            if (c != 0) return c;
            return z.CompareTo(other.z);
        }
    }

    private struct CanonicalTriangle : IComparable<CanonicalTriangle>
    {
        public QuantizedVertex q0;
        public QuantizedVertex q1;
        public QuantizedVertex q2;
        public Vector3 p0;
        public Vector3 p1;
        public Vector3 p2;

        // Xoay vòng (a,b,c) -> (b,c,a) -> (c,a,b) để giữ nguyên chiều pháp tuyến (winding order) của MeshCollider.
        public static CanonicalTriangle Create(Vector3 a, Vector3 b, Vector3 c)
        {
            QuantizedVertex qa = QuantizedVertex.From(a);
            QuantizedVertex qb = QuantizedVertex.From(b);
            QuantizedVertex qc = QuantizedVertex.From(c);

            int minIdx = 0;
            QuantizedVertex minQ = qa;
            if (qb.CompareTo(minQ) < 0) { minIdx = 1; minQ = qb; }
            if (qc.CompareTo(minQ) < 0) { minIdx = 2; }

            if (minIdx == 0)
                return new CanonicalTriangle { q0 = qa, q1 = qb, q2 = qc, p0 = a, p1 = b, p2 = c };
            if (minIdx == 1)
                return new CanonicalTriangle { q0 = qb, q1 = qc, q2 = qa, p0 = b, p1 = c, p2 = a };
            return new CanonicalTriangle { q0 = qc, q1 = qa, q2 = qb, p0 = c, p1 = a, p2 = b };
        }

        public int CompareTo(CanonicalTriangle other)
        {
            int c = q0.CompareTo(other.q0);
            if (c != 0) return c;
            c = q1.CompareTo(other.q1);
            if (c != 0) return c;
            return q2.CompareTo(other.q2);
        }
    }

    [MenuItem("Tools/Performance/Optimize World Colliders & Terrain Load Time")]
    public static void OptimizeAll()
    {
        int replacedColliders = OptimizeDuplicateYamlColliders(out int keptNonEquivalent);
        int cleanedTreeProtos = OptimizeTerrainUnsupportedMeshColliderTrees();

        AssetDatabase.SaveAssets();
        Debug.Log($"[WorldLoadOptimizerTool] Hoàn tất tối ưu thời gian tải World: " +
                  $"thay {replacedColliders} MeshCollider YAML khớp hình học 100% sang mesh FBX nhị phân, " +
                  $"giữ nguyên {keptNonEquivalent} MeshCollider khác hình học, " +
                  $"làm sạch {cleanedTreeProtos} Terrain TreePrototype có MeshCollider không được hỗ trợ.");
    }

    private static int OptimizeDuplicateYamlColliders(out int totalKeptNonEquivalent)
    {
        int totalReplaced = 0;
        totalKeptNonEquivalent = 0;

        for (int p = 0; p < TargetPrefabPaths.Length; p++)
        {
            string prefabPath = TargetPrefabPaths[p];
            if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null)
                continue;

            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            int replacedInPrefab = 0;
            int keptInPrefab = 0;
            try
            {
                MeshCollider[] colliders = root.GetComponentsInChildren<MeshCollider>(true);
                for (int i = 0; i < colliders.Length; i++)
                {
                    MeshCollider mc = colliders[i];
                    if (mc == null || mc.sharedMesh == null) continue;

                    string colMeshPath = AssetDatabase.GetAssetPath(mc.sharedMesh);
                    if (string.IsNullOrEmpty(colMeshPath) || !colMeshPath.EndsWith("_Collider.asset", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (!TryResolveCandidateBinaryMesh(mc, out Mesh candidateMesh))
                    {
                        keptInPrefab++;
                        continue;
                    }

                    // Tuyệt đối chỉ thay thế khi xác minh trùng hệt 100% đỉnh & tam giác (không còn nhánh fallback không tương đương).
                    if (!IsGeometryEquivalent(mc.sharedMesh, candidateMesh))
                    {
                        keptInPrefab++;
                        Debug.Log($"[WorldLoadOptimizerTool] Giữ nguyên '{colMeshPath}' trên '{mc.name}' (không khớp hình học 100% với '{candidateMesh.name}').");
                        continue;
                    }

                    mc.sharedMesh = candidateMesh;
                    replacedInPrefab++;
                }

                if (replacedInPrefab > 0)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                    totalReplaced += replacedInPrefab;
                }
                totalKeptNonEquivalent += keptInPrefab;

                if (replacedInPrefab > 0 || keptInPrefab > 0)
                {
                    Debug.Log($"[WorldLoadOptimizerTool] '{prefabPath}': khớp 100% & chuyển {replacedInPrefab} MeshCollider sang FBX binary mesh; giữ nguyên {keptInPrefab} collider khác hình học.");
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        return totalReplaced;
    }

    private static bool TryResolveCandidateBinaryMesh(MeshCollider mc, out Mesh candidateMesh)
    {
        candidateMesh = null;
        if (mc == null) return false;

        // 1. MeshFilter nằm trên cùng GameObject (Ruins prefabs).
        MeshFilter mf = mc.GetComponent<MeshFilter>();
        if (mf != null && mf.sharedMesh != null && IsBinaryModelMesh(mf.sharedMesh))
        {
            candidateMesh = mf.sharedMesh;
            return true;
        }

        // 2. Mở rộng an toàn cho LODGroup root (ví dụ RockFREE LOD0): CHỈ lấy LOD0 có local transform đồng nhất, TUYỆT ĐỐI không dùng LOD1/LOD2.
        LODGroup lodGroup = mc.GetComponent<LODGroup>();
        if (lodGroup != null)
        {
            LOD[] lods = lodGroup.GetLODs();
            if (lods != null && lods.Length > 0 && lods[0].renderers != null && lods[0].renderers.Length == 1)
            {
                Renderer lod0Renderer = lods[0].renderers[0];
                if (lod0Renderer != null && HasIdentityLocalTransformRelativeTo(lod0Renderer.transform, mc.transform))
                {
                    MeshFilter lod0Mf = lod0Renderer.GetComponent<MeshFilter>();
                    if (lod0Mf != null && lod0Mf.sharedMesh != null && IsBinaryModelMesh(lod0Mf.sharedMesh))
                    {
                        candidateMesh = lod0Mf.sharedMesh;
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static bool IsBinaryModelMesh(Mesh mesh)
    {
        if (mesh == null) return false;
        string path = AssetDatabase.GetAssetPath(mesh);
        return !string.IsNullOrEmpty(path) && !path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasIdentityLocalTransformRelativeTo(Transform child, Transform reference)
    {
        if (child == null || reference == null) return false;
        if (child == reference) return true;
        if (child.parent != reference) return false;

        return child.localPosition.sqrMagnitude <= 1e-8f
            && Quaternion.Angle(child.localRotation, Quaternion.identity) <= 1e-4f
            && (child.localScale - Vector3.one).sqrMagnitude <= 1e-8f;
    }

    /// <summary>
    /// Xác minh hai Mesh có hình học 100% tương đương (cùng số đỉnh, cùng số tam giác, cùng tọa độ mọi đỉnh
    /// và cùng danh sách tam giác giữ nguyên chiều pháp tuyến). Sử dụng MeshUtility.AcquireReadOnlyMeshData
    /// để đọc chính xác ngay cả khi FBX đặt isReadable = false.
    /// </summary>
    public static bool IsGeometryEquivalent(Mesh a, Mesh b)
    {
        if (a == null || b == null) return false;
        if (a == b) return true;
        if (a.vertexCount != b.vertexCount) return false;

        Bounds ba = a.bounds;
        Bounds bb = b.bounds;
        float diag = Mathf.Max(1f, bb.size.magnitude);
        if (Vector3.Distance(ba.center, bb.center) > diag * 0.001f
            || Vector3.Distance(ba.extents, bb.extents) > diag * 0.001f)
        {
            return false;
        }

        if (!TryExtractGeometry(a, out Vector3[] vertsA, out int[] trisA))
            return false;
        if (!TryExtractGeometry(b, out Vector3[] vertsB, out int[] trisB))
            return false;

        if (vertsA.Length != vertsB.Length || trisA.Length != trisB.Length)
            return false;
        if (trisA.Length == 0 || (trisA.Length % 3) != 0)
            return false;

        // Nhánh nhanh: kiểm tra khớp trực tiếp từng đỉnh & từng tam giác theo đúng thứ tự.
        bool exactOrderMatch = true;
        for (int i = 0; i < vertsA.Length; i++)
        {
            if ((vertsA[i] - vertsB[i]).sqrMagnitude > VertexPositionToleranceSqr)
            {
                exactOrderMatch = false;
                break;
            }
        }

        if (exactOrderMatch)
        {
            bool exactTrisMatch = true;
            for (int i = 0; i < trisA.Length; i += 3)
            {
                int a0 = trisA[i], a1 = trisA[i + 1], a2 = trisA[i + 2];
                int b0 = trisB[i], b1 = trisB[i + 1], b2 = trisB[i + 2];
                bool cyclicEqual =
                    (a0 == b0 && a1 == b1 && a2 == b2) ||
                    (a0 == b1 && a1 == b2 && a2 == b0) ||
                    (a0 == b2 && a1 == b0 && a2 == b1);
                if (!cyclicEqual)
                {
                    exactTrisMatch = false;
                    break;
                }
            }
            if (exactTrisMatch)
                return true;
        }

        // Nhánh chuẩn hoá: nếu collider .asset đánh lại chỉ số đỉnh hoặc đảo thứ tự tam giác nhưng giữ hệt hình học & chiều mặt.
        int triCount = trisA.Length / 3;
        var canonA = new CanonicalTriangle[triCount];
        var canonB = new CanonicalTriangle[triCount];
        for (int t = 0; t < triCount; t++)
        {
            int idx = t * 3;
            canonA[t] = CanonicalTriangle.Create(vertsA[trisA[idx]], vertsA[trisA[idx + 1]], vertsA[trisA[idx + 2]]);
            canonB[t] = CanonicalTriangle.Create(vertsB[trisB[idx]], vertsB[trisB[idx + 1]], vertsB[trisB[idx + 2]]);
        }

        Array.Sort(canonA);
        Array.Sort(canonB);

        for (int t = 0; t < triCount; t++)
        {
            if ((canonA[t].p0 - canonB[t].p0).sqrMagnitude > VertexPositionToleranceSqr
                || (canonA[t].p1 - canonB[t].p1).sqrMagnitude > VertexPositionToleranceSqr
                || (canonA[t].p2 - canonB[t].p2).sqrMagnitude > VertexPositionToleranceSqr)
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryExtractGeometry(Mesh mesh, out Vector3[] vertices, out int[] triangles)
    {
        vertices = null;
        triangles = null;
        if (mesh == null) return false;

        using (Mesh.MeshDataArray dataArray = MeshUtility.AcquireReadOnlyMeshData(mesh))
        {
            Mesh.MeshData data = dataArray[0];
            int vertCount = data.vertexCount;
            if (vertCount <= 0) return false;

            using (var nativeVerts = new NativeArray<Vector3>(vertCount, Allocator.Temp))
            {
                data.GetVertices(nativeVerts);
                vertices = nativeVerts.ToArray();
            }

            int subMeshCount = data.subMeshCount;
            int totalIndices = 0;
            for (int s = 0; s < subMeshCount; s++)
            {
                SubMeshDescriptor desc = data.GetSubMesh(s);
                if (desc.topology != MeshTopology.Triangles)
                    return false;
                totalIndices += desc.indexCount;
            }

            if (totalIndices <= 0 || (totalIndices % 3) != 0)
                return false;

            triangles = new int[totalIndices];
            int offset = 0;
            for (int s = 0; s < subMeshCount; s++)
            {
                SubMeshDescriptor desc = data.GetSubMesh(s);
                if (desc.indexCount <= 0) continue;

                using (var subIndices = new NativeArray<int>(desc.indexCount, Allocator.Temp))
                {
                    data.GetIndices(subIndices, s, applyBaseVertex: true);
                    for (int i = 0; i < subIndices.Length; i++)
                    {
                        int vIdx = subIndices[i];
                        if (vIdx < 0 || vIdx >= vertCount)
                            return false;
                        triangles[offset++] = vIdx;
                    }
                }
            }
        }

        return true;
    }

    private static int OptimizeTerrainUnsupportedMeshColliderTrees()
    {
        var activeScene = EditorSceneManager.GetActiveScene();
        bool needOpenWorld = !string.Equals(activeScene.path, WorldScenePath, StringComparison.OrdinalIgnoreCase);
        if (needOpenWorld)
        {
            if (activeScene.isDirty && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return 0;
            activeScene = EditorSceneManager.OpenScene(WorldScenePath, OpenSceneMode.Single);
        }

        Terrain[] terrains = UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include);
        int cleanedTotal = 0;

        EnsureFolder(TerrainTreeNoColliderDir);

        for (int t = 0; t < terrains.Length; t++)
        {
            Terrain terrain = terrains[t];
            if (terrain == null || terrain.terrainData == null) continue;

            TerrainData td = terrain.terrainData;
            TreePrototype[] protos = td.treePrototypes;
            bool modified = false;

            for (int i = 0; i < protos.Length; i++)
            {
                GameObject protoPrefab = protos[i].prefab;
                if (protoPrefab == null) continue;

                // Chỉ gỡ MeshCollider không được Unity Terrain hỗ trợ; tuyệt đối không động tới BoxCollider/CapsuleCollider.
                MeshCollider[] mcs = protoPrefab.GetComponentsInChildren<MeshCollider>(true);
                if (mcs == null || mcs.Length == 0) continue;

                // Tạo Prefab Variant sạch MeshCollider dành riêng cho Terrain (giữ nguyên prefab gốc cho scene).
                string variantPath = $"{TerrainTreeNoColliderDir}/{protoPrefab.name}_TerrainTree.prefab";
                GameObject variantAsset = AssetDatabase.LoadAssetAtPath<GameObject>(variantPath);
                if (variantAsset == null)
                {
                    GameObject temp = (GameObject)PrefabUtility.InstantiatePrefab(protoPrefab);
                    try
                    {
                        if (PrefabUtility.IsAnyPrefabInstanceRoot(temp))
                            PrefabUtility.UnpackPrefabInstance(temp, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                        foreach (MeshCollider mc in temp.GetComponentsInChildren<MeshCollider>(true))
                        {
                            if (mc != null) UnityEngine.Object.DestroyImmediate(mc);
                        }
                        variantAsset = PrefabUtility.SaveAsPrefabAsset(temp, variantPath);
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(temp);
                    }
                }

                if (variantAsset != null)
                {
                    protos[i].prefab = variantAsset;
                    modified = true;
                    cleanedTotal++;
                }
            }

            if (modified)
            {
                td.treePrototypes = protos;
                EditorUtility.SetDirty(td);
                terrain.Flush();
            }
        }

        if (cleanedTotal > 0)
        {
            EditorSceneManager.MarkSceneDirty(activeScene);
            EditorSceneManager.SaveScene(activeScene);
        }

        return cleanedTotal;
    }

    private static void EnsureFolder(string assetDir)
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
