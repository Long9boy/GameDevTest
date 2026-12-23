using System.Collections.Generic;
using MagicaCloth2;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Nakroth15010
{
    /// <summary>
    /// Replaces Nakroth's Battle low-poly mesh (1510_HanXin_Mid) with his Ultra-High-Detail
    /// Show VeryHigh model (Body, Hair, Face SDF Skin, Luminous Eyes, and 5404-vert Twin Blades)
    /// while keeping 100% of Battle animations, Battle VFX, Weapon Fire, Swing Deform, and Controller.
    ///
    /// Runs at executionOrder = 5 (after Animator, before SwingDeform=10, FaceController=15, PlanarShadow=20):
    /// - Rotation-only retargeting on all 22 core Bip001 bones (preserves Show's exact anime proportions!)
    /// - Full path-based 1:1 sync for all Show secondary bones (50 Hair, 17 Clothes, 5 Tie, 59 Face/Eyes,
    ///   40 Fingers, 4 ForeTwist, 6 Corrective, 2 Show Weapons) whenever a clip keyframes them (e.g. Idleshow
    ///   or custom Unity animations), while automatically preserving Weapon-Grip fist pose, 3ds Max Biped
    ///   ForeTwist distribution, and spring-inertia Hair/Tie/Coat sway for standard Battle clips!
    /// - Live Edit-Mode preview sync via EditorApplication.update when scrubbing Unity's Animation window.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class AoVShowBattleModelDriver : MonoBehaviour, IChampionExternalClothProvider
    {
        [Header("High-Detail Show Prefab")]
        public GameObject showHeroPrefab;
        public bool useHighDetailShowModel = true;

        [Header("Exact Proportions & Weapon Alignment (Verified from Bind Poses)")]
        [Tooltip("Battle/Show hip height ratio (1.213 / 1.292 = 0.9384) so feet stay planted on ground.")]
        [Range(0.7f, 1.2f)] public float heroHeightScale = 0.9384f;
        [Tooltip("Snap Battle weapon bone & fire VFX onto Show's actual hand position (removes ~4cm forearm length diff).")]
        public bool alignWeaponToShowHands = true;
        [Range(0.5f, 2.0f)] public float weaponScale = 1.2119f;
        public Vector3 leftWeaponOffset = new Vector3(-0.1238f, 0.0091f, 0.0085f);
        public Vector3 rightWeaponOffset = new Vector3(-0.1238f, -0.0091f, 0.0085f);
        public Vector3 leftWeaponEuler = new Vector3(0f, 180f, 0f);
        public Vector3 rightWeaponEuler = new Vector3(0f, 0f, 180f);

        [Header("Secondary Hair / Tie / Coat Sway (Play Mode - auto-yields to keyframes)")]
        public bool enableSecondarySway = true;
        [Range(0f, 1.5f)] public float hairSwayStrength = 0.65f;
        [Range(0f, 1.5f)] public float clothSwayStrength = 0.50f;
        [Range(5f, 35f)] public float maxSwayDegrees = 22f;

        // Runtime overrides driven by NakrothBattleController (Normal vs Combat stance)
        [System.NonSerialized] public bool forceHideWeapons = false;
        [System.NonSerialized] public bool forceBattleHandWeapons = false;
        [System.NonSerialized] public bool forceWeaponGripFingers = false;
        private bool _visualRenderersHidden;
        private Renderer[] _cachedShowRenderers;
        private MagicaCloth[] _cachedShowCloths;

        public bool AreVisualRenderersHidden => _visualRenderersHidden;
        public bool HasActiveShowMagicaCloth => _cachedShowCloths != null && _cachedShowCloths.Length > 0;

        public void CollectExternalCloths(List<MagicaCloth> results)
        {
            if (results == null || _showInstance == null)
                return;
            if (_cachedShowCloths == null || _cachedShowCloths.Length == 0)
                _cachedShowCloths = _showInstance.GetComponentsInChildren<MagicaCloth>(true);
            for (int i = 0; i < _cachedShowCloths.Length; i++)
            {
                if (_cachedShowCloths[i] != null)
                    results.Add(_cachedShowCloths[i]);
            }
        }

        public void SetVisualRenderersHidden(bool hidden)
        {
            _visualRenderersHidden = hidden;
            ApplyHiddenStateToShowRenderers();
            if (_battleMidMesh != null)
                _battleMidMesh.forceRenderingOff = hidden;
            AoVPlanarShadow shadow = GetComponent<AoVPlanarShadow>();
            if (shadow != null)
                shadow.SetShadowHidden(hidden);
        }

        private void ApplyHiddenStateToShowRenderers()
        {
            if (_showInstance == null) return;
            if (_cachedShowRenderers == null || _cachedShowRenderers.Length == 0)
                _cachedShowRenderers = _showInstance.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < _cachedShowRenderers.Length; i++)
            {
                if (_cachedShowRenderers[i] != null)
                    _cachedShowRenderers[i].forceRenderingOff = _visualRenderersHidden;
            }
        }

        private static readonly string[] CoreBonePaths =
        {
            "Bip001 Pelvis",
            "Bip001 Pelvis/Bip001 Spine",
            "Bip001 Pelvis/Bip001 Spine/Bip001 Spine1",
            "Bip001 Pelvis/Bip001 Spine/Bip001 Spine1/Bip001 Spine2",
            "Bip001 Pelvis/Bip001 Spine/Bip001 Spine1/Bip001 Spine2/Bip001 Neck",
            "Bip001 Pelvis/Bip001 Spine/Bip001 Spine1/Bip001 Spine2/Bip001 Neck/Bip001 Head",
            "Bip001 Pelvis/Bip001 Spine/Bip001 Spine1/Bip001 Spine2/Bip001 Neck/Bip001 L Clavicle",
            "Bip001 Pelvis/Bip001 Spine/Bip001 Spine1/Bip001 Spine2/Bip001 Neck/Bip001 L Clavicle/Bip001 L UpperArm",
            "Bip001 Pelvis/Bip001 Spine/Bip001 Spine1/Bip001 Spine2/Bip001 Neck/Bip001 L Clavicle/Bip001 L UpperArm/Bip001 L Forearm",
            "Bip001 Pelvis/Bip001 Spine/Bip001 Spine1/Bip001 Spine2/Bip001 Neck/Bip001 L Clavicle/Bip001 L UpperArm/Bip001 L Forearm/Bip001 L Hand",
            "Bip001 Pelvis/Bip001 Spine/Bip001 Spine1/Bip001 Spine2/Bip001 Neck/Bip001 R Clavicle",
            "Bip001 Pelvis/Bip001 Spine/Bip001 Spine1/Bip001 Spine2/Bip001 Neck/Bip001 R Clavicle/Bip001 R UpperArm",
            "Bip001 Pelvis/Bip001 Spine/Bip001 Spine1/Bip001 Spine2/Bip001 Neck/Bip001 R Clavicle/Bip001 R UpperArm/Bip001 R Forearm",
            "Bip001 Pelvis/Bip001 Spine/Bip001 Spine1/Bip001 Spine2/Bip001 Neck/Bip001 R Clavicle/Bip001 R UpperArm/Bip001 R Forearm/Bip001 R Hand",
            "Bip001 Pelvis/Bip001 Spine/Bip001 L Thigh",
            "Bip001 Pelvis/Bip001 Spine/Bip001 L Thigh/Bip001 L Calf",
            "Bip001 Pelvis/Bip001 Spine/Bip001 L Thigh/Bip001 L Calf/Bip001 L Foot",
            "Bip001 Pelvis/Bip001 Spine/Bip001 L Thigh/Bip001 L Calf/Bip001 L Foot/Bip001 L Toe0",
            "Bip001 Pelvis/Bip001 Spine/Bip001 R Thigh",
            "Bip001 Pelvis/Bip001 Spine/Bip001 R Thigh/Bip001 R Calf",
            "Bip001 Pelvis/Bip001 Spine/Bip001 R Thigh/Bip001 R Calf/Bip001 R Foot",
            "Bip001 Pelvis/Bip001 Spine/Bip001 R Thigh/Bip001 R Calf/Bip001 R Foot/Bip001 R Toe0"
        };

        // 4 Hair paths & 8 Finger paths that also exist in Battle clips (with Battle's own curves/rest poses)
        private static readonly HashSet<string> BattleOverlapHairPaths = new HashSet<string>
        {
            "Bip001 Pelvis/Bip001 Spine/Bip001 Spine1/Bip001 Spine2/Bip001 Neck/Bip001 Head/Bone_Hair01",
            "Bip001 Pelvis/Bip001 Spine/Bip001 Spine1/Bip001 Spine2/Bip001 Neck/Bip001 Head/Bone_Hair01/Bone_Hair02",
            "Bip001 Pelvis/Bip001 Spine/Bip001 Spine1/Bip001 Spine2/Bip001 Neck/Bip001 Head/Bone_Hair01/Bone_Hair02/Bone_Hair03",
            "Bip001 Pelvis/Bip001 Spine/Bip001 Spine1/Bip001 Spine2/Bip001 Neck/Bip001 Head/Bone_Hair11"
        };

        private static readonly HashSet<string> BattleOverlapFingerNames = new HashSet<string>
        {
            "Bip001 L Finger0", "Bip001 L Finger01", "Bip001 L Finger1", "Bip001 L Finger11",
            "Bip001 R Finger0", "Bip001 R Finger01", "Bip001 R Finger1", "Bip001 R Finger11"
        };

        // Exact 40-bone Show weapon-gripping fist pose extracted from Idleshow.anim (t=0)
        private static readonly Dictionary<string, Quaternion> ShowWeaponGripFingers = new Dictionary<string, Quaternion>
        {
            { "Bip001 L Finger0",  new Quaternion(0.6159928f, -0.41209093f, -0.05468018f, 0.6691368f) },
            { "Bip001 L Finger01", new Quaternion(0.00587261f, -0.04227319f, -0.2743448f, 0.9606838f) },
            { "Bip001 L Finger02", new Quaternion(0.01256051f, -0.02456081f, -0.4658302f, 0.88444406f) },
            { "Bip001 L Finger03", new Quaternion(0f, 0f, -0.3362569f, 0.9417703f) },
            { "Bip001 L Finger1",  new Quaternion(0.13209155f, -0.01941158f, -0.02340057f, 0.9907711f) },
            { "Bip001 L Finger11", new Quaternion(-0.00899489f, 0.01207606f, -0.68081343f, 0.73230207f) },
            { "Bip001 L Finger12", new Quaternion(0f, 0f, -0.662247f, 0.7492856f) },
            { "Bip001 L Finger13", new Quaternion(0f, 0f, -0.78478986f, 0.61976194f) },
            { "Bip001 L Finger2",  new Quaternion(0.10339454f, 0.00545165f, -0.04381518f, 0.99366f) },
            { "Bip001 L Finger21", new Quaternion(0f, 0f, -0.655474f, 0.75521773f) },
            { "Bip001 L Finger22", new Quaternion(0f, 0f, -0.7475468f, 0.6642091f) },
            { "Bip001 L Finger23", new Quaternion(0f, 0f, -0.75106406f, 0.6602293f) },
            { "Bip001 L Finger3",  new Quaternion(0.01873042f, 0.01400097f, 0.01455099f, 0.9996207f) },
            { "Bip001 L Finger31", new Quaternion(0f, 0f, -0.68786466f, 0.72583896f) },
            { "Bip001 L Finger32", new Quaternion(0f, 0f, -0.68786466f, 0.72583896f) },
            { "Bip001 L Finger33", new Quaternion(0f, 0f, -0.68786466f, 0.72583896f) },
            { "Bip001 L Finger4",  new Quaternion(-0.09868312f, 0.04562988f, -0.04244377f, 0.9931657f) },
            { "Bip001 L Finger41", new Quaternion(0f, 0f, -0.58543724f, 0.8107177f) },
            { "Bip001 L Finger42", new Quaternion(0f, 0f, -0.7097945f, 0.70440876f) },
            { "Bip001 L Finger43", new Quaternion(0f, 0f, -0.70979446f, 0.7044088f) },
            { "Bip001 R Finger0",  new Quaternion(-0.57475346f, 0.38861474f, 0.10660113f, 0.71223116f) },
            { "Bip001 R Finger01", new Quaternion(-0.01574333f, 0.03966938f, -0.4946315f, 0.8680543f) },
            { "Bip001 R Finger02", new Quaternion(-0.0118781f, 0.02489808f, -0.4412529f, 0.8969587f) },
            { "Bip001 R Finger03", new Quaternion(0f, 0f, -0.36153162f, 0.9323599f) },
            { "Bip001 R Finger1",  new Quaternion(-0.126825f, 0.03935392f, -0.00531336f, 0.99112993f) },
            { "Bip001 R Finger11", new Quaternion(0.00822893f, -0.01261042f, -0.63410735f, 0.7730984f) },
            { "Bip001 R Finger12", new Quaternion(0f, 0f, -0.7162392f, 0.6978548f) },
            { "Bip001 R Finger13", new Quaternion(0f, 0f, -0.72592807f, 0.6877707f) },
            { "Bip001 R Finger2",  new Quaternion(-0.10278826f, 0.01558268f, 0.02007838f, 0.9943785f) },
            { "Bip001 R Finger21", new Quaternion(0f, 0f, -0.61855674f, 0.78574014f) },
            { "Bip001 R Finger22", new Quaternion(0f, 0f, -0.6934288f, 0.72052515f) },
            { "Bip001 R Finger23", new Quaternion(0f, 0f, -0.70997655f, 0.7042253f) },
            { "Bip001 R Finger3",  new Quaternion(-0.01894845f, -0.01505362f, 0.0302072f, 0.9992507f) },
            { "Bip001 R Finger31", new Quaternion(-0.01883877f, 0.0214636f, -0.6072119f, 0.79402655f) },
            { "Bip001 R Finger32", new Quaternion(0f, 0f, -0.6573026f, 0.75362676f) },
            { "Bip001 R Finger33", new Quaternion(0f, 0f, -0.71255016f, 0.7016212f) },
            { "Bip001 R Finger4",  new Quaternion(0.09314079f, 0.01442103f, 0.02532072f, 0.9952265f) },
            { "Bip001 R Finger41", new Quaternion(-0.02566725f, 0.01514382f, -0.57197213f, 0.81973153f) },
            { "Bip001 R Finger42", new Quaternion(0f, 0f, -0.606196f, 0.7953153f) },
            { "Bip001 R Finger43", new Quaternion(0f, 0f, -0.606196f, 0.7953153f) }
        };

        private static readonly HashSet<string> ShowCutsceneNodesToDisable = new HashSet<string>
        {
            "EF_light", "Come_on_shadow", "dissolve", "line", "base",
            "tishen_line", "tishen_line_xs_2", "tishen_line_xs", "tishen_base",
            "tishen_dissolve", "15010_HanXin_High_Tishen_EF", "PPV",
            "Weapon_base", "Weapon_line", "EF_body", "Bone_Motor03",
            "Bone_TBody01", "Come_BG_ppv"
        };

        private struct BonePair
        {
            public Transform battleBone;
            public Transform showBone;
        }

        private struct ExtraBonePair
        {
            public Transform battleBone;
            public Transform showBone;
            public Quaternion showRestRot;
            public Vector3 showRestPos;
            public Quaternion gripRot;
            public bool hasGripRot;
            public bool isShowOnly; // true = never touched by old Battle clips -> safe activity detector
        }

        private struct SwayBone
        {
            public Transform bone;
            public Quaternion baseLocalRot;
            public float weight;
            public int group; // 0 = Hair, 1 = Clothes, 2 = Tie
        }

        private GameObject _showInstance;
        private SkinnedMeshRenderer _battleMidMesh;
        private Transform _battleBip001;
        private Transform _showBip001;
        private Transform _battleHandL;
        private Transform _battleHandR;
        private Transform _showHandL;
        private Transform _showHandR;
        private Transform _showForearmL;
        private Transform _showForearmR;
        private Transform _showForeTwistL;
        private Transform _showForeTwist1L;
        private Transform _showForeTwistR;
        private Transform _showForeTwist1R;

        private static readonly Vector3 DefaultCombatWeaponPosL = new Vector3(-0.16736555f, -0.08283256f, 0f);
        private static readonly Vector3 DefaultCombatWeaponPosR = new Vector3(-0.16289183f, -0.08016148f, 0f);
        private static readonly Quaternion DefaultCombatWeaponRot = new Quaternion(0f, 0.7071068f, -0.7071068f, 0f);
        private static readonly Vector3 DefaultCombatWeaponScale = new Vector3(0.8f, 0.8f, 0.8f);

        private Transform _battleWeaponL01;
        private Transform _battleWeaponR01;
        private Transform _battleShowWeaponL;
        private Transform _battleShowWeaponR;
        private Transform _showWeaponL;
        private Transform _showWeaponR;
        private Vector3 _showRestWeaponPosL, _showRestWeaponPosR;
        private Quaternion _showRestWeaponRotL, _showRestWeaponRotR;
        private SkinnedMeshRenderer _showWeaponRenderer;
        private bool _hasAppliedWeaponDeltaL;
        private Vector3 _preMutatedWeaponLocalPosL;
        private Vector3 _lastMutatedWeaponLocalPosL;
        private bool _hasAppliedWeaponDeltaR;
        private Vector3 _preMutatedWeaponLocalPosR;
        private Vector3 _lastMutatedWeaponLocalPosR;

        private readonly List<BonePair> _coreBonePairs = new List<BonePair>();
        private readonly List<ExtraBonePair> _hairPairs = new List<ExtraBonePair>();
        private readonly List<ExtraBonePair> _clothesPairs = new List<ExtraBonePair>();
        private readonly List<ExtraBonePair> _tiePairs = new List<ExtraBonePair>();
        private readonly List<ExtraBonePair> _fingerPairs = new List<ExtraBonePair>();
        private readonly List<ExtraBonePair> _facePairs = new List<ExtraBonePair>();
        private readonly List<ExtraBonePair> _correctivePairs = new List<ExtraBonePair>();
        private readonly List<SwayBone> _swayBones = new List<SwayBone>();

        private Vector3 _prevRootPos;
        private Vector3 _springVelWS;
        private Vector3 _springLagWS;
        private bool _swayInitialized;

        /// <summary>
        /// Scene-root hidden High-Detail Show visual instance (never parented under this character
        /// so rig tools like UMotion see an exact, unmodified bone hierarchy!).
        /// </summary>
        public GameObject ShowVisualInstance => _showInstance;

        private bool IsEditorHiddenClone()
        {
            if (!gameObject.scene.IsValid()) return true;
            if ((gameObject.hideFlags & (HideFlags.HideInHierarchy | HideFlags.DontSaveInEditor)) != 0) return true;
            return false;
        }

        private void SyncShowRootTransform()
        {
            if (_showInstance == null) return;
            _showInstance.transform.SetPositionAndRotation(transform.position, transform.rotation);
            _showInstance.transform.localScale = transform.lossyScale * heroHeightScale;
        }

        private void OnEnable()
        {
            if (IsEditorHiddenClone()) return;
            _hasAppliedWeaponDeltaL = false;
            _hasAppliedWeaponDeltaR = false;
            RebuildVisualModel();
            if (Application.isPlaying)
                SanitizeRuntimeWeaponDefaults();
#if UNITY_EDITOR
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.update += OnEditorUpdate;
#endif
        }

        private void SanitizeRuntimeWeaponDefaults()
        {
            bool changed = false;
            if (_battleWeaponL01 != null)
            {
                _battleWeaponL01.localPosition = DefaultCombatWeaponPosL;
                _battleWeaponL01.localRotation = DefaultCombatWeaponRot;
                _battleWeaponL01.localScale = DefaultCombatWeaponScale;
                changed = true;
            }
            if (_battleWeaponR01 != null)
            {
                _battleWeaponR01.localPosition = DefaultCombatWeaponPosR;
                _battleWeaponR01.localRotation = DefaultCombatWeaponRot;
                _battleWeaponR01.localScale = DefaultCombatWeaponScale;
                changed = true;
            }

            if (!changed) return;

            Animator anim = GetComponentInChildren<Animator>();
            if (anim != null && anim.runtimeAnimatorController != null)
            {
                int lc = anim.layerCount;
                float[] weights = new float[lc];
                for (int i = 0; i < lc; i++)
                    weights[i] = anim.GetLayerWeight(i);
                anim.Rebind();
                for (int i = 0; i < lc; i++)
                    anim.SetLayerWeight(i, weights[i]);
            }
        }

        private void OnDisable()
        {
#if UNITY_EDITOR
            EditorApplication.update -= OnEditorUpdate;
#endif
            CleanupShowModel();
            if (_battleMidMesh != null)
                _battleMidMesh.enabled = true;
        }

        private void OnDestroy()
        {
#if UNITY_EDITOR
            EditorApplication.update -= OnEditorUpdate;
#endif
            CleanupShowModel();
        }

#if UNITY_EDITOR
        private void OnEditorUpdate()
        {
            if (Application.isPlaying || this == null || !isActiveAndEnabled) return;
            if (IsEditorHiddenClone()) return;
            if (!useHighDetailShowModel || _showInstance == null) return;
            if (_battleBip001 == null || _showBip001 == null) return;

            // Mirror SceneView visibility (H / Eye icon) & keep Scene picking disabled on hidden Show visual
            if (!SceneVisibilityManager.instance.IsPickingDisabled(_showInstance))
                SceneVisibilityManager.instance.DisablePicking(_showInstance, true);

            bool ownerHidden = SceneVisibilityManager.instance.IsHidden(gameObject);
            if (SceneVisibilityManager.instance.IsHidden(_showInstance) != ownerHidden)
            {
                if (ownerHidden) SceneVisibilityManager.instance.Hide(_showInstance, true);
                else SceneVisibilityManager.instance.Show(_showInstance, true);
            }

            SyncShowRootTransform();
            SyncPoseNow(0f, mutateBattleWeaponBones: false);
            if (AnimationMode.InAnimationMode())
                SceneView.RepaintAll();
        }
#endif

        [ContextMenu("Rebuild High-Detail Show Battle Model")]
        public void RebuildVisualModel()
        {
            CleanupShowModel();
            if (IsEditorHiddenClone()) return;
            FindBattleReferences();

#if UNITY_EDITOR
            if (showHeroPrefab == null)
            {
                showHeroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Champions/Nakroth/Prefab/Show/15010_HanXin_Show1.prefab");
            }
#endif

            if (!useHighDetailShowModel || showHeroPrefab == null)
            {
                if (_battleMidMesh != null) _battleMidMesh.enabled = true;
                RefreshPlanarShadow();
                return;
            }

            // Hide low/mid-poly Battle mesh (keep Battle skeleton, Animator & Weapon Fire VFX 100% active!)
            if (_battleMidMesh != null)
                _battleMidMesh.enabled = false;

            // Spawn High-Detail Show visual copy at scene root (parent = null, HideAndDontSave)
            // so this character's child hierarchy stays 100% untouched for UMotion & Animation tooling!
            _showInstance = Instantiate(showHeroPrefab);
            _showInstance.name = "__ShowHighDetailVisual";
            _showInstance.hideFlags = HideFlags.HideAndDontSave;
#if UNITY_EDITOR
            // Prevent SceneView clicks from ever accidentally selecting the hidden visual mesh instead of bones!
            SceneVisibilityManager.instance.DisablePicking(_showInstance, true);
#endif
            SyncShowRootTransform();

            // Disable Show's legacy Animation & duplicate PlanarShadow (parent Battle root owns AoVPlanarShadow!)
            Animation legacyAnim = _showInstance.GetComponent<Animation>();
            if (legacyAnim != null) legacyAnim.enabled = false;

            AoVPlanarShadow childShadow = _showInstance.GetComponent<AoVPlanarShadow>();
            if (childShadow != null) childShadow.enabled = false;

            // Clean up Show cutscene VFX nodes & enable the 6 High-Detail Character + Weapon meshes
            for (int i = 0; i < _showInstance.transform.childCount; i++)
            {
                GameObject child = _showInstance.transform.GetChild(i).gameObject;
                if (ShowCutsceneNodesToDisable.Contains(child.name))
                {
                    child.SetActive(false);
                }
                else if (child.name == "Weapon")
                {
                    child.SetActive(true);
                    _showWeaponRenderer = child.GetComponent<SkinnedMeshRenderer>();
                    if (_showWeaponRenderer != null)
                    {
                        _showWeaponRenderer.updateWhenOffscreen = true;
                        _showWeaponRenderer.shadowCastingMode = ShadowCastingMode.Off;
                        _showWeaponRenderer.receiveShadows = false;
                    }
                }
            }

            // Ensure all active High-Detail character SMRs stay crisp & never frustum-pop or cast 3D double shadows
            SkinnedMeshRenderer[] showSmrs = _showInstance.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            for (int i = 0; i < showSmrs.Length; i++)
            {
                showSmrs[i].updateWhenOffscreen = true;
                showSmrs[i].shadowCastingMode = ShadowCastingMode.Off;
                showSmrs[i].receiveShadows = false;
            }

            BindBonesAndFingers();
            _cachedShowRenderers = _showInstance.GetComponentsInChildren<Renderer>(true);
            _cachedShowCloths = _showInstance.GetComponentsInChildren<MagicaCloth>(true);
            ApplyHiddenStateToShowRenderers();
            SyncPoseNow(0f, mutateBattleWeaponBones: false);
            RefreshPlanarShadow();
        }

        private void FindBattleReferences()
        {
            _battleMidMesh = null;
            _battleBip001 = null;
            _battleHandL = null;
            _battleHandR = null;
            _battleWeaponL01 = null;
            _battleWeaponR01 = null;
            _battleShowWeaponL = null;
            _battleShowWeaponR = null;

            Transform[] all = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                if (_showInstance != null && (t == _showInstance.transform || t.IsChildOf(_showInstance.transform)))
                    continue;

                string n = t.name;
                if (n == "1510_HanXin_Mid") _battleMidMesh = t.GetComponent<SkinnedMeshRenderer>();
                else if (n == "Bip001" && _battleBip001 == null) _battleBip001 = t;
                else if (n == "Bip001 L Hand") _battleHandL = t;
                else if (n == "Bip001 R Hand") _battleHandR = t;
                else if (n == "Bone_Weapon_L01") _battleWeaponL01 = t;
                else if (n == "Bone_Weapon_R01") _battleWeaponR01 = t;
                else if (n == "Bone_Weapon_L" && t.parent == transform) _battleShowWeaponL = t;
                else if (n == "Bone_Weapon_R" && t.parent == transform) _battleShowWeaponR = t;
            }
        }

        private static string GetRelativePath(Transform root, Transform node)
        {
            if (node == null || node == root) return string.Empty;
            var parts = new List<string>(8);
            Transform cur = node;
            while (cur != null && cur != root)
            {
                parts.Add(cur.name);
                cur = cur.parent;
            }
            parts.Reverse();
            return string.Join("/", parts);
        }

        private void BindBonesAndFingers()
        {
            _coreBonePairs.Clear();
            _hairPairs.Clear();
            _clothesPairs.Clear();
            _tiePairs.Clear();
            _fingerPairs.Clear();
            _facePairs.Clear();
            _correctivePairs.Clear();
            _swayBones.Clear();

            _showBip001 = null;
            _showHandL = null;
            _showHandR = null;
            _showForearmL = null;
            _showForearmR = null;
            _showForeTwistL = null;
            _showForeTwist1L = null;
            _showForeTwistR = null;
            _showForeTwist1R = null;
            _showWeaponL = null;
            _showWeaponR = null;

            if (_showInstance == null || _battleBip001 == null) return;

            // Index Battle Bip001 subtree by EXACT relative path from Bip001 (prevents Bone_Hair04/12 name collisions!)
            Dictionary<string, Transform> battleByPath = new Dictionary<string, Transform>(256);
            Transform[] bAll = _battleBip001.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < bAll.Length; i++)
            {
                if (bAll[i] == _battleBip001) continue;
                string rel = GetRelativePath(_battleBip001, bAll[i]);
                if (!battleByPath.ContainsKey(rel))
                    battleByPath[rel] = bAll[i];
            }

            // Locate Show Bip001 & root Show Weapons
            Transform[] sTop = _showInstance.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < sTop.Length; i++)
            {
                Transform t = sTop[i];
                string n = t.name;
                if (n == "Bip001" && _showBip001 == null) _showBip001 = t;
                else if (n == "Bone_Weapon_L" && t.parent == _showInstance.transform)
                {
                    _showWeaponL = t;
                    _showRestWeaponPosL = t.localPosition;
                    _showRestWeaponRotL = t.localRotation;
                }
                else if (n == "Bone_Weapon_R" && t.parent == _showInstance.transform)
                {
                    _showWeaponR = t;
                    _showRestWeaponPosR = t.localPosition;
                    _showRestWeaponRotR = t.localRotation;
                }
            }
            if (_showBip001 == null) return;

            Dictionary<string, Transform> showByPath = new Dictionary<string, Transform>(256);
            Transform[] sAll = _showBip001.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < sAll.Length; i++)
            {
                Transform t = sAll[i];
                if (t == _showBip001) continue;
                string rel = GetRelativePath(_showBip001, t);
                if (!showByPath.ContainsKey(rel))
                    showByPath[rel] = t;

                string n = t.name;
                if (n == "Bip001 L Forearm") _showForearmL = t;
                else if (n == "Bip001 R Forearm") _showForearmR = t;
                else if (n == "Bip001 L Hand") _showHandL = t;
                else if (n == "Bip001 R Hand") _showHandR = t;
                else if (n == "Bip001 L ForeTwist") _showForeTwistL = t;
                else if (n == "Bip001 L ForeTwist1") _showForeTwist1L = t;
                else if (n == "Bip001 R ForeTwist") _showForeTwistR = t;
                else if (n == "Bip001 R ForeTwist1") _showForeTwist1R = t;

                // Collect secondary Hair, Coat, and Tie bones for procedural sway when no keyframes drive them
                if (n.StartsWith("Bone_Hair") || n.StartsWith("Bone_Clothes") || n.StartsWith("Bone_Tie"))
                {
                    int grp = n.StartsWith("Bone_Hair") ? 0 : (n.StartsWith("Bone_Clothes") ? 1 : 2);
                    float depthWeight = 0.55f;
                    if (t.parent != null && (t.parent.name.StartsWith("Bone_Hair") || t.parent.name.StartsWith("Bone_Clothes") || t.parent.name.StartsWith("Bone_Tie")))
                        depthWeight = 0.95f;
                    _swayBones.Add(new SwayBone
                    {
                        bone = t,
                        baseLocalRot = t.localRotation,
                        weight = depthWeight,
                        group = grp
                    });
                }
            }

            // 1. Build 22 core Bip001 bone pairs in strict parent-to-child order
            HashSet<string> corePathSet = new HashSet<string>(CoreBonePaths);
            for (int i = 0; i < CoreBonePaths.Length; i++)
            {
                string path = CoreBonePaths[i];
                if (battleByPath.TryGetValue(path, out Transform bTf) && showByPath.TryGetValue(path, out Transform sTf))
                    _coreBonePairs.Add(new BonePair { battleBone = bTf, showBone = sTf });
            }

            // 2. Build path-matched secondary chains (sTf is freshly instantiated -> exact immutable Show rest pose!)
            for (int i = 0; i < sAll.Length; i++)
            {
                Transform sTf = sAll[i];
                if (sTf == _showBip001) continue;
                string rel = GetRelativePath(_showBip001, sTf);
                if (corePathSet.Contains(rel)) continue;
                if (!battleByPath.TryGetValue(rel, out Transform bTf)) continue;

                string n = sTf.name;
                if (n.Contains("ForeTwist")) continue; // handled explicitly in ForeTwist sync

                if (n.Contains("Finger"))
                {
                    bool hasGrip = ShowWeaponGripFingers.TryGetValue(n, out Quaternion gRot);
                    bool isShowOnly = !BattleOverlapFingerNames.Contains(n);
                    Quaternion pureRestRot = sTf.localRotation;
                    if (hasGrip) sTf.localRotation = gRot;
                    _fingerPairs.Add(new ExtraBonePair
                    {
                        battleBone = bTf,
                        showBone = sTf,
                        showRestRot = pureRestRot,
                        showRestPos = sTf.localPosition,
                        gripRot = hasGrip ? gRot : pureRestRot,
                        hasGripRot = hasGrip,
                        isShowOnly = isShowOnly
                    });
                }
                else if (n.StartsWith("Bone_Hair"))
                {
                    _hairPairs.Add(new ExtraBonePair
                    {
                        battleBone = bTf,
                        showBone = sTf,
                        showRestRot = sTf.localRotation,
                        showRestPos = sTf.localPosition,
                        isShowOnly = !BattleOverlapHairPaths.Contains(rel)
                    });
                }
                else if (n.StartsWith("Bone_Clothes") || rel.Contains("Bone_Clothes"))
                {
                    _clothesPairs.Add(new ExtraBonePair
                    {
                        battleBone = bTf,
                        showBone = sTf,
                        showRestRot = sTf.localRotation,
                        showRestPos = sTf.localPosition,
                        isShowOnly = true
                    });
                }
                else if (n.StartsWith("Bone_Tie") || rel.Contains("Bone_Tie"))
                {
                    _tiePairs.Add(new ExtraBonePair
                    {
                        battleBone = bTf,
                        showBone = sTf,
                        showRestRot = sTf.localRotation,
                        showRestPos = sTf.localPosition,
                        isShowOnly = true
                    });
                }
                else if (n.StartsWith("BN_head"))
                {
                    _facePairs.Add(new ExtraBonePair
                    {
                        battleBone = bTf,
                        showBone = sTf,
                        showRestRot = sTf.localRotation,
                        showRestPos = sTf.localPosition,
                        isShowOnly = true
                    });
                }
                else if (n.StartsWith("Bone_Pocket") || n.StartsWith("Bone_Xigai") || n.StartsWith("Bone_Zhoubu"))
                {
                    _correctivePairs.Add(new ExtraBonePair
                    {
                        battleBone = bTf,
                        showBone = sTf,
                        showRestRot = sTf.localRotation,
                        showRestPos = sTf.localPosition,
                        isShowOnly = true
                    });
                }
            }

            _prevRootPos = transform.position;
            _springVelWS = Vector3.zero;
            _springLagWS = Vector3.zero;
            _swayInitialized = true;
        }

        private void LateUpdate()
        {
            if (IsEditorHiddenClone()) return;

            if (!useHighDetailShowModel)
            {
                if (_showInstance != null)
                {
                    CleanupShowModel();
                    if (_battleMidMesh != null) _battleMidMesh.enabled = true;
                    RefreshPlanarShadow();
                }
                return;
            }

            if (_showInstance == null && showHeroPrefab != null)
            {
                RebuildVisualModel();
            }

            if (_showInstance == null) return;

            if (_battleMidMesh != null && _battleMidMesh.enabled)
                _battleMidMesh.enabled = false;

            SyncShowRootTransform();
            SyncPoseNow(Application.isPlaying ? Time.deltaTime : 0f, mutateBattleWeaponBones: Application.isPlaying);
        }

        private static bool IsRotDifferent(Quaternion a, Quaternion b)
        {
            return Mathf.Abs(Quaternion.Dot(a, b)) < 0.99999f;
        }

        private static bool IsGroupAnimated(List<ExtraBonePair> pairs, bool checkPosition = false)
        {
            for (int i = 0; i < pairs.Count; i++)
            {
                ExtraBonePair ep = pairs[i];
                if (!ep.isShowOnly || ep.battleBone == null) continue;
                if (IsRotDifferent(ep.battleBone.localRotation, ep.showRestRot))
                    return true;
                if (checkPosition && (ep.battleBone.localPosition - ep.showRestPos).sqrMagnitude > 1e-7f)
                    return true;
            }
            return false;
        }

        private static void ApplyExtraGroup(List<ExtraBonePair> pairs, bool useKeyframed, bool copyPosition = false, bool useGripWhenIdle = false)
        {
            for (int i = 0; i < pairs.Count; i++)
            {
                ExtraBonePair ep = pairs[i];
                if (ep.showBone == null) continue;

                if (useKeyframed && ep.battleBone != null)
                {
                    ep.showBone.localRotation = ep.battleBone.localRotation;
                    if (copyPosition)
                        ep.showBone.localPosition = ep.battleBone.localPosition;
                }
                else
                {
                    ep.showBone.localRotation = (useGripWhenIdle && ep.hasGripRot) ? ep.gripRot : ep.showRestRot;
                    if (copyPosition)
                        ep.showBone.localPosition = ep.showRestPos;
                }
            }
        }

        private void SyncPoseNow(float dt, bool mutateBattleWeaponBones = false)
        {
            if (_battleBip001 == null || _showBip001 == null) return;

            // Self-heal binding if Show secondary bones were just added via prefab reimport in an open Scene
            if (_clothesPairs.Count == 0 && _battleBip001.Find("Bip001 Pelvis/Bip001 Spine/Bip001 Spine1/Bone_Clothes01") != null)
            {
                FindBattleReferences();
                BindBonesAndFingers();
            }

            // 1. Sync root Bip001 world position & rotation (keeps feet planted on ground & tracks Q high leaps!)
            _showBip001.position = _battleBip001.position;
            _showBip001.rotation = _battleBip001.rotation;

            // 2. Rotation-only retargeting on all 22 core Bip001 bones (preserves Show's exact anime proportions!)
            for (int i = 0; i < _coreBonePairs.Count; i++)
            {
                BonePair bp = _coreBonePairs[i];
                if (bp.battleBone != null && bp.showBone != null)
                    bp.showBone.localRotation = bp.battleBone.localRotation;
            }

            // 2b. Forearm twist chains: ALWAYS compute exact 3ds Max Biped 2-link twist strictly along live Forearm!
            //     Never copy stale _battleForeTwist rotations from Idleshow during crossfades or non-ForeTwist clips
            //     (ForeTwist is a sibling of Forearm under UpperArm, so any stale angle detaches the spiked ForeTwist1
            //     wristband from the Hand glove palm!).
            SyncForearmTwist(_showForearmL, _showHandL, _showForeTwistL, _showForeTwist1L, -90f);
            SyncForearmTwist(_showForearmR, _showHandR, _showForeTwistR, _showForeTwist1R, 90f);

            // 2c. Secondary Show chains (Hair, Clothes, Tie, Fingers, Face/Eyes, Corrective):
            //     Automatically switch to 1:1 keyframe sync whenever any bone in the group is animated!
            bool hairKeyframed = IsGroupAnimated(_hairPairs);
            bool clothesKeyframed = IsGroupAnimated(_clothesPairs);
            bool tieKeyframed = IsGroupAnimated(_tiePairs);
            bool fingersKeyframed = !forceWeaponGripFingers && IsGroupAnimated(_fingerPairs);
            bool faceKeyframed = IsGroupAnimated(_facePairs, checkPosition: true);
            bool correctiveKeyframed = IsGroupAnimated(_correctivePairs, checkPosition: true);

            ApplyExtraGroup(_hairPairs, hairKeyframed);
            ApplyExtraGroup(_clothesPairs, clothesKeyframed);
            ApplyExtraGroup(_tiePairs, tieKeyframed);
            ApplyExtraGroup(_fingerPairs, fingersKeyframed, copyPosition: false, useGripWhenIdle: true);
            ApplyExtraGroup(_facePairs, faceKeyframed, copyPosition: true);
            ApplyExtraGroup(_correctivePairs, correctiveKeyframed, copyPosition: true);

            // 3. Weapons: hide cleanly in Normal mode; in Combat mode ALWAYS drive High-Detail blades from
            //    Battle hand weapons (Bone_Weapon_L01/R01) so stale Idleshow/Normal Bone_Weapon_L/R curves never hide them!
            if (_showWeaponRenderer != null)
                _showWeaponRenderer.enabled = !forceHideWeapons;

            if (!forceHideWeapons)
            {
                bool showWeaponKeyframed = !forceBattleHandWeapons &&
                    ((_battleShowWeaponL != null && (IsRotDifferent(_battleShowWeaponL.localRotation, _showRestWeaponRotL) ||
                                                    (_battleShowWeaponL.localPosition - _showRestWeaponPosL).sqrMagnitude > 1e-6f)) ||
                     (_battleShowWeaponR != null && (IsRotDifferent(_battleShowWeaponR.localRotation, _showRestWeaponRotR) ||
                                                    (_battleShowWeaponR.localPosition - _showRestWeaponPosR).sqrMagnitude > 1e-6f)));

                if (showWeaponKeyframed)
                {
                    if (_showWeaponL != null && _battleShowWeaponL != null)
                    {
                        _showWeaponL.localPosition = _battleShowWeaponL.localPosition;
                        _showWeaponL.localRotation = _battleShowWeaponL.localRotation;
                        _showWeaponL.localScale = _battleShowWeaponL.localScale;
                    }
                    if (_showWeaponR != null && _battleShowWeaponR != null)
                    {
                        _showWeaponR.localPosition = _battleShowWeaponR.localPosition;
                        _showWeaponR.localRotation = _battleShowWeaponR.localRotation;
                        _showWeaponR.localScale = _battleShowWeaponR.localScale;
                    }
                }
                else
                {
                    Vector3 handDeltaL = Vector3.zero;
                    Vector3 handDeltaR = Vector3.zero;
                    if (alignWeaponToShowHands)
                    {
                        if (_battleHandL != null && _showHandL != null)
                            handDeltaL = _showHandL.position - _battleHandL.position;
                        if (_battleHandR != null && _showHandR != null)
                            handDeltaR = _showHandR.position - _battleHandR.position;

                        if (mutateBattleWeaponBones)
                        {
                            ApplyNonAccumulatingWeaponDelta(_battleWeaponL01, handDeltaL, DefaultCombatWeaponPosL,
                                ref _hasAppliedWeaponDeltaL, ref _preMutatedWeaponLocalPosL, ref _lastMutatedWeaponLocalPosL);
                            ApplyNonAccumulatingWeaponDelta(_battleWeaponR01, handDeltaR, DefaultCombatWeaponPosR,
                                ref _hasAppliedWeaponDeltaR, ref _preMutatedWeaponLocalPosR, ref _lastMutatedWeaponLocalPosR);
                            handDeltaL = Vector3.zero;
                            handDeltaR = Vector3.zero;
                        }
                    }

                    SyncWeaponBone(_battleWeaponL01, _showWeaponL, leftWeaponOffset, Quaternion.Euler(leftWeaponEuler), handDeltaL, DefaultCombatWeaponPosL);
                    SyncWeaponBone(_battleWeaponR01, _showWeaponR, rightWeaponOffset, Quaternion.Euler(rightWeaponEuler), handDeltaR, DefaultCombatWeaponPosR);
                }
            }

            // 4. Gentle spring-inertia secondary sway ONLY when MagicaCloth2 is not driving Hair/Clothes/Tie
            bool useRealMagicaCloth = Application.isPlaying && HasActiveShowMagicaCloth;
            if (!useRealMagicaCloth && enableSecondarySway && dt > 0.0001f && _swayBones.Count > 0 && (!hairKeyframed || !clothesKeyframed || !tieKeyframed))
            {
                UpdateSecondarySway(Mathf.Min(dt, 0.05f), hairKeyframed, clothesKeyframed, tieKeyframed);
            }
        }

        private static void SyncForearmTwist(Transform forearm, Transform hand, Transform foreTwist, Transform foreTwist1, float neutralHandTwistX)
        {
            if (forearm == null || foreTwist == null) return;

            // Exact 3ds Max Biped 2-link forearm twist distribution (1/3 ForeTwist, 1/3 ForeTwist1, 1/3 Hand)
            float stepDeg = 0f;
            if (hand != null)
            {
                Quaternion qh = hand.localRotation;
                float len = Mathf.Sqrt(qh.x * qh.x + qh.w * qh.w);
                if (len > 0.0001f)
                {
                    float handTwistX = 2f * Mathf.Atan2(qh.x / len, qh.w / len) * Mathf.Rad2Deg;
                    float delta = Mathf.DeltaAngle(neutralHandTwistX, handTwistX);
                    stepDeg = Mathf.Clamp(delta / 3f, -45f, 45f);
                }
            }

            Quaternion stepTwist = Quaternion.AngleAxis(stepDeg, Vector3.right);
            foreTwist.localPosition = forearm.localPosition;
            foreTwist.localRotation = forearm.localRotation * stepTwist;
            if (foreTwist1 != null)
            {
                foreTwist1.localRotation = stepTwist;
            }
        }

        private static void ApplyNonAccumulatingWeaponDelta(
            Transform weaponBone, Vector3 worldDelta, Vector3 defaultLocalPos,
            ref bool hasApplied, ref Vector3 preMutatedLocalPos, ref Vector3 lastMutatedLocalPos)
        {
            if (weaponBone == null) return;

            // Undo our own previous-frame offset if Animator didn't overwrite localPosition this frame
            if (hasApplied && (weaponBone.localPosition - lastMutatedLocalPos).sqrMagnitude < 1e-8f)
                weaponBone.localPosition = preMutatedLocalPos;

            // Guard against runaway / corrupted scene overrides far from the hand
            if (weaponBone.localPosition.sqrMagnitude > 4.0f)
            {
                weaponBone.localPosition = defaultLocalPos;
                weaponBone.localRotation = DefaultCombatWeaponRot;
            }
            if (weaponBone.localScale.sqrMagnitude < 1e-10f)
                weaponBone.localScale = DefaultCombatWeaponScale;

            preMutatedLocalPos = weaponBone.localPosition;
            weaponBone.position += worldDelta;
            lastMutatedLocalPos = weaponBone.localPosition;
            hasApplied = true;
        }

        private void SyncWeaponBone(Transform battleWeapon, Transform showWeapon, Vector3 localOffset, Quaternion rotAlign, Vector3 extraWorldOffset, Vector3 defaultLocalPos)
        {
            if (battleWeapon == null || showWeapon == null) return;

            // If battleWeapon drifted far from hand in Edit Mode (e.g. stale scene override), compute pose cleanly from parent hand
            if (battleWeapon.localPosition.sqrMagnitude > 4.0f && battleWeapon.parent != null)
            {
                Vector3 fallbackWorldPos = battleWeapon.parent.TransformPoint(defaultLocalPos);
                Quaternion fallbackWorldRot = battleWeapon.parent.rotation * DefaultCombatWeaponRot;
                Vector3 localOffScaled = Vector3.Scale(localOffset, Vector3.Scale(DefaultCombatWeaponScale, transform.lossyScale));
                showWeapon.position = fallbackWorldPos + fallbackWorldRot * localOffScaled + extraWorldOffset;
                showWeapon.rotation = fallbackWorldRot * rotAlign;
            }
            else
            {
                showWeapon.position = battleWeapon.TransformPoint(localOffset) + extraWorldOffset;
                showWeapon.rotation = battleWeapon.rotation * rotAlign;
            }

            // Use battleWeapon.localScale * root lossyScale so Idleshow's 0.617 Hand shrink never shrinks blades during crossfade,
            // while still faithfully honoring Battle clip sheathing (e.g. 0.001 in Idlerest, 0.01 in Dance, 0.02 in Spell3 / Recall)
            Vector3 localSca = battleWeapon.localScale;
            if (forceBattleHandWeapons && localSca.sqrMagnitude < 1e-10f)
                localSca = DefaultCombatWeaponScale;

            Vector3 targetWorldScale = Vector3.Scale(localSca, transform.lossyScale) * weaponScale;
            Vector3 parentScale = showWeapon.parent != null ? showWeapon.parent.lossyScale : Vector3.one;
            showWeapon.localScale = new Vector3(
                targetWorldScale.x / Mathf.Max(0.0001f, parentScale.x),
                targetWorldScale.y / Mathf.Max(0.0001f, parentScale.y),
                targetWorldScale.z / Mathf.Max(0.0001f, parentScale.z)
            );
        }

        private void UpdateSecondarySway(float dt, bool hairKeyframed, bool clothesKeyframed, bool tieKeyframed)
        {
            Vector3 curPos = _battleBip001 != null ? _battleBip001.position : transform.position;
            if (!_swayInitialized)
            {
                _prevRootPos = curPos;
                _swayInitialized = true;
                return;
            }

            Vector3 vel = (curPos - _prevRootPos) / dt;
            _prevRootPos = curPos;
            if (vel.sqrMagnitude > 400f) vel = vel.normalized * 20f;

            Vector3 targetLag = Vector3.ClampMagnitude(-vel * 0.09f, 1.0f);
            Vector3 force = (targetLag - _springLagWS) * 65f - _springVelWS * 10.5f;
            _springVelWS += force * dt;
            _springLagWS += _springVelWS * dt;

            float idleWave = Mathf.Sin(Time.time * 2.4f) * 0.06f;

            for (int i = 0; i < _swayBones.Count; i++)
            {
                SwayBone sb = _swayBones[i];
                if (sb.bone == null || sb.bone.parent == null) continue;
                if (sb.group == 0 && hairKeyframed) continue;
                if (sb.group == 1 && clothesKeyframed) continue;
                if (sb.group == 2 && tieKeyframed) continue;

                float str = (sb.group == 0 ? hairSwayStrength : clothSwayStrength) * sb.weight;
                if (str <= 0.001f)
                {
                    sb.bone.localRotation = sb.baseLocalRot;
                    continue;
                }

                Vector3 localLag = sb.bone.parent.InverseTransformDirection(_springLagWS);
                float pitchDeg = Mathf.Clamp((localLag.z + idleWave) * maxSwayDegrees * str, -maxSwayDegrees, maxSwayDegrees);
                float rollDeg = Mathf.Clamp(-localLag.x * maxSwayDegrees * 0.7f * str, -maxSwayDegrees, maxSwayDegrees);

                sb.bone.localRotation = sb.baseLocalRot * Quaternion.Euler(rollDeg, 0f, pitchDeg);
            }
        }

        private void RefreshPlanarShadow()
        {
            AoVPlanarShadow shadow = GetComponent<AoVPlanarShadow>();
            if (shadow != null && shadow.enabled)
            {
                shadow.RebuildProxies();
            }
        }

        private void CleanupShowModel()
        {
            _coreBonePairs.Clear();
            _hairPairs.Clear();
            _clothesPairs.Clear();
            _tiePairs.Clear();
            _fingerPairs.Clear();
            _facePairs.Clear();
            _correctivePairs.Clear();
            _swayBones.Clear();

            if (_showInstance != null)
            {
                if (Application.isPlaying) Destroy(_showInstance);
                else DestroyImmediate(_showInstance);
                _showInstance = null;
            }
            _cachedShowRenderers = null;
            _cachedShowCloths = null;

            // Also sweep any legacy child __ShowHighDetailVisual left from earlier sessions
            Transform orphan = transform.Find("__ShowHighDetailVisual");
            if (orphan != null)
            {
                if (Application.isPlaying) Destroy(orphan.gameObject);
                else DestroyImmediate(orphan.gameObject);
            }
        }
    }
}
