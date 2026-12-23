// ============================================================================
// BannerSetup.cs (Editor)
// Menu: Tools > Banner > Setup Banner Prefab
// Batchmode: Unity.exe -batchmode -quit -projectPath <proj> -executeMethod BannerSetup.SetupBannerPrefab
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public static class BannerSetup
{
    const string ModelPath      = "Assets/My Collection/banner/banner.fbx";
    const string MaterialsDir   = "Assets/My Collection/banner/Materials";
    const string TexturesDir    = "Assets/My Collection/banner/Textures";
    const string AnimDir        = "Assets/My Collection/banner/Animation";
    const string PrefabsDir     = "Assets/My Collection/banner/Prefabs";
    const string PrefabPath        = "Assets/My Collection/banner/Prefabs/banner.prefab";
    const string ControllerPath    = "Assets/My Collection/banner/Animation/Banner.controller";
    const string RuntimeAssetsPath = "Assets/Resources/BannerRuntimeAssets.asset";
    const string ActionName        = "Banner motion";
    const string PendingFlag       = "Temp/RunBannerSetup.flag";

    static BannerSetup()
    {
        EditorApplication.delayCall += RunPendingIfFlagged;
    }

    static void RunPendingIfFlagged()
    {
        if (!File.Exists(PendingFlag))
            return;
        File.Delete(PendingFlag);
        SetupBannerPrefab();
    }

    private sealed class BannerSetupPostprocessor : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (File.Exists(PendingFlag))
                EditorApplication.delayCall += RunPendingIfFlagged;
        }
    }

    [MenuItem("Tools/Banner/Setup Banner Prefab (Loop 'Banner motion' + LOD)")]
    public static void SetupBannerPrefab()
    {
        EnsureFolder(MaterialsDir);
        EnsureFolder(AnimDir);
        EnsureFolder(PrefabsDir);

        // 1. Configure FBX ModelImporter & force reimport of the newly exported FBX
        var importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
        if (importer == null)
        {
            Debug.LogError($"[BannerSetup] ModelImporter not found at: {ModelPath}");
            return;
        }

        importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
        importer.materialName = ModelImporterMaterialName.BasedOnMaterialName;
        importer.materialSearch = ModelImporterMaterialSearch.RecursiveUp;
        importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
        importer.importAnimation = true;
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.importBlendShapes = true;
        // Clear stale custom clip overrides first so defaultClipAnimations reflect the newly exported FBX
        importer.clipAnimations = Array.Empty<ModelImporterClipAnimation>();
        importer.SaveAndReimport();

        // 2. Configure looping on the "Banner motion" clip
        var defaultClips = importer.defaultClipAnimations;
        if (defaultClips == null || defaultClips.Length == 0)
        {
            Debug.LogError($"[BannerSetup] {ModelPath} has NO animation clips after import.");
            return;
        }

        var configuredClips = new ModelImporterClipAnimation[defaultClips.Length];
        bool matchedClip = false;
        for (int i = 0; i < defaultClips.Length; i++)
        {
            var clipAnim = defaultClips[i];
            bool isTarget = clipAnim.name.IndexOf(ActionName, StringComparison.OrdinalIgnoreCase) >= 0;
            if (isTarget || (!matchedClip && defaultClips.Length == 1))
            {
                clipAnim.name = ActionName;
                clipAnim.loopTime = true;
                clipAnim.loopPose = false;
                clipAnim.cycleOffset = 0f;
                matchedClip = true;
            }
            configuredClips[i] = clipAnim;
        }
        importer.clipAnimations = configuredClips;
        importer.SaveAndReimport();

        // 3. Extract materials from FBX into Assets/My Collection/banner/Materials & bind HDRP textures
        ExtractAndConfigureMaterials(importer);

        // 4. Locate imported AnimationClip and Avatar
        Object[] allAssets = AssetDatabase.LoadAllAssetsAtPath(ModelPath);
        AnimationClip motionClip = FindClip(allAssets, ActionName);
        if (motionClip == null)
        {
            Debug.LogError($"[BannerSetup] AnimationClip '{ActionName}' not found in {ModelPath}.");
            return;
        }

        Avatar avatar = null;
        foreach (var obj in allAssets)
        {
            if (obj is Avatar av)
            {
                avatar = av;
                break;
            }
        }

        // 5. Build or update Banner.controller with "Banner motion" as default looping state
        AnimatorController controller = EnsureController(ControllerPath, motionClip);

        // 6. Rebuild banner.prefab from banner.fbx inside an isolated preview scene
        var fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (fbxAsset == null)
        {
            Debug.LogError($"[BannerSetup] Failed to load FBX GameObject at: {ModelPath}");
            return;
        }

        Scene previewScene = EditorSceneManager.NewPreviewScene();
        GameObject instance = null;
        try
        {
            instance = PrefabUtility.InstantiatePrefab(fbxAsset, previewScene) as GameObject;
            if (instance == null)
            {
                Debug.LogError($"[BannerSetup] Failed to instantiate FBX prefab: {ModelPath}");
                return;
            }

            instance.name = "banner";
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            instance.transform.localScale = Vector3.one;

            var animator = instance.GetComponent<Animator>();
            if (animator == null)
                animator = instance.AddComponent<Animator>();
            if (avatar != null)
                animator.avatar = avatar;
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.updateMode = AnimatorUpdateMode.Normal;

            // Keep MeshCollider only on LOD0 so physics does not duplicate colliders across LOD levels
            foreach (var col in instance.GetComponentsInChildren<Collider>(true))
            {
                string n = col.gameObject.name;
                if (n.IndexOf("_LOD1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("_LOD2", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Object.DestroyImmediate(col);
                }
            }

            ConfigureLODGroup(instance);

            PrefabUtility.SaveAsPrefabAsset(instance, PrefabPath, out bool savedOk);
            if (!savedOk)
            {
                Debug.LogError($"[BannerSetup] Failed to save prefab at: {PrefabPath}");
                return;
            }
        }
        finally
        {
            if (instance != null)
                Object.DestroyImmediate(instance);
            if (previewScene.IsValid())
                EditorSceneManager.ClosePreviewScene(previewScene);
        }

        EnsureRuntimeAssetsAsset();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        VerifyPrefab(PrefabPath);
    }

    [MenuItem("Tools/Banner/Sync Banner Runtime Assets")]
    public static void EnsureRuntimeAssetsAsset()
    {
        EnsureFolder("Assets/Resources");

        var manifest = AssetDatabase.LoadAssetAtPath<BannerRuntimeAssets>(RuntimeAssetsPath);
        if (manifest == null)
        {
            manifest = ScriptableObject.CreateInstance<BannerRuntimeAssets>();
            AssetDatabase.CreateAsset(manifest, RuntimeAssetsPath);
        }

        manifest.bannerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        manifest.neutralClothTexture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/lambert2SG_BaseColor_Lightyellow.png");
        manifest.redClothTexture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/lambert2SG_BaseColor_Red.png");
        manifest.blueClothTexture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/lambert2SG_BaseColor_Blue.png");
        manifest.neutralFlagTexture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/flag_yellow.png");
        manifest.redFlagTexture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/flag_red.png");
        manifest.blueFlagTexture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/flag_blue.png");
        manifest.captureRingShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/BannerCaptureRing.shader");
        manifest.captureAuraShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/BannerCaptureAura.shader");
        manifest.billboardShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/XRayBillboardIcon.shader");

        EditorUtility.SetDirty(manifest);
        AssetDatabase.SaveAssets();
    }

    static void ExtractAndConfigureMaterials(ModelImporter importer)
    {
        bool hadRemaps = false;
        foreach (var kv in importer.GetExternalObjectMap())
        {
            if (kv.Key.type == typeof(Material))
            {
                importer.RemoveRemap(kv.Key);
                hadRemaps = true;
            }
        }
        if (hadRemaps)
        {
            AssetDatabase.WriteImportSettingsIfDirty(ModelPath);
            importer.SaveAndReimport();
        }

        if (Directory.Exists(MaterialsDir))
        {
            foreach (var file in Directory.GetFiles(MaterialsDir, "*.mat"))
            {
                string assetPath = file.Replace('\\', '/');
                AssetDatabase.DeleteAsset(assetPath);
            }
        }

        var remaps = new List<(AssetImporter.SourceAssetIdentifier id, Material mat)>();
        var extractedMats = new List<Material>();
        Object[] allAssets = AssetDatabase.LoadAllAssetsAtPath(ModelPath);
        foreach (var obj in allAssets)
        {
            if (obj is Material mat)
            {
                string dstPath = $"{MaterialsDir}/{mat.name}.mat";
                string err = AssetDatabase.ExtractAsset(mat, dstPath);
                if (!string.IsNullOrEmpty(err))
                {
                    Debug.LogWarning($"[BannerSetup] ExtractAsset({mat.name}) returned: {err}");
                }
                var extracted = AssetDatabase.LoadAssetAtPath<Material>(dstPath);
                if (extracted != null)
                {
                    remaps.Add((new AssetImporter.SourceAssetIdentifier(mat), extracted));
                    extractedMats.Add(extracted);
                }
            }
        }

        foreach (var (id, extracted) in remaps)
        {
            importer.AddRemap(id, extracted);
        }

        foreach (var mat in extractedMats)
        {
            ConfigureHdrpMaterialTextures(mat);
        }

        AssetDatabase.WriteImportSettingsIfDirty(ModelPath);
        importer.SaveAndReimport();
    }

    static void ConfigureHdrpMaterialTextures(Material mat)
    {
        if (mat == null) return;

        Shader hdrpLit = Shader.Find("HDRP/Lit");
        if (hdrpLit != null && mat.shader != hdrpLit)
            mat.shader = hdrpLit;

        string matBase = mat.name;
        var baseTex   = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/{matBase}_BaseColor.png");
        if (baseTex == null && matBase.IndexOf("lambert", StringComparison.OrdinalIgnoreCase) >= 0)
            baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/{matBase}_BaseColor_Lightyellow.png");
        var maskTex   = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/{matBase}_MaskMap.png");
        var normalTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/{matBase}_Normal.png");

        if (baseTex != null)
        {
            if (mat.HasProperty("_BaseColorMap")) mat.SetTexture("_BaseColorMap", baseTex);
            if (mat.HasProperty("_MainTex"))      mat.SetTexture("_MainTex", baseTex);
            if (mat.HasProperty("_BaseColor"))    mat.SetColor("_BaseColor", Color.white);
        }

        if (maskTex != null && mat.HasProperty("_MaskMap"))
        {
            mat.SetTexture("_MaskMap", maskTex);
            mat.EnableKeyword("_MASKMAP");
        }

        if (normalTex != null && mat.HasProperty("_NormalMap"))
        {
            mat.SetTexture("_NormalMap", normalTex);
            mat.EnableKeyword("_NORMALMAP");
            mat.EnableKeyword("_NORMALMAP_TANGENT_SPACE");
            if (mat.HasProperty("_NormalScale")) mat.SetFloat("_NormalScale", 1f);
        }

        // Cloth material (lambert2SG) uses alpha cutout + double-sided rendering in HDRP
        if (matBase.IndexOf("lambert", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            if (mat.HasProperty("_AlphaCutoffEnable"))    mat.SetFloat("_AlphaCutoffEnable", 1f);
            if (mat.HasProperty("_AlphaCutoff"))          mat.SetFloat("_AlphaCutoff", 0.5f);
            if (mat.HasProperty("_Cutoff"))               mat.SetFloat("_Cutoff", 0.5f);
            if (mat.HasProperty("_DoubleSidedEnable"))    mat.SetFloat("_DoubleSidedEnable", 1f);
            if (mat.HasProperty("_DoubleSidedNormalMode")) mat.SetFloat("_DoubleSidedNormalMode", 1f);
            if (mat.HasProperty("_CullMode"))             mat.SetFloat("_CullMode", 0f);
            if (mat.HasProperty("_CullModeForward"))      mat.SetFloat("_CullModeForward", 0f);
            mat.doubleSidedGI = true;
            mat.EnableKeyword("_ALPHATEST_ON");
            mat.EnableKeyword("_DOUBLESIDED_ON");
            mat.SetOverrideTag("RenderType", "TransparentCutout");
            mat.renderQueue = 2475;
        }

        ValidateHdrpMaterial(mat);
        EditorUtility.SetDirty(mat);
    }

    static void ValidateHdrpMaterial(Material mat)
    {
        var hdMatType = Type.GetType("UnityEditor.Rendering.HighDefinition.HDMaterial, Unity.RenderPipelines.HighDefinition.Editor");
        var validate = hdMatType?.GetMethod("ValidateMaterial", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Material) }, null);
        validate?.Invoke(null, new object[] { mat });
    }

    static AnimationClip FindClip(Object[] assets, string targetName)
    {
        AnimationClip fallback = null;
        foreach (var obj in assets)
        {
            if (obj is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
            {
                if (clip.name.Equals(targetName, StringComparison.OrdinalIgnoreCase) ||
                    clip.name.IndexOf(targetName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return clip;
                }
                if (fallback == null) fallback = clip;
            }
        }
        return fallback;
    }

    static AnimatorController EnsureController(string controllerPath, AnimationClip clip)
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
        if (controller == null)
            controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);

        if (controller.layers.Length == 0)
            controller.AddLayer("Base Layer");

        var layers = controller.layers;
        var sm = layers[0].stateMachine;

        AnimatorState targetState = null;
        foreach (var childState in sm.states)
        {
            if (childState.state != null && childState.state.name == ActionName)
            {
                targetState = childState.state;
                break;
            }
        }
        if (targetState == null)
            targetState = sm.AddState(ActionName);

        targetState.motion = clip;
        targetState.writeDefaultValues = true;
        sm.defaultState = targetState;

        EditorUtility.SetDirty(sm);
        EditorUtility.SetDirty(controller);
        return controller;
    }

    static void ConfigureLODGroup(GameObject root)
    {
        var lodGroup = root.GetComponent<LODGroup>();
        if (lodGroup == null)
            lodGroup = root.AddComponent<LODGroup>();

        var lod0Renderers = FindRenderersBySuffix(root, "_LOD0");
        var lod1Renderers = FindRenderersBySuffix(root, "_LOD1");
        var lod2Renderers = FindRenderersBySuffix(root, "_LOD2");

        if (lod0Renderers.Length == 0)
            lod0Renderers = root.GetComponentsInChildren<Renderer>(true);

        var lods = new List<LOD>
        {
            new LOD(0.45f, lod0Renderers),
        };
        if (lod1Renderers.Length > 0)
            lods.Add(new LOD(0.18f, lod1Renderers));
        if (lod2Renderers.Length > 0)
            lods.Add(new LOD(0.03f, lod2Renderers));

        lodGroup.SetLODs(lods.ToArray());
        lodGroup.fadeMode = LODFadeMode.None;
        lodGroup.animateCrossFading = false;
        lodGroup.RecalculateBounds();
    }

    static Renderer[] FindRenderersBySuffix(GameObject root, string suffix)
    {
        var list = new List<Renderer>();
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r.gameObject.name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                list.Add(r);
        }
        return list.ToArray();
    }

    static void VerifyPrefab(string prefabPath)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null)
        {
            Debug.LogError($"[BannerSetup] Verify failed: {prefabPath} missing.");
            return;
        }

        var anim = prefab.GetComponent<Animator>();
        var lodGroup = prefab.GetComponent<LODGroup>();
        var lods = lodGroup != null ? lodGroup.GetLODs() : Array.Empty<LOD>();
        var clip = (anim != null && anim.runtimeAnimatorController != null && anim.runtimeAnimatorController.animationClips.Length > 0)
            ? anim.runtimeAnimatorController.animationClips[0]
            : null;
        var bindings = clip != null ? AnimationUtility.GetCurveBindings(clip) : Array.Empty<EditorCurveBinding>();

        Debug.Log($"[BannerSetup] DONE! Prefab='{prefabPath}', AnimatorCtrl='{anim?.runtimeAnimatorController?.name}', " +
                  $"Clip='{clip?.name}', isLooping={clip?.isLooping}, length={clip?.length:F3}s, " +
                  $"curves={bindings.Length}, LODCount={lods.Length}");
        foreach (var b in bindings)
            Debug.Log($"[BannerSetup]   Curve: path='{b.path}' prop='{b.propertyName}'");

        for (int i = 0; i < lods.Length; i++)
        {
            int tris = 0;
            int blendShapes = 0;
            var matInfos = new List<string>();
            foreach (var r in lods[i].renderers)
            {
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null) { matInfos.Add("null"); continue; }
                    var tex = m.HasProperty("_BaseColorMap") ? m.GetTexture("_BaseColorMap") : null;
                    matInfos.Add($"{m.name}(tex={(tex != null ? tex.name : "none")})");
                }
                if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                {
                    tris += smr.sharedMesh.triangles.Length / 3;
                    blendShapes += smr.sharedMesh.blendShapeCount;
                }
                else if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh != null)
                {
                    tris += mf.sharedMesh.triangles.Length / 3;
                }
            }
            Debug.Log($"[BannerSetup]   LOD{i}: height>={lods[i].screenRelativeTransitionHeight:P0}, renderers={lods[i].renderers.Length}, tris={tris}, blendShapes={blendShapes}, mats=[{string.Join(", ", matInfos)}]");
        }
    }

    static void EnsureFolder(string assetFolderPath)
    {
        if (AssetDatabase.IsValidFolder(assetFolderPath))
            return;
        string parent = Path.GetDirectoryName(assetFolderPath)?.Replace('\\', '/');
        string folderName = Path.GetFileName(assetFolderPath);
        if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
            EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, folderName);
    }
}
