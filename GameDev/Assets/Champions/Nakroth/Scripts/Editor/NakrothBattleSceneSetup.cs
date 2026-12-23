#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Nakroth15010.Editor
{
    public static class NakrothBattleSceneSetup
    {
        private const string HeroPrefabPath = "Assets/Champions/Nakroth/Prefab/Battle/Hero/15010_HanXin_LOD1.prefab";
        private const string AnimatorPath = "Assets/Champions/Nakroth/AnimatorController/Battle/15010_HanXin_Animator.controller";
        private const string VfxFolder = "Assets/Champions/Nakroth/Prefab/Battle/VFX/";

        [MenuItem("Tools/Nakroth 15010/Setup Battle Scene (Spawn + Auto-Wire VFX)", false, 1)]
        public static void SetupBattleScene()
        {
            GameObject heroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HeroPrefabPath);
            if (heroPrefab == null)
            {
                EditorUtility.DisplayDialog(
                    "Nakroth 15010 Setup",
                    $"Không tìm thấy Hero Prefab tại:\n{HeroPrefabPath}\n\nHãy nhấn Ctrl+R (Assets -> Refresh) trước rồi thử lại.",
                    "OK"
                );
                return;
            }

            NakrothBattleController existing = Object.FindFirstObjectByType<NakrothBattleController>();
            GameObject heroObj;
            if (existing != null)
            {
                heroObj = existing.gameObject;
                Undo.RecordObject(heroObj, "Configure Existing Nakroth Battle Hero");
            }
            else
            {
                heroObj = (GameObject)PrefabUtility.InstantiatePrefab(heroPrefab);
                heroObj.name = "15010_HanXin_BattlePlayer";
                heroObj.transform.position = FindGroundSpawnPoint();
                heroObj.transform.rotation = Quaternion.identity;
                Undo.RegisterCreatedObjectUndo(heroObj, "Spawn Nakroth 15010 Battle Hero");
            }

            ConfigureHeroObject(heroObj);
            ConfigureFollowCamera(heroObj.transform);

            Selection.activeGameObject = heroObj;
            EditorSceneManager.MarkSceneDirty(heroObj.scene);
            Debug.Log("[Nakroth 15010] Battle Scene setup hoàn tất (đã gán đúng Q, E, E cường hóa, và R 2 dạng Blue/Red)! Bấm Play để test.");
        }

        [MenuItem("Tools/Nakroth 15010/Auto-Wire VFX on Selected Object", false, 2)]
        public static void AutoWireSelected()
        {
            GameObject go = Selection.activeGameObject;
            if (go == null)
            {
                EditorUtility.DisplayDialog("Nakroth 15010", "Hãy chọn GameObject Nakroth trong Hierarchy trước.", "OK");
                return;
            }
            ConfigureHeroObject(go);
            EditorUtility.SetDirty(go);
            EditorSceneManager.MarkSceneDirty(go.scene);
            Debug.Log($"[Nakroth 15010] Đã gán chuẩn Animator + toàn bộ 28 Battle VFX lên '{go.name}'.");
        }

        private static void ConfigureHeroObject(GameObject heroObj)
        {
            CharacterController cc = heroObj.GetComponent<CharacterController>();
            if (cc == null)
                cc = Undo.AddComponent<CharacterController>(heroObj);
            cc.height = 1.8f;
            cc.radius = 0.35f;
            cc.center = new Vector3(0f, 0.9f, 0f);
            cc.slopeLimit = 50f;
            cc.stepOffset = 0.35f;

            Animator anim = heroObj.GetComponentInChildren<Animator>();
            RuntimeAnimatorController ctrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(AnimatorPath);
            if (anim != null && ctrl != null)
            {
                Undo.RecordObject(anim, "Assign Nakroth Battle AnimatorController");
                anim.runtimeAnimatorController = ctrl;
                anim.applyRootMotion = false;
                EditorUtility.SetDirty(anim);
            }

            NakrothBattleController battle = heroObj.GetComponent<NakrothBattleController>();
            if (battle == null)
                battle = Undo.AddComponent<NakrothBattleController>(heroObj);

            Undo.RecordObject(battle, "Auto-Wire Nakroth Battle VFX");

            SerializedObject so = new SerializedObject(battle);
            so.FindProperty("animator").objectReferenceValue = anim;
            so.FindProperty("characterController").objectReferenceValue = cc;
            so.FindProperty("gameplayCamera").objectReferenceValue = Camera.main;
            so.FindProperty("vfxFormMode").enumValueIndex = (int)NakrothVfxFormMode.AutoAlternate;
            so.FindProperty("spell1DashDistance").floatValue = 4.8f;
            so.FindProperty("spell1Stage2DashDistance").floatValue = 4.6f;
            so.FindProperty("spell1DashTime").floatValue = 0.20f;
            so.FindProperty("spell2DashTime").floatValue = 0.22f;
            so.FindProperty("spell2EmpowerDuration").floatValue = 4.5f;
            so.ApplyModifiedProperties();

            // Normal Attacks (4-hit alternating combo)
            battle.vfxAttack1 = LoadVfx("Hanxin_attack_01.prefab");
            battle.vfxAttack2 = LoadVfx("Hanxin_attack_02.prefab");
            battle.vfxAttack3 = LoadVfx("Hanxin_attack_03.prefab");
            battle.vfxAttack4 = LoadVfx("Hanxin_attack_04.prefab");

            // Spell 1 (Q - Stage 1 Low Dash Uppercut Slash + Impact, Stage 2 High Leap Crater Slam) & Dash Smoke Trail
            battle.vfxSpell1Stage1Slash = LoadVfx("Hanxin_attack01_spell06.prefab");
            battle.vfxSpell1Stage1Impact = LoadVfx("Hanxin_attack01_spell04.prefab");
            battle.vfxSpell1Stage2Crater = LoadVfx("Hanxin_attack01_spell03.prefab");
            battle.vfxDashSmokeTrail = LoadVfx("T2_spell01_01.prefab");

            // Spell 2 (E Backstep + Empowered LMB Huge Horizontal Sweep Wave 1 / Double Wave 2)
            battle.vfxSpell2Fade = LoadVfx("T2_spell02_fade.prefab");
            battle.vfxSpell2Cast = LoadVfx("Hanxin_attack01_spell05.prefab");
            battle.vfxSpell2EmpoweredWave1 = LoadVfx("Hanxin_attack01_spell02.prefab");
            battle.vfxSpell2EmpoweredWave2 = LoadVfx("Hanxin_attack01_spell02_2.prefab");
            battle.vfxSpell2Attack = LoadVfx("T2_spell02_attack.prefab");
            battle.vfxSpell2AttackB = LoadVfx("T2_spell02_attack_B.prefab");

            // Spell 3 (R) Form 1: Blue Cosmic Rift
            battle.vfxSpell3Main = LoadVfx("T2_spell03.prefab");
            battle.vfxSpell3Slash1 = LoadVfx("T2_spell03_01.prefab");
            battle.vfxSpell3Slash2 = LoadVfx("T2_spell03_02.prefab");
            battle.vfxSpell3Slash3 = LoadVfx("T2_spell03_03.prefab");
            battle.vfxSpell3Slash4 = LoadVfx("T2_spell03_04.prefab");

            // Spell 3 (R) Form 2: Red Crimson Shatter (_B)
            battle.vfxSpell3MainB = LoadVfx("T2_spell03_B.prefab");
            battle.vfxSpell3Slash1B = LoadVfx("T2_spell03_01_B.prefab");
            battle.vfxSpell3Slash2B = LoadVfx("T2_spell03_02_B.prefab");
            battle.vfxSpell3Slash3B = LoadVfx("T2_spell03_03_B.prefab");
            battle.vfxSpell3Slash4B = LoadVfx("T2_spell03_04_B.prefab");

            // Sprint (Motorcycle), Recall (Home + GoHome), Dance05 (Cyber Clone)
            battle.vfxSprintBike = LoadVfx("T2_Spint.prefab");
            battle.vfxRecall = LoadVfx("Huicheng_tongyong_01.prefab");
            battle.vfxRecallArrive = LoadVfx("huijidi_01.prefab");
            battle.vfxDance05Clone = LoadVfx("T2_run.prefab");

            EditorUtility.SetDirty(battle);
        }

        private static void ConfigureFollowCamera(Transform target)
        {
            Camera cam = Camera.main;
            if (cam == null)
                cam = Object.FindFirstObjectByType<Camera>();
            if (cam == null) return;

            NakrothFollowCamera follow = cam.GetComponent<NakrothFollowCamera>();
            if (follow == null)
                follow = Undo.AddComponent<NakrothFollowCamera>(cam.gameObject);

            Undo.RecordObject(follow, "Bind Follow Camera to Nakroth");
            follow.target = target;
            EditorUtility.SetDirty(follow);
        }

        private static Vector3 FindGroundSpawnPoint()
        {
            Terrain terrain = Terrain.activeTerrain;
            if (terrain != null)
            {
                Vector3 center = terrain.transform.position + new Vector3(
                    terrain.terrainData.size.x * 0.5f,
                    0f,
                    terrain.terrainData.size.z * 0.5f
                );
                center.y = terrain.SampleHeight(center) + terrain.transform.position.y + 0.05f;
                return center;
            }

            if (Physics.Raycast(new Vector3(0f, 50f, 0f), Vector3.down, out RaycastHit hit, 100f))
                return hit.point + Vector3.up * 0.05f;

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "BattleGround";
            ground.transform.position = Vector3.zero;
            ground.transform.localScale = new Vector3(8f, 1f, 8f);
            Undo.RegisterCreatedObjectUndo(ground, "Create Battle Ground Plane");
            return new Vector3(0f, 0.05f, 0f);
        }

        private static GameObject LoadVfx(string fileName)
        {
            string path = VfxFolder + fileName;
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                Debug.LogWarning($"[Nakroth 15010] Không tìm thấy VFX: {path}");
            return prefab;
        }
    }
}
#endif
