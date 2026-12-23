using System;
using System.Collections.Generic;
using MagicaCloth2;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace GameDev.EditorTools
{
    /// <summary>
    /// Assigns MeshCloth selection attributes from selected bone groups in its source renderers.
    /// </summary>
    public sealed class MeshClothBoneAttributeTool : EditorWindow
    {
        private enum AttributeMode
        {
            Move,
            Fixed,
            Invalid
        }

        [SerializeField] private MagicaCloth cloth;
        [SerializeField] private List<Transform> boneRoots = new List<Transform>();
        [SerializeField] private AttributeMode mode = AttributeMode.Move;
        [SerializeField] private bool onlyPaintSelectionGroup;
        [SerializeField, Min(0.001f)] private float mappingTolerance = 0.05f;
        [SerializeField, Min(0f)] private float fallbackAnchorRadius = 0.04f;

        private string statusMessage;
        private MessageType statusType = MessageType.Info;
        private Analysis lastAnalysis;

        [MenuItem("Tools/Magica Cloth/Mesh Bone Attribute Tool")]
        private static void Open()
        {
            var window = GetWindow<MeshClothBoneAttributeTool>("Mesh Bone Attributes");
            window.minSize = new Vector2(380f, 420f);
            window.TryUseCurrentClothSelection();
        }

        private void OnEnable()
        {
            Selection.selectionChanged += Repaint;
            TryUseCurrentClothSelection();
        }

        private void OnDisable()
        {
            Selection.selectionChanged -= Repaint;
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Mesh Cloth bone groups", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Chọn một MagicaCloth Mesh và các bone gốc trong Hierarchy. Tool sẽ bao gồm mọi bone con, " +
                "đọc skin weights từ Source Renderers. Khi Only paint selection group tắt, vertex ngoài nhóm được chọn sẽ thành Invalid.",
                MessageType.Info);

            EditorGUI.BeginChangeCheck();
            cloth = (MagicaCloth)EditorGUILayout.ObjectField("Magica Cloth", cloth, typeof(MagicaCloth), true);
            mode = (AttributeMode)EditorGUILayout.EnumPopup("Movement attribute", mode);
            onlyPaintSelectionGroup = EditorGUILayout.Toggle(
                new GUIContent("Only paint selection group", "Chỉ sửa vertex thuộc bone group đã chọn; các vertex khác giữ nguyên attribute hiện tại."),
                onlyPaintSelectionGroup);
            mappingTolerance = EditorGUILayout.FloatField(
                new GUIContent("Mapping tolerance", "Khoảng cách tối đa trong local space của cloth để ghép vertex nguồn vào vertex Mesh Cloth."),
                mappingTolerance);
            mappingTolerance = Mathf.Max(0.001f, mappingTolerance);

            if (mode == AttributeMode.Move)
            {
                fallbackAnchorRadius = EditorGUILayout.FloatField(
                    new GUIContent("Fallback anchor radius", "Bán kính local space để tạo một đoạn Fixed nhỏ quanh vertex gần parent bone nhất, khi parent không có skin weight."),
                    fallbackAnchorRadius);
                fallbackAnchorRadius = Mathf.Max(0f, fallbackAnchorRadius);
            }

            if (EditorGUI.EndChangeCheck())
                lastAnalysis = null;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Bone roots", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Capture selected Hierarchy bones"))
                CaptureSelectedTransforms();
            if (GUILayout.Button("Clear", GUILayout.Width(70f)))
            {
                boneRoots.Clear();
                lastAnalysis = null;
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.HelpBox("Hãy chọn các bone trong Hierarchy rồi bấm Capture. Các bone con được lấy tự động.", MessageType.None);
            DrawBoneRoots();

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(!CanAnalyze()))
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Preview"))
                    Preview();
                if (GUILayout.Button("Apply", GUILayout.Height(30f)))
                    Apply();
                EditorGUILayout.EndHorizontal();
            }

            if (!CanAnalyze())
            {
                EditorGUILayout.HelpBox(GetValidationMessage(), MessageType.Warning);
            }

            if (lastAnalysis != null)
                DrawAnalysis(lastAnalysis);

            if (!string.IsNullOrEmpty(statusMessage))
                EditorGUILayout.HelpBox(statusMessage, statusType);
        }

        private void DrawBoneRoots()
        {
            for (int i = 0; i < boneRoots.Count; i++)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUI.BeginChangeCheck();
                boneRoots[i] = (Transform)EditorGUILayout.ObjectField($"Root {i + 1}", boneRoots[i], typeof(Transform), true);
                if (EditorGUI.EndChangeCheck())
                    lastAnalysis = null;

                if (GUILayout.Button("−", GUILayout.Width(24f)))
                {
                    boneRoots.RemoveAt(i);
                    lastAnalysis = null;
                    i--;
                }
                EditorGUILayout.EndHorizontal();
            }

            if (GUILayout.Button("Add bone root"))
            {
                boneRoots.Add(null);
                lastAnalysis = null;
            }
        }

        private void CaptureSelectedTransforms()
        {
            int added = 0;
            foreach (Transform selected in Selection.transforms)
            {
                if (selected == null || (cloth != null && selected == cloth.transform))
                    continue;
                if (!boneRoots.Contains(selected))
                {
                    boneRoots.Add(selected);
                    added++;
                }
            }

            lastAnalysis = null;
            statusMessage = added > 0
                ? $"Đã nhận {added} bone root từ Hierarchy."
                : "Không có bone mới trong lựa chọn Hierarchy hiện tại.";
            statusType = added > 0 ? MessageType.Info : MessageType.Warning;
        }

        private void TryUseCurrentClothSelection()
        {
            if (cloth != null)
                return;

            GameObject selected = Selection.activeGameObject;
            if (selected != null)
                cloth = selected.GetComponent<MagicaCloth>();
        }

        private bool CanAnalyze()
        {
            return cloth != null &&
                   cloth.SerializeData != null &&
                   cloth.SerializeData.clothType == ClothProcess.ClothType.MeshCloth &&
                   boneRoots != null &&
                   boneRoots.Exists(root => root != null);
        }

        private string GetValidationMessage()
        {
            if (cloth == null)
                return "Gán MagicaCloth vào ô Magica Cloth.";
            if (cloth.SerializeData == null || cloth.SerializeData.clothType != ClothProcess.ClothType.MeshCloth)
                return "Component được chọn phải có Cloth Type = Mesh.";
            if (boneRoots == null || !boneRoots.Exists(root => root != null))
                return "Capture ít nhất một bone root từ Hierarchy.";
            return string.Empty;
        }

        private void Preview()
        {
            if (TryBuildAnalysis(out Analysis analysis, out string error))
            {
                lastAnalysis = analysis;
                statusMessage = "Preview hoàn tất. Chưa thay đổi dữ liệu.";
                statusType = MessageType.Info;
            }
            else
            {
                lastAnalysis = null;
                statusMessage = error;
                statusType = MessageType.Error;
            }
        }

        private void Apply()
        {
            if (!TryBuildAnalysis(out Analysis analysis, out string error))
            {
                lastAnalysis = null;
                statusMessage = error;
                statusType = MessageType.Error;
                return;
            }

            SelectionData updated = analysis.originalSelection.Clone();
            VertexAttribute targetAttribute = GetAttribute(mode);
            if (!onlyPaintSelectionGroup)
            {
                for (int i = 0; i < updated.attributes.Length; i++)
                    updated.attributes[i] = VertexAttribute.Invalid;
            }

            foreach (int index in analysis.selectedProxyVertices)
                updated.attributes[index] = targetAttribute;

            if (mode == AttributeMode.Move)
            {
                foreach (int index in analysis.fixedAnchorProxyVertices)
                {
                    if (index < 0 || index >= updated.attributes.Length)
                        continue;
                    if (onlyPaintSelectionGroup && !analysis.selectedProxyVertices.Contains(index))
                        continue;
                    updated.attributes[index] = VertexAttribute.Fixed;
                }
            }

            updated.userEdit = true;
            Undo.RecordObject(cloth, "Set Mesh Cloth Bone Attributes");
            cloth.GetSerializeData2().selectionData = updated;
            EditorUtility.SetDirty(cloth);
            PrefabUtility.RecordPrefabInstancePropertyModifications(cloth);

            lastAnalysis = analysis;
            statusMessage = onlyPaintSelectionGroup
                ? "Đã áp dụng movement attribute cho bone group; các vertex ngoài nhóm được giữ nguyên."
                : "Đã áp dụng movement attribute; các vertex ngoài bone group đã được đặt Invalid.";
            statusType = MessageType.Info;
        }

        private static VertexAttribute GetAttribute(AttributeMode value)
        {
            switch (value)
            {
                case AttributeMode.Move: return VertexAttribute.Move;
                case AttributeMode.Fixed: return VertexAttribute.Fixed;
                default: return VertexAttribute.Invalid;
            }
        }

        private void DrawAnalysis(Analysis analysis)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Analysis", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Matched bone groups", analysis.matchedBoneNames.Count.ToString());
            EditorGUILayout.LabelField("Selected source vertices", analysis.selectedSourceVertexCount.ToString());
            EditorGUILayout.LabelField("Mesh Cloth vertices", analysis.selectedProxyVertices.Count.ToString());
            if (mode == AttributeMode.Move)
            {
                int appliedAnchorCount = 0;
                foreach (int index in analysis.fixedAnchorProxyVertices)
                {
                    if (!onlyPaintSelectionGroup || analysis.selectedProxyVertices.Contains(index))
                        appliedAnchorCount++;
                }
                EditorGUILayout.LabelField("Boundary/fallback anchors", appliedAnchorCount.ToString());
                if (!onlyPaintSelectionGroup && analysis.fallbackAnchorCount > 0)
                    EditorGUILayout.LabelField("Parent fallback anchors", analysis.fallbackAnchorCount.ToString());
            }

            if (analysis.unmappedSelectedSourceVertexCount > 0)
            {
                EditorGUILayout.HelpBox(
                    $"Có {analysis.unmappedSelectedSourceVertexCount} vertex nguồn vượt Mapping tolerance và không được ghép vào Mesh Cloth. Tăng tolerance nếu cần.",
                    MessageType.Warning);
            }

            if (analysis.matchedBoneNames.Count > 0)
                EditorGUILayout.LabelField("Bone groups", string.Join(", ", analysis.matchedBoneNames), EditorStyles.wordWrappedLabel);
        }

        private bool TryBuildAnalysis(out Analysis analysis, out string error)
        {
            analysis = null;
            error = null;

            if (cloth == null)
            {
                error = "Chưa gán MagicaCloth.";
                return false;
            }
            if (cloth.SerializeData == null || cloth.SerializeData.clothType != ClothProcess.ClothType.MeshCloth)
            {
                error = "MagicaCloth phải có Cloth Type = Mesh.";
                return false;
            }
            if (boneRoots == null || !boneRoots.Exists(root => root != null))
            {
                error = "Chưa chọn bone root trong Hierarchy.";
                return false;
            }

            SelectionData selection = cloth.GetSerializeData2()?.selectionData;
            if (selection == null || !selection.IsValid())
            {
                error = "Mesh Cloth chưa có Selection Data hợp lệ. Mở MagicaCloth Inspector để tạo/build edit mesh trước.";
                return false;
            }

            List<Renderer> sourceRenderers = cloth.SerializeData.sourceRenderers;
            if (sourceRenderers == null || sourceRenderers.Count == 0)
            {
                error = "MagicaCloth chưa có Source Renderers.";
                return false;
            }

            var selectedBoneTransforms = new HashSet<Transform>();
            foreach (Transform root in boneRoots)
            {
                if (root != null)
                    AddTransformBranch(root, selectedBoneTransforms);
            }

            var parentCandidates = new HashSet<Transform>();
            foreach (Transform root in boneRoots)
            {
                if (root != null && root.parent != null && !selectedBoneTransforms.Contains(root.parent))
                    parentCandidates.Add(root.parent);
            }

            var analysisResult = new Analysis
            {
                originalSelection = selection,
                selectedProxyVertices = new HashSet<int>(),
                fixedAnchorProxyVertices = new HashSet<int>(),
                matchedBoneNames = new HashSet<string>(),
            };

            Vector3[] proxyPositions = new Vector3[selection.positions.Length];
            for (int i = 0; i < proxyPositions.Length; i++)
                proxyPositions[i] = new Vector3(selection.positions[i].x, selection.positions[i].y, selection.positions[i].z);
            var proxyTree = new PointKdTree(proxyPositions);
            float toleranceSqr = mappingTolerance * mappingTolerance;
            var parentBonesWithWeights = new HashSet<Transform>();
            var rendererScans = new List<RendererScan>();
            int matchedRendererCount = 0;

            foreach (Renderer renderer in sourceRenderers)
            {
                var skinnedRenderer = renderer as SkinnedMeshRenderer;
                Mesh mesh = skinnedRenderer != null ? skinnedRenderer.sharedMesh : null;
                if (skinnedRenderer == null || mesh == null || mesh.vertexCount == 0)
                    continue;
                if (!mesh.isReadable)
                {
                    error = $"Mesh '{mesh.name}' không bật Read/Write; không thể đọc vertex và skin weights.";
                    return false;
                }

                Transform[] bones = skinnedRenderer.bones;
                if (bones == null || bones.Length == 0)
                    continue;

                var selectedBoneIndices = new HashSet<int>();
                for (int boneIndex = 0; boneIndex < bones.Length; boneIndex++)
                {
                    Transform bone = bones[boneIndex];
                    if (bone != null && selectedBoneTransforms.Contains(bone))
                    {
                        selectedBoneIndices.Add(boneIndex);
                        analysisResult.matchedBoneNames.Add(bone.name);
                    }
                }

                // Parent attachment is checked in the same renderer as the selected branch. A parent
                // weight in an unrelated source renderer must not suppress the fallback pin.
                if (selectedBoneIndices.Count == 0)
                    continue;

                matchedRendererCount++;
                Vector3[] localVertices = mesh.vertices;
                var scan = new RendererScan
                {
                    mesh = mesh,
                    positionsInClothSpace = new Vector3[localVertices.Length],
                    selectedVertices = new bool[localVertices.Length],
                    boundaryVertices = new bool[localVertices.Length],
                    proxyIndices = new int[localVertices.Length],
                };

                Matrix4x4 rendererToCloth = cloth.transform.worldToLocalMatrix * skinnedRenderer.transform.localToWorldMatrix;
                for (int i = 0; i < localVertices.Length; i++)
                {
                    Vector3 position = rendererToCloth.MultiplyPoint3x4(localVertices[i]);
                    scan.positionsInClothSpace[i] = position;
                    scan.proxyIndices[i] = proxyTree.FindNearest(position, toleranceSqr, out _);
                }

                if (!ReadSelectedWeights(scan, bones, selectedBoneIndices, parentCandidates, parentBonesWithWeights,
                        out int selectedCount, out int unmappedCount, out string weightError))
                {
                    error = $"Không đọc được skin weights của '{skinnedRenderer.name}': {weightError}";
                    return false;
                }

                if (selectedCount == 0)
                    continue;

                analysisResult.selectedSourceVertexCount += selectedCount;
                analysisResult.unmappedSelectedSourceVertexCount += unmappedCount;
                FindBoundaryVertices(scan);
                for (int vertexIndex = 0; vertexIndex < scan.selectedVertices.Length; vertexIndex++)
                {
                    int proxyIndex = scan.proxyIndices[vertexIndex];
                    if (!scan.selectedVertices[vertexIndex] || proxyIndex < 0)
                        continue;

                    analysisResult.selectedProxyVertices.Add(proxyIndex);
                    if (scan.boundaryVertices[vertexIndex])
                        analysisResult.fixedAnchorProxyVertices.Add(proxyIndex);
                }
                rendererScans.Add(scan);
            }

            if (matchedRendererCount == 0)
            {
                error = "Không tìm thấy bone group được chọn trong bones của bất kỳ SkinnedMeshRenderer nào trong Source Renderers.";
                return false;
            }
            if (analysisResult.selectedSourceVertexCount == 0 || analysisResult.selectedProxyVertices.Count == 0)
            {
                error = "Các bone group tìm thấy không có vertex có skin weight khớp với Selection Data.";
                return false;
            }

            bool hasBoundaryAnchor = analysisResult.fixedAnchorProxyVertices.Count > 0;
            foreach (Transform parent in parentCandidates)
            {
                if (parentBonesWithWeights.Contains(parent) && hasBoundaryAnchor)
                    continue;

                if (TryAddFallbackAnchor(parent, rendererScans, proxyTree, analysisResult.fixedAnchorProxyVertices))
                    analysisResult.fallbackAnchorCount++;
            }

            analysis = analysisResult;
            return true;
        }

        private bool ReadSelectedWeights(
            RendererScan scan,
            Transform[] bones,
            HashSet<int> selectedBoneIndices,
            HashSet<Transform> parentCandidates,
            HashSet<Transform> parentBonesWithWeights,
            out int selectedVertexCount,
            out int unmappedSelectedVertexCount,
            out string error)
        {
            selectedVertexCount = 0;
            unmappedSelectedVertexCount = 0;
            error = null;

            NativeArray<byte> bonesPerVertex = default;
            NativeArray<BoneWeight1> allBoneWeights = default;
            try
            {
                bonesPerVertex = scan.mesh.GetBonesPerVertex();
                allBoneWeights = scan.mesh.GetAllBoneWeights();
                if (!bonesPerVertex.IsCreated || bonesPerVertex.Length != scan.mesh.vertexCount || !allBoneWeights.IsCreated)
                {
                    error = "Mesh không có bone weights tương thích.";
                    return false;
                }

                int weightOffset = 0;
                for (int vertexIndex = 0; vertexIndex < bonesPerVertex.Length; vertexIndex++)
                {
                    int influenceCount = bonesPerVertex[vertexIndex];
                    bool isSelected = false;
                    for (int influence = 0; influence < influenceCount && weightOffset < allBoneWeights.Length; influence++)
                    {
                        BoneWeight1 weight = allBoneWeights[weightOffset++];
                        if (weight.weight <= 0.0001f || weight.boneIndex < 0 || weight.boneIndex >= bones.Length)
                            continue;

                        Transform weightedBone = bones[weight.boneIndex];
                        if (selectedBoneIndices.Contains(weight.boneIndex))
                            isSelected = true;
                        if (weightedBone != null && parentCandidates.Contains(weightedBone))
                            parentBonesWithWeights.Add(weightedBone);
                    }

                    if (!isSelected)
                        continue;

                    scan.selectedVertices[vertexIndex] = true;
                    selectedVertexCount++;
                    if (scan.proxyIndices[vertexIndex] < 0)
                        unmappedSelectedVertexCount++;
                }

                if (weightOffset != allBoneWeights.Length)
                {
                    // Mesh API data can contain extra weights only if the vertex count data is malformed.
                    error = "Số lượng bone weights không khớp với vertex count.";
                    return false;
                }

                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
            finally
            {
                if (bonesPerVertex.IsCreated)
                    bonesPerVertex.Dispose();
                if (allBoneWeights.IsCreated)
                    allBoneWeights.Dispose();
            }
        }

        private static void FindBoundaryVertices(RendererScan scan)
        {
            Mesh mesh = scan.mesh;
            for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
            {
                if (mesh.GetTopology(subMesh) != MeshTopology.Triangles)
                    continue;

                int[] indices = mesh.GetIndices(subMesh, true);
                for (int i = 0; i + 2 < indices.Length; i += 3)
                {
                    MarkBoundary(scan, indices[i], indices[i + 1]);
                    MarkBoundary(scan, indices[i + 1], indices[i + 2]);
                    MarkBoundary(scan, indices[i + 2], indices[i]);
                }
            }
        }

        private static void MarkBoundary(RendererScan scan, int first, int second)
        {
            if (first < 0 || second < 0 || first >= scan.selectedVertices.Length || second >= scan.selectedVertices.Length)
                return;
            if (scan.selectedVertices[first] == scan.selectedVertices[second])
                return;

            if (scan.selectedVertices[first])
                scan.boundaryVertices[first] = true;
            if (scan.selectedVertices[second])
                scan.boundaryVertices[second] = true;
        }

        private bool TryAddFallbackAnchor(
            Transform parent,
            List<RendererScan> scans,
            PointKdTree proxyTree,
            HashSet<int> fixedAnchors)
        {
            if (parent == null || scans.Count == 0)
                return false;

            Vector3 parentPosition = cloth.transform.InverseTransformPoint(parent.position);
            RendererScan bestScan = null;
            int bestVertex = -1;
            float bestDistanceSqr = float.PositiveInfinity;

            foreach (RendererScan scan in scans)
            {
                for (int i = 0; i < scan.positionsInClothSpace.Length; i++)
                {
                    float distanceSqr = (scan.positionsInClothSpace[i] - parentPosition).sqrMagnitude;
                    if (distanceSqr < bestDistanceSqr)
                    {
                        bestDistanceSqr = distanceSqr;
                        bestScan = scan;
                        bestVertex = i;
                    }
                }
            }

            if (bestScan == null || bestVertex < 0)
                return false;

            bool added = AddMappedAnchor(bestScan, bestVertex, fixedAnchors);
            float radiusSqr = fallbackAnchorRadius * fallbackAnchorRadius;
            Vector3 anchorCenter = bestScan.positionsInClothSpace[bestVertex];
            if (fallbackAnchorRadius > 0f)
            {
                Mesh mesh = bestScan.mesh;
                for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
                {
                    if (mesh.GetTopology(subMesh) != MeshTopology.Triangles)
                        continue;

                    int[] indices = mesh.GetIndices(subMesh, true);
                    for (int i = 0; i + 2 < indices.Length; i += 3)
                    {
                        int a = indices[i];
                        int b = indices[i + 1];
                        int c = indices[i + 2];
                        if (a != bestVertex && b != bestVertex && c != bestVertex)
                            continue;

                        added |= AddNearbyAnchor(bestScan, a, anchorCenter, radiusSqr, fixedAnchors);
                        added |= AddNearbyAnchor(bestScan, b, anchorCenter, radiusSqr, fixedAnchors);
                        added |= AddNearbyAnchor(bestScan, c, anchorCenter, radiusSqr, fixedAnchors);
                    }
                }
            }

            // If the source vertex was too far from the proxy mapping tolerance, use the nearest proxy
            // to the actual parent joint only when it is still close to the configured fallback area.
            if (!added)
            {
                int proxyIndex = proxyTree.FindNearest(parentPosition, (mappingTolerance + fallbackAnchorRadius) * (mappingTolerance + fallbackAnchorRadius), out _);
                if (proxyIndex >= 0)
                {
                    fixedAnchors.Add(proxyIndex);
                    added = true;
                }
            }

            return added;
        }

        private bool AddNearbyAnchor(RendererScan scan, int sourceVertex, Vector3 parentPosition, float radiusSqr, HashSet<int> fixedAnchors)
        {
            if (sourceVertex < 0 || sourceVertex >= scan.positionsInClothSpace.Length)
                return false;
            if ((scan.positionsInClothSpace[sourceVertex] - parentPosition).sqrMagnitude > radiusSqr)
                return false;
            return AddMappedAnchor(scan, sourceVertex, fixedAnchors);
        }

        private static bool AddMappedAnchor(RendererScan scan, int sourceVertex, HashSet<int> fixedAnchors)
        {
            int proxyIndex = scan.proxyIndices[sourceVertex];
            if (proxyIndex < 0)
                return false;
            fixedAnchors.Add(proxyIndex);
            return true;
        }

        private static void AddTransformBranch(Transform root, HashSet<Transform> destination)
        {
            if (root == null || !destination.Add(root))
                return;

            for (int i = 0; i < root.childCount; i++)
                AddTransformBranch(root.GetChild(i), destination);
        }

        private sealed class RendererScan
        {
            public Mesh mesh;
            public Vector3[] positionsInClothSpace;
            public bool[] selectedVertices;
            public bool[] boundaryVertices;
            public int[] proxyIndices;
        }

        private sealed class Analysis
        {
            public SelectionData originalSelection;
            public HashSet<int> selectedProxyVertices;
            public HashSet<int> fixedAnchorProxyVertices;
            public HashSet<string> matchedBoneNames;
            public int selectedSourceVertexCount;
            public int unmappedSelectedSourceVertexCount;
            public int fallbackAnchorCount;
        }

        /// <summary>
        /// Small 3D KD tree used to map renderer vertices to Magica Cloth selection positions.
        /// </summary>
        private sealed class PointKdTree
        {
            private struct Node
            {
                public int pointIndex;
                public int axis;
                public int left;
                public int right;
            }

            private readonly Vector3[] points;
            private readonly List<Node> nodes;
            private readonly int rootIndex;

            public PointKdTree(Vector3[] positions)
            {
                points = positions ?? Array.Empty<Vector3>();
                nodes = new List<Node>(points.Length);
                int[] indices = new int[points.Length];
                for (int i = 0; i < indices.Length; i++)
                    indices[i] = i;
                rootIndex = Build(indices, 0, indices.Length, 0);
            }

            public int FindNearest(Vector3 position, float maxDistanceSqr, out float nearestDistanceSqr)
            {
                int bestIndex = -1;
                float bestDistance = maxDistanceSqr;
                Search(rootIndex, position, ref bestIndex, ref bestDistance);
                nearestDistanceSqr = bestIndex >= 0 ? bestDistance : float.PositiveInfinity;
                return bestIndex;
            }

            private int Build(int[] indices, int start, int count, int depth)
            {
                if (count <= 0)
                    return -1;

                int axis = depth % 3;
                Array.Sort(indices, start, count, new AxisComparer(points, axis));
                int middle = start + count / 2;
                int nodeIndex = nodes.Count;
                nodes.Add(default);

                int left = Build(indices, start, middle - start, depth + 1);
                int right = Build(indices, middle + 1, start + count - middle - 1, depth + 1);
                nodes[nodeIndex] = new Node
                {
                    pointIndex = indices[middle],
                    axis = axis,
                    left = left,
                    right = right,
                };
                return nodeIndex;
            }

            private void Search(int nodeIndex, Vector3 query, ref int bestIndex, ref float bestDistanceSqr)
            {
                if (nodeIndex < 0)
                    return;

                Node node = nodes[nodeIndex];
                Vector3 point = points[node.pointIndex];
                float distanceSqr = (point - query).sqrMagnitude;
                if (distanceSqr < bestDistanceSqr)
                {
                    bestDistanceSqr = distanceSqr;
                    bestIndex = node.pointIndex;
                }

                float delta = GetAxis(query, node.axis) - GetAxis(point, node.axis);
                int nearNode = delta <= 0f ? node.left : node.right;
                int farNode = delta <= 0f ? node.right : node.left;
                Search(nearNode, query, ref bestIndex, ref bestDistanceSqr);
                if (delta * delta < bestDistanceSqr)
                    Search(farNode, query, ref bestIndex, ref bestDistanceSqr);
            }

            private static float GetAxis(Vector3 value, int axis)
            {
                switch (axis)
                {
                    case 0: return value.x;
                    case 1: return value.y;
                    default: return value.z;
                }
            }

            private sealed class AxisComparer : IComparer<int>
            {
                private readonly Vector3[] points;
                private readonly int axis;

                public AxisComparer(Vector3[] points, int axis)
                {
                    this.points = points;
                    this.axis = axis;
                }

                public int Compare(int left, int right)
                {
                    int value = GetAxis(points[left], axis).CompareTo(GetAxis(points[right], axis));
                    return value != 0 ? value : left.CompareTo(right);
                }
            }
        }
    }
}
