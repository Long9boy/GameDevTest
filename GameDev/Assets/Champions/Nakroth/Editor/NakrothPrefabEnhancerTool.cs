using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.Entity.Player;
using MagicaCloth2;
using UnityEditor;
using UnityEngine;

namespace Nakroth15010.EditorTools
{
    /// <summary>
    /// Automatically configures Nakroth's Battle and High-Detail Show prefabs with:
    /// - Battle Prefab: NakrothFootIK, NakrothHeadLookIK, SkillAimController (with Custom/SkillAimIndicator shader wired).
    /// - Show Prefab: MagicaCloth2 BoneCloth for Hair (all multi-bone Bone_Hair* chains) and Clothes/Tie (all multi-bone
    ///   Bone_Clothes* &amp; Bone_Tie* chains), plus anatomically fitted MagicaSphereCollider / MagicaCapsuleCollider on Head,
    ///   Spine2, Spine1, Pelvis, UpperArms, and Thighs.
    /// - Resources/SkillAimIndicator.mat so standalone builds always include Custom/SkillAimIndicator.
    /// </summary>
    [InitializeOnLoad]
    public static class NakrothPrefabEnhancerTool
    {
        private const string FlagRelativePath = "Temp/run_nakroth_prefab_enhancer.flag";
        private const string LogRelativePath = "Logs/NakrothPrefabEnhancer.log";
        private const string BattlePrefabPath = "Assets/Champions/Nakroth/Prefab/Player/15010_HanXin_BattlePlayer.prefab";
        private const string ShowPrefabPath = "Assets/Champions/Nakroth/Prefab/Show/15010_HanXin_Show1.prefab";
        private const string AimShaderPath = "Assets/Shaders/SkillAimIndicator.shader";
        private const string AimResourcesMatPath = "Assets/Resources/SkillAimIndicator.mat";

        private static double _nextPollTime;

        static NakrothPrefabEnhancerTool()
        {
            EditorApplication.delayCall += CheckAutoRunFlag;
            EditorApplication.update += PollAutoRunFlag;
        }

        private static void PollAutoRunFlag()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now < _nextPollTime)
                return;
            _nextPollTime = now + 1.5;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return;
            CheckAutoRunFlag();
        }

        private static void CheckAutoRunFlag()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string flagPath = Path.Combine(projectRoot, FlagRelativePath);
            if (!File.Exists(flagPath))
                return;

            try
            {
                File.Delete(flagPath);
            }
            catch
            {
                // Ignore transient file lock
            }

            RunEnhanceAll();
        }

        [MenuItem("Tools/Nakroth/Enhance Prefabs (IK + SkillAim + MagicaCloth2 + Colliders)")]
        public static void RunEnhanceAll()
        {
            var log = new StringBuilder();
            log.AppendLine($"=== NakrothPrefabEnhancerTool Run @ {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");

            try
            {
                Shader aimShader = EnsureAimIndicatorMaterial(log);
                EnhanceBattlePrefab(aimShader, log);
                EnhanceShowPrefabWithMagicaCloth(log);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                log.AppendLine("SUCCESS: All Nakroth prefab enhancements completed cleanly.");
            }
            catch (Exception ex)
            {
                log.AppendLine("ERROR: " + ex);
                Debug.LogError("[NakrothPrefabEnhancerTool] " + ex);
            }

            WriteLog(log.ToString());
            Debug.Log(log.ToString());
        }

        private static Shader EnsureAimIndicatorMaterial(StringBuilder log)
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(AimShaderPath);
            if (shader == null)
                shader = Shader.Find("Custom/SkillAimIndicator");

            if (shader == null)
            {
                log.AppendLine("WARNING: Custom/SkillAimIndicator shader not yet found at " + AimShaderPath);
                return null;
            }

            string resDir = Path.Combine(Application.dataPath, "Resources");
            if (!Directory.Exists(resDir))
                Directory.CreateDirectory(resDir);

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(AimResourcesMatPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, AimResourcesMatPath);
                log.AppendLine("Created Resources material: " + AimResourcesMatPath);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
                EditorUtility.SetDirty(mat);
                log.AppendLine("Updated Resources material shader: " + AimResourcesMatPath);
            }

            return shader;
        }

        private static void EnhanceBattlePrefab(Shader aimShader, StringBuilder log)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(BattlePrefabPath) == null)
            {
                log.AppendLine("ERROR: Battle prefab not found at " + BattlePrefabPath);
                return;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(BattlePrefabPath);
            try
            {
                NakrothFootIK footIK = root.GetComponent<NakrothFootIK>();
                if (footIK == null) footIK = root.AddComponent<NakrothFootIK>();
                footIK.groundMask = ~((1 << 2) | (1 << 4) | (1 << 5) | (1 << 8) | (1 << 9) | (1 << 10));
                footIK.ResolveRig();

                NakrothHeadLookIK headIK = root.GetComponent<NakrothHeadLookIK>();
                if (headIK == null) headIK = root.AddComponent<NakrothHeadLookIK>();
                headIK.onlyAutoResolveCameraForLocalPlayer = true;
                headIK.ResolveRig();

                SkillAimController skillAim = root.GetComponent<SkillAimController>();
                if (skillAim == null) skillAim = root.AddComponent<SkillAimController>();
                if (aimShader != null)
                {
                    var so = new SerializedObject(skillAim);
                    SerializedProperty shaderProp = so.FindProperty("indicatorShader");
                    if (shaderProp != null)
                    {
                        shaderProp.objectReferenceValue = aimShader;
                        so.ApplyModifiedPropertiesWithoutUndo();
                    }
                }

                // Clean any accidental MagicaCloth left on Battle root (MagicaCloth belongs on High-Detail Show prefab)
                DestroyChildIfExists(root.transform, "MagicaCloth_Hair");
                DestroyChildIfExists(root.transform, "MagicaCloth_Clothes");

                PrefabUtility.SaveAsPrefabAsset(root, BattlePrefabPath);
                log.AppendLine(
                    $"Battle Prefab Enhanced: FootIK(resolved={footIK.IsRigResolved}), " +
                    $"HeadLookIK(resolved={headIK.IsRigResolved}), SkillAimController(shader={(aimShader != null ? aimShader.name : "null")})");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void EnhanceShowPrefabWithMagicaCloth(StringBuilder log)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(ShowPrefabPath) == null)
            {
                log.AppendLine("ERROR: Show prefab not found at " + ShowPrefabPath);
                return;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(ShowPrefabPath);
            try
            {
                // 1. Clean any prior generated MagicaCloth objects & body colliders for idempotency
                DestroyChildIfExists(root.transform, "MagicaCloth_Hair");
                DestroyChildIfExists(root.transform, "MagicaCloth_Clothes");

                var oldColliders = root.GetComponentsInChildren<ColliderComponent>(true);
                for (int i = 0; i < oldColliders.Length; i++)
                {
                    if (oldColliders[i] != null && oldColliders[i].gameObject.name.StartsWith("NakrothMC2Col_"))
                        UnityEngine.Object.DestroyImmediate(oldColliders[i].gameObject);
                    else if (oldColliders[i] != null)
                        UnityEngine.Object.DestroyImmediate(oldColliders[i]);
                }

                // 2. Index skeleton bones
                var boneMap = new Dictionary<string, Transform>(256);
                Transform[] allTransforms = root.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < allTransforms.Length; i++)
                {
                    if (!boneMap.ContainsKey(allTransforms[i].name))
                        boneMap.Add(allTransforms[i].name, allTransforms[i]);
                }

                // 3. Create anatomically fitted MagicaCloth2 Body Colliders
                var hairColliders = new List<ColliderComponent>(8);
                var clothColliders = new List<ColliderComponent>(12);

                // Head Sphere Collider
                if (boneMap.TryGetValue("Bip001 Head", out Transform headTf))
                {
                    var headCol = CreateSphereCollider(headTf, "NakrothMC2Col_Head", root.transform, worldUpOffset: 0.095f, worldFwdOffset: 0.01f, radius: 0.13f);
                    hairColliders.Add(headCol);
                    clothColliders.Add(headCol);
                }

                // Chest (Spine2 -> Neck)
                if (boneMap.TryGetValue("Bip001 Spine2", out Transform spine2))
                {
                    boneMap.TryGetValue("Bip001 Neck", out Transform neck);
                    var chestCol = CreateFittedCapsuleCollider(spine2, neck, "NakrothMC2Col_Chest", startRadius: 0.155f, endRadius: 0.145f, fallbackLength: 0.24f, lengthScale: 1.05f);
                    hairColliders.Add(chestCol);
                    clothColliders.Add(chestCol);
                }

                // Waist / Mid-Torso (Spine1 -> Spine2)
                if (boneMap.TryGetValue("Bip001 Spine1", out Transform spine1))
                {
                    boneMap.TryGetValue("Bip001 Spine2", out Transform sp2);
                    var waistCol = CreateFittedCapsuleCollider(spine1, sp2, "NakrothMC2Col_Waist", startRadius: 0.135f, endRadius: 0.145f, fallbackLength: 0.20f, lengthScale: 1.0f);
                    clothColliders.Add(waistCol);
                }

                // Pelvis / Hips (Pelvis -> Spine)
                if (boneMap.TryGetValue("Bip001 Pelvis", out Transform pelvis))
                {
                    boneMap.TryGetValue("Bip001 Spine", out Transform spine);
                    var pelvisCol = CreateFittedCapsuleCollider(pelvis, spine, "NakrothMC2Col_Pelvis", startRadius: 0.155f, endRadius: 0.145f, fallbackLength: 0.20f, lengthScale: 1.0f);
                    clothColliders.Add(pelvisCol);
                }

                // Left & Right Upper Arms
                if (boneMap.TryGetValue("Bip001 L UpperArm", out Transform lUpperArm))
                {
                    boneMap.TryGetValue("Bip001 L Forearm", out Transform lForearm);
                    var lArmCol = CreateFittedCapsuleCollider(lUpperArm, lForearm, "NakrothMC2Col_L_UpperArm", startRadius: 0.075f, endRadius: 0.062f, fallbackLength: 0.26f, lengthScale: 0.92f);
                    hairColliders.Add(lArmCol);
                    clothColliders.Add(lArmCol);
                }
                if (boneMap.TryGetValue("Bip001 R UpperArm", out Transform rUpperArm))
                {
                    boneMap.TryGetValue("Bip001 R Forearm", out Transform rForearm);
                    var rArmCol = CreateFittedCapsuleCollider(rUpperArm, rForearm, "NakrothMC2Col_R_UpperArm", startRadius: 0.075f, endRadius: 0.062f, fallbackLength: 0.26f, lengthScale: 0.92f);
                    hairColliders.Add(rArmCol);
                    clothColliders.Add(rArmCol);
                }

                // Left & Right Thighs
                if (boneMap.TryGetValue("Bip001 L Thigh", out Transform lThigh))
                {
                    boneMap.TryGetValue("Bip001 L Calf", out Transform lCalf);
                    var lThighCol = CreateFittedCapsuleCollider(lThigh, lCalf, "NakrothMC2Col_L_Thigh", startRadius: 0.105f, endRadius: 0.082f, fallbackLength: 0.44f, lengthScale: 0.92f);
                    clothColliders.Add(lThighCol);
                }
                if (boneMap.TryGetValue("Bip001 R Thigh", out Transform rThigh))
                {
                    boneMap.TryGetValue("Bip001 R Calf", out Transform rCalf);
                    var rThighCol = CreateFittedCapsuleCollider(rThigh, rCalf, "NakrothMC2Col_R_Thigh", startRadius: 0.105f, endRadius: 0.082f, fallbackLength: 0.44f, lengthScale: 0.92f);
                    clothColliders.Add(rThighCol);
                }

                // 4. Collect multi-bone Hair root chains and Clothes/Tie root chains
                var hairRoots = new List<Transform>(24);
                var clothRoots = new List<Transform>(16);

                for (int i = 0; i < allTransforms.Length; i++)
                {
                    Transform t = allTransforms[i];
                    if (t == null || t.parent == null || t.childCount == 0)
                        continue;

                    string n = t.name;
                    string pn = t.parent.name;

                    if (n.StartsWith("Bone_Hair", StringComparison.Ordinal) && !pn.StartsWith("Bone_Hair", StringComparison.Ordinal))
                    {
                        hairRoots.Add(t);
                    }
                    else if ((n.StartsWith("Bone_Clothes", StringComparison.Ordinal) || n.StartsWith("Bone_Tie", StringComparison.Ordinal) || n.StartsWith("Bone_LingDai", StringComparison.Ordinal))
                        && !pn.StartsWith("Bone_Clothes", StringComparison.Ordinal)
                        && !pn.StartsWith("Bone_Tie", StringComparison.Ordinal)
                        && !pn.StartsWith("Bone_LingDai", StringComparison.Ordinal))
                    {
                        clothRoots.Add(t);
                    }
                }

                // 5. Create MagicaCloth_Hair BoneCloth
                if (hairRoots.Count > 0)
                {
                    CreateBoneClothObject(
                        root.transform,
                        "MagicaCloth_Hair",
                        hairRoots,
                        hairColliders,
                        gravity: 2.4f,
                        gravityFalloff: 0.68f,
                        damping: 0.16f,
                        particleRadius: 0.022f,
                        angleRestorationStiffness: 0.28f,
                        angleVelocityAttenuation: 0.72f,
                        limitAngleDeg: 46f,
                        worldInertia: 0.62f);
                }

                // 6. Create MagicaCloth_Clothes BoneCloth (Jacket, Coat tails, Tie)
                if (clothRoots.Count > 0)
                {
                    CreateBoneClothObject(
                        root.transform,
                        "MagicaCloth_Clothes",
                        clothRoots,
                        clothColliders,
                        gravity: 3.6f,
                        gravityFalloff: 0.50f,
                        damping: 0.20f,
                        particleRadius: 0.028f,
                        angleRestorationStiffness: 0.24f,
                        angleVelocityAttenuation: 0.76f,
                        limitAngleDeg: 54f,
                        worldInertia: 0.70f);
                }

                PrefabUtility.SaveAsPrefabAsset(root, ShowPrefabPath);
                log.AppendLine(
                    $"Show Prefab Enhanced ({ShowPrefabPath}): " +
                    $"HairRootChains={hairRoots.Count}, ClothRootChains={clothRoots.Count}, " +
                    $"HairColliders={hairColliders.Count}, ClothColliders={clothColliders.Count}");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static MagicaSphereCollider CreateSphereCollider(
            Transform parentBone,
            string childName,
            Transform modelRoot,
            float worldUpOffset,
            float worldFwdOffset,
            float radius)
        {
            var go = new GameObject(childName);
            go.transform.SetParent(parentBone, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            var col = go.AddComponent<MagicaSphereCollider>();
            Vector3 worldOffset = modelRoot.up * worldUpOffset + modelRoot.forward * worldFwdOffset;
            col.center = parentBone.InverseTransformVector(worldOffset);
            col.SetSize(radius);
            col.DataValidate();
            return col;
        }

        private static MagicaCapsuleCollider CreateFittedCapsuleCollider(
            Transform parentBone,
            Transform childBone,
            string childName,
            float startRadius,
            float endRadius,
            float fallbackLength,
            float lengthScale)
        {
            var go = new GameObject(childName);
            go.transform.SetParent(parentBone, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            var col = go.AddComponent<MagicaCapsuleCollider>();
            col.alignedOnCenter = true;

            Vector3 localVec = Vector3.left * fallbackLength;
            if (childBone != null)
            {
                Vector3 measured = parentBone.InverseTransformPoint(childBone.position);
                if (measured.sqrMagnitude > 0.0004f)
                    localVec = measured;
            }

            float ax = Mathf.Abs(localVec.x);
            float ay = Mathf.Abs(localVec.y);
            float az = Mathf.Abs(localVec.z);

            if (ax >= ay && ax >= az)
            {
                col.direction = MagicaCapsuleCollider.Direction.X;
                col.reverseDirection = localVec.x < 0f;
            }
            else if (ay >= ax && ay >= az)
            {
                col.direction = MagicaCapsuleCollider.Direction.Y;
                col.reverseDirection = localVec.y < 0f;
            }
            else
            {
                col.direction = MagicaCapsuleCollider.Direction.Z;
                col.reverseDirection = localVec.z < 0f;
            }

            float length = Mathf.Max(startRadius + endRadius + 0.02f, localVec.magnitude * lengthScale);
            col.center = localVec * 0.5f;
            col.SetSize(startRadius, endRadius, length);
            col.DataValidate();
            return col;
        }

        private static MagicaCloth CreateBoneClothObject(
            Transform parentRoot,
            string objName,
            List<Transform> rootBones,
            List<ColliderComponent> colliders,
            float gravity,
            float gravityFalloff,
            float damping,
            float particleRadius,
            float angleRestorationStiffness,
            float angleVelocityAttenuation,
            float limitAngleDeg,
            float worldInertia)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(parentRoot, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            MagicaCloth cloth = go.AddComponent<MagicaCloth>();
            ClothSerializeData data = cloth.SerializeData;

            data.clothType = ClothProcess.ClothType.BoneCloth;
            data.connectionMode = RenderSetupData.BoneConnectionMode.Line;
            data.updateMode = ClothUpdateMode.Normal;
            data.animationPoseRatio = 0.20f;
            data.rotationalInterpolation = 0.55f;
            data.rootRotation = 0.45f;
            data.blendWeight = 1.0f;

            data.rootBones.Clear();
            for (int i = 0; i < rootBones.Count; i++)
                data.rootBones.Add(rootBones[i]);

            data.gravity = gravity;
            data.gravityFalloff = gravityFalloff;
            data.damping = new CurveSerializeData(damping, 0.7f, 1.0f, true);
            data.radius = new CurveSerializeData(particleRadius, 0.8f, 1.0f, true);

            data.angleRestorationConstraint.useAngleRestoration = true;
            data.angleRestorationConstraint.stiffness = new CurveSerializeData(angleRestorationStiffness, 1.0f, 0.25f, true);
            data.angleRestorationConstraint.velocityAttenuation = angleVelocityAttenuation;
            data.angleRestorationConstraint.gravityFalloff = 0.2f;

            data.angleLimitConstraint.useAngleLimit = true;
            data.angleLimitConstraint.limitAngle = new CurveSerializeData(limitAngleDeg, 0.25f, 1.0f, true);
            data.angleLimitConstraint.stiffness = 0.85f;

            data.inertiaConstraint.worldInertia = worldInertia;
            data.inertiaConstraint.localInertia = 0.85f;
            data.inertiaConstraint.movementSpeedLimit.SetValue(true, 8.5f);
            data.inertiaConstraint.rotationSpeedLimit.SetValue(true, 720f);
            data.inertiaConstraint.teleportMode = InertiaConstraint.TeleportMode.Reset;

            data.colliderCollisionConstraint.mode = ColliderCollisionConstraint.Mode.Point;
            data.colliderCollisionConstraint.friction = 0.04f;
            data.colliderCollisionConstraint.colliderList.Clear();
            for (int i = 0; i < colliders.Count; i++)
                data.colliderCollisionConstraint.colliderList.Add(colliders[i]);

            data.cullingSettings.distanceCullingLength.SetValue(true, 50f);
            data.cullingSettings.distanceCullingFadeRatio = 0.1f;
            data.cullingSettings.distanceCullingKeepMesh = true;
            data.cullingSettings.cameraCullingMode = CullingSettings.CameraCullingMode.Keep;

            data.DataValidate();
            EditorUtility.SetDirty(cloth);
            return cloth;
        }

        private static void DestroyChildIfExists(Transform root, string childName)
        {
            Transform existing = root.Find(childName);
            if (existing != null)
                UnityEngine.Object.DestroyImmediate(existing.gameObject);
        }

        private static void WriteLog(string content)
        {
            try
            {
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string logPath = Path.Combine(projectRoot, LogRelativePath);
                string dir = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllText(logPath, content, Encoding.UTF8);
            }
            catch
            {
                // Ignore log IO failure
            }
        }
    }
}
