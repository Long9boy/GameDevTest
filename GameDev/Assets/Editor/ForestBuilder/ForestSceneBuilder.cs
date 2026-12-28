using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ForestBuilder
{
    /// <summary>
    /// Shared build state passed sequentially through Terrain -> Foliage -> Atmosphere/Props modules.
    /// </summary>
    public sealed class ForestBuildContext
    {
        public string ScenePath { get; set; } = "Assets/Scenes/ForestScene.unity";
        public string OutputAssetFolder { get; set; } = "Assets/Scenes/Forest";
        public int Seed { get; set; } = 133742;

        // Pre-created hierarchy parents (created by ForestSceneBuilder):
        public Transform SceneRoot { get; set; }      // "ForestScene"
        public Transform TerrainRoot { get; set; }    // "ForestScene/Terrain"
        public Transform FoliageRoot { get; set; }    // "ForestScene/Foliage"
        public Transform PropsRoot { get; set; }      // "ForestScene/Props"
        public Transform LightingRoot { get; set; }   // "ForestScene/Lighting"
        public Transform CamerasRoot { get; set; }    // "ForestScene/Cameras"
        public Transform AudioVfxRoot { get; set; }   // "ForestScene/AudioVFX"

        // Populated by ForestTerrainModule.BuildTerrain(ctx):
        public Terrain Terrain { get; set; }
        public TerrainData TerrainData { get; set; }
        public Bounds TerrainBounds { get; set; }
        public Vector3 ClearingCenter { get; set; }
        public float ClearingRadius { get; set; }
        public float WaterHeight { get; set; } = float.NegativeInfinity;

        // Populated by ForestAtmospherePropsModule.SetupAtmosphereAndProps(ctx):
        public Camera MainCamera { get; set; }
        public List<Camera> PreviewCameras { get; } = new List<Camera>();

        // Optional build notes logged by modules:
        public List<string> BuildLog { get; } = new List<string>();

        /// <summary>
        /// Ensures OutputAssetFolder (and optional nested relativeSubfolder) exists in Unity's AssetDatabase.
        /// Returns the normalized Unity asset folder path (e.g., "Assets/Scenes/Forest/Layers").
        /// </summary>
        public string EnsureOutputFolder(string relativeSubfolder = null)
        {
            string target = NormalizeAssetPath(OutputAssetFolder);
            if (!string.IsNullOrWhiteSpace(relativeSubfolder))
            {
                string sub = NormalizeAssetPath(relativeSubfolder);
                if (sub.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(sub, "Assets", StringComparison.OrdinalIgnoreCase))
                {
                    target = sub;
                }
                else
                {
                    target = target + "/" + sub;
                }
            }

            EnsureAssetFolderRecursive(target);
            return target;
        }

        /// <summary>
        /// Finds or creates a clean child Transform under parent.
        /// </summary>
        public Transform GetOrCreateChild(Transform parent, string name)
        {
            if (parent != null)
            {
                Transform existing = parent.Find(name);
                if (existing != null)
                {
                    return existing;
                }
            }

            var go = new GameObject(name);
            Transform tr = go.transform;
            if (parent != null)
            {
                tr.SetParent(parent, false);
            }

            tr.localPosition = Vector3.zero;
            tr.localRotation = Quaternion.identity;
            tr.localScale = Vector3.one;
            return tr;
        }

        private static string NormalizeAssetPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return "Assets";
            }

            return path.Replace('\\', '/').Trim().Trim('/');
        }

        private static void EnsureAssetFolderRecursive(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath))
            {
                return;
            }

            string[] segments = folderPath.Split('/');
            if (segments.Length == 0 || !string.Equals(segments[0], "Assets", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"Asset folder path must start with 'Assets': {folderPath}");
            }

            string current = "Assets";
            for (int i = 1; i < segments.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(segments[i]))
                {
                    continue;
                }

                string next = current + "/" + segments[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, segments[i]);
                }

                current = next;
            }
        }
    }

    /// <summary>
    /// Orchestrates modular forest scene generation, scene sanity auditing, saving, and HDRP preview rendering.
    /// </summary>
    public static class ForestSceneBuilder
    {
        private const string LogPrefix = "[ForestSceneBuilder]";
        private const int ScreenshotWidth = 1280;
        private const int ScreenshotHeight = 720;
        private const int WarmupRenderFrames = 4;
        private const float FloatingToleranceMeters = 0.35f;

        [MenuItem("Tools/Forest Builder/Build Forest Scene")]
        public static void BuildForestSceneMenu()
        {
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
            string defaultScreenshotDir = Path.Combine(projectRoot, "Temp", "ForestBuilderScreenshots");
            BuildScene(defaultScreenshotDir, captureScreenshots: true);
        }

        /// <summary>
        /// Batchmode entry point invoked via:
        /// Unity.exe -batchmode -quit -projectPath ... -executeMethod ForestBuilder.ForestSceneBuilder.BuildFromCommandLine [-screenshotDir <path>]
        /// </summary>
        public static void BuildFromCommandLine()
        {
            try
            {
                string screenshotDir = GetCommandLineArg("-screenshotDir");
                if (string.IsNullOrWhiteSpace(screenshotDir))
                {
                    string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
                    screenshotDir = Path.Combine(projectRoot, "Temp", "ForestBuilderScreenshots");
                }

                bool skipScreenshots = HasCommandLineFlag("-skipScreenshots");
                BuildScene(screenshotDir, captureScreenshots: !skipScreenshots);
                Debug.Log($"{LogPrefix} BuildFromCommandLine completed successfully.");
            }
            catch (Exception ex)
            {
                Debug.LogError($"{LogPrefix} FATAL BUILD FAILURE: {ex}");
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(1);
                }
                else
                {
                    throw;
                }
            }
        }

        public static void BuildScene(string screenshotOutputDir, bool captureScreenshots)
        {
            var totalTimer = Stopwatch.StartNew();
            Debug.Log($"{LogPrefix} ========== Starting Forest Scene Build ==========");

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var ctx = new ForestBuildContext();

            // Ensure target scene directory and output folder exist.
            string sceneDir = Path.GetDirectoryName(ctx.ScenePath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(sceneDir))
            {
                ctx.EnsureOutputFolder(sceneDir);
            }

            ctx.EnsureOutputFolder();

            // Create clean root hierarchy.
            ctx.SceneRoot = ctx.GetOrCreateChild(null, "ForestScene");
            ctx.TerrainRoot = ctx.GetOrCreateChild(ctx.SceneRoot, "Terrain");
            ctx.FoliageRoot = ctx.GetOrCreateChild(ctx.SceneRoot, "Foliage");
            ctx.PropsRoot = ctx.GetOrCreateChild(ctx.SceneRoot, "Props");
            ctx.LightingRoot = ctx.GetOrCreateChild(ctx.SceneRoot, "Lighting");
            ctx.CamerasRoot = ctx.GetOrCreateChild(ctx.SceneRoot, "Cameras");
            ctx.AudioVfxRoot = ctx.GetOrCreateChild(ctx.SceneRoot, "AudioVFX");

            // 1. Terrain
            RunPhase("Terrain", () => ForestTerrainModule.BuildTerrain(ctx));
            if (ctx.Terrain != null)
            {
                ctx.Terrain.Flush();
            }

            Physics.SyncTransforms();

            // 2. Foliage
            RunPhase("Foliage", () => ForestFoliageModule.PopulateFoliage(ctx));
            if (ctx.Terrain != null)
            {
                ctx.Terrain.Flush();
            }

            Physics.SyncTransforms();

            // 3. Atmosphere, Lighting, Props & Cameras
            RunPhase("AtmosphereAndProps", () => ForestAtmospherePropsModule.SetupAtmosphereAndProps(ctx));
            Physics.SyncTransforms();

            // Flush module notes.
            if (ctx.BuildLog.Count > 0)
            {
                var notes = new StringBuilder();
                notes.AppendLine($"{LogPrefix} Module BuildLog Notes ({ctx.BuildLog.Count}):");
                for (int i = 0; i < ctx.BuildLog.Count; i++)
                {
                    notes.AppendLine("  - " + ctx.BuildLog[i]);
                }

                Debug.Log(notes.ToString());
            }

            // 4. Scene Sanity Audit
            AuditReport audit = RunSceneAudit(scene, ctx);
            LogAuditReport(audit);

            // 5. Save Assets & Scene
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene, ctx.ScenePath);
            if (!saved)
            {
                throw new IOException($"Failed to save scene to '{ctx.ScenePath}'.");
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log($"{LogPrefix} Saved scene: {ctx.ScenePath}");

            // 6. Capture 1280x720 HDRP Preview Screenshots
            if (captureScreenshots)
            {
                CapturePreviewScreenshots(ctx, screenshotOutputDir);
            }

            totalTimer.Stop();
            Debug.Log($"{LogPrefix} ========== Forest Scene Build Finished in {totalTimer.Elapsed.TotalSeconds:F2}s ==========");
        }

        private static void RunPhase(string phaseName, Action action)
        {
            var sw = Stopwatch.StartNew();
            Debug.Log($"{LogPrefix} Phase [{phaseName}] starting...");
            action();
            sw.Stop();
            Debug.Log($"{LogPrefix} Phase [{phaseName}] completed in {sw.Elapsed.TotalSeconds:F2}s.");
        }

        #region Scene Sanity Audit

        private sealed class AuditReport
        {
            public string TerrainSummary = "none";
            public int TotalGameObjects;
            public int TerrainObjects;
            public int FoliageObjects;
            public int FoliagePlacedRoots;
            public int PropsObjects;
            public int PropsPlacedRoots;
            public int LightingObjects;
            public int CameraObjects;
            public int AudioVfxObjects;
            public int DecalProjectorCount;
            public int WaterDecalCount;
            public int ParticleSystemCount;
            public int TerrainTreeInstances;
            public int TerrainDetailLayers;
            public readonly Dictionary<string, int> FoliageBreakdown = new Dictionary<string, int>();
            public readonly Dictionary<string, int> PropsBreakdown = new Dictionary<string, int>();
            public readonly List<string> CameraSummaries = new List<string>();
            public readonly List<string> MissingScripts = new List<string>();
            public readonly List<string> MaterialErrors = new List<string>();
            public readonly HashSet<string> UniqueShaders = new HashSet<string>();
            public readonly List<string> FloatingWarnings = new List<string>();
            public readonly List<string> CameraWarnings = new List<string>();
            public int InspectedRenderers;
            public int InspectedPlacedRoots;
        }

        private static AuditReport RunSceneAudit(Scene scene, ForestBuildContext ctx)
        {
            var report = new AuditReport();

            // Count hierarchy categories.
            GameObject[] rootObjects = scene.GetRootGameObjects();
            var allObjects = new List<GameObject>(4096);
            for (int i = 0; i < rootObjects.Length; i++)
            {
                CollectHierarchy(rootObjects[i].transform, allObjects);
            }

            report.TotalGameObjects = allObjects.Count;
            report.TerrainObjects = CountDescendants(ctx.TerrainRoot);
            report.FoliageObjects = CountDescendants(ctx.FoliageRoot);
            report.PropsObjects = CountDescendants(ctx.PropsRoot);
            report.LightingObjects = CountDescendants(ctx.LightingRoot);
            report.CameraObjects = CountDescendants(ctx.CamerasRoot);
            report.AudioVfxObjects = CountDescendants(ctx.AudioVfxRoot);

            report.FoliagePlacedRoots = CollectPlacedCategoryCounts(ctx.FoliageRoot, report.FoliageBreakdown);
            report.PropsPlacedRoots = CollectPlacedCategoryCounts(ctx.PropsRoot, report.PropsBreakdown);

            if (ctx.TerrainData != null)
            {
                Vector3 sz = ctx.TerrainData.size;
                int layerCount = ctx.TerrainData.terrainLayers != null ? ctx.TerrainData.terrainLayers.Length : 0;
                string waterInfo = float.IsInfinity(ctx.WaterHeight) ? "none" : $"{ctx.WaterHeight:F2}m";
                report.TerrainSummary =
                    $"{sz.x:F0}x{sz.y:F0}x{sz.z:F0}m (HM={ctx.TerrainData.heightmapResolution}, AM={ctx.TerrainData.alphamapResolution}, Layers={layerCount}, WaterY={waterInfo})";
                report.TerrainTreeInstances = ctx.TerrainData.treeInstanceCount;
                report.TerrainDetailLayers = ctx.TerrainData.detailPrototypes != null
                    ? ctx.TerrainData.detailPrototypes.Length
                    : 0;
            }

            // Missing script, decal, particle, & material/shader audit across every object.
            for (int i = 0; i < allObjects.Count; i++)
            {
                GameObject go = allObjects[i];
                int missingCount = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go);
                if (missingCount > 0)
                {
                    report.MissingScripts.Add($"{GetHierarchyPath(go.transform)} ({missingCount} missing)");
                }

                Renderer renderer = go.GetComponent<Renderer>();
                if (renderer != null)
                {
                    report.InspectedRenderers++;
                    AuditRendererMaterials(renderer, report);
                }

                DecalProjector decal = go.GetComponent<DecalProjector>();
                if (decal != null)
                {
                    report.DecalProjectorCount++;
                    AuditMaterial(decal.material, $"{GetHierarchyPath(go.transform)} [DecalProjector]", report);
                }

                if (go.GetComponent<WaterDecal>() != null)
                {
                    report.WaterDecalCount++;
                }

                if (go.GetComponent<ParticleSystem>() != null)
                {
                    report.ParticleSystemCount++;
                }
            }

            // Terrain material & prototypes shader audit.
            if (ctx.Terrain != null)
            {
                AuditMaterial(ctx.Terrain.materialTemplate, $"{GetHierarchyPath(ctx.Terrain.transform)} [Terrain.materialTemplate]", report);
            }

            if (ctx.TerrainData != null)
            {
                TreePrototype[] treeProtos = ctx.TerrainData.treePrototypes;
                if (treeProtos != null)
                {
                    for (int i = 0; i < treeProtos.Length; i++)
                    {
                        if (treeProtos[i].prefab == null)
                        {
                            report.MaterialErrors.Add($"TerrainData.treePrototypes[{i}] has null prefab.");
                            continue;
                        }

                        foreach (Renderer r in treeProtos[i].prefab.GetComponentsInChildren<Renderer>(true))
                        {
                            AuditRendererMaterials(r, report, $"TreePrototype[{i}]:{treeProtos[i].prefab.name}");
                        }
                    }
                }

                DetailPrototype[] detailProtos = ctx.TerrainData.detailPrototypes;
                if (detailProtos != null)
                {
                    for (int i = 0; i < detailProtos.Length; i++)
                    {
                        if (!detailProtos[i].usePrototypeMesh)
                        {
                            report.MaterialErrors.Add(
                                $"TerrainData.detailPrototypes[{i}] uses legacy 2D billboard grass (unsupported in HDRP 17).");
                            continue;
                        }

                        if (detailProtos[i].prototype != null)
                        {
                            foreach (Renderer r in detailProtos[i].prototype.GetComponentsInChildren<Renderer>(true))
                            {
                                AuditRendererMaterials(r, report, $"DetailPrototype[{i}]:{detailProtos[i].prototype.name}");
                            }
                        }
                    }
                }
            }

            // Floating object check for placed Foliage & Props.
            if (ctx.Terrain != null)
            {
                AuditFloatingUnderRoot(ctx.FoliageRoot, ctx.Terrain, ctx.TerrainBounds, ctx.WaterHeight, report);
                AuditFloatingUnderRoot(ctx.PropsRoot, ctx.Terrain, ctx.TerrainBounds, ctx.WaterHeight, report);
            }

            // Camera sightline check.
            var camerasToAudit = new List<Camera>();
            if (ctx.MainCamera != null)
            {
                camerasToAudit.Add(ctx.MainCamera);
            }

            for (int i = 0; i < ctx.PreviewCameras.Count; i++)
            {
                if (ctx.PreviewCameras[i] != null && !camerasToAudit.Contains(ctx.PreviewCameras[i]))
                {
                    camerasToAudit.Add(ctx.PreviewCameras[i]);
                }
            }

            AuditCameras(camerasToAudit, ctx.Terrain, report);
            return report;
        }

        private static void AuditRendererMaterials(Renderer renderer, AuditReport report, string ownerOverride = null)
        {
            string owner = ownerOverride ?? GetHierarchyPath(renderer.transform);
            Material[] mats = renderer.sharedMaterials;
            if (mats == null || mats.Length == 0)
            {
                report.MaterialErrors.Add($"{owner}: no sharedMaterials assigned.");
                return;
            }

            for (int i = 0; i < mats.Length; i++)
            {
                AuditMaterial(mats[i], $"{owner} [slot {i}]", report);
            }
        }

        private static void AuditMaterial(Material mat, string owner, AuditReport report)
        {
            if (mat == null)
            {
                report.MaterialErrors.Add($"{owner}: NULL material.");
                return;
            }

            Shader shader = mat.shader;
            if (shader == null)
            {
                report.MaterialErrors.Add($"{owner} ({mat.name}): NULL shader.");
                return;
            }

            report.UniqueShaders.Add(shader.name);

            if (string.Equals(shader.name, "Hidden/InternalErrorShader", StringComparison.Ordinal))
            {
                report.MaterialErrors.Add($"{owner} ({mat.name}): Hidden/InternalErrorShader.");
            }
            else if (!shader.isSupported)
            {
                report.MaterialErrors.Add($"{owner} ({mat.name}): unsupported shader '{shader.name}'.");
            }
            else if (!shader.name.StartsWith("HDRP/", StringComparison.Ordinal) && ShaderUtil.ShaderHasError(shader))
            {
                report.MaterialErrors.Add($"{owner} ({mat.name}): shader has compile error '{shader.name}'.");
            }
        }

        private static void AuditFloatingUnderRoot(
            Transform categoryRoot,
            Terrain terrain,
            Bounds terrainBounds,
            float waterHeight,
            AuditReport report)
        {
            if (categoryRoot == null)
            {
                return;
            }

            var placedRoots = new List<Transform>();
            CollectPlacedObjectRoots(categoryRoot, placedRoots);

            float terrainBaseY = terrain.transform.position.y;
            TerrainCollider terrainCollider = terrain.GetComponent<TerrainCollider>();
            bool hasWater = !float.IsInfinity(waterHeight) && !float.IsNaN(waterHeight);

            for (int i = 0; i < placedRoots.Count; i++)
            {
                Transform obj = placedRoots[i];
                if (obj == null || !obj.gameObject.activeInHierarchy)
                {
                    continue;
                }

                // Skip water surfaces, particles, volumes, decals, wind zones, fish, or distant backdrop mountains.
                if (IsExemptFromGroundingCheck(obj))
                {
                    continue;
                }

                if (!TryGetPrimaryWorldBounds(obj, out Bounds worldBounds))
                {
                    continue;
                }

                report.InspectedPlacedRoots++;

                // Ignore distant backdrop objects placed outside terrain XZ bounds.
                Vector3 center = worldBounds.center;
                if (center.x < terrainBounds.min.x || center.x > terrainBounds.max.x ||
                    center.z < terrainBounds.min.z || center.z > terrainBounds.max.z)
                {
                    continue;
                }

                // Allow half-submerged / floating river driftwood resting in the water surface.
                if (hasWater && obj.name.IndexOf("driftwood", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    worldBounds.min.y <= waterHeight + 0.35f && worldBounds.max.y >= waterHeight - 0.5f)
                {
                    continue;
                }

                float centerTerrainY = terrain.SampleHeight(new Vector3(center.x, 0f, center.z)) + terrainBaseY;
                float pivotTerrainY = terrain.SampleHeight(new Vector3(obj.position.x, 0f, obj.position.z)) + terrainBaseY;
                float maxSupportTerrainY = Mathf.Max(centerTerrainY, pivotTerrainY);

                float gap = worldBounds.min.y - maxSupportTerrainY;
                if (gap <= FloatingToleranceMeters)
                {
                    continue;
                }

                // Check if resting on another prop/bridge/rock/stump/log collider below it.
                bool supportedByOtherCollider = false;
                Vector3 rayOrigin = new Vector3(center.x, worldBounds.min.y + 0.5f, center.z);
                RaycastHit[] hits = Physics.RaycastAll(rayOrigin, Vector3.down, gap + 1.0f);
                for (int h = 0; h < hits.Length; h++)
                {
                    Collider col = hits[h].collider;
                    if (col == null || col == terrainCollider || col.transform.IsChildOf(obj))
                    {
                        continue;
                    }

                    if (worldBounds.min.y - hits[h].point.y <= FloatingToleranceMeters)
                    {
                        supportedByOtherCollider = true;
                        break;
                    }
                }

                if (!supportedByOtherCollider)
                {
                    report.FloatingWarnings.Add(
                        $"{GetHierarchyPath(obj)} floats by {gap:F2}m (boundsMinY={worldBounds.min.y:F2}, terrainY={maxSupportTerrainY:F2}, pos={obj.position})");
                }
            }
        }

        private static bool IsExemptFromGroundingCheck(Transform tr)
        {
            string lowerName = tr.name.ToLowerInvariant();
            if (lowerName.Contains("water") || lowerName.Contains("backdrop") || lowerName.Contains("background") ||
                lowerName.Contains("mountain_bg") || lowerName.Contains("distant") || lowerName.Contains("particle") ||
                lowerName.Contains("dust") || lowerName.Contains("cloud") || lowerName.Contains("fog") ||
                lowerName.Contains("volume") || lowerName.Contains("wind") || lowerName.Contains("decal") ||
                lowerName.Contains("fish") || lowerName.Contains("trout") || lowerName.Contains("perch") ||
                lowerName.Contains("foam") || lowerName.Contains("splash") || lowerName.Contains("mist") ||
                lowerName.Contains("spray"))
            {
                return true;
            }

            if (tr.GetComponent<WaterSurface>() != null || tr.GetComponent<Volume>() != null ||
                tr.GetComponent<ParticleSystem>() != null || tr.GetComponent<DecalProjector>() != null ||
                tr.GetComponent<WaterDecal>() != null)
            {
                return true;
            }

            return false;
        }

        private static void CollectPlacedObjectRoots(Transform parent, List<Transform> results)
        {
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (IsPlacedLeafRoot(child))
                {
                    results.Add(child);
                }
                else
                {
                    // Grouping container (e.g. "Trees", "Bushes", "Rocks", "Ruins").
                    CollectPlacedObjectRoots(child, results);
                }
            }
        }

        private static bool TryGetPrimaryWorldBounds(Transform root, out Bounds combined)
        {
            combined = default;
            bool hasBounds = false;

            // Prefer LOD0 renderers when an LODGroup exists so billboard/impostor meshes do not skew grounding.
            LODGroup lodGroup = root.GetComponentInChildren<LODGroup>(false);
            if (lodGroup != null)
            {
                LOD[] lods = lodGroup.GetLODs();
                if (lods != null && lods.Length > 0 && lods[0].renderers != null)
                {
                    for (int i = 0; i < lods[0].renderers.Length; i++)
                    {
                        Renderer r = lods[0].renderers[i];
                        if (r == null || !r.enabled || r is ParticleSystemRenderer)
                        {
                            continue;
                        }

                        if (!hasBounds)
                        {
                            combined = r.bounds;
                            hasBounds = true;
                        }
                        else
                        {
                            combined.Encapsulate(r.bounds);
                        }
                    }
                }
            }

            if (hasBounds)
            {
                return true;
            }

            MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(false);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (!renderers[i].enabled)
                {
                    continue;
                }

                if (!hasBounds)
                {
                    combined = renderers[i].bounds;
                    hasBounds = true;
                }
                else
                {
                    combined.Encapsulate(renderers[i].bounds);
                }
            }

            return hasBounds;
        }

        private static void AuditCameras(List<Camera> cameras, Terrain terrain, AuditReport report)
        {
            if (cameras.Count == 0)
            {
                report.CameraWarnings.Add("No MainCamera or PreviewCameras registered on ForestBuildContext.");
                return;
            }

            TerrainCollider terrainCollider = terrain != null ? terrain.GetComponent<TerrainCollider>() : null;
            float terrainBaseY = terrain != null ? terrain.transform.position.y : 0f;

            for (int i = 0; i < cameras.Count; i++)
            {
                Camera cam = cameras[i];
                if (cam == null)
                {
                    continue;
                }

                Vector3 pos = cam.transform.position;
                report.CameraSummaries.Add($"{cam.name} @ ({pos.x:F1}, {pos.y:F1}, {pos.z:F1})");
                if (terrain != null)
                {
                    float groundY = terrain.SampleHeight(pos) + terrainBaseY;
                    if (pos.y < groundY + 0.35f)
                    {
                        report.CameraWarnings.Add(
                            $"{cam.name}: positioned near/below terrain (camY={pos.y:F2}, terrainY={groundY:F2}).");
                    }
                }

                Collider[] overlaps = Physics.OverlapSphere(pos, 0.35f);
                for (int j = 0; j < overlaps.Length; j++)
                {
                    if (overlaps[j] == terrainCollider)
                    {
                        continue;
                    }

                    report.CameraWarnings.Add(
                        $"{cam.name}: overlaps collider '{GetHierarchyPath(overlaps[j].transform)}' at lens position.");
                }

                RaycastHit[] forwardHits = Physics.RaycastAll(pos, cam.transform.forward, 3.0f);
                for (int j = 0; j < forwardHits.Length; j++)
                {
                    if (forwardHits[j].collider == terrainCollider)
                    {
                        continue;
                    }

                    report.CameraWarnings.Add(
                        $"{cam.name}: immediate forward obstruction ({forwardHits[j].distance:F2}m) by '{GetHierarchyPath(forwardHits[j].collider.transform)}'.");
                }
            }
        }

        private static void LogAuditReport(AuditReport report)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{LogPrefix} ========== Scene Sanity Audit ==========");
            sb.AppendLine($"  Total GameObjects: {report.TotalGameObjects}");
            sb.AppendLine($"  Terrain:           {report.TerrainSummary} (Objects={report.TerrainObjects}, TreeInstances={report.TerrainTreeInstances}, DetailLayers={report.TerrainDetailLayers})");
            sb.AppendLine($"  Foliage Placed:    {report.FoliagePlacedRoots} roots ({report.FoliageObjects} GOs) {FormatBreakdown(report.FoliageBreakdown)}");
            sb.AppendLine($"  Props Placed:      {report.PropsPlacedRoots} roots ({report.PropsObjects} GOs) {FormatBreakdown(report.PropsBreakdown)}");
            sb.AppendLine($"  Decals & VFX:      DecalProjectors={report.DecalProjectorCount}, WaterDecals={report.WaterDecalCount}, ParticleSystems={report.ParticleSystemCount}");
            sb.AppendLine($"  Lighting Objects:  {report.LightingObjects}");
            sb.AppendLine($"  Camera Objects:    {report.CameraObjects} ({string.Join(" | ", report.CameraSummaries)})");
            sb.AppendLine($"  AudioVFX Objects:  {report.AudioVfxObjects}");
            sb.AppendLine($"  Inspected Renderers: {report.InspectedRenderers}, Grounding-Checked Placed Roots: {report.InspectedPlacedRoots}");
            sb.AppendLine($"  Missing Scripts:   {report.MissingScripts.Count}");
            sb.AppendLine($"  Material/Shader Errors: {report.MaterialErrors.Count}");
            sb.AppendLine($"  Floating Warnings: {report.FloatingWarnings.Count}");
            sb.AppendLine($"  Camera Warnings:   {report.CameraWarnings.Count}");

            var sortedShaders = new List<string>(report.UniqueShaders);
            sortedShaders.Sort(StringComparer.Ordinal);
            sb.AppendLine($"  Unique Shaders ({sortedShaders.Count}): {string.Join(", ", sortedShaders)}");
            Debug.Log(sb.ToString());

            LogAuditIssues("MISSING SCRIPT", report.MissingScripts, isError: true);
            LogAuditIssues("MATERIAL/SHADER ERROR", report.MaterialErrors, isError: true);
            LogAuditIssues("FLOATING OBJECT", report.FloatingWarnings, isError: false);
            LogAuditIssues("CAMERA OBSTRUCTION", report.CameraWarnings, isError: false);
        }

        private static void LogAuditIssues(string label, List<string> items, bool isError)
        {
            const int maxLogged = 30;
            for (int i = 0; i < Mathf.Min(items.Count, maxLogged); i++)
            {
                string msg = $"{LogPrefix} [{label}] {items[i]}";
                if (isError)
                {
                    Debug.LogError(msg);
                }
                else
                {
                    Debug.LogWarning(msg);
                }
            }

            if (items.Count > maxLogged)
            {
                string overflow = $"{LogPrefix} [{label}] ... and {items.Count - maxLogged} more.";
                if (isError)
                {
                    Debug.LogError(overflow);
                }
                else
                {
                    Debug.LogWarning(overflow);
                }
            }
        }

        #endregion

        #region Preview Screenshot Capture

        private static void CapturePreviewScreenshots(ForestBuildContext ctx, string outputDir)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Debug.LogError($"{LogPrefix} Graphics device is Null (did you pass -nographics?). Skipping screenshot capture.");
                return;
            }

            var cameras = new List<Camera>();
            for (int i = 0; i < ctx.PreviewCameras.Count; i++)
            {
                if (ctx.PreviewCameras[i] != null && !cameras.Contains(ctx.PreviewCameras[i]))
                {
                    cameras.Add(ctx.PreviewCameras[i]);
                }
            }

            if (cameras.Count == 0 && ctx.MainCamera != null)
            {
                cameras.Add(ctx.MainCamera);
            }

            if (cameras.Count == 0 && Camera.main != null)
            {
                cameras.Add(Camera.main);
            }

            if (cameras.Count == 0)
            {
                Debug.LogWarning($"{LogPrefix} No cameras available for screenshot capture.");
                return;
            }

            Directory.CreateDirectory(outputDir);
            Debug.Log($"{LogPrefix} Capturing {cameras.Count} preview screenshot(s) at {ScreenshotWidth}x{ScreenshotHeight} to: {outputDir}");

            DynamicGI.UpdateEnvironment();

            RenderTexture rt = new RenderTexture(
                ScreenshotWidth,
                ScreenshotHeight,
                24,
                RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB)
            {
                name = "ForestSceneBuilder_PreviewRT",
                antiAliasing = 1,
                useMipMap = false,
                autoGenerateMips = false
            };
            rt.Create();

            Texture2D readbackTex = new Texture2D(ScreenshotWidth, ScreenshotHeight, TextureFormat.RGBA32, mipChain: false, linear: false);

            try
            {
                for (int i = 0; i < cameras.Count; i++)
                {
                    Camera cam = cameras[i];
                    string fileName = SanitizeFileName(cam.name) + ".png";
                    string fullPath = Path.Combine(outputDir, fileName);
                    CaptureSingleCamera(cam, rt, readbackTex, fullPath);
                }
            }
            finally
            {
                RenderTexture.active = null;
                rt.Release();
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(readbackTex);
            }
        }

        private static void CaptureSingleCamera(Camera cam, RenderTexture rt, Texture2D readbackTex, string outputPath)
        {
            bool prevEnabled = cam.enabled;
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            try
            {
                HDAdditionalCameraData hdCam = cam.GetComponent<HDAdditionalCameraData>();
                LayerMask volumeMask = hdCam != null ? hdCam.volumeLayerMask : (LayerMask)~0;

                cam.enabled = true;
                cam.targetTexture = rt;
                cam.aspect = (float)ScreenshotWidth / ScreenshotHeight;

                // Warm up HDRP sky, volumetric fog, SSAO, and exposure buffers before final readback.
                for (int frame = 0; frame < WarmupRenderFrames; frame++)
                {
                    VolumeManager.instance.Update(cam.transform, volumeMask);
                    cam.Render();
                }

                RenderTexture.active = rt;
                readbackTex.ReadPixels(new Rect(0, 0, ScreenshotWidth, ScreenshotHeight), 0, 0, recalculateMipMaps: false);
                readbackTex.Apply(updateMipmaps: false, makeNoLongerReadable: false);

                AnalyzeCapturedImage(readbackTex, out float meanLuma, out float darkFraction, out float magentaFraction);

                byte[] pngBytes = readbackTex.EncodeToPNG();
                File.WriteAllBytes(outputPath, pngBytes);

                Debug.Log(
                    $"{LogPrefix} Screenshot saved: {outputPath} ({pngBytes.Length / 1024} KB, meanLuma={meanLuma:F3}, nearBlack={darkFraction * 100f:F1}%, magenta={magentaFraction * 100f:F2}%)");

                if (magentaFraction > 0.001f)
                {
                    Debug.LogError($"{LogPrefix} [VISUAL ERROR] Detected {magentaFraction * 100f:F2}% bright magenta pixels in '{cam.name}' — possible broken shader!");
                }

                if (meanLuma < 0.02f)
                {
                    Debug.LogWarning($"{LogPrefix} [VISUAL WARNING] Screenshot '{cam.name}' is extremely dark (meanLuma={meanLuma:F3}) — check HDRP exposure/lighting.");
                }
            }
            finally
            {
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                cam.ResetAspect();
                cam.enabled = prevEnabled;
            }
        }

        private static void AnalyzeCapturedImage(Texture2D tex, out float meanLuma, out float darkFraction, out float magentaFraction)
        {
            Color32[] pixels = tex.GetPixels32();
            if (pixels == null || pixels.Length == 0)
            {
                meanLuma = 0f;
                darkFraction = 1f;
                magentaFraction = 0f;
                return;
            }

            double lumaSum = 0.0;
            int darkCount = 0;
            int magentaCount = 0;

            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 c = pixels[i];
                float r = c.r / 255f;
                float g = c.g / 255f;
                float b = c.b / 255f;
                float luma = 0.2126f * r + 0.7152f * g + 0.0722f * b;
                lumaSum += luma;

                if (c.r <= 4 && c.g <= 4 && c.b <= 4)
                {
                    darkCount++;
                }

                // Classic Unity error shader bright magenta (#FF00FF).
                if (c.r >= 220 && c.g <= 35 && c.b >= 220)
                {
                    magentaCount++;
                }
            }

            meanLuma = (float)(lumaSum / pixels.Length);
            darkFraction = (float)darkCount / pixels.Length;
            magentaFraction = (float)magentaCount / pixels.Length;
        }

        #endregion

        #region Helpers

        private static void CollectHierarchy(Transform tr, List<GameObject> output)
        {
            output.Add(tr.gameObject);
            for (int i = 0; i < tr.childCount; i++)
            {
                CollectHierarchy(tr.GetChild(i), output);
            }
        }

        private static int CountDescendants(Transform root)
        {
            if (root == null)
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < root.childCount; i++)
            {
                count += 1 + CountDescendants(root.GetChild(i));
            }

            return count;
        }

        private static int CollectPlacedCategoryCounts(Transform root, Dictionary<string, int> counts)
        {
            if (root == null)
            {
                return 0;
            }

            int total = 0;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                var subRoots = new List<Transform>();
                CollectPlacedObjectRoots(child, subRoots);

                // If child holds nested sub-buckets (e.g. Groundcover/Grass, Groundcover/Understory),
                // report each nested bucket count so totals stay transparent.
                bool hasSubContainers = false;
                for (int c = 0; c < child.childCount; c++)
                {
                    Transform grandChild = child.GetChild(c);
                    if (!IsPlacedLeafRoot(grandChild) && grandChild.childCount > 0)
                    {
                        hasSubContainers = true;
                        var nestedRoots = new List<Transform>();
                        CollectPlacedObjectRoots(grandChild, nestedRoots);
                        counts[$"{child.name}/{grandChild.name}"] = nestedRoots.Count;
                    }
                }

                if (!hasSubContainers)
                {
                    int leafCount = subRoots.Count > 0 ? subRoots.Count : child.childCount;
                    counts[child.name] = leafCount;
                    total += leafCount;
                }
                else
                {
                    total += subRoots.Count;
                }
            }

            return total;
        }

        private static bool IsPlacedLeafRoot(Transform tr)
        {
            return PrefabUtility.IsAnyPrefabInstanceRoot(tr.gameObject) ||
                   tr.GetComponent<MeshRenderer>() != null ||
                   tr.GetComponent<LODGroup>() != null ||
                   tr.GetComponent<DecalProjector>() != null ||
                   tr.GetComponent<WaterDecal>() != null ||
                   tr.GetComponent<WaterSurface>() != null ||
                   tr.GetComponent<ParticleSystem>() != null;
        }

        private static string FormatBreakdown(Dictionary<string, int> breakdown)
        {
            if (breakdown.Count == 0)
            {
                return string.Empty;
            }

            var parts = new List<string>(breakdown.Count);
            foreach (KeyValuePair<string, int> kv in breakdown)
            {
                parts.Add($"{kv.Key}={kv.Value}");
            }

            return "(" + string.Join(", ", parts) + ")";
        }

        private static string GetHierarchyPath(Transform tr)
        {
            if (tr == null)
            {
                return "<null>";
            }

            var stack = new Stack<string>();
            Transform current = tr;
            while (current != null)
            {
                stack.Push(current.name);
                current = current.parent;
            }

            return string.Join("/", stack);
        }

        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "PreviewCamera";
            }

            char[] invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char ch = name[i];
                bool isInvalid = Array.IndexOf(invalid, ch) >= 0 || char.IsWhiteSpace(ch);
                sb.Append(isInvalid ? '_' : ch);
            }

            return sb.ToString();
        }

        private static string GetCommandLineArg(string key)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase))
                {
                    return args[i + 1];
                }
            }

            return null;
        }

        private static bool HasCommandLineFlag(string flag)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        #endregion
    }
}
