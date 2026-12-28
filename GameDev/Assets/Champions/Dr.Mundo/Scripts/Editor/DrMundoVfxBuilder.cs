#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Game.Champions.DrMundo.Editor
{
    /// <summary>
    /// Tạo trọn bộ 9 VFX Prefab HDRP mang đậm phong cách Dr. Mundo Giám Đốc từ texture & mesh particle gốc của Riot:
    /// - VFX_AttackSlash: Vệt quật cặp + giấy tờ bay tung tóe
    /// - VFX_AttackHit: Nổ va chạm + tia lửa xanh/vàng + giấy bay
    /// - VFX_Q_Trail (gắn trực tiếp vào BriefcaseProjectile.prefab): Hào quang logo giám đốc + giấy 3D + tia điện
    /// - VFX_Q_Hit: Flash va chạm cặp + giấy tờ + ký hiệu $ xanh hồi máu
    /// - VFX_Q_GroundMiss: Khói bụi & giấy rơi khi ném trượt
    /// - VFX_E_Slam: Vòng sóng Stonks Grid + tia sét Heart Zapper + vết nứt đất + khói đá văn phòng + ký hiệu $
    /// - VFX_R_Cast: Đồ thị STONKS bùng nổ + mũi tên tăng trưởng + luồng sáng + mưa tiền xu 3D & dấu $
    /// - VFX_R_Aura: Vòng hào quang xanh-tím liên tục 8s + mũi tên & ký hiệu $ hồi máu bay lên
    /// - VFX_CarSprint: Đèn pha xe giám đốc + vệt lốp xe + khói ống xả khi nhấn Shift lái xe
    /// - VFX_Recall: Vòng lưới chứng khoán xoay + dấu $ bay lên khi biến về (B)
    /// </summary>
    [InitializeOnLoad]
    public static class DrMundoVfxBuilder
    {
        private const string FlagRelativePath = "Temp/run_drmundo_vfx.flag";
        private const string LogRelativePath = "Logs/DrMundoVfxSetup.log";

        private const string Root = "Assets/Champions/Dr.Mundo";
        private const string VfxRoot = Root + "/VFX";
        private const string VfxTexDir = VfxRoot + "/Textures";
        private const string VfxMeshDir = VfxRoot + "/Meshes";
        private const string VfxMatDir = VfxRoot + "/Materials";
        private const string HeroPrefabPath = Root + "/Dr.Mundo.prefab";
        private const string BriefcasePrefabPath = Root + "/Prefab/BriefcaseProjectile.prefab";

        private static double _nextPollTime;

        static DrMundoVfxBuilder()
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
            BuildAllVfx(interactive: false);
        }

        [MenuItem("Tools/Dr.Mundo/Build Corporate Mundo HDRP VFX")]
        public static void BuildAllVfxMenu()
        {
            BuildAllVfx(interactive: true);
        }

        public static void BuildAllVfx(bool interactive)
        {
            var log = new StringBuilder();
            log.AppendLine($"=== DrMundoVfxBuilder Run @ {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");

            try
            {
                EnsureFolder(VfxMatDir);

                Shader vfxShader = Shader.Find("AoV/HDRP VFX Basic");
                if (vfxShader == null)
                    vfxShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Champions/Nakroth/Shaders/AoV_HDRP_VFX_Basic.shader");
                if (vfxShader == null)
                    throw new InvalidOperationException("Không tìm thấy shader 'AoV/HDRP VFX Basic'!");

                log.AppendLine($"Using VFX Shader: {vfxShader.name} (hasError={ShaderUtil.ShaderHasError(vfxShader)})");

                // Load 3D Riot particle meshes
                Mesh meshPaper = LoadMesh("drmundo_skin03_q_paper01.obj");
                Mesh meshCoins = LoadMesh("drmundo_skin03_r_coins.obj");
                log.AppendLine($"Loaded 3D VFX meshes: paper={(meshPaper != null)}, coins={(meshCoins != null)}");

                // Ensure every VFX texture has AlphaIsTransparency=true and Clamp wrap (no edge bleed or box borders)
                ConfigureAllVfxTextures(log);

                // Create HDRP VFX materials from Riot's extracted Corporate Mundo textures.
                // NOTE: Almost all Riot PNGs store transparency in tex.a (with non-black RGB in empty corners like tradearrow/bolts/q_glow),
                // so lumaAlpha MUST be false except for opaque black-background textures (bigglow02, wukong_skin03_sparkles).
                Material matTrailSlash = CreateVfxMat(vfxShader, "Mat_AttackSlash", "drmundo_base_ba_trail.png", new Color(0.68f, 0.35f, 1.0f, 1f), additive: true, lumaAlpha: false, brightness: 1.5f);
                Material matBaHit = CreateVfxMat(vfxShader, "Mat_AttackHit", "drmundo_skin03_ba_tar_erode.png", new Color(0.75f, 0.48f, 1.0f, 1f), additive: true, lumaAlpha: false, brightness: 1.7f);
                Material matSparkBlue = CreateVfxMat(vfxShader, "Mat_SparkBlue", "hit_spark_blue.png", new Color(0.35f, 0.95f, 1.0f, 1f), additive: true, lumaAlpha: false, brightness: 1.8f);
                Material matPapers = CreateVfxMat(vfxShader, "Mat_Papers", "drmundo_skin03_q_papers.png", Color.white, additive: false, lumaAlpha: false, brightness: 1.0f);
                Material matQGlow = CreateVfxMat(vfxShader, "Mat_QGlow", "drmundo_skin03_q_glow_01.png", new Color(0.32f, 1.0f, 0.55f, 1f), additive: true, lumaAlpha: false, brightness: 1.6f);
                Material matQLogo = CreateVfxMat(vfxShader, "Mat_QLogo", "drmundo_skin03_q_briefcase_logo_flash.png", new Color(0.42f, 1.0f, 0.58f, 1f), additive: true, lumaAlpha: false, brightness: 1.8f);
                Material matQHitFlash = CreateVfxMat(vfxShader, "Mat_QHitFlash", "drmundo_skin03_q_tar_flash.png", new Color(0.40f, 1.0f, 0.58f, 1f), additive: true, lumaAlpha: false, brightness: 1.9f);
                Material matCashUp = CreateVfxMat(vfxShader, "Mat_CashSignUp", "drmundo_skin03_w_cash_sign_up.png", new Color(0.30f, 1.0f, 0.45f, 1f), additive: true, lumaAlpha: false, brightness: 1.6f);
                Material matWGrid = CreateVfxMat(vfxShader, "Mat_WGrid", "drmundo_base_p_deflectionripples.png", new Color(0.28f, 0.85f, 1.0f, 0.95f), additive: true, lumaAlpha: false, brightness: 1.7f);
                Material matStonkLines = CreateVfxMat(vfxShader, "Mat_StonkLines", "drmundo_skin03_w_stonk_lines.png", new Color(0.25f, 1.0f, 0.55f, 1f), additive: true, lumaAlpha: false, brightness: 1.7f);
                Material matBolts = CreateVfxMat(vfxShader, "Mat_Bolts", "bolts_tar_01.png", new Color(0.45f, 0.82f, 1.0f, 1f), additive: true, lumaAlpha: false, brightness: 1.9f);
                Material matWHitFlare = CreateVfxMat(vfxShader, "Mat_WHitFlare", "drmundo_skin03_w_hit_flare.png", new Color(0.55f, 0.78f, 1.0f, 1f), additive: true, lumaAlpha: false, brightness: 1.8f);
                Material matGroundCrack = CreateVfxMat(vfxShader, "Mat_GroundCrack", "drmundo_skin03_e_ripped_ground_trail.png", new Color(0.85f, 0.72f, 1.0f, 0.95f), additive: false, lumaAlpha: false, brightness: 1.0f);
                Material matSmoke = CreateVfxMat(vfxShader, "Mat_Smoke", "drmundo_skin03_e_smoke.png", new Color(0.75f, 0.78f, 0.85f, 0.65f), additive: false, lumaAlpha: false, brightness: 0.9f);
                Material matRocks = CreateVfxMat(vfxShader, "Mat_Rocks", "drmundo_skin03_e_rocks_2x2.png", new Color(0.75f, 0.72f, 0.80f, 1f), additive: false, lumaAlpha: false, brightness: 0.95f);
                Material matRGraph = CreateVfxMat(vfxShader, "Mat_RGraph", "drmundo_skin03_r_graph.png", new Color(0.22f, 1.0f, 0.45f, 1f), additive: true, lumaAlpha: false, brightness: 1.7f);
                Material matRGraphLine = CreateVfxMat(vfxShader, "Mat_RGraphLine", "drmundo_skin03_r_graphline.png", new Color(0.35f, 1.0f, 0.50f, 1f), additive: true, lumaAlpha: false, brightness: 1.8f);
                Material matRArrow = CreateVfxMat(vfxShader, "Mat_RTradeArrow", "drmundo_skin03_r_tradearrow.png", new Color(0.28f, 1.0f, 0.48f, 1f), additive: true, lumaAlpha: false, brightness: 1.6f);
                Material matRRays = CreateVfxMat(vfxShader, "Mat_RRays", "bigglow02.png", new Color(0.35f, 1.0f, 0.55f, 1f), additive: true, lumaAlpha: true, brightness: 1.6f);
                Material matCoins = CreateVfxMat(vfxShader, "Mat_Coins", "drmundo_skin03_w_glow_pixel.png", new Color(1.0f, 0.84f, 0.22f, 1f), additive: true, lumaAlpha: false, brightness: 1.5f);
                Material matAuraSelf = CreateVfxMat(vfxShader, "Mat_AuraSelf", "aura_self.png", new Color(0.30f, 1.0f, 0.52f, 0.9f), additive: true, lumaAlpha: false, brightness: 1.45f);
                Material matSparkles = CreateVfxMat(vfxShader, "Mat_Sparkles", "wukong_skin03_sparkles.png", new Color(0.60f, 1.0f, 0.72f, 1f), additive: true, lumaAlpha: true, brightness: 1.7f);
                Material matHeadlights = CreateVfxMat(vfxShader, "Mat_Headlights", "drmundo_skin03_corporate_headlights.png", new Color(1.0f, 0.95f, 0.65f, 0.85f), additive: true, lumaAlpha: false, brightness: 1.4f);
                Material matTires = CreateVfxMat(vfxShader, "Mat_TireTreads", "drmundo_skin03_corporate_tiretreads.png", new Color(0.22f, 0.20f, 0.24f, 0.70f), additive: false, lumaAlpha: false, brightness: 0.75f);

                // Build all 10 VFX prefabs!
                GameObject vfxAttackSlash = BuildAttackSlashVfx(matTrailSlash, matPapers, matSparkles, meshPaper, log);
                GameObject vfxAttackHit = BuildAttackHitVfx(matBaHit, matSparkBlue, matPapers, meshPaper, log);
                GameObject vfxQTrail = BuildQTrailVfx(matQGlow, matQLogo, matPapers, matSparkBlue, meshPaper, log);
                GameObject vfxQHit = BuildQHitVfx(matQHitFlash, matCashUp, matPapers, matSparkBlue, meshPaper, log);
                GameObject vfxQMiss = BuildQMissVfx(matSmoke, matPapers, meshPaper, log);
                GameObject vfxESlam = BuildESlamVfx(matWGrid, matStonkLines, matBolts, matWHitFlare, matGroundCrack, matSmoke, matRocks, matCashUp, log);
                GameObject vfxRCast = BuildRCastVfx(matRGraph, matRGraphLine, matRArrow, matRRays, matCashUp, matCoins, meshCoins, log);
                GameObject vfxRAura = BuildRAuraVfx(matAuraSelf, matRArrow, matCashUp, matSparkles, log);
                GameObject vfxCarSprint = BuildCarSprintVfx(matHeadlights, matTires, matSmoke, log);
                GameObject vfxRecall = BuildRecallVfx(matWGrid, matRGraphLine, matCashUp, matSparkles, log);

                // Attach VFX_Q_Trail to BriefcaseProjectile.prefab
                WireBriefcaseTrail(vfxQTrail, log);

                // Wire all 9 VFX prefabs onto Dr.Mundo.prefab
                WireHeroVfx(vfxAttackSlash, vfxAttackHit, vfxQHit, vfxQMiss, vfxESlam, vfxRCast, vfxRAura, vfxCarSprint, vfxRecall, log);

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                ChampionCatalog.EnsureCatalogAsset();

                log.AppendLine("SUCCESS: All Corporate Mundo HDRP VFX built & wired cleanly.");
            }
            catch (Exception ex)
            {
                log.AppendLine("ERROR: " + ex);
                Debug.LogError("[DrMundoVfxBuilder] " + ex);
            }

            WriteLog(log.ToString());
            Debug.Log(log.ToString());

            if (interactive)
            {
                EditorUtility.DisplayDialog("Dr. Mundo VFX Builder", "Đã tạo & gắn trọn bộ 10 VFX HDRP cho Dr. Mundo Giám Đốc!\nChi tiết tại: " + LogRelativePath, "OK");
            }
        }

        // ==================== VFX PREFAB BUILDERS ====================

        private static GameObject BuildAttackSlashVfx(Material matSlash, Material matPapers, Material matSparkles, Mesh meshPaper, StringBuilder log)
        {
            var root = new GameObject("VFX_AttackSlash");
            try
            {
                // 1. Horizontal briefcase slash arc
                var slash = AddPs(root, "SlashArc", matSlash, loop: false, duration: 0.45f);
                var m = slash.main;
                m.startLifetime = 0.28f;
                m.startSpeed = 0f;
                m.startSize = 2.6f;
                m.startColor = new Color(0.82f, 0.55f, 1.0f, 1f);
                SetBurst(slash, 1);
                var rend = slash.GetComponent<ParticleSystemRenderer>();
                rend.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
                SetSizeCurve(slash, 0.55f, 1.25f);
                SetAlphaFade(slash, 1f, 0f);
                var rot = slash.rotationOverLifetime;
                rot.enabled = true;
                rot.z = new ParticleSystem.MinMaxCurve(4.5f);

                // 2. Flying office papers from briefcase slap
                var papers = AddPs(root, "FlyingPapers", matPapers, loop: false, duration: 0.5f);
                var pm = papers.main;
                pm.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.75f);
                pm.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 4.8f);
                pm.startSize = new ParticleSystem.MinMaxCurve(0.32f, 0.52f);
                pm.gravityModifier = 0.35f;
                pm.startRotation3D = true;
                SetBurst(papers, 6);
                SetConeShape(papers, 45f, 0.35f);
                ConfigurePaperRenderer(papers, meshPaper);
                SetAlphaFade(papers, 1f, 0f);

                // 3. Sparkles
                var sp = AddPs(root, "Sparkles", matSparkles, loop: false, duration: 0.4f);
                var sm = sp.main;
                sm.startLifetime = 0.35f;
                sm.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 4.0f);
                sm.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.34f);
                sm.startColor = new Color(0.45f, 1.0f, 0.65f, 1f);
                SetBurst(sp, 8);
                SetSphereShape(sp, 0.55f);
                SetAlphaFade(sp, 1f, 0f);

                return SaveVfxPrefab(root, "VFX_AttackSlash.prefab", log);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static GameObject BuildAttackHitVfx(Material matHit, Material matSpark, Material matPapers, Mesh meshPaper, StringBuilder log)
        {
            var root = new GameObject("VFX_AttackHit");
            try
            {
                var burst = AddPs(root, "HitFlash", matHit, loop: false, duration: 0.5f);
                var bm = burst.main;
                bm.startLifetime = 0.26f;
                bm.startSpeed = 0f;
                bm.startSize = 1.65f;
                bm.startColor = new Color(0.85f, 0.55f, 1.0f, 1f);
                SetBurst(burst, 1);
                SetSizeCurve(burst, 0.4f, 1.3f);
                SetAlphaFade(burst, 1f, 0f);

                var sparks = AddPs(root, "Sparks", matSpark, loop: false, duration: 0.5f);
                var sm = sparks.main;
                sm.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.40f);
                sm.startSpeed = new ParticleSystem.MinMaxCurve(3.5f, 7.5f);
                sm.startSize = new ParticleSystem.MinMaxCurve(0.22f, 0.42f);
                SetBurst(sparks, 10);
                SetSphereShape(sparks, 0.25f);
                var sr = sparks.GetComponent<ParticleSystemRenderer>();
                sr.renderMode = ParticleSystemRenderMode.Stretch;
                sr.lengthScale = 2.0f;
                SetAlphaFade(sparks, 1f, 0f);

                var papers = AddPs(root, "HitPapers", matPapers, loop: false, duration: 0.6f);
                var pm = papers.main;
                pm.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.8f);
                pm.startSpeed = new ParticleSystem.MinMaxCurve(2.0f, 5.0f);
                pm.startSize = new ParticleSystem.MinMaxCurve(0.30f, 0.50f);
                pm.gravityModifier = 0.45f;
                SetBurst(papers, 5);
                SetSphereShape(papers, 0.3f);
                ConfigurePaperRenderer(papers, meshPaper);
                SetAlphaFade(papers, 1f, 0f);

                return SaveVfxPrefab(root, "VFX_AttackHit.prefab", log);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static GameObject BuildQTrailVfx(Material matQGlow, Material matQLogo, Material matPapers, Material matSpark, Mesh meshPaper, StringBuilder log)
        {
            var root = new GameObject("VFX_Q_Trail");
            try
            {
                // 1. Glowing corporate aura around spinning briefcase
                var glow = AddPs(root, "BriefcaseGlow", matQGlow, loop: true, duration: 1.0f);
                var gm = glow.main;
                gm.startLifetime = 0.22f;
                gm.startSpeed = 0f;
                gm.startSize = 1.45f;
                gm.simulationSpace = ParticleSystemSimulationSpace.World;
                var ge = glow.emission;
                ge.rateOverTime = 24f;
                SetSizeCurve(glow, 1.0f, 0.25f);
                SetAlphaFade(glow, 0.9f, 0f);

                // 2. Corporate Logo core pulse
                var logo = AddPs(root, "LogoPulse", matQLogo, loop: true, duration: 1.0f);
                var lm = logo.main;
                lm.startLifetime = 0.25f;
                lm.startSpeed = 0f;
                lm.startSize = 1.05f;
                lm.simulationSpace = ParticleSystemSimulationSpace.Local;
                var le = logo.emission;
                le.rateOverTime = 10f;
                SetAlphaFade(logo, 0.85f, 0f);

                // 3. Flying office papers trailing behind thrown briefcase
                var papers = AddPs(root, "PaperTrail", matPapers, loop: true, duration: 1.0f);
                var pm = papers.main;
                pm.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.75f);
                pm.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.2f);
                pm.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.55f);
                pm.gravityModifier = 0.25f;
                pm.simulationSpace = ParticleSystemSimulationSpace.World;
                var pe = papers.emission;
                pe.rateOverTime = 22f;
                SetSphereShape(papers, 0.35f);
                ConfigurePaperRenderer(papers, meshPaper);
                SetAlphaFade(papers, 1f, 0f);

                // 4. Electric sparks
                var sp = AddPs(root, "TrailSparks", matSpark, loop: true, duration: 1.0f);
                var sm = sp.main;
                sm.startLifetime = 0.25f;
                sm.startSpeed = new ParticleSystem.MinMaxCurve(1.0f, 3.0f);
                sm.startSize = new ParticleSystem.MinMaxCurve(0.16f, 0.28f);
                sm.simulationSpace = ParticleSystemSimulationSpace.World;
                var se = sp.emission;
                se.rateOverTime = 26f;
                SetSphereShape(sp, 0.35f);
                SetAlphaFade(sp, 1f, 0f);

                return SaveVfxPrefab(root, "VFX_Q_Trail.prefab", log);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static GameObject BuildQHitVfx(Material matFlash, Material matCash, Material matPapers, Material matSpark, Mesh meshPaper, StringBuilder log)
        {
            var root = new GameObject("VFX_Q_Hit");
            try
            {
                var flash = AddPs(root, "ImpactFlash", matFlash, loop: false, duration: 0.6f);
                var fm = flash.main;
                fm.startLifetime = 0.34f;
                fm.startSpeed = 0f;
                fm.startSize = 2.4f;
                SetBurst(flash, 1);
                SetSizeCurve(flash, 0.35f, 1.35f);
                SetAlphaFade(flash, 1f, 0f);

                var cash = AddPs(root, "CashBurst", matCash, loop: false, duration: 0.8f);
                var cm = cash.main;
                cm.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 0.90f);
                cm.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 5.2f);
                cm.startSize = new ParticleSystem.MinMaxCurve(0.45f, 0.72f);
                cm.gravityModifier = -0.25f;
                SetBurst(cash, 7);
                SetSphereShape(cash, 0.45f);
                SetAlphaFade(cash, 1f, 0f);

                var papers = AddPs(root, "PaperExplosion", matPapers, loop: false, duration: 0.9f);
                var pm = papers.main;
                pm.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.0f);
                pm.startSpeed = new ParticleSystem.MinMaxCurve(3.2f, 6.8f);
                pm.startSize = new ParticleSystem.MinMaxCurve(0.38f, 0.60f);
                pm.gravityModifier = 0.55f;
                SetBurst(papers, 12);
                SetSphereShape(papers, 0.35f);
                ConfigurePaperRenderer(papers, meshPaper);
                SetAlphaFade(papers, 1f, 0f);

                var sp = AddPs(root, "HitSparks", matSpark, loop: false, duration: 0.5f);
                var sm = sp.main;
                sm.startLifetime = 0.35f;
                sm.startSpeed = new ParticleSystem.MinMaxCurve(4.0f, 9.0f);
                sm.startSize = new ParticleSystem.MinMaxCurve(0.22f, 0.40f);
                SetBurst(sp, 14);
                SetSphereShape(sp, 0.25f);
                sp.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.Stretch;
                SetAlphaFade(sp, 1f, 0f);

                return SaveVfxPrefab(root, "VFX_Q_Hit.prefab", log);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static GameObject BuildQMissVfx(Material matSmoke, Material matPapers, Mesh meshPaper, StringBuilder log)
        {
            var root = new GameObject("VFX_Q_GroundMiss");
            try
            {
                var smoke = AddPs(root, "DustPuff", matSmoke, loop: false, duration: 0.7f);
                var sm = smoke.main;
                sm.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.75f);
                sm.startSpeed = new ParticleSystem.MinMaxCurve(1.0f, 2.5f);
                sm.startSize = new ParticleSystem.MinMaxCurve(0.8f, 1.4f);
                SetBurst(smoke, 6);
                SetSphereShape(smoke, 0.3f);
                SetSizeCurve(smoke, 0.6f, 1.5f);
                SetAlphaFade(smoke, 0.7f, 0f);

                var papers = AddPs(root, "ScatteredPapers", matPapers, loop: false, duration: 0.8f);
                var pm = papers.main;
                pm.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 0.9f);
                pm.startSpeed = new ParticleSystem.MinMaxCurve(1.8f, 4.0f);
                pm.startSize = new ParticleSystem.MinMaxCurve(0.32f, 0.50f);
                pm.gravityModifier = 0.5f;
                SetBurst(papers, 8);
                SetSphereShape(papers, 0.3f);
                ConfigurePaperRenderer(papers, meshPaper);
                SetAlphaFade(papers, 1f, 0f);

                return SaveVfxPrefab(root, "VFX_Q_GroundMiss.prefab", log);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static GameObject BuildESlamVfx(
            Material matWGrid, Material matStonks, Material matBolts, Material matFlare,
            Material matCrack, Material matSmoke, Material matRocks, Material matCash, StringBuilder log)
        {
            var root = new GameObject("VFX_E_Slam");
            try
            {
                // 1. Expanding neon Stonks Grid shockwave on ground (radius ~3.6m -> diameter 7.2m)
                var grid = AddPs(root, "StonksGridWave", matWGrid, loop: false, duration: 0.9f);
                var gm = grid.main;
                gm.startLifetime = 0.65f;
                gm.startSpeed = 0f;
                gm.startSize = 7.2f;
                SetBurst(grid, 1);
                grid.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.HorizontalBillboard;
                SetSizeCurve(grid, 0.25f, 1.05f);
                SetAlphaFade(grid, 1f, 0f);

                // 2. Ground crack decal
                var crack = AddPs(root, "GroundCrack", matCrack, loop: false, duration: 1.5f);
                var cm = crack.main;
                cm.startLifetime = 1.35f;
                cm.startSpeed = 0f;
                cm.startSize = 5.4f;
                SetBurst(crack, 1);
                crack.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.HorizontalBillboard;
                SetAlphaFade(crack, 0.95f, 0f);

                // 3. Electric Heart Zapper Stonk Lines & Bolts
                var bolts = AddPs(root, "ElectricBolts", matBolts, loop: false, duration: 0.7f);
                var bm = bolts.main;
                bm.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.45f);
                bm.startSpeed = new ParticleSystem.MinMaxCurve(2.0f, 5.5f);
                bm.startSize = new ParticleSystem.MinMaxCurve(1.1f, 2.0f);
                SetBurst(bolts, 12);
                SetCircleShape(bolts, 2.2f);
                SetAlphaFade(bolts, 1f, 0f);

                var stonk = AddPs(root, "StonkSurge", matStonks, loop: false, duration: 0.8f);
                var stm = stonk.main;
                stm.startLifetime = 0.55f;
                stm.startSpeed = 2.0f;
                stm.startSize = 3.8f;
                SetBurst(stonk, 3);
                SetCircleShape(stonk, 1.5f);
                SetAlphaFade(stonk, 1f, 0f);

                // 4. Center electric impact flare
                var flare = AddPs(root, "CenterFlare", matFlare, loop: false, duration: 0.5f);
                var fm = flare.main;
                fm.startLifetime = 0.35f;
                fm.startSpeed = 0f;
                fm.startSize = 4.6f;
                SetBurst(flare, 1);
                SetSizeCurve(flare, 0.4f, 1.25f);
                SetAlphaFade(flare, 1f, 0f);

                // 5. Flying office rocks & smoke ring
                var rocks = AddPs(root, "DebrisRocks", matRocks, loop: false, duration: 1.0f);
                var rm = rocks.main;
                rm.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 0.95f);
                rm.startSpeed = new ParticleSystem.MinMaxCurve(4.5f, 9.0f);
                rm.startSize = new ParticleSystem.MinMaxCurve(0.32f, 0.62f);
                rm.gravityModifier = 1.6f;
                SetBurst(rocks, 16);
                SetConeShape(rocks, 55f, 1.4f);
                var rSheet = rocks.textureSheetAnimation;
                rSheet.enabled = true; rSheet.numTilesX = 2; rSheet.numTilesY = 2;
                SetAlphaFade(rocks, 1f, 0f);

                var smoke = AddPs(root, "ImpactSmoke", matSmoke, loop: false, duration: 1.1f);
                var sm = smoke.main;
                sm.startLifetime = new ParticleSystem.MinMaxCurve(0.65f, 1.05f);
                sm.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 4.8f);
                sm.startSize = new ParticleSystem.MinMaxCurve(1.2f, 2.2f);
                SetBurst(smoke, 12);
                SetCircleShape(smoke, 1.8f);
                SetSizeCurve(smoke, 0.7f, 1.6f);
                SetAlphaFade(smoke, 0.75f, 0f);

                // 6. Floating $ heal signs
                var cash = AddPs(root, "CashBurst", matCash, loop: false, duration: 0.9f);
                var cam = cash.main;
                cam.startLifetime = new ParticleSystem.MinMaxCurve(0.65f, 1.05f);
                cam.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 5.0f);
                cam.startSize = new ParticleSystem.MinMaxCurve(0.50f, 0.80f);
                cam.gravityModifier = -0.35f;
                SetBurst(cash, 9);
                SetCircleShape(cash, 1.8f);
                SetAlphaFade(cash, 1f, 0f);

                return SaveVfxPrefab(root, "VFX_E_Slam.prefab", log);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static GameObject BuildRCastVfx(
            Material matGraph, Material matGraphLine, Material matArrow, Material matRays,
            Material matCash, Material matCoins, Mesh meshCoins, StringBuilder log)
        {
            var root = new GameObject("VFX_R_Cast");
            try
            {
                // 1. Huge glowing STONKS ground ring
                var graph = AddPs(root, "StonksGraphRing", matGraph, loop: false, duration: 1.5f);
                var gm = graph.main;
                gm.startLifetime = 1.25f;
                gm.startSpeed = 0f;
                gm.startSize = 8.4f;
                SetBurst(graph, 1);
                graph.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.HorizontalBillboard;
                SetSizeCurve(graph, 0.25f, 1.1f);
                SetAlphaFade(graph, 1f, 0f);

                // 2. Rising neon Stonks Graph Lines
                var gline = AddPs(root, "RisingGraphLines", matGraphLine, loop: false, duration: 1.2f);
                var glm = gline.main;
                glm.startLifetime = 0.95f;
                glm.startSpeed = 2.8f;
                glm.startSize = 3.2f;
                SetBurst(gline, 5);
                SetCircleShape(gline, 1.6f);
                SetAlphaFade(gline, 1f, 0f);

                // 3. Vertical Green Rays pillar
                var rays = AddPs(root, "UltLightRays", matRays, loop: false, duration: 1.2f);
                var rym = rays.main;
                rym.startLifetime = 0.85f;
                rym.startSpeed = 1.5f;
                rym.startSize = 4.5f;
                SetBurst(rays, 4);
                SetCircleShape(rays, 0.8f);
                SetAlphaFade(rays, 1f, 0f);

                // 4. Rising STONKS Trade Arrows
                var arrows = AddPs(root, "TradeArrowsUp", matArrow, loop: false, duration: 1.4f);
                var am = arrows.main;
                am.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.3f);
                am.startSpeed = new ParticleSystem.MinMaxCurve(3.5f, 6.5f);
                am.startSize = new ParticleSystem.MinMaxCurve(0.75f, 1.25f);
                SetBurst(arrows, 14);
                SetConeShape(arrows, 25f, 1.8f);
                SetAlphaFade(arrows, 1f, 0f);

                // 5. Fountain of $ signs
                var cash = AddPs(root, "CashFountain", matCash, loop: false, duration: 1.4f);
                var cm = cash.main;
                cm.startLifetime = new ParticleSystem.MinMaxCurve(0.85f, 1.4f);
                cm.startSpeed = new ParticleSystem.MinMaxCurve(3.5f, 7.0f);
                cm.startSize = new ParticleSystem.MinMaxCurve(0.55f, 0.95f);
                cm.gravityModifier = 0.25f;
                SetBurst(cash, 16);
                SetConeShape(cash, 35f, 1.2f);
                SetAlphaFade(cash, 1f, 0f);

                // 6. 3D Gold Coins explosion (using Riot's drmundo_skin03_r_coins.obj!)
                var coins = AddPs(root, "GoldCoins3D", matCoins, loop: false, duration: 1.5f);
                var cnm = coins.main;
                cnm.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.45f);
                cnm.startSpeed = new ParticleSystem.MinMaxCurve(4.5f, 8.5f);
                cnm.startSize = new ParticleSystem.MinMaxCurve(0.45f, 0.80f);
                cnm.gravityModifier = 1.4f;
                cnm.startRotation3D = true;
                SetBurst(coins, 18);
                SetConeShape(coins, 42f, 0.8f);
                if (meshCoins != null)
                {
                    var cr = coins.GetComponent<ParticleSystemRenderer>();
                    cr.renderMode = ParticleSystemRenderMode.Mesh;
                    cr.mesh = meshCoins;
                }
                SetAlphaFade(coins, 1f, 0f);

                return SaveVfxPrefab(root, "VFX_R_Cast.prefab", log);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static GameObject BuildRAuraVfx(Material matAura, Material matArrow, Material matCash, Material matSparkles, StringBuilder log)
        {
            var root = new GameObject("VFX_R_Aura");
            try
            {
                // 1. Pulsing ground aura under Corporate Mundo during 8s Ult
                var aura = AddPs(root, "GroundAura", matAura, loop: true, duration: 1.5f);
                var am = aura.main;
                am.startLifetime = 1.1f;
                am.startSpeed = 0f;
                am.startSize = 3.4f;
                am.simulationSpace = ParticleSystemSimulationSpace.Local;
                var ae = aura.emission; ae.rateOverTime = 2.5f;
                aura.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.HorizontalBillboard;
                aura.transform.localPosition = new Vector3(0f, 0.08f, 0f);
                SetSizeCurve(aura, 0.85f, 1.18f);
                SetAlphaFade(aura, 0.75f, 0f);

                // 2. Continuously rising green Trade Arrows (Maximum Dosage regen visual!)
                var arrows = AddPs(root, "RisingTradeArrows", matArrow, loop: true, duration: 1.0f);
                var arm = arrows.main;
                arm.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.2f);
                arm.startSpeed = new ParticleSystem.MinMaxCurve(1.8f, 3.2f);
                arm.startSize = new ParticleSystem.MinMaxCurve(0.45f, 0.75f);
                arm.simulationSpace = ParticleSystemSimulationSpace.World;
                var are = arrows.emission; are.rateOverTime = 8f;
                SetConeShape(arrows, 10f, 1.15f);
                SetAlphaFade(arrows, 0.95f, 0f);

                // 3. Rising green $ heal signs
                var cash = AddPs(root, "HealingCashSigns", matCash, loop: true, duration: 1.0f);
                var cm = cash.main;
                cm.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.3f);
                cm.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 2.8f);
                cm.startSize = new ParticleSystem.MinMaxCurve(0.38f, 0.62f);
                cm.simulationSpace = ParticleSystemSimulationSpace.World;
                var ce = cash.emission; ce.rateOverTime = 7f;
                SetConeShape(cash, 12f, 1.05f);
                SetAlphaFade(cash, 0.95f, 0f);

                // 4. Corporate Overdrive sparkles
                var sp = AddPs(root, "OverdriveSparkles", matSparkles, loop: true, duration: 1.0f);
                var sm = sp.main;
                sm.startLifetime = 0.75f;
                sm.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.0f);
                sm.startSize = new ParticleSystem.MinMaxCurve(0.22f, 0.38f);
                sm.simulationSpace = ParticleSystemSimulationSpace.World;
                var se = sp.emission; se.rateOverTime = 16f;
                SetSphereShape(sp, 1.15f);
                sp.transform.localPosition = new Vector3(0f, 1.1f, 0f);
                SetAlphaFade(sp, 1f, 0f);

                return SaveVfxPrefab(root, "VFX_R_Aura.prefab", log);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static GameObject BuildCarSprintVfx(Material matHeadlights, Material matTires, Material matSmoke, StringBuilder log)
        {
            var root = new GameObject("VFX_CarSprint");
            try
            {
                // 1. Headlight beams projecting in front of the Corporate Car
                var lights = AddPs(root, "Headlights", matHeadlights, loop: true, duration: 1.0f);
                var lm = lights.main;
                lm.startLifetime = 0.25f;
                lm.startSpeed = 0f;
                lm.startSize = 2.4f;
                lm.simulationSpace = ParticleSystemSimulationSpace.Local;
                var le = lights.emission; le.rateOverTime = 8f;
                lights.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.HorizontalBillboard;
                lights.transform.localPosition = new Vector3(0f, 0.14f, 1.75f);
                SetAlphaFade(lights, 0.65f, 0.15f);

                // 2. Tire tread skid marks left behind in world space
                var tires = AddPs(root, "TireTreads", matTires, loop: true, duration: 1.0f);
                var tm = tires.main;
                tm.startLifetime = 0.85f;
                tm.startSpeed = 0f;
                tm.startSize = 1.15f;
                tm.simulationSpace = ParticleSystemSimulationSpace.World;
                var te = tires.emission;
                te.rateOverTime = 0f;
                te.rateOverDistance = 2.4f;
                tires.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.HorizontalBillboard;
                tires.transform.localPosition = new Vector3(0f, 0.05f, -0.55f);
                SetAlphaFade(tires, 0.75f, 0f);

                // 3. Exhaust smoke puffs behind the red car
                var exhaust = AddPs(root, "ExhaustSmoke", matSmoke, loop: true, duration: 1.0f);
                var em = exhaust.main;
                em.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.75f);
                em.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 1.8f);
                em.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.65f);
                em.simulationSpace = ParticleSystemSimulationSpace.World;
                var ee = exhaust.emission; ee.rateOverTime = 18f;
                exhaust.transform.localPosition = new Vector3(0f, 0.25f, -0.95f);
                SetSphereShape(exhaust, 0.22f);
                SetSizeCurve(exhaust, 0.5f, 1.7f);
                SetAlphaFade(exhaust, 0.65f, 0f);

                return SaveVfxPrefab(root, "VFX_CarSprint.prefab", log);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static GameObject BuildRecallVfx(Material matGrid, Material matGraphLine, Material matCash, Material matSparkles, StringBuilder log)
        {
            var root = new GameObject("VFX_Recall");
            try
            {
                var grid = AddPs(root, "RecallGrid", matGrid, loop: true, duration: 2.0f);
                var gm = grid.main;
                gm.startLifetime = 1.6f;
                gm.startSpeed = 0f;
                gm.startSize = 3.8f;
                var ge = grid.emission; ge.rateOverTime = 1.5f;
                grid.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.HorizontalBillboard;
                grid.transform.localPosition = new Vector3(0f, 0.08f, 0f);
                var gr = grid.rotationOverLifetime; gr.enabled = true; gr.z = 1.2f;
                SetAlphaFade(grid, 0.85f, 0f);

                var lines = AddPs(root, "RecallTicker", matGraphLine, loop: true, duration: 1.5f);
                var lm = lines.main;
                lm.startLifetime = 1.1f;
                lm.startSpeed = 2.0f;
                lm.startSize = 1.8f;
                var le = lines.emission; le.rateOverTime = 3.5f;
                SetCircleShape(lines, 1.2f);
                SetAlphaFade(lines, 0.9f, 0f);

                var cash = AddPs(root, "RecallCash", matCash, loop: true, duration: 1.0f);
                var cm = cash.main;
                cm.startLifetime = 1.2f;
                cm.startSpeed = 2.2f;
                cm.startSize = new ParticleSystem.MinMaxCurve(0.4f, 0.65f);
                var ce = cash.emission; ce.rateOverTime = 6f;
                SetConeShape(cash, 8f, 1.1f);
                SetAlphaFade(cash, 0.95f, 0f);

                var sp = AddPs(root, "RecallSparkles", matSparkles, loop: true, duration: 1.0f);
                var sm = sp.main;
                sm.startLifetime = 0.9f;
                sm.startSpeed = 1.6f;
                sm.startSize = 0.30f;
                var se = sp.emission; se.rateOverTime = 14f;
                SetConeShape(sp, 10f, 1.2f);
                SetAlphaFade(sp, 1f, 0f);

                return SaveVfxPrefab(root, "VFX_Recall.prefab", log);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        // ==================== PREFAB WIRING ====================

        private static void WireBriefcaseTrail(GameObject vfxQTrail, StringBuilder log)
        {
            if (vfxQTrail == null || AssetDatabase.LoadAssetAtPath<GameObject>(BriefcasePrefabPath) == null) return;
            GameObject contents = PrefabUtility.LoadPrefabContents(BriefcasePrefabPath);
            try
            {
                Transform existing = contents.transform.Find("VFX_Q_Trail");
                if (existing != null) UnityEngine.Object.DestroyImmediate(existing.gameObject);

                GameObject trail = (GameObject)PrefabUtility.InstantiatePrefab(vfxQTrail);
                trail.name = "VFX_Q_Trail";
                trail.transform.SetParent(contents.transform, false);
                trail.transform.localPosition = Vector3.zero;
                trail.transform.localRotation = Quaternion.identity;

                PrefabUtility.SaveAsPrefabAsset(contents, BriefcasePrefabPath);
                log.AppendLine($"Attached VFX_Q_Trail to {BriefcasePrefabPath}");
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
        }

        private static void WireHeroVfx(
            GameObject slash, GameObject hit, GameObject qHit, GameObject qMiss,
            GameObject eSlam, GameObject rCast, GameObject rAura, GameObject carSprint, GameObject recall,
            StringBuilder log)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(HeroPrefabPath) == null)
            {
                log.AppendLine($"WARNING: Hero prefab not found at {HeroPrefabPath}");
                return;
            }
            GameObject contents = PrefabUtility.LoadPrefabContents(HeroPrefabPath);
            try
            {
                var ctrl = contents.GetComponent<DrMundoBattleController>();
                if (ctrl == null)
                {
                    log.AppendLine("WARNING: DrMundoBattleController missing on Hero prefab!");
                    return;
                }
                ctrl.vfxAttackSlash = slash;
                ctrl.vfxAttackHit = hit;
                ctrl.vfxQHit = qHit;
                ctrl.vfxQGroundMiss = qMiss;
                ctrl.vfxESlam = eSlam;
                ctrl.vfxRCast = rCast;
                ctrl.vfxRAura = rAura;
                ctrl.vfxCarSprint = carSprint;
                ctrl.vfxRecall = recall;
                EditorUtility.SetDirty(ctrl);
                PrefabUtility.SaveAsPrefabAsset(contents, HeroPrefabPath);
                log.AppendLine($"Wired all 9 VFX prefabs onto {HeroPrefabPath}");
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
        }

        // ==================== HELPERS ====================

        private static void ConfigureAllVfxTextures(StringBuilder log)
        {
            if (!AssetDatabase.IsValidFolder(VfxTexDir)) return;
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { VfxTexDir });
            int updated = 0;
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp == null) continue;
                bool dirty = false;
                if (!imp.alphaIsTransparency) { imp.alphaIsTransparency = true; dirty = true; }
                if (imp.wrapMode != TextureWrapMode.Clamp) { imp.wrapMode = TextureWrapMode.Clamp; dirty = true; }
                if (dirty)
                {
                    imp.SaveAndReimport();
                    updated++;
                }
            }
            log.AppendLine($"Configured VFX TextureImporters: {updated}/{guids.Length} updated (alphaIsTransparency=true, Clamp)");
        }

        private static Material CreateVfxMat(Shader shader, string matName, string texFileName, Color color, bool additive, bool lumaAlpha, float brightness)
        {
            string matPath = $"{VfxMatDir}/{matName}.mat";
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{VfxTexDir}/{texFileName}");

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            if (tex != null) mat.SetTexture("_MainTex", tex);
            mat.SetColor("_Color", color);
            mat.SetFloat("_UseTintColor", 0f);
            mat.SetFloat("_UseMainTexColor", 0f);
            mat.SetFloat("_UseAlphaTex", 0f);
            mat.SetFloat("_UseLumaAlpha", lumaAlpha ? 1f : 0f);
            mat.SetFloat("_VertexColorMix", 1f);
            mat.SetFloat("_VertexAlphaMix", 1f);
            mat.SetFloat("_Brightness", brightness);
            mat.SetFloat("_MMultiplier", 1f);
            mat.SetFloat("_Emission1", 1f);
            mat.SetFloat("_AlphaIntensity", 1f);
            mat.SetFloat("_AlphaMulti", 1f);
            mat.SetFloat("_Alpha1", 1f);
            mat.SetFloat("_FadeFactor", 1f);
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            mat.SetFloat("_CullMode", 0f);
            mat.SetFloat("_ZWriteMode", 0f);
            mat.renderQueue = 3000;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Mesh LoadMesh(string fileName)
        {
            string path = $"{VfxMeshDir}/{fileName}";
            UnityEngine.Object[] all = AssetDatabase.LoadAllAssetsAtPath(path);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] is Mesh m) return m;
            }
            return null;
        }

        private static ParticleSystem AddPs(GameObject parent, string name, Material mat, bool loop, float duration)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = loop;
            main.duration = duration;
            main.playOnAwake = true;
            main.maxParticles = 64;
            var em = ps.emission;
            em.rateOverTime = 0f;
            var shape = ps.shape;
            shape.enabled = false;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = mat;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;
            return ps;
        }

        private static void SetBurst(ParticleSystem ps, short count)
        {
            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, count) });
        }

        private static void SetSphereShape(ParticleSystem ps, float radius)
        {
            var s = ps.shape;
            s.enabled = true;
            s.shapeType = ParticleSystemShapeType.Sphere;
            s.radius = radius;
        }

        private static void SetCircleShape(ParticleSystem ps, float radius)
        {
            var s = ps.shape;
            s.enabled = true;
            s.shapeType = ParticleSystemShapeType.Circle;
            s.radius = radius;
            s.rotation = new Vector3(-90f, 0f, 0f);
        }

        private static void SetConeShape(ParticleSystem ps, float angle, float radius)
        {
            var s = ps.shape;
            s.enabled = true;
            s.shapeType = ParticleSystemShapeType.Cone;
            s.angle = angle;
            s.radius = radius;
            s.rotation = new Vector3(-90f, 0f, 0f);
        }

        private static void SetSizeCurve(ParticleSystem ps, float startMul, float endMul)
        {
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, startMul, 1f, endMul));
        }

        private static void SetAlphaFade(ParticleSystem ps, float startAlpha, float endAlpha)
        {
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(startAlpha, 0f), new GradientAlphaKey(startAlpha, 0.35f), new GradientAlphaKey(endAlpha, 1f) }
            );
            col.color = new ParticleSystem.MinMaxGradient(grad);
        }

        private static void ConfigurePaperRenderer(ParticleSystem ps, Mesh meshPaper)
        {
            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.separateAxes = true;
            rot.x = new ParticleSystem.MinMaxCurve(-5f, 5f);
            rot.y = new ParticleSystem.MinMaxCurve(-5f, 5f);
            rot.z = new ParticleSystem.MinMaxCurve(-5f, 5f);

            if (meshPaper != null)
            {
                var r = ps.GetComponent<ParticleSystemRenderer>();
                r.renderMode = ParticleSystemRenderMode.Mesh;
                r.mesh = meshPaper;
            }
        }

        private static GameObject SaveVfxPrefab(GameObject root, string fileName, StringBuilder log)
        {
            string path = $"{VfxRoot}/{fileName}";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path);
            log.AppendLine($"Saved VFX prefab: {path}");
            return saved;
        }

        private static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) return;
            string parent = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            string leaf = Path.GetFileName(assetPath);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(leaf)) AssetDatabase.CreateFolder(parent, leaf);
        }

        private static void WriteLog(string content)
        {
            try
            {
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string logPath = Path.Combine(projectRoot, LogRelativePath);
                string dir = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(logPath, content, Encoding.UTF8);
            }
            catch { }
        }
    }
}
#endif
