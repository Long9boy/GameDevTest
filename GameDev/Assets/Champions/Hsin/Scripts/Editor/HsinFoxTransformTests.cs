using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Game.Champions.Hsin.EditorTests
{
    /// <summary>
    /// Kiểm tra toàn bộ luồng đổi chiêu E -> Q của Hsin, chờ animation biến hình dạng người kết thúc
    /// rồi mới chuyển model sang prefab Hsin-Fox và phát các animation của Hsin-Fox.
    /// </summary>
    [InitializeOnLoad]
    [TestFixture]
    public static class HsinFoxTransformTests
    {
        private const string HsinPrefabPath      = "Assets/Champions/Hsin/Hsin.prefab";
        private const string FoxPrefabPath       = "Assets/Champions/Hsin/Hsin-Fox.prefab";
        private const string FoxFbxPath          = "Assets/Champions/Hsin/Hsin-Fox.fbx";
        private const string FoxControllerPath   = "Assets/Champions/Hsin/HsinFox_AnimatorController.controller";
        private const string HumanControllerPath = "Assets/Champions/Hsin/Hsin_AnimatorController.controller";
        private const string HsinMovementCsPath  = "Assets/Champions/Hsin/Scripts/HsinMovement.cs";
        private const string MatchManagerCsPath  = "Assets/Scripts/MatchManager.cs";

        private const string FlagPath = "Temp/run_hsin_fox_verify.flag";
        private const string LogPath  = "Logs/HsinFoxTransformVerification.log";

        static HsinFoxTransformTests()
        {
            if (File.Exists(FlagPath))
            {
                EditorApplication.delayCall += RunFlagTriggeredVerification;
            }
        }

        private static void RunFlagTriggeredVerification()
        {
            if (!File.Exists(FlagPath)) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += RunFlagTriggeredVerification;
                return;
            }
            if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                EditorApplication.playModeStateChanged += OnPlayModeChanged;
                return;
            }

            try
            {
                File.Delete(FlagPath);
            }
            catch
            {
                // Ignore transient lock
            }

            RunAllChecksToLog();
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                EditorApplication.delayCall += RunFlagTriggeredVerification;
            }
        }

        [MenuItem("Tools/Hsin/Run Fox Transform Verification")]
        public static void RunAllChecksToLog()
        {
            var sb = new StringBuilder();
            int passed = 0;
            int failed = 0;

            void RunCase(string caseName, Action action)
            {
                try
                {
                    action();
                    passed++;
                    sb.AppendLine($"[PASS] {caseName}");
                }
                catch (Exception ex)
                {
                    failed++;
                    sb.AppendLine($"[FAIL] {caseName}: {ex.Message}");
                }
            }

            sb.AppendLine("=== Hsin Fox Transform Verification ===");
            sb.AppendLine($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

            RunCase(nameof(VerifyFoxAssetsControllerAndPrefabs), VerifyFoxAssetsControllerAndPrefabs);
            RunCase(nameof(VerifySkillKeyChangedFromEToQ), VerifySkillKeyChangedFromEToQ);
            RunCase(nameof(VerifyFoxAnimatorStatesPlayCorrectly), VerifyFoxAnimatorStatesPlayCorrectly);
            RunCase(nameof(VerifyHumanTransformFinishesBeforeSwitchingToHsinFox), VerifyHumanTransformFinishesBeforeSwitchingToHsinFox);

            sb.AppendLine($"Summary: passed={passed}, failed={failed}");

            try
            {
                string dir = Path.GetDirectoryName(LogPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(LogPath, sb.ToString());
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[HsinFoxTransformTests] Không ghi được log {LogPath}: {ex.Message}");
            }

            Debug.Log(sb.ToString());
        }

        [Test]
        public static void VerifyFoxAssetsControllerAndPrefabs()
        {
            HsinFoxAnimatorBuilder.BuildIfNeeded(forceRebuild: false);

            var foxImporter = AssetImporter.GetAtPath(FoxFbxPath) as ModelImporter;
            Assert.NotNull(foxImporter, $"Missing ModelImporter at {FoxFbxPath}");
            Assert.AreEqual(ModelImporterAnimationType.Generic, foxImporter.animationType, "Hsin-Fox.fbx must use Generic rig.");
            Assert.AreEqual(ModelImporterAvatarSetup.CreateFromThisModel, foxImporter.avatarSetup, "Hsin-Fox.fbx must create Avatar from this model.");

            Avatar foxFbxAvatar = null;
            foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(FoxFbxPath))
            {
                if (obj is Avatar a)
                {
                    foxFbxAvatar = a;
                    break;
                }
            }
            Assert.NotNull(foxFbxAvatar, "Hsin-Fox.fbx did not generate an Avatar.");

            foreach (var spec in HsinFoxAnimatorBuilder.ClipSpecs)
            {
                string fbxPath = $"{HsinFoxAnimatorBuilder.FoxAnimationsFolder}/{spec.FbxFile}";
                var clipImporter = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
                Assert.NotNull(clipImporter, $"Missing Fox animation FBX: {fbxPath}");
                Assert.IsTrue(clipImporter.clipAnimations != null && clipImporter.clipAnimations.Length > 0,
                    $"clipAnimations is empty on {fbxPath}");
                foreach (var c in clipImporter.clipAnimations)
                {
                    Assert.AreEqual(spec.Loop, c.loopTime, $"Unexpected loopTime on {fbxPath}");
                }
            }

            var foxCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(FoxControllerPath);
            Assert.NotNull(foxCtrl, $"Missing {FoxControllerPath}");
            Assert.IsTrue(foxCtrl.layers.Length > 0, "HsinFox_AnimatorController has no layers.");

            var stateMap = new Dictionary<string, AnimatorState>(StringComparer.Ordinal);
            foreach (var cs in foxCtrl.layers[0].stateMachine.states)
            {
                stateMap[cs.state.name] = cs.state;
            }

            foreach (var spec in HsinFoxAnimatorBuilder.ClipSpecs)
            {
                Assert.IsTrue(stateMap.TryGetValue(spec.StateName, out var st), $"Missing state '{spec.StateName}' in HsinFox_AnimatorController.");
                Assert.NotNull(st.motion, $"State '{spec.StateName}' has null motion in HsinFox_AnimatorController.");
            }

            Assert.IsTrue(stateMap.TryGetValue("Spell1-Human-Transform", out var foxMorphOutState));
            foreach (var t in foxMorphOutState.transitions)
            {
                if (t.destinationState != null && t.destinationState.name == "Idle")
                    Assert.GreaterOrEqual(t.exitTime, 0.99f, "Fox Spell1-Human-Transform -> Idle should run to final frame.");
            }

            var humanCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(HumanControllerPath);
            Assert.NotNull(humanCtrl, $"Missing {HumanControllerPath}");
            AnimatorState humanMorphState = null;
            AnimatorState humanIdleState = null;
            foreach (var cs in humanCtrl.layers[0].stateMachine.states)
            {
                if (cs.state.name == "Spell1-Fox-Transform") humanMorphState = cs.state;
                else if (cs.state.name == "Idle") humanIdleState = cs.state;
            }
            Assert.NotNull(humanMorphState, "Missing Spell1-Fox-Transform in Hsin_AnimatorController.");
            foreach (var t in humanCtrl.layers[0].stateMachine.anyStateTransitions)
            {
                if (t.destinationState == humanMorphState)
                    Assert.LessOrEqual(t.duration, 0.06f, "AnyState -> Spell1-Fox-Transform transition duration too slow.");
            }
            foreach (var t in humanMorphState.transitions)
            {
                if (t.destinationState == humanIdleState)
                    Assert.GreaterOrEqual(t.exitTime, 0.99f, "Human Spell1-Fox-Transform -> Idle should run to final frame.");
            }

            var foxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FoxPrefabPath);
            Assert.NotNull(foxPrefab, $"Missing {FoxPrefabPath}");
            var foxAnim = foxPrefab.GetComponent<Animator>();
            Assert.NotNull(foxAnim, "Hsin-Fox.prefab root must have Animator.");
            Assert.AreEqual(foxCtrl, foxAnim.runtimeAnimatorController, "Hsin-Fox.prefab Animator controller mismatch.");
            Assert.NotNull(foxAnim.avatar, "Hsin-Fox.prefab Animator Avatar is null.");
            Assert.IsFalse(foxAnim.applyRootMotion, "Hsin-Fox.prefab applyRootMotion must be false.");

            var spell1VfxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinFoxAnimatorBuilder.Spell1VfxPath);
            Assert.NotNull(spell1VfxPrefab, $"Missing {HsinFoxAnimatorBuilder.Spell1VfxPath}");

            var hsinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
            Assert.NotNull(hsinPrefab, $"Missing {HsinPrefabPath}");
            var hsinMove = hsinPrefab.GetComponent<HsinMovement>();
            Assert.NotNull(hsinMove, "Hsin.prefab missing HsinMovement.");
            Assert.AreEqual(foxPrefab, hsinMove.foxModelPrefab, "Hsin.prefab foxModelPrefab must point to Hsin-Fox.prefab.");
            Assert.AreEqual(spell1VfxPrefab, hsinMove.spell1VFXPrefab, "Hsin.prefab spell1VFXPrefab must point to Spell1.prefab.");
        }

        [Test]
        public static void VerifySkillKeyChangedFromEToQ()
        {
            string movementSrc = File.ReadAllText(HsinMovementCsPath);
            Assert.IsTrue(movementSrc.Contains("kb.qKey.wasPressedThisFrame"), "HsinMovement missing New Input System Q binding.");
            Assert.IsTrue(movementSrc.Contains("Input.GetKeyDown(KeyCode.Q)"), "HsinMovement missing Legacy Input Q binding.");
            Assert.IsFalse(movementSrc.Contains("kb.eKey"), "HsinMovement still references kb.eKey.");
            Assert.IsFalse(movementSrc.Contains("KeyCode.E"), "HsinMovement still references KeyCode.E.");

            string matchSrc = File.ReadAllText(MatchManagerCsPath);
            Assert.IsTrue(matchSrc.Contains("Kỹ năng Q"), "MatchManager missing HUD label Kỹ năng Q.");
            Assert.IsTrue(matchSrc.Contains("Phím Q"), "MatchManager missing HUD prompt Phím Q.");
            Assert.IsFalse(matchSrc.Contains("Kỹ năng E"), "MatchManager still displays Kỹ năng E.");
            Assert.IsFalse(matchSrc.Contains("Phím E"), "MatchManager still displays Phím E.");
        }

        [Test]
        public static void VerifyFoxAnimatorStatesPlayCorrectly()
        {
            HsinFoxAnimatorBuilder.BuildIfNeeded(forceRebuild: false);
            var foxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FoxPrefabPath);
            Assert.NotNull(foxPrefab);

            GameObject foxInstance = UnityEngine.Object.Instantiate(foxPrefab);
            try
            {
                foxInstance.SetActive(true);
                var anim = foxInstance.GetComponent<Animator>();
                Assert.NotNull(anim);
                anim.Rebind();
                anim.Update(0f);

                int sMorphIn  = Animator.StringToHash("Spell1-Fox-Transform");
                int sIdle     = Animator.StringToHash("Idle");
                int sWalk     = Animator.StringToHash("Walk");
                int sRun      = Animator.StringToHash("Run");
                int sJump     = Animator.StringToHash("Jump");
                int sSwimIdle = Animator.StringToHash("Swim-Idle");
                int sSwim     = Animator.StringToHash("Swim");
                int sMorphOut = Animator.StringToHash("Spell1-Human-Transform");

                anim.Play(sMorphIn, 0, 0f);
                anim.Update(0f);
                Assert.AreEqual(sMorphIn, anim.GetCurrentAnimatorStateInfo(0).shortNameHash, "Fox failed to start in Spell1-Fox-Transform.");

                StepAnimator(anim, 0.55f, 0.02f);
                Assert.AreEqual(sIdle, anim.GetCurrentAnimatorStateInfo(0).shortNameHash, "Fox did not exit Spell1-Fox-Transform into Idle.");

                anim.SetInteger("Gait", 1);
                anim.SetBool("IsMoving", true);
                StepAnimator(anim, 0.20f, 0.02f);
                Assert.AreEqual(sWalk, anim.GetCurrentAnimatorStateInfo(0).shortNameHash, "Fox did not enter Walk when Gait=1.");

                anim.SetInteger("Gait", 2);
                StepAnimator(anim, 0.25f, 0.02f);
                Assert.AreEqual(sRun, anim.GetCurrentAnimatorStateInfo(0).shortNameHash, "Fox did not enter Run when Gait=2.");

                anim.SetBool("Grounded", false);
                anim.SetTrigger("Jump");
                StepAnimator(anim, 0.18f, 0.02f);
                Assert.AreEqual(sJump, anim.GetCurrentAnimatorStateInfo(0).shortNameHash, "Fox did not enter Jump when Grounded=false + Jump trigger.");

                anim.SetBool("Grounded", true);
                anim.SetBool("Swimming", true);
                anim.SetBool("IsMoving", true);
                StepAnimator(anim, 0.25f, 0.02f);
                Assert.AreEqual(sSwim, anim.GetCurrentAnimatorStateInfo(0).shortNameHash, "Fox did not enter Swim when Swimming=true, IsMoving=true.");

                anim.SetBool("IsMoving", false);
                StepAnimator(anim, 0.25f, 0.02f);
                Assert.AreEqual(sSwimIdle, anim.GetCurrentAnimatorStateInfo(0).shortNameHash, "Fox did not enter Swim-Idle when Swimming=true, IsMoving=false.");

                anim.SetBool("Swimming", false);
                anim.Play(sMorphOut, 0, 0f);
                anim.Update(0f);
                Assert.AreEqual(sMorphOut, anim.GetCurrentAnimatorStateInfo(0).shortNameHash, "Fox failed to play Spell1-Human-Transform.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(foxInstance);
            }
        }

        [Test]
        public static void VerifyHumanTransformFinishesBeforeSwitchingToHsinFox()
        {
            HsinFoxAnimatorBuilder.BuildIfNeeded(forceRebuild: false);
            var hsinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
            Assert.NotNull(hsinPrefab);

            GameObject instance = UnityEngine.Object.Instantiate(hsinPrefab);
            var spawnedVfx = new List<GameObject>();
            try
            {
                instance.SetActive(true);
                var movement = instance.GetComponent<HsinMovement>();
                Assert.NotNull(movement);

                // Khởi tạo component trong EditMode
                InvokeNonPublic(movement, "Awake");
                InvokeNonPublic(movement, "Start");

                Animator humanAnim = movement.animator;
                Assert.NotNull(humanAnim, "Human Animator not initialized.");
                Assert.NotNull(movement.foxModelInstance, "foxModelInstance was not created from Hsin-Fox.prefab.");
                Assert.NotNull(movement.spell1VFXPrefab, "spell1VFXPrefab was not initialized from Spell1.prefab.");
                Assert.IsFalse(movement.foxModelInstance.activeSelf, "Hsin-Fox must start hidden before Q transform.");

                int initialVfxCount = CountObjectsNamed("Spell1(Clone)");
                int sHumanMorphIn   = Animator.StringToHash("Spell1-Fox-Transform");
                int sFoxHumanMorph  = Animator.StringToHash("Spell1-Human-Transform");
                int sHumanMorphOut  = Animator.StringToHash("Spell1-Human-Transform");

                var routineMethod = typeof(HsinMovement).GetMethod("FoxTransformRoutine", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(routineMethod);
                float testFoxDuration = 1.2f;
                var routine = (IEnumerator)routineMethod.Invoke(movement, new object[] { testFoxDuration });

                // Bước 1: trigger SpellFox trên humanAnim -> CHƯA phát VFX, CHƯA đổi model
                Assert.IsTrue(routine.MoveNext(), "FoxTransformRoutine terminated unexpectedly on step 1.");
                Assert.IsTrue(movement.isFoxForm, "isFoxForm should be true once transformation starts.");
                Assert.IsTrue(movement.isInvulnerable, "Player should be invulnerable during fox transformation.");
                Assert.IsFalse(movement.foxModelInstance.activeSelf, "Hsin-Fox must stay hidden until Human Spell1-Fox-Transform finishes.");
                Assert.AreEqual(initialVfxCount, CountObjectsNamed("Spell1(Clone)"), "Spell1 VFX must not spawn before Spell1-Fox-Transform finishes.");

                // Theo dõi từng frame: trong lúc Spell1-Fox-Transform đang phát (chưa tới frame cuối), KHÔNG được phát VFX hay đổi sang Hsin-Fox
                bool observedMidHumanMorph = false;
                bool vfxSpawnedOnLastHumanFrame = false;
                bool switchedToFox = false;
                float humanSimTime = 0f;
                for (int i = 0; i < 120; i++)
                {
                    float dt = 1f / 120f; // step mịn (~8.3ms) để luôn quan sát được trạng thái giữa clip kể cả clip ngắn 0.10-0.15s
                    humanAnim.Update(dt);
                    humanSimTime += dt;
                    Assert.IsTrue(routine.MoveNext(), $"FoxTransformRoutine stopped unexpectedly during Human->Fox step {i} (t={humanSimTime:F3}s).");

                    var curInfo = humanAnim.GetCurrentAnimatorStateInfo(0);
                    bool inTrans = humanAnim.IsInTransition(0);
                    if (!inTrans && curInfo.shortNameHash == sHumanMorphIn && curInfo.normalizedTime < 0.85f)
                    {
                        observedMidHumanMorph = true;
                        Assert.IsFalse(movement.foxModelInstance.activeSelf, $"Hsin-Fox activated early at t={humanSimTime:F3}s, norm={curInfo.normalizedTime:F3}, len={curInfo.length:F3}.");
                        Assert.AreEqual(initialVfxCount, CountObjectsNamed("Spell1(Clone)"), $"Spell1 VFX spawned early at t={humanSimTime:F3}s, norm={curInfo.normalizedTime:F3}, len={curInfo.length:F3}.");
                    }

                    int vfxCountNow = CountObjectsNamed("Spell1(Clone)");
                    if (!vfxSpawnedOnLastHumanFrame && vfxCountNow == initialVfxCount + 1)
                    {
                        vfxSpawnedOnLastHumanFrame = true;
                        Assert.IsFalse(movement.foxModelInstance.activeSelf, "On final frame when Spell1 VFX spawns, model must swap on the next frame (after VFX fires).");
                        TrackSpawnedSpell1Vfx(spawnedVfx);
                        continue;
                    }

                    if (vfxSpawnedOnLastHumanFrame && movement.foxModelInstance.activeSelf)
                    {
                        switchedToFox = true;
                        break;
                    }
                }

                Assert.IsTrue(observedMidHumanMorph, "Did not observe Human Animator playing Spell1-Fox-Transform before switching.");
                Assert.IsTrue(vfxSpawnedOnLastHumanFrame, "Spell1 VFX was never spawned at the final frame of Human Spell1-Fox-Transform.");
                Assert.IsTrue(switchedToFox, "Model never switched to Hsin-Fox after Spell1 VFX fired.");
                Assert.NotNull(movement.foxAnimator, "foxAnimator missing on active Hsin-Fox.");
                Assert.AreEqual(
                    Animator.StringToHash("Spell1-Fox-Transform"),
                    movement.foxAnimator.GetCurrentAnimatorStateInfo(0).shortNameHash,
                    "Hsin-Fox did not immediately start playing its Spell1-Fox-Transform animation.");

                foreach (var smr in movement.humanMeshes)
                {
                    if (smr != null)
                        Assert.IsFalse(smr.enabled, $"Human SkinnedMeshRenderer '{smr.name}' stayed visible after fox switch.");
                }

                // Kiểm tra các ParticleSystem trong VFX Spell1 đều đã tắt looping để phát một lần
                Assert.Greater(spawnedVfx.Count, 0);
                foreach (var ps in spawnedVfx[0].GetComponentsInChildren<ParticleSystem>(true))
                {
                    Assert.IsFalse(ps.main.loop, $"ParticleSystem '{ps.name}' in Spell1 VFX remained looping.");
                }

                // Chạy hết thời gian dạng cáo + chờ Fox Spell1-Human-Transform tới frame cuối -> phát VFX Spell1 lần 2 -> về dạng Human và phát Spell1-Human-Transform trên Human
                int afterEnterVfxCount = CountObjectsNamed("Spell1(Clone)");
                bool enteredFoxHumanMorph = false;
                bool observedMidFoxHumanMorph = false;
                bool vfxSpawnedOnLastFoxFrame = false;
                bool revertedToHuman = false;

                for (int i = 0; i < 240; i++)
                {
                    float dt = 1f / 60f;
                    if (movement.foxAnimator != null && movement.foxModelInstance.activeInHierarchy)
                        movement.foxAnimator.Update(dt);

                    bool hasMore = routine.MoveNext();

                    if (movement.foxModelInstance.activeSelf && movement.foxAnimator != null)
                    {
                        var foxInfo = movement.foxAnimator.GetCurrentAnimatorStateInfo(0);
                        bool foxInTrans = movement.foxAnimator.IsInTransition(0);
                        if (foxInfo.shortNameHash == sFoxHumanMorph)
                        {
                            enteredFoxHumanMorph = true;
                            if (!foxInTrans && foxInfo.normalizedTime < 0.85f)
                            {
                                observedMidFoxHumanMorph = true;
                                Assert.AreEqual(afterEnterVfxCount, CountObjectsNamed("Spell1(Clone)"), $"2nd Spell1 VFX spawned early while Fox Spell1-Human-Transform at norm={foxInfo.normalizedTime:F3}.");
                            }
                        }
                    }

                    int vfxCountNow = CountObjectsNamed("Spell1(Clone)");
                    if (enteredFoxHumanMorph && !vfxSpawnedOnLastFoxFrame && vfxCountNow == afterEnterVfxCount + 1)
                    {
                        vfxSpawnedOnLastFoxFrame = true;
                        Assert.IsTrue(movement.foxModelInstance.activeSelf, "On final frame of Fox Spell1-Human-Transform, VFX Spell1 must fire while still in Fox frame before reverting to Human.");
                        TrackSpawnedSpell1Vfx(spawnedVfx);
                        continue;
                    }

                    if (vfxSpawnedOnLastFoxFrame && !movement.foxModelInstance.activeSelf && !movement.isFoxForm)
                    {
                        revertedToHuman = true;
                        break;
                    }

                    if (!hasMore) break;
                }

                Assert.IsTrue(enteredFoxHumanMorph, "Fox never played Spell1-Human-Transform before reverting to Human.");
                Assert.IsTrue(observedMidFoxHumanMorph, "Did not observe Fox playing Spell1-Human-Transform mid-clip before spawning 2nd Spell1 VFX.");
                Assert.IsTrue(vfxSpawnedOnLastFoxFrame, "Spell1 VFX was not spawned at the final frame of Fox Spell1-Human-Transform.");
                Assert.IsTrue(revertedToHuman, "Did not revert to Human form after Spell1 VFX fired.");
                Assert.IsFalse(movement.isFoxForm);
                Assert.IsFalse(movement.isInvulnerable);
                Assert.IsFalse(movement.foxModelInstance.activeSelf);
                Assert.AreEqual(
                    sHumanMorphOut,
                    movement.animator.GetCurrentAnimatorStateInfo(0).shortNameHash,
                    "Human model must also play Spell1-Human-Transform when reverting from Fox to Human.");
                foreach (var smr in movement.humanMeshes)
                {
                    if (smr != null)
                        Assert.IsTrue(smr.enabled, $"Human SkinnedMeshRenderer '{smr.name}' was not restored after reverting to Human.");
                }
            }
            finally
            {
                foreach (var vfx in spawnedVfx)
                {
                    if (vfx != null) UnityEngine.Object.DestroyImmediate(vfx);
                }
                CleanupObjectsNamed("Spell1(Clone)");
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        private static int CountObjectsNamed(string objName)
        {
            int count = 0;
            foreach (var tr in Resources.FindObjectsOfTypeAll<Transform>())
            {
                if (tr != null && tr.parent == null && tr.gameObject.scene.IsValid() && tr.name == objName)
                    count++;
            }
            return count;
        }

        private static void TrackSpawnedSpell1Vfx(List<GameObject> tracked)
        {
            foreach (var tr in Resources.FindObjectsOfTypeAll<Transform>())
            {
                if (tr != null && tr.parent == null && tr.gameObject.scene.IsValid() && tr.name == "Spell1(Clone)" && !tracked.Contains(tr.gameObject))
                    tracked.Add(tr.gameObject);
            }
        }

        private static void CleanupObjectsNamed(string objName)
        {
            foreach (var tr in Resources.FindObjectsOfTypeAll<Transform>())
            {
                if (tr != null && tr.parent == null && tr.gameObject.scene.IsValid() && tr.name == objName)
                    UnityEngine.Object.DestroyImmediate(tr.gameObject);
            }
        }

        private static void StepAnimator(Animator anim, float totalSeconds, float step)
        {
            float t = 0f;
            while (t < totalSeconds)
            {
                float dt = Mathf.Min(step, totalSeconds - t);
                anim.Update(dt);
                t += dt;
            }
        }

        private static void InvokeNonPublic(object target, string methodName)
        {
            var mi = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(mi, $"Missing method {target.GetType().Name}.{methodName}");
            mi.Invoke(target, null);
        }
    }
}
