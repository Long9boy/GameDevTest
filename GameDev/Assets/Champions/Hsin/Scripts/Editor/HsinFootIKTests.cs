using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Champions.Hsin.EditorTests
{
    /// <summary>
    /// Verification harness for HsinFootIK using Hsin.prefab, Hsin.blend bone bindings,
    /// original AnimationClips (Idle/Walk/Run), and Unity Physics terrain geometry.
    /// </summary>
    [InitializeOnLoad]
    [TestFixture]
    public static class HsinFootIKTests
    {
        private const string PrefabPath = "Assets/Champions/Hsin/Hsin.prefab";
        private const string IdleFbxPath = "Assets/Champions/Hsin/Animations/Hsin/Idle.fbx";
        private const string WalkFbxPath = "Assets/Champions/Hsin/Animations/Hsin/Walk.fbx";
        private const string RunFbxPath = "Assets/Champions/Hsin/Animations/Hsin/Run.fbx";
        private const string FlagPath = "Temp/run_hsin_ik_verify.flag";
        private const string LogPath = "Logs/HsinFootIKVerification.log";

        static HsinFootIKTests()
        {
            if (File.Exists(FlagPath))
            {
                EditorApplication.delayCall += RunFlagTriggeredVerification;
            }
        }

        private static void RunFlagTriggeredVerification()
        {
            if (!File.Exists(FlagPath)) return;
            if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChangedForVerify;
                EditorApplication.playModeStateChanged += OnPlayModeChangedForVerify;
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

        private static void OnPlayModeChangedForVerify(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChangedForVerify;
                EditorApplication.delayCall += RunFlagTriggeredVerification;
            }
        }

        [MenuItem("Tools/Hsin/Run Foot IK Verification")]
        public static void RunAllChecksToLog()
        {
            var sb = new StringBuilder();
            int passed = 0;
            int failed = 0;

            void RunCase(string name, Action action)
            {
                try
                {
                    action();
                    passed++;
                    sb.AppendLine($"[PASS] {name}");
                }
                catch (Exception ex)
                {
                    failed++;
                    sb.AppendLine($"[FAIL] {name}: {ex.Message}");
                }
            }

            sb.AppendLine("=== HsinFootIK Verification Run ===");
            sb.AppendLine($"Timestamp: {DateTime.Now:O}");

            RunCase("PrefabAndRigResolution", () => VerifyPrefabAndRigResolution(sb));
            RunCase("FlatSkinWidthDropAndChainSync", () => VerifyFlatSkinWidthDropAndChainSync(sb));
            RunCase("SlopedTerrainAdaptationAndKneePole", () => VerifySlopedTerrainAdaptationAndKneePole(sb));
            RunCase("UnevenStepPelvisAdaptation", () => VerifyUnevenStepPelvisAdaptation(sb));
            RunCase("WalkAntiSlideAndTimingPreservation", () => VerifyWalkAntiSlideAndTimingPreservation(sb));
            RunCase("WalkUprightKnees", () => VerifyWalkUprightKnees(sb));
            RunCase("WalkOnSlopeContinuousAdaptation", () => VerifyWalkOnSlopeContinuousAdaptation(sb));
            RunCase("LocomotionSmoothnessAndTransitions", () => VerifyLocomotionSmoothnessAndTransitions(sb));
            RunCase("RunCycleTimingAndSwing", () => VerifyRunCycleTimingAndSwing(sb));
            RunCase("SmoothSuspendBlending", () => VerifySmoothSuspendBlending(sb));

            sb.AppendLine($"=== Summary: {passed} passed, {failed} failed ===");

            string dir = Path.GetDirectoryName(LogPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(LogPath, sb.ToString());

            if (failed > 0)
                Debug.LogError(sb.ToString());
            else
                Debug.Log(sb.ToString());
        }

        [Test]
        public static void Test_PrefabAndRigResolution() => VerifyPrefabAndRigResolution(null);

        [Test]
        public static void Test_FlatSkinWidthDropAndChainSync() => VerifyFlatSkinWidthDropAndChainSync(null);

        [Test]
        public static void Test_SlopedTerrainAdaptationAndKneePole() => VerifySlopedTerrainAdaptationAndKneePole(null);

        [Test]
        public static void Test_UnevenStepPelvisAdaptation() => VerifyUnevenStepPelvisAdaptation(null);

        [Test]
        public static void Test_WalkOnSlopeContinuousAdaptation() => VerifyWalkOnSlopeContinuousAdaptation(null);

        [Test]
        public static void Test_WalkAntiSlideAndTimingPreservation() => VerifyWalkAntiSlideAndTimingPreservation(null);

        [Test]
        public static void Test_WalkUprightKnees() => VerifyWalkUprightKnees(null);

        [Test]
        public static void Test_LocomotionSmoothnessAndTransitions() => VerifyLocomotionSmoothnessAndTransitions(null);

        [Test]
        public static void Test_RunCycleTimingAndSwing() => VerifyRunCycleTimingAndSwing(null);

        [Test]
        public static void Test_SmoothSuspendBlending() => VerifySmoothSuspendBlending(null);

        private static GameObject SpawnHsin(Vector3 pos, Quaternion rot, List<GameObject> cleanup, out HsinFootIK ik)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab, $"Could not load {PrefabPath}");
            GameObject inst = UnityEngine.Object.Instantiate(prefab, pos, rot);
            inst.hideFlags = HideFlags.DontSave;
            cleanup.Add(inst);

            var movement = inst.GetComponent<HsinMovement>();
            Assert.IsNotNull(movement, "HsinMovement missing on Hsin.prefab");

            ik = inst.GetComponent<HsinFootIK>();
            Assert.IsNotNull(ik, "HsinFootIK missing on Hsin.prefab");
            Assert.AreSame(ik, movement.footIK, "HsinMovement.footIK is not wired to HsinFootIK on Hsin.prefab");

            ik.Initialize();
            Assert.IsTrue(ik.IsRigResolved, "HsinFootIK failed to resolve Hsin rig");
            return inst;
        }

        private static GameObject CreateBoxGround(string name, Vector3 center, Vector3 size, Quaternion rot, List<GameObject> cleanup)
        {
            var go = new GameObject(name);
            go.hideFlags = HideFlags.DontSave;
            go.layer = 0; // Default
            go.transform.SetPositionAndRotation(center, rot);
            var col = go.AddComponent<BoxCollider>();
            col.size = size;
            cleanup.Add(go);
            Physics.SyncTransforms();
            return go;
        }

        private static AnimationClip LoadClip(string fbxPath)
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(fbxPath);
            foreach (var asset in assets)
            {
                if (asset is AnimationClip clip && !clip.name.StartsWith("__preview__"))
                    return clip;
            }
            Assert.Fail($"No AnimationClip found inside {fbxPath}");
            return null;
        }

        private static void CleanupObjects(List<GameObject> cleanup)
        {
            for (int i = cleanup.Count - 1; i >= 0; i--)
            {
                if (cleanup[i] != null)
                    UnityEngine.Object.DestroyImmediate(cleanup[i]);
            }
            Physics.SyncTransforms();
        }

        private static void AssertValidTransform(Transform t, string label)
        {
            Vector3 p = t.position;
            Assert.IsFalse(float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z), $"{label} position contains NaN");
        }

        private static void VerifyPrefabAndRigResolution(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out HsinFootIK ik);

                Assert.AreEqual("ORG-Bip001Foot.L", ik.LeftFootBone.name);
                Assert.AreEqual("ORG-Bip001Foot.R", ik.RightFootBone.name);
                Assert.AreEqual("Bip001Foot_ik.L", ik.LeftFootIKBone.name);
                Assert.AreEqual("Bip001Foot_ik.R", ik.RightFootIKBone.name);
                Assert.AreEqual("DEF-Bip001Calf.L", ik.LeftDefCalfBone.name);
                Assert.AreEqual("DEF-Bip001Calf.R", ik.RightDefCalfBone.name);
                Assert.AreEqual("torso", ik.pelvisControl.name);
                Assert.IsFalse(ik.lowerUntilFootTouchesCollider);
                Assert.IsFalse(ik.stepUpFromFootContacts);
                Assert.IsFalse(ik.disableControllerAutoStep);

                log?.AppendLine($"  Resolved L={ik.LeftFootBone.name}/{ik.LeftFootIKBone.name}/{ik.LeftDefCalfBone.name}, R={ik.RightFootBone.name}/{ik.RightFootIKBone.name}/{ik.RightDefCalfBone.name}, Pelvis={ik.pelvisControl.name}");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifyFlatSkinWidthDropAndChainSync(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                CreateBoxGround("TestGround_Flat", new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f), Quaternion.identity, cleanup);
                GameObject hsin = SpawnHsin(new Vector3(0f, 0.08f, 0f), Quaternion.identity, cleanup, out HsinFootIK ik);
                AnimationClip idleClip = LoadClip(IdleFbxPath);

                for (int i = 0; i < 40; i++)
                {
                    idleClip.SampleAnimation(hsin, 0.1f);
                    ik.EvaluateStep(1f / 60f);
                }

                float leftHeelY = ik.LeftHeelBone.position.y;
                float rightHeelY = ik.RightHeelBone.position.y;
                float kneeSyncL = Vector3.Distance(ik.LeftCalfBone.position, ik.LeftDefCalfBone.position);
                float kneeSyncR = Vector3.Distance(ik.RightCalfBone.position, ik.RightDefCalfBone.position);

                Assert.Greater(ik.MasterWeight, 0.99f, "MasterWeight did not converge to 1");
                Assert.IsTrue(ik.LeftHasGroundHit && ik.RightHasGroundHit, "Ground probe missed flat ground");
                Assert.Less(ik.PelvisOffsetY, -0.05f, $"Pelvis did not drop for 0.08m hover: {ik.PelvisOffsetY}");
                Assert.Less(Mathf.Abs(leftHeelY), 0.015f, $"Left heel Y expected near 0, got {leftHeelY}");
                Assert.Less(Mathf.Abs(rightHeelY), 0.015f, $"Right heel Y expected near 0, got {rightHeelY}");
                Assert.Less(kneeSyncL, 0.001f, $"Left ORG/DEF calf diverged by {kneeSyncL}m");
                Assert.Less(kneeSyncR, 0.001f, $"Right ORG/DEF calf diverged by {kneeSyncR}m");

                float kneeBendL = ik.LeftCalfBone.position.z - 0.5f * (ik.LeftThighBone.position.z + ik.LeftFootBone.position.z);
                float kneeBendR = ik.RightCalfBone.position.z - 0.5f * (ik.RightThighBone.position.z + ik.RightFootBone.position.z);
                Assert.GreaterOrEqual(kneeBendL, -0.002f, $"Left knee bent backward: {kneeBendL}");
                Assert.GreaterOrEqual(kneeBendR, -0.002f, $"Right knee bent backward: {kneeBendR}");

                log?.AppendLine($"  SkinWidth 0.08m drop: pelvisY={ik.PelvisOffsetY:F4}, heelY=(L:{leftHeelY:F4}, R:{rightHeelY:F4}), DEF-ORG sync=({kneeSyncL:F5}, {kneeSyncR:F5}), kneeForwardZ=({kneeBendL:F4}, {kneeBendR:F4})");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifySlopedTerrainAdaptationAndKneePole(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                // Ramp sloping uphill along +Z by 22 degrees (normal tilts toward -Z/+Y)
                Quaternion rampRot = Quaternion.Euler(-22f, 0f, 0f);
                CreateBoxGround("TestGround_Ramp22", rampRot * new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f), rampRot, cleanup);

                GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out HsinFootIK ik);
                AnimationClip walkClip = LoadClip(WalkFbxPath);

                walkClip.SampleAnimation(hsin, 0.25f);
                Vector3 animLH = ik.LeftHeelBone.position;
                Vector3 animLT = ik.LeftToeBone.position;
                Vector3 animRH = ik.RightHeelBone.position;
                Vector3 animRT = ik.RightToeBone.position;
                Vector3 animRA = ik.RightFootBone.position;

                // Sample a mid-stride frame (t=0.25s in Walk) across settle frames
                for (int i = 0; i < 45; i++)
                {
                    walkClip.SampleAnimation(hsin, 0.25f);
                    ik.EvaluateStep(1f / 60f);
                }

                float tanSlope = Mathf.Tan(22f * Mathf.Deg2Rad);
                float expectedLeftY = ik.LeftHeelBone.position.z * tanSlope;
                float expectedRightY = ik.RightHeelBone.position.z * tanSlope;
                float expectedRightToeY = ik.RightToeBone.position.z * tanSlope;
                log?.AppendLine($"  Ramp diag animRH={animRH:F4} animRT={animRT:F4} animRA={animRA:F4} | solvedRH={ik.RightHeelBone.position:F4} (expY={expectedRightY:F4}) solvedRT={ik.RightToeBone.position:F4} (expY={expectedRightToeY:F4}) solvedLH={ik.LeftHeelBone.position:F4} (expY={expectedLeftY:F4}) pelvisY={ik.PelvisOffsetY:F4} deltaY=(L:{ik.LeftGroundDeltaY:F4}, R:{ik.RightGroundDeltaY:F4}) normR={ik.RightGroundNormal:F3}");
                float slopeAngleL = Vector3.Angle(Vector3.up, ik.LeftGroundNormal);
                float slopeAngleR = Vector3.Angle(Vector3.up, ik.RightGroundNormal);
                float kneeSyncL = Vector3.Distance(ik.LeftCalfBone.position, ik.LeftDefCalfBone.position);
                float kneeSyncR = Vector3.Distance(ik.RightCalfBone.position, ik.RightDefCalfBone.position);

                AssertValidTransform(ik.LeftFootBone, "LeftFoot");
                AssertValidTransform(ik.RightFootBone, "RightFoot");
                Assert.IsTrue(ik.LeftHasGroundHit && ik.RightHasGroundHit);
                Assert.That(slopeAngleL, Is.InRange(14f, 29f), $"Unexpected Left normal angle: {slopeAngleL}");
                Assert.That(slopeAngleR, Is.InRange(14f, 29f), $"Unexpected Right normal angle: {slopeAngleR}");
                Assert.Less(Mathf.Abs(ik.LeftHeelBone.position.y - expectedLeftY), 0.03f, $"Left heel did not match ramp height: {ik.LeftHeelBone.position.y} vs {expectedLeftY}");
                Assert.Less(Mathf.Abs(ik.RightHeelBone.position.y - expectedRightY), 0.03f, $"Right heel did not match ramp height: {ik.RightHeelBone.position.y} vs {expectedRightY}");
                Assert.Less(Mathf.Abs(ik.RightToeBone.position.y - expectedRightToeY), 0.02f, $"Right toe did not match ramp height: {ik.RightToeBone.position.y} vs {expectedRightToeY}");
                Assert.Less(Mathf.Abs(ik.RightHeelBone.position.z - animRH.z), 0.06f, $"Right heel crawled along ramp from {animRH.z:F3} to {ik.RightHeelBone.position.z:F3}");
                Assert.Less(kneeSyncL, 0.001f);
                Assert.Less(kneeSyncR, 0.001f);

                float kneeBendL = ik.LeftCalfBone.position.z - 0.5f * (ik.LeftThighBone.position.z + ik.LeftFootBone.position.z);
                float kneeBendR = ik.RightCalfBone.position.z - 0.5f * (ik.RightThighBone.position.z + ik.RightFootBone.position.z);
                Assert.Greater(kneeBendL, 0.001f, $"Left knee did not bend forward on slope: {kneeBendL}");
                Assert.Greater(kneeBendR, 0.001f, $"Right knee did not bend forward on slope: {kneeBendR}");

                log?.AppendLine($"  Ramp 22deg: slopeAngles=({slopeAngleL:F1}, {slopeAngleR:F1}), heelErr=({Mathf.Abs(ik.LeftHeelBone.position.y - expectedLeftY):F4}, {Mathf.Abs(ik.RightHeelBone.position.y - expectedRightY):F4}), kneeForward=({kneeBendL:F4}, {kneeBendR:F4})");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifyUnevenStepPelvisAdaptation(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                // Left side (-X in Unity when facing +Z) stepped UP to +0.16m; Right side (+X) stepped DOWN to -0.14m.
                CreateBoxGround("TestStep_LeftUp", new Vector3(-1.55f, 0.16f - 0.5f, 0f), new Vector3(3f, 1f, 6f), Quaternion.identity, cleanup);
                CreateBoxGround("TestStep_RightDown", new Vector3(1.55f, -0.14f - 0.5f, 0f), new Vector3(3f, 1f, 6f), Quaternion.identity, cleanup);

                GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out HsinFootIK ik);
                AnimationClip idleClip = LoadClip(IdleFbxPath);

                for (int i = 0; i < 60; i++)
                {
                    idleClip.SampleAnimation(hsin, 0.1f);
                    ik.EvaluateStep(1f / 60f);
                }

                float leftHeelY = ik.LeftHeelBone.position.y;
                float rightHeelY = ik.RightHeelBone.position.y;

                Assert.Less(ik.PelvisOffsetY, -0.10f, $"Pelvis failed to lower for -0.14m lower step: {ik.PelvisOffsetY}");
                Assert.Less(Mathf.Abs(leftHeelY - 0.16f), 0.02f, $"Left heel missed +0.16m step: {leftHeelY}");
                Assert.Less(Mathf.Abs(rightHeelY - (-0.14f)), 0.02f, $"Right heel missed -0.14m lower step: {rightHeelY}");

                log?.AppendLine($"  Uneven +0.16/-0.14 step: pelvisY={ik.PelvisOffsetY:F4}, leftHeelY={leftHeelY:F4}, rightHeelY={rightHeelY:F4}");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifyWalkAntiSlideAndTimingPreservation(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                CreateBoxGround("TestGround_Walk", new Vector3(0f, -0.5f, 0f), new Vector3(80f, 1f, 80f), Quaternion.identity, cleanup);
                GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out HsinFootIK ik);
                AnimationClip walkClip = LoadClip(WalkFbxPath);

                Assert.Greater(walkClip.length, 1.0f, "Walk clip duration was altered");
                Assert.Less(walkClip.length, 1.4f, "Walk clip duration was altered");

                const float dt = 1f / 60f;
                int leftStanceFrames = 0;
                int rightStanceFrames = 0;
                int leftSwingFrames = 0;
                int rightSwingFrames = 0;
                float maxSlowSlidePerFrame = 0f;
                float maxFastAnkleJump = 0f;

                Vector3 prevLeftHeel = Vector3.zero;
                bool hadPrevLeftPlanted = false;

                // Phase A: Walk matching slow speed (0.75 m/s) for 1 full cycle (72 frames) after 10 warmup frames -> test strict anti-slide!
                for (int i = 0; i < 90; i++)
                {
                    if (i > 0) hsin.transform.position += Vector3.forward * (0.75f * dt);
                    float t = (i * dt) % walkClip.length;
                    walkClip.SampleAnimation(hsin, t);
                    ik.EvaluateStep(dt);

                    if (ik.LeftIsPlanted)
                    {
                        leftStanceFrames++;
                        if (hadPrevLeftPlanted && i > 15)
                        {
                            float slide = Vector2.Distance(
                                new Vector2(ik.LeftHeelBone.position.x, ik.LeftHeelBone.position.z),
                                new Vector2(prevLeftHeel.x, prevLeftHeel.z));
                            maxSlowSlidePerFrame = Mathf.Max(maxSlowSlidePerFrame, slide);
                        }
                        prevLeftHeel = ik.LeftHeelBone.position;
                        hadPrevLeftPlanted = true;
                    }
                    else
                    {
                        leftSwingFrames++;
                        hadPrevLeftPlanted = false;
                    }

                    if (ik.RightIsPlanted) rightStanceFrames++;
                    else rightSwingFrames++;
                }

                // Phase B: Walk at HsinMovement walkSpeed (2.5 m/s) -> verify no leg hyperextension or frame pop!
                Vector3 prevAnklePos = ik.LeftFootBone.position;
                for (int i = 0; i < 90; i++)
                {
                    hsin.transform.position += Vector3.forward * (2.5f * dt);
                    float t = ((90 + i) * dt) % walkClip.length;
                    walkClip.SampleAnimation(hsin, t);
                    ik.EvaluateStep(dt);

                    if (i > 2)
                    {
                        float jump = Vector3.Distance(prevAnklePos, ik.LeftFootBone.position);
                        maxFastAnkleJump = Mathf.Max(maxFastAnkleJump, jump);
                    }
                    prevAnklePos = ik.LeftFootBone.position;

                    float legMax = Vector3.Distance(ik.LeftThighBone.position, ik.LeftCalfBone.position) +
                                   Vector3.Distance(ik.LeftCalfBone.position, ik.LeftFootBone.position);
                    float actualDist = Vector3.Distance(ik.LeftThighBone.position, ik.LeftFootBone.position);
                    Assert.LessOrEqual(actualDist, legMax + 0.002f, $"Leg overstretched during 2.5m/s walk: {actualDist} > {legMax}");
                }

                Assert.Greater(leftStanceFrames, 15, "Walk never detected left stance frames");
                Assert.Greater(leftSwingFrames, 15, "Walk never detected left swing frames");
                Assert.Greater(rightStanceFrames, 15, "Walk never detected right stance frames");
                Assert.Greater(rightSwingFrames, 15, "Walk never detected right swing frames");
                Assert.Less(maxSlowSlidePerFrame, 0.002f, $"Planted foot slid {maxSlowSlidePerFrame:F4}m in one frame");
                Assert.Less(maxFastAnkleJump, 0.12f, $"Ankle popped {maxFastAnkleJump:F4}m in one frame during 2.5m/s walk");

                log?.AppendLine($"  Walk L stance/swing={leftStanceFrames}/{leftSwingFrames}, R stance/swing={rightStanceFrames}/{rightSwingFrames}, maxSlowSlide={maxSlowSlidePerFrame:F5}m, maxFastFrameDelta={maxFastAnkleJump:F4}m");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifyRunCycleTimingAndSwing(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                CreateBoxGround("TestGround_Run", new Vector3(0f, -0.5f, 0f), new Vector3(120f, 1f, 120f), Quaternion.identity, cleanup);
                GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out HsinFootIK ik);
                AnimationClip runClip = LoadClip(RunFbxPath);

                const float dt = 1f / 60f;
                int plantedL = 0, swingL = 0;
                float peakToeY = 0f;

                for (int i = 0; i < 68; i++) // 2 cycles
                {
                    if (i > 0) hsin.transform.position += Vector3.forward * (6.0f * dt);
                    float t = (i * dt) % runClip.length;
                    runClip.SampleAnimation(hsin, t);
                    ik.EvaluateStep(dt);

                    if (ik.LeftIsPlanted) plantedL++;
                    else swingL++;
                    peakToeY = Mathf.Max(peakToeY, ik.LeftToeBone.position.y);
                }

                Assert.Greater(plantedL, 4, "Run cycle did not detect stance frames");
                Assert.Greater(swingL, 20, "Run cycle did not detect swing frames");
                Assert.Greater(peakToeY, 0.20f, $"Run swing arc was squashed (peakToeY={peakToeY})");

                log?.AppendLine($"  Run 6m/s L stance/swing={plantedL}/{swingL}, peakToeLift={peakToeY:F3}m");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifySmoothSuspendBlending(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                CreateBoxGround("TestGround_Blend", new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f), Quaternion.identity, cleanup);
                GameObject hsin = SpawnHsin(new Vector3(0f, 0.08f, 0f), Quaternion.identity, cleanup, out HsinFootIK ik);
                AnimationClip idleClip = LoadClip(IdleFbxPath);

                for (int i = 0; i < 30; i++)
                {
                    idleClip.SampleAnimation(hsin, 0.1f);
                    ik.EvaluateStep(1f / 60f);
                }
                Assert.Greater(ik.MasterWeight, 0.99f);

                // Suspend (e.g. jump / swim)
                ik.suspend = true;
                idleClip.SampleAnimation(hsin, 0.1f);
                ik.EvaluateStep(1f / 60f);
                float midOut = ik.MasterWeight;
                Assert.Greater(midOut, 0.5f, "IK snapped off instantly instead of blending smoothly");
                Assert.Less(midOut, 0.99f, "IK failed to begin blending out on suspend");

                for (int i = 0; i < 20; i++)
                {
                    idleClip.SampleAnimation(hsin, 0.1f);
                    ik.EvaluateStep(1f / 60f);
                }
                float settledOut = ik.MasterWeight;
                Assert.LessOrEqual(settledOut, 0.001f, "IK did not fully blend out");

                // Unsuspend (e.g. land)
                ik.suspend = false;
                idleClip.SampleAnimation(hsin, 0.1f);
                ik.EvaluateStep(1f / 60f);
                float midIn = ik.MasterWeight;
                Assert.Greater(midIn, 0.05f);
                Assert.Less(midIn, 0.5f, "IK snapped on instantly on resume");

                log?.AppendLine($"  Smooth suspend blend: outStep1={midOut:F3}, settledOut={settledOut:F3}, inStep1={midIn:F3}");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifyWalkOnSlopeContinuousAdaptation(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                Quaternion rampRot = Quaternion.Euler(-20f, 0f, 0f);
                CreateBoxGround("TestGround_WalkRamp20", rampRot * new Vector3(0f, -0.5f, 0f), new Vector3(30f, 1f, 60f), rampRot, cleanup);

                GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out HsinFootIK ik);
                AnimationClip walkClip = LoadClip(WalkFbxPath);

                float tanSlope = Mathf.Tan(20f * Mathf.Deg2Rad);
                const float dt = 1f / 60f;
                const float speedZ = 2.0f;

                float maxPenetration = 0f;
                float maxStanceError = 0f;
                int stanceSamples = 0;

                for (int i = 0; i < 90; i++)
                {
                    if (i > 0)
                    {
                        float newZ = hsin.transform.position.z + speedZ * dt;
                        hsin.transform.position = new Vector3(0f, newZ * tanSlope, newZ);
                    }

                    float t = (i * dt) % walkClip.length;
                    walkClip.SampleAnimation(hsin, t);
                    ik.EvaluateStep(dt);

                    if (i < 15) continue; // allow initial settle

                    float rampAtLeft = Mathf.Lerp(ik.LeftHeelBone.position.z, ik.LeftToeBone.position.z, 0.45f) * tanSlope;
                    float leftLowestY = Mathf.Min(ik.LeftHeelBone.position.y, ik.LeftToeBone.position.y);
                    maxPenetration = Mathf.Max(maxPenetration, rampAtLeft - leftLowestY);

                    float rampAtRight = Mathf.Lerp(ik.RightHeelBone.position.z, ik.RightToeBone.position.z, 0.45f) * tanSlope;
                    float rightLowestY = Mathf.Min(ik.RightHeelBone.position.y, ik.RightToeBone.position.y);
                    maxPenetration = Mathf.Max(maxPenetration, rampAtRight - rightLowestY);

                    if (ik.LeftIsPlanted)
                    {
                        stanceSamples++;
                        maxStanceError = Mathf.Max(maxStanceError, Mathf.Abs(leftLowestY - rampAtLeft));
                    }
                    if (ik.RightIsPlanted)
                    {
                        stanceSamples++;
                        maxStanceError = Mathf.Max(maxStanceError, Mathf.Abs(rightLowestY - rampAtRight));
                    }

                    Assert.Less(Vector3.Distance(ik.LeftCalfBone.position, ik.LeftDefCalfBone.position), 0.001f);
                    Assert.Less(Vector3.Distance(ik.RightCalfBone.position, ik.RightDefCalfBone.position), 0.001f);
                }

                Assert.Greater(stanceSamples, 10, "Walk on slope recorded too few planted samples");
                Assert.Less(maxPenetration, 0.025f, $"Foot penetrated into 20deg uphill ramp by {maxPenetration:F4}m");
                Assert.Less(maxStanceError, 0.032f, $"Stance foot error on 20deg uphill ramp was {maxStanceError:F4}m");

                log?.AppendLine($"  Walk 20deg slope: stanceSamples={stanceSamples}, maxStanceErr={maxStanceError:F4}m, maxPenetration={maxPenetration:F4}m");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifyWalkUprightKnees(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                CreateBoxGround("TestGround_WalkUpright", new Vector3(0f, -0.5f, 0f), new Vector3(120f, 1f, 120f), Quaternion.identity, cleanup);
                AnimationClip walkClip = LoadClip(WalkFbxPath);
                const float dt = 1f / 60f;

                float MeasureMaxStanceFlex(float startY, out float minPelvisY, out float maxHeelErr)
                {
                    var localCleanup = new List<GameObject>();
                    try
                    {
                        GameObject hsin = SpawnHsin(new Vector3(0f, startY, 0f), Quaternion.identity, localCleanup, out HsinFootIK ik);
                        minPelvisY = 0f;
                        maxHeelErr = 0f;
                        float maxFlex = 0f;

                        for (int i = 0; i < 90; i++)
                        {
                            if (i > 0) hsin.transform.position += Vector3.forward * (2.5f * dt);
                            float t = (i * dt) % walkClip.length;
                            walkClip.SampleAnimation(hsin, t);
                            ik.EvaluateStep(dt);
                            if (i < 15) continue;

                            minPelvisY = Mathf.Min(minPelvisY, ik.PelvisOffsetY);
                            if (ik.LeftIsPlanted)
                            {
                                float flexL = Vector3.Angle(ik.LeftCalfBone.position - ik.LeftThighBone.position, ik.LeftFootBone.position - ik.LeftCalfBone.position);
                                maxFlex = Mathf.Max(maxFlex, flexL);
                                maxHeelErr = Mathf.Max(maxHeelErr, Mathf.Abs(Mathf.Min(ik.LeftHeelBone.position.y, ik.LeftToeBone.position.y)));
                            }
                            if (ik.RightIsPlanted)
                            {
                                float flexR = Vector3.Angle(ik.RightCalfBone.position - ik.RightThighBone.position, ik.RightFootBone.position - ik.RightCalfBone.position);
                                maxFlex = Mathf.Max(maxFlex, flexR);
                                maxHeelErr = Mathf.Max(maxHeelErr, Mathf.Abs(Mathf.Min(ik.RightHeelBone.position.y, ik.RightToeBone.position.y)));
                            }
                        }
                        return maxFlex;
                    }
                    finally
                    {
                        CleanupObjects(localCleanup);
                    }
                }

                float maxFlexZero = MeasureMaxStanceFlex(0f, out float minPelvisZero, out float heelErrZero);
                float maxFlexSkin = MeasureMaxStanceFlex(0.08f, out float minPelvisSkin, out float heelErrSkin);

                Assert.GreaterOrEqual(minPelvisZero, -0.02f, $"Pelvis dropped too deep on flat ground walk: {minPelvisZero:F4}m");
                Assert.GreaterOrEqual(minPelvisSkin, -0.10f, $"Pelvis dropped too deep on 0.08m skinWidth walk: {minPelvisSkin:F4}m");
                Assert.Less(maxFlexZero, 18f, $"Stance knee bent too far on flat ground walk: {maxFlexZero:F1}deg");
                Assert.Less(maxFlexSkin, 18f, $"Stance knee bent too far on 0.08m skinWidth walk: {maxFlexSkin:F1}deg");
                Assert.Less(heelErrZero, 0.025f, $"Foot lifted off ground on flat walk: {heelErrZero:F4}m");
                Assert.Less(heelErrSkin, 0.025f, $"Foot lifted off ground on skinWidth walk: {heelErrSkin:F4}m");

                log?.AppendLine($"  Walk 2.5m/s upright knees: y=0 flex={maxFlexZero:F1}deg pelvis={minPelvisZero:F4}m err={heelErrZero:F4}m | skin=0.08 flex={maxFlexSkin:F1}deg pelvis={minPelvisSkin:F4}m err={heelErrSkin:F4}m");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifyLocomotionSmoothnessAndTransitions(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                CreateBoxGround("TestGround_SmoothFlat", new Vector3(0f, -0.5f, 0f), new Vector3(120f, 1f, 120f), Quaternion.identity, cleanup);
                GameObject hsin = SpawnHsin(new Vector3(0f, 0.08f, 0f), Quaternion.identity, cleanup, out HsinFootIK ik);
                AnimationClip walkClip = LoadClip(WalkFbxPath);
                AnimationClip idleClip = LoadClip(IdleFbxPath);

                const float dt = 1f / 60f;
                float maxAnkleJerk = 0f;
                float maxKneeAngleStep = 0f;
                float maxPelvisStep = 0f;
                float maxMidWalkFlex = 0f;

                Vector3 prevLocalAnkleL = Vector3.zero;
                Vector3 prevVelL = Vector3.zero;
                float prevFlexL = 0f;
                float prevPelvisY = 0f;

                // Simulate realistic Walk acceleration -> cruise (2.5 m/s) -> turn -> slow (1.1 m/s) -> brake to Idle (with skinWidth=0.08m)
                float speed = 0f;
                for (int i = 0; i < 240; i++)
                {
                    if (i < 90)
                        speed = Mathf.MoveTowards(speed, 2.5f, 12f * dt);
                    else if (i < 150)
                        speed = Mathf.MoveTowards(speed, 1.1f, 10f * dt);
                    else
                        speed = Mathf.MoveTowards(speed, 0f, 12f * dt);

                    if (i >= 45 && i < 105)
                        hsin.transform.Rotate(0f, 180f * dt, 0f);

                    hsin.transform.position += hsin.transform.forward * (speed * dt);

                    if (speed > 0.15f)
                    {
                        float t = (i * dt) % walkClip.length;
                        walkClip.SampleAnimation(hsin, t);
                    }
                    else
                    {
                        float t = ((i - 150) * dt) % idleClip.length;
                        idleClip.SampleAnimation(hsin, Mathf.Max(0f, t));
                    }

                    ik.EvaluateStep(dt);

                    Vector3 localAnkleL = hsin.transform.InverseTransformPoint(ik.LeftFootBone.position);
                    float flexL = Vector3.Angle(ik.LeftCalfBone.position - ik.LeftThighBone.position, ik.LeftFootBone.position - ik.LeftCalfBone.position);

                    if (i >= 15 && i != 150) // skip raw clip swap frame when manually sampling discrete test clips
                    {
                        Vector3 velL = localAnkleL - prevLocalAnkleL;
                        if (i >= 17 && i != 151)
                            maxAnkleJerk = Mathf.Max(maxAnkleJerk, Vector3.Distance(velL, prevVelL));
                        prevVelL = velL;

                        maxKneeAngleStep = Mathf.Max(maxKneeAngleStep, Mathf.Abs(flexL - prevFlexL));
                        maxPelvisStep = Mathf.Max(maxPelvisStep, Mathf.Abs(ik.PelvisOffsetY - prevPelvisY));
                    }

                    if (i >= 15 && speed > 0.5f && ik.LeftIsPlanted)
                        maxMidWalkFlex = Mathf.Max(maxMidWalkFlex, flexL);

                    prevLocalAnkleL = localAnkleL;
                    prevFlexL = flexL;
                    prevPelvisY = ik.PelvisOffsetY;
                }

                Assert.Less(maxAnkleJerk, 0.025f, $"Ankle motion had abrupt jerk spike: {maxAnkleJerk:F4}m/frame^2");
                Assert.Less(maxKneeAngleStep, 10f, $"Knee angle jumped abruptly in 1 frame: {maxKneeAngleStep:F1}deg");
                Assert.Less(maxPelvisStep, 0.015f, $"Pelvis height stepped abruptly: {maxPelvisStep:F4}m/frame");
                Assert.Less(maxMidWalkFlex, 18f, $"Stance knee bent excessively during speed/turn walk: {maxMidWalkFlex:F1}deg");

                log?.AppendLine($"  Smoothness (accel/turn/1.1ms/stop): maxAnkleJerk={maxAnkleJerk:F4}m, maxKneeStep={maxKneeAngleStep:F2}deg, maxPelvisStep={maxPelvisStep:F5}m, maxWalkStanceFlex={maxMidWalkFlex:F1}deg");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }
    }
}
