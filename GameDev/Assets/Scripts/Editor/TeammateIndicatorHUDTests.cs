using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.Entity.Player;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Game.EditorTests
{
    [InitializeOnLoad]
    [TestFixture]
    public static class TeammateIndicatorHUDTests
    {
        private const string FlagPath = "Temp/run_teammate_indicator_verify.flag";
        private const string LogPath = "Logs/TeammateIndicatorHUDVerification.log";

        static TeammateIndicatorHUDTests()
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

            try { File.Delete(FlagPath); } catch { }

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

        [MenuItem("Tools/HUD/Run Teammate Indicator Verification")]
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
                    sb.AppendLine($"[FAIL] {name}: {ex}");
                }
            }

            sb.AppendLine("=== TeammateIndicatorHUD Verification ===");
            sb.AppendLine($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

            RunCase(nameof(Test_PlayerEntityIsTeammateOfLogic), Test_PlayerEntityIsTeammateOfLogic);
            RunCase(nameof(Test_DisplaysOnlyAliveTeammatesNotLocalOrEnemies), Test_DisplaysOnlyAliveTeammatesNotLocalOrEnemies);
            RunCase(nameof(Test_DistanceUnderNameMatchesPlayerToTeammateDistance), Test_DistanceUnderNameMatchesPlayerToTeammateDistance);
            RunCase(nameof(Test_HidesBehindCameraAndDuringLoadingAndGameOver), Test_HidesBehindCameraAndDuringLoadingAndGameOver);
            RunCase(nameof(Test_RedTeamLocalPlayerDepthSortingAndCleanup), Test_RedTeamLocalPlayerDepthSortingAndCleanup);
            RunCase(nameof(Test_FoxFormLowersOverheadAnchor), Test_FoxFormLowersOverheadAnchor);

            sb.AppendLine($"Summary: {passed} passed, {failed} failed.");

            Directory.CreateDirectory(Path.GetDirectoryName(LogPath) ?? "Logs");
            File.WriteAllText(LogPath, sb.ToString());
            Debug.Log(sb.ToString());
        }

        [Test]
        public static void Test_PlayerEntityIsTeammateOfLogic()
        {
            var cleanup = new List<GameObject>();
            try
            {
                PlayerEntity blueLocal = CreateEntity("BlueLocal", 1, true, Vector3.zero, cleanup);
                PlayerEntity blueMate = CreateEntity("BlueMate", 1, false, new Vector3(5f, 0f, 5f), cleanup);
                PlayerEntity redEnemy = CreateEntity("RedEnemy", 2, false, new Vector3(5f, 0f, 10f), cleanup);
                PlayerEntity neutralA = CreateEntity("NeutralA", 0, false, new Vector3(1f, 0f, 1f), cleanup);
                PlayerEntity neutralB = CreateEntity("NeutralB", 0, false, new Vector3(2f, 0f, 2f), cleanup);

                Assert.IsTrue(blueLocal.IsTeammateOf(blueMate), "Same Blue team should be teammates.");
                Assert.IsTrue(blueMate.IsTeammateOf(blueLocal), "IsTeammateOf should be symmetric.");
                Assert.IsFalse(blueLocal.IsTeammateOf(blueLocal), "Entity must not be its own teammate.");
                Assert.IsFalse(blueLocal.IsTeammateOf(redEnemy), "Opposite team must not be teammate.");
                Assert.IsFalse(blueLocal.IsTeammateOf(null), "Null must not be teammate.");
                Assert.IsFalse(neutralA.IsTeammateOf(neutralB), "Unassigned teamId 0 must not be treated as teammates.");
            }
            finally
            {
                CleanupObjects(cleanup);
            }
        }

        [Test]
        public static void Test_DisplaysOnlyAliveTeammatesNotLocalOrEnemies()
        {
            var cleanup = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            try
            {
                MatchManager.SetMatchLoading(false);
                Camera cam = CreateCamera(new Vector3(0f, 2.5f, -8f), Vector3.forward, cleanup);
                TeammateIndicatorHUD hud = CreateHud(cam, cleanup);

                PlayerEntity local = CreateEntity("Người chơi 1", 1, true, Vector3.zero, cleanup);
                PlayerEntity mate1 = CreateEntity("Máy 1", 1, false, new Vector3(-3f, 0f, 15f), cleanup);
                PlayerEntity mate2 = CreateEntity("Đồng đội A", 1, false, new Vector3(4f, 0f, 22f), cleanup);
                PlayerEntity enemy = CreateEntity("Máy 2", 2, false, new Vector3(0f, 0f, 18f), cleanup);
                PlayerEntity neutral = CreateEntity("Trung lập", 0, false, new Vector3(2f, 0f, 12f), cleanup);

                hud.RefreshImmediate();

                Assert.IsFalse(hud.TryGetMarkerState(local, out _, out _, out _, out _, out _, out _), "Local player must not get a teammate marker.");
                Assert.IsFalse(hud.TryGetMarkerState(enemy, out _, out _, out _, out _, out _, out _), "Enemy must not get a teammate marker.");
                Assert.IsFalse(hud.TryGetMarkerState(neutral, out _, out _, out _, out _, out _, out _), "Neutral entity must not get a teammate marker.");

                Assert.IsTrue(hud.TryGetMarkerState(mate1, out bool mate1Vis, out string mate1Name, out _, out _, out _, out _));
                Assert.IsTrue(mate1Vis, "Alive Blue teammate 1 should be visible.");
                Assert.AreEqual("Máy 1", mate1Name);

                Assert.IsTrue(hud.TryGetMarkerState(mate2, out bool mate2Vis, out string mate2Name, out _, out _, out _, out _));
                Assert.IsTrue(mate2Vis, "Alive Blue teammate 2 should be visible.");
                Assert.AreEqual("Đồng đội A", mate2Name);

                // Khi đồng đội chết -> ẩn nhãn; khi hồi sinh -> hiện lại.
                mate1.SetHealth(0);
                hud.RefreshImmediate();
                Assert.IsFalse(hud.TryGetMarkerState(mate1, out bool deadVis, out _, out _, out _, out _, out _) && deadVis,
                    "Dead teammate marker must be hidden.");
                Assert.IsTrue(hud.TryGetMarkerState(mate2, out bool mate2StillVis, out _, out _, out _, out _, out _) && mate2StillVis,
                    "Other alive teammate must remain visible.");

                mate1.SetHealth(100, allowRevive: true);
                hud.RefreshImmediate();
                Assert.IsTrue(hud.TryGetMarkerState(mate1, out bool revivedVis, out string revivedName, out _, out _, out _, out _) && revivedVis,
                    "Revived teammate marker must reappear.");
                Assert.AreEqual("Máy 1", revivedName);
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                CleanupObjects(cleanup);
            }
        }

        [Test]
        public static void Test_DistanceUnderNameMatchesPlayerToTeammateDistance()
        {
            var cleanup = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            try
            {
                MatchManager.SetMatchLoading(false);
                // Camera đứng cách xa player 20m để chắc chắn khoảng cách tính từ PLAYER đến đồng đội, không phải từ camera.
                Camera cam = CreateCamera(new Vector3(0f, 3f, -20f), Vector3.forward, cleanup);
                TeammateIndicatorHUD hud = CreateHud(cam, cleanup);

                PlayerEntity local = CreateEntity("Người chơi 1", 1, true, Vector3.zero, cleanup);
                PlayerEntity mate = CreateEntity("Máy 1", 1, false, new Vector3(0f, 0f, 25f), cleanup);

                hud.RefreshImmediate();

                Assert.IsTrue(hud.TryGetMarkerState(mate, out bool visible, out string nameLabel, out string distLabel, out _, out Vector2 namePos, out Vector2 distPos));
                Assert.IsTrue(visible, "Teammate in front of camera should be visible.");
                Assert.AreEqual("Máy 1", nameLabel);
                Assert.AreEqual("25m", distLabel, "Distance must be measured from local player (25m), not camera (45m).");
                Assert.Less(distPos.y, namePos.y, "Distance text must be positioned strictly below teammate name.");

                // Di chuyển đồng đội tới (30, 0, 40) => khoảng cách từ gốc = 50m.
                mate.transform.position = new Vector3(30f, 0f, 40f);
                cam.transform.LookAt(mate.transform.position + Vector3.up * 1.7f);
                hud.RefreshImmediate();

                Assert.IsTrue(hud.TryGetMarkerState(mate, out bool visible2, out _, out string distLabel2, out _, out _, out _));
                Assert.IsTrue(visible2);
                Assert.AreEqual("50m", distLabel2, "Distance must update dynamically when teammate moves.");

                // Di chuyển local player lại gần tới (30, 0, 34) => khoảng cách = 6m.
                local.transform.position = new Vector3(30f, 0f, 34f);
                hud.RefreshImmediate();

                Assert.IsTrue(hud.TryGetMarkerState(mate, out bool visible3, out _, out string distLabel3, out _, out _, out _));
                Assert.IsTrue(visible3);
                Assert.AreEqual("6m", distLabel3, "Distance must update dynamically when local player moves.");

                // Kiểm tra định dạng mét.
                Assert.AreEqual("0m", TeammateIndicatorHUD.FormatDistanceMeters(0f));
                Assert.AreEqual("0m", TeammateIndicatorHUD.FormatDistanceMeters(-4f));
                Assert.AreEqual("0m", TeammateIndicatorHUD.FormatDistanceMeters(float.NaN));
                Assert.AreEqual("12m", TeammateIndicatorHUD.FormatDistanceMeters(12.4f));
                Assert.AreEqual("13m", TeammateIndicatorHUD.FormatDistanceMeters(12.6f));
                Assert.AreEqual("1450m", TeammateIndicatorHUD.FormatDistanceMeters(1450.2f));
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                CleanupObjects(cleanup);
            }
        }

        [Test]
        public static void Test_HidesBehindCameraAndDuringLoadingAndGameOver()
        {
            var cleanup = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            try
            {
                MatchManager.SetMatchLoading(false);
                Camera cam = CreateCamera(new Vector3(0f, 2f, -5f), Vector3.forward, cleanup);
                TeammateIndicatorHUD hud = CreateHud(cam, cleanup);

                CreateEntity("Người chơi 1", 1, true, Vector3.zero, cleanup);
                PlayerEntity mate = CreateEntity("Máy 1", 1, false, new Vector3(0f, 0f, 15f), cleanup);

                hud.RefreshImmediate();
                Assert.IsTrue(hud.TryGetMarkerState(mate, out bool visFront, out _, out _, out _, out _, out _) && visFront,
                    "Teammate in front of camera should be visible.");

                // Đưa đồng đội ra sau lưng camera -> phải ẩn (không lật ngược lên màn hình).
                mate.transform.position = new Vector3(0f, 0f, -25f);
                hud.RefreshImmediate();
                Assert.IsTrue(hud.TryGetMarkerState(mate, out bool visBehind, out _, out _, out _, out _, out _));
                Assert.IsFalse(visBehind, "Teammate behind camera must be hidden.");

                // Đưa lại phía trước -> hiện lại.
                mate.transform.position = new Vector3(0f, 0f, 15f);
                hud.RefreshImmediate();
                Assert.IsTrue(hud.TryGetMarkerState(mate, out bool visAgain, out _, out _, out _, out _, out _) && visAgain);

                // Trong lúc tải trận (IsMatchLoading = true) -> ẩn toàn bộ.
                MatchManager.SetMatchLoading(true);
                hud.RefreshImmediate();
                Assert.IsFalse(hud.TryGetMarkerState(mate, out bool visLoading, out _, out _, out _, out _, out _) && visLoading,
                    "Markers must be hidden while match is loading.");

                MatchManager.SetMatchLoading(false);
                hud.RefreshImmediate();
                Assert.IsTrue(hud.TryGetMarkerState(mate, out bool visAfterLoad, out _, out _, out _, out _, out _) && visAfterLoad,
                    "Markers must reappear as soon as match loading ends.");
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                CleanupObjects(cleanup);
            }
        }

        [Test]
        public static void Test_RedTeamLocalPlayerDepthSortingAndCleanup()
        {
            var cleanup = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            try
            {
                MatchManager.SetMatchLoading(false);
                Camera cam = CreateCamera(new Vector3(0f, 2.5f, -8f), Vector3.forward, cleanup);
                TeammateIndicatorHUD hud = CreateHud(cam, cleanup);
                hud.RefreshImmediate();

                Assert.IsNotNull(hud.IndicatorCanvas, "IndicatorCanvas must be created.");
                Assert.AreEqual(RenderMode.ScreenSpaceOverlay, hud.IndicatorCanvas.renderMode);
                Assert.Less(hud.IndicatorCanvas.sortingOrder, 500, "IndicatorCanvas must sit below MatchHUDCanvas (500).");
                Assert.IsNull(hud.IndicatorCanvas.GetComponent<GraphicRaycaster>(), "IndicatorCanvas should not intercept pointer clicks.");

                CreateEntity("RedLeader", 2, true, Vector3.zero, cleanup);
                PlayerEntity redNear = CreateEntity("RedNear", 2, false, new Vector3(0f, 0f, 12f), cleanup);
                PlayerEntity redFar = CreateEntity("RedFar", 2, false, new Vector3(0f, 0f, 60f), cleanup);
                PlayerEntity blueEnemy = CreateEntity("BlueEnemy", 1, false, new Vector3(2f, 0f, 20f), cleanup);

                hud.RefreshImmediate();

                Assert.IsFalse(hud.TryGetMarkerState(blueEnemy, out _, out _, out _, out _, out _, out _),
                    "Blue enemy must not be shown for Red local player.");
                Assert.IsTrue(hud.TryGetMarkerState(redNear, out bool nearVis, out string nearName, out string nearDist, out _, out _, out _) && nearVis);
                Assert.IsTrue(hud.TryGetMarkerState(redFar, out bool farVis, out string farName, out string farDist, out _, out _, out _) && farVis);
                Assert.AreEqual("RedNear", nearName);
                Assert.AreEqual("12m", nearDist);
                Assert.AreEqual("RedFar", farName);
                Assert.AreEqual("60m", farDist);

                // Đồng đội gần hơn phải có siblingIndex cao hơn (vẽ trên cùng).
                Transform nearTransform = FindMarkerChildByName(hud.IndicatorCanvas.transform, "RedNear");
                Transform farTransform = FindMarkerChildByName(hud.IndicatorCanvas.transform, "RedFar");
                Assert.IsNotNull(nearTransform);
                Assert.IsNotNull(farTransform);
                Assert.Greater(nearTransform.GetSiblingIndex(), farTransform.GetSiblingIndex(),
                    "Closer teammate marker should render on top of farther teammate marker.");

                // Hủy GameObject chứa HUD phải dọn sạch Canvas con (không để rò rỉ trong hierarchy).
                GameObject canvasGo = hud.IndicatorCanvas.gameObject;
                GameObject hudGo = hud.gameObject;
                cleanup.Remove(hudGo);
                UnityEngine.Object.DestroyImmediate(hudGo);
                Assert.IsTrue(canvasGo == null, "Destroying TeammateIndicatorHUD GameObject must destroy its owned canvas.");
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                CleanupObjects(cleanup);
            }
        }

        [Test]
        public static void Test_FoxFormLowersOverheadAnchor()
        {
            var cleanup = new List<GameObject>();
            bool prevLoading = MatchManager.IsMatchLoading;
            try
            {
                MatchManager.SetMatchLoading(false);
                Camera cam = CreateCamera(new Vector3(0f, 1.8f, -8f), Vector3.forward, cleanup);
                TeammateIndicatorHUD hud = CreateHud(cam, cleanup);

                CreateEntity("Người chơi 1", 1, true, Vector3.zero, cleanup);
                PlayerEntity mate = CreateEntity("HsinMate", 1, false, new Vector3(0f, 0f, 14f), cleanup);
                var cc = mate.gameObject.AddComponent<CharacterController>();
                cc.height = 1.7f;
                cc.radius = 0.35f;
                cc.center = new Vector3(0f, 0.85f, 0f);
                var hsin = mate.gameObject.AddComponent<HsinMovement>();
                hsin.isFoxForm = false;

                hud.RefreshImmediate();
                Assert.IsTrue(hud.TryGetMarkerState(mate, out bool humanVis, out _, out _, out Vector2 humanPos, out _, out _) && humanVis);

                hsin.isFoxForm = true;
                hud.RefreshImmediate();
                Assert.IsTrue(hud.TryGetMarkerState(mate, out bool foxVis, out _, out _, out Vector2 foxPos, out _, out _) && foxVis);
                Assert.Less(foxPos.y, humanPos.y, "Fox form should lower the overhead anchor so the label stays close above the fox.");
            }
            finally
            {
                MatchManager.SetMatchLoading(prevLoading);
                CleanupObjects(cleanup);
            }
        }

        private static Transform FindMarkerChildByName(Transform canvasRoot, string expectedName)
        {
            for (int i = 0; i < canvasRoot.childCount; i++)
            {
                Transform child = canvasRoot.GetChild(i);
                Transform nameTr = child.Find("NameText");
                Text txt = nameTr != null ? nameTr.GetComponent<Text>() : null;
                if (txt != null && txt.text == expectedName)
                    return child;
            }
            return null;
        }

        private static Camera CreateCamera(Vector3 position, Vector3 forward, List<GameObject> cleanup)
        {
            var go = new GameObject("TestTeammateHUDCamera");
            cleanup.Add(go);
            go.transform.position = position;
            go.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 60f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 500f;
            cam.aspect = 16f / 9f;
            return cam;
        }

        private static TeammateIndicatorHUD CreateHud(Camera overrideCam, List<GameObject> cleanup)
        {
            var go = new GameObject("TestTeammateIndicatorHUD");
            cleanup.Add(go);
            var hud = go.AddComponent<TeammateIndicatorHUD>();
            hud.overrideCamera = overrideCam;
            return hud;
        }

        private static PlayerEntity CreateEntity(string displayName, int teamId, bool isLocal, Vector3 pos, List<GameObject> cleanup)
        {
            var go = new GameObject($"TestEntity_{displayName}");
            cleanup.Add(go);
            go.transform.position = pos;
            var entity = go.AddComponent<PlayerEntity>();
            entity.Configure(displayName, teamId, isLocal, 100);
            return entity;
        }

        private static void CleanupObjects(List<GameObject> objects)
        {
            for (int i = objects.Count - 1; i >= 0; i--)
            {
                if (objects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(objects[i]);
                }
            }
            objects.Clear();
        }
    }
}
