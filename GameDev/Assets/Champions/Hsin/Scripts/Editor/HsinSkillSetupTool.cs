using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Game.Champions.Hsin.EditorTools
{
    /// <summary>
    /// Công cụ tự động cấu hình prefab spell2 (từ spell2.fbx), đồng bộ VFX Spell3-Hit (phát cùng lúc),
    /// cấu hình độ chuyển mượt khi kết thúc animation skill trên Hsin_AnimatorController,
    /// và gắn tham chiếu + thông số chiêu Q/E/R lên Hsin.prefab.
    /// </summary>
    [InitializeOnLoad]
    public static class HsinSkillSetupTool
    {
        public const string Spell2FbxPath       = "Assets/Champions/Hsin/spell2.fbx";
        public const string Spell2PrefabPath    = "Assets/Champions/Hsin/spell2.prefab";
        public const string Spell2AnimFbxPath   = "Assets/Champions/Hsin/Animations/Hsin/Spell2.fbx";
        public const string Spell3AnimFbxPath   = "Assets/Champions/Hsin/Animations/Hsin/Spell3.fbx";
        public const string StunAnimFbxPath     = "Assets/Champions/Hsin/Animations/Hsin/Stun.fbx";
        public const string DeathAnimFbxPath    = "Assets/Champions/Hsin/Animations/Hsin/Death.fbx";
        public const string HitVfxPath          = "Assets/Champions/Hsin/VFX/Hit.prefab";
        public const string Spell2HitVfxPath    = "Assets/Champions/Hsin/VFX/Spell2-Hit.prefab";
        public const string Spell3HitVfxPath    = "Assets/Champions/Hsin/VFX/Spell3-Hit.prefab";
        public const string Spell3TrailsVfxPath = "Assets/Champions/Hsin/VFX/Spell3-Trails.prefab";
        public const string HsinDamageJsonPath  = "Assets/Champions/Hsin/Data/Hsin-damage.json";
        public const string HsinPrefabPath      = "Assets/Champions/Hsin/Hsin.prefab";
        public const string HsinControllerPath  = "Assets/Champions/Hsin/Hsin_AnimatorController.controller";

        private const string FlagPath = "Temp/run_hsin_skill_setup.flag";
        private const string LogPath  = "Logs/HsinSkillSetup.log";

        static HsinSkillSetupTool()
        {
            EditorApplication.delayCall += OnEditorDelayCall;
        }

        private static void OnEditorDelayCall()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.delayCall += OnEditorDelayCall;
                return;
            }

            bool flagExists = File.Exists(FlagPath);
            if (!flagExists && !NeedsStunSetup() && !NeedsAudioSetup() && !NeedsDamageAndCatalogSetup()) return;

            if (flagExists)
            {
                try { File.Delete(FlagPath); } catch { }
            }
            ApplyAll();
            ChampionCatalog.EnsureCatalogAsset();
        }

        private static bool NeedsDamageAndCatalogSetup()
        {
            var hsinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
            if (hsinPrefab != null)
            {
                var entity = hsinPrefab.GetComponent<Game.Entity.Player.PlayerEntity>();
                if (entity != null && entity.ChampionDamageJson == null)
                    return true;
            }

            var catalog = AssetDatabase.LoadAssetAtPath<ChampionCatalog>(ChampionCatalog.AssetPath);
            if (catalog == null || catalog.spawnDropVfxPrefab == null)
                return true;

            return false;
        }

        private static bool NeedsAudioSetup()
        {
            var hsinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
            if (hsinPrefab == null)
                return false;

            var audio = hsinPrefab.GetComponent<HsinAudio>();
            if (audio == null)
                return true;

            if (audio.Attack4Clip == null
                || audio.JumpAttackClip == null
                || audio.AttackHitClip == null
                || audio.FootstepsClip == null
                || audio.JumpGruntClip == null
                || audio.Spell1Clip == null
                || audio.Spell2Clip == null
                || audio.Spell2ChakramClip == null
                || audio.Spell2HitClip == null
                || audio.Spell3TrailsClip == null
                || audio.Spell3Clip == null
                || audio.Spell3HitClip == null
                || audio.Spell3VoiceClip == null
                || audio.WaterBigSplashClip == null)
            {
                return true;
            }

            if (HasMissingClips(audio.BasicAttackClips, HsinAudio.BasicAttack123ClipFiles.Length)
                || HasMissingClips(audio.AttackGruntClips, HsinAudio.AttackGruntClipFiles.Length)
                || HasMissingClips(audio.DeathClips, HsinAudio.DeathClipFiles.Length)
                || HasMissingClips(audio.Spell2VoiceClips, HsinAudio.Spell2VoiceClipFiles.Length)
                || HasMissingClips(audio.WaterSplashClips, HsinAudio.WaterSplashClipPaths.Length))
            {
                return true;
            }

            var waterInteraction = hsinPrefab.GetComponent<HsinWaterInteraction>();
            if (waterInteraction == null
                || waterInteraction.hsinAudio != audio
                || waterInteraction.bigSplashSound == null
                || HasMissingClips(waterInteraction.normalSplashSounds, HsinAudio.WaterSplashClipPaths.Length)
                || HasMissingClips(waterInteraction.swimStrokeSounds, HsinAudio.WaterSplashClipPaths.Length))
            {
                return true;
            }

            if (Mathf.Abs(audio.AttackGruntVolume - HsinAudio.DefaultAttackGruntVolume) > 0.001f
                || Mathf.Abs(audio.Spell2Volume - HsinAudio.DefaultSpell2Volume) > 0.001f)
            {
                return true;
            }

            var movement = hsinPrefab.GetComponent<HsinMovement>();
            if (movement != null && (movement.hsinAudio != audio
                || movement.hitVFXPrefab == null
                || Mathf.Abs(movement.jumpAttackLandingShakeAmplitude - 0.24f) > 0.001f
                || Mathf.Abs(movement.jumpAttackLandingShakeRotation - 2.2f) > 0.001f))
                return true;

            var combat = hsinPrefab.GetComponent<HsinCombat>();
            if (combat != null)
            {
                var soCombat = new SerializedObject(combat);
                var prop = soCombat.FindProperty("hsinAudio");
                if (prop != null && prop.objectReferenceValue != audio)
                    return true;
                if (Mathf.Abs(combat.Spell3ShakeAmplitude - 0.85f) > 0.001f
                    || Mathf.Abs(combat.Spell3ShakeRotationAmplitude - 6.5f) > 0.001f)
                    return true;
            }

            return false;
        }

        private static bool HasMissingClips(AudioClip[] clips, int expectedLength)
        {
            if (clips == null || clips.Length != expectedLength)
                return true;
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i] == null)
                    return true;
            }
            return false;
        }

        private static bool NeedsStunSetup()
        {
            var stunImporter = AssetImporter.GetAtPath(StunAnimFbxPath) as ModelImporter;
            if (stunImporter != null)
            {
                var clips = stunImporter.clipAnimations;
                if (clips == null || clips.Length == 0)
                    return true;
                for (int i = 0; i < clips.Length; i++)
                {
                    if (!clips[i].loopTime)
                        return true;
                }
            }

            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(HsinControllerPath);
            if (ctrl != null && ctrl.layers.Length > 0)
            {
                var any = ctrl.layers[0].stateMachine.anyStateTransitions;
                bool stunNearTop = false;
                for (int i = 0; i < any.Length && i <= 1; i++)
                {
                    if (any[i] != null && any[i].destinationState != null && any[i].destinationState.name == "Stun")
                    {
                        stunNearTop = true;
                        break;
                    }
                }
                if (!stunNearTop)
                    return true;
            }

            return false;
        }

        [MenuItem("Tools/Hsin/Apply Skill & Prefab Setup")]
        public static void ApplyAll()
        {
            var log = new StringBuilder();
            log.AppendLine($"[HsinSkillSetupTool] Started at {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            try
            {
                ConfigureAndCreateSpell2Prefab(log);
                ConfigureStunClipLooping(log);
                ConfigureDeathClipNonLooping(log);
                FixSpell3HitSimultaneousParticles(log);
                ConfigureSkillAnimatorExitTransitions(log);
                WireHsinPrefabSkillFields(log);
                LogDiagnostics(log);

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                log.AppendLine("[HsinSkillSetupTool] Completed successfully.");
            }
            catch (Exception ex)
            {
                log.AppendLine($"[HsinSkillSetupTool] EXCEPTION: {ex}");
                Debug.LogError($"[HsinSkillSetupTool] Lỗi: {ex}");
            }

            string dir = Path.GetDirectoryName(LogPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(LogPath, log.ToString());
            Debug.Log(log.ToString());
        }

        private static void ConfigureAndCreateSpell2Prefab(StringBuilder log)
        {
            var importer = AssetImporter.GetAtPath(Spell2FbxPath) as ModelImporter;
            if (importer == null)
            {
                log.AppendLine($"WARNING: Missing ModelImporter at {Spell2FbxPath}");
                return;
            }

            bool reimport = false;
            if (importer.animationType != ModelImporterAnimationType.None)
            {
                importer.animationType = ModelImporterAnimationType.None;
                reimport = true;
            }
            if (importer.importAnimation)
            {
                importer.importAnimation = false;
                reimport = true;
            }
            if (importer.importCameras)
            {
                importer.importCameras = false;
                reimport = true;
            }
            if (importer.importLights)
            {
                importer.importLights = false;
                reimport = true;
            }
            if (importer.materialImportMode != ModelImporterMaterialImportMode.ImportViaMaterialDescription)
            {
                importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
                reimport = true;
            }

            if (reimport)
            {
                EditorUtility.SetDirty(importer);
                importer.SaveAndReimport();
                log.AppendLine($"Reimported {Spell2FbxPath} as static mesh model.");
            }

            var fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(Spell2FbxPath);
            if (fbxAsset == null)
            {
                log.AppendLine($"ERROR: Failed to load {Spell2FbxPath}");
                return;
            }

            // Tạo Prefab Variant từ spell2.fbx (nếu chưa có hoặc cập nhật sạch)
            GameObject existingPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Spell2PrefabPath);
            if (existingPrefab == null)
            {
                GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(fbxAsset);
                try
                {
                    instance.name = "spell2";
                    instance.transform.position = Vector3.zero;
                    instance.transform.rotation = Quaternion.identity;
                    instance.transform.localScale = Vector3.one;
                    PrefabUtility.SaveAsPrefabAsset(instance, Spell2PrefabPath);
                    log.AppendLine($"Created prefab {Spell2PrefabPath} from {Spell2FbxPath}.");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(instance);
                }
            }
            else
            {
                log.AppendLine($"Prefab {Spell2PrefabPath} already exists (preserved).");
            }
        }

        private static void ConfigureStunClipLooping(StringBuilder log)
        {
            var importer = AssetImporter.GetAtPath(StunAnimFbxPath) as ModelImporter;
            if (importer == null)
            {
                log.AppendLine($"WARNING: Missing ModelImporter at {StunAnimFbxPath}");
                return;
            }

            bool dirty = false;
            ModelImporterClipAnimation[] clips = importer.clipAnimations;
            if (clips == null || clips.Length == 0)
            {
                clips = importer.defaultClipAnimations;
                if (clips != null && clips.Length > 0)
                    dirty = true;
            }

            if (clips != null && clips.Length > 0)
            {
                for (int i = 0; i < clips.Length; i++)
                {
                    if (!clips[i].loopTime)
                    {
                        clips[i].loopTime = true;
                        dirty = true;
                    }
                }
                if (dirty)
                {
                    importer.clipAnimations = clips;
                }
            }

            if (dirty)
            {
                EditorUtility.SetDirty(importer);
                importer.SaveAndReimport();
                log.AppendLine($"Configured {StunAnimFbxPath} with loopTime=true for continuous Stun animation.");
            }
            else
            {
                log.AppendLine($"{StunAnimFbxPath} already configured with loopTime=true.");
            }
        }

        private static void ConfigureDeathClipNonLooping(StringBuilder log)
        {
            var importer = AssetImporter.GetAtPath(DeathAnimFbxPath) as ModelImporter;
            if (importer == null)
            {
                log.AppendLine($"WARNING: Missing ModelImporter at {DeathAnimFbxPath}");
                return;
            }

            bool dirty = false;
            ModelImporterClipAnimation[] clips = importer.clipAnimations;
            if (clips == null || clips.Length == 0)
            {
                clips = importer.defaultClipAnimations;
                if (clips != null && clips.Length > 0)
                    dirty = true;
            }

            if (clips != null && clips.Length > 0)
            {
                for (int i = 0; i < clips.Length; i++)
                {
                    if (clips[i].loopTime)
                    {
                        clips[i].loopTime = false;
                        dirty = true;
                    }
                }
                if (dirty)
                    importer.clipAnimations = clips;
            }

            if (dirty)
            {
                EditorUtility.SetDirty(importer);
                importer.SaveAndReimport();
                log.AppendLine($"Configured {DeathAnimFbxPath} with loopTime=false to hold on last frame.");
            }
            else
            {
                log.AppendLine($"{DeathAnimFbxPath} already configured with loopTime=false.");
            }
        }

        private static void FixSpell3HitSimultaneousParticles(StringBuilder log)
        {
            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(Spell3HitVfxPath);
                if (root == null)
                {
                    log.AppendLine($"WARNING: Failed to open {Spell3HitVfxPath}");
                    return;
                }

                bool changed = false;
                int fixedSystems = 0;
                ParticleSystem[] systems = root.GetComponentsInChildren<ParticleSystem>(true);
                for (int i = 0; i < systems.Length; i++)
                {
                    ParticleSystem ps = systems[i];
                    if (ps == null) continue;

                    bool psChanged = false;
                    var main = ps.main;
                    if (main.startDelay.mode != ParticleSystemCurveMode.Constant || Mathf.Abs(main.startDelay.constant) > 0.0001f)
                    {
                        main.startDelay = new ParticleSystem.MinMaxCurve(0f);
                        psChanged = true;
                    }

                    var emission = ps.emission;
                    if (emission.burstCount > 0)
                    {
                        var bursts = new ParticleSystem.Burst[emission.burstCount];
                        emission.GetBursts(bursts);
                        bool burstChanged = false;
                        for (int b = 0; b < bursts.Length; b++)
                        {
                            if (Mathf.Abs(bursts[b].time) > 0.0001f)
                            {
                                bursts[b].time = 0f;
                                burstChanged = true;
                            }
                        }
                        if (burstChanged)
                        {
                            emission.SetBursts(bursts);
                            psChanged = true;
                        }
                    }

                    if (psChanged)
                    {
                        fixedSystems++;
                        changed = true;
                        log.AppendLine($"  Fixed Spell3-Hit PS '{ps.name}' to emit immediately at t=0.");
                    }
                }

                if (changed)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, Spell3HitVfxPath);
                    log.AppendLine($"Saved {Spell3HitVfxPath} ({fixedSystems} ParticleSystems synced to t=0).");
                }
                else
                {
                    log.AppendLine($"{Spell3HitVfxPath} already has all ParticleSystems starting simultaneously at t=0.");
                }
            }
            finally
            {
                if (root != null) PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void ConfigureSkillAnimatorExitTransitions(StringBuilder log)
        {
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(HsinControllerPath);
            if (ctrl == null || ctrl.layers.Length == 0)
            {
                log.AppendLine($"WARNING: Missing AnimatorController at {HsinControllerPath}");
                return;
            }

            AnimatorStateMachine sm = ctrl.layers[0].stateMachine;
            var stateMap = new Dictionary<string, AnimatorState>(StringComparer.Ordinal);
            foreach (var cs in sm.states)
            {
                stateMap[cs.state.name] = cs.state;
            }

            // Đảm bảo Spell2 gắn đúng clip mới xuất từ Animations/Hsin/Spell2.fbx
            AnimationClip spell2Clip = LoadAnimationClipAtPath(Spell2AnimFbxPath);
            if (spell2Clip != null && stateMap.TryGetValue("Spell2", out var spell2State))
            {
                if (spell2State.motion != spell2Clip)
                {
                    spell2State.motion = spell2Clip;
                    log.AppendLine($"Re-bound Spell2 state motion to '{spell2Clip.name}' ({spell2Clip.length:F3}s @ {spell2Clip.frameRate}fps).");
                }
            }

            stateMap.TryGetValue("Idle", out var idle);
            stateMap.TryGetValue("Walk", out var walk);
            stateMap.TryGetValue("Run", out var run);
            stateMap.TryGetValue("Run-Hash", out var runHash);

            if (idle == null)
            {
                log.AppendLine("WARNING: Missing Idle state in Hsin_AnimatorController.");
                return;
            }

            // Cấu hình chuyển mượt cho Spell1-Human-Transform, Spell2, Spell3 sang Walk / Run / Run-Hash / Idle
            ConfigureSmoothSkillExits(stateMap, "Spell1-Human-Transform", exitTimeMove: 0.84f, exitTimeIdle: 0.88f, blendDuration: 0.25f, idle, walk, run, runHash, log);
            ConfigureSmoothSkillExits(stateMap, "Spell2",                 exitTimeMove: 0.82f, exitTimeIdle: 0.88f, blendDuration: 0.25f, idle, walk, run, runHash, log);
            ConfigureSmoothSkillExits(stateMap, "Spell3",                 exitTimeMove: 0.88f, exitTimeIdle: 0.90f, blendDuration: 0.25f, idle, walk, run, runHash, log);

            ConfigureStunAnimatorStateAndTransitions(sm, stateMap, idle, walk, run, runHash, log);

            EditorUtility.SetDirty(ctrl);
        }

        private static void ConfigureStunAnimatorStateAndTransitions(
            AnimatorStateMachine sm,
            Dictionary<string, AnimatorState> stateMap,
            AnimatorState idle,
            AnimatorState walk,
            AnimatorState run,
            AnimatorState runHash,
            StringBuilder log)
        {
            if (!stateMap.TryGetValue("Stun", out var stunState) || stunState == null)
            {
                log.AppendLine("WARNING: Missing 'Stun' state in Hsin_AnimatorController.");
                return;
            }

            AnimationClip stunClip = LoadAnimationClipAtPath(StunAnimFbxPath);
            if (stunClip != null && stunState.motion != stunClip)
            {
                stunState.motion = stunClip;
                log.AppendLine($"Re-bound Stun state motion to '{stunClip.name}' ({stunClip.length:F3}s @ {stunClip.frameRate}fps, loop={stunClip.isLooping}).");
            }
            stunState.tag = "Stun";

            // Đảm bảo AnyState -> Swim / Swim-Idle không đè lên Stun khi đang bị choáng
            stateMap.TryGetValue("Swim", out var swim);
            stateMap.TryGetValue("Swim-Idle", out var swimIdle);
            AnimatorStateTransition stunAnyTrans = null;
            AnimatorStateTransition deathAnyTrans = null;
            var otherAnyTrans = new List<AnimatorStateTransition>();

            foreach (var t in sm.anyStateTransitions)
            {
                if (t == null) continue;
                if (t.destinationState == stunState)
                {
                    stunAnyTrans = t;
                    t.hasExitTime = false;
                    t.hasFixedDuration = true;
                    t.duration = 0.12f;
                    t.canTransitionToSelf = false;
                }
                else if (t.destinationState != null && t.destinationState.name == "Death")
                {
                    deathAnyTrans = t;
                }
                else
                {
                    if (t.destinationState == swim || t.destinationState == swimIdle)
                    {
                        bool hasNotStunned = false;
                        foreach (var c in t.conditions)
                        {
                            if (c.parameter == "Stunned" && c.mode == AnimatorConditionMode.IfNot)
                            {
                                hasNotStunned = true;
                                break;
                            }
                        }
                        if (!hasNotStunned)
                            t.AddCondition(AnimatorConditionMode.IfNot, 0f, "Stunned");
                    }
                    otherAnyTrans.Add(t);
                }
            }

            if (stunAnyTrans == null)
            {
                stunAnyTrans = sm.AddAnyStateTransition(stunState);
                stunAnyTrans.hasExitTime = false;
                stunAnyTrans.hasFixedDuration = true;
                stunAnyTrans.duration = 0.12f;
                stunAnyTrans.canTransitionToSelf = false;
                stunAnyTrans.AddCondition(AnimatorConditionMode.If, 0f, "Stunned");
            }

            // Đặt ưu tiên AnyState: Death -> Stun -> các state khác để Stun luôn ngắt được mọi trạng thái
            var orderedAny = new List<AnimatorStateTransition>(sm.anyStateTransitions.Length);
            if (deathAnyTrans != null) orderedAny.Add(deathAnyTrans);
            orderedAny.Add(stunAnyTrans);
            orderedAny.AddRange(otherAnyTrans);
            sm.anyStateTransitions = orderedAny.ToArray();

            // Dựng các transition thoát mượt từ Stun khi hết choáng (Stunned == false)
            foreach (var existing in stunState.transitions)
                stunState.RemoveTransition(existing);

            void AddStunExit(AnimatorState dst, params (AnimatorConditionMode mode, float threshold, string param)[] extra)
            {
                if (dst == null) return;
                var tr = stunState.AddTransition(dst);
                tr.hasExitTime = false;
                tr.hasFixedDuration = true;
                tr.duration = 0.20f;
                tr.AddCondition(AnimatorConditionMode.IfNot, 0f, "Stunned");
                for (int i = 0; i < extra.Length; i++)
                    tr.AddCondition(extra[i].mode, extra[i].threshold, extra[i].param);
            }

            AddStunExit(swim, (AnimatorConditionMode.If, 0f, "Swimming"), (AnimatorConditionMode.If, 0f, "IsMoving"));
            AddStunExit(swimIdle, (AnimatorConditionMode.If, 0f, "Swimming"), (AnimatorConditionMode.IfNot, 0f, "IsMoving"));
            AddStunExit(walk, (AnimatorConditionMode.IfNot, 0f, "Swimming"), (AnimatorConditionMode.Equals, 1f, "Gait"));
            AddStunExit(run, (AnimatorConditionMode.IfNot, 0f, "Swimming"), (AnimatorConditionMode.Equals, 2f, "Gait"));
            AddStunExit(runHash, (AnimatorConditionMode.IfNot, 0f, "Swimming"), (AnimatorConditionMode.Equals, 3f, "Gait"));
            AddStunExit(idle);

            log.AppendLine($"Configured Stun state priority & smooth exits (clip={(stunClip != null ? stunClip.name : "NULL")}, loop={(stunClip != null && stunClip.isLooping)}).");
        }

        private static void ConfigureSmoothSkillExits(
            Dictionary<string, AnimatorState> stateMap,
            string stateName,
            float exitTimeMove,
            float exitTimeIdle,
            float blendDuration,
            AnimatorState idle,
            AnimatorState walk,
            AnimatorState run,
            AnimatorState runHash,
            StringBuilder log)
        {
            if (!stateMap.TryGetValue(stateName, out var state) || state == null)
            {
                log.AppendLine($"WARNING: Missing state '{stateName}' in Hsin_AnimatorController.");
                return;
            }

            // Xóa transition cũ để dựng lại gọn, tránh condition rỗng hoặc exitTime quá sớm (như 0.59 / 0.69)
            foreach (var existing in state.transitions)
            {
                state.RemoveTransition(existing);
            }

            if (walk != null)
            {
                var t = state.AddTransition(walk);
                t.hasExitTime = true;
                t.exitTime = exitTimeMove;
                t.hasFixedDuration = true;
                t.duration = blendDuration;
                t.offset = 0f;
                t.AddCondition(AnimatorConditionMode.Equals, 1f, "Gait");
            }
            if (run != null)
            {
                var t = state.AddTransition(run);
                t.hasExitTime = true;
                t.exitTime = exitTimeMove;
                t.hasFixedDuration = true;
                t.duration = blendDuration;
                t.offset = 0f;
                t.AddCondition(AnimatorConditionMode.Equals, 2f, "Gait");
            }
            if (runHash != null)
            {
                var t = state.AddTransition(runHash);
                t.hasExitTime = true;
                t.exitTime = exitTimeMove;
                t.hasFixedDuration = true;
                t.duration = blendDuration;
                t.offset = 0f;
                t.AddCondition(AnimatorConditionMode.Equals, 3f, "Gait");
            }

            // Fallback về Idle với độ chuyển mượt
            var toIdle = state.AddTransition(idle);
            toIdle.hasExitTime = true;
            toIdle.exitTime = exitTimeIdle;
            toIdle.hasFixedDuration = true;
            toIdle.duration = blendDuration;
            toIdle.offset = 0f;

            log.AppendLine($"Configured smooth exits on '{stateName}' (blend={blendDuration:F2}s, exitMove={exitTimeMove:F2}, exitIdle={exitTimeIdle:F2}).");
        }

        private static void WireHsinPrefabSkillFields(StringBuilder log)
        {
            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(HsinPrefabPath);
                if (root == null)
                {
                    log.AppendLine($"WARNING: Failed to open {HsinPrefabPath}");
                    return;
                }

                bool changed = false;

                var hsinAudio = root.GetComponent<HsinAudio>();
                if (hsinAudio == null)
                {
                    hsinAudio = root.AddComponent<HsinAudio>();
                    changed = true;
                    log.AppendLine("Added HsinAudio component to Hsin.prefab.");
                }

                if (hsinAudio != null)
                {
                    var soAudio = new SerializedObject(hsinAudio);
                    bool audioChanged = false;
                    audioChanged |= SetAudioClipArray(soAudio, "basicAttackClips", HsinAudio.BasicAttack123ClipFiles);
                    audioChanged |= SetAudioClipRef(soAudio, "attack4Clip", HsinAudio.Attack4ClipFile);
                    audioChanged |= SetAudioClipRef(soAudio, "jumpAttackClip", HsinAudio.JumpAttackClipFile);
                    audioChanged |= SetAudioClipRef(soAudio, "attackHitClip", HsinAudio.AttackHitClipFile);
                    audioChanged |= SetAudioClipArray(soAudio, "attackGruntClips", HsinAudio.AttackGruntClipFiles);
                    audioChanged |= SetAudioClipRef(soAudio, "footstepsClip", HsinAudio.FootstepsClipFile);
                    audioChanged |= SetAudioClipRef(soAudio, "jumpGruntClip", HsinAudio.JumpGruntClipFile);
                    audioChanged |= SetAudioClipArray(soAudio, "deathClips", HsinAudio.DeathClipFiles);
                    audioChanged |= SetAudioClipRef(soAudio, "spell1Clip", HsinAudio.Spell1ClipFile);
                    audioChanged |= SetAudioClipRef(soAudio, "spell2Clip", HsinAudio.Spell2ClipFile);
                    audioChanged |= SetAudioClipRef(soAudio, "spell2ChakramClip", HsinAudio.Spell2ChakramClipFile);
                    audioChanged |= SetAudioClipRef(soAudio, "spell2HitClip", HsinAudio.Spell2HitClipFile);
                    audioChanged |= SetAudioClipArray(soAudio, "spell2VoiceClips", HsinAudio.Spell2VoiceClipFiles);
                    audioChanged |= SetAudioClipRef(soAudio, "spell3TrailsClip", HsinAudio.Spell3TrailsClipFile);
                    audioChanged |= SetAudioClipRef(soAudio, "spell3Clip", HsinAudio.Spell3ClipFile);
                    audioChanged |= SetAudioClipRef(soAudio, "spell3HitClip", HsinAudio.Spell3HitClipFile);
                    audioChanged |= SetAudioClipRef(soAudio, "spell3VoiceClip", HsinAudio.Spell3VoiceClipFile);
                    audioChanged |= SetAudioClipRefByPath(soAudio, "waterBigSplashClip", HsinAudio.WaterBigSplashClipPath);
                    audioChanged |= SetAudioClipArrayByPaths(soAudio, "waterSplashClips", HsinAudio.WaterSplashClipPaths);

                    audioChanged |= SetFloat(soAudio, "attackGruntVolume", HsinAudio.DefaultAttackGruntVolume);
                    audioChanged |= SetFloat(soAudio, "spell2Volume", HsinAudio.DefaultSpell2Volume);
                    audioChanged |= SetFloat(soAudio, "waterBigSplashVolume", 1.0f);
                    audioChanged |= SetFloat(soAudio, "waterEnterSoftVolume", 0.78f);
                    audioChanged |= SetFloat(soAudio, "waterExitVolume", 0.70f);
                    audioChanged |= SetFloat(soAudio, "swimStrokeVolume", 0.75f);
                    audioChanged |= SetFloat(soAudio, "swimTreadVolume", 0.28f);
                    audioChanged |= SetFloat(soAudio, "waterWadeVolume", 0.62f);

                    if (audioChanged)
                    {
                        soAudio.ApplyModifiedPropertiesWithoutUndo();
                        changed = true;
                        log.AppendLine("Wired all HsinAudio AudioClips (including water/swim) & +25% volumes on Hsin.prefab.");
                    }
                }

                var waterInteraction = root.GetComponent<HsinWaterInteraction>();
                if (waterInteraction == null)
                {
                    waterInteraction = root.AddComponent<HsinWaterInteraction>();
                    changed = true;
                    log.AppendLine("Added HsinWaterInteraction component to Hsin.prefab.");
                }

                if (waterInteraction != null)
                {
                    var soWater = new SerializedObject(waterInteraction);
                    bool waterChanged = false;
                    waterChanged |= SetObjectRef(soWater, "hsinAudio", hsinAudio);
                    waterChanged |= SetAudioClipRefByPath(soWater, "bigSplashSound", HsinAudio.WaterBigSplashClipPath);
                    waterChanged |= SetAudioClipArrayByPaths(soWater, "normalSplashSounds", HsinAudio.WaterSplashClipPaths);
                    waterChanged |= SetAudioClipArrayByPaths(soWater, "swimStrokeSounds", HsinAudio.WaterSplashClipPaths);
                    var splashVfx = AssetDatabase.LoadAssetAtPath<GameObject>(
                        "Assets/NatureManufacture Assets/Mountain Environment/Particles/Prefab_particle_waterfall_splash_01.prefab");
                    if (splashVfx != null)
                        waterChanged |= SetObjectRef(soWater, "splashVFXPrefab", splashVfx);

                    if (waterChanged)
                    {
                        soWater.ApplyModifiedPropertiesWithoutUndo();
                        changed = true;
                        log.AppendLine("Wired HsinWaterInteraction audio & splash VFX references on Hsin.prefab.");
                    }
                }

                var combat = root.GetComponent<HsinCombat>();
                if (combat != null)
                {
                    var so = new SerializedObject(combat);
                    bool combatChanged = false;
                    combatChanged |= SetObjectRef(so, "hsinAudio", hsinAudio);
                    combatChanged |= SetFloat(so, "spell2Cooldown", 7.0f);
                    combatChanged |= SetFloat(so, "spell2BackstepDistance", 5.5f);
                    combatChanged |= SetFloat(so, "spell2BackstepDuration", 0.45f);
                    combatChanged |= SetFloat(so, "spell2BackstepJumpHeight", 0.9f);

                    var spell2Prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Spell2PrefabPath);
                    if (spell2Prefab != null)
                        combatChanged |= SetObjectRef(so, "spell2ProjectilePrefab", spell2Prefab);

                    var spell2HitVfx = AssetDatabase.LoadAssetAtPath<GameObject>(Spell2HitVfxPath);
                    if (spell2HitVfx != null)
                        combatChanged |= SetObjectRef(so, "spell2HitVFXPrefab", spell2HitVfx);

                    combatChanged |= SetFloat(so, "spell3Cooldown", 35.0f);
                    combatChanged |= SetInt(so, "spell3LaunchFrame", 15);
                    combatChanged |= SetFloat(so, "spell3FallbackLaunchDelay", 1.0f);
                    combatChanged |= SetFloat(so, "spell3ShakeRadius", 25.0f);
                    combatChanged |= SetFloat(so, "spell3ShakeAmplitude", 0.85f);
                    combatChanged |= SetFloat(so, "spell3ShakeRotationAmplitude", 6.5f);
                    combatChanged |= SetFloat(so, "spell3ShakeDuration", 0.60f);
                    combatChanged |= SetFloat(so, "spell3ShakeFrequency", 22.0f);

                    if (combatChanged)
                    {
                        so.ApplyModifiedPropertiesWithoutUndo();
                        changed = true;
                    }
                }

                var movement = root.GetComponent<HsinMovement>();
                if (movement != null)
                {
                    var soMove = new SerializedObject(movement);
                    bool moveChanged = false;
                    moveChanged |= SetObjectRef(soMove, "hsinAudio", hsinAudio);
                    var hitVfx = AssetDatabase.LoadAssetAtPath<GameObject>(HitVfxPath);
                    if (hitVfx != null)
                        moveChanged |= SetObjectRef(soMove, "hitVFXPrefab", hitVfx);
                    moveChanged |= SetFloat(soMove, "jumpAttackLandingShakeAmplitude", 0.24f);
                    moveChanged |= SetFloat(soMove, "jumpAttackLandingShakeRotation", 2.2f);
                    moveChanged |= SetFloat(soMove, "jumpAttackLandingShakeDuration", 0.28f);
                    moveChanged |= SetFloat(soMove, "jumpAttackLandingShakeFrequency", 26.0f);
                    moveChanged |= SetFloat(soMove, "deathHoldDuration", 3.0f);
                    moveChanged |= SetFloat(soMove, "foxTransformJumpHeight", 1.0f);
                    moveChanged |= SetFloat(soMove, "foxTransformForwardDistance", 1.8f);
                    moveChanged |= SetFloat(soMove, "foxTransformHopDuration", 0.35f);
                    if (moveChanged)
                    {
                        soMove.ApplyModifiedPropertiesWithoutUndo();
                        changed = true;
                    }
                }

                var entity = root.GetComponent<Game.Entity.Player.PlayerEntity>();
                if (entity != null)
                {
                    var damageJson = AssetDatabase.LoadAssetAtPath<TextAsset>(HsinDamageJsonPath);
                    if (damageJson != null)
                    {
                        var soEntity = new SerializedObject(entity);
                        if (SetObjectRef(soEntity, "championDamageJson", damageJson))
                        {
                            soEntity.ApplyModifiedPropertiesWithoutUndo();
                            changed = true;
                        }
                    }
                }

                if (changed)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, HsinPrefabPath);
                    log.AppendLine($"Updated and saved {HsinPrefabPath}.");
                }
                else
                {
                    log.AppendLine($"{HsinPrefabPath} fields already up to date (or awaiting script compile).");
                }
            }
            finally
            {
                if (root != null) PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void LogDiagnostics(StringBuilder log)
        {
            log.AppendLine("--- DIAGNOSTICS ---");
            var spell2Prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Spell2PrefabPath);
            if (spell2Prefab != null)
            {
                GameObject inst = UnityEngine.Object.Instantiate(spell2Prefab);
                try
                {
                    var renderers = inst.GetComponentsInChildren<Renderer>(true);
                    Bounds combined = new Bounds();
                    bool hasBounds = false;
                    foreach (var r in renderers)
                    {
                        if (!hasBounds) { combined = r.bounds; hasBounds = true; }
                        else combined.Encapsulate(r.bounds);
                        string matNames = "";
                        foreach (var m in r.sharedMaterials)
                            matNames += (m != null ? $"{m.name}({m.shader?.name})" : "NULL") + ", ";
                        log.AppendLine($"  spell2.prefab renderer '{r.name}': bounds.center={r.bounds.center}, size={r.bounds.size}, mats=[{matNames}]");
                    }
                    log.AppendLine($"  spell2.prefab combined bounds: center={combined.center}, size={combined.size}");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(inst);
                }
            }

            AnimationClip clip2 = LoadAnimationClipAtPath(Spell2AnimFbxPath);
            if (clip2 != null)
                log.AppendLine($"  Spell2.fbx clip '{clip2.name}': length={clip2.length:F4}s, fps={clip2.frameRate}, frames={clip2.length * clip2.frameRate:F2}");

            AnimationClip clip3 = LoadAnimationClipAtPath(Spell3AnimFbxPath);
            if (clip3 != null)
                log.AppendLine($"  Spell3.fbx clip '{clip3.name}': length={clip3.length:F4}s, fps={clip3.frameRate}, frames={clip3.length * clip3.frameRate:F2}");

            var hsinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
            if (hsinPrefab != null)
            {
                GameObject inst = UnityEngine.Object.Instantiate(hsinPrefab);
                try
                {
                    Transform wp = FindDescendant(inst.transform, "ORG-WeaponProp016");
                    if (wp != null)
                        log.AppendLine($"  Hsin ORG-WeaponProp016: localScale={wp.localScale}, lossyScale={wp.lossyScale}, pos={wp.position}");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(inst);
                }
            }
        }

        private static Transform FindDescendant(Transform root, string targetName)
        {
            if (root == null) return null;
            if (root.name == targetName) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform f = FindDescendant(root.GetChild(i), targetName);
                if (f != null) return f;
            }
            return null;
        }

        private static AnimationClip LoadAnimationClipAtPath(string fbxPath)
        {
            foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                if (obj is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                    return clip;
            }
            return null;
        }

        private static bool SetFloat(SerializedObject so, string propName, float value)
        {
            var prop = so.FindProperty(propName);
            if (prop == null) return false;
            if (Mathf.Abs(prop.floatValue - value) <= 0.0001f) return false;
            prop.floatValue = value;
            return true;
        }

        private static bool SetInt(SerializedObject so, string propName, int value)
        {
            var prop = so.FindProperty(propName);
            if (prop == null) return false;
            if (prop.intValue == value) return false;
            prop.intValue = value;
            return true;
        }

        private static bool SetObjectRef(SerializedObject so, string propName, UnityEngine.Object value)
        {
            var prop = so.FindProperty(propName);
            if (prop == null) return false;
            if (prop.objectReferenceValue == value) return false;
            prop.objectReferenceValue = value;
            return true;
        }

        private static bool SetAudioClipRef(SerializedObject so, string propName, string fileName)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(HsinAudio.SoundsFolder + fileName);
            if (clip == null) return false;
            return SetObjectRef(so, propName, clip);
        }

        private static bool SetAudioClipArray(SerializedObject so, string propName, string[] fileNames)
        {
            var prop = so.FindProperty(propName);
            if (prop == null || !prop.isArray || fileNames == null) return false;

            bool dirty = false;
            if (prop.arraySize != fileNames.Length)
            {
                prop.arraySize = fileNames.Length;
                dirty = true;
            }

            for (int i = 0; i < fileNames.Length; i++)
            {
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(HsinAudio.SoundsFolder + fileNames[i]);
                if (clip == null) continue;
                var elem = prop.GetArrayElementAtIndex(i);
                if (elem.objectReferenceValue != clip)
                {
                    elem.objectReferenceValue = clip;
                    dirty = true;
                }
            }
            return dirty;
        }
        private static bool SetAudioClipRefByPath(SerializedObject so, string propName, string assetPath)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            if (clip == null) return false;
            return SetObjectRef(so, propName, clip);
        }

        private static bool SetAudioClipArrayByPaths(SerializedObject so, string propName, string[] assetPaths)
        {
            var prop = so.FindProperty(propName);
            if (prop == null || !prop.isArray || assetPaths == null) return false;

            bool dirty = false;
            if (prop.arraySize != assetPaths.Length)
            {
                prop.arraySize = assetPaths.Length;
                dirty = true;
            }

            for (int i = 0; i < assetPaths.Length; i++)
            {
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPaths[i]);
                if (clip == null) continue;
                var elem = prop.GetArrayElementAtIndex(i);
                if (elem.objectReferenceValue != clip)
                {
                    elem.objectReferenceValue = clip;
                    dirty = true;
                }
            }
            return dirty;
        }
    }
}
