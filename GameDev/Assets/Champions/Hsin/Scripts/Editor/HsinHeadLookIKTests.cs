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
    /// Prefab setup helper and verification suite for HsinHeadLookIK.
    /// Verifies front 180° camera look-at, rear 180° camera-forward gaze,
    /// head > neck angle split, +/-80° yaw clamp, +20° up / -10° down pitch clamp,
    /// smooth hemisphere transitions, and ThirdPersonOrbitCamera integration.
    /// </summary>
    [InitializeOnLoad]
    [TestFixture]
    public static class HsinHeadLookIKTests
    {
        private const string PrefabPath = "Assets/Champions/Hsin/Hsin.prefab";
        private const string IdleFbxPath = "Assets/Champions/Hsin/Animations/Hsin/Idle.fbx";
        private const string WalkFbxPath = "Assets/Champions/Hsin/Animations/Hsin/Walk.fbx";
        private const string RunFbxPath = "Assets/Champions/Hsin/Animations/Hsin/Run.fbx";

        private const string SetupAndVerifyFlagPath = "Temp/run_hsin_headlook_setup_and_verify.flag";
        private const string VerifyFlagPath = "Temp/run_hsin_headlook_verify.flag";
        private const string LogPath = "Logs/HsinHeadLookIKVerification.log";

        static HsinHeadLookIKTests()
        {
            if (File.Exists(SetupAndVerifyFlagPath) || File.Exists(VerifyFlagPath))
            {
                EditorApplication.delayCall += RunFlagTriggeredAction;
            }
        }

        private static void RunFlagTriggeredAction()
        {
            bool doSetup = File.Exists(SetupAndVerifyFlagPath);
            bool doVerify = doSetup || File.Exists(VerifyFlagPath);
            if (!doVerify) return;

            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += RunFlagTriggeredAction;
                return;
            }

            if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                EditorApplication.playModeStateChanged += OnPlayModeChanged;
                return;
            }

            TryDelete(SetupAndVerifyFlagPath);
            TryDelete(VerifyFlagPath);

            if (doSetup)
            {
                SetupHeadLookIKOnPrefab();
            }

            RunAllChecksToLog();
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                EditorApplication.delayCall += RunFlagTriggeredAction;
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // Ignore transient lock
            }
        }

        [MenuItem("Tools/Hsin/Setup Head Look IK On Prefab")]
        public static void SetupHeadLookIKOnPrefab()
        {
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(PrefabPath);
            if (prefabRoot == null)
            {
                Debug.LogError($"[HsinHeadLookIK] Could not load prefab at {PrefabPath}");
                return;
            }

            try
            {
                var headLook = prefabRoot.GetComponent<HsinHeadLookIK>();
                if (headLook == null)
                    headLook = prefabRoot.AddComponent<HsinHeadLookIK>();

                headLook.lookEnabled = true;
                headLook.lookWeight = 1f;
                headLook.maxYawAngle = 70f;
                headLook.maxPitchUpAngle = 20f;
                headLook.maxPitchDownAngle = 10f;
                headLook.neckRotationShare = 0.35f;
                headLook.yawSmoothTime = 0.16f;
                headLook.pitchSmoothTime = 0.14f;
                headLook.maxAngularSpeed = 240f;
                headLook.hemisphereTransitionSmoothTime = 0.45f;
                headLook.hemisphereTransitionMaxSpeed = 105f;
                headLook.hemisphereHysteresisAngle = 2.0f;
                headLook.weightBlendInSmoothTime = 0.42f;
                headLook.weightBlendInMaxSpeed = 1.35f;
                headLook.moveWeightRelaxSmoothTime = 0.30f;
                headLook.weightBlendOutSpeed = 14f;
                headLook.idleLookWeight = 1.0f;
                headLook.walkLookWeight = 0.55f;
                headLook.runLookWeight = 0.35f;
                headLook.compensateAnimatedHeadPose = true;
                headLook.onlyAutoResolveCameraForLocalPlayer = true;
                headLook.ResolveRig();

                var movement = prefabRoot.GetComponent<HsinMovement>();
                if (movement != null)
                {
                    movement.headLookIK = headLook;
                }

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, PrefabPath);
                AssetDatabase.SaveAssets();
                Debug.Log($"[HsinHeadLookIK] Configured HsinHeadLookIK on {PrefabPath} (neck={headLook.neckBone?.name}, head={headLook.headBone?.name}, chest={headLook.chestBone?.name}).");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        [MenuItem("Tools/Hsin/Run Head Look IK Verification")]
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
                    sb.AppendLine($"[FAIL] {name}: {ex.Message}\n{ex.StackTrace}");
                }
            }

            sb.AppendLine("=== HsinHeadLookIK Verification Run ===");
            sb.AppendLine($"Timestamp: {DateTime.Now:O}");

            RunCase("PrefabAndRigResolution", () => VerifyPrefabAndRigResolution(sb));
            RunCase("FrontHemisphereLooksDirectlyAtCamera", () => VerifyFrontHemisphereLooksDirectlyAtCamera(sb));
            RunCase("BackHemisphereLooksAlongCameraForward", () => VerifyBackHemisphereLooksAlongCameraForward(sb));
            RunCase("HeadRotatesMoreThanNeck", () => VerifyHeadRotatesMoreThanNeck(sb));
            RunCase("YawClampedAt70DegreesBothSides", () => VerifyYawClampedAt70DegreesBothSides(sb));
            RunCase("PitchClampedAt20UpAnd10Down", () => VerifyPitchClampedAt20UpAnd10Down(sb));
            RunCase("SlowGradualFrontToBackTransition", () => VerifySlowGradualFrontToBackTransition(sb));
            RunCase("IdleMoveAttackAndSpellStateWeights", () => VerifyIdleMoveAttackAndSpellStateWeights(sb));
            RunCase("SlowTurnWhenStoppingMovement", () => VerifySlowTurnWhenStoppingMovement(sb));
            RunCase("SlowTurnWhenEndingAction", () => VerifySlowTurnWhenEndingAction(sb));
            RunCase("SmoothFrontBackCrossingAndLocomotion", () => VerifySmoothFrontBackCrossingAndLocomotion(sb));
            RunCase("SuspendAndFoxFormBlendOut", () => VerifySuspendAndFoxFormBlendOut(sb));
            RunCase("ThirdPersonOrbitCameraIntegration", () => VerifyThirdPersonOrbitCameraIntegration(sb));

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
        public static void Test_FrontHemisphereLooksDirectlyAtCamera() => VerifyFrontHemisphereLooksDirectlyAtCamera(null);

        [Test]
        public static void Test_BackHemisphereLooksAlongCameraForward() => VerifyBackHemisphereLooksAlongCameraForward(null);

        [Test]
        public static void Test_HeadRotatesMoreThanNeck() => VerifyHeadRotatesMoreThanNeck(null);

        [Test]
        public static void Test_YawClampedAt70DegreesBothSides() => VerifyYawClampedAt70DegreesBothSides(null);

        [Test]
        public static void Test_PitchClampedAt20UpAnd10Down() => VerifyPitchClampedAt20UpAnd10Down(null);

        [Test]
        public static void Test_SlowGradualFrontToBackTransition() => VerifySlowGradualFrontToBackTransition(null);

        [Test]
        public static void Test_IdleMoveAttackAndSpellStateWeights() => VerifyIdleMoveAttackAndSpellStateWeights(null);

        [Test]
        public static void Test_SlowTurnWhenStoppingMovement() => VerifySlowTurnWhenStoppingMovement(null);

        [Test]
        public static void Test_SlowTurnWhenEndingAction() => VerifySlowTurnWhenEndingAction(null);

        [Test]
        public static void Test_SmoothFrontBackCrossingAndLocomotion() => VerifySmoothFrontBackCrossingAndLocomotion(null);

        [Test]
        public static void Test_SuspendAndFoxFormBlendOut() => VerifySuspendAndFoxFormBlendOut(null);

        [Test]
        public static void Test_ThirdPersonOrbitCameraIntegration() => VerifyThirdPersonOrbitCameraIntegration(null);

        private static GameObject SpawnHsin(Vector3 pos, Quaternion rot, List<GameObject> cleanup, out HsinHeadLookIK headLook, out HsinMovement movement)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab, $"Could not load {PrefabPath}");
            GameObject inst = UnityEngine.Object.Instantiate(prefab, pos, rot);
            inst.hideFlags = HideFlags.DontSave;
            cleanup.Add(inst);

            movement = inst.GetComponent<HsinMovement>();
            Assert.IsNotNull(movement, "HsinMovement missing on Hsin.prefab");

            headLook = inst.GetComponent<HsinHeadLookIK>();
            Assert.IsNotNull(headLook, "HsinHeadLookIK missing on Hsin.prefab");
            Assert.AreSame(headLook, movement.headLookIK, "HsinMovement.headLookIK is not wired to HsinHeadLookIK on Hsin.prefab");

            headLook.Initialize();
            Assert.IsTrue(headLook.IsRigResolved, "HsinHeadLookIK failed to resolve Hsin rig");
            return inst;
        }

        private static Transform CreateDummyCamera(string name, Vector3 pos, Vector3 lookAtWorld, List<GameObject> cleanup)
        {
            var go = new GameObject(name);
            go.hideFlags = HideFlags.DontSave;
            cleanup.Add(go);
            go.transform.position = pos;
            Vector3 dir = lookAtWorld - pos;
            if (dir.sqrMagnitude > 0.0001f)
                go.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
            return go.transform;
        }

        private static AnimationClip LoadClip(string fbxPath)
        {
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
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
        }

        private static void ExtractYawPitch(Transform characterRoot, Vector3 worldDir, out float yawDeg, out float pitchDeg)
        {
            Vector3 dir = worldDir.normalized;
            float x = Vector3.Dot(dir, characterRoot.right);
            float y = Vector3.Dot(dir, characterRoot.up);
            float z = Vector3.Dot(dir, characterRoot.forward);
            pitchDeg = Mathf.Asin(Mathf.Clamp(y, -1f, 1f)) * Mathf.Rad2Deg;
            yawDeg = Mathf.Atan2(x, z) * Mathf.Rad2Deg;
        }

        private static void VerifyPrefabAndRigResolution(StringBuilder sb)
        {
            var cleanup = new List<GameObject>();
            try
            {
                GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out var headLook, out _);

                Assert.AreEqual("ORG-Bip001Neck", headLook.neckBone.name, "Expected primary neck bone ORG-Bip001Neck");
                Assert.AreEqual("ORG-Bip001Head", headLook.headBone.name, "Expected primary head bone ORG-Bip001Head");
                Assert.IsNotNull(headLook.DefNeckBone, "DEF-Bip001Neck should be resolved for sync");
                Assert.IsNotNull(headLook.DefHeadBone, "DEF-Bip001Head should be resolved for sync");
                Assert.IsNotNull(headLook.ControlNeckBone, "Rigify neck control bone should be resolved for sync");
                Assert.IsNotNull(headLook.ControlHeadBone, "Rigify head control bone should be resolved for sync");

                Assert.AreEqual(70f, headLook.maxYawAngle, 0.01f);
                Assert.AreEqual(20f, headLook.maxPitchUpAngle, 0.01f);
                Assert.AreEqual(10f, headLook.maxPitchDownAngle, 0.01f);
                Assert.Less(headLook.SafeNeckShare, headLook.SafeHeadShare, "Head share must be strictly greater than neck share");

                // Verify rest HeadWorldForward aligns with character forward
                float restFwdError = Vector3.Angle(hsin.transform.forward, headLook.HeadWorldForward);
                Assert.Less(restFwdError, 0.1f, $"Rest HeadWorldForward misaligned by {restFwdError:F2} deg");

                // Inspect Idle/Walk/Run baseline head angles for diagnostics
                AnimationClip idle = LoadClip(IdleFbxPath);
                idle.SampleAnimation(hsin, 0f);
                ExtractYawPitch(hsin.transform, headLook.HeadWorldForward, out float idleYaw, out float idlePitch);

                sb?.AppendLine($"  Rig: neck={headLook.neckBone.name}, head={headLook.headBone.name}, headLocalFwd={headLook.HeadLocalForward}");
                sb?.AppendLine($"  Head pos={headLook.headBone.position}, Idle t=0 baseline yaw={idleYaw:F2} deg, pitch={idlePitch:F2} deg");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifyFrontHemisphereLooksDirectlyAtCamera(StringBuilder sb)
        {
            var cleanup = new List<GameObject>();
            try
            {
                GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.Euler(0f, 35f, 0f), cleanup, out var headLook, out _);
                AnimationClip idle = LoadClip(IdleFbxPath);
                Transform cam = CreateDummyCamera("TestCamFront", Vector3.zero, Vector3.zero, cleanup);
                headLook.cameraTransform = cam;

                var testCases = new (float azimDeg, float elevDeg, float dist)[]
                {
                    (0f, 0f, 3.0f),
                    (30f, 0f, 2.5f),
                    (-45f, 0f, 2.0f),
                    (55f, 14f, 3.0f),
                    (-60f, -7f, 2.2f),
                    (65f, 18f, 3.5f),
                };

                foreach (var (azim, elev, dist) in testCases)
                {
                    idle.SampleAnimation(hsin, 0.2f);
                    headLook.ResetRuntimeState();

                    // Place camera relative to Hsin's eye/head origin in front hemisphere
                    Vector3 headOrigin = headLook.headBone.position + hsin.transform.up * 0.085f;
                    Quaternion dirRot = Quaternion.AngleAxis(azim, hsin.transform.up) * Quaternion.AngleAxis(-elev, hsin.transform.right);
                    Vector3 offsetDir = (dirRot * hsin.transform.forward).normalized;
                    cam.position = headOrigin + offsetDir * dist;
                    cam.rotation = Quaternion.LookRotation((headOrigin - cam.position).normalized, Vector3.up);

                    headLook.EvaluateStep(0f);

                    Assert.IsTrue(headLook.IsCameraInFrontHemisphere, $"Expected front hemisphere at azim={azim}");

                    float angleToDesired = Vector3.Angle(headLook.HeadWorldForward, headLook.LastDesiredWorldDirection);
                    float angleToHeadPivot = Vector3.Angle(headLook.HeadWorldForward, (cam.position - headOrigin).normalized);
                    Assert.Less(angleToDesired, 1.0f, $"Front look error too high at azim={azim}, elev={elev}: {angleToDesired:F2} deg");
                    Assert.Less(angleToHeadPivot, 2.5f, $"Front look-to-camera error too high at azim={azim}, elev={elev}: {angleToHeadPivot:F2} deg");

                    // Verify DEF chain stayed synced with ORG chain
                    float defHeadSyncErr = Quaternion.Angle(headLook.headBone.rotation, headLook.DefHeadBone.rotation);
                    Assert.Less(defHeadSyncErr, 0.25f, $"DEF-Bip001Head out of sync with ORG-Bip001Head by {defHeadSyncErr:F2} deg");
                }

                sb?.AppendLine("  Verified 6 front-180° camera positions: head looks directly at camera (<1° error) and DEF chain synced.");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifyBackHemisphereLooksAlongCameraForward(StringBuilder sb)
        {
            var cleanup = new List<GameObject>();
            try
            {
                GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.Euler(0f, -20f, 0f), cleanup, out var headLook, out _);
                AnimationClip idle = LoadClip(IdleFbxPath);
                Transform cam = CreateDummyCamera("TestCamBack", Vector3.zero, Vector3.zero, cleanup);
                headLook.cameraTransform = cam;

                // Test cases where camera is behind Hsin (azim from Hsin -> camera is > 90° or < -90°),
                // and camera looks along custom forward directions within Hsin's limits.
                var testCases = new (float camAzimBehind, float camLookYaw, float camLookPitch)[]
                {
                    (180f, 0f, 0f),        // directly behind, looking straight forward
                    (135f, -45f, 0f),      // behind-right orbit, looking front-left
                    (-135f, 45f, 0f),      // behind-left orbit, looking front-right
                    (160f, 25f, 15f),      // behind-right, camera angled up +15° and right +25°
                    (-150f, -35f, -8f),    // behind-left, camera angled down -8° and left -35°
                    (110f, -70f, 10f),     // just behind right side, camera looking left -70°
                };

                foreach (var (camAzim, lookYaw, lookPitch) in testCases)
                {
                    idle.SampleAnimation(hsin, 0.35f);
                    headLook.ResetRuntimeState();

                    Vector3 headOrigin = headLook.headBone.position + hsin.transform.up * 0.085f;
                    Vector3 posDir = Quaternion.AngleAxis(camAzim, hsin.transform.up) * hsin.transform.forward;
                    cam.position = headOrigin + posDir * 3.5f;

                    Quaternion camLookRot = Quaternion.AngleAxis(lookYaw, hsin.transform.up) * Quaternion.AngleAxis(-lookPitch, hsin.transform.right);
                    Vector3 camFwd = (camLookRot * hsin.transform.forward).normalized;
                    cam.rotation = Quaternion.LookRotation(camFwd, Vector3.up);

                    headLook.EvaluateStep(0f);

                    Assert.IsFalse(headLook.IsCameraInFrontHemisphere, $"Expected rear hemisphere at camAzim={camAzim}");

                    float angleToCamForward = Vector3.Angle(headLook.HeadWorldForward, cam.forward);
                    Assert.Less(angleToCamForward, 1.0f,
                        $"Rear look error too high at camAzim={camAzim}, look=({lookYaw},{lookPitch}): {angleToCamForward:F2} deg");
                }

                sb?.AppendLine("  Verified 6 rear-180° camera positions: head looks along camera.forward (<1° error).");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifyHeadRotatesMoreThanNeck(StringBuilder sb)
        {
            var cleanup = new List<GameObject>();
            try
            {
                GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out var headLook, out _);
                Transform cam = CreateDummyCamera("TestCamRatio", Vector3.zero, Vector3.zero, cleanup);
                headLook.cameraTransform = cam;

                var testAngles = new (float yaw, float pitch)[]
                {
                    (40f, 0f),
                    (-65f, 0f),
                    (70f, 0f),
                    (0f, 18f),
                    (0f, -9f),
                    (55f, 15f),
                    (-50f, -8f),
                };

                foreach (var (yaw, pitch) in testAngles)
                {
                    // Reset to exact bind pose before each test
                    GameObject fresh = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out var hl, out _);
                    hl.cameraTransform = cam;

                    Quaternion animNeckWorld = hl.neckBone.rotation;
                    Quaternion animHeadLocal = hl.headBone.localRotation;

                    Vector3 headOrigin = hl.headBone.position + fresh.transform.up * 0.085f;
                    // Place camera behind looking in (yaw, pitch) direction so target is exact (yaw, pitch)
                    cam.position = headOrigin - fresh.transform.forward * 3.0f;
                    Vector3 lookDir = (Quaternion.AngleAxis(yaw, fresh.transform.up) * Quaternion.AngleAxis(-pitch, fresh.transform.right)) * fresh.transform.forward;
                    cam.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);

                    hl.EvaluateStep(0f);

                    float neckAngle = Quaternion.Angle(animNeckWorld, hl.neckBone.rotation);
                    float headRelAngle = Quaternion.Angle(animHeadLocal, hl.headBone.localRotation);

                    Assert.Greater(neckAngle, 0.5f, $"Neck should participate in rotation at ({yaw},{pitch})");
                    Assert.Greater(headRelAngle, neckAngle,
                        $"Head rotation ({headRelAngle:F2}°) must be strictly greater than Neck rotation ({neckAngle:F2}°) at ({yaw},{pitch})");

                    float ratio = headRelAngle / Mathf.Max(0.001f, neckAngle + headRelAngle);
                    Assert.Greater(ratio, 0.55f, $"Head share ratio ({ratio:F2}) unexpectedly low at ({yaw},{pitch})");
                }

                // Verify safety guard even if caller tries to set neckRotationShare >= 0.5
                headLook.neckRotationShare = 0.8f;
                Assert.Less(headLook.SafeNeckShare, 0.5f, "SafeNeckShare must always enforce head > neck");

                sb?.AppendLine("  Verified across 7 yaw/pitch combinations: head bone always rotates strictly more than neck bone (~65% vs ~35%).");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifyYawClampedAt70DegreesBothSides(StringBuilder sb)
        {
            var cleanup = new List<GameObject>();
            try
            {
                var cases = new (bool front, float inputYaw, float expectedClampedYaw)[]
                {
                    (true, 75f, 70f),
                    (true, 89.5f, 70f),
                    (true, -75f, -70f),
                    (true, -89.5f, -70f),
                    (false, 95f, 70f),
                    (false, -125f, -70f),
                    (false, 150f, 70f),
                    (false, -150f, -70f),
                };

                foreach (var (front, inputYaw, expectedYaw) in cases)
                {
                    GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out var headLook, out _);
                    Transform cam = CreateDummyCamera("TestCamYawClamp", Vector3.zero, Vector3.zero, cleanup);
                    headLook.cameraTransform = cam;

                    Quaternion animNeckWorld = headLook.neckBone.rotation;
                    Quaternion animHeadLocal = headLook.headBone.localRotation;

                    Vector3 pivot = hsin.transform.position + hsin.transform.up * 1.45f;
                    if (front)
                    {
                        Vector3 dir = Quaternion.AngleAxis(inputYaw, Vector3.up) * Vector3.forward;
                        cam.position = pivot + dir * 3.0f;
                        cam.rotation = Quaternion.LookRotation(-dir, Vector3.up);
                    }
                    else
                    {
                        cam.position = pivot - Vector3.forward * 3.0f;
                        Vector3 lookDir = Quaternion.AngleAxis(inputYaw, Vector3.up) * Vector3.forward;
                        cam.rotation = Quaternion.LookRotation(lookDir, Vector3.up);
                    }

                    headLook.EvaluateStep(0f);

                    ExtractYawPitch(hsin.transform, headLook.HeadWorldForward, out float actualYaw, out _);
                    float neckAngle = Quaternion.Angle(animNeckWorld, headLook.neckBone.rotation);
                    float headRelAngle = Quaternion.Angle(animHeadLocal, headLook.headBone.localRotation);

                    Assert.AreEqual(expectedYaw, actualYaw, 0.5f, $"Yaw not clamped to {expectedYaw}° (got {actualYaw:F2}°) for front={front}, input={inputYaw}");
                    Assert.LessOrEqual(Mathf.Abs(actualYaw), 70.1f, $"Yaw exceeded 70° limit: {actualYaw:F2}°");
                    Assert.AreEqual(70f, neckAngle + headRelAngle, 0.6f, $"Combined neck ({neckAngle:F2}°) + head ({headRelAngle:F2}°) should total 70°");
                    Assert.Greater(headRelAngle, neckAngle, "Head must still rotate more than neck at 70° clamp");
                }

                sb?.AppendLine("  Verified +/-70° combined horizontal clamp in both front and rear hemispheres (neck ~24.5° + head ~45.5° = 70°).");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifyPitchClampedAt20UpAnd10Down(StringBuilder sb)
        {
            var cleanup = new List<GameObject>();
            try
            {
                var cases = new (bool front, float inputPitch, float expectedClampedPitch)[]
                {
                    (true, 45f, 20f),
                    (true, 80f, 20f),
                    (true, -30f, -10f),
                    (true, -75f, -10f),
                    (false, 50f, 20f),
                    (false, -40f, -10f),
                    (false, 12f, 12f),
                    (false, -6f, -6f),
                };

                foreach (var (front, inputPitch, expectedPitch) in cases)
                {
                    GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out var headLook, out _);
                    Transform cam = CreateDummyCamera("TestCamPitchClamp", Vector3.zero, Vector3.zero, cleanup);
                    headLook.cameraTransform = cam;

                    Quaternion animNeckWorld = headLook.neckBone.rotation;
                    Quaternion animHeadLocal = headLook.headBone.localRotation;

                    Vector3 headOrigin = headLook.headBone.position + hsin.transform.up * 0.085f;
                    Vector3 dir = (Quaternion.AngleAxis(-inputPitch, Vector3.right) * Vector3.forward).normalized;

                    if (front)
                    {
                        cam.position = headOrigin + dir * 3.0f;
                        cam.rotation = Quaternion.LookRotation(-dir, Vector3.up);
                    }
                    else
                    {
                        cam.position = headOrigin - Vector3.forward * 3.0f;
                        cam.rotation = Quaternion.LookRotation(dir, Vector3.up);
                    }

                    headLook.EvaluateStep(0f);

                    ExtractYawPitch(hsin.transform, headLook.HeadWorldForward, out _, out float actualPitch);
                    float neckAngle = Quaternion.Angle(animNeckWorld, headLook.neckBone.rotation);
                    float headRelAngle = Quaternion.Angle(animHeadLocal, headLook.headBone.localRotation);

                    Assert.AreEqual(expectedPitch, actualPitch, 0.6f,
                        $"Pitch mismatch for front={front}, input={inputPitch}°: expected {expectedPitch}°, got {actualPitch:F2}°");
                    Assert.LessOrEqual(actualPitch, 20.1f, $"Upward pitch exceeded +20°: {actualPitch:F2}°");
                    Assert.GreaterOrEqual(actualPitch, -10.1f, $"Downward pitch exceeded -10°: {actualPitch:F2}°");
                    Assert.Greater(headRelAngle, neckAngle, $"Head ({headRelAngle:F2}°) must rotate more than neck ({neckAngle:F2}°) on pitch");
                }

                sb?.AppendLine("  Verified combined pitch clamps: +20° up (neck ~7° + head ~13°) and -10° down (neck ~3.5° + head ~6.5°).");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifySlowGradualFrontToBackTransition(StringBuilder sb)
        {
            var cleanup = new List<GameObject>();
            try
            {
                GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out var headLook, out _);
                AnimationClip idle = LoadClip(IdleFbxPath);
                Transform cam = CreateDummyCamera("TestCamSlowFlip", Vector3.zero, Vector3.zero, cleanup);
                headLook.cameraTransform = cam;

                Vector3 pivot = hsin.transform.position + new Vector3(0f, 1.45f, 0f);

                // 1. Start in front-right (+85°): head settles at +70° looking at camera
                idle.SampleAnimation(hsin, 0f);
                Vector3 frontDir = Quaternion.AngleAxis(85f, Vector3.up) * Vector3.forward;
                cam.position = pivot + frontDir * 3.5f;
                cam.rotation = Quaternion.LookRotation(-frontDir, Vector3.up);
                headLook.EvaluateStep(0f);

                Assert.IsTrue(headLook.IsCameraInFrontHemisphere, "Should start in front hemisphere");
                Assert.AreEqual(70f, headLook.CurrentYaw, 0.5f, "Should start clamped at +70°");

                // 2. Cross into rear-right (+100°): camera.forward points -80° left -> clamped target -70°
                Vector3 rearDir = Quaternion.AngleAxis(100f, Vector3.up) * Vector3.forward;
                cam.position = pivot + rearDir * 3.5f;
                cam.rotation = Quaternion.LookRotation(-rearDir, Vector3.up);

                float dt = 1f / 60f;
                float prevYaw = headLook.CurrentYaw;
                float maxStepDeg = 0f;
                float yawAtQuarterSec = 0f;
                bool sawTransitionActive = false;

                for (int i = 1; i <= 180; i++) // 3 seconds at 60 FPS
                {
                    idle.SampleAnimation(hsin, 0f);
                    headLook.EvaluateStep(dt);

                    if (i == 1)
                    {
                        Assert.IsFalse(headLook.IsCameraInFrontHemisphere, "Should have entered rear hemisphere");
                        sawTransitionActive = headLook.IsInHemisphereTransition;
                    }

                    float step = Mathf.Abs(headLook.CurrentYaw - prevYaw);
                    maxStepDeg = Mathf.Max(maxStepDeg, step);
                    prevYaw = headLook.CurrentYaw;

                    if (i == 15) // 0.25s after crossing
                        yawAtQuarterSec = headLook.CurrentYaw;

                    Assert.LessOrEqual(Mathf.Abs(headLook.CurrentYaw), 70.05f, $"Yaw exceeded 70° during transition: {headLook.CurrentYaw:F2}");
                }

                Assert.IsTrue(sawTransitionActive, "IsInHemisphereTransition must engage on front -> back crossing");
                Assert.LessOrEqual(maxStepDeg, 2.2f, $"Front->back turn is still too fast ({maxStepDeg:F2}°/frame; expected <= 2.2°/frame)");
                Assert.Greater(yawAtQuarterSec, 25f, $"Head turned too abruptly in first 0.25s (yaw={yawAtQuarterSec:F1}°, expected gradual start > 25°)");
                Assert.AreEqual(-70f, headLook.CurrentYaw, 2.0f, $"Head should smoothly finish settling at -70° after 3s (got {headLook.CurrentYaw:F2}°)");
                Assert.IsFalse(headLook.IsInHemisphereTransition, "Transition blend should clear once settled");

                sb?.AppendLine($"  Slow front->back turn (+70° -> -70°): maxStep={maxStepDeg:F2}°/frame (~{maxStepDeg * 60f:F0}°/s), yaw@0.25s={yawAtQuarterSec:F1}°, settled={headLook.CurrentYaw:F1}°.");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifyIdleMoveAttackAndSpellStateWeights(StringBuilder sb)
        {
            var cleanup = new List<GameObject>();
            try
            {
                GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out var headLook, out var movement);
                Transform cam = CreateDummyCamera("TestCamStateWeights", Vector3.zero, Vector3.zero, cleanup);
                headLook.cameraTransform = cam;

                // Camera at front-right +60°
                Vector3 pivot = hsin.transform.position + new Vector3(0f, 1.45f, 0f);
                Vector3 dir60 = Quaternion.AngleAxis(60f, Vector3.up) * Vector3.forward;
                cam.position = pivot + dir60 * 3.0f;
                cam.rotation = Quaternion.LookRotation(-dir60, Vector3.up);

                var gaitField = typeof(HsinMovement).GetField("gait", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.IsNotNull(gaitField, "Could not reflect HsinMovement.gait for state weight test");

                // 1. Idle: full weight (1.0)
                GameObject idleInst = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out var idleHL, out var idleMov);
                idleHL.cameraTransform = cam;
                gaitField.SetValue(idleMov, HsinMovement.Gait.Idle);
                idleHL.EvaluateStep(0f);
                ExtractYawPitch(idleInst.transform, idleHL.HeadWorldForward, out float idleYaw, out _);
                Assert.AreEqual(1.0f, idleHL.TargetStateWeight, 0.01f, "Idle should have full look weight");

                // 2. Walk: reduced weight (< Idle)
                GameObject walkInst = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out var walkHL, out var walkMov);
                walkHL.cameraTransform = cam;
                gaitField.SetValue(walkMov, HsinMovement.Gait.Walk);
                walkHL.EvaluateStep(0f);
                ExtractYawPitch(walkInst.transform, walkHL.HeadWorldForward, out float walkYaw, out _);
                Assert.Less(walkHL.TargetStateWeight, idleHL.TargetStateWeight, "Walk look weight must be less than Idle");
                Assert.Less(walkYaw, idleYaw - 10f, $"Walk head turn ({walkYaw:F1}°) should be noticeably smaller than Idle ({idleYaw:F1}°)");

                // 3. Run: further reduced weight (< Walk < Idle)
                GameObject runInst = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out var runHL, out var runMov);
                runHL.cameraTransform = cam;
                gaitField.SetValue(runMov, HsinMovement.Gait.Run);
                runHL.EvaluateStep(0f);
                ExtractYawPitch(runInst.transform, runHL.HeadWorldForward, out float runYaw, out _);
                Assert.Less(runHL.TargetStateWeight, walkHL.TargetStateWeight, "Run look weight must be less than Walk");
                Assert.Less(runYaw, walkYaw - 5f, $"Run head turn ({runYaw:F1}°) should be smaller than Walk ({walkYaw:F1}°)");

                // 4. Attack: disabled (0.0)
                GameObject atkInst = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out var atkHL, out var atkMov);
                atkHL.cameraTransform = cam;
                Quaternion pureHeadRot = atkHL.headBone.rotation;
                atkMov.ForceBeginAttackLockForTest();
                atkHL.EvaluateStep(0f);
                Assert.AreEqual(0f, atkHL.TargetStateWeight, 0.001f, "Attack state must disable head look-at (weight = 0)");
                Assert.Less(Quaternion.Angle(pureHeadRot, atkHL.headBone.rotation), 0.05f, "Attack state must not rotate head");

                // 5. Spell (HsinCombat Spell2/Spell3 casting & Fox Transform): disabled (0.0)
                var combat = atkInst.GetComponent<HsinCombat>();
                if (combat != null)
                {
                    var spell2Field = typeof(HsinCombat).GetField("isCastingSpell2", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    var spell3Field = typeof(HsinCombat).GetField("isCastingSpell3", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

                    // Clear attack lock and test Spell2
                    var atkLockField = typeof(HsinMovement).GetField("attackLocked", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    var pauseField = typeof(HsinMovement).GetField("attackMovePauseRemaining", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    atkLockField?.SetValue(atkMov, false);
                    pauseField?.SetValue(atkMov, 0f);

                    spell2Field?.SetValue(combat, true);
                    atkHL.EvaluateStep(0f);
                    Assert.AreEqual(0f, atkHL.TargetStateWeight, 0.001f, "Spell2 casting must disable head look-at");

                    spell2Field?.SetValue(combat, false);
                    spell3Field?.SetValue(combat, true);
                    atkHL.EvaluateStep(0f);
                    Assert.AreEqual(0f, atkHL.TargetStateWeight, 0.001f, "Spell3 casting must disable head look-at");
                    spell3Field?.SetValue(combat, false);
                }

                // 6. Fox Form (Spell1): disabled (0.0)
                atkMov.isFoxForm = true;
                atkHL.EvaluateStep(0f);
                Assert.AreEqual(0f, atkHL.TargetStateWeight, 0.001f, "Spell1/FoxForm must disable head look-at");

                sb?.AppendLine($"  State weights verified at +60° camera: Idle={idleYaw:F1}° (w={idleHL.TargetStateWeight:F2}), Walk={walkYaw:F1}° (w={walkHL.TargetStateWeight:F2}), Run={runYaw:F1}° (w={runHL.TargetStateWeight:F2}), Attack/Spell=0.0°.");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifySlowTurnWhenStoppingMovement(StringBuilder sb)
        {
            var cleanup = new List<GameObject>();
            try
            {
                GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out var headLook, out var movement);
                AnimationClip idle = LoadClip(IdleFbxPath);
                Transform cam = CreateDummyCamera("TestCamStopMove", Vector3.zero, Vector3.zero, cleanup);
                headLook.cameraTransform = cam;

                Vector3 pivot = hsin.transform.position + new Vector3(0f, 1.45f, 0f);
                Vector3 dir70 = Quaternion.AngleAxis(70f, Vector3.up) * Vector3.forward;
                cam.position = pivot + dir70 * 3.5f;
                cam.rotation = Quaternion.LookRotation(-dir70, Vector3.up);

                var gaitField = typeof(HsinMovement).GetField("gait", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.IsNotNull(gaitField);

                // Start settled in Run state (w = 0.35, head yaw ~ 24.5°)
                idle.SampleAnimation(hsin, 0f);
                gaitField.SetValue(movement, HsinMovement.Gait.Run);
                headLook.EvaluateStep(0f);
                ExtractYawPitch(hsin.transform, headLook.HeadWorldForward, out float startYaw, out _);

                // Stop moving -> Idle (target w = 1.0, target head yaw = +70°)
                gaitField.SetValue(movement, HsinMovement.Gait.Idle);

                float dt = 1f / 60f;
                float prevYaw = startYaw;
                float maxStepDeg = 0f;
                float yawAtQuarterSec = 0f;
                float finalYaw = startYaw;

                for (int i = 1; i <= 180; i++) // 3 seconds at 60 FPS
                {
                    idle.SampleAnimation(hsin, 0f);
                    headLook.EvaluateStep(dt);

                    ExtractYawPitch(hsin.transform, headLook.HeadWorldForward, out float curYaw, out _);
                    float step = Mathf.Abs(curYaw - prevYaw);
                    maxStepDeg = Mathf.Max(maxStepDeg, step);
                    prevYaw = curYaw;
                    finalYaw = curYaw;

                    if (i == 15) // 0.25s
                        yawAtQuarterSec = curYaw;
                }

                Assert.LessOrEqual(maxStepDeg, 1.8f, $"Head turned too fast when stopping movement ({maxStepDeg:F2}°/frame; expected <= 1.8°/frame)");
                Assert.Less(yawAtQuarterSec, 48f, $"Head snapped too far in first 0.25s after stopping (yaw={yawAtQuarterSec:F1}°, start={startYaw:F1}°)");
                Assert.AreEqual(70f, finalYaw, 1.5f, $"Head should smoothly settle at +70° after stopping (got {finalYaw:F2}°)");

                sb?.AppendLine($"  Stop movement (Run -> Idle at +70°): start={startYaw:F1}°, yaw@0.25s={yawAtQuarterSec:F1}°, maxStep={maxStepDeg:F2}°/frame (~{maxStepDeg * 60f:F0}°/s), final={finalYaw:F1}°.");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifySlowTurnWhenEndingAction(StringBuilder sb)
        {
            var cleanup = new List<GameObject>();
            try
            {
                GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out var headLook, out var movement);
                AnimationClip idle = LoadClip(IdleFbxPath);
                Transform cam = CreateDummyCamera("TestCamEndAction", Vector3.zero, Vector3.zero, cleanup);
                headLook.cameraTransform = cam;

                Vector3 pivot = hsin.transform.position + new Vector3(0f, 1.45f, 0f);
                Vector3 dir70 = Quaternion.AngleAxis(70f, Vector3.up) * Vector3.forward;
                cam.position = pivot + dir70 * 3.5f;
                cam.rotation = Quaternion.LookRotation(-dir70, Vector3.up);

                // During Attack: head look-at is fully off (masterWeight = 0)
                idle.SampleAnimation(hsin, 0f);
                movement.ForceBeginAttackLockForTest();
                headLook.EvaluateStep(0f);
                Assert.AreEqual(0f, headLook.MasterWeight, 0.001f);
                ExtractYawPitch(hsin.transform, headLook.HeadWorldForward, out float startYaw, out _);

                // End Attack -> return to Idle
                var atkLockField = typeof(HsinMovement).GetField("attackLocked", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var pauseField = typeof(HsinMovement).GetField("attackMovePauseRemaining", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                atkLockField?.SetValue(movement, false);
                pauseField?.SetValue(movement, 0f);

                float dt = 1f / 60f;
                float prevYaw = startYaw;
                float maxStepDeg = 0f;
                float yawAtQuarterSec = 0f;
                float finalYaw = startYaw;

                for (int i = 1; i <= 180; i++) // 3 seconds at 60 FPS
                {
                    idle.SampleAnimation(hsin, 0f);
                    headLook.EvaluateStep(dt);

                    ExtractYawPitch(hsin.transform, headLook.HeadWorldForward, out float curYaw, out _);
                    float step = Mathf.Abs(curYaw - prevYaw);
                    maxStepDeg = Mathf.Max(maxStepDeg, step);
                    prevYaw = curYaw;
                    finalYaw = curYaw;

                    if (i == 15) // 0.25s
                        yawAtQuarterSec = curYaw;
                }

                Assert.LessOrEqual(maxStepDeg, 2.0f, $"Head turned too fast after ending attack ({maxStepDeg:F2}°/frame; expected <= 2.0°/frame)");
                Assert.Less(yawAtQuarterSec, 35f, $"Head snapped too far in first 0.25s after ending attack (yaw={yawAtQuarterSec:F1}°)");
                Assert.AreEqual(70f, finalYaw, 1.5f, $"Head should smoothly settle at +70° after action ends (got {finalYaw:F2}°)");

                sb?.AppendLine($"  End action (Attack -> Idle at +70°): start={startYaw:F1}°, yaw@0.25s={yawAtQuarterSec:F1}°, maxStep={maxStepDeg:F2}°/frame (~{maxStepDeg * 60f:F0}°/s), final={finalYaw:F1}°.");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifySmoothFrontBackCrossingAndLocomotion(StringBuilder sb)
        {
            var cleanup = new List<GameObject>();
            try
            {
                GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out var headLook, out _);
                Transform cam = CreateDummyCamera("TestCamOrbit", Vector3.zero, Vector3.zero, cleanup);
                headLook.cameraTransform = cam;

                AnimationClip[] clips = { LoadClip(IdleFbxPath), LoadClip(WalkFbxPath), LoadClip(RunFbxPath) };
                float dt = 1f / 60f;
                float maxFrameStepDeg = 0f;
                float maxAbsYawObserved = 0f;
                float maxUpPitchObserved = -999f;
                float minDownPitchObserved = 999f;

                foreach (var clip in clips)
                {
                    headLook.ResetRuntimeState();
                    Vector3 prevHeadFwd = Vector3.zero;
                    bool hasPrev = false;

                    // Full 360-degree camera orbit over 180 frames (3 seconds)
                    for (int i = 0; i < 180; i++)
                    {
                        float t = (i * dt) % Mathf.Max(0.05f, clip.length);
                        clip.SampleAnimation(hsin, t);

                        float orbitAngle = i * 2f; // 0 -> 358 deg
                        float elev = 35f * Mathf.Sin(i * 0.09f); // sweeps above +20° and below -10°
                        Vector3 pivot = hsin.transform.position + new Vector3(0f, 1.35f, 0f);
                        Vector3 dirFromTarget = Quaternion.AngleAxis(orbitAngle, Vector3.up) * Quaternion.AngleAxis(-elev, Vector3.right) * Vector3.forward;
                        cam.position = pivot + dirFromTarget.normalized * 3.5f;
                        cam.rotation = Quaternion.LookRotation((pivot - cam.position).normalized, Vector3.up);

                        headLook.EvaluateStep(dt);

                        Vector3 headFwd = headLook.HeadWorldForward;
                        Assert.IsFalse(float.IsNaN(headFwd.x) || float.IsNaN(headFwd.y) || float.IsNaN(headFwd.z), "NaN in HeadWorldForward");

                        // Never spin backward behind character!
                        Assert.Greater(Vector3.Dot(headFwd, hsin.transform.forward), -0.05f,
                            $"Head spun backward during {clip.name} at orbit={orbitAngle}°!");

                        ExtractYawPitch(hsin.transform, headFwd, out float actualYaw, out float actualPitch);
                        maxAbsYawObserved = Mathf.Max(maxAbsYawObserved, Mathf.Abs(actualYaw));
                        maxUpPitchObserved = Mathf.Max(maxUpPitchObserved, actualPitch);
                        minDownPitchObserved = Mathf.Min(minDownPitchObserved, actualPitch);

                        Assert.LessOrEqual(Mathf.Abs(headLook.CurrentYaw), 70.05f, $"CurrentYaw exceeded 70°: {headLook.CurrentYaw:F2}");
                        Assert.LessOrEqual(headLook.CurrentPitch, 20.05f, $"CurrentPitch exceeded +20°: {headLook.CurrentPitch:F2}");
                        Assert.GreaterOrEqual(headLook.CurrentPitch, -10.05f, $"CurrentPitch exceeded -10°: {headLook.CurrentPitch:F2}");

                        if (hasPrev && i > 2)
                        {
                            float step = Vector3.Angle(prevHeadFwd, headFwd);
                            maxFrameStepDeg = Mathf.Max(maxFrameStepDeg, step);
                            Assert.Less(step, 6f, $"Abrupt head pop ({step:F2}°/frame) during {clip.name} at orbit={orbitAngle}°");
                        }
                        prevHeadFwd = headFwd;
                        hasPrev = true;
                    }
                }

                sb?.AppendLine($"  360° orbit across Idle/Walk/Run: maxStep={maxFrameStepDeg:F2}°/frame, max|Yaw|={maxAbsYawObserved:F2}°, pitch=[{minDownPitchObserved:F2}°, {maxUpPitchObserved:F2}°].");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifySuspendAndFoxFormBlendOut(StringBuilder sb)
        {
            var cleanup = new List<GameObject>();
            try
            {
                GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out var headLook, out var movement);
                AnimationClip idle = LoadClip(IdleFbxPath);
                Transform cam = CreateDummyCamera("TestCamSuspend", new Vector3(2.5f, 1.5f, 2.5f), new Vector3(0f, 1.4f, 0f), cleanup);
                headLook.cameraTransform = cam;

                idle.SampleAnimation(hsin, 0f);
                Quaternion pureAnimHeadRot = headLook.headBone.rotation;

                headLook.EvaluateStep(0f);
                Assert.Greater(Quaternion.Angle(pureAnimHeadRot, headLook.headBone.rotation), 20f, "Head should turn toward front-right camera before suspend");

                movement.isFoxForm = true;
                float dt = 1f / 60f;
                for (int i = 0; i < 30; i++)
                {
                    idle.SampleAnimation(hsin, 0f);
                    headLook.EvaluateStep(dt);
                }

                Assert.Less(headLook.MasterWeight, 0.001f, "MasterWeight should blend to 0 during FoxForm");
                Assert.Less(Quaternion.Angle(pureAnimHeadRot, headLook.headBone.rotation), 0.1f, "Head should return to pure animation pose when suspended");

                sb?.AppendLine("  Verified smooth blend-out during FoxForm/suspend back to exact animation pose.");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        private static void VerifyThirdPersonOrbitCameraIntegration(StringBuilder sb)
        {
            var cleanup = new List<GameObject>();
            try
            {
                GameObject hsin = SpawnHsin(Vector3.zero, Quaternion.identity, cleanup, out var headLook, out _);
                AnimationClip idle = LoadClip(IdleFbxPath);

                var camGo = new GameObject("TestOrbitCamera");
                camGo.hideFlags = HideFlags.DontSave;
                cleanup.Add(camGo);
                camGo.AddComponent<Camera>();
                var orbit = camGo.AddComponent<ThirdPersonOrbitCamera>();
                orbit.target = hsin.transform;
                orbit.enableCollision = false;
                orbit.lockCursor = false;
                orbit.distance = 3.5f;

                headLook.cameraTransform = camGo.transform;

                // 1. Orbit yaw=45°, pitch=90° -> camera is in front-right (+45°), head should look at camera (+45° right)
                idle.SampleAnimation(hsin, 0f);
                orbit.SetRotationInstant(45f, 90f);
                headLook.ResetRuntimeState();
                headLook.EvaluateStep(0f);
                Assert.IsTrue(headLook.IsCameraInFrontHemisphere, "Orbit yaw=45° should be in front hemisphere");
                ExtractYawPitch(hsin.transform, headLook.HeadWorldForward, out float frontYaw, out _);
                Assert.AreEqual(45f, frontYaw, 2.0f, $"Expected ~+45° head yaw at front-right orbit, got {frontYaw:F2}°");

                // 2. Orbit yaw=135°, pitch=90° -> camera is in back-right (135°), looking toward front-left (-45°)!
                // Head should follow camera.forward (-45° left)!
                idle.SampleAnimation(hsin, 0f);
                orbit.SetRotationInstant(135f, 90f);
                headLook.ResetRuntimeState();
                headLook.EvaluateStep(0f);
                Assert.IsFalse(headLook.IsCameraInFrontHemisphere, "Orbit yaw=135° should be in rear hemisphere");
                ExtractYawPitch(hsin.transform, headLook.HeadWorldForward, out float backYaw, out _);
                Assert.AreEqual(-45f, backYaw, 2.0f, $"Expected ~-45° head yaw following camera forward at back-right orbit, got {backYaw:F2}°");

                // 3. Orbit yaw=180°, pitch=90° -> camera directly behind, looking straight forward (0°)
                idle.SampleAnimation(hsin, 0f);
                orbit.SetRotationInstant(180f, 90f);
                headLook.ResetRuntimeState();
                headLook.EvaluateStep(0f);
                Assert.IsFalse(headLook.IsCameraInFrontHemisphere, "Orbit yaw=180° should be in rear hemisphere");
                ExtractYawPitch(hsin.transform, headLook.HeadWorldForward, out float straightYaw, out _);
                Assert.AreEqual(0f, straightYaw, 1.5f, $"Expected ~0° head yaw when camera directly behind, got {straightYaw:F2}°");

                sb?.AppendLine($"  ThirdPersonOrbitCamera integration: front-45°->{frontYaw:F1}°, back-135°->{backYaw:F1}°, back-180°->{straightYaw:F1}°.");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }
    }
}
