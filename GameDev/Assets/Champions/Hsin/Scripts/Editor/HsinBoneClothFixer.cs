using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MagicaCloth2;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Sửa cấu hình Bone_Cloth của Hsin để giảm xuyên chân trong khi giữ hiệu năng cao của BoneCloth:
/// 1) Tách phần váy trên Hsin theo đúng cấu trúc lưới thực tế của Hsin.fbx:
///    - Bone_Cloth         : Tà sau + 2 bên hông (ORG-Bone_Skirt011_L, 051_L, 051_R, 011_R) -> AutomaticMesh (mở xẻ tà trước)
///    - Bone_Cloth_Front   : Tà trước (ORG-Bone_Skirt001_L, ORG-Bone_Skirt001_R)              -> SequentialNonLoopMesh (nối ngang chắn đùi)
///    - Bone_Cloth_Ribbons : 2 dây ruy-băng ngắn ở eo trước (ORG-Bone_Piao101_L/R)            -> Line
/// 2) Đổi Collider Collision từ Point sang Edge trên cả 3 component để đoạn xương 12–15 cm và cạnh ngang đều va chạm với chân.
/// 3) Dùng Radius theo Curve (mỏng ở eo để không phồng lúc Idle, dày hơn ở vùng đùi/đầu gối/gấu váy).
/// 4) Tinh chỉnh Angle Limit / Triangle Bending / Damping và dựng lại InitData + SelectionData sạch.
/// </summary>
[InitializeOnLoad]
public static class HsinBoneClothFixer
{
    public const string HsinPrefabPath = "Assets/Champions/Hsin/Hsin.prefab";
    private const string RunOnceFlagPath = "Temp/run_hsin_bonecloth_fix.flag";
    private const string BackupPath = "Logs/Hsin.prefab.before_bonecloth_fix.bak";
    private const string LogPath = "Logs/HsinBoneClothFix.log";

    private const string BackClothGoName = "Bone_Cloth";
    private const string FrontClothGoName = "Bone_Cloth_Front";
    private const string RibbonsClothGoName = "Bone_Cloth_Ribbons";
    private const string MeshClothGoName = "Mesh_Cloth";

    private static readonly string[] BackSideRootNames =
    {
        "ORG-Bone_Skirt011_L",
        "ORG-Bone_Skirt051_L",
        "ORG-Bone_Skirt051_R",
        "ORG-Bone_Skirt011_R",
    };

    private static readonly string[] BackSideExtraFixedNames =
    {
        "ORG-Bone_Skirt061_L",
        "ORG-Bone_Skirt061_L_end",
        "ORG-Bone_Skirt061_R",
        "ORG-Bone_Skirt061_R_end",
    };

    private static readonly string[] FrontRootNames =
    {
        "ORG-Bone_Skirt001_L",
        "ORG-Bone_Skirt001_R",
    };

    private static readonly string[] RibbonRootNames =
    {
        "ORG-Bone_Piao101_L",
        "ORG-Bone_Piao101_R",
    };

    private static readonly string[] BackSideColliderNames =
    {
        "HsinCapsule_Hips",
        "HsinCapsule_Buttocks",
        "HsinCapsule_Thigh_L",
        "HsinCapsule_Thigh_R",
        "HsinCapsule_Calf_L",
        "HsinCapsule_Calf_R",
        "HsinCapsule_Forearm_L",
        "HsinCapsule_Forearm_R",
    };

    private static readonly string[] FrontColliderNames =
    {
        "HsinCapsule_Hips",
        "HsinCapsule_Thigh_L",
        "HsinCapsule_Thigh_R",
        "HsinCapsule_Calf_L",
        "HsinCapsule_Calf_R",
    };

    private static readonly string[] RibbonColliderNames =
    {
        "HsinCapsule_Hips",
        "HsinCapsule_Thigh_L",
        "HsinCapsule_Thigh_R",
    };

    static HsinBoneClothFixer()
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

        ApplyBoneClothAntiClipFix();
    }

    [MenuItem("Tools/Hsin/Fix Bone_Cloth (Anti-Clip)")]
    public static void ApplyBoneClothAntiClipFix()
    {
        var log = new StringBuilder();
        log.AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] Applying Hsin Bone_Cloth Anti-Clip Fix...");

        // Tạo bản sao lưu nguyên gốc 1 lần để có thể Revert nếu cần so sánh trước/sau
        try
        {
            if (!File.Exists(BackupPath) && File.Exists(HsinPrefabPath))
            {
                string dir = Path.GetDirectoryName(BackupPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.Copy(HsinPrefabPath, BackupPath, overwrite: false);
                log.AppendLine($"Created original backup at: {BackupPath}");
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
            string err = $"[HsinBoneClothFixer] Cannot load prefab at {HsinPrefabPath}";
            Debug.LogError(err);
            WriteLog(err);
            return;
        }

        try
        {
            var transformMap = BuildTransformMap(root.transform);
            var colliderMap = BuildColliderMap(root);

            // Đảm bảo Mesh_Cloth đang tắt khi test Bone_Cloth
            if (transformMap.TryGetValue(MeshClothGoName, out var meshClothTr))
            {
                meshClothTr.gameObject.SetActive(false);
            }

            // 1) Bone_Cloth: Tà sau + 2 bên hông (AutomaticMesh + Edge Collision)
            var backCloth = GetOrCreateChildCloth(root.transform, BackClothGoName);
            backCloth.gameObject.SetActive(true);
            backCloth.enabled = true;
            ConfigureSkirtCloth(
                cloth: backCloth,
                rootBoneNames: BackSideRootNames,
                extraFixedNames: BackSideExtraFixedNames,
                colliderNames: BackSideColliderNames,
                connectionMode: RenderSetupData.BoneConnectionMode.AutomaticMesh,
                radiusMax: 0.042f,
                radiusCurve: new AnimationCurve(
                    new Keyframe(0.0f, 0.48f),
                    new Keyframe(0.35f, 0.88f),
                    new Keyframe(1.0f, 1.0f)),
                dampingValue: 0.12f,
                tetherCompression: 0.30f,
                distanceCurveEnd: 0.70f,
                triangleBendingStiffness: 0.85f,
                angleRestoreStiffness: 0.25f,
                angleRestoreVelAtten: 0.75f,
                angleLimitDeg: 60.0f,
                angleLimitCurveStart: 0.50f,
                transformMap: transformMap,
                colliderMap: colliderMap,
                log: log);

            // 2) Bone_Cloth_Front: Tà trước (SequentialNonLoopMesh + Edge Collision)
            var frontCloth = GetOrCreateChildCloth(root.transform, FrontClothGoName);
            frontCloth.gameObject.SetActive(true);
            frontCloth.enabled = true;
            ConfigureSkirtCloth(
                cloth: frontCloth,
                rootBoneNames: FrontRootNames,
                extraFixedNames: null,
                colliderNames: FrontColliderNames,
                connectionMode: RenderSetupData.BoneConnectionMode.SequentialNonLoopMesh,
                radiusMax: 0.036f,
                radiusCurve: new AnimationCurve(
                    new Keyframe(0.0f, 0.35f),
                    new Keyframe(0.35f, 0.80f),
                    new Keyframe(1.0f, 1.0f)),
                dampingValue: 0.12f,
                tetherCompression: 0.25f,
                distanceCurveEnd: 0.80f,
                triangleBendingStiffness: 0.90f,
                angleRestoreStiffness: 0.22f,
                angleRestoreVelAtten: 0.75f,
                angleLimitDeg: 70.0f,
                angleLimitCurveStart: 0.60f,
                transformMap: transformMap,
                colliderMap: colliderMap,
                log: log);

            // 3) Bone_Cloth_Ribbons: 2 dây ruy-băng nhỏ eo trước (Line + Edge Collision)
            var ribbonCloth = GetOrCreateChildCloth(root.transform, RibbonsClothGoName);
            ribbonCloth.gameObject.SetActive(true);
            ribbonCloth.enabled = true;
            ConfigureSkirtCloth(
                cloth: ribbonCloth,
                rootBoneNames: RibbonRootNames,
                extraFixedNames: null,
                colliderNames: RibbonColliderNames,
                connectionMode: RenderSetupData.BoneConnectionMode.Line,
                radiusMax: 0.020f,
                radiusCurve: AnimationCurve.Linear(0.0f, 1.0f, 1.0f, 1.0f),
                dampingValue: 0.10f,
                tetherCompression: 0.30f,
                distanceCurveEnd: 0.60f,
                triangleBendingStiffness: 0.50f,
                angleRestoreStiffness: 0.20f,
                angleRestoreVelAtten: 0.75f,
                angleLimitDeg: 60.0f,
                angleLimitCurveStart: 0.60f,
                transformMap: transformMap,
                colliderMap: colliderMap,
                log: log);

            // Đặt thứ tự sibling gọn ngay sau Bone_Cloth
            int backIdx = backCloth.transform.GetSiblingIndex();
            frontCloth.transform.SetSiblingIndex(backIdx + 1);
            ribbonCloth.transform.SetSiblingIndex(backIdx + 2);

            if (editingOpenStage)
            {
                EditorSceneManager.MarkSceneDirty(prefabStage.scene);
                log.AppendLine("Applied directly to open Prefab Stage (remember to Ctrl+S or enable Auto Save).");
            }
            else
            {
                PrefabUtility.SaveAsPrefabAsset(root, HsinPrefabPath);
                AssetDatabase.SaveAssets();
                log.AppendLine($"Saved updated prefab: {HsinPrefabPath}");
            }

            Debug.Log(log.ToString());
            WriteLog(log.ToString());
        }
        catch (Exception ex)
        {
            log.AppendLine($"ERROR: {ex}");
            Debug.LogError($"[HsinBoneClothFixer] {ex}");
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

    [MenuItem("Tools/Hsin/Revert Bone_Cloth Backup")]
    public static void RevertBoneClothBackup()
    {
        if (!File.Exists(BackupPath))
        {
            Debug.LogWarning($"[HsinBoneClothFixer] Không tìm thấy file backup tại {BackupPath}");
            return;
        }

        File.Copy(BackupPath, HsinPrefabPath, overwrite: true);
        AssetDatabase.ImportAsset(HsinPrefabPath, ImportAssetOptions.ForceUpdate);
        AssetDatabase.Refresh();
        Debug.Log($"[HsinBoneClothFixer] Đã khôi phục {HsinPrefabPath} từ {BackupPath}");
    }

    private static void ConfigureSkirtCloth(
        MagicaCloth cloth,
        string[] rootBoneNames,
        string[] extraFixedNames,
        string[] colliderNames,
        RenderSetupData.BoneConnectionMode connectionMode,
        float radiusMax,
        AnimationCurve radiusCurve,
        float dampingValue,
        float tetherCompression,
        float distanceCurveEnd,
        float triangleBendingStiffness,
        float angleRestoreStiffness,
        float angleRestoreVelAtten,
        float angleLimitDeg,
        float angleLimitCurveStart,
        Dictionary<string, Transform> transformMap,
        Dictionary<string, ColliderComponent> colliderMap,
        StringBuilder log)
    {
        var sdata = cloth.SerializeData;
        sdata.clothType = ClothProcess.ClothType.BoneCloth;
        sdata.connectionMode = connectionMode;
        sdata.rotationalInterpolation = 0.5f;
        sdata.rootRotation = 0.5f;
        sdata.updateMode = ClothUpdateMode.AnimatorLinkage;
        sdata.animationPoseRatio = 0.0f;
        sdata.blendWeight = 1.0f;
        sdata.gravity = 5.0f;
        sdata.gravityDirection = new float3(0f, -1f, 0f);
        sdata.gravityFalloff = 0.0f;
        sdata.stablizationTimeAfterReset = 0.1f;

        // Root bones
        sdata.rootBones.Clear();
        var fixedSet = new HashSet<Transform>();
        foreach (string boneName in rootBoneNames)
        {
            if (transformMap.TryGetValue(boneName, out var tr))
            {
                sdata.rootBones.Add(tr);
                fixedSet.Add(tr);
            }
            else
            {
                log.AppendLine($"  WARNING [{cloth.name}]: Missing root bone '{boneName}'");
            }
        }

        if (extraFixedNames != null)
        {
            foreach (string fixedName in extraFixedNames)
            {
                if (transformMap.TryGetValue(fixedName, out var tr))
                {
                    fixedSet.Add(tr);
                }
            }
        }

        // Radius & Damping
        sdata.damping.SetValue(dampingValue);
        sdata.radius.SetValue(radiusMax, radiusCurve);

        // Inertia
        sdata.inertiaConstraint.worldInertia = 1.0f;
        sdata.inertiaConstraint.movementInertiaSmoothing = 0.4f;
        sdata.inertiaConstraint.movementSpeedLimit.SetValue(true, 5.0f);
        sdata.inertiaConstraint.rotationSpeedLimit.SetValue(true, 720.0f);
        sdata.inertiaConstraint.localInertia = 1.0f;
        sdata.inertiaConstraint.localMovementSpeedLimit.SetValue(true, 3.0f);
        sdata.inertiaConstraint.localRotationSpeedLimit.SetValue(true, 360.0f);
        sdata.inertiaConstraint.depthInertia = 0.7f;
        sdata.inertiaConstraint.centrifualAcceleration = 0.1f;
        sdata.inertiaConstraint.particleSpeedLimit.SetValue(true, 4.0f);

        // Constraints
        sdata.tetherConstraint.distanceCompression = tetherCompression;
        sdata.distanceConstraint.stiffness.SetValue(1.0f, 1.0f, distanceCurveEnd, true);
        sdata.triangleBendingConstraint.stiffness = triangleBendingStiffness;

        sdata.angleRestorationConstraint.useAngleRestoration = true;
        sdata.angleRestorationConstraint.stiffness.SetValue(angleRestoreStiffness, 1.0f, 0.25f, true);
        sdata.angleRestorationConstraint.velocityAttenuation = angleRestoreVelAtten;
        sdata.angleRestorationConstraint.gravityFalloff = 0.0f;

        sdata.angleLimitConstraint.useAngleLimit = true;
        sdata.angleLimitConstraint.limitAngle.SetValue(angleLimitDeg, angleLimitCurveStart, 1.0f, true);
        sdata.angleLimitConstraint.stiffness = 1.0f;

        // Collider Collision -> EDGE mode!
        sdata.colliderCollisionConstraint.mode = ColliderCollisionConstraint.Mode.Edge;
        sdata.colliderCollisionConstraint.friction = 0.05f;
        sdata.colliderCollisionConstraint.colliderList.Clear();
        foreach (string colName in colliderNames)
        {
            if (colliderMap.TryGetValue(colName, out var col))
            {
                sdata.colliderCollisionConstraint.colliderList.Add(col);
            }
            else
            {
                log.AppendLine($"  WARNING [{cloth.name}]: Missing collider '{colName}'");
            }
        }

        // Self Collision -> OFF (không cần thiết cho BoneCloth váy)
        sdata.selfCollisionConstraint.selfMode = SelfCollisionConstraint.SelfCollisionMode.None;

        // Wind
        sdata.wind.influence = 0.2f;
        sdata.wind.frequency = 1.0f;
        sdata.wind.turbulence = 1.0f;
        sdata.wind.blend = 0.7f;
        sdata.wind.synchronization = 0.7f;

        // Culling -> bật Distance Culling 30m để tối ưu khi xa camera
        sdata.cullingSettings.cameraCullingMode = CullingSettings.CameraCullingMode.AnimatorLinkage;
        sdata.cullingSettings.distanceCullingLength.SetValue(true, 30.0f);
        sdata.cullingSettings.distanceCullingFadeRatio = 0.2f;

        sdata.DataValidate();

        // Dựng lại InitData + SelectionData sạch từ rest pose của prefab
        var sdata2 = cloth.GetSerializeData2();
        sdata2.preBuildData.enabled = false;
        sdata2.initData.Clear();

        using (var setupData = new RenderSetupData(
            null,
            RenderSetupData.SetupType.BoneCloth,
            cloth.ClothTransform,
            sdata.rootBones,
            null,
            sdata.connectionMode,
            cloth.name))
        {
            if (setupData.IsSuccess())
            {
                var clothRecord = new TransformRecord(cloth.ClothTransform, read: true);
                var normalAdj = sdata.normalAlignmentSetting.adjustmentTransform
                    ? sdata.normalAlignmentSetting.adjustmentTransform
                    : cloth.ClothTransform;
                var normalRecord = new TransformRecord(normalAdj, read: true);

                sdata2.initData = new ClothInitSerializeData();
                sdata2.initData.Serialize(sdata, clothRecord, normalRecord, new List<RenderSetupData> { setupData });

                int tcnt = setupData.skinBoneCount;
                var sel = new SelectionData(tcnt);
                int fixCount = 0;
                int moveCount = 0;
                for (int i = 0; i < tcnt; i++)
                {
                    sel.positions[i] = math.transform(setupData.initRenderWorldtoLocal, setupData.transformPositions[i]);
                    var tr = setupData.transformList[i];
                    if (fixedSet.Contains(tr))
                    {
                        sel.attributes[i] = VertexAttribute.Fixed;
                        fixCount++;
                    }
                    else
                    {
                        sel.attributes[i] = VertexAttribute.Move;
                        moveCount++;
                    }
                }

                float maxLen = 0.0f;
                for (int i = 0; i < tcnt; i++)
                {
                    int pi = setupData.GetParentTransformIndex(i, true);
                    if (pi >= 0)
                    {
                        float len = math.distance(sel.positions[i], sel.positions[pi]);
                        if (len > maxLen) maxLen = len;
                    }
                }

                sel.maxConnectionDistance = maxLen;
                sel.userEdit = true;
                sdata2.selectionData = sel;

                log.AppendLine($"  [{cloth.name}] OK: mode={connectionMode}, colMode=Edge, roots={sdata.rootBones.Count}, bones={tcnt} (Fix={fixCount}, Move={moveCount}), colliders={sdata.colliderCollisionConstraint.colliderList.Count}, radiusMax={radiusMax:F3}m");
            }
            else
            {
                log.AppendLine($"  ERROR [{cloth.name}]: RenderSetupData failed: {setupData.result.GetResultString()}");
            }
        }

        EditorUtility.SetDirty(cloth);
    }

    private static MagicaCloth GetOrCreateChildCloth(Transform parent, string childName)
    {
        var existing = parent.Find(childName);
        GameObject go;
        if (existing != null)
        {
            go = existing.gameObject;
        }
        else
        {
            go = new GameObject(childName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
        }

        var cloth = go.GetComponent<MagicaCloth>();
        if (cloth == null)
        {
            cloth = go.AddComponent<MagicaCloth>();
        }
        return cloth;
    }

    private static Dictionary<string, Transform> BuildTransformMap(Transform root)
    {
        var map = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (var tr in root.GetComponentsInChildren<Transform>(true))
        {
            if (!map.ContainsKey(tr.name))
            {
                map.Add(tr.name, tr);
            }
        }
        return map;
    }

    private static Dictionary<string, ColliderComponent> BuildColliderMap(GameObject root)
    {
        var map = new Dictionary<string, ColliderComponent>(StringComparer.Ordinal);
        foreach (var col in root.GetComponentsInChildren<ColliderComponent>(true))
        {
            if (!map.ContainsKey(col.gameObject.name))
            {
                map.Add(col.gameObject.name, col);
            }
        }
        return map;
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
