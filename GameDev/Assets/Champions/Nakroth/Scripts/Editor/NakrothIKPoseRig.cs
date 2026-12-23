#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Nakroth15010.Editor
{
    /// <summary>
    /// Interactive Scene-View Full-Body IK Rig for Nakroth 15010 (Bip001 skeleton):
    /// - 9 IK Control Handles:
    ///     1. Hông (IK_Hips)        — Bip001 root move/rotate + automatic Foot Pinning (PinFeet)
    ///     2. Ngực (IK_Chest)       — 3-bone Spine/Spine1/Spine2 distributed torso bend & twist
    ///     3. Vai L/R (IK_Shoulder) — Clavicle aim & shrug IK
    ///     4. Tay L/R (IK_Hand)     — Exact 2-Bone Analytical Arm IK (UpperArm -> Forearm -> Hand)
    ///     5. Chân L/R (IK_Foot)    — Exact 2-Bone Analytical Leg IK (Thigh -> Calf -> Foot)
    ///     6. Cổ (IK_Neck)          — Neck crane/tilt aim IK
    ///     7. Đầu (IK_Head)         — Look-At IK distributed 35% Neck + 65% Head
    /// - Plus 4 optional Pole Targets (Pole_Elbow_L/R, Pole_Knee_L/R) for exact bend-plane control.
    /// - Works natively with UnityBlenderControl (G / R / X-Y-Z / MMB axis lock) AND Unity gizmos,
    ///   and records clean keyframes into Unity's Animation Window + single-step Ctrl+Z Undo!
    /// </summary>
    [InitializeOnLoad]
    public static class NakrothIKPoseRig
    {
        public enum ControlKind
        {
            Hips,
            Chest,
            ShoulderL,
            ShoulderR,
            HandL,
            HandR,
            FootL,
            FootR,
            Neck,
            HeadLookAt,
            PoleElbowL,
            PoleElbowR,
            PoleKneeL,
            PoleKneeR
        }

        public class IKControl
        {
            public ControlKind kind;
            public string objectName;
            public string displayLabel;
            public bool isPole;
            public Color color;
            public float handleScale;
            public Transform proxy;
            public Vector3 syncedPos;
            public Quaternion syncedRot;
            public Vector3 customPoleLocalOffset; // relative to heroRoot when user moves a pole
            public bool hasCustomPoleOffset;
        }

        private struct BoneSnapshot
        {
            public Transform bone;
            public Vector3 startLocalPos;
            public Quaternion startLocalRot;
            public Vector3 startWorldPos;
            public Quaternion startWorldRot;
            public bool recordPosition;
        }

        private const string PrefIkEnabled = "Nakroth15010.IKRig.Enabled";
        private const string PrefPinFeet = "Nakroth15010.IKRig.PinFeet.v2";
        private const string PrefPinHands = "Nakroth15010.IKRig.PinHands.v2";
        private const string PrefShowPoles = "Nakroth15010.IKRig.ShowPoles";

        // Hidden from Hierarchy & never saved into Scene/Build, WITHOUT HideFlags.NotEditable
        // so Unity gizmos, Inspector, Selection.transforms, and UnityBlenderControl (G/R/MMB) work natively!
        private const HideFlags IkProxyHideFlags =
            HideFlags.HideInHierarchy | HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild | HideFlags.DontUnloadUnusedAsset;

        private static bool _ikEnabled;
        private static bool _pinFeet;
        private static bool _pinHands;
        private static bool _showPoles;

        // Bound skeleton bones
        private static Transform _heroRoot;
        private static Transform _bip001;
        private static Transform _pelvis;
        private static Transform _spine;
        private static Transform _spine1;
        private static Transform _spine2;
        private static Transform _neck;
        private static Transform _head;
        private static Transform _clavL, _upperArmL, _forearmL, _handL;
        private static Transform _clavR, _upperArmR, _forearmR, _handR;
        private static Transform _thighL, _calfL, _footL;
        private static Transform _thighR, _calfR, _footR;

        // Hidden proxy container at scene root (never saved into Scene/Prefab)
        private static GameObject _rigContainer;
        private static readonly List<IKControl> _controls = new List<IKControl>(14);
        private static readonly Dictionary<Transform, IKControl> _proxyLookup = new Dictionary<Transform, IKControl>(14);

        // Active IK drag session
        private static IKControl _activeControl;
        private static Vector3 _dragStartProxyPos;
        private static Quaternion _dragStartProxyRot;
        private static Vector3 _lastObservedProxyPos;
        private static Quaternion _lastObservedProxyRot;
        private static double _lastProxyChangeTime;
        private static bool _dragStartedWithUbc;
        private static readonly List<BoneSnapshot> _boneSnapshots = new List<BoneSnapshot>(16);

        // Captured drag-start geometric anchors (drift-free solving from start pose!)
        private static Vector3 _dragPinnedFootLPos, _dragPinnedFootRPos;
        private static Quaternion _dragPinnedFootLRot, _dragPinnedFootRRot;
        private static Vector3 _dragPinnedHandLPos, _dragPinnedHandRPos;
        private static Quaternion _dragPinnedHandLRot, _dragPinnedHandRRot;
        private static Vector3 _dragPoleElbowL, _dragPoleElbowR, _dragPoleKneeL, _dragPoleKneeR;
        private static Vector3 _dragStartHeadPos, _dragStartSpinePos, _dragStartSpine2Pos;
        private static Vector3 _dragStartClavLPos, _dragStartClavRPos, _dragStartNeckPos;

        // Cached UnityBlenderControl active-transform reflection
        private static FieldInfo _ubcCurrentModeField;
        private static bool _ubcLookedUp;

        public static bool IsEnabled
        {
            get => _ikEnabled;
            set
            {
                if (_ikEnabled == value) return;
                _ikEnabled = value;
                EditorPrefs.SetBool(PrefIkEnabled, _ikEnabled);
                if (!_ikEnabled)
                {
                    AbortActiveDrag();
                    CleanupRigContainer();
                }
                else
                {
                    SyncRigToCharacter();
                }
                SceneView.RepaintAll();
            }
        }

        public static bool PinFeet
        {
            get => _pinFeet;
            set
            {
                if (_pinFeet == value) return;
                _pinFeet = value;
                EditorPrefs.SetBool(PrefPinFeet, _pinFeet);
                SceneView.RepaintAll();
            }
        }

        public static bool PinHands
        {
            get => _pinHands;
            set
            {
                if (_pinHands == value) return;
                _pinHands = value;
                EditorPrefs.SetBool(PrefPinHands, _pinHands);
                SceneView.RepaintAll();
            }
        }

        public static bool ShowPoles
        {
            get => _showPoles;
            set
            {
                if (_showPoles == value) return;
                _showPoles = value;
                EditorPrefs.SetBool(PrefShowPoles, _showPoles);
                SceneView.RepaintAll();
            }
        }

        static NakrothIKPoseRig()
        {
            _ikEnabled = EditorPrefs.GetBool(PrefIkEnabled, true);
            _pinFeet = EditorPrefs.GetBool(PrefPinFeet, true);
            _pinHands = EditorPrefs.GetBool(PrefPinHands, true);
            _showPoles = EditorPrefs.GetBool(PrefShowPoles, false);

            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.update += OnEditorUpdate;

            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;

            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeReload;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeReload;

            Selection.selectionChanged -= OnSelectionChanged;
            Selection.selectionChanged += OnSelectionChanged;
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            AbortActiveDrag();
            CleanupRigContainer();
        }

        private static void OnBeforeReload()
        {
            AbortActiveDrag();
            CleanupRigContainer();
        }

        private static void OnSelectionChanged()
        {
            if (_activeControl != null && Selection.activeTransform != _activeControl.proxy)
            {
                FinishOrCancelActiveDrag();
            }
        }

        public static bool IsIKProxy(Transform t)
        {
            return t != null && _proxyLookup.ContainsKey(t);
        }

        public static string GetControlLabel(Transform t)
        {
            if (t != null && _proxyLookup.TryGetValue(t, out IKControl ctrl))
                return ctrl.displayLabel;
            return null;
        }

        public static void RefreshProxies()
        {
            SyncAllProxiesFromSkeleton();
        }

        public static bool ResetSelectedIKChainToRestPose()
        {
            return ClearSelectedIKTransform(clearLoc: true, clearRot: true, clearScale: true);
        }

        /// <summary>
        /// Blender-style Clear Transform (Location / Rotation / Scale / All) for one or more selected IK handles.
        /// - On IK_Hips: Loc clears Bip001 position, Rot clears Bip001 + Spine1 rotation, Scale clears scale.
        /// - On IK_Hand / IK_Foot: Loc clears limb reach bones (bringing hand/foot back to rest location),
        ///   Rot clears wrist/ankle rotation, Scale clears chain scale, All clears the full chain.
        /// - On IK_Neck / IK_Head: preserves L/R Clavicle world pos+rot so shoulders stay completely still.
        /// </summary>
        public static bool ClearSelectedIKTransform(bool clearLoc, bool clearRot, bool clearScale)
        {
            if (!clearLoc && !clearRot && !clearScale) return false;

            Transform[] sel = Selection.transforms;
            if (sel == null || sel.Length == 0) return false;

            List<IKControl> selectedControls = new List<IKControl>(sel.Length);
            for (int i = 0; i < sel.Length; i++)
            {
                if (sel[i] != null && _proxyLookup.TryGetValue(sel[i], out IKControl c))
                    selectedControls.Add(c);
            }
            if (selectedControls.Count == 0) return false;

            bool selectedShoulderL = false;
            bool selectedShoulderR = false;
            bool anyNeckOrHead = false;
            for (int i = 0; i < selectedControls.Count; i++)
            {
                ControlKind k = selectedControls[i].kind;
                if (k == ControlKind.ShoulderL || k == ControlKind.HandL || k == ControlKind.PoleElbowL) selectedShoulderL = true;
                if (k == ControlKind.ShoulderR || k == ControlKind.HandR || k == ControlKind.PoleElbowR) selectedShoulderR = true;
                if (k == ControlKind.Neck || k == ControlKind.HeadLookAt) anyNeckOrHead = true;
            }

            bool preserveClavL = anyNeckOrHead && !selectedShoulderL && (clearLoc || clearRot);
            bool preserveClavR = anyNeckOrHead && !selectedShoulderR && (clearLoc || clearRot);

            List<Transform> undoBones = new List<Transform>(16);
            void AddUndo(Transform t) { if (t != null && !undoBones.Contains(t)) undoBones.Add(t); }

            for (int i = 0; i < selectedControls.Count; i++)
            {
                List<Transform> driven = GetBonesDrivenBy(selectedControls[i].kind, includePinnedLimbs: false);
                for (int j = 0; j < driven.Count; j++) AddUndo(driven[j]);
            }
            if (preserveClavL) AddUndo(_clavL);
            if (preserveClavR) AddUndo(_clavR);
            if (undoBones.Count == 0) return false;

            Vector3 preClavLPos = _clavL != null ? _clavL.position : Vector3.zero;
            Quaternion preClavLRot = _clavL != null ? _clavL.rotation : Quaternion.identity;
            Vector3 preClavRPos = _clavR != null ? _clavR.position : Vector3.zero;
            Quaternion preClavRRot = _clavR != null ? _clavR.rotation : Quaternion.identity;

            string what = (clearLoc && clearRot && clearScale) ? "All" :
                          clearLoc ? "Location" :
                          clearRot ? "Rotation" : "Scale";
            string label = $"Clear IK {what}";

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(label);
            Undo.RecordObjects(undoBones.ToArray(), label);

            for (int i = 0; i < selectedControls.Count; i++)
            {
                IKControl ctrl = selectedControls[i];
                ApplyClearToIKControl(ctrl, clearLoc, clearRot, clearScale);
            }

            if (preserveClavL && _clavL != null)
            {
                _clavL.SetPositionAndRotation(preClavLPos, preClavLRot);
                PrefabUtility.RecordPrefabInstancePropertyModifications(_clavL);
                EditorUtility.SetDirty(_clavL);
            }
            if (preserveClavR && _clavR != null)
            {
                _clavR.SetPositionAndRotation(preClavRPos, preClavRRot);
                PrefabUtility.RecordPrefabInstancePropertyModifications(_clavR);
                EditorUtility.SetDirty(_clavR);
            }

            Undo.FlushUndoRecordObjects();
            Undo.CollapseUndoOperations(group);

            SyncAllProxiesFromSkeleton();
            SceneView.RepaintAll();
            return true;
        }

        private static void ApplyClearToIKControl(IKControl ctrl, bool clearLoc, bool clearRot, bool clearScale)
        {
            void ResetBone(Transform b, bool pos, bool rot, bool scale)
            {
                if (b == null) return;
                Transform src = PrefabUtility.GetCorrespondingObjectFromSource(b);
                if (pos) b.localPosition = src != null ? src.localPosition : Vector3.zero;
                if (rot) b.localRotation = src != null ? src.localRotation : Quaternion.identity;
                if (scale) b.localScale = src != null ? src.localScale : Vector3.one;
                PrefabUtility.RecordPrefabInstancePropertyModifications(b);
                EditorUtility.SetDirty(b);
            }

            switch (ctrl.kind)
            {
                case ControlKind.Hips:
                    ResetBone(_bip001, clearLoc, clearRot, clearScale);
                    ResetBone(_spine1, clearLoc, clearRot, clearScale);
                    break;

                case ControlKind.HandL:
                {
                    Quaternion savedWristWorldRot = _handL != null ? _handL.rotation : Quaternion.identity;
                    if (clearLoc)
                    {
                        ResetBone(_clavL, true, true, clearScale);
                        ResetBone(_upperArmL, true, true, clearScale);
                        ResetBone(_forearmL, true, true, clearScale);
                        if (!clearRot && _handL != null)
                        {
                            _handL.rotation = savedWristWorldRot;
                            if (clearScale) ResetBone(_handL, false, false, true);
                            else { PrefabUtility.RecordPrefabInstancePropertyModifications(_handL); EditorUtility.SetDirty(_handL); }
                        }
                        else
                        {
                            ResetBone(_handL, true, clearRot, clearScale);
                        }
                        IKControl pole = GetControl(ControlKind.PoleElbowL);
                        if (pole != null) pole.hasCustomPoleOffset = false;
                    }
                    else
                    {
                        if (clearScale)
                        {
                            ResetBone(_clavL, false, false, true);
                            ResetBone(_upperArmL, false, false, true);
                            ResetBone(_forearmL, false, false, true);
                        }
                        ResetBone(_handL, false, clearRot, clearScale);
                    }
                    break;
                }

                case ControlKind.HandR:
                {
                    Quaternion savedWristWorldRot = _handR != null ? _handR.rotation : Quaternion.identity;
                    if (clearLoc)
                    {
                        ResetBone(_clavR, true, true, clearScale);
                        ResetBone(_upperArmR, true, true, clearScale);
                        ResetBone(_forearmR, true, true, clearScale);
                        if (!clearRot && _handR != null)
                        {
                            _handR.rotation = savedWristWorldRot;
                            if (clearScale) ResetBone(_handR, false, false, true);
                            else { PrefabUtility.RecordPrefabInstancePropertyModifications(_handR); EditorUtility.SetDirty(_handR); }
                        }
                        else
                        {
                            ResetBone(_handR, true, clearRot, clearScale);
                        }
                        IKControl pole = GetControl(ControlKind.PoleElbowR);
                        if (pole != null) pole.hasCustomPoleOffset = false;
                    }
                    else
                    {
                        if (clearScale)
                        {
                            ResetBone(_clavR, false, false, true);
                            ResetBone(_upperArmR, false, false, true);
                            ResetBone(_forearmR, false, false, true);
                        }
                        ResetBone(_handR, false, clearRot, clearScale);
                    }
                    break;
                }

                case ControlKind.FootL:
                {
                    Quaternion savedAnkleWorldRot = _footL != null ? _footL.rotation : Quaternion.identity;
                    if (clearLoc)
                    {
                        ResetBone(_thighL, true, true, clearScale);
                        ResetBone(_calfL, true, true, clearScale);
                        if (!clearRot && _footL != null)
                        {
                            _footL.rotation = savedAnkleWorldRot;
                            if (clearScale) ResetBone(_footL, false, false, true);
                            else { PrefabUtility.RecordPrefabInstancePropertyModifications(_footL); EditorUtility.SetDirty(_footL); }
                        }
                        else
                        {
                            ResetBone(_footL, true, clearRot, clearScale);
                        }
                        IKControl pole = GetControl(ControlKind.PoleKneeL);
                        if (pole != null) pole.hasCustomPoleOffset = false;
                    }
                    else
                    {
                        if (clearScale)
                        {
                            ResetBone(_thighL, false, false, true);
                            ResetBone(_calfL, false, false, true);
                        }
                        ResetBone(_footL, false, clearRot, clearScale);
                    }
                    break;
                }

                case ControlKind.FootR:
                {
                    Quaternion savedAnkleWorldRot = _footR != null ? _footR.rotation : Quaternion.identity;
                    if (clearLoc)
                    {
                        ResetBone(_thighR, true, true, clearScale);
                        ResetBone(_calfR, true, true, clearScale);
                        if (!clearRot && _footR != null)
                        {
                            _footR.rotation = savedAnkleWorldRot;
                            if (clearScale) ResetBone(_footR, false, false, true);
                            else { PrefabUtility.RecordPrefabInstancePropertyModifications(_footR); EditorUtility.SetDirty(_footR); }
                        }
                        else
                        {
                            ResetBone(_footR, true, clearRot, clearScale);
                        }
                        IKControl pole = GetControl(ControlKind.PoleKneeR);
                        if (pole != null) pole.hasCustomPoleOffset = false;
                    }
                    else
                    {
                        if (clearScale)
                        {
                            ResetBone(_thighR, false, false, true);
                            ResetBone(_calfR, false, false, true);
                        }
                        ResetBone(_footR, false, clearRot, clearScale);
                    }
                    break;
                }

                default:
                {
                    // Chest, Shoulders, Neck, Head, Elbows, Knees:
                    // Both G (aim) and R (rotate) drive rotations on these chains, so Loc or Rot resets their pose cleanly.
                    bool resetPoseRot = clearRot || clearLoc;
                    List<Transform> driven = GetBonesDrivenBy(ctrl.kind, includePinnedLimbs: false);
                    for (int j = 0; j < driven.Count; j++)
                        ResetBone(driven[j], clearLoc, resetPoseRot, clearScale);
                    if (clearLoc || clearRot)
                        ctrl.hasCustomPoleOffset = false;
                    break;
                }
            }
        }

        // ---------------------------------------------------------------------
        // Editor Update Loop — Live IK Solving & Clean Animation Window Commit
        // ---------------------------------------------------------------------

        private static void OnEditorUpdate()
        {
            if (Application.isPlaying)
            {
                if (_rigContainer != null) CleanupRigContainer();
                return;
            }

            if (!_ikEnabled)
            {
                if (_rigContainer != null) CleanupRigContainer();
                return;
            }

            if (!EnsureCharacterBound())
            {
                if (_rigContainer != null) CleanupRigContainer();
                return;
            }

            EnsureRigContainerBuilt();
            UpdateIKTick();
        }

        public static void EnsureSyncedForSceneGUI(Transform preferredHeroRoot)
        {
            if (Application.isPlaying || !_ikEnabled) return;

            if (preferredHeroRoot != null && preferredHeroRoot != _heroRoot && preferredHeroRoot.Find("Bip001") != null)
            {
                AbortActiveDrag();
                BindCharacter(preferredHeroRoot);
            }

            if (!EnsureCharacterBound()) return;
            EnsureRigContainerBuilt();
            UpdateIKTick();
        }

        private static void UpdateIKTick()
        {
            if (_controls.Count == 0 || _bip001 == null) return;

            bool ubcActive = IsUnityBlenderTransformActive();

            if (_activeControl == null)
            {
                // Detect if user started moving/rotating any selected IK proxy (via G/R or Unity gizmo!)
                Transform sel = Selection.activeTransform;
                if (sel != null && _proxyLookup.TryGetValue(sel, out IKControl selCtrl) && selCtrl.proxy != null)
                {
                    if (HasTransformChanged(selCtrl.proxy.position, selCtrl.proxy.rotation, selCtrl.syncedPos, selCtrl.syncedRot))
                    {
                        BeginDragSession(selCtrl, ubcActive);
                        SolveActiveControlFromSnapshots();
                        SyncNonActiveProxiesFromSkeleton();
                        SceneView.RepaintAll();
                        return;
                    }
                }

                // Otherwise keep all IK handles smoothly glued to the character's live pose
                SyncAllProxiesFromSkeleton();
                return;
            }

            // Active drag session in progress
            if (_activeControl.proxy == null)
            {
                AbortActiveDrag();
                return;
            }

            if (ubcActive)
                _dragStartedWithUbc = true;

            bool movedThisTick = HasTransformChanged(
                _activeControl.proxy.position, _activeControl.proxy.rotation,
                _lastObservedProxyPos, _lastObservedProxyRot
            );

            if (movedThisTick)
            {
                _lastObservedProxyPos = _activeControl.proxy.position;
                _lastObservedProxyRot = _activeControl.proxy.rotation;
                _lastProxyChangeTime = EditorApplication.timeSinceStartup;
                SolveActiveControlFromSnapshots();
                SyncNonActiveProxiesFromSkeleton();
                SceneView.RepaintAll();
            }

            // Decide when drag has finished cleanly
            bool finished = false;
            if (_dragStartedWithUbc && !ubcActive)
            {
                // UnityBlenderControl just Applied (LMB/Enter) or Cancelled (RMB/Esc)!
                finished = true;
            }
            else if (!_dragStartedWithUbc && GUIUtility.hotControl == 0 && !ubcActive)
            {
                // Standard Unity gizmo release or direct numeric edit finished
                if (EditorApplication.timeSinceStartup - _lastProxyChangeTime > 0.08d)
                    finished = true;
            }

            if (finished)
            {
                FinishOrCancelActiveDrag();
            }
        }

        private static bool HasTransformChanged(Vector3 posA, Quaternion rotA, Vector3 posB, Quaternion rotB)
        {
            if ((posA - posB).sqrMagnitude > 1e-8f) return true;
            if (Mathf.Abs(Quaternion.Dot(rotA, rotB)) < 0.999999f) return true;
            return false;
        }

        private static bool IsUnityBlenderTransformActive()
        {
            if (!_ubcLookedUp)
            {
                _ubcLookedUp = true;
                Type t = Type.GetType("BlenderManager, Unity.UnityBlenderControl.Editor");
                if (t != null)
                    _ubcCurrentModeField = t.GetField("CurrentTransformMode", BindingFlags.Public | BindingFlags.Static);
            }
            return _ubcCurrentModeField != null && _ubcCurrentModeField.GetValue(null) != null;
        }

        // ---------------------------------------------------------------------
        // Drag Session Start / Commit / Cancel (Clean Undo + Animation Record)
        // ---------------------------------------------------------------------

        private static void BeginDragSession(IKControl ctrl, bool ubcActive)
        {
            _activeControl = ctrl;
            _dragStartProxyPos = ctrl.syncedPos;
            _dragStartProxyRot = ctrl.syncedRot;
            _lastObservedProxyPos = ctrl.proxy.position;
            _lastObservedProxyRot = ctrl.proxy.rotation;
            _lastProxyChangeTime = EditorApplication.timeSinceStartup;
            _dragStartedWithUbc = ubcActive;

            // Capture current bone snapshots BEFORE solving
            _boneSnapshots.Clear();
            bool counterCompensateClavicles = ctrl.kind == ControlKind.Neck || ctrl.kind == ControlKind.HeadLookAt;
            List<Transform> driven = GetBonesDrivenBy(ctrl.kind, includePinnedLimbs: true);
            for (int i = 0; i < driven.Count; i++)
            {
                Transform b = driven[i];
                if (b == null) continue;
                _boneSnapshots.Add(new BoneSnapshot
                {
                    bone = b,
                    startLocalPos = b.localPosition,
                    startLocalRot = b.localRotation,
                    startWorldPos = b.position,
                    startWorldRot = b.rotation,
                    recordPosition = (b == _bip001) || (counterCompensateClavicles && (b == _clavL || b == _clavR))
                });
            }

            // Capture geometric anchors at drag start so solving is 100% drift-free
            if (_footL != null) { _dragPinnedFootLPos = _footL.position; _dragPinnedFootLRot = _footL.rotation; }
            if (_footR != null) { _dragPinnedFootRPos = _footR.position; _dragPinnedFootRRot = _footR.rotation; }
            if (_handL != null) { _dragPinnedHandLPos = _handL.position; _dragPinnedHandLRot = _handL.rotation; }
            if (_handR != null) { _dragPinnedHandRPos = _handR.position; _dragPinnedHandRRot = _handR.rotation; }
            if (_head != null) _dragStartHeadPos = _head.position;
            if (_spine1 != null) _dragStartSpinePos = _spine1.position;
            if (_spine2 != null) _dragStartSpine2Pos = _spine2.position;
            if (_clavL != null) _dragStartClavLPos = _clavL.position;
            if (_clavR != null) _dragStartClavRPos = _clavR.position;
            if (_neck != null) _dragStartNeckPos = _neck.position;

            _dragPoleElbowL = ComputeEffectivePolePosition(ControlKind.PoleElbowL);
            _dragPoleElbowR = ComputeEffectivePolePosition(ControlKind.PoleElbowR);
            _dragPoleKneeL = ComputeEffectivePolePosition(ControlKind.PoleKneeL);
            _dragPoleKneeR = ComputeEffectivePolePosition(ControlKind.PoleKneeR);
        }

        private static void FinishOrCancelActiveDrag()
        {
            if (_activeControl == null) return;

            IKControl ctrl = _activeControl;
            bool wasChanged = ctrl.proxy != null &&
                HasTransformChanged(ctrl.proxy.position, ctrl.proxy.rotation, _dragStartProxyPos, _dragStartProxyRot);

            if (!wasChanged || _boneSnapshots.Count == 0)
            {
                // Cancelled (Esc / RMB in UnityBlenderControl): restore exact start pose with 0 dirty keyframes!
                RestoreBoneSnapshots();
            }
            else
            {
                // Make sure bones reflect final proxy position cleanly
                SolveActiveControlFromSnapshots();

                // Save custom pole offset if user dragged a pole target
                if (ctrl.isPole && _heroRoot != null)
                {
                    ctrl.customPoleLocalOffset = _heroRoot.InverseTransformPoint(ctrl.proxy.position);
                    ctrl.hasCustomPoleOffset = true;
                }

                // Capture final solved bone states
                int count = _boneSnapshots.Count;
                Vector3[] finalLocalPos = new Vector3[count];
                Quaternion[] finalLocalRot = new Quaternion[count];
                List<UnityEngine.Object> undoObjs = new List<UnityEngine.Object>(count);

                for (int i = 0; i < count; i++)
                {
                    Transform b = _boneSnapshots[i].bone;
                    if (b == null) continue;
                    finalLocalPos[i] = b.localPosition;
                    finalLocalRot[i] = b.localRotation;
                    undoObjs.Add(b);
                }

                if (undoObjs.Count > 0)
                {
                    // Restore exact pre-drag state BEFORE Undo.RecordObjects so Unity Undo & Animation
                    // Window Record Mode receive the exact clean before -> after keyframe diff!
                    RestoreBoneSnapshots();

                    string opName = "IK " + ctrl.displayLabel;
                    Undo.IncrementCurrentGroup();
                    int group = Undo.GetCurrentGroup();
                    Undo.SetCurrentGroupName(opName);
                    Undo.RecordObjects(undoObjs.ToArray(), opName);

                    for (int i = 0; i < count; i++)
                    {
                        BoneSnapshot snap = _boneSnapshots[i];
                        if (snap.bone == null) continue;
                        if (snap.recordPosition)
                            snap.bone.localPosition = finalLocalPos[i];
                        snap.bone.localRotation = finalLocalRot[i];
                        PrefabUtility.RecordPrefabInstancePropertyModifications(snap.bone);
                        EditorUtility.SetDirty(snap.bone);
                    }

                    Undo.FlushUndoRecordObjects();
                    Undo.CollapseUndoOperations(group);
                }
            }

            _activeControl = null;
            _boneSnapshots.Clear();
            SyncAllProxiesFromSkeleton();
            SceneView.RepaintAll();
        }

        private static void AbortActiveDrag()
        {
            if (_activeControl == null) return;
            RestoreBoneSnapshots();
            _activeControl = null;
            _boneSnapshots.Clear();
        }

        private static void RestoreBoneSnapshots()
        {
            for (int i = 0; i < _boneSnapshots.Count; i++)
            {
                BoneSnapshot snap = _boneSnapshots[i];
                if (snap.bone == null) continue;
                snap.bone.localPosition = snap.startLocalPos;
                snap.bone.localRotation = snap.startLocalRot;
            }
        }

        // ---------------------------------------------------------------------
        // Full-Body IK Solvers (Hips, Chest, Shoulders, Arms, Legs, Neck, Head)
        // ---------------------------------------------------------------------

        private static void SolveActiveControlFromSnapshots()
        {
            if (_activeControl == null || _activeControl.proxy == null) return;

            RestoreBoneSnapshots();

            Vector3 targetPos = _activeControl.proxy.position;
            Quaternion targetRot = _activeControl.proxy.rotation;
            Quaternion deltaRot = targetRot * Quaternion.Inverse(_dragStartProxyRot);
            bool movedPos = (targetPos - _dragStartProxyPos).sqrMagnitude > 1e-8f;
            bool rotated = Mathf.Abs(Quaternion.Dot(targetRot, _dragStartProxyRot)) < 0.999999f;

            switch (_activeControl.kind)
            {
                case ControlKind.Hips:
                    if (_bip001 != null)
                    {
                        // Preserve upper torso world orientation when twisting/tilting hips so chest, head & arms don't spin rigidly!
                        Quaternion preSpine1WorldRot = _spine1 != null ? _spine1.rotation : Quaternion.identity;

                        if (movedPos) _bip001.position = targetPos;
                        if (rotated)
                        {
                            _bip001.rotation = deltaRot * _bip001.rotation;
                            if (_spine1 != null)
                                _spine1.rotation = preSpine1WorldRot;
                        }

                        if (_pinFeet)
                        {
                            SolveTwoBoneIK(_thighL, _calfL, _footL, _dragPinnedFootLPos, _dragPinnedFootLRot, _dragPoleKneeL);
                            SolveTwoBoneIK(_thighR, _calfR, _footR, _dragPinnedFootRPos, _dragPinnedFootRRot, _dragPoleKneeR);
                        }

                        if (_pinHands)
                        {
                            SolveTwoBoneIK(_upperArmL, _forearmL, _handL, _dragPinnedHandLPos, _dragPinnedHandLRot, _dragPoleElbowL);
                            SolveTwoBoneIK(_upperArmR, _forearmR, _handR, _dragPinnedHandRPos, _dragPinnedHandRRot, _dragPoleElbowR);
                        }
                    }
                    break;

                case ControlKind.Chest:
                    SolveChestSpineIK(targetPos, deltaRot, movedPos, rotated);
                    if (_pinHands)
                    {
                        SolveTwoBoneIK(_upperArmL, _forearmL, _handL, _dragPinnedHandLPos, _dragPinnedHandLRot, _dragPoleElbowL);
                        SolveTwoBoneIK(_upperArmR, _forearmR, _handR, _dragPinnedHandRPos, _dragPinnedHandRRot, _dragPoleElbowR);
                    }
                    break;

                case ControlKind.ShoulderL:
                    SolveSingleAimOrRotateIK(_clavL, _upperArmL, _dragStartClavLPos, _dragStartProxyPos, targetPos, deltaRot, movedPos, rotated);
                    break;

                case ControlKind.ShoulderR:
                    SolveSingleAimOrRotateIK(_clavR, _upperArmR, _dragStartClavRPos, _dragStartProxyPos, targetPos, deltaRot, movedPos, rotated);
                    break;

                case ControlKind.HandL:
                    SolveArmIKWithAutoClavicle(_clavL, _upperArmL, _forearmL, _handL, targetPos, targetRot, _dragPoleElbowL);
                    break;

                case ControlKind.HandR:
                    SolveArmIKWithAutoClavicle(_clavR, _upperArmR, _forearmR, _handR, targetPos, targetRot, _dragPoleElbowR);
                    break;

                case ControlKind.FootL:
                    SolveTwoBoneIK(_thighL, _calfL, _footL, targetPos, targetRot, _dragPoleKneeL);
                    break;

                case ControlKind.FootR:
                    SolveTwoBoneIK(_thighR, _calfR, _footR, targetPos, targetRot, _dragPoleKneeR);
                    break;

                case ControlKind.Neck:
                    SolveNeckIsolatedIK(targetPos, deltaRot, movedPos, rotated);
                    break;

                case ControlKind.HeadLookAt:
                    SolveHeadLookAtIK(targetPos, deltaRot, movedPos, rotated);
                    break;

                case ControlKind.PoleElbowL:
                    if (_handL != null)
                        SolveTwoBoneIK(_upperArmL, _forearmL, _handL, _handL.position, _handL.rotation, targetPos);
                    break;

                case ControlKind.PoleElbowR:
                    if (_handR != null)
                        SolveTwoBoneIK(_upperArmR, _forearmR, _handR, _handR.position, _handR.rotation, targetPos);
                    break;

                case ControlKind.PoleKneeL:
                    if (_footL != null)
                        SolveTwoBoneIK(_thighL, _calfL, _footL, _footL.position, _footL.rotation, targetPos);
                    break;

                case ControlKind.PoleKneeR:
                    if (_footR != null)
                        SolveTwoBoneIK(_thighR, _calfR, _footR, _footR.position, _footR.rotation, targetPos);
                    break;
            }
        }

        /// <summary>
        /// Anatomical Arm IK (Scapulo-Humeral Rhythm):
        /// Automatically lifts & gently protracts/retracts the Clavicle (shoulder) as the hand
        /// rises above shoulder height or reaches forward/overhead so the deltoid & jacket sleeve
        /// stay clean without pinching/deformation, then solves exact 2-Bone Arm IK!
        /// </summary>
        private static void SolveArmIKWithAutoClavicle(
            Transform clav, Transform upperArm, Transform forearm, Transform hand,
            Vector3 targetPos, Quaternion targetRot, Vector3 basePolePos)
        {
            if (upperArm == null || forearm == null || hand == null) return;

            // Compute axis-agnostic torso reference frame from live spine & shoulder positions
            Vector3 torsoUpWS = (_neck != null && _spine != null && (_neck.position - _spine.position).sqrMagnitude > 1e-5f)
                ? (_neck.position - _spine.position).normalized
                : (_heroRoot != null ? _heroRoot.up : Vector3.up);

            Vector3 shoulderLineWS = (_upperArmR != null && _upperArmL != null && (_upperArmR.position - _upperArmL.position).sqrMagnitude > 1e-5f)
                ? (_upperArmR.position - _upperArmL.position).normalized
                : (_heroRoot != null ? _heroRoot.right : Vector3.right);

            Vector3 torsoFwdWS = Vector3.Cross(shoulderLineWS, torsoUpWS);
            if (torsoFwdWS.sqrMagnitude > 1e-5f) torsoFwdWS.Normalize();
            else torsoFwdWS = _heroRoot != null ? _heroRoot.forward : Vector3.forward;

            // 1. Apply smooth anatomical Clavicle delta (computed relative to drag-start so frame 1 never pops!)
            if (clav != null)
            {
                Vector3 clavOrigin = clav.position;
                Vector3 clavDir = upperArm.position - clavOrigin;
                if (clavDir.sqrMagnitude > 1e-6f)
                {
                    clavDir.Normalize();
                    Quaternion qAutoStart = ComputeAnatomicalClavicleOffset(clavOrigin, clavDir, _dragStartProxyPos, torsoUpWS, torsoFwdWS);
                    Quaternion qAutoNow = ComputeAnatomicalClavicleOffset(clavOrigin, clavDir, targetPos, torsoUpWS, torsoFwdWS);
                    Quaternion qClavDelta = qAutoNow * Quaternion.Inverse(qAutoStart);
                    clav.rotation = qClavDelta * clav.rotation;
                }
            }

            // 2. Stabilize elbow pole smoothly when raising hand high overhead so upper arm doesn't twist-flip
            Vector3 effectivePole = basePolePos;
            Vector3 shToTarget = targetPos - upperArm.position;
            if (shToTarget.sqrMagnitude > 1e-5f)
            {
                float overheadT = Mathf.Clamp01((Vector3.Dot(shToTarget.normalized, torsoUpWS) - 0.35f) / 0.65f);
                if (overheadT > 0.001f)
                {
                    // Gently guide pole outward & slightly forward/down as hand goes straight overhead
                    Vector3 sideDir = (clav == _clavL) ? -shoulderLineWS : shoulderLineWS;
                    Vector3 overheadPole = upperArm.position + (sideDir * 0.45f + torsoFwdWS * 0.35f - torsoUpWS * 0.25f).normalized * 0.42f;
                    effectivePole = Vector3.Lerp(basePolePos, overheadPole, overheadT * 0.55f);
                }
            }

            // 3. Solve exact 2-Bone Analytical Arm IK from the lifted shoulder position
            SolveTwoBoneIK(upperArm, forearm, hand, targetPos, targetRot, effectivePole);
        }

        private static Quaternion ComputeAnatomicalClavicleOffset(
            Vector3 clavOrigin, Vector3 clavDir, Vector3 handTargetPos,
            Vector3 torsoUpWS, Vector3 torsoFwdWS)
        {
            Vector3 toHand = handTargetPos - clavOrigin;
            if (toHand.sqrMagnitude < 1e-5f) return Quaternion.identity;
            Vector3 toHandDir = toHand.normalized;

            // Upward shoulder elevation: begins engaging gently near horizontal and ramps smoothly up to ~30 deg overhead
            float liftDot = Vector3.Dot(toHandDir, torsoUpWS);
            float liftT = Mathf.Clamp01((liftDot + 0.12f) / 1.12f);
            float smoothLift = liftT * liftT * (3f - 2f * liftT);
            float liftDeg = smoothLift * 30f;

            Quaternion qLift = Quaternion.identity;
            Vector3 liftAxis = Vector3.Cross(clavDir, torsoUpWS);
            if (liftAxis.sqrMagnitude > 1e-5f && Mathf.Abs(liftDeg) > 0.01f)
            {
                qLift = Quaternion.AngleAxis(liftDeg, liftAxis.normalized);
            }

            // Subtle forward protraction / backward retraction when reaching forward across chest or pulling back
            float fwdDot = Vector3.Dot(toHandDir, torsoFwdWS);
            float protractDeg = 0f;
            if (fwdDot > 0.20f)
            {
                float t = Mathf.Clamp01((fwdDot - 0.20f) / 0.80f);
                protractDeg = t * t * 14f;
            }
            else if (fwdDot < -0.25f)
            {
                float t = Mathf.Clamp01((-fwdDot - 0.25f) / 0.75f);
                protractDeg = -t * t * 10f;
            }

            Quaternion qProtract = Quaternion.identity;
            Vector3 protractAxis = Vector3.Cross(clavDir, torsoFwdWS);
            if (protractAxis.sqrMagnitude > 1e-5f && Mathf.Abs(protractDeg) > 0.01f)
            {
                qProtract = Quaternion.AngleAxis(protractDeg, protractAxis.normalized);
            }

            return qLift * qProtract;
        }

        /// <summary>
        /// Axis-agnostic exact 2-Bone Analytical Law-of-Cosines IK solver.
        /// Works identically on 3ds Max Bip001 Left & Right limbs without hardcoded local bone axes!
        /// </summary>
        private static void SolveTwoBoneIK(
            Transform root, Transform mid, Transform tip,
            Vector3 targetPos, Quaternion desiredTipWorldRot, Vector3 polePos)
        {
            if (root == null || mid == null || tip == null) return;

            Vector3 a = root.position;
            Vector3 b = mid.position;
            Vector3 c = tip.position;

            float lenAB = (b - a).magnitude;
            float lenBC = (c - b).magnitude;
            if (lenAB < 1e-4f || lenBC < 1e-4f) return;

            Vector3 at = targetPos - a;
            float maxReach = (lenAB + lenBC) * 0.996f;
            float minReach = Mathf.Abs(lenAB - lenBC) + 0.002f;
            float d = Mathf.Clamp(at.magnitude, minReach, maxReach);
            Vector3 dirAT = at.sqrMagnitude > 1e-8f ? at.normalized : (c - a).normalized;

            // Compute desired bend direction perpendicular to root->target using pole target
            Vector3 poleVec = polePos - a;
            Vector3 polePerp = Vector3.ProjectOnPlane(poleVec, dirAT);
            if (polePerp.sqrMagnitude < 1e-6f)
                polePerp = Vector3.ProjectOnPlane(b - a, dirAT);
            if (polePerp.sqrMagnitude < 1e-6f)
                polePerp = Vector3.Cross(dirAT, Vector3.up);
            if (polePerp.sqrMagnitude < 1e-6f)
                polePerp = Vector3.Cross(dirAT, Vector3.right);
            polePerp.Normalize();

            // Law of Cosines for shoulder/hip angle alpha
            float cosAlpha = Mathf.Clamp((lenAB * lenAB + d * d - lenBC * lenBC) / (2f * lenAB * d), -1f, 1f);
            float sinAlpha = Mathf.Sqrt(Mathf.Max(0f, 1f - cosAlpha * cosAlpha));

            Vector3 desiredMidDir = (dirAT * cosAlpha + polePerp * sinAlpha).normalized;
            Vector3 desiredMidPos = a + desiredMidDir * lenAB;
            Vector3 desiredTipDir = (a + dirAT * d - desiredMidPos).normalized;

            // 1. Swing root bone to aim at desiredMidPos
            Vector3 curAB = (mid.position - root.position).normalized;
            if (curAB.sqrMagnitude > 1e-6f)
            {
                Quaternion qSwing = Quaternion.FromToRotation(curAB, desiredMidDir);
                root.rotation = qSwing * root.rotation;
            }

            // 2. Align root twist around desiredMidDir so elbow/knee bends strictly toward polePos
            Vector3 curBC = (tip.position - mid.position).normalized;
            Vector3 curBendPlane = Vector3.ProjectOnPlane(curBC, desiredMidDir);
            Vector3 desBendPlane = Vector3.ProjectOnPlane(desiredTipDir, desiredMidDir);
            if (curBendPlane.sqrMagnitude < 1e-5f)
            {
                // Fallback when limb starts nearly straight: align root radial axis with polePerp
                curBendPlane = Vector3.ProjectOnPlane(root.up, desiredMidDir);
                desBendPlane = Vector3.ProjectOnPlane(polePerp, desiredMidDir);
            }
            if (curBendPlane.sqrMagnitude > 1e-5f && desBendPlane.sqrMagnitude > 1e-5f)
            {
                float twistDeg = Vector3.SignedAngle(curBendPlane.normalized, desBendPlane.normalized, desiredMidDir);
                root.rotation = Quaternion.AngleAxis(twistDeg, desiredMidDir) * root.rotation;
            }

            // 3. Hinge mid bone (elbow / knee) to place tip accurately on targetPos
            curBC = (tip.position - mid.position).normalized;
            if (curBC.sqrMagnitude > 1e-6f)
            {
                Quaternion qMid = Quaternion.FromToRotation(curBC, desiredTipDir);
                mid.rotation = qMid * mid.rotation;
            }

            // 4. Preserve / apply exact tip world rotation (hand wrist / flat foot)
            tip.rotation = desiredTipWorldRot;
        }

        /// <summary>
        /// Distributed 2-bone Upper-Spine/Chest IK (Spine1 45% + Spine2 55%).
        /// Explicitly avoids rotating Bip001 Spine because L/R Thigh are children of Bip001 Spine on 3ds Max Biped!
        /// </summary>
        private static void SolveChestSpineIK(Vector3 targetPos, Quaternion deltaRot, bool movedPos, bool rotated)
        {
            if (_spine1 == null || _spine2 == null) return;

            Quaternion combinedDelta = Quaternion.identity;

            if (movedPos)
            {
                Vector3 fromDir = (_dragStartSpine2Pos - _dragStartSpinePos);
                Vector3 toDir = (targetPos - _dragStartSpinePos);
                if (fromDir.sqrMagnitude > 1e-5f && toDir.sqrMagnitude > 1e-5f)
                {
                    combinedDelta = Quaternion.FromToRotation(fromDir.normalized, toDir.normalized);
                }
            }

            if (rotated)
            {
                combinedDelta = deltaRot * combinedDelta;
            }

            // Distribute smoothly along Spine1 + Spine2 only (strictly above thighs/hips!)
            _spine1.rotation = Quaternion.Slerp(Quaternion.identity, combinedDelta, 0.45f) * _spine1.rotation;
            _spine2.rotation = Quaternion.Slerp(Quaternion.identity, combinedDelta, 0.55f) * _spine2.rotation;
        }

        /// <summary>
        /// Isolated Neck IK: rotates Bip001 Neck while counter-compensating Bip001 L/R Clavicle
        /// (which are children of Bip001 Neck on 3ds Max Biped) so shoulders & arms never move!
        /// </summary>
        private static void SolveNeckIsolatedIK(Vector3 targetPos, Quaternion deltaRot, bool movedPos, bool rotated)
        {
            if (_neck == null) return;

            Vector3 preClavLPos = _clavL != null ? _clavL.position : Vector3.zero;
            Quaternion preClavLRot = _clavL != null ? _clavL.rotation : Quaternion.identity;
            Vector3 preClavRPos = _clavR != null ? _clavR.position : Vector3.zero;
            Quaternion preClavRRot = _clavR != null ? _clavR.rotation : Quaternion.identity;

            SolveSingleAimOrRotateIK(_neck, _head, _dragStartNeckPos, _dragStartProxyPos, targetPos, deltaRot, movedPos, rotated);

            if (_clavL != null) _clavL.SetPositionAndRotation(preClavLPos, preClavLRot);
            if (_clavR != null) _clavR.SetPositionAndRotation(preClavRPos, preClavRRot);
        }

        /// <summary>
        /// Aim + Rotate IK for single-segment pivots (Left/Right Clavicle Shoulders & Neck).
        /// </summary>
        private static void SolveSingleAimOrRotateIK(
            Transform bone, Transform tipRef, Vector3 boneOriginWS,
            Vector3 startTargetPos, Vector3 curTargetPos,
            Quaternion deltaRot, bool movedPos, bool rotated)
        {
            if (bone == null) return;

            if (movedPos && tipRef != null)
            {
                Vector3 fromDir = startTargetPos - boneOriginWS;
                Vector3 toDir = curTargetPos - boneOriginWS;
                if (fromDir.sqrMagnitude > 1e-5f && toDir.sqrMagnitude > 1e-5f)
                {
                    Quaternion qAim = Quaternion.FromToRotation(fromDir.normalized, toDir.normalized);
                    bone.rotation = qAim * bone.rotation;
                }
            }

            if (rotated)
            {
                bone.rotation = deltaRot * bone.rotation;
            }
        }

        /// <summary>
        /// Natural Anime Look-At IK distributed 35% Neck + 65% Head (move diamond to aim gaze, rotate to tilt head).
        /// Counter-compensates Bip001 L/R Clavicle whenever Neck rotates so shoulders & arms remain completely still!
        /// </summary>
        private static void SolveHeadLookAtIK(Vector3 targetPos, Quaternion deltaRot, bool movedPos, bool rotated)
        {
            if (_head == null) return;

            Vector3 preClavLPos = _clavL != null ? _clavL.position : Vector3.zero;
            Quaternion preClavLRot = _clavL != null ? _clavL.rotation : Quaternion.identity;
            Vector3 preClavRPos = _clavR != null ? _clavR.position : Vector3.zero;
            Quaternion preClavRRot = _clavR != null ? _clavR.rotation : Quaternion.identity;

            if (movedPos)
            {
                Vector3 fromDir = _dragStartProxyPos - _dragStartHeadPos;
                Vector3 toDir = targetPos - _dragStartHeadPos;
                if (fromDir.sqrMagnitude > 1e-5f && toDir.sqrMagnitude > 1e-5f)
                {
                    Quaternion qLook = Quaternion.FromToRotation(fromDir.normalized, toDir.normalized);
                    if (_neck != null)
                    {
                        _neck.rotation = Quaternion.Slerp(Quaternion.identity, qLook, 0.35f) * _neck.rotation;
                        if (_clavL != null) _clavL.SetPositionAndRotation(preClavLPos, preClavLRot);
                        if (_clavR != null) _clavR.SetPositionAndRotation(preClavRPos, preClavRRot);
                        _head.rotation = Quaternion.Slerp(Quaternion.identity, qLook, 0.65f) * _head.rotation;
                    }
                    else
                    {
                        _head.rotation = qLook * _head.rotation;
                    }
                }
            }

            if (rotated)
            {
                _head.rotation = deltaRot * _head.rotation;
            }
        }

        // ---------------------------------------------------------------------
        // Scene View Picking & Blender-Style IK Control Rendering
        // ---------------------------------------------------------------------

        public static Transform FindIKControlUnderCursor(SceneView sceneView)
        {
            if (!_ikEnabled || Application.isPlaying || sceneView == null || sceneView.camera == null)
                return null;

            Camera cam = sceneView.camera;
            Vector3 camPos = cam.transform.position;
            Vector3 camFwd = cam.transform.forward;

            Transform best = null;
            float bestDist = float.MaxValue;

            for (int i = 0; i < _controls.Count; i++)
            {
                IKControl ctrl = _controls[i];
                if (ctrl.proxy == null) continue;
                if (ctrl.isPole && !_showPoles) continue;

                Vector3 wp = ctrl.proxy.position;
                if (Vector3.Dot(wp - camPos, camFwd) <= 0.01f) continue;

                float pixelDist = HandleUtility.DistanceToCircle(wp, 0f);
                float maxRadius = ctrl.isPole ? 15f : 22f;
                if (pixelDist <= maxRadius && pixelDist < bestDist)
                {
                    bestDist = pixelDist;
                    best = ctrl.proxy;
                }
            }

            return best;
        }

        public static void DrawIKControls(SceneView sceneView, Transform hoveredTransform, GUIStyle tagStyle)
        {
            if (!_ikEnabled || Application.isPlaying || sceneView == null || sceneView.camera == null)
                return;
            if (_heroRoot != null && SceneVisibilityManager.instance.IsHidden(_heroRoot.gameObject))
                return;

            Camera cam = sceneView.camera;
            CompareFunction prevZTest = Handles.zTest;
            Color prevColor = Handles.color;
            Handles.zTest = CompareFunction.Always;

            Transform activeSel = Selection.activeTransform;

            // Draw subtle dotted IK guide lines (Head Look-At & Pole lines)
            DrawGuideLines();

            for (int i = 0; i < _controls.Count; i++)
            {
                IKControl ctrl = _controls[i];
                if (ctrl.proxy == null) continue;
                if (ctrl.isPole && !_showPoles) continue;

                Vector3 pos = ctrl.proxy.position;
                bool isSelected = activeSel == ctrl.proxy;
                bool isHovered = hoveredTransform == ctrl.proxy;
                float size = HandleUtility.GetHandleSize(pos) * ctrl.handleScale;

                Color drawCol = isSelected ? new Color(1f, 0.72f, 0.12f, 1f) :
                                isHovered ? Color.white : ctrl.color;

                DrawControlShape(ctrl, pos, size, drawCol, isSelected || isHovered, cam);

                if ((isSelected || isHovered) && tagStyle != null)
                {
                    Vector3 labelPos = pos + cam.transform.right * (size * 1.45f) + cam.transform.up * (size * 0.85f);
                    Handles.Label(labelPos, ctrl.displayLabel, tagStyle);
                }
            }

            Handles.color = prevColor;
            Handles.zTest = prevZTest;
        }

        private static void DrawGuideLines()
        {
            // Head Look-At gaze line
            IKControl headCtrl = GetControl(ControlKind.HeadLookAt);
            if (headCtrl != null && headCtrl.proxy != null && _head != null)
            {
                Handles.color = new Color(0.25f, 0.95f, 1f, 0.65f);
                Handles.DrawDottedLine(_head.position, headCtrl.proxy.position, 3.5f);
            }

            // Always show dotted elbow & knee IK guide lines when IK is ON
            DrawPoleLine(ControlKind.PoleElbowL, _forearmL, new Color(1f, 0.55f, 0.85f, 0.72f));
            DrawPoleLine(ControlKind.PoleElbowR, _forearmR, new Color(1f, 0.55f, 0.85f, 0.72f));
            DrawPoleLine(ControlKind.PoleKneeL, _calfL, new Color(0.45f, 1f, 0.45f, 0.72f));
            DrawPoleLine(ControlKind.PoleKneeR, _calfR, new Color(0.45f, 1f, 0.45f, 0.72f));
        }

        private static void DrawPoleLine(ControlKind kind, Transform midBone, Color col)
        {
            IKControl pole = GetControl(kind);
            if (pole == null || pole.proxy == null || midBone == null) return;
            Handles.color = col;
            Handles.DrawDottedLine(midBone.position, pole.proxy.position, 3f);
        }

        private static void DrawControlShape(IKControl ctrl, Vector3 pos, float size, Color col, bool emphasize, Camera cam)
        {
            float thickness = emphasize ? 3.2f : 2.2f;
            Vector3 camFwd = cam.transform.forward;

            // Draw crisp Blender-style wireframe shape tailored to each body part
            if (ctrl.kind == ControlKind.Hips || ctrl.kind == ControlKind.Chest || ctrl.kind == ControlKind.Neck)
            {
                Vector3 upAxis = _heroRoot != null ? _heroRoot.up : Vector3.up;
                float ringR = ctrl.kind == ControlKind.Hips ? size * 1.45f :
                              ctrl.kind == ControlKind.Chest ? size * 1.25f : size * 0.95f;

                // Dark shadow ring behind for contrast
                Handles.color = new Color(0.05f, 0.06f, 0.09f, 0.85f);
                Handles.DrawWireDisc(pos, upAxis, ringR);

                Handles.color = col;
                Handles.DrawWireDisc(pos, upAxis, ringR);
                DrawDiamond2D(pos, cam, size * 0.58f, thickness, col);
            }
            else if (ctrl.kind == ControlKind.FootL || ctrl.kind == ControlKind.FootR)
            {
                // Foot pad diamond + ground ring
                Vector3 upAxis = _heroRoot != null ? _heroRoot.up : Vector3.up;
                Handles.color = col;
                Handles.DrawWireDisc(pos, upAxis, size * 0.95f);
                DrawDiamond2D(pos, cam, size * 0.72f, thickness, col);
            }
            else if (ctrl.kind == ControlKind.ShoulderL || ctrl.kind == ControlKind.ShoulderR)
            {
                // Shoulder double circle
                Handles.color = col;
                Handles.DrawWireDisc(pos, camFwd, size * 0.72f);
                Handles.DotHandleCap(0, pos, Quaternion.identity, size * 0.28f, EventType.Repaint);
            }
            else if (ctrl.kind == ControlKind.PoleElbowL || ctrl.kind == ControlKind.PoleElbowR ||
                     ctrl.kind == ControlKind.PoleKneeL || ctrl.kind == ControlKind.PoleKneeR)
            {
                // Elbow & Knee IK handles: crisp glowing triangle + center dot
                DrawTriangle2D(pos, cam, size * 0.88f, thickness, col);
                Handles.color = col;
                Handles.DotHandleCap(0, pos, Quaternion.identity, size * 0.24f, EventType.Repaint);
            }
            else
            {
                // Hands, Head Look-At, and Pole Targets: crisp glowing diamond
                DrawDiamond2D(pos, cam, size * (ctrl.isPole ? 0.55f : 0.78f), thickness, col);
                Handles.color = col;
                Handles.DotHandleCap(0, pos, Quaternion.identity, size * 0.22f, EventType.Repaint);
            }
        }

        private static void DrawTriangle2D(Vector3 pos, Camera cam, float r, float thickness, Color col)
        {
            Vector3 right = cam.transform.right * (r * 0.866f);
            Vector3 up = cam.transform.up * r;
            Vector3 p0 = pos + up;
            Vector3 p1 = pos - up * 0.5f + right;
            Vector3 p2 = pos - up * 0.5f - right;

            Handles.color = new Color(0.04f, 0.05f, 0.08f, 0.85f);
            Handles.DrawAAPolyLine(thickness + 2f, p0, p1, p2, p0);

            Handles.color = col;
            Handles.DrawAAPolyLine(thickness, p0, p1, p2, p0);
        }

        private static void DrawDiamond2D(Vector3 pos, Camera cam, float r, float thickness, Color col)
        {
            Vector3 right = cam.transform.right * r;
            Vector3 up = cam.transform.up * r;
            Vector3 p0 = pos + up;
            Vector3 p1 = pos + right;
            Vector3 p2 = pos - up;
            Vector3 p3 = pos - right;

            Handles.color = new Color(0.04f, 0.05f, 0.08f, 0.85f);
            Handles.DrawAAPolyLine(thickness + 2f, p0, p1, p2, p3, p0);

            Handles.color = col;
            Handles.DrawAAPolyLine(thickness, p0, p1, p2, p3, p0);
        }

        // ---------------------------------------------------------------------
        // Skeleton Discovery & Proxy Synchronization
        // ---------------------------------------------------------------------

        private static bool EnsureCharacterBound()
        {
            if (_heroRoot != null && _heroRoot.gameObject.activeInHierarchy && _bip001 != null)
                return true;

            AoVShowBattleModelDriver driver = UnityEngine.Object.FindAnyObjectByType<AoVShowBattleModelDriver>();
            if (driver != null && driver.transform.Find("Bip001") != null)
            {
                BindCharacter(driver.transform);
                return _bip001 != null;
            }
            return false;
        }

        private static void BindCharacter(Transform root)
        {
            _heroRoot = root;
            _bip001 = root != null ? root.Find("Bip001") : null;
            _pelvis = _spine = _spine1 = _spine2 = _neck = _head = null;
            _clavL = _upperArmL = _forearmL = _handL = null;
            _clavR = _upperArmR = _forearmR = _handR = null;
            _thighL = _calfL = _footL = null;
            _thighR = _calfR = _footR = null;

            if (_bip001 == null) return;

            Transform[] all = _bip001.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                switch (t.name)
                {
                    case "Bip001 Pelvis": _pelvis = t; break;
                    case "Bip001 Spine": _spine = t; break;
                    case "Bip001 Spine1": _spine1 = t; break;
                    case "Bip001 Spine2": _spine2 = t; break;
                    case "Bip001 Neck": _neck = t; break;
                    case "Bip001 Head": _head = t; break;
                    case "Bip001 L Clavicle": _clavL = t; break;
                    case "Bip001 L UpperArm": _upperArmL = t; break;
                    case "Bip001 L Forearm": _forearmL = t; break;
                    case "Bip001 L Hand": _handL = t; break;
                    case "Bip001 R Clavicle": _clavR = t; break;
                    case "Bip001 R UpperArm": _upperArmR = t; break;
                    case "Bip001 R Forearm": _forearmR = t; break;
                    case "Bip001 R Hand": _handR = t; break;
                    case "Bip001 L Thigh": _thighL = t; break;
                    case "Bip001 L Calf": _calfL = t; break;
                    case "Bip001 L Foot": _footL = t; break;
                    case "Bip001 R Thigh": _thighR = t; break;
                    case "Bip001 R Calf": _calfR = t; break;
                    case "Bip001 R Foot": _footR = t; break;
                }
            }
        }

        private static void EnsureRigContainerBuilt()
        {
            if (_rigContainer != null && _controls.Count > 0) return;

            CleanupRigContainer();

            _rigContainer = new GameObject("__NakrothIKRig");
            _rigContainer.hideFlags = IkProxyHideFlags;

            AddControl(ControlKind.Hips,       "IK_Hips",       "IK Hông (G: Ngồi/Dịch • R: Xoay)",   false, new Color(1.00f, 0.82f, 0.22f, 1f), 0.14f);
            AddControl(ControlKind.Chest,      "IK_Chest",      "IK Ngực (G: Ưỡn/Nghiêng • R: Xoay)", false, new Color(1.00f, 0.56f, 0.16f, 1f), 0.13f);
            AddControl(ControlKind.ShoulderL,  "IK_Shoulder_L", "IK Vai Trái (G: Nhún/Đưa vai)",      false, new Color(1.00f, 0.88f, 0.35f, 1f), 0.095f);
            AddControl(ControlKind.ShoulderR,  "IK_Shoulder_R", "IK Vai Phải (G: Nhún/Đưa vai)",      false, new Color(1.00f, 0.88f, 0.35f, 1f), 0.095f);
            AddControl(ControlKind.HandL,      "IK_Hand_L",     "IK Tay Trái (G: Kéo • R: Cổ tay)",   false, new Color(1.00f, 0.32f, 0.85f, 1f), 0.11f);
            AddControl(ControlKind.HandR,      "IK_Hand_R",     "IK Tay Phải (G: Kéo • R: Cổ tay)",   false, new Color(1.00f, 0.32f, 0.85f, 1f), 0.11f);
            AddControl(ControlKind.FootL,      "IK_Foot_L",     "IK Chân Trái (G: Đặt chân • R: Cổ chân)", false, new Color(0.35f, 1.00f, 0.42f, 1f), 0.115f);
            AddControl(ControlKind.FootR,      "IK_Foot_R",     "IK Chân Phải (G: Đặt chân • R: Cổ chân)", false, new Color(0.35f, 1.00f, 0.42f, 1f), 0.115f);
            AddControl(ControlKind.Neck,       "IK_Neck",       "IK Cổ (G: Vươn/Nghiêng • R: Xoay)",  false, new Color(0.24f, 0.92f, 0.78f, 1f), 0.09f);
            AddControl(ControlKind.HeadLookAt, "IK_Head",       "IK Đầu - LookAt (G: Nhìn theo • R: Nghiêng)", false, new Color(0.22f, 0.90f, 1.00f, 1f), 0.105f);

            AddControl(ControlKind.PoleElbowL, "IK_Elbow_L",    "IK Khuỷu Tay Trái (G: Chỉnh hướng khuỷu)", false, new Color(1.00f, 0.52f, 0.88f, 1f), 0.095f);
            AddControl(ControlKind.PoleElbowR, "IK_Elbow_R",    "IK Khuỷu Tay Phải (G: Chỉnh hướng khuỷu)", false, new Color(1.00f, 0.52f, 0.88f, 1f), 0.095f);
            AddControl(ControlKind.PoleKneeL,  "IK_Knee_L",     "IK Đầu Gối Trái (G: Chỉnh hướng gối)",     false, new Color(0.48f, 1.00f, 0.48f, 1f), 0.098f);
            AddControl(ControlKind.PoleKneeR,  "IK_Knee_R",     "IK Đầu Gối Phải (G: Chỉnh hướng gối)",     false, new Color(0.48f, 1.00f, 0.48f, 1f), 0.098f);

            SyncAllProxiesFromSkeleton();
        }

        private static void AddControl(ControlKind kind, string objName, string label, bool isPole, Color color, float scale)
        {
            GameObject go = new GameObject(objName);
            go.hideFlags = IkProxyHideFlags;
            go.transform.SetParent(_rigContainer.transform, false);

            IKControl ctrl = new IKControl
            {
                kind = kind,
                objectName = objName,
                displayLabel = label,
                isPole = isPole,
                color = color,
                handleScale = scale,
                proxy = go.transform
            };
            _controls.Add(ctrl);
            _proxyLookup[go.transform] = ctrl;
        }

        private static void SyncRigToCharacter()
        {
            if (EnsureCharacterBound())
            {
                EnsureRigContainerBuilt();
                SyncAllProxiesFromSkeleton();
            }
        }

        private static void SyncAllProxiesFromSkeleton()
        {
            SyncProxiesFromSkeletonInternal(skipActiveControl: false);
        }

        private static void SyncNonActiveProxiesFromSkeleton()
        {
            SyncProxiesFromSkeletonInternal(skipActiveControl: true);
        }

        private static void SyncProxiesFromSkeletonInternal(bool skipActiveControl)
        {
            if (_bip001 == null || _controls.Count == 0) return;

            SyncControl(ControlKind.Hips, _bip001 != null ? _bip001.position : Vector3.zero, _bip001 != null ? _bip001.rotation : Quaternion.identity, skipActiveControl);
            SyncControl(ControlKind.Chest, _spine2 != null ? _spine2.position : _bip001.position, _spine2 != null ? _spine2.rotation : Quaternion.identity, skipActiveControl);
            SyncControl(ControlKind.ShoulderL, _upperArmL != null ? _upperArmL.position : _bip001.position, _clavL != null ? _clavL.rotation : Quaternion.identity, skipActiveControl);
            SyncControl(ControlKind.ShoulderR, _upperArmR != null ? _upperArmR.position : _bip001.position, _clavR != null ? _clavR.rotation : Quaternion.identity, skipActiveControl);
            SyncControl(ControlKind.HandL, _handL != null ? _handL.position : _bip001.position, _handL != null ? _handL.rotation : Quaternion.identity, skipActiveControl);
            SyncControl(ControlKind.HandR, _handR != null ? _handR.position : _bip001.position, _handR != null ? _handR.rotation : Quaternion.identity, skipActiveControl);
            SyncControl(ControlKind.FootL, _footL != null ? _footL.position : _bip001.position, _footL != null ? _footL.rotation : Quaternion.identity, skipActiveControl);
            SyncControl(ControlKind.FootR, _footR != null ? _footR.position : _bip001.position, _footR != null ? _footR.rotation : Quaternion.identity, skipActiveControl);
            SyncControl(ControlKind.Neck, _head != null ? _head.position : _bip001.position, _neck != null ? _neck.rotation : Quaternion.identity, skipActiveControl);

            if (_head != null)
            {
                // Verified from 15010_HanXin Bip001 Head bind pose: head.up points straight out the face (+HeroForward)
                Vector3 noseFwd = _head.up;
                Vector3 lookTargetPos = _head.position + noseFwd * 0.42f;
                SyncControl(ControlKind.HeadLookAt, lookTargetPos, _head.rotation, skipActiveControl);
            }

            SyncControl(ControlKind.PoleElbowL, ComputeEffectivePolePosition(ControlKind.PoleElbowL), Quaternion.identity, skipActiveControl);
            SyncControl(ControlKind.PoleElbowR, ComputeEffectivePolePosition(ControlKind.PoleElbowR), Quaternion.identity, skipActiveControl);
            SyncControl(ControlKind.PoleKneeL, ComputeEffectivePolePosition(ControlKind.PoleKneeL), Quaternion.identity, skipActiveControl);
            SyncControl(ControlKind.PoleKneeR, ComputeEffectivePolePosition(ControlKind.PoleKneeR), Quaternion.identity, skipActiveControl);
        }

        private static void SyncControl(ControlKind kind, Vector3 pos, Quaternion rot, bool skipActiveControl)
        {
            IKControl ctrl = GetControl(kind);
            if (ctrl == null || ctrl.proxy == null) return;
            if (skipActiveControl && ctrl == _activeControl) return;
            ctrl.proxy.SetPositionAndRotation(pos, rot);
            ctrl.syncedPos = pos;
            ctrl.syncedRot = rot;
        }

        private static Vector3 ComputeEffectivePolePosition(ControlKind poleKind)
        {
            IKControl ctrl = GetControl(poleKind);
            if (ctrl != null && ctrl.hasCustomPoleOffset && _heroRoot != null)
                return _heroRoot.TransformPoint(ctrl.customPoleLocalOffset);

            Vector3 fwd = _heroRoot != null ? _heroRoot.forward : Vector3.forward;
            Vector3 right = _heroRoot != null ? _heroRoot.right : Vector3.right;

            switch (poleKind)
            {
                case ControlKind.PoleElbowL:
                    return ComputeDefaultLimbPole(_upperArmL, _forearmL, _handL, (-fwd * 0.85f - right * 0.35f).normalized, 0.24f);
                case ControlKind.PoleElbowR:
                    return ComputeDefaultLimbPole(_upperArmR, _forearmR, _handR, (-fwd * 0.85f + right * 0.35f).normalized, 0.24f);
                case ControlKind.PoleKneeL:
                    return ComputeDefaultLimbPole(_thighL, _calfL, _footL, fwd, 0.26f);
                case ControlKind.PoleKneeR:
                    return ComputeDefaultLimbPole(_thighR, _calfR, _footR, fwd, 0.26f);
                default:
                    return Vector3.zero;
            }
        }

        private static Vector3 ComputeDefaultLimbPole(Transform root, Transform mid, Transform tip, Vector3 fallbackDir, float offsetDist)
        {
            if (root == null || mid == null || tip == null) return Vector3.zero;
            Vector3 midPt = (root.position + tip.position) * 0.5f;
            Vector3 bend = mid.position - midPt;
            // Strongly follow the limb's actual current bend direction so posing the elbow stays preserved!
            Vector3 dir = bend.magnitude > 0.02f
                ? (bend.normalized * 0.90f + fallbackDir * 0.10f).normalized
                : fallbackDir;
            return mid.position + dir * offsetDist;
        }

        private static IKControl GetControl(ControlKind kind)
        {
            for (int i = 0; i < _controls.Count; i++)
            {
                if (_controls[i].kind == kind)
                    return _controls[i];
            }
            return null;
        }

        private static List<Transform> GetBonesDrivenBy(ControlKind kind, bool includePinnedLimbs)
        {
            List<Transform> list = new List<Transform>(8);
            void Add(Transform t) { if (t != null && !list.Contains(t)) list.Add(t); }

            switch (kind)
            {
                case ControlKind.Hips:
                    Add(_bip001);
                    Add(_spine1);
                    if (includePinnedLimbs && _pinFeet)
                    {
                        Add(_thighL); Add(_calfL); Add(_footL);
                        Add(_thighR); Add(_calfR); Add(_footR);
                    }
                    if (includePinnedLimbs && _pinHands)
                    {
                        Add(_upperArmL); Add(_forearmL); Add(_handL);
                        Add(_upperArmR); Add(_forearmR); Add(_handR);
                    }
                    break;
                case ControlKind.Chest:
                    Add(_spine1); Add(_spine2);
                    if (includePinnedLimbs && _pinHands)
                    {
                        Add(_upperArmL); Add(_forearmL); Add(_handL);
                        Add(_upperArmR); Add(_forearmR); Add(_handR);
                    }
                    break;
                case ControlKind.ShoulderL:
                    Add(_clavL);
                    break;
                case ControlKind.ShoulderR:
                    Add(_clavR);
                    break;
                case ControlKind.HandL:
                case ControlKind.PoleElbowL:
                    Add(_clavL); Add(_upperArmL); Add(_forearmL); Add(_handL);
                    break;
                case ControlKind.HandR:
                case ControlKind.PoleElbowR:
                    Add(_clavR); Add(_upperArmR); Add(_forearmR); Add(_handR);
                    break;
                case ControlKind.FootL:
                case ControlKind.PoleKneeL:
                    Add(_thighL); Add(_calfL); Add(_footL);
                    break;
                case ControlKind.FootR:
                case ControlKind.PoleKneeR:
                    Add(_thighR); Add(_calfR); Add(_footR);
                    break;
                case ControlKind.Neck:
                    Add(_neck);
                    if (includePinnedLimbs)
                    {
                        Add(_clavL); Add(_clavR);
                    }
                    break;
                case ControlKind.HeadLookAt:
                    Add(_neck); Add(_head);
                    if (includePinnedLimbs)
                    {
                        Add(_clavL); Add(_clavR);
                    }
                    break;
            }
            return list;
        }

        private static void CleanupRigContainer()
        {
            _controls.Clear();
            _proxyLookup.Clear();
            if (_rigContainer != null)
            {
                UnityEngine.Object.DestroyImmediate(_rigContainer);
                _rigContainer = null;
            }
            // Also sweep any leftover __NakrothIKRig from before domain reload
            GameObject orphan = GameObject.Find("__NakrothIKRig");
            while (orphan != null)
            {
                UnityEngine.Object.DestroyImmediate(orphan);
                orphan = GameObject.Find("__NakrothIKRig");
            }
        }
    }
}
#endif
