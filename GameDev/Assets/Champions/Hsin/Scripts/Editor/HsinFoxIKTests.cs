using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Hsin.Tests.Editor
{
    /// <summary>
    /// Verification suite for HsinFoxFootIK (lower-limb IK) and HsinFoxHeadLookIK.
    /// Runnable via Unity Test Runner (EditMode) or via flag file / menu item:
    /// Tools/Hsin/Run Fox IK Verification.
    /// </summary>
    [InitializeOnLoad]
    public static class HsinFoxIKVerificationRunner
    {
        private const string FlagPath = "Temp/run_hsin_fox_ik_verify.flag";
        private const string LogPath = "Logs/HsinFoxIKVerification.log";
        private static bool _hasRun;

        static HsinFoxIKVerificationRunner()
        {
            EditorApplication.delayCall += TryRunFromFlag;
        }

        private static void TryRunFromFlag()
        {
            if (_hasRun || !File.Exists(FlagPath))
                return;

            _hasRun = true;
            try
            {
                File.Delete(FlagPath);
            }
            catch
            {
                // Ignore transient file lock; run once per domain reload.
            }

            RunAllChecksToLog();
        }

        [MenuItem("Tools/Hsin/Run Fox IK Verification")]
        public static void RunMenu()
        {
            RunAllChecksToLog();
        }

        public static void RunAllChecksToLog()
        {
            HsinFoxAnimatorBuilder.BuildMenu();

            var sb = new StringBuilder();
            sb.AppendLine($"=== HsinFox IK Verification ({DateTime.Now:yyyy-MM-dd HH:mm:ss}) ===");

            int passed = 0;
            int failed = 0;

            void RunCase(string name, Action<StringBuilder> body)
            {
                try
                {
                    body(sb);
                    passed++;
                    sb.AppendLine($"[PASS] {name}");
                }
                catch (Exception ex)
                {
                    failed++;
                    sb.AppendLine($"[FAIL] {name}: {ex}");
                }
            }

            RunCase(nameof(HsinFoxIKTests.VerifyFoxPrefabAndRigResolution), HsinFoxIKTests.VerifyFoxPrefabAndRigResolution);
            RunCase(nameof(HsinFoxIKTests.VerifyUpperBodyAndUpperJointsUntouched), HsinFoxIKTests.VerifyUpperBodyAndUpperJointsUntouched);
            RunCase(nameof(HsinFoxIKTests.VerifyElevatedStepAndPoleDirections), HsinFoxIKTests.VerifyElevatedStepAndPoleDirections);
            RunCase(nameof(HsinFoxIKTests.VerifySlopedTerrainAdaptationWithoutBodyDrop), HsinFoxIKTests.VerifySlopedTerrainAdaptationWithoutBodyDrop);
            RunCase(nameof(HsinFoxIKTests.VerifyUnevenLateralStepAdaptation), HsinFoxIKTests.VerifyUnevenLateralStepAdaptation);
            RunCase(nameof(HsinFoxIKTests.VerifyWalkAntiSlideAndContinuity), HsinFoxIKTests.VerifyWalkAntiSlideAndContinuity);
            RunCase(nameof(HsinFoxIKTests.VerifySuspendAndParentControllerIgnore), HsinFoxIKTests.VerifySuspendAndParentControllerIgnore);
            RunCase(nameof(HsinFoxIKTests.VerifyHeadLookHemispheresClampingAndDistribution), HsinFoxIKTests.VerifyHeadLookHemispheresClampingAndDistribution);
            RunCase(nameof(HsinFoxIKTests.VerifyHeadLookStateScaling), HsinFoxIKTests.VerifyHeadLookStateScaling);
            RunCase(nameof(HsinFoxIKTests.VerifyWalkReducedJointFlexion), HsinFoxIKTests.VerifyWalkReducedJointFlexion);
            RunCase(nameof(HsinFoxIKTests.VerifySkinWidthAndDownhillSlopeReach), HsinFoxIKTests.VerifySkinWidthAndDownhillSlopeReach);

            sb.AppendLine($"Summary: {passed} passed, {failed} failed.");

            try
            {
                string dir = Path.GetDirectoryName(LogPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(LogPath, sb.ToString());
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[HsinFoxIKTests] Could not write log {LogPath}: {ex.Message}");
            }

            if (failed > 0)
                Debug.LogError(sb.ToString());
            else
                Debug.Log(sb.ToString());
        }
    }

    public class HsinFoxIKTests
    {
        private const string FoxPrefabPath = HsinFoxAnimatorBuilder.FoxPrefabPath;
        private const string IdleFbxPath = "Assets/Champions/Hsin/Animations/Fox/Idle.fbx";
        private const string WalkFbxPath = "Assets/Champions/Hsin/Animations/Fox/Walk.fbx";
        private const string RunFbxPath = "Assets/Champions/Hsin/Animations/Fox/Run.fbx";

        [Test]
        public void Test_01_PrefabAndRigResolution() => VerifyFoxPrefabAndRigResolution(null);

        [Test]
        public void Test_02_UpperBodyAndUpperJointsUntouched() => VerifyUpperBodyAndUpperJointsUntouched(null);

        [Test]
        public void Test_03_ElevatedStepAndPoleDirections() => VerifyElevatedStepAndPoleDirections(null);

        [Test]
        public void Test_04_SlopedTerrainAdaptationWithoutBodyDrop() => VerifySlopedTerrainAdaptationWithoutBodyDrop(null);

        [Test]
        public void Test_05_UnevenLateralStepAdaptation() => VerifyUnevenLateralStepAdaptation(null);

        [Test]
        public void Test_06_WalkAntiSlideAndContinuity() => VerifyWalkAntiSlideAndContinuity(null);

        [Test]
        public void Test_07_SuspendAndParentControllerIgnore() => VerifySuspendAndParentControllerIgnore(null);

        [Test]
        public void Test_08_HeadLookHemispheresClampingAndDistribution() => VerifyHeadLookHemispheresClampingAndDistribution(null);

        [Test]
        public void Test_09_HeadLookStateScaling() => VerifyHeadLookStateScaling(null);

        [Test]
        public void Test_10_WalkReducedJointFlexion() => VerifyWalkReducedJointFlexion(null);

        [Test]
        public void Test_11_SkinWidthAndDownhillSlopeReach() => VerifySkinWidthAndDownhillSlopeReach(null);

        private static GameObject SpawnFox(
            Vector3 position,
            Quaternion rotation,
            List<GameObject> cleanup,
            out HsinFoxFootIK footIK,
            out HsinFoxHeadLookIK headIK)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FoxPrefabPath);
            Assert.IsNotNull(prefab, $"Missing fox prefab at {FoxPrefabPath}");

            GameObject instance = UnityEngine.Object.Instantiate(prefab, position, rotation);
            instance.hideFlags = HideFlags.DontSave;
            cleanup.Add(instance);

            footIK = instance.GetComponent<HsinFoxFootIK>();
            if (footIK == null) footIK = instance.AddComponent<HsinFoxFootIK>();
            footIK.Initialize();
            footIK.ResetRuntimeBlending();

            headIK = instance.GetComponent<HsinFoxHeadLookIK>();
            if (headIK == null) headIK = instance.AddComponent<HsinFoxHeadLookIK>();
            headIK.Initialize();
            headIK.ResetRuntimeState();

            return instance;
        }

        private static GameObject CreateBoxGround(string name, Vector3 center, Vector3 size, Quaternion rot, List<GameObject> cleanup)
        {
            var go = new GameObject(name);
            go.hideFlags = HideFlags.DontSave;
            go.layer = 0;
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

        private static Transform FindBone(GameObject root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == name) return t;
            }
            Assert.Fail($"Bone not found: {name}");
            return null;
        }

        private static float GetSoleY(HsinFoxFootIK ik, HsinFoxFootIK.LegId leg)
        {
            bool isFront = leg == HsinFoxFootIK.LegId.FrontLeft || leg == HsinFoxFootIK.LegId.FrontRight;
            float offset = isFront ? ik.frontToeToGroundOffset : ik.hindToeToGroundOffset;
            return ik.GetPawBone(leg).position.y - offset;
        }

        private static float GetJointForwardBend(HsinFoxFootIK ik, HsinFoxFootIK.LegId leg, Vector3 forward)
        {
            Vector3 upper = ik.GetUpperBone(leg).position;
            Vector3 mid = ik.GetMidBone(leg).position;
            Vector3 paw = ik.GetPawBone(leg).position;
            Vector3 chordMid = 0.5f * (upper + paw);
            return Vector3.Dot(mid - chordMid, forward);
        }

        public static void VerifyFoxPrefabAndRigResolution(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FoxPrefabPath);
                Assert.IsNotNull(prefab, $"Missing prefab: {FoxPrefabPath}");
                Assert.IsNotNull(prefab.GetComponent<HsinFoxFootIK>(), "Hsin-Fox.prefab missing HsinFoxFootIK component");
                Assert.IsNotNull(prefab.GetComponent<HsinFoxHeadLookIK>(), "Hsin-Fox.prefab missing HsinFoxHeadLookIK component");

                SpawnFox(Vector3.zero, Quaternion.identity, cleanup, out HsinFoxFootIK footIK, out HsinFoxHeadLookIK headIK);

                Assert.IsTrue(footIK.IsRigResolved, "HsinFoxFootIK rig did not resolve");
                Assert.AreEqual("shin.L", footIK.GetUpperBone(HsinFoxFootIK.LegId.HindLeft).name);
                Assert.AreEqual("foot.L", footIK.GetMidBone(HsinFoxFootIK.LegId.HindLeft).name);
                Assert.AreEqual("toe.L", footIK.GetPawBone(HsinFoxFootIK.LegId.HindLeft).name);
                Assert.AreEqual("shin.R", footIK.GetUpperBone(HsinFoxFootIK.LegId.HindRight).name);
                Assert.AreEqual("front_shin.L", footIK.GetUpperBone(HsinFoxFootIK.LegId.FrontLeft).name);
                Assert.AreEqual("front_foot.L", footIK.GetMidBone(HsinFoxFootIK.LegId.FrontLeft).name);
                Assert.AreEqual("front_toe.L", footIK.GetPawBone(HsinFoxFootIK.LegId.FrontLeft).name);
                Assert.AreEqual("front_shin.R", footIK.GetUpperBone(HsinFoxFootIK.LegId.FrontRight).name);

                Assert.IsTrue(headIK.IsRigResolved, "HsinFoxHeadLookIK rig did not resolve");
                Assert.AreEqual("spine.009", headIK.neckLowerBone.name);
                Assert.AreEqual("spine.010", headIK.neckUpperBone.name);
                Assert.AreEqual("spine.011", headIK.headBone.name);

                log?.AppendLine("  Resolved lower leg chains (shin->foot->toe, front_shin->front_foot->front_toe) & neck/head chain.");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        public static void VerifyUpperBodyAndUpperJointsUntouched(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                // Under Hsin's CharacterController (skinWidth=0.08m), foxModelInstance settles rigidly onto ground
                // while spine.004, thigh.{L,R}, and front_thigh.{L,R} stay 100% untouched.
                CreateBoxGround("FoxGround_FlatHover", new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f), Quaternion.identity, cleanup);

                var parentGo = new GameObject("MockHsinSkinParent");
                parentGo.hideFlags = HideFlags.DontSave;
                parentGo.transform.position = new Vector3(0f, 0.08f, 0f);
                cleanup.Add(parentGo);
                var cc = parentGo.AddComponent<CharacterController>();
                cc.center = new Vector3(0f, 0.85f, 0f);
                cc.height = 1.7f;
                cc.radius = 0.35f;
                cc.skinWidth = 0.08f;

                GameObject fox = SpawnFox(Vector3.zero, Quaternion.identity, cleanup, out HsinFoxFootIK ik, out _);
                fox.transform.SetParent(parentGo.transform, false);
                ik.Initialize();
                Physics.SyncTransforms();

                AnimationClip idle = LoadClip(IdleFbxPath);

                Transform spine4 = FindBone(fox, "spine.004");
                Transform thighL = FindBone(fox, "thigh.L");
                Transform thighR = FindBone(fox, "thigh.R");
                Transform frontThighL = FindBone(fox, "front_thigh.L");
                Transform frontThighR = FindBone(fox, "front_thigh.R");

                for (int i = 0; i < 30; i++)
                {
                    idle.SampleAnimation(fox, 0.1f);
                    Vector3 expSpineLocalPos = spine4.localPosition;
                    Quaternion expSpineRot = spine4.rotation;
                    Quaternion expThighL = thighL.rotation;
                    Quaternion expThighR = thighR.rotation;
                    Quaternion expFrontL = frontThighL.rotation;
                    Quaternion expFrontR = frontThighR.rotation;

                    ik.EvaluateStep(1f / 60f);

                    Assert.Less(Vector3.Distance(spine4.localPosition, expSpineLocalPos), 1e-5f, "spine.004 localPosition was altered");
                    Assert.Less(Quaternion.Angle(spine4.rotation, expSpineRot), 0.001f, "spine.004 rotation was altered");
                    Assert.Less(Quaternion.Angle(thighL.rotation, expThighL), 0.001f, "thigh.L was altered on flat ground");
                    Assert.Less(Quaternion.Angle(thighR.rotation, expThighR), 0.001f, "thigh.R was altered on flat ground");
                    Assert.Less(Quaternion.Angle(frontThighL.rotation, expFrontL), 0.001f, "front_thigh.L was altered on flat ground");
                    Assert.Less(Quaternion.Angle(frontThighR.rotation, expFrontR), 0.001f, "front_thigh.R was altered on flat ground");
                }

                Assert.Greater(ik.MasterWeight, 0.99f);
                Assert.Less(Mathf.Abs(ik.AppliedRootOffsetY - (-0.08f)), 0.01f, $"Expected rigid root settle ~ -0.08m, got {ik.AppliedRootOffsetY}");
                for (int l = 0; l < HsinFoxFootIK.LegCount; l++)
                {
                    var leg = (HsinFoxFootIK.LegId)l;
                    float soleY = GetSoleY(ik, leg);
                    Assert.Less(Mathf.Abs(soleY - ik.footHeightOffset), 0.015f, $"{leg} still floating at soleY={soleY}");
                }

                log?.AppendLine($"  skinWidth=0.08m settled rigidly (rootOffsetY={ik.AppliedRootOffsetY:F4}), spine.004/thigh/front_thigh untouched, 0 float.");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        public static void VerifyElevatedStepAndPoleDirections(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                // Step ground up +0.05m so all four lower leg chains actively flex onto terrain without lowering torso.
                CreateBoxGround("FoxGround_StepUp5cm", new Vector3(0f, 0.05f - 0.5f, 0f), new Vector3(20f, 1f, 20f), Quaternion.identity, cleanup);
                GameObject fox = SpawnFox(Vector3.zero, Quaternion.identity, cleanup, out HsinFoxFootIK ik, out _);
                AnimationClip idle = LoadClip(IdleFbxPath);

                for (int i = 0; i < 40; i++)
                {
                    idle.SampleAnimation(fox, 0.1f);
                    ik.EvaluateStep(1f / 60f);
                }

                float expectedY = 0.05f + ik.footHeightOffset;
                for (int l = 0; l < HsinFoxFootIK.LegCount; l++)
                {
                    var leg = (HsinFoxFootIK.LegId)l;
                    Assert.IsTrue(ik.HasGroundHit(leg), $"{leg} missed +5cm step");
                    float soleY = GetSoleY(ik, leg);
                    Assert.Less(Mathf.Abs(soleY - expectedY), 0.015f, $"{leg} soleY expected near {expectedY}, got {soleY}");
                }

                float hlBend = GetJointForwardBend(ik, HsinFoxFootIK.LegId.HindLeft, Vector3.forward);
                float hrBend = GetJointForwardBend(ik, HsinFoxFootIK.LegId.HindRight, Vector3.forward);
                float flBend = GetJointForwardBend(ik, HsinFoxFootIK.LegId.FrontLeft, Vector3.forward);
                float frBend = GetJointForwardBend(ik, HsinFoxFootIK.LegId.FrontRight, Vector3.forward);

                Assert.Less(hlBend, -0.01f, $"HindLeft hock should bend backward: {hlBend}");
                Assert.Less(hrBend, -0.01f, $"HindRight hock should bend backward: {hrBend}");
                Assert.GreaterOrEqual(flBend, -0.002f, $"FrontLeft carpus bent backward unexpectedly: {flBend}");
                Assert.GreaterOrEqual(frBend, -0.002f, $"FrontRight carpus bent backward unexpectedly: {frBend}");

                log?.AppendLine($"  +5cm step adaptation: hindHockZ=({hlBend:F4}, {hrBend:F4}), frontCarpusZ=({flBend:F4}, {frBend:F4}).");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        public static void VerifySlopedTerrainAdaptationWithoutBodyDrop(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                // 10-degree uphill ramp aligned through origin (easily reachable by lower leg chains with zero body drop).
                Quaternion rampRot = Quaternion.Euler(-10f, 0f, 0f);
                CreateBoxGround("FoxGround_Ramp10", rampRot * new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f), rampRot, cleanup);

                GameObject fox = SpawnFox(Vector3.zero, Quaternion.identity, cleanup, out HsinFoxFootIK ik, out _);
                AnimationClip idle = LoadClip(IdleFbxPath);
                Transform spine4 = FindBone(fox, "spine.004");

                for (int i = 0; i < 45; i++)
                {
                    idle.SampleAnimation(fox, 0.10f);
                    Vector3 expSpine = spine4.position;
                    ik.EvaluateStep(1f / 60f);
                    Assert.Less(Vector3.Distance(spine4.position, expSpine), 1e-5f, "Body lowered on slope");
                }

                float tanSlope = Mathf.Tan(10f * Mathf.Deg2Rad);
                for (int l = 0; l < HsinFoxFootIK.LegCount; l++)
                {
                    var leg = (HsinFoxFootIK.LegId)l;
                    Assert.IsTrue(ik.HasGroundHit(leg), $"{leg} missed 10deg ramp");
                    float slopeAngle = Vector3.Angle(Vector3.up, ik.GetGroundNormal(leg));
                    Assert.That(slopeAngle, Is.InRange(6f, 14f), $"{leg} slope normal angle unexpected: {slopeAngle}");

                    Vector3 pawPos = ik.GetPawBone(leg).position;
                    float expectedSoleY = pawPos.z * tanSlope + ik.footHeightOffset;
                    float actualSoleY = GetSoleY(ik, leg);
                    Assert.Less(Mathf.Abs(actualSoleY - expectedSoleY), 0.025f, $"{leg} soleY {actualSoleY:F4} missed ramp {expectedSoleY:F4}");
                }

                float hlBend = GetJointForwardBend(ik, HsinFoxFootIK.LegId.HindLeft, Vector3.forward);
                float flBend = GetJointForwardBend(ik, HsinFoxFootIK.LegId.FrontLeft, Vector3.forward);
                Assert.Less(hlBend, -0.01f, $"Hind hock flipped on slope: {hlBend}");
                Assert.GreaterOrEqual(flBend, -0.002f, $"Front carpus flipped backward on slope: {flBend}");

                log?.AppendLine($"  Ramp 10deg (no body drop): hlHock={hlBend:F4}, flCarpus={flBend:F4}.");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        public static void VerifyUnevenLateralStepAdaptation(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                // Left side raised +0.06m, Right side flat at 0.00m. Lower legs adapt independently with zero body roll/drop.
                CreateBoxGround("FoxStep_LeftUp", new Vector3(-1.05f, 0.06f - 0.5f, 0f), new Vector3(2f, 1f, 6f), Quaternion.identity, cleanup);
                CreateBoxGround("FoxStep_RightFlat", new Vector3(1.05f, -0.5f, 0f), new Vector3(2f, 1f, 6f), Quaternion.identity, cleanup);

                GameObject fox = SpawnFox(Vector3.zero, Quaternion.identity, cleanup, out HsinFoxFootIK ik, out _);
                AnimationClip idle = LoadClip(IdleFbxPath);

                for (int i = 0; i < 60; i++)
                {
                    idle.SampleAnimation(fox, 0.1f);
                    ik.EvaluateStep(1f / 60f);
                }

                float hlSole = GetSoleY(ik, HsinFoxFootIK.LegId.HindLeft);
                float flSole = GetSoleY(ik, HsinFoxFootIK.LegId.FrontLeft);
                float hrSole = GetSoleY(ik, HsinFoxFootIK.LegId.HindRight);
                float frSole = GetSoleY(ik, HsinFoxFootIK.LegId.FrontRight);

                Assert.Less(Mathf.Abs(hlSole - (0.06f + ik.footHeightOffset)), 0.02f, $"HindLeft missed +0.06m step: {hlSole}");
                Assert.Less(Mathf.Abs(flSole - (0.06f + ik.footHeightOffset)), 0.02f, $"FrontLeft missed +0.06m step: {flSole}");
                Assert.Less(Mathf.Abs(hrSole - ik.footHeightOffset), 0.02f, $"HindRight missed flat 0m: {hrSole}");
                Assert.Less(Mathf.Abs(frSole - ik.footHeightOffset), 0.02f, $"FrontRight missed flat 0m: {frSole}");

                log?.AppendLine($"  Uneven +0.06/0.00 lateral: L=({hlSole:F3},{flSole:F3}), R=({hrSole:F3},{frSole:F3}).");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        public static void VerifyWalkAntiSlideAndContinuity(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                CreateBoxGround("FoxGround_Walk", new Vector3(0f, -0.5f, 5f), new Vector3(12f, 1f, 30f), Quaternion.identity, cleanup);
                GameObject fox = SpawnFox(Vector3.zero, Quaternion.identity, cleanup, out HsinFoxFootIK ik, out _);
                AnimationClip walk = LoadClip(WalkFbxPath);

                const float dt = 1f / 60f;
                const float walkSpeed = 1.0f;
                int plantedPinnedCount = 0;

                for (int frame = 0; frame < 60; frame++)
                {
                    fox.transform.position = new Vector3(0f, 0f, frame * dt * walkSpeed);
                    walk.SampleAnimation(fox, (frame * dt) % walk.length);
                    ik.EvaluateStep(dt);

                    for (int l = 0; l < HsinFoxFootIK.LegCount; l++)
                    {
                        var leg = (HsinFoxFootIK.LegId)l;
                        Vector3 p = ik.GetPawBone(leg).position;
                        Assert.IsFalse(float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z), $"NaN paw position on {leg}");
                        if (ik.IsLegPlanted(leg) && ik.GetPinBlend(leg) > 0.1f)
                            plantedPinnedCount++;
                    }
                }

                Assert.Greater(plantedPinnedCount, 10, "Walk anti-slide pinning never engaged during stance frames");
                log?.AppendLine($"  Walk anti-slide continuity verified (60 frames, pinnedLegSamples={plantedPinnedCount}).");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        public static void VerifySuspendAndParentControllerIgnore(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                CreateBoxGround("FoxGround_Suspend", new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f), Quaternion.identity, cleanup);

                var parentGo = new GameObject("MockHsinParent");
                parentGo.hideFlags = HideFlags.DontSave;
                cleanup.Add(parentGo);
                var cc = parentGo.AddComponent<CharacterController>();
                cc.center = new Vector3(0f, 0.9f, 0f);
                cc.height = 1.8f;
                cc.radius = 0.35f;

                GameObject fox = SpawnFox(Vector3.zero, Quaternion.identity, cleanup, out HsinFoxFootIK ik, out _);
                fox.transform.SetParent(parentGo.transform, false);
                parentGo.transform.position = new Vector3(0f, 0.05f, 0f);
                ik.Initialize();
                Physics.SyncTransforms();

                AnimationClip idle = LoadClip(IdleFbxPath);
                for (int i = 0; i < 30; i++)
                {
                    idle.SampleAnimation(fox, 0.1f);
                    ik.EvaluateStep(1f / 60f);
                }
                Assert.Greater(ik.MasterWeight, 0.95f);

                ik.suspend = true;
                for (int i = 0; i < 30; i++)
                {
                    idle.SampleAnimation(fox, 0.1f);
                    ik.EvaluateStep(1f / 60f);
                }

                Assert.Less(ik.MasterWeight, 0.01f, "Suspended fox foot IK did not blend out cleanly");
                log?.AppendLine("  Parent CharacterController ignore & suspend blend-out verified cleanly.");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        public static void VerifyHeadLookHemispheresClampingAndDistribution(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                GameObject fox = SpawnFox(Vector3.zero, Quaternion.identity, cleanup, out _, out HsinFoxHeadLookIK headIK);
                AnimationClip idle = LoadClip(IdleFbxPath);
                idle.SampleAnimation(fox, 0.1f);
                headIK.CalibrateHeadAxesFromCurrentPose();

                var camGo = new GameObject("TestFoxCam");
                camGo.hideFlags = HideFlags.DontSave;
                cleanup.Add(camGo);
                headIK.cameraTransform = camGo.transform;

                camGo.transform.position = new Vector3(3.0f, 1.0f, 2.5f);
                camGo.transform.LookAt(headIK.headBone.position);
                idle.SampleAnimation(fox, 0.1f);
                headIK.EvaluateStep(0f);

                Assert.IsTrue(headIK.IsCameraInFrontHemisphere, "Camera at +X,+Z should be in front hemisphere");
                Assert.Greater(headIK.LastAppliedTotalYaw, 20f, $"Head did not turn right toward front-right camera: {headIK.LastAppliedTotalYaw}");
                Assert.Greater(headIK.LastAppliedHeadYaw, headIK.LastAppliedUpperNeckYaw, "Head must carry larger yaw share than upper neck");
                Assert.Greater(headIK.LastAppliedUpperNeckYaw, headIK.LastAppliedLowerNeckYaw, "Upper neck must carry larger yaw share than lower neck");

                camGo.transform.position = new Vector3(-4.0f, 0.5f, 0.2f);
                camGo.transform.LookAt(headIK.headBone.position);
                idle.SampleAnimation(fox, 0.1f);
                headIK.EvaluateStep(0f);

                Assert.LessOrEqual(Mathf.Abs(headIK.CurrentYaw), headIK.maxYawAngle + 0.01f, "Head yaw exceeded maxYawAngle");

                camGo.transform.position = new Vector3(-1.5f, 1.2f, -3.5f);
                camGo.transform.rotation = Quaternion.Euler(5f, 25f, 0f);
                idle.SampleAnimation(fox, 0.1f);
                headIK.EvaluateStep(0f);

                Assert.IsFalse(headIK.IsCameraInFrontHemisphere, "Camera behind fox should be in rear hemisphere");
                Assert.Greater(headIK.CurrentYaw, 10f, "Rear camera facing +25deg should steer fox look right");

                log?.AppendLine($"  HeadLook front/rear hemispheres, clamping (maxYaw={headIK.maxYawAngle}), and 3-bone distribution verified.");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        public static void VerifyHeadLookStateScaling(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                GameObject fox = SpawnFox(Vector3.zero, Quaternion.identity, cleanup, out _, out HsinFoxHeadLookIK headIK);
                AnimationClip idle = LoadClip(IdleFbxPath);
                AnimationClip run = LoadClip(RunFbxPath);
                Assert.IsNotNull(run);

                float idleW = headIK.GetGaitLookWeight(HsinMovement.Gait.Idle);
                float walkW = headIK.GetGaitLookWeight(HsinMovement.Gait.Walk);
                float runW = headIK.GetGaitLookWeight(HsinMovement.Gait.Run);

                Assert.Greater(idleW, walkW, "Idle look weight must exceed Walk");
                Assert.Greater(walkW, runW, "Walk look weight must exceed Run");
                Assert.Greater(runW, 0.05f, "Run look weight should stay gently active");

                var camGo = new GameObject("StateCam");
                camGo.hideFlags = HideFlags.DontSave;
                cleanup.Add(camGo);
                camGo.transform.position = new Vector3(1.5f, 0.8f, 3.0f);
                headIK.cameraTransform = camGo.transform;

                idle.SampleAnimation(fox, 0.1f);
                headIK.suspend = true;
                headIK.EvaluateStep(0f);
                Assert.AreEqual(0f, headIK.MasterWeight, 0.001f, "Suspend should zero fox head look-at");

                log?.AppendLine($"  HeadLook gait scaling verified: Idle={idleW:F2}, Walk={walkW:F2}, Run={runW:F2}.");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        public static void VerifyWalkReducedJointFlexion(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                CreateBoxGround("FoxGround_WalkFlex", new Vector3(0f, -0.5f, 0f), new Vector3(12f, 1f, 12f), Quaternion.identity, cleanup);
                GameObject fox = SpawnFox(Vector3.zero, Quaternion.identity, cleanup, out HsinFoxFootIK ik, out _);
                AnimationClip walk = LoadClip(WalkFbxPath);
                Transform spine4 = FindBone(fox, "spine.004");
                Transform thighL = FindBone(fox, "thigh.L");
                Transform frontThighL = FindBone(fox, "front_thigh.L");

                const int steps = 25;
                float rawMinReach = float.MaxValue;
                float rawReachSum = 0f;
                int samples = 0;

                for (int s = 0; s < steps; s++)
                {
                    float t = (s / (float)steps) * walk.length;
                    walk.SampleAnimation(fox, t);
                    for (int l = 0; l < HsinFoxFootIK.LegCount; l++)
                    {
                        var leg = (HsinFoxFootIK.LegId)l;
                        Vector3 u = ik.GetUpperBone(leg).position;
                        Vector3 m = ik.GetMidBone(leg).position;
                        Vector3 p = ik.GetPawBone(leg).position;
                        float totalLen = Vector3.Distance(u, m) + Vector3.Distance(m, p);
                        float reach = Vector3.Distance(u, p) / Mathf.Max(0.01f, totalLen);
                        rawMinReach = Mathf.Min(rawMinReach, reach);
                        rawReachSum += reach;
                        samples++;
                    }
                }

                float rawAvgReach = rawReachSum / samples;

                ik.ResetRuntimeBlending();
                ik.walkWeightOverride = 1f;

                for (int warmup = 0; warmup < 20; warmup++)
                {
                    walk.SampleAnimation(fox, 0f);
                    ik.EvaluateStep(1f / 60f);
                }

                float ikMinReach = float.MaxValue;
                float ikReachSum = 0f;

                for (int s = 0; s < steps; s++)
                {
                    float t = (s / (float)steps) * walk.length;
                    walk.SampleAnimation(fox, t);
                    Vector3 expSpine = spine4.position;
                    Quaternion expThigh = thighL.rotation;
                    Quaternion expFrontThigh = frontThighL.rotation;

                    ik.EvaluateStep(1f / 60f);

                    Assert.Less(Vector3.Distance(spine4.position, expSpine), 1e-5f, "Walk IK modified spine.004");
                    Assert.Less(Quaternion.Angle(thighL.rotation, expThigh), 0.001f, "Walk IK modified thigh.L");
                    Assert.Less(Quaternion.Angle(frontThighL.rotation, expFrontThigh), 0.001f, "Walk IK modified front_thigh.L");

                    for (int l = 0; l < HsinFoxFootIK.LegCount; l++)
                    {
                        var leg = (HsinFoxFootIK.LegId)l;
                        Vector3 u = ik.GetUpperBone(leg).position;
                        Vector3 m = ik.GetMidBone(leg).position;
                        Vector3 p = ik.GetPawBone(leg).position;
                        float totalLen = Vector3.Distance(u, m) + Vector3.Distance(m, p);
                        float reach = Vector3.Distance(u, p) / Mathf.Max(0.01f, totalLen);
                        ikMinReach = Mathf.Min(ikMinReach, reach);
                        ikReachSum += reach;
                    }
                }

                float ikAvgReach = ikReachSum / samples;
                Assert.Greater(ik.WalkWeight, 0.99f, "WalkWeight did not converge to 1");
                Assert.GreaterOrEqual(ikMinReach, 0.89f, $"Lower-limb min extension too bent during Walk: {ikMinReach:F3}");
                Assert.GreaterOrEqual(ikAvgReach, rawAvgReach - 0.005f, $"Walk average lower-limb extension dropped: {ikAvgReach:F3} vs {rawAvgReach:F3}");

                log?.AppendLine($"  Walk lower-limb flexion verified (upper body untouched): rawMin={rawMinReach:F3}->ikMin={ikMinReach:F3}, rawAvg={rawAvgReach:F3}->ikAvg={ikAvgReach:F3}.");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        public static void VerifySkinWidthAndDownhillSlopeReach(StringBuilder log)
        {
            var cleanup = new List<GameObject>();
            try
            {
                // Mimic rocky shore downhill drop: hind ground at 0.00m, front ground -0.10m lower, parent hovering +0.08m.
                CreateBoxGround("FoxCliff_HindHigh", new Vector3(0f, -0.5f, -1.0f), new Vector3(6f, 1f, 2f), Quaternion.identity, cleanup);
                CreateBoxGround("FoxCliff_FrontLow", new Vector3(0f, -0.10f - 0.5f, 1.0f), new Vector3(6f, 1f, 2f), Quaternion.identity, cleanup);

                var parentGo = new GameObject("MockHsinCliffParent");
                parentGo.hideFlags = HideFlags.DontSave;
                parentGo.transform.position = new Vector3(0f, 0.08f, 0f);
                cleanup.Add(parentGo);
                var cc = parentGo.AddComponent<CharacterController>();
                cc.center = new Vector3(0f, 0.85f, 0f);
                cc.height = 1.7f;
                cc.radius = 0.35f;
                cc.skinWidth = 0.08f;

                GameObject fox = SpawnFox(Vector3.zero, Quaternion.identity, cleanup, out HsinFoxFootIK ik, out _);
                fox.transform.SetParent(parentGo.transform, false);
                ik.Initialize();
                Physics.SyncTransforms();

                AnimationClip idle = LoadClip(IdleFbxPath);
                Transform spine4 = FindBone(fox, "spine.004");

                for (int i = 0; i < 45; i++)
                {
                    idle.SampleAnimation(fox, 0.1f);
                    Vector3 expSpineLocalPos = spine4.localPosition;
                    Quaternion expSpineLocalRot = spine4.localRotation;
                    ik.EvaluateStep(1f / 60f);

                    Assert.Less(Vector3.Distance(spine4.localPosition, expSpineLocalPos), 1e-5f, "Downhill slope altered spine.004 localPosition");
                    Assert.Less(Quaternion.Angle(spine4.localRotation, expSpineLocalRot), 0.001f, "Downhill slope altered spine.004 localRotation");
                }

                float hlSole = GetSoleY(ik, HsinFoxFootIK.LegId.HindLeft);
                float hrSole = GetSoleY(ik, HsinFoxFootIK.LegId.HindRight);
                float flSole = GetSoleY(ik, HsinFoxFootIK.LegId.FrontLeft);
                float frSole = GetSoleY(ik, HsinFoxFootIK.LegId.FrontRight);

                Assert.Less(Mathf.Abs(hlSole - ik.footHeightOffset), 0.025f, $"HindLeft missed 0.00m rock: {hlSole}");
                Assert.Less(Mathf.Abs(hrSole - ik.footHeightOffset), 0.025f, $"HindRight missed 0.00m rock: {hrSole}");
                Assert.Less(Mathf.Abs(flSole - (-0.10f + ik.footHeightOffset)), 0.03f, $"FrontLeft floated over -0.10m rock: {flSole}");
                Assert.Less(Mathf.Abs(frSole - (-0.10f + ik.footHeightOffset)), 0.03f, $"FrontRight floated over -0.10m rock: {frSole}");

                log?.AppendLine($"  Downhill cliff (hind=0.00, front=-0.10, skin=0.08): rootY={ik.AppliedRootOffsetY:F3}, H=({hlSole:F3},{hrSole:F3}), F=({flSole:F3},{frSole:F3}).");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }
    }
}
