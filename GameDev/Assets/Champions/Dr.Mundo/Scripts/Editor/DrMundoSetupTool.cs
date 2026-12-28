#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.Entity.Player;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace Game.Champions.DrMundo.Editor
{
    /// <summary>
    /// Công cụ tự động hoàn thiện asset Dr. Mundo (skin Giám Đốc) trong Unity HDRP:
    /// - Cấu hình ModelImporter (Generic Rig + Loop cho các clip idle/run/car/stun/emote).
    /// - Tạo 4 Material HDRP/Lit chuẩn từ texture gốc.
    /// - Tạo AnimatorController đầy đủ trạng thái chiến đấu, chạy xe giám đốc, biến hình Ult R, emote.
    /// - Tạo Prefab cặp giám đốc (BriefcaseProjectile.prefab) và Prefab tướng (Dr.Mundo.prefab)
    ///   với đầy đủ component chuẩn của game, ẩn sẵn các submesh phụ, tự động gắn toàn bộ SFX + VO.
    /// - Đồng bộ ChampionCatalog và xuất báo cáo xác minh tại Logs/DrMundoSetup.log.
    /// </summary>
    [InitializeOnLoad]
    public static class DrMundoSetupTool
    {
        private const string FlagRelativePath = "Temp/run_drmundo_setup.flag";
        private const string LogRelativePath = "Logs/DrMundoSetup.log";

        private const string Root = "Assets/Champions/Dr.Mundo";
        private const string ModelFbxPath = Root + "/Model/Dr.Mundo.fbx";
        private const string BriefcaseFbxPath = Root + "/Model/DrMundo_Briefcase.fbx";
        private const string TexturesDir = Root + "/Textures";
        private const string MaterialsDir = Root + "/Materials";
        private const string AnimatorPath = Root + "/AnimatorController/Dr.Mundo_AnimatorController.controller";
        private const string BriefcasePrefabPath = Root + "/Prefab/BriefcaseProjectile.prefab";
        private const string HeroPrefabPath = Root + "/Dr.Mundo.prefab";
        private const string SfxDir = Root + "/Audio/SFX";
        private const string VoDir = Root + "/Audio/VO";
        private const string ConfigJsonPath = Root + "/Data/Dr.Mundo-config.json";
        private const string DamageJsonPath = Root + "/Data/Dr.Mundo-damage.json";
        private const string AimShaderPath = "Assets/Shaders/SkillAimIndicator.shader";
        private const string SharedHitVfxPath = "Assets/Champions/Hsin/VFX/Hit.prefab";

        private static readonly HashSet<string> LoopClipNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "drmundo_idle01", "drmundo_idle02", "drmundo_idle03", "base_drmundo_idle01",
            "drmundo_run01", "drmundo_run02", "drmundo_run_passive", "drmundo_run_passive02",
            "run_homeguard", "base_drmundo_stun", "dance", "joke_loop", "taunt_loop", "channel"
        };

        private static double _nextPollTime;

        static DrMundoSetupTool()
        {
            EditorApplication.delayCall += CheckAutoRunFlag;
            EditorApplication.update += PollAutoRunFlag;
        }

        private static void PollAutoRunFlag()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now < _nextPollTime) return;
            _nextPollTime = now + 1.5;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            CheckAutoRunFlag();
        }

        private static void CheckAutoRunFlag()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string flagPath = Path.Combine(projectRoot, FlagRelativePath);
            if (!File.Exists(flagPath)) return;

            try { File.Delete(flagPath); } catch { }
            BuildAllAssets(interactive: false);
        }

        [MenuItem("Tools/Dr.Mundo/Build Prefab, Animator & HDRP Assets")]
        public static void BuildAllMenu()
        {
            BuildAllAssets(interactive: true);
        }

        public static void BuildAllAssets(bool interactive)
        {
            var log = new StringBuilder();
            log.AppendLine($"=== DrMundoSetupTool Run @ {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");

            try
            {
                EnsureFolder(MaterialsDir);
                EnsureFolder(Root + "/AnimatorController");
                EnsureFolder(Root + "/Prefab");

                // 1. Configure Skill Icons as Sprites
                ConfigureSkillIcon("Assets/Resources/UI/Skills/skill_dr.mundo_q.png");
                ConfigureSkillIcon("Assets/Resources/UI/Skills/skill_dr.mundo_e.png");
                ConfigureSkillIcon("Assets/Resources/UI/Skills/skill_dr.mundo_r.png");

                // 2. Configure FBX ModelImporters (Generic rig + proper loop flags)
                ConfigureModelImporter(ModelFbxPath, configureClips: true, log);
                ConfigureModelImporter(BriefcaseFbxPath, configureClips: false, log);

                // 3. Create / Validate HDRP/Lit Materials
                Material matBody = CreateOrUpdateHdrpMaterial(MaterialsDir + "/DrMundo_Body.mat", TexturesDir + "/drmundo_skin03_tx_cm.png", smoothness: 0.28f, metallic: 0.05f, log);
                Material matUlt = CreateOrUpdateHdrpMaterial(MaterialsDir + "/DrMundo_Ult.mat", TexturesDir + "/drmundo_skin03_ult_tx_cm.png", smoothness: 0.34f, metallic: 0.08f, log);
                Material matWeapon = CreateOrUpdateHdrpMaterial(MaterialsDir + "/DrMundo_Weapon.mat", TexturesDir + "/drmundo_skin03_weapon_tx_cm.png", smoothness: 0.42f, metallic: 0.16f, log);
                Material matCar = CreateOrUpdateHdrpMaterial(MaterialsDir + "/DrMundo_Car.mat", TexturesDir + "/drmundo_skin03_car_tx_cm.png", smoothness: 0.68f, metallic: 0.28f, log);

                // 4. Build AnimatorController
                AnimatorController animController = BuildAnimatorController(log);

                // 5. Build Briefcase Projectile Prefab
                GameObject briefcasePrefab = BuildBriefcasePrefab(matWeapon, log);

                // 6. Build Main Dr.Mundo Hero Prefab
                BuildHeroPrefab(animController, briefcasePrefab, matBody, matUlt, matWeapon, matCar, log);

                // 7. Sync ChampionCatalog
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                ChampionCatalog.EnsureCatalogAsset();

                log.AppendLine("SUCCESS: Dr.Mundo setup completed cleanly.");
            }
            catch (Exception ex)
            {
                log.AppendLine("ERROR: " + ex);
                Debug.LogError("[DrMundoSetupTool] " + ex);
            }

            WriteLog(log.ToString());
            Debug.Log(log.ToString());

            if (interactive)
            {
                EditorUtility.DisplayDialog("Dr. Mundo Setup", "Đã build xong Prefab, AnimatorController, Material HDRP và đồng bộ ChampionCatalog!\nXem chi tiết tại: " + LogRelativePath, "OK");
            }
        }

        private static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) return;
            string parent = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            string leaf = Path.GetFileName(assetPath);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
                EnsureFolder(parent);
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(leaf))
                AssetDatabase.CreateFolder(parent, leaf);
        }

        private static void ConfigureSkillIcon(string assetPath)
        {
            var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (imp == null) return;
            bool dirty = false;
            if (imp.textureType != TextureImporterType.Sprite) { imp.textureType = TextureImporterType.Sprite; dirty = true; }
            if (imp.spriteImportMode != SpriteImportMode.Single) { imp.spriteImportMode = SpriteImportMode.Single; dirty = true; }
            if (imp.mipmapEnabled) { imp.mipmapEnabled = false; dirty = true; }
            if (dirty) imp.SaveAndReimport();
        }

        private static void ConfigureModelImporter(string fbxPath, bool configureClips, StringBuilder log)
        {
            var imp = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (imp == null)
            {
                log.AppendLine($"WARNING: ModelImporter not found for {fbxPath}");
                return;
            }

            bool dirty = false;
            if (configureClips)
            {
                if (imp.animationType != ModelImporterAnimationType.Generic) { imp.animationType = ModelImporterAnimationType.Generic; dirty = true; }
                if (!imp.importAnimation) { imp.importAnimation = true; dirty = true; }
                if (imp.animationCompression != ModelImporterAnimationCompression.Optimal) { imp.animationCompression = ModelImporterAnimationCompression.Optimal; dirty = true; }

                ModelImporterClipAnimation[] defaults = imp.defaultClipAnimations;
                if (defaults != null && defaults.Length > 0)
                {
                    var clips = new ModelImporterClipAnimation[defaults.Length];
                    for (int i = 0; i < defaults.Length; i++)
                    {
                        ModelImporterClipAnimation c = defaults[i];
                        string clean = StripPipePrefix(c.name);
                        c.name = clean;
                        c.loopTime = LoopClipNames.Contains(clean);
                        clips[i] = c;
                    }
                    imp.clipAnimations = clips;
                    dirty = true;
                    log.AppendLine($"Configured {clips.Length} FBX animation clips in {fbxPath}");
                }
            }
            else
            {
                if (imp.animationType != ModelImporterAnimationType.None) { imp.animationType = ModelImporterAnimationType.None; dirty = true; }
                if (imp.importAnimation) { imp.importAnimation = false; dirty = true; }
            }

            if (dirty)
            {
                imp.SaveAndReimport();
            }
        }

        private static Material CreateOrUpdateHdrpMaterial(string matPath, string texPath, float smoothness, float metallic, StringBuilder log)
        {
            Shader hdrpLit = Shader.Find("HDRP/Lit");
            if (hdrpLit == null)
                throw new InvalidOperationException("Shader 'HDRP/Lit' not found!");

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex == null)
                log.AppendLine($"WARNING: Texture missing at {texPath}");

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(hdrpLit);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else if (mat.shader != hdrpLit)
            {
                mat.shader = hdrpLit;
            }

            mat.SetColor("_BaseColor", Color.white);
            if (tex != null)
                mat.SetTexture("_BaseColorMap", tex);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_DoubleSidedEnable", 0f);
            HDMaterial.ValidateMaterial(mat);
            EditorUtility.SetDirty(mat);
            log.AppendLine($"Material ready: {matPath} (tex={(tex != null ? tex.name : "NULL")}, shader={mat.shader.name})");
            return mat;
        }

        private static AnimatorController BuildAnimatorController(StringBuilder log)
        {
            var clipMap = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(ModelFbxPath);
            for (int i = 0; i < assets.Length; i++)
            {
                if (assets[i] is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                {
                    string clean = StripPipePrefix(clip.name);
                    if (!clipMap.ContainsKey(clean))
                        clipMap[clean] = clip;
                }
            }
            log.AppendLine($"Loaded {clipMap.Count} AnimationClips from {ModelFbxPath}");

            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(AnimatorPath) != null)
                AssetDatabase.DeleteAsset(AnimatorPath);

            AnimatorController ctrl = AnimatorController.CreateAnimatorControllerAtPath(AnimatorPath);
            AnimatorStateMachine sm = ctrl.layers[0].stateMachine;

            AnimationClip Find(params string[] names)
            {
                for (int i = 0; i < names.Length; i++)
                {
                    if (clipMap.TryGetValue(names[i], out AnimationClip c) && c != null)
                        return c;
                }
                log.AppendLine($"WARNING: Missing clip for candidates: {string.Join(", ", names)}");
                return null;
            }

            AnimatorState Add(string stateName, Vector3 pos, params string[] clipCandidates)
            {
                AnimatorState st = sm.AddState(stateName, pos);
                st.motion = Find(clipCandidates);
                st.writeDefaultValues = true;
                return st;
            }

            AnimatorState stIdle = Add("Idle", new Vector3(260, 0, 0), "drmundo_idle01", "base_drmundo_idle01");
            sm.defaultState = stIdle;

            Add("Run", new Vector3(260, 70, 0), "drmundo_run01", "drmundo_run02");
            Add("CarIn", new Vector3(520, 0, 0), "run_homeguard_in");
            Add("CarLoop", new Vector3(520, 70, 0), "run_homeguard");
            Add("CarOut", new Vector3(520, 140, 0), "run_homeguard_to_idle", "run_homguard_to_run");

            Add("Attack1", new Vector3(260, 160, 0), "attack1");
            Add("Attack2", new Vector3(260, 220, 0), "attack2");
            Add("AttackCrit", new Vector3(260, 280, 0), "crit");
            Add("AttackHeavy", new Vector3(260, 340, 0), "attack_tower");

            Add("SpellQ", new Vector3(520, 220, 0), "spell1_idle", "spell1_0", "spell1");
            Add("SpellE", new Vector3(520, 280, 0), "drmundo_spell3", "spell2activate");
            Add("SpellR", new Vector3(520, 340, 0), "spell4_idle", "spell4");
            AnimatorState stROut = Add("SpellROut", new Vector3(520, 400, 0), "spell4_out_idle", "spell4_out");
            AddExitTransition(stROut, stIdle);

            Add("Stun", new Vector3(780, 0, 0), "base_drmundo_stun");
            Add("Knockup", new Vector3(780, 70, 0), "base_drmundo_knockup");
            Add("Death", new Vector3(780, 140, 0), "death");
            AnimatorState stRespawn = Add("Respawn", new Vector3(780, 210, 0), "respawn");
            AddExitTransition(stRespawn, stIdle);

            Add("Recall", new Vector3(780, 280, 0), "recall");
            Add("Dance", new Vector3(780, 340, 0), "dance");
            AnimatorState stJoke = Add("Joke", new Vector3(780, 400, 0), "joke_start");
            AnimatorState stJokeLoop = Add("JokeLoop", new Vector3(1020, 400, 0), "joke_loop");
            AddExitTransition(stJoke, stJokeLoop);
            AnimatorState stTaunt = Add("Taunt", new Vector3(780, 460, 0), "taunt", "drmundo_laugh");
            AnimatorState stTauntLoop = Add("TauntLoop", new Vector3(1020, 460, 0), "taunt_loop");
            AddExitTransition(stTaunt, stTauntLoop);

            EditorUtility.SetDirty(ctrl);
            log.AppendLine($"Built AnimatorController at {AnimatorPath} ({sm.states.Length} states)");
            return ctrl;
        }

        private static void AddExitTransition(AnimatorState from, AnimatorState to)
        {
            if (from == null || to == null) return;
            AnimatorStateTransition t = from.AddTransition(to);
            t.hasExitTime = true;
            t.exitTime = 0.95f;
            t.duration = 0.12f;
        }

        private static GameObject BuildBriefcasePrefab(Material matWeapon, StringBuilder log)
        {
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(BriefcaseFbxPath);
            if (fbx == null)
            {
                log.AppendLine($"WARNING: Briefcase FBX not found at {BriefcaseFbxPath}");
                return null;
            }

            var root = new GameObject("BriefcaseProjectile");
            try
            {
                GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
                visual.name = "Visual";
                visual.transform.SetParent(root.transform, false);
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
                visual.transform.localScale = Vector3.one * 1.15f;

                foreach (Renderer r in visual.GetComponentsInChildren<Renderer>(true))
                {
                    if (matWeapon != null)
                        r.sharedMaterial = matWeapon;
                }

                root.AddComponent<DrMundoBriefcaseProjectile>();
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, BriefcasePrefabPath);
                log.AppendLine($"Saved Briefcase prefab: {BriefcasePrefabPath}");
                return saved;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void BuildHeroPrefab(
            AnimatorController animController,
            GameObject briefcasePrefab,
            Material matBody,
            Material matUlt,
            Material matWeapon,
            Material matCar,
            StringBuilder log)
        {
            GameObject modelFbx = AssetDatabase.LoadAssetAtPath<GameObject>(ModelFbxPath);
            if (modelFbx == null)
                throw new FileNotFoundException("Dr.Mundo.fbx not found at " + ModelFbxPath);

            var root = new GameObject("Dr.Mundo");
            try
            {
                // 1. Core shared player components (matching Hsin & Nakroth prefabs)
                var cc = root.AddComponent<CharacterController>();
                cc.height = 2.0f;
                cc.radius = 0.45f;
                cc.center = new Vector3(0f, 1.0f, 0f);
                cc.stepOffset = 0.25f;
                cc.slopeLimit = 50f;
                cc.skinWidth = 0.08f;
                cc.minMoveDistance = 0f;

                var entity = root.AddComponent<PlayerEntity>();
                TextAsset cfgJson = AssetDatabase.LoadAssetAtPath<TextAsset>(ConfigJsonPath);
                TextAsset dmgJson = AssetDatabase.LoadAssetAtPath<TextAsset>(DamageJsonPath);
                {
                    var entitySo = new SerializedObject(entity);
                    entitySo.FindProperty("heroId").stringValue = "Dr.Mundo";
                    entitySo.FindProperty("playerName").stringValue = "Dr.Mundo";
                    if (cfgJson != null) entitySo.FindProperty("championConfigJson").objectReferenceValue = cfgJson;
                    if (dmgJson != null) entitySo.FindProperty("championDamageJson").objectReferenceValue = dmgJson;
                    entitySo.ApplyModifiedPropertiesWithoutUndo();
                }

                root.AddComponent<PlayerCollisionPush>();
                root.AddComponent<PlayerStamina>();
                root.AddComponent<PlayerSpawnSequence>();

                var skillAim = root.AddComponent<SkillAimController>();
                Shader aimShader = AssetDatabase.LoadAssetAtPath<Shader>(AimShaderPath) ?? Shader.Find("Custom/SkillAimIndicator");
                if (aimShader != null)
                {
                    var aimSo = new SerializedObject(skillAim);
                    SerializedProperty shProp = aimSo.FindProperty("indicatorShader");
                    if (shProp != null)
                    {
                        shProp.objectReferenceValue = aimShader;
                        aimSo.ApplyModifiedPropertiesWithoutUndo();
                    }
                }

                // 2. Instantiate rigged Model child
                GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(modelFbx);
                model.name = "Model";
                model.transform.SetParent(root.transform, false);
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;
                model.transform.localScale = Vector3.one;

                Animator anim = model.GetComponent<Animator>();
                if (anim == null) anim = model.AddComponent<Animator>();
                anim.runtimeAnimatorController = animController;
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                // 3. Assign HDRP/Lit materials & categorize all 16 submeshes
                var normalList = new List<GameObject>();
                var ultList = new List<GameObject>();
                var jokeList = new List<GameObject>();
                var hiddenList = new List<GameObject>();
                GameObject carObj = null;

                Bounds bodyBounds = new Bounds(Vector3.zero, Vector3.zero);
                bool hasBodyBounds = false;

                Renderer[] renderers = model.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer r = renderers[i];
                    if (r == null) continue;
                    string n = r.gameObject.name;

                    Material targetMat;
                    switch (n)
                    {
                        case "Body":
                        case "BodyNormal":
                        case "TieNormal":
                        case "Tongue":
                            targetMat = matBody;
                            break;
                        case "BodyUlt":
                        case "TieUlt":
                            targetMat = matUlt;
                            break;
                        case "Car":
                            targetMat = matCar;
                            break;
                        default:
                            targetMat = matWeapon;
                            break;
                    }
                    if (targetMat != null)
                        r.sharedMaterial = targetMat;

                    switch (n)
                    {
                        case "BodyNormal":
                        case "TieNormal":
                        case "Weapon":
                        case "Phone":
                            normalList.Add(r.gameObject);
                            r.gameObject.SetActive(true);
                            break;
                        case "BodyUlt":
                        case "TieUlt":
                        case "WeaponUlt":
                        case "PhoneUlt":
                            ultList.Add(r.gameObject);
                            r.gameObject.SetActive(false);
                            break;
                        case "Car":
                            carObj = r.gameObject;
                            r.gameObject.SetActive(false);
                            break;
                        case "Money":
                        case "Board":
                            jokeList.Add(r.gameObject);
                            r.gameObject.SetActive(false);
                            break;
                        case "Tongue":
                        case "Tie2":
                        case "Tie3":
                        case "Tie4":
                            hiddenList.Add(r.gameObject);
                            r.gameObject.SetActive(false);
                            break;
                        default:
                            r.gameObject.SetActive(true);
                            break;
                    }

                    if (n == "Body" || n == "BodyNormal")
                    {
                        if (!hasBodyBounds) { bodyBounds = r.bounds; hasBodyBounds = true; }
                        else bodyBounds.Encapsulate(r.bounds);
                    }
                }

                log.AppendLine($"Renderers configured: {renderers.Length} (normal={normalList.Count}, ult={ultList.Count}, car={(carObj != null)}, joke={jokeList.Count}, hidden={hiddenList.Count})");
                if (hasBodyBounds)
                    log.AppendLine($"Body world bounds: min={bodyBounds.min}, max={bodyBounds.max}, size={bodyBounds.size}");

                // 4. Attach & wire DrMundoBattleController (submeshes, projectile, VFX, all SFX & VO)
                var ctrl = root.AddComponent<DrMundoBattleController>();
                ctrl.hitVfxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SharedHitVfxPath);

                WireAudioClips(ctrl, log);

                var so = new SerializedObject(ctrl);
                so.FindProperty("animator").objectReferenceValue = anim;
                so.FindProperty("characterController").objectReferenceValue = cc;
                so.FindProperty("modelRoot").objectReferenceValue = model.transform;
                so.FindProperty("briefcaseProjectilePrefab").objectReferenceValue = briefcasePrefab;
                so.FindProperty("carMesh").objectReferenceValue = carObj;
                SetObjectArray(so.FindProperty("normalFormMeshes"), normalList);
                SetObjectArray(so.FindProperty("ultFormMeshes"), ultList);
                SetObjectArray(so.FindProperty("emoteJokeMeshes"), jokeList);
                SetObjectArray(so.FindProperty("hiddenDefaultMeshes"), hiddenList);
                so.ApplyModifiedPropertiesWithoutUndo();

                PrefabUtility.SaveAsPrefabAsset(root, HeroPrefabPath);
                log.AppendLine($"Saved Hero Prefab: {HeroPrefabPath}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void WireAudioClips(DrMundoBattleController ctrl, StringBuilder log)
        {
            AudioClip[] sfxAll = LoadClipsInFolder(SfxDir);
            AudioClip[] voAll = LoadClipsInFolder(VoDir);

            ctrl.sfxAttack1Cast = FilterClips(sfxAll, "BasicAttack1_Cast_");
            ctrl.sfxAttack2Cast = FilterClips(sfxAll, "BasicAttack2_Cast_");
            ctrl.sfxAttackHeavyCast = FilterClips(sfxAll, "BasicAttackTower_Cast_");
            ctrl.sfxAttackHit = FilterClips(sfxAll, "BasicAttack_Hit_");
            ctrl.sfxAttackHeavyHit = FilterClips(sfxAll, "BasicAttackTower_Hit_");
            ctrl.sfxQCast = FilterClips(sfxAll, "Q_Cast_");
            ctrl.sfxQHit = FilterClips(sfxAll, "Q_Hit_");
            ctrl.sfxQGround = FilterClips(sfxAll, "Q_Ground_");
            ctrl.sfxECast = FilterClips(sfxAll, "E_AttackCast_", "E_Cast_");
            ctrl.sfxEHit = FilterClips(sfxAll, "E_AttackHit_", "E_MissileHit_");
            ctrl.sfxWCast = FilterClips(sfxAll, "W_Cast_");
            ctrl.sfxWHit = FilterClips(sfxAll, "W_Hit_");
            ctrl.sfxWHeal = FirstClip(sfxAll, "W_Heal_");
            ctrl.sfxRCast = FirstClip(sfxAll, "R_Cast_");
            ctrl.sfxRBuffOn = FirstClip(sfxAll, "R_BuffOn_");
            ctrl.sfxRBuffOff = FirstClip(sfxAll, "R_BuffOff_");
            ctrl.sfxCarStart = FirstClip(sfxAll, "Homeguard_Cast_");
            ctrl.sfxCarLoop = FilterClips(sfxAll, "Homeguard_Loop_");
            ctrl.sfxCarStop = FirstClip(sfxAll, "Homeguard_EndIdle_", "Homeguard_EndRun_");
            ctrl.sfxDeath = FirstClip(sfxAll, "Death_");
            ctrl.sfxRecall = FirstClip(sfxAll, "Recall_");
            ctrl.sfxRespawn = FirstClip(sfxAll, "Respawn_");
            ctrl.sfxDanceMusic = FirstClip(sfxAll, "Dance_Music_");
            ctrl.sfxJokeCast = FirstClip(sfxAll, "Joke_Cast_");
            ctrl.sfxTauntCast = FirstClip(sfxAll, "Taunt_Cast_");
            ctrl.sfxLaugh = FirstClip(sfxAll, "Laugh_");

            ctrl.voAttackGrunt = FilterClips(voAll, "VO_AttackGrunt_");
            ctrl.voQCast = FilterClips(voAll, "VO_Q_Cast_");
            ctrl.voQHit = FilterClips(voAll, "VO_Q_Hit_");
            ctrl.voECast = FilterClips(voAll, "VO_E_Cast_");
            ctrl.voWCast = FilterClips(voAll, "VO_W_Cast_");
            ctrl.voRCast = FilterClips(voAll, "VO_R_Cast_");
            ctrl.voMove = FilterClips(voAll, "VO_Move_", "VO_MoveFirst_", "VO_MoveLong_");
            ctrl.voDeath = FilterClips(voAll, "VO_Death_");
            ctrl.voRespawn = FilterClips(voAll, "VO_Respawn_");
            ctrl.voRecall = FilterClips(voAll, "VO_Recall_");
            ctrl.voJoke = FilterClips(voAll, "VO_Joke_");
            ctrl.voTaunt = FilterClips(voAll, "VO_Taunt_");
            ctrl.voLaugh = FilterClips(voAll, "VO_Laugh_");

            log.AppendLine($"Audio wired: SFX={sfxAll.Length} clips (Q={ctrl.sfxQCast.Length}/{ctrl.sfxQHit.Length}, E={ctrl.sfxECast.Length}/{ctrl.sfxEHit.Length}, R={(ctrl.sfxRCast != null)}, Car={(ctrl.sfxCarStart != null)}/{ctrl.sfxCarLoop.Length}), VO={voAll.Length} clips (Move={ctrl.voMove.Length}, R={ctrl.voRCast.Length})");
        }

        private static AudioClip[] LoadClipsInFolder(string folder)
        {
            if (!AssetDatabase.IsValidFolder(folder)) return Array.Empty<AudioClip>();
            string[] guids = AssetDatabase.FindAssets("t:AudioClip", new[] { folder });
            var list = new List<AudioClip>(guids.Length);
            for (int i = 0; i < guids.Length; i++)
            {
                AudioClip c = AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(guids[i]));
                if (c != null) list.Add(c);
            }
            return list.ToArray();
        }

        private static AudioClip[] FilterClips(AudioClip[] all, params string[] prefixes)
        {
            var result = new List<AudioClip>();
            for (int i = 0; i < all.Length; i++)
            {
                AudioClip c = all[i];
                if (c == null) continue;
                for (int p = 0; p < prefixes.Length; p++)
                {
                    if (c.name.StartsWith(prefixes[p], StringComparison.OrdinalIgnoreCase))
                    {
                        result.Add(c);
                        break;
                    }
                }
            }
            return result.ToArray();
        }

        private static AudioClip FirstClip(AudioClip[] all, params string[] prefixes)
        {
            AudioClip[] found = FilterClips(all, prefixes);
            return found.Length > 0 ? found[0] : null;
        }

        private static void SetObjectArray(SerializedProperty prop, List<GameObject> items)
        {
            if (prop == null) return;
            prop.arraySize = items.Count;
            for (int i = 0; i < items.Count; i++)
                prop.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
        }

        private static string StripPipePrefix(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            int idx = name.LastIndexOf('|');
            return idx >= 0 ? name.Substring(idx + 1) : name;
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
            catch { }
        }
    }
}
#endif
