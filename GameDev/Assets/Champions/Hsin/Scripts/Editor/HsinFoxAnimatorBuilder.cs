using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Tự động cấu hình Avatar & clip animation cho Hsin-Fox, dựng AnimatorController riêng
/// (<c>Assets/Champions/Hsin/HsinFox_AnimatorController.controller</c>), và gắn tham chiếu vào
/// <c>Hsin-Fox.prefab</c> &amp; <c>Hsin.prefab</c> để chạy ổn định cả trong Editor lẫn bản build.
/// </summary>
[InitializeOnLoad]
public static class HsinFoxAnimatorBuilder
{
    public const string HsinPrefabPath      = "Assets/Champions/Hsin/Hsin.prefab";
    public const string HsinControllerPath  = "Assets/Champions/Hsin/Hsin_AnimatorController.controller";
    public const string FoxPrefabPath       = "Assets/Champions/Hsin/Hsin-Fox.prefab";
    public const string FoxFbxPath          = "Assets/Champions/Hsin/Hsin-Fox.fbx";
    public const string FoxControllerPath   = "Assets/Champions/Hsin/HsinFox_AnimatorController.controller";
    public const string FoxAnimationsFolder = "Assets/Champions/Hsin/Animations/Fox";
    public const string Spell1VfxPath       = "Assets/Champions/Hsin/VFX/Spell1.prefab";

    private const string SetupFlagPath = "Temp/run_hsin_fox_setup.flag";
    private const string SetupLogPath  = "Logs/HsinFoxSetup.log";

    public struct FoxClipSpec
    {
        public string StateName;
        public string FbxFile;
        public bool Loop;
        public string Tag;
    }

    public static readonly FoxClipSpec[] ClipSpecs =
    {
        new FoxClipSpec { StateName = "Idle",                   FbxFile = "Idle.fbx",                   Loop = true,  Tag = "Idle" },
        new FoxClipSpec { StateName = "Walk",                   FbxFile = "Walk.fbx",                   Loop = true,  Tag = "Move" },
        new FoxClipSpec { StateName = "Run",                    FbxFile = "Run.fbx",                    Loop = true,  Tag = "Move" },
        new FoxClipSpec { StateName = "Jump",                   FbxFile = "jump.fbx",                   Loop = false, Tag = string.Empty },
        new FoxClipSpec { StateName = "Swim-Idle",              FbxFile = "Swim-Idle.fbx",              Loop = true,  Tag = "Idle" },
        new FoxClipSpec { StateName = "Swim",                   FbxFile = "Swim.fbx",                   Loop = true,  Tag = "Move" },
        new FoxClipSpec { StateName = "Spell1-Fox-Transform",   FbxFile = "Spell1-Fox-Transform.fbx",   Loop = false, Tag = "Spell" },
        new FoxClipSpec { StateName = "Spell1-Human-Transform", FbxFile = "Spell1-Human-Transform.fbx", Loop = false, Tag = "Spell" },
    };

    private static bool _isBuilding;
    private static int _autoBuildAttempts;

    static HsinFoxAnimatorBuilder()
    {
        EditorApplication.delayCall += OnEditorDelayCall;
    }

    private static void OnEditorDelayCall()
    {
        if (_isBuilding) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += OnEditorDelayCall;
            return;
        }

        if (File.Exists(SetupFlagPath) || NeedsSetup())
        {
            if (_autoBuildAttempts >= 2) return;
            _autoBuildAttempts++;
            BuildIfNeeded(forceRebuild: File.Exists(SetupFlagPath));
        }
    }

    [MenuItem("Tools/Hsin/Build Fox Animator & Prefab")]
    public static RuntimeAnimatorController BuildMenu()
    {
        return Build(forceRebuild: true);
    }

    /// <summary>Được HsinMovement gọi khi cần tự sửa Controller/Prefab cho Hsin-Fox trong Editor.</summary>
    public static RuntimeAnimatorController Build()
    {
        return Build(forceRebuild: false);
    }

    public static RuntimeAnimatorController BuildIfNeeded(bool forceRebuild = false)
    {
        if (!forceRebuild && !NeedsSetup())
        {
            return AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(FoxControllerPath);
        }

        return Build(forceRebuild);
    }

    public static bool NeedsSetup()
    {
        var foxImporter = AssetImporter.GetAtPath(FoxFbxPath) as ModelImporter;
        if (foxImporter == null) return false;
        if (foxImporter.animationType != ModelImporterAnimationType.Generic ||
            foxImporter.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
        {
            return true;
        }

        if (LoadAvatarAtPath(FoxFbxPath) == null) return true;

        foreach (var spec in ClipSpecs)
        {
            string fbxPath = $"{FoxAnimationsFolder}/{spec.FbxFile}";
            var clipImporter = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (clipImporter == null) continue;
            if (clipImporter.animationType != ModelImporterAnimationType.Generic ||
                clipImporter.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel ||
                !clipImporter.importAnimation)
            {
                return true;
            }

            var importedClips = clipImporter.clipAnimations;
            if (importedClips == null || importedClips.Length == 0) return true;
            for (int i = 0; i < importedClips.Length; i++)
            {
                if (importedClips[i].loopTime != spec.Loop) return true;
            }
        }

        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(FoxControllerPath);
        if (ctrl == null || !ControllerHasExpectedSetup(ctrl)) return true;

        var foxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FoxPrefabPath);
        if (foxPrefab == null) return true;
        var foxAnim = foxPrefab.GetComponent<Animator>();
        if (foxAnim == null || foxAnim.runtimeAnimatorController != ctrl || foxAnim.avatar == null)
        {
            return true;
        }

        var foxFootIK = foxPrefab.GetComponent<HsinFoxFootIK>();
        var foxHeadLookIK = foxPrefab.GetComponent<HsinFoxHeadLookIK>();
        if (foxFootIK == null || foxFootIK.pelvisBone == null || foxFootIK.chestBone == null
            || foxHeadLookIK == null || foxHeadLookIK.headBone == null || foxHeadLookIK.neckUpperBone == null)
        {
            return true;
        }

        var spell1Vfx = AssetDatabase.LoadAssetAtPath<GameObject>(Spell1VfxPath);
        var hsinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
        if (hsinPrefab != null)
        {
            var movement = hsinPrefab.GetComponent<HsinMovement>();
            if (movement != null && (movement.foxModelPrefab != foxPrefab || (spell1Vfx != null && movement.spell1VFXPrefab != spell1Vfx)))
            {
                return true;
            }
        }

        var humanCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(HsinControllerPath);
        if (humanCtrl != null && humanCtrl.layers.Length > 0)
        {
            foreach (var cs in humanCtrl.layers[0].stateMachine.states)
            {
                if (cs.state.name != "Spell1-Fox-Transform") continue;
                foreach (var t in cs.state.transitions)
                {
                    if (t.destinationState != null && t.destinationState.name == "Idle" && t.exitTime < 0.99f)
                        return true;
                }
            }
        }

        return false;
    }

    public static RuntimeAnimatorController Build(bool forceRebuild)
    {
        if (_isBuilding) return AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(FoxControllerPath);
        _isBuilding = true;

        var log = new StringBuilder();
        log.AppendLine($"[HsinFoxAnimatorBuilder] Started at {DateTime.Now:yyyy-MM-dd HH:mm:ss} (forceRebuild={forceRebuild})");

        try
        {
            Avatar foxAvatar = EnsureFoxModelAvatar(log);
            Dictionary<string, AnimationClip> clips = EnsureFoxAnimationClips(log);

            AnimatorController foxCtrl = BuildOrUpdateFoxController(clips, forceRebuild, log);
            EnforceHumanControllerTransformTimings(log);

            if (foxCtrl != null)
            {
                WireFoxPrefab(foxAvatar, foxCtrl, log);
            }

            var foxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FoxPrefabPath);
            if (foxPrefab != null)
            {
                WireHsinPrefab(foxPrefab, log);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            log.AppendLine($"[HsinFoxAnimatorBuilder] Completed successfully. Controller={(foxCtrl != null ? foxCtrl.name : "NULL")}");
            WriteSetupLogIfRequested(log.ToString(), deleteFlag: true);
            return foxCtrl;
        }
        catch (Exception ex)
        {
            log.AppendLine($"[HsinFoxAnimatorBuilder] Exception: {ex}");
            Debug.LogError($"[HsinFoxAnimatorBuilder] Lỗi khi dựng Animator/Prefab Hsin-Fox: {ex}");
            WriteSetupLogIfRequested(log.ToString(), deleteFlag: false);
            return AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(FoxControllerPath);
        }
        finally
        {
            _isBuilding = false;
        }
    }

    private static Avatar EnsureFoxModelAvatar(StringBuilder log)
    {
        var importer = AssetImporter.GetAtPath(FoxFbxPath) as ModelImporter;
        if (importer == null)
        {
            log.AppendLine($"WARNING: Missing ModelImporter at {FoxFbxPath}");
            return null;
        }

        bool dirty = false;
        if (importer.animationType != ModelImporterAnimationType.Generic)
        {
            importer.animationType = ModelImporterAnimationType.Generic;
            dirty = true;
        }

        if (importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
        {
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            dirty = true;
        }

        if (dirty)
        {
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
            log.AppendLine($"Reimported {FoxFbxPath} with Generic Avatar (CreateFromThisModel).");
        }

        Avatar avatar = LoadAvatarAtPath(FoxFbxPath);
        log.AppendLine($"Fox Avatar = {(avatar != null ? avatar.name : "NULL")}");
        return avatar;
    }

    private static Dictionary<string, AnimationClip> EnsureFoxAnimationClips(StringBuilder log)
    {
        var result = new Dictionary<string, AnimationClip>(StringComparer.Ordinal);

        foreach (var spec in ClipSpecs)
        {
            string fbxPath = $"{FoxAnimationsFolder}/{spec.FbxFile}";
            var importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (importer == null)
            {
                log.AppendLine($"WARNING: Missing animation FBX at {fbxPath}");
                continue;
            }

            bool dirty = false;
            if (importer.animationType != ModelImporterAnimationType.Generic)
            {
                importer.animationType = ModelImporterAnimationType.Generic;
                dirty = true;
            }

            if (importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
            {
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                dirty = true;
            }

            if (!importer.importAnimation)
            {
                importer.importAnimation = true;
                dirty = true;
            }

            ModelImporterClipAnimation[] clips = importer.clipAnimations;
            if (clips == null || clips.Length == 0)
            {
                clips = importer.defaultClipAnimations;
                if (clips != null && clips.Length > 0)
                {
                    dirty = true;
                }
            }

            if (clips != null && clips.Length > 0)
            {
                for (int i = 0; i < clips.Length; i++)
                {
                    if (clips[i].loopTime != spec.Loop)
                    {
                        clips[i].loopTime = spec.Loop;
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
                log.AppendLine($"Configured {fbxPath} (loopTime={spec.Loop}).");
            }

            AnimationClip animClip = LoadAnimationClipAtPath(fbxPath);
            if (animClip != null)
            {
                result[spec.StateName] = animClip;
            }
            else
            {
                log.AppendLine($"WARNING: No AnimationClip found inside {fbxPath}");
            }
        }

        return result;
    }

    private static AnimatorController BuildOrUpdateFoxController(
        Dictionary<string, AnimationClip> clips,
        bool forceRebuild,
        StringBuilder log)
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(FoxControllerPath);
        if (controller == null)
        {
            controller = AnimatorController.CreateAnimatorControllerAtPath(FoxControllerPath);
            log.AppendLine($"Created {FoxControllerPath}.");
        }
        else if (!forceRebuild && ControllerHasExpectedSetup(controller))
        {
            return controller;
        }

        // Preserve existing asset GUID: wipe parameters & Base Layer states cleanly before rebuilding.
        while (controller.parameters.Length > 0)
        {
            controller.RemoveParameter(controller.parameters[0]);
        }

        while (controller.layers.Length > 1)
        {
            controller.RemoveLayer(controller.layers.Length - 1);
        }

        if (controller.layers.Length == 0)
        {
            controller.AddLayer("Base Layer");
        }

        AnimatorControllerLayer baseLayer = controller.layers[0];
        AnimatorStateMachine sm = baseLayer.stateMachine;

        foreach (var t in sm.anyStateTransitions) sm.RemoveAnyStateTransition(t);
        foreach (var t in sm.entryTransitions) sm.RemoveEntryTransition(t);
        foreach (var cs in sm.states) sm.RemoveState(cs.state);
        foreach (var sub in sm.stateMachines) sm.RemoveStateMachine(sub.stateMachine);

        AddParam(controller, "Gait", AnimatorControllerParameterType.Int, 0, false);
        AddParam(controller, "IsMoving", AnimatorControllerParameterType.Bool, 0, false);
        AddParam(controller, "Grounded", AnimatorControllerParameterType.Bool, 0, true);
        AddParam(controller, "Swimming", AnimatorControllerParameterType.Bool, 0, false);
        AddParam(controller, "AnimSpeed", AnimatorControllerParameterType.Float, 1f, false);
        AddParam(controller, "Jump", AnimatorControllerParameterType.Trigger, 0, false);
        AddParam(controller, "SpellFox", AnimatorControllerParameterType.Trigger, 0, false);
        AddParam(controller, "SpellHuman", AnimatorControllerParameterType.Trigger, 0, false);

        sm.anyStatePosition = new Vector3(50f, -20f, 0f);
        sm.entryPosition    = new Vector3(50f, 90f, 0f);
        sm.exitPosition     = new Vector3(50f, 180f, 0f);

        var states = new Dictionary<string, AnimatorState>(StringComparer.Ordinal);
        var positions = new Dictionary<string, Vector3>(StringComparer.Ordinal)
        {
            ["Idle"]                   = new Vector3(320f,  90f, 0f),
            ["Walk"]                   = new Vector3(600f,  20f, 0f),
            ["Run"]                    = new Vector3(600f, 160f, 0f),
            ["Jump"]                   = new Vector3(320f, 260f, 0f),
            ["Swim-Idle"]              = new Vector3(320f, 410f, 0f),
            ["Swim"]                   = new Vector3(600f, 410f, 0f),
            ["Spell1-Fox-Transform"]   = new Vector3(320f, -90f, 0f),
            ["Spell1-Human-Transform"] = new Vector3(600f, -90f, 0f),
        };

        foreach (var spec in ClipSpecs)
        {
            AnimatorState s = sm.AddState(spec.StateName, positions[spec.StateName]);
            s.tag = spec.Tag;
            s.writeDefaultValues = true;
            if (clips.TryGetValue(spec.StateName, out var motion) && motion != null)
            {
                s.motion = motion;
            }

            if (spec.StateName == "Run")
            {
                s.speedParameterActive = true;
                s.speedParameter = "AnimSpeed";
            }

            states[spec.StateName] = s;
        }

        sm.defaultState = states["Idle"];

        // AnyState -> Morph states
        var anyToFox = sm.AddAnyStateTransition(states["Spell1-Fox-Transform"]);
        anyToFox.hasExitTime = false;
        anyToFox.hasFixedDuration = true;
        anyToFox.duration = 0.05f;
        anyToFox.canTransitionToSelf = true;
        anyToFox.AddCondition(AnimatorConditionMode.If, 0f, "SpellFox");

        var anyToHuman = sm.AddAnyStateTransition(states["Spell1-Human-Transform"]);
        anyToHuman.hasExitTime = false;
        anyToHuman.hasFixedDuration = true;
        anyToHuman.duration = 0.05f;
        anyToHuman.canTransitionToSelf = true;
        anyToHuman.AddCondition(AnimatorConditionMode.If, 0f, "SpellHuman");

        // AnyState -> Jump (never triggers while swimming or grounded)
        var anyToJump = sm.AddAnyStateTransition(states["Jump"]);
        anyToJump.hasExitTime = false;
        anyToJump.hasFixedDuration = true;
        anyToJump.duration = 0.08f;
        anyToJump.canTransitionToSelf = false;
        anyToJump.AddCondition(AnimatorConditionMode.If, 0f, "Jump");
        anyToJump.AddCondition(AnimatorConditionMode.IfNot, 0f, "Swimming");
        anyToJump.AddCondition(AnimatorConditionMode.IfNot, 0f, "Grounded");

        // Spell1-Fox-Transform exits cleanly with smooth blend once morph-in finishes
        var foxMorph = states["Spell1-Fox-Transform"];
        AddExitTransition(foxMorph, states["Swim"], 0.82f, 0.18f,
            (AnimatorConditionMode.If, 0f, "Swimming"),
            (AnimatorConditionMode.If, 0f, "IsMoving"));
        AddExitTransition(foxMorph, states["Swim-Idle"], 0.82f, 0.18f,
            (AnimatorConditionMode.If, 0f, "Swimming"),
            (AnimatorConditionMode.IfNot, 0f, "IsMoving"));
        AddExitTransition(foxMorph, states["Jump"], 0.82f, 0.18f,
            (AnimatorConditionMode.IfNot, 0f, "Swimming"),
            (AnimatorConditionMode.IfNot, 0f, "Grounded"));
        AddExitTransition(foxMorph, states["Run"], 0.82f, 0.18f,
            (AnimatorConditionMode.IfNot, 0f, "Swimming"),
            (AnimatorConditionMode.Greater, 1f, "Gait"));
        AddExitTransition(foxMorph, states["Walk"], 0.82f, 0.18f,
            (AnimatorConditionMode.IfNot, 0f, "Swimming"),
            (AnimatorConditionMode.Equals, 1f, "Gait"));
        AddExitTransition(foxMorph, states["Idle"], 0.82f, 0.18f);

        // Spell1-Human-Transform phát hết đến frame cuối rồi mới chuyển mượt về Idle
        AddExitTransition(states["Spell1-Human-Transform"], states["Idle"], 1.0f, 0.15f);

        // Ground Locomotion (Idle <-> Walk <-> Run)
        var idle = states["Idle"];
        var walk = states["Walk"];
        var run  = states["Run"];
        var jump = states["Jump"];
        var swimIdle = states["Swim-Idle"];
        var swim     = states["Swim"];

        AddImmediateTransition(idle, walk, 0.12f,
            (AnimatorConditionMode.IfNot, 0f, "Swimming"),
            (AnimatorConditionMode.Equals, 1f, "Gait"));
        AddImmediateTransition(idle, run, 0.12f,
            (AnimatorConditionMode.IfNot, 0f, "Swimming"),
            (AnimatorConditionMode.Greater, 1f, "Gait"));

        AddImmediateTransition(walk, idle, 0.12f,
            (AnimatorConditionMode.IfNot, 0f, "Swimming"),
            (AnimatorConditionMode.Equals, 0f, "Gait"));
        AddImmediateTransition(walk, run, 0.12f,
            (AnimatorConditionMode.IfNot, 0f, "Swimming"),
            (AnimatorConditionMode.Greater, 1f, "Gait"));

        AddImmediateTransition(run, idle, 0.15f,
            (AnimatorConditionMode.IfNot, 0f, "Swimming"),
            (AnimatorConditionMode.Equals, 0f, "Gait"));
        AddImmediateTransition(run, walk, 0.15f,
            (AnimatorConditionMode.IfNot, 0f, "Swimming"),
            (AnimatorConditionMode.Equals, 1f, "Gait"));

        // Ground <-> Jump (backup if Grounded becomes false outside AnyState trigger)
        AddImmediateTransition(idle, jump, 0.08f,
            (AnimatorConditionMode.IfNot, 0f, "Swimming"),
            (AnimatorConditionMode.IfNot, 0f, "Grounded"));
        AddImmediateTransition(walk, jump, 0.08f,
            (AnimatorConditionMode.IfNot, 0f, "Swimming"),
            (AnimatorConditionMode.IfNot, 0f, "Grounded"));
        AddImmediateTransition(run, jump, 0.08f,
            (AnimatorConditionMode.IfNot, 0f, "Swimming"),
            (AnimatorConditionMode.IfNot, 0f, "Grounded"));

        AddImmediateTransition(jump, run, 0.10f,
            (AnimatorConditionMode.IfNot, 0f, "Swimming"),
            (AnimatorConditionMode.If, 0f, "Grounded"),
            (AnimatorConditionMode.Greater, 1f, "Gait"));
        AddImmediateTransition(jump, walk, 0.10f,
            (AnimatorConditionMode.IfNot, 0f, "Swimming"),
            (AnimatorConditionMode.If, 0f, "Grounded"),
            (AnimatorConditionMode.Equals, 1f, "Gait"));
        AddImmediateTransition(jump, idle, 0.10f,
            (AnimatorConditionMode.IfNot, 0f, "Swimming"),
            (AnimatorConditionMode.If, 0f, "Grounded"),
            (AnimatorConditionMode.Equals, 0f, "Gait"));

        // Enter water from non-spell states (avoids AnyState preempting morph transitions)
        AnimatorState[] enterWaterSources = { idle, walk, run, jump };
        foreach (var src in enterWaterSources)
        {
            AddImmediateTransition(src, swim, 0.15f,
                (AnimatorConditionMode.If, 0f, "Swimming"),
                (AnimatorConditionMode.If, 0f, "IsMoving"));
            AddImmediateTransition(src, swimIdle, 0.15f,
                (AnimatorConditionMode.If, 0f, "Swimming"),
                (AnimatorConditionMode.IfNot, 0f, "IsMoving"));
        }

        // Swim-Idle <-> Swim
        AddImmediateTransition(swimIdle, swim, 0.15f,
            (AnimatorConditionMode.If, 0f, "Swimming"),
            (AnimatorConditionMode.If, 0f, "IsMoving"));
        AddImmediateTransition(swim, swimIdle, 0.15f,
            (AnimatorConditionMode.If, 0f, "Swimming"),
            (AnimatorConditionMode.IfNot, 0f, "IsMoving"));

        // Exit water back to land/air
        AnimatorState[] exitWaterSources = { swimIdle, swim };
        foreach (var src in exitWaterSources)
        {
            AddImmediateTransition(src, jump, 0.12f,
                (AnimatorConditionMode.IfNot, 0f, "Swimming"),
                (AnimatorConditionMode.IfNot, 0f, "Grounded"));
            AddImmediateTransition(src, run, 0.15f,
                (AnimatorConditionMode.IfNot, 0f, "Swimming"),
                (AnimatorConditionMode.If, 0f, "Grounded"),
                (AnimatorConditionMode.Greater, 1f, "Gait"));
            AddImmediateTransition(src, walk, 0.15f,
                (AnimatorConditionMode.IfNot, 0f, "Swimming"),
                (AnimatorConditionMode.If, 0f, "Grounded"),
                (AnimatorConditionMode.Equals, 1f, "Gait"));
            AddImmediateTransition(src, idle, 0.15f,
                (AnimatorConditionMode.IfNot, 0f, "Swimming"),
                (AnimatorConditionMode.If, 0f, "Grounded"));
        }

        EditorUtility.SetDirty(controller);
        log.AppendLine($"Built HsinFox_AnimatorController with {sm.states.Length} states.");
        return controller;
    }

    private static void EnforceHumanControllerTransformTimings(StringBuilder log)
    {
        var humanCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(HsinControllerPath);
        if (humanCtrl == null || humanCtrl.layers.Length == 0) return;

        AnimatorStateMachine sm = humanCtrl.layers[0].stateMachine;
        AnimatorState foxTransformState = null;
        AnimatorState idleState = null;
        foreach (var cs in sm.states)
        {
            if (cs.state.name == "Spell1-Fox-Transform") foxTransformState = cs.state;
            else if (cs.state.name == "Idle") idleState = cs.state;
        }

        if (foxTransformState == null) return;

        bool changed = false;
        foreach (var t in sm.anyStateTransitions)
        {
            if (t.destinationState == foxTransformState)
            {
                if (!t.hasFixedDuration || Mathf.Abs(t.duration - 0.05f) > 0.001f)
                {
                    t.hasFixedDuration = true;
                    t.duration = 0.05f;
                    changed = true;
                }
            }
        }

        foreach (var t in foxTransformState.transitions)
        {
            if (t.destinationState == idleState)
            {
                if (!t.hasExitTime || Mathf.Abs(t.exitTime - 1.0f) > 0.001f ||
                    !t.hasFixedDuration || Mathf.Abs(t.duration - 0.15f) > 0.001f)
                {
                    t.hasExitTime = true;
                    t.exitTime = 1.0f;
                    t.hasFixedDuration = true;
                    t.duration = 0.15f;
                    changed = true;
                }
            }
        }

        if (changed)
        {
            EditorUtility.SetDirty(humanCtrl);
            log.AppendLine("Updated Hsin_AnimatorController Spell1-Fox-Transform transition timings.");
        }
    }

    private static void WireFoxPrefab(Avatar foxAvatar, RuntimeAnimatorController foxCtrl, StringBuilder log)
    {
        GameObject root = null;
        try
        {
            root = PrefabUtility.LoadPrefabContents(FoxPrefabPath);
            if (root == null)
            {
                log.AppendLine($"WARNING: Failed to open {FoxPrefabPath}");
                return;
            }

            bool changed = false;
            var anim = root.GetComponent<Animator>();
            if (anim == null)
            {
                anim = root.AddComponent<Animator>();
                changed = true;
            }

            if (anim.runtimeAnimatorController != foxCtrl)
            {
                anim.runtimeAnimatorController = foxCtrl;
                changed = true;
            }

            if (foxAvatar != null && anim.avatar != foxAvatar)
            {
                anim.avatar = foxAvatar;
                changed = true;
            }

            if (anim.applyRootMotion)
            {
                anim.applyRootMotion = false;
                changed = true;
            }

            if (anim.cullingMode != AnimatorCullingMode.AlwaysAnimate)
            {
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                changed = true;
            }

            var foxFootIK = root.GetComponent<HsinFoxFootIK>();
            if (foxFootIK == null)
            {
                foxFootIK = root.AddComponent<HsinFoxFootIK>();
                changed = true;
            }
            Transform prevPelvis = foxFootIK.pelvisBone;
            Transform prevChest = foxFootIK.chestBone;
            foxFootIK.Initialize();
            if (foxFootIK.pelvisBone != prevPelvis || foxFootIK.chestBone != prevChest)
                changed = true;

            var foxHeadLookIK = root.GetComponent<HsinFoxHeadLookIK>();
            if (foxHeadLookIK == null)
            {
                foxHeadLookIK = root.AddComponent<HsinFoxHeadLookIK>();
                changed = true;
            }
            Transform prevLowerNeck = foxHeadLookIK.neckLowerBone;
            Transform prevUpperNeck = foxHeadLookIK.neckUpperBone;
            Transform prevHead = foxHeadLookIK.headBone;
            Transform prevHeadChest = foxHeadLookIK.chestBone;
            foxHeadLookIK.Initialize();
            if (foxHeadLookIK.neckLowerBone != prevLowerNeck
                || foxHeadLookIK.neckUpperBone != prevUpperNeck
                || foxHeadLookIK.headBone != prevHead
                || foxHeadLookIK.chestBone != prevHeadChest)
            {
                changed = true;
            }

            if (changed)
            {
                PrefabUtility.SaveAsPrefabAsset(root, FoxPrefabPath);
                log.AppendLine($"Wired {FoxPrefabPath} Animator -> {foxCtrl.name}, Avatar={(foxAvatar != null ? foxAvatar.name : "NULL")}, HsinFoxFootIK & HsinFoxHeadLookIK.");
            }
        }
        finally
        {
            if (root != null) PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static void WireHsinPrefab(GameObject foxPrefab, StringBuilder log)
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

            var movement = root.GetComponent<HsinMovement>();
            if (movement != null)
            {
                bool changed = false;
                if (movement.foxModelPrefab != foxPrefab)
                {
                    movement.foxModelPrefab = foxPrefab;
                    changed = true;
                }

                var spell1Vfx = AssetDatabase.LoadAssetAtPath<GameObject>(Spell1VfxPath);
                if (spell1Vfx != null && movement.spell1VFXPrefab != spell1Vfx)
                {
                    movement.spell1VFXPrefab = spell1Vfx;
                    changed = true;
                }

                if (changed)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, HsinPrefabPath);
                    log.AppendLine($"Wired {HsinPrefabPath} foxModelPrefab={foxPrefab.name}, spell1VFX={(spell1Vfx != null ? spell1Vfx.name : "NULL")}.");
                }
            }
        }
        finally
        {
            if (root != null) PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static bool ControllerHasExpectedSetup(AnimatorController ctrl)
    {
        if (ctrl == null || ctrl.layers.Length == 0) return false;

        string[] requiredParams = { "Gait", "IsMoving", "Grounded", "Swimming", "AnimSpeed", "Jump", "SpellFox", "SpellHuman" };
        var paramNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in ctrl.parameters) paramNames.Add(p.name);
        foreach (var req in requiredParams)
        {
            if (!paramNames.Contains(req)) return false;
        }

        var stateMap = new Dictionary<string, AnimatorState>(StringComparer.Ordinal);
        foreach (var cs in ctrl.layers[0].stateMachine.states)
        {
            stateMap[cs.state.name] = cs.state;
        }

        foreach (var spec in ClipSpecs)
        {
            if (!stateMap.TryGetValue(spec.StateName, out var st) || st.motion == null)
            {
                return false;
            }
        }

        if (stateMap.TryGetValue("Spell1-Human-Transform", out var exitState))
        {
            bool hasFullLengthExit = false;
            foreach (var t in exitState.transitions)
            {
                if (t.destinationState != null && t.destinationState.name == "Idle" && t.exitTime >= 0.99f)
                {
                    hasFullLengthExit = true;
                    break;
                }
            }
            if (!hasFullLengthExit) return false;
        }

        return true;
    }

    private static void AddParam(
        AnimatorController ctrl,
        string name,
        AnimatorControllerParameterType type,
        float defaultFloat,
        bool defaultBool)
    {
        var p = new AnimatorControllerParameter
        {
            name = name,
            type = type,
            defaultFloat = defaultFloat,
            defaultInt = Mathf.RoundToInt(defaultFloat),
            defaultBool = defaultBool,
        };
        ctrl.AddParameter(p);
    }

    private static void AddImmediateTransition(
        AnimatorState from,
        AnimatorState to,
        float duration,
        params (AnimatorConditionMode mode, float threshold, string param)[] conditions)
    {
        var t = from.AddTransition(to);
        t.hasExitTime = false;
        t.hasFixedDuration = true;
        t.duration = duration;
        foreach (var c in conditions)
        {
            t.AddCondition(c.mode, c.threshold, c.param);
        }
    }

    private static void AddExitTransition(
        AnimatorState from,
        AnimatorState to,
        float exitTime,
        float duration,
        params (AnimatorConditionMode mode, float threshold, string param)[] conditions)
    {
        var t = from.AddTransition(to);
        t.hasExitTime = true;
        t.exitTime = exitTime;
        t.hasFixedDuration = true;
        t.duration = duration;
        foreach (var c in conditions)
        {
            t.AddCondition(c.mode, c.threshold, c.param);
        }
    }

    private static Avatar LoadAvatarAtPath(string assetPath)
    {
        foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(assetPath))
        {
            if (asset is Avatar avatar) return avatar;
        }
        return null;
    }

    private static AnimationClip LoadAnimationClipAtPath(string assetPath)
    {
        foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(assetPath))
        {
            if (asset is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
            {
                return clip;
            }
        }
        return null;
    }

    private static void WriteSetupLogIfRequested(string content, bool deleteFlag)
    {
        if (!File.Exists(SetupFlagPath)) return;

        try
        {
            string logDir = Path.GetDirectoryName(SetupLogPath);
            if (!string.IsNullOrEmpty(logDir)) Directory.CreateDirectory(logDir);
            File.WriteAllText(SetupLogPath, content);
            if (deleteFlag) File.Delete(SetupFlagPath);
        }
        catch { }
    }
}
