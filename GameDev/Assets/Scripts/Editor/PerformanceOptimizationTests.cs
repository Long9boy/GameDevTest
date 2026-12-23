using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.Champions.Hsin;
using Game.Entity.Player;
using MagicaCloth2;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game.EditorTests
{
    [InitializeOnLoad]
    [TestFixture]
    public static class PerformanceOptimizationTests
    {
        private const string HsinPrefabPath = "Assets/Champions/Hsin/Hsin.prefab";
        private const string FlagPath = "Temp/run_perf_opt_verify.flag";
        private const string LogPath = "Logs/PerfOptVerification.log";

        static PerformanceOptimizationTests()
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
                return;

            try { File.Delete(FlagPath); } catch { }

            var sb = new StringBuilder();
            sb.AppendLine($"[PerfOptVerify] {System.DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            int passed = 0;
            int failed = 0;

            System.Action<string, System.Action> run = (name, fn) =>
            {
                try
                {
                    fn();
                    passed++;
                    sb.AppendLine($"  PASS: {name}");
                }
                catch (System.Exception ex)
                {
                    failed++;
                    sb.AppendLine($"  FAIL: {name} -> {ex.GetType().Name}: {ex.Message}");
                }
            };

            run(nameof(Test_VfxPrewarmCollectsAllHsinPrefabs), Test_VfxPrewarmCollectsAllHsinPrefabs);
            run(nameof(Test_MatchLoadingBlocksInput), Test_MatchLoadingBlocksInput);
            run(nameof(Test_MagicaClothDistanceCulling50mKeepMeshAppliesToHumanAndFox), Test_MagicaClothDistanceCulling50mKeepMeshAppliesToHumanAndFox);
            run(nameof(Test_EntityStreaming50mClothAnd100mModelCulling), Test_EntityStreaming50mClothAnd100mModelCulling);
            run(nameof(Test_RenderDataCustomMeshCloneStripsBlendShapesAndPreservesGeometry), Test_RenderDataCustomMeshCloneStripsBlendShapesAndPreservesGeometry);
            run(nameof(Test_EntityStreamingFrustumAndOcclusionCulling), Test_EntityStreamingFrustumAndOcclusionCulling);
            run(nameof(Test_EntityStreamingDynamicShadowAndMeshClothBudgets), Test_EntityStreamingDynamicShadowAndMeshClothBudgets);
            run(nameof(Test_EntityStreamingDisablesLilToonOutlineOnDistantHsin), Test_EntityStreamingDisablesLilToonOutlineOnDistantHsin);
            run(nameof(Test_GraphicsQualityPresetsAndSettingsPersistence), Test_GraphicsQualityPresetsAndSettingsPersistence);
            run(nameof(Test_SmoothPresetDisablesAllShadowsCloudsAndMagicaCloth), Test_SmoothPresetDisablesAllShadowsCloudsAndMagicaCloth);
            run(nameof(Test_ResolutionQualitySettingAndScaleMapping), Test_ResolutionQualitySettingAndScaleMapping);
            run(nameof(Test_MagicaClothMathAndLossyScaleEquivalence), Test_MagicaClothMathAndLossyScaleEquivalence);
            run(nameof(Test_RenderDataMultiStreamCloneAndStream0Upload), Test_RenderDataMultiStreamCloneAndStream0Upload);
            run(nameof(Test_MagicaClothPrecomputedMappingSkinningEquivalence), Test_MagicaClothPrecomputedMappingSkinningEquivalence);
            run(nameof(Test_EntityStreamingDisablesFoxIKOnDistantAndHiddenBots), Test_EntityStreamingDisablesFoxIKOnDistantAndHiddenBots);
            run(nameof(Test_VramSafeStreamingBudgetAndHdrpPresetOptimizations), Test_VramSafeStreamingBudgetAndHdrpPresetOptimizations);

            sb.AppendLine($"[PerfOptVerify] SUMMARY: passed={passed}, failed={failed}");
            try
            {
                string dir = Path.GetDirectoryName(LogPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(LogPath, sb.ToString());
            }
            catch { }
            Debug.Log(sb.ToString());
        }

        [MenuItem("Tools/Performance/Run Optimization Verification Tests")]
        public static void RunAllFromMenu()
        {
            Test_VfxPrewarmCollectsAllHsinPrefabs();
            Test_MatchLoadingBlocksInput();
            Test_MagicaClothDistanceCulling50mKeepMeshAppliesToHumanAndFox();
            Test_EntityStreaming50mClothAnd100mModelCulling();
            Test_RenderDataCustomMeshCloneStripsBlendShapesAndPreservesGeometry();
            Test_EntityStreamingFrustumAndOcclusionCulling();
            Test_EntityStreamingDynamicShadowAndMeshClothBudgets();
            Test_EntityStreamingDisablesLilToonOutlineOnDistantHsin();
            Test_GraphicsQualityPresetsAndSettingsPersistence();
            Test_SmoothPresetDisablesAllShadowsCloudsAndMagicaCloth();
            Test_ResolutionQualitySettingAndScaleMapping();
            Test_MagicaClothMathAndLossyScaleEquivalence();
            Test_RenderDataMultiStreamCloneAndStream0Upload();
            Test_MagicaClothPrecomputedMappingSkinningEquivalence();
            Test_EntityStreamingDisablesFoxIKOnDistantAndHiddenBots();
            Test_VramSafeStreamingBudgetAndHdrpPresetOptimizations();
            Debug.Log("[PerformanceOptimizationTests] TẤT CẢ 16 bài kiểm tra tối ưu đều ĐẠT (PASS)!");
        }

        [Test]
        public static void Test_VfxPrewarmCollectsAllHsinPrefabs()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
            Assert.NotNull(prefab, "Không tìm thấy Hsin.prefab.");

            GameObject instance = Object.Instantiate(prefab);
            try
            {
                var requests = VfxPool.BuildPrewarmRequests(new[] { instance });
                Assert.GreaterOrEqual(requests.Count, 10, "Phải thu thập đủ toàn bộ VFX của Hsin (Attack1..4, Jump-Attack, Spell1..3, Splash).");

                var names = new HashSet<string>();
                for (int i = 0; i < requests.Count; i++)
                {
                    if (requests[i].Key != null)
                        names.Add(requests[i].Key.name);
                }

                Assert.IsTrue(names.Contains("Attack1"), "Thiếu VFX Attack1.");
                Assert.IsTrue(names.Contains("Attack2"), "Thiếu VFX Attack2.");
                Assert.IsTrue(names.Contains("Attack3"), "Thiếu VFX Attack3.");
                Assert.IsTrue(names.Contains("Attack4"), "Thiếu VFX Attack4.");
                Assert.IsTrue(names.Contains("Jump-Attack"), "Thiếu VFX Jump-Attack.");
                Assert.IsTrue(names.Contains("Spell1"), "Thiếu VFX Spell1.");
                Assert.IsTrue(names.Contains("Spell2"), "Thiếu VFX Spell2.");
                Assert.IsTrue(names.Contains("Spell2-Flash"), "Thiếu VFX Spell2-Flash.");
                Assert.IsTrue(names.Contains("Spell2-Hit"), "Thiếu VFX Spell2-Hit.");
                Assert.IsTrue(names.Contains("Spell3"), "Thiếu VFX Spell3.");
                Assert.IsTrue(names.Contains("Spell3-Trails"), "Thiếu VFX Spell3-Trails.");
                Assert.IsTrue(names.Contains("Spell3-Hit"), "Thiếu VFX Spell3-Hit.");
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        [Test]
        public static void Test_MatchLoadingBlocksInput()
        {
            bool previous = MatchManager.IsMatchLoading;
            try
            {
                MatchManager.SetMatchLoading(true);
                Assert.IsTrue(MatchManager.IsMatchLoading);
                Assert.IsTrue(MatchManager.IsInputBlocked);

                MatchManager.SetMatchLoading(false);
                Assert.IsFalse(MatchManager.IsMatchLoading);
            }
            finally
            {
                MatchManager.SetMatchLoading(previous);
            }
        }

        [Test]
        public static void Test_MagicaClothDistanceCulling50mKeepMeshAppliesToHumanAndFox()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
            Assert.NotNull(prefab, "Không tìm thấy Hsin.prefab.");

            GameObject localRef = new GameObject("LocalRef");
            GameObject hsin = Object.Instantiate(prefab);
            try
            {
                ChampionClothUtility.ConfigureDistanceCulling(hsin, localRef, 50f, enableCulling: true, keepMesh: true);
                MagicaCloth[] cloths = hsin.GetComponentsInChildren<MagicaCloth>(true);
                Assert.GreaterOrEqual(cloths.Length, 6, "Hsin phải có ít nhất 6 MagicaCloth (cả Human + Fox).");

                for (int i = 0; i < cloths.Length; i++)
                {
                    CullingSettings c = cloths[i].SerializeData.cullingSettings;
                    Assert.IsTrue(c.distanceCullingLength.use, $"Cloth '{cloths[i].name}' chưa bật distanceCulling.");
                    Assert.AreEqual(50f, c.distanceCullingLength.value, 0.01f, $"Cloth '{cloths[i].name}' phải có bán kính 50m.");
                    Assert.AreSame(localRef, c.distanceCullingReferenceObject, $"Cloth '{cloths[i].name}' phải tham chiếu local player.");
                    Assert.IsTrue(c.distanceCullingKeepMesh, $"Cloth '{cloths[i].name}' phải bật distanceCullingKeepMesh để không giật ở ranh giới 50m.");
                    Assert.AreEqual(CullingSettings.CameraCullingMode.Keep, c.cameraCullingMode, $"Cloth '{cloths[i].name}' phải dùng CameraCullingMode.Keep.");
                }
            }
            finally
            {
                Object.DestroyImmediate(hsin);
                Object.DestroyImmediate(localRef);
            }
        }

        [Test]
        public static void Test_EntityStreaming50mClothAnd100mModelCulling()
        {
            bool prevLoading = MatchManager.IsMatchLoading;
            MatchManager.SetMatchLoading(false);

            var managerGo = new GameObject("TestStreamingManager");
            var streaming = managerGo.AddComponent<EntityStreamingManager>();
            streaming.clothSimulationRadius = 50f;
            streaming.modelVisibleRadius = 100f;
            streaming.hysteresis = 2f;

            GameObject localGo = CreateMockEntity("LocalPlayer", Vector3.zero, isLocal: true);
            GameObject nearBot = CreateMockEntity("BotNear_30m", new Vector3(30f, 0f, 0f), isLocal: false);
            GameObject midBot = CreateMockEntity("BotMid_70m", new Vector3(70f, 0f, 0f), isLocal: false);
            GameObject farBot = CreateMockEntity("BotFar_120m", new Vector3(120f, 0f, 0f), isLocal: false);

            try
            {
                streaming.ForceRefreshImmediate();

                // 30m: trong cả 50m cloth và 100m model -> giữ chất lượng đầy đủ
                Renderer nearRenderer = nearBot.GetComponentInChildren<Renderer>();
                Assert.IsFalse(nearRenderer.forceRenderingOff, "Thực thể 30m phải hiện model.");
                Assert.AreNotEqual(ShadowCastingMode.Off, nearRenderer.shadowCastingMode, "Thực thể 30m phải giữ đổ bóng.");
                Assert.IsTrue(streaming.IsWithinClothRadius(nearBot.GetComponent<PlayerEntity>()), "Thực thể 30m phải trong bán kính 50m cloth.");

                // 70m: ngoài 50m cloth nhưng vẫn trong 100m model -> chế độ render nhẹ (tắt đổ bóng)
                Renderer midRenderer = midBot.GetComponentInChildren<Renderer>();
                Assert.IsFalse(midRenderer.forceRenderingOff, "Thực thể 70m vẫn phải hiện model.");
                Assert.AreEqual(ShadowCastingMode.Off, midRenderer.shadowCastingMode, "Thực thể 70m phải tắt đổ bóng để giảm tải GPU.");
                Assert.IsFalse(streaming.IsWithinClothRadius(midBot.GetComponent<PlayerEntity>()), "Thực thể 70m phải ngoài bán kính 50m cloth.");

                // 120m: ngoài 100m model -> tắt render model (forceRenderingOff = true) nhưng không phá renderer.enabled
                Renderer farRenderer = farBot.GetComponentInChildren<Renderer>();
                Assert.IsTrue(farRenderer.forceRenderingOff, "Thực thể 120m phải bị ẩn model (ngoài 100m).");
                Assert.IsTrue(farRenderer.enabled, "Không được thay đổi renderer.enabled (dành riêng cho đổi dạng Người/Cáo).");
                Assert.IsFalse(streaming.IsModelVisible(farBot.GetComponent<PlayerEntity>()));
                Assert.IsFalse(streaming.IsWithinClothRadius(farBot.GetComponent<PlayerEntity>()));

                // Di chuyển Bot 120m vào lại 90m (trong 100m - hysteresis) -> model phải hiện lại!
                farBot.transform.position = new Vector3(90f, 0f, 0f);
                streaming.ForceRefreshImmediate();
                Assert.IsFalse(farRenderer.forceRenderingOff, "Thực thể đi vào trong 100m phải hiện model lại.");
                Assert.AreEqual(ShadowCastingMode.Off, farRenderer.shadowCastingMode, "Thực thể ở 90m vẫn phải giữ chế độ nhẹ cho tới khi vào trong 50m.");
                Assert.IsTrue(streaming.IsModelVisible(farBot.GetComponent<PlayerEntity>()));
            }
            finally
            {
                Object.DestroyImmediate(localGo);
                Object.DestroyImmediate(nearBot);
                Object.DestroyImmediate(midBot);
                Object.DestroyImmediate(farBot);
                Object.DestroyImmediate(managerGo);
                MatchManager.SetMatchLoading(prevLoading);
            }
        }

        [Test]
        public static void Test_RenderDataCustomMeshCloneStripsBlendShapesAndPreservesGeometry()
        {
            var src = new Mesh { name = "MockBlendShapeMesh" };
            src.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            src.normals = new[] { Vector3.back, Vector3.back, Vector3.back };
            src.uv = new[] { Vector2.zero, Vector2.right, Vector2.up };
            src.colors32 = new[] { new Color32(255, 0, 0, 255), new Color32(0, 255, 0, 255), new Color32(0, 0, 255, 255) };
            src.triangles = new[] { 0, 1, 2 };
            src.AddBlendShapeFrame("TestMorph", 100f, new[] { Vector3.up, Vector3.up, Vector3.up }, null, null);
            src.RecalculateBounds();

            Mesh clone = null;
            try
            {
                Assert.AreEqual(1, src.blendShapeCount, "Mesh gốc phải có BlendShape để kiểm tra.");
                clone = RenderData.CreateCustomMeshClone(src);
                Assert.NotNull(clone, "CreateCustomMeshClone không được trả về null.");
                Assert.AreEqual(0, clone.blendShapeCount, "CustomMesh clone phải bỏ BlendShape để tránh OOM khi spawn 10 người.");
                Assert.AreEqual(src.vertexCount, clone.vertexCount, "Phải giữ nguyên số đỉnh.");
                Assert.AreEqual(src.subMeshCount, clone.subMeshCount, "Phải giữ nguyên số submesh.");
                Assert.AreEqual(src.uv.Length, clone.uv.Length, "Phải giữ nguyên UV0.");
                Assert.AreEqual(src.colors32.Length, clone.colors32.Length, "Phải giữ nguyên Colors32.");
                Assert.AreEqual(src.triangles.Length, clone.triangles.Length, "Phải giữ nguyên chỉ số tam giác.");
            }
            finally
            {
                if (clone != null) Object.DestroyImmediate(clone);
                Object.DestroyImmediate(src);
            }
        }

        [Test]
        public static void Test_EntityStreamingFrustumAndOcclusionCulling()
        {
            bool prevLoading = MatchManager.IsMatchLoading;
            MatchManager.SetMatchLoading(false);

            var camGo = new GameObject("TestCullingCamera");
            camGo.transform.position = new Vector3(0f, 1.5f, 0f);
            camGo.transform.rotation = Quaternion.identity; // nhìn về +Z
            Camera testCam = camGo.AddComponent<Camera>();
            testCam.fieldOfView = 60f;
            testCam.aspect = 16f / 9f;
            testCam.nearClipPlane = 0.3f;
            testCam.farClipPlane = 200f;

            var managerGo = new GameObject("TestStreamingManager_FrustumOcclusion");
            var streaming = managerGo.AddComponent<EntityStreamingManager>();
            streaming.overrideCamera = testCam;
            streaming.enableFrustumCulling = true;
            streaming.enableOcclusionCulling = true;
            streaming.alwaysVisibleRadius = 4.5f;
            streaming.occlusionMinDistance = 8f;

            GameObject localGo = CreateMockEntity("LocalPlayer", Vector3.zero, isLocal: true);
            GameObject inViewBot = CreateMockEntity("BotInView_15m", new Vector3(-2f, 0f, 15f), isLocal: false);
            GameObject behindCamBot = CreateMockEntity("BotBehind_20m", new Vector3(0f, 0f, -20f), isLocal: false);
            GameObject occludedBot = CreateMockEntity("BotBehindWall_20m", new Vector3(3f, 0f, 20f), isLocal: false);

            GameObject wallGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wallGo.name = "TestOccluderWall";
            wallGo.transform.position = new Vector3(3f, 1.5f, 10f);
            wallGo.transform.localScale = new Vector3(6f, 5f, 1f);

            try
            {
                Physics.SyncTransforms();
                streaming.ForceRefreshImmediate();

                Renderer inViewRen = inViewBot.GetComponentInChildren<Renderer>();
                Renderer behindRen = behindCamBot.GetComponentInChildren<Renderer>();
                Renderer occludedRen = occludedBot.GetComponentInChildren<Renderer>();

                Assert.IsFalse(inViewRen.forceRenderingOff, "Bot đứng trước mặt trong góc nhìn phải hiển thị.");
                Assert.IsTrue(behindRen.forceRenderingOff, "Bot đứng sau lưng camera (20m) phải bị ẩn bởi Frustum Culling.");
                Assert.IsTrue(streaming.IsFrustumCulled(behindCamBot.GetComponent<PlayerEntity>()));
                Assert.IsTrue(occludedRen.forceRenderingOff, "Bot bị tường đá che kín ở 20m phải bị ẩn bởi Occlusion Culling.");
                Assert.IsTrue(streaming.IsOccluded(occludedBot.GetComponent<PlayerEntity>()));

                // Xóa bức tường -> bot phải lập tức hiện lại!
                Object.DestroyImmediate(wallGo);
                wallGo = null;
                Physics.SyncTransforms();
                streaming.ForceRefreshImmediate();

                Assert.IsFalse(occludedRen.forceRenderingOff, "Khi vật cản biến mất, bot phải lập tức hiện lại.");
                Assert.IsFalse(streaming.IsOccluded(occludedBot.GetComponent<PlayerEntity>()));
            }
            finally
            {
                if (wallGo != null) Object.DestroyImmediate(wallGo);
                Object.DestroyImmediate(localGo);
                Object.DestroyImmediate(inViewBot);
                Object.DestroyImmediate(behindCamBot);
                Object.DestroyImmediate(occludedBot);
                Object.DestroyImmediate(managerGo);
                Object.DestroyImmediate(camGo);
                MatchManager.SetMatchLoading(prevLoading);
            }
        }

        [Test]
        public static void Test_EntityStreamingDynamicShadowAndMeshClothBudgets()
        {
            bool prevLoading = MatchManager.IsMatchLoading;
            MatchManager.SetMatchLoading(false);

            var managerGo = new GameObject("TestStreamingManager_Budgets");
            var streaming = managerGo.AddComponent<EntityStreamingManager>();
            streaming.maxShadowCasters = 2;
            streaming.shadowMaxDistance = 32f;
            streaming.maxMeshClothEntities = 2;
            streaming.meshClothMaxDistance = 26f;

            GameObject localGo = CreateMockEntity("LocalPlayer", Vector3.zero, isLocal: true);
            var bots = new GameObject[5];
            float[] distances = { 6f, 10f, 14f, 20f, 24f };
            for (int i = 0; i < bots.Length; i++)
                bots[i] = CreateMockEntity($"Bot_{distances[i]}m", new Vector3(distances[i], 0f, 0f), isLocal: false);

            try
            {
                streaming.ForceRefreshImmediate();

                Assert.AreEqual(2, streaming.ActiveRemoteShadowCasterCount, "Chỉ tối đa 2 bot gần nhất được đổ bóng.");
                Assert.AreEqual(2, streaming.ActiveRemoteMeshClothCount, "Chỉ tối đa 2 bot gần nhất được bật Mesh_Cloth.");

                for (int i = 0; i < bots.Length; i++)
                {
                    Renderer ren = bots[i].GetComponentInChildren<Renderer>();
                    PlayerEntity ent = bots[i].GetComponent<PlayerEntity>();
                    if (i < 2)
                    {
                        Assert.AreNotEqual(ShadowCastingMode.Off, ren.shadowCastingMode, $"Bot thứ {i + 1} gần nhất phải giữ đổ bóng.");
                        Assert.IsTrue(streaming.IsMeshClothActive(ent), $"Bot thứ {i + 1} gần nhất phải được chạy Mesh_Cloth.");
                    }
                    else
                    {
                        Assert.AreEqual(ShadowCastingMode.Off, ren.shadowCastingMode, $"Bot thứ {i + 1} vượt ngân sách phải tắt đổ bóng.");
                        Assert.IsFalse(streaming.IsMeshClothActive(ent), $"Bot thứ {i + 1} vượt ngân sách phải tạm dừng Mesh_Cloth.");
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(localGo);
                for (int i = 0; i < bots.Length; i++)
                    Object.DestroyImmediate(bots[i]);
                Object.DestroyImmediate(managerGo);
                MatchManager.SetMatchLoading(prevLoading);
            }
        }

        [Test]
        public static void Test_EntityStreamingDisablesLilToonOutlineOnDistantHsin()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
            Assert.NotNull(prefab, "Không tìm thấy Hsin.prefab.");

            bool prevLoading = MatchManager.IsMatchLoading;
            MatchManager.SetMatchLoading(false);

            var managerGo = new GameObject("TestStreamingManager_Outline");
            var streaming = managerGo.AddComponent<EntityStreamingManager>();
            streaming.noOutlineDistance = 18f;
            streaming.skinBone2Distance = 18f;

            GameObject localGo = CreateMockEntity("LocalPlayer", Vector3.zero, isLocal: true);
            GameObject botHsin = Object.Instantiate(prefab, new Vector3(25f, 0f, 0f), Quaternion.identity);
            PlayerEntity botEntity = botHsin.GetComponent<PlayerEntity>();
            if (botEntity == null) botEntity = botHsin.AddComponent<PlayerEntity>();
            botEntity.Configure("BotHsin", 2, false, 1000);

            try
            {
                SkinnedMeshRenderer smr = botHsin.GetComponentInChildren<SkinnedMeshRenderer>();
                Assert.NotNull(smr, "Hsin phải có SkinnedMeshRenderer.");
                Material[] origMats = smr.sharedMaterials;

                streaming.ForceRefreshImmediate();

                Assert.IsTrue(streaming.IsOutlineDisabled(botEntity), "Bot Hsin ở 25m (> 18m) phải tắt pass Outline của lilToon.");
                Assert.IsFalse(smr.skinnedMotionVectors, "Bot Hsin phải luôn tắt skinnedMotionVectors.");
                Assert.AreEqual(SkinQuality.Bone2, smr.quality, "Bot Hsin ở 25m phải hạ SkinQuality xuống Bone2.");

                bool foundDisabledClone = false;
                Material[] currentMats = smr.sharedMaterials;
                for (int i = 0; i < currentMats.Length; i++)
                {
                    Material m = currentMats[i];
                    if (m != null && m.FindPass("FORWARD_OUTLINE") >= 0)
                    {
                        Assert.IsFalse(m.GetShaderPassEnabled("FORWARD_OUTLINE"), $"Vật liệu xa '{m.name}' phải tắt FORWARD_OUTLINE.");
                        Assert.IsTrue(origMats[i].GetShaderPassEnabled("FORWARD_OUTLINE"), "Vật liệu gốc trong project không được bị sửa đổi.");
                        foundDisabledClone = true;
                    }
                }
                Assert.IsTrue(foundDisabledClone, "Phải tìm thấy ít nhất 1 vật liệu lilToon đã tắt FORWARD_OUTLINE trên bot ở xa.");

                // Đưa bot lại gần 8m -> phải khôi phục vật liệu Outline gốc
                botHsin.transform.position = new Vector3(8f, 0f, 0f);
                streaming.ForceRefreshImmediate();
                Assert.IsFalse(streaming.IsOutlineDisabled(botEntity), "Bot Hsin tiến vào 8m phải bật lại Outline gốc.");
            }
            finally
            {
                Object.DestroyImmediate(botHsin);
                Object.DestroyImmediate(localGo);
                Object.DestroyImmediate(managerGo);
                MatchManager.SetMatchLoading(prevLoading);
            }
        }

        [Test]
        public static void Test_GraphicsQualityPresetsAndSettingsPersistence()
        {
            GraphicsQualityController.QualityPresetConfig smooth = GraphicsQualityController.GetPresetConfig(GraphicsQualityLevel.Smooth);
            GraphicsQualityController.QualityPresetConfig low = GraphicsQualityController.GetPresetConfig(GraphicsQualityLevel.Low);
            GraphicsQualityController.QualityPresetConfig med = GraphicsQualityController.GetPresetConfig(GraphicsQualityLevel.Medium);
            GraphicsQualityController.QualityPresetConfig high = GraphicsQualityController.GetPresetConfig(GraphicsQualityLevel.High);

            Assert.IsTrue(smooth.disableAllShadows);
            Assert.IsTrue(smooth.disableAllClouds);
            Assert.IsTrue(smooth.disableAllMagicaCloth);
            Assert.IsFalse(smooth.enableShadowMaps);
            Assert.IsFalse(smooth.enableVolumetricClouds);
            Assert.AreEqual(0f, smooth.shadowDistance, 0.001f);
            Assert.AreEqual(ShadowCastingMode.Off, smooth.terrainShadowCasting);
            Assert.AreEqual(0, smooth.maxMeshClothEntities);
            Assert.AreEqual(0, smooth.maxBoneClothEntities);
            Assert.AreEqual(0, smooth.maxShadowCasters);

            Assert.IsTrue(low.overrideHdrpFrameSettings);
            Assert.IsFalse(low.disableAllShadows);
            Assert.IsFalse(low.disableAllClouds);
            Assert.IsFalse(low.disableAllMagicaCloth);
            Assert.IsFalse(low.enableSSGI);
            Assert.IsFalse(low.enableSSR);
            Assert.IsFalse(low.enableSSAO);
            Assert.IsFalse(low.enableVolumetrics);
            Assert.IsFalse(low.enableMotionVectors);
            Assert.AreEqual(1, low.shadowCascadeCount);
            Assert.AreEqual(512, low.directionalShadowResolution);
            Assert.AreEqual(0, low.maxMeshClothEntities);
            Assert.AreEqual(3, low.maxBoneClothEntities);
            Assert.AreEqual(1, low.maxShadowCasters);

            Assert.IsTrue(med.overrideHdrpFrameSettings);
            Assert.IsFalse(med.enableSSGI);
            Assert.IsFalse(med.enableSSR);
            Assert.IsFalse(med.enableObjectMotionVectors);
            Assert.IsTrue(med.enableSSAO);
            Assert.AreEqual(2, med.shadowCascadeCount);
            Assert.AreEqual(1, med.maxMeshClothEntities);
            Assert.AreEqual(5, med.maxBoneClothEntities);
            Assert.AreEqual(2, med.maxShadowCasters);

            Assert.IsTrue(high.overrideHdrpFrameSettings);
            Assert.IsTrue(high.useOptimizedHalfResSSGI);
            Assert.AreEqual(3, high.shadowCascadeCount);
            Assert.AreEqual(3, high.maxMeshClothEntities);
            Assert.AreEqual(4, high.maxShadowCasters);

            GraphicsQualityLevel previous = GameSettings.GraphicsQuality;
            GraphicsQualityLevel? observed = null;
            System.Action<GraphicsQualityLevel> handler = lvl => observed = lvl;
            try
            {
                GameSettings.GraphicsQualityChanged += handler;
                GraphicsQualityLevel next = previous == GraphicsQualityLevel.Smooth
                    ? GraphicsQualityLevel.High
                    : GraphicsQualityLevel.Smooth;
                GameSettings.GraphicsQuality = next;
                Assert.AreEqual(next, GameSettings.GraphicsQuality);
                Assert.AreEqual(next, observed);
            }
            finally
            {
                GameSettings.GraphicsQualityChanged -= handler;
                GameSettings.GraphicsQuality = previous;
            }
        }

        [Test]
        public static void Test_SmoothPresetDisablesAllShadowsCloudsAndMagicaCloth()
        {
            bool prevLoading = MatchManager.IsMatchLoading;
            MatchManager.SetMatchLoading(false);

            var managerGo = new GameObject("TestStreamingManager_Smooth");
            var streaming = managerGo.AddComponent<EntityStreamingManager>();
            streaming.ApplyQualityPreset(GraphicsQualityController.GetPresetConfig(GraphicsQualityLevel.Smooth));

            GameObject localGo = CreateMockEntity("LocalPlayer", Vector3.zero, isLocal: true);
            GameObject closeBot = CreateMockEntity("CloseBot_3m", new Vector3(3f, 0f, 0f), isLocal: false);

            try
            {
                streaming.ForceRefreshImmediate();

                Renderer localRen = localGo.GetComponentInChildren<Renderer>();
                Renderer botRen = closeBot.GetComponentInChildren<Renderer>();
                PlayerEntity localEnt = localGo.GetComponent<PlayerEntity>();
                PlayerEntity botEnt = closeBot.GetComponent<PlayerEntity>();

                // Mức Mượt: KHÔNG đổ bóng cho bất kỳ đối tượng nào (kể cả local player)
                Assert.AreEqual(ShadowCastingMode.Off, localRen.shadowCastingMode, "Mức Mượt phải tắt đổ bóng của chính người chơi local.");
                Assert.AreEqual(ShadowCastingMode.Off, botRen.shadowCastingMode, "Mức Mượt phải tắt đổ bóng của mọi bot.");
                Assert.AreEqual(0, streaming.ActiveRemoteShadowCasterCount);

                // Mức Mượt: KHÔNG chạy Magica Cloth cho bất kỳ nhân vật nào (kể cả local player)
                Assert.IsFalse(streaming.IsMeshClothActive(localEnt), "Mức Mượt phải tắt Mesh_Cloth của local player.");
                Assert.IsFalse(streaming.IsBoneClothActive(localEnt), "Mức Mượt phải tắt BoneCloth của local player.");
                Assert.IsFalse(streaming.IsMeshClothActive(botEnt), "Mức Mượt phải tắt Mesh_Cloth của bot.");
                Assert.IsFalse(streaming.IsBoneClothActive(botEnt), "Mức Mượt phải tắt BoneCloth của bot.");
                Assert.AreEqual(0, streaming.ActiveRemoteMeshClothCount);
                Assert.AreEqual(0, streaming.ActiveRemoteBoneClothCount);
            }
            finally
            {
                Object.DestroyImmediate(localGo);
                Object.DestroyImmediate(closeBot);
                Object.DestroyImmediate(managerGo);
                MatchManager.SetMatchLoading(prevLoading);
            }
        }

        [Test]
        public static void Test_ResolutionQualitySettingAndScaleMapping()
        {
            Assert.AreEqual(65f, GraphicsQualityController.GetResolutionScalePercent(ResolutionQualityLevel.Low), 0.01f);
            Assert.AreEqual(82f, GraphicsQualityController.GetResolutionScalePercent(ResolutionQualityLevel.Medium), 0.01f);
            Assert.AreEqual(100f, GraphicsQualityController.GetResolutionScalePercent(ResolutionQualityLevel.High), 0.01f);

            ResolutionQualityLevel previous = GameSettings.ResolutionQuality;
            ResolutionQualityLevel? observed = null;
            System.Action<ResolutionQualityLevel> handler = lvl => observed = lvl;
            try
            {
                GameSettings.ResolutionQualityChanged += handler;
                ResolutionQualityLevel next = previous == ResolutionQualityLevel.Low
                    ? ResolutionQualityLevel.High
                    : ResolutionQualityLevel.Low;
                GameSettings.ResolutionQuality = next;
                Assert.AreEqual(next, GameSettings.ResolutionQuality);
                Assert.AreEqual(next, observed);
            }
            finally
            {
                GameSettings.ResolutionQualityChanged -= handler;
                GameSettings.ResolutionQuality = previous;
            }
        }

        [Test]
        public static void Test_MagicaClothMathAndLossyScaleEquivalence()
        {
            var rng = new Unity.Mathematics.Random(0x12345678);

            // 1. IntersectPointPlaneDist vs reference Project + length
            for (int i = 0; i < 200; i++)
            {
                float3 planePos = rng.NextFloat3(-10f, 10f);
                float3 planeDir = math.normalize(rng.NextFloat3(-1f, 1f) + new float3(0.01f, 0.02f, 0.03f));
                float3 pos = rng.NextFloat3(-10f, 10f);

                float optDist = MathUtility.IntersectPointPlaneDist(planePos, planeDir, pos, out float3 optOut);

                float3 v = pos - planePos;
                float3 gv = math.dot(v, planeDir) * planeDir;
                float refLen = math.length(gv);
                float refDist = math.dot(planeDir, v) < 0f ? -refLen : refLen;
                float3 refOut = math.dot(planeDir, v) < 0f ? (pos - gv) : pos;

                Assert.AreEqual(refDist, optDist, 1e-4f, $"IntersectPointPlaneDist distance mismatch at {i}");
                Assert.Less(math.length(refOut - optOut), 1e-4f, $"IntersectPointPlaneDist outPos mismatch at {i}");
            }

            // 2. DataUtility.EvaluateCurve vs reference interval formula
            float4x4 curve = default;
            for (int idx = 0; idx < 16; idx++)
                curve.MC2SetValue(idx, rng.NextFloat(0f, 5f));

            float[] edgeTimes = { 0f, 1f / 15f, 0.25f, 0.5f, 14f / 15f, 1f };
            for (int i = 0; i < 200 + edgeTimes.Length; i++)
            {
                float time = i < edgeTimes.Length ? edgeTimes[i] : rng.NextFloat(0f, 1f);
                float optVal = DataUtility.EvaluateCurve(curve, time);

                const float interval = 1.0f / 15.0f;
                int index = (int)(math.saturate(time) * 15);
                float rem = time - index * interval;
                float t = rem / interval;
                int idx0 = math.clamp(index, 0, 15);
                int idx1 = math.clamp(index + 1, 0, 15);
                float refVal = math.lerp(curve[idx0 / 4][idx0 % 4], curve[idx1 / 4][idx1 % 4], t);

                Assert.AreEqual(refVal, optVal, 1e-4f, $"EvaluateCurve mismatch at t={time}");
            }

            // 3. MathUtility.TriangleTangent vs reference 1/area formula
            for (int i = 0; i < 100; i++)
            {
                float3 p0 = rng.NextFloat3(-5f, 5f);
                float3 p1 = p0 + rng.NextFloat3(-1f, 1f) + new float3(0.2f, 0f, 0f);
                float3 p2 = p0 + rng.NextFloat3(-1f, 1f) + new float3(0f, 0.2f, 0f);
                float2 uv0 = rng.NextFloat2(0f, 1f);
                float2 uv1 = uv0 + new float2(rng.NextFloat(0.05f, 0.5f), rng.NextFloat(-0.3f, 0.3f));
                float2 uv2 = uv0 + new float2(rng.NextFloat(-0.3f, 0.3f), rng.NextFloat(0.05f, 0.5f));
                if ((i & 1) == 1) { var tmp = uv1; uv1 = uv2; uv2 = tmp; } // test negative UV winding too

                float3 optTan = MathUtility.TriangleTangent(p0, p1, p2, uv0, uv1, uv2);

                float3 distBA = p1 - p0;
                float3 distCA = p2 - p0;
                float2 tdistBA = uv1 - uv0;
                float2 tdistCA = uv2 - uv0;
                float area = tdistBA.x * tdistCA.y - tdistBA.y * tdistCA.x;
                if (math.abs(area) < 1e-5f) continue;
                float3 refTan = math.normalizesafe(-((distBA * tdistCA.y) + (distCA * -tdistBA.y)) * (1.0f / area), 0);

                Assert.Less(math.length(refTan - optTan), 1e-4f, $"TriangleTangent mismatch at {i}");
            }

            // 4. 3-dot lossyScale extraction vs reference 4x4 inverse(rot) * LtoW diagonal
            for (int i = 0; i < 100; i++)
            {
                quaternion rot = math.normalize(new quaternion(rng.NextFloat4(-1f, 1f)));
                float3 scl = rng.NextFloat3(-3f, 3f);
                float3 pos = rng.NextFloat3(-50f, 50f);
                float4x4 LtoW = float4x4.TRS(pos, rot, scl);

                var rotM = new float3x3(rot);
                float3 optScl = new float3(
                    math.dot(rotM.c0, LtoW.c0.xyz),
                    math.dot(rotM.c1, LtoW.c1.xyz),
                    math.dot(rotM.c2, LtoW.c2.xyz));

                var m2 = math.mul(new float4x4(math.inverse(rot), float3.zero), LtoW);
                float3 refScl = new float3(m2.c0.x, m2.c1.y, m2.c2.z);

                Assert.Less(math.length(refScl - optScl), 1e-4f, $"lossyScale 3-dot mismatch at {i}");
            }
        }

        [Test]
        public static void Test_RenderDataMultiStreamCloneAndStream0Upload()
        {
            var src = new Mesh { name = "MockSkinnedMultiStreamMesh" };
            src.vertices = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) };
            src.normals = new[] { Vector3.back, Vector3.back, Vector3.back };
            src.tangents = new[] { new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, -1), new Vector4(0, 1, 0, 1) };
            src.colors32 = new[] { new Color32(255, 10, 20, 255), new Color32(30, 200, 40, 255), new Color32(50, 60, 220, 255) };
            src.SetUVs(0, new[] { new Vector2(0.1f, 0.2f), new Vector2(0.3f, 0.4f), new Vector2(0.5f, 0.6f) });
            src.SetUVs(1, new[] { new Vector3(1f, 2f, 3f), new Vector3(4f, 5f, 6f), new Vector3(7f, 8f, 9f) });
            src.triangles = new[] { 0, 1, 2 };
            src.boneWeights = new[]
            {
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 0.7f, boneIndex1 = 1, weight1 = 0.3f },
                new BoneWeight { boneIndex0 = 1, weight0 = 1f },
            };
            src.bindposes = new[] { Matrix4x4.identity, Matrix4x4.Translate(new Vector3(0, -1, 0)) };
            src.AddBlendShapeFrame("Morph", 100f, new[] { Vector3.up, Vector3.up, Vector3.up }, null, null);
            src.RecalculateBounds();

            Mesh clone = null;
            try
            {
                clone = RenderData.CreateCustomMeshClone(src);
                Assert.NotNull(clone);
                Assert.AreEqual(0, clone.blendShapeCount, "Multi-stream clone phải bỏ BlendShape.");
                Assert.IsTrue(RenderData.ValidateFastStream0Layout(clone, hasTangent: true), "Stream 0 phải đúng cấu trúc 40B (Pos+Norm+Tan).");
                Assert.AreEqual(40, clone.GetVertexBufferStride(0));
                Assert.AreEqual(1, clone.GetVertexAttributeStream(UnityEngine.Rendering.VertexAttribute.Color), "Color phải nằm ở Stream 1 tĩnh.");
                Assert.AreEqual(1, clone.GetVertexAttributeStream(UnityEngine.Rendering.VertexAttribute.TexCoord0), "UV0 phải nằm ở Stream 1 tĩnh.");
                Assert.AreEqual(1, clone.GetVertexAttributeStream(UnityEngine.Rendering.VertexAttribute.TexCoord1), "UV1 phải nằm ở Stream 1 tĩnh.");
                Assert.AreEqual(3, clone.boneWeights.Length);
                Assert.AreEqual(2, clone.bindposes.Length);

                // Cập nhật Stream 0 bằng 1 lệnh SetVertexBufferData và xác nhận UV/Color ở Stream 1 giữ nguyên
                var stream0 = new NativeArray<RenderManager.VertexPosNormTan>(3, Allocator.Temp);
                try
                {
                    stream0[0] = new RenderManager.VertexPosNormTan { position = new float3(2, 3, 4), normal = new float3(0, 1, 0), tangent = new float4(1, 0, 0, 1) };
                    stream0[1] = new RenderManager.VertexPosNormTan { position = new float3(5, 6, 7), normal = new float3(1, 0, 0), tangent = new float4(0, 0, 1, -1) };
                    stream0[2] = new RenderManager.VertexPosNormTan { position = new float3(8, 9, 10), normal = new float3(0, 0, 1), tangent = new float4(0, 1, 0, 1) };
                    clone.SetVertexBufferData(stream0, 0, 0, 3, 0,
                        MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers | MeshUpdateFlags.DontResetBoneBounds);
                }
                finally
                {
                    stream0.Dispose();
                }

                Vector3[] verts = clone.vertices;
                Vector2[] uv0 = clone.uv;
                Color32[] cols = clone.colors32;
                Assert.AreEqual(new Vector3(2, 3, 4), verts[0]);
                Assert.AreEqual(new Vector3(8, 9, 10), verts[2]);
                Assert.AreEqual(new Vector2(0.1f, 0.2f), uv0[0], "UV0 ở Stream 1 không được thay đổi sau khi ghi Stream 0.");
                Assert.AreEqual(new Color32(255, 10, 20, 255), cols[0], "Color32 ở Stream 1 không được thay đổi sau khi ghi Stream 0.");

                // Kiểm tra thêm với mesh thật của Hsin.prefab
                GameObject hsinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
                if (hsinPrefab != null)
                {
                    SkinnedMeshRenderer smr = hsinPrefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
                    if (smr != null && smr.sharedMesh != null)
                    {
                        Mesh hsinClone = RenderData.CreateCustomMeshClone(smr.sharedMesh);
                        try
                        {
                            bool hasTan = smr.sharedMesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Tangent);
                            Assert.IsTrue(RenderData.ValidateFastStream0Layout(hsinClone, hasTan), "Mesh clone của Hsin phải đạt layout Stream 0 nhanh.");
                            Assert.AreEqual(0, hsinClone.blendShapeCount);
                            Assert.AreEqual(smr.sharedMesh.vertexCount, hsinClone.vertexCount);
                            Assert.AreEqual(smr.sharedMesh.subMeshCount, hsinClone.subMeshCount);
                        }
                        finally
                        {
                            Object.DestroyImmediate(hsinClone);
                        }
                    }
                }
            }
            finally
            {
                if (clone != null) Object.DestroyImmediate(clone);
                Object.DestroyImmediate(src);
            }
        }

        [Test]
        public static void Test_MagicaClothPrecomputedMappingSkinningEquivalence()
        {
            var rng = new Unity.Mathematics.Random(0xCAFEBABE);

            float3[] negScales =
            {
                new float3(1f, 1f, 1f),
                new float3(-1f, 1f, 1f),
                new float3(1f, -1f, 1f),
                new float3(-1f, -1f, -1f),
            };
            float3[] proxyScales =
            {
                new float3(1f, 1f, 1f),
                new float3(1.5f, 1.5f, 1.5f),
                new float3(1.2f, 0.8f, 1.5f), // non-uniform fallback
            };

            foreach (float3 negDir in negScales)
            {
                bool hasNeg = negDir.x < 0 || negDir.y < 0 || negDir.z < 0;
                float4 negQuat = hasNeg ? new float4(-negDir, 1f) : new float4(1f, 1f, 1f, 1f);
                float4 negScl4 = new float4(negDir, 1f);

                foreach (float3 proxyScl in proxyScales)
                {
                    bool sharedNor = proxyScl.x > 0f && math.abs(proxyScl.x - proxyScl.y) < 1e-5f && math.abs(proxyScl.x - proxyScl.z) < 1e-5f;

                    for (int spaceCase = 0; spaceCase < 2; spaceCase++)
                    {
                        bool sameSpace = spaceCase == 0;
                        float4x4 toProxy = sameSpace ? float4x4.identity : float4x4.TRS(rng.NextFloat3(-2f, 2f), math.normalize(new quaternion(rng.NextFloat4(-1f, 1f))), rng.NextFloat3(0.5f, 2f));
                        float4x4 toMapping = math.inverse(float4x4.TRS(rng.NextFloat3(-5f, 5f), math.normalize(new quaternion(rng.NextFloat4(-1f, 1f))), rng.NextFloat3(0.5f, 2f)));

                        float3x3 L_map = new float3x3(toMapping.c0.xyz, toMapping.c1.xyz, toMapping.c2.xyz);
                        float3 T_map = toMapping.c3.xyz;
                        float3x3 L_px = new float3x3(toProxy.c0.xyz, toProxy.c1.xyz, toProxy.c2.xyz);
                        float3 T_px = toProxy.c3.xyz;

                        // 4 proxy bones
                        float3[] biposArr = new float3[4];
                        quaternion[] birotArr = new quaternion[4];
                        float3[] pposArr = new float3[4];
                        quaternion[] protArr = new quaternion[4];
                        float3x4[] posMats = new float3x4[4];
                        float3x3[] norMats = new float3x3[4];

                        for (int b = 0; b < 4; b++)
                        {
                            biposArr[b] = rng.NextFloat3(-1f, 1f);
                            birotArr[b] = math.normalize(new quaternion(rng.NextFloat4(-1f, 1f)));
                            pposArr[b] = rng.NextFloat3(-3f, 3f);
                            protArr[b] = math.normalize(new quaternion(rng.NextFloat4(-1f, 1f)));

                            float3 bipos = biposArr[b] * negDir;
                            quaternion birot = new quaternion(birotArr[b].value * negQuat);
                            if (sharedNor)
                            {
                                quaternion combRot = math.mul(protArr[b], birot);
                                float3x3 R_comb = new float3x3(combRot);
                                float s = proxyScl.x;
                                float3x3 A_pos = new float3x3(R_comb.c0 * (s * negDir.x), R_comb.c1 * (s * negDir.y), R_comb.c2 * (s * negDir.z));
                                float3 b_pos = math.mul(combRot, bipos) * s + pposArr[b];
                                if (!sameSpace) { b_pos += math.mul(A_pos, T_px); A_pos = math.mul(A_pos, L_px); }
                                A_pos = math.mul(L_map, A_pos);
                                b_pos = math.mul(L_map, b_pos);
                                posMats[b] = new float3x4(A_pos.c0, A_pos.c1, A_pos.c2, b_pos);
                            }
                            else
                            {
                                float3x3 R_bi = new float3x3(birot);
                                float3x3 R_pr = new float3x3(protArr[b]);
                                float3x3 R_pr_s = new float3x3(R_pr.c0 * proxyScl.x, R_pr.c1 * proxyScl.y, R_pr.c2 * proxyScl.z);
                                float3x3 A_pos = math.mul(R_pr_s, R_bi);
                                A_pos = new float3x3(A_pos.c0 * negDir.x, A_pos.c1 * negDir.y, A_pos.c2 * negDir.z);
                                float3 b_pos = math.mul(R_pr_s, math.mul(R_bi, bipos)) + pposArr[b];
                                float3x3 A_nor = new float3x3(math.mul(protArr[b], birot));
                                A_nor = new float3x3(A_nor.c0 * negDir.x, A_nor.c1 * negDir.y, A_nor.c2 * negDir.z);
                                if (!sameSpace) { b_pos += math.mul(A_pos, T_px); A_pos = math.mul(A_pos, L_px); A_nor = math.mul(A_nor, L_px); }
                                A_pos = math.mul(L_map, A_pos);
                                b_pos = math.mul(L_map, b_pos);
                                A_nor = math.mul(L_map, A_nor);
                                posMats[b] = new float3x4(A_pos.c0, A_pos.c1, A_pos.c2, b_pos);
                                norMats[b] = A_nor;
                            }
                        }

                        // Test 10 random vertices with normalized 4 weights
                        for (int v = 0; v < 10; v++)
                        {
                            float3 lp = rng.NextFloat3(-1f, 1f);
                            float3 ln = math.normalize(rng.NextFloat3(-1f, 1f) + new float3(0.1f, 0.2f, 0.3f));
                            float3 lt = math.normalize(rng.NextFloat3(-1f, 1f) + new float3(0.3f, 0.1f, 0.2f));
                            float4 w = rng.NextFloat4(0.05f, 1f);
                            w /= math.csum(w);

                            // Original reference CalcMeshConvert_B_Job
                            float4x3 _pose = new float4x3(new float4(lp, 1f), new float4(ln, 0f), new float4(lt, 0f));
                            if (!sameSpace) _pose = math.mul(toProxy, _pose);
                            _pose *= new float4x3(negScl4, negScl4, negScl4);
                            float4x3 _opose = 0;
                            for (int b = 0; b < 4; b++)
                            {
                                float3 bipos = biposArr[b] * negDir;
                                quaternion birot = new quaternion(birotArr[b].value * negQuat);
                                float3 pos = math.mul(protArr[b], math.mul(birot, _pose.c0.xyz + bipos) * proxyScl) + pposArr[b];
                                float3 nor = math.mul(protArr[b], math.mul(birot, _pose.c1.xyz));
                                float3 tan = math.mul(protArr[b], math.mul(birot, _pose.c2.xyz));
                                _opose.c0.xyz += pos * w[b];
                                _opose.c1.xyz += nor * w[b];
                                _opose.c2.xyz += tan * w[b];
                            }
                            _opose.c0.w = 1f;
                            _opose = math.mul(toMapping, _opose);
                            float3 refPos = _opose.c0.xyz;
                            float3 refNor = math.normalize(_opose.c1.xyz);
                            float3 refTan = math.normalize(_opose.c2.xyz);

                            // Optimized precomputed matrix blend
                            float3x4 B = posMats[0] * w.x + posMats[1] * w.y + posMats[2] * w.z + posMats[3] * w.w;
                            float3 optPos = B.c0 * lp.x + B.c1 * lp.y + B.c2 * lp.z + B.c3 + T_map;
                            float3 optNor, optTan;
                            if (sharedNor)
                            {
                                optNor = math.normalize(B.c0 * ln.x + B.c1 * ln.y + B.c2 * ln.z);
                                optTan = math.normalize(B.c0 * lt.x + B.c1 * lt.y + B.c2 * lt.z);
                            }
                            else
                            {
                                float3x3 BN = norMats[0] * w.x + norMats[1] * w.y + norMats[2] * w.z + norMats[3] * w.w;
                                optNor = math.normalize(BN.c0 * ln.x + BN.c1 * ln.y + BN.c2 * ln.z);
                                optTan = math.normalize(BN.c0 * lt.x + BN.c1 * lt.y + BN.c2 * lt.z);
                            }

                            Assert.Less(math.length(refPos - optPos), 1e-3f, $"Mapping pos mismatch (neg={negDir}, scl={proxyScl}, same={sameSpace})");
                            Assert.Less(math.length(refNor - optNor), 1e-3f, $"Mapping nor mismatch (neg={negDir}, scl={proxyScl}, same={sameSpace})");
                            Assert.Less(math.length(refTan - optTan), 1e-3f, $"Mapping tan mismatch (neg={negDir}, scl={proxyScl}, same={sameSpace})");
                        }
                    }
                }
            }
        }

        [Test]
        public static void Test_EntityStreamingDisablesFoxIKOnDistantAndHiddenBots()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HsinPrefabPath);
            Assert.NotNull(prefab, "Không tìm thấy Hsin.prefab.");

            bool prevLoading = MatchManager.IsMatchLoading;
            MatchManager.SetMatchLoading(false);

            var managerGo = new GameObject("TestStreamingManager_FoxIK");
            var streaming = managerGo.AddComponent<EntityStreamingManager>();
            streaming.footIkRadius = 15f;
            streaming.clothSimulationRadius = 50f;
            streaming.modelVisibleRadius = 100f;

            GameObject localGo = CreateMockEntity("LocalPlayer", Vector3.zero, isLocal: true);
            GameObject botHsin = Object.Instantiate(prefab, new Vector3(30f, 0f, 0f), Quaternion.identity);
            PlayerEntity botEntity = botHsin.GetComponent<PlayerEntity>();
            if (botEntity == null) botEntity = botHsin.AddComponent<PlayerEntity>();
            botEntity.Configure("BotHsinFoxIK", 2, false, 1000);

            try
            {
                HsinFoxFootIK foxFoot = botHsin.GetComponentInChildren<HsinFoxFootIK>(true);
                HsinFoxHeadLookIK foxHead = botHsin.GetComponentInChildren<HsinFoxHeadLookIK>(true);
                if (foxFoot == null)
                {
                    var foxChild = new GameObject("MockFoxChild");
                    foxChild.transform.SetParent(botHsin.transform, false);
                    foxFoot = foxChild.AddComponent<HsinFoxFootIK>();
                    foxHead = foxChild.AddComponent<HsinFoxHeadLookIK>();
                }
                foxFoot.enabled = true;
                if (foxHead != null)
                {
                    foxHead.cameraTransform = null;
                    foxHead.enabled = true;
                }

                // 30m (> footIkRadius 15m): tắt hoàn toàn cả Fox FootIK và Fox HeadLookIK của bot
                streaming.ForceRefreshImmediate();
                Assert.IsFalse(foxFoot.enabled, "Bot ở 30m (> footIkRadius) phải tắt HsinFoxFootIK để tránh SphereCast/IK lãng phí.");
                if (foxHead != null)
                    Assert.IsFalse(foxHead.enabled, "Bot không có camera phải tắt HsinFoxHeadLookIK.");

                // Tiến vào 6m (<= footIkRadius 15m): bật lại Fox FootIK cho bot gần, nhưng vẫn giữ tắt Fox HeadLookIK vì bot không theo camera local
                botHsin.transform.position = new Vector3(6f, 0f, 0f);
                streaming.ForceRefreshImmediate();
                Assert.IsTrue(foxFoot.enabled, "Bot tiến vào trong footIkRadius phải bật lại HsinFoxFootIK.");
                if (foxHead != null)
                    Assert.IsFalse(foxHead.enabled, "Bot ở gần nhưng không có cameraTransform vẫn phải tắt HsinFoxHeadLookIK.");
            }
            finally
            {
                Object.DestroyImmediate(botHsin);
                Object.DestroyImmediate(localGo);
                Object.DestroyImmediate(managerGo);
                MatchManager.SetMatchLoading(prevLoading);
            }
        }

        [Test]
        public static void Test_VramSafeStreamingBudgetAndHdrpPresetOptimizations()
        {
            // Kiểm tra giới hạn ngân sách Texture Streaming cho GPU 4GB VRAM (như GTX 1050 Ti)
            Assert.LessOrEqual(GraphicsQualityController.ComputeSafeVramStreamingBudgetMB(900f, 4017), 768f,
                "GPU 4GB VRAM phải tự kẹp ngân sách Texture Streaming <= 768 MB để tránh tràn sang RAM PCIe.");
            Assert.AreEqual(384f, GraphicsQualityController.ComputeSafeVramStreamingBudgetMB(384f, 4017), 0.01f,
                "Mức Mượt (384 MB) không được bị nâng lên trên GPU 4GB.");
            Assert.AreEqual(900f, GraphicsQualityController.ComputeSafeVramStreamingBudgetMB(900f, 8192), 0.01f,
                "GPU >= 8GB VRAM giữ nguyên ngân sách 900 MB.");

            GraphicsQualityLevel[] levels =
            {
                GraphicsQualityLevel.Smooth,
                GraphicsQualityLevel.Low,
                GraphicsQualityLevel.Medium,
                GraphicsQualityLevel.High
            };
            for (int i = 0; i < levels.Length; i++)
            {
                GraphicsQualityController.QualityPresetConfig cfg = GraphicsQualityController.GetPresetConfig(levels[i]);
                Assert.AreEqual(1, cfg.magicaMaxStepsPerFrame, $"Preset {levels[i]} phải giới hạn magicaMaxStepsPerFrame = 1 để chống vòng xoáy tụt FPS.");
                Assert.GreaterOrEqual(cfg.waterTriangleSize, 40f, $"Preset {levels[i]} phải tăng waterTriangleSize >= 40 để giảm số đỉnh Ocean.");
                Assert.Greater(cfg.terrainBasemapDistance, 0f, $"Preset {levels[i]} phải đặt terrainBasemapDistance hợp lệ.");
                Assert.AreEqual(ShadowCastingMode.Off, cfg.terrainShadowCasting, $"Preset {levels[i]} nên tắt heightmap terrainShadowCasting để tiết kiệm pass bóng.");
            }

            GraphicsQualityController.QualityPresetConfig high = GraphicsQualityController.GetPresetConfig(GraphicsQualityLevel.High);
            Assert.IsFalse(high.waterTessellation, "Preset Cao phải tắt Water Tessellation để không gây nghẽn GPU tầm trung.");
            Assert.IsFalse(high.enableLocalVolumetricFog, "Preset Cao phải tắt LocalVolumetricFog 9999m toàn bản đồ.");
        }

        private static GameObject CreateMockEntity(string entityName, Vector3 position, bool isLocal)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = entityName;
            go.transform.position = position;
            PlayerEntity entity = go.AddComponent<PlayerEntity>();
            entity.Configure(entityName, isLocal ? 1 : 2, isLocal, 100);
            return go;
        }
    }
}
