#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Nakroth15010.Editor
{
    /// <summary>
    /// Clickable Bone Overlay in Unity 6 Scene View for Nakroth 15010 (and any Bip001 rig):
    /// - Uses Unity's native HandleUtility.DistanceToCircle inside SceneView.duringSceneGui
    ///   (100% exact coordinate space matching every DPI, toolbar offset, and multi-SceneView).
    /// - Registers distance-0 priority control on Layout and consumes MouseDown/Drag/Up cleanly
    ///   so Unity's RectSelection never steals or clears bone clicks.
    /// - Live white hover ring + bone name label when cursor passes over any joint.
    /// - 1-click bone group filters: Body, Weapon, Hair, Coat, Fingers, Face + XRay + Reset.
    /// - Zero G / R / S / H hotkey conflicts with UnityBlenderControl.
    /// </summary>
    [InitializeOnLoad]
    public static class NakrothBoneOverlay
    {
        private enum BoneGroup
        {
            Body,
            Weapons,
            Hair,
            Coat,
            Fingers,
            Face
        }

        private struct BoneEntry
        {
            public Transform bone;
            public Transform parent;
            public BoneGroup group;
        }

        private const string BlenderProfileId = "BlenderPose";
        private static readonly int BonePickControlHash = "Nakroth15010.BoneOverlay.Pick".GetHashCode();

        private const string PrefShowBones = "Nakroth15010.BoneOverlay.ShowBones";
        private const string PrefBoneXRay = "Nakroth15010.BoneOverlay.XRay";
        private const string PrefShowBody = "Nakroth15010.BoneOverlay.Group.Body";
        private const string PrefShowWeapons = "Nakroth15010.BoneOverlay.Group.Weapons";
        private const string PrefShowHair = "Nakroth15010.BoneOverlay.Group.Hair";
        private const string PrefShowCoat = "Nakroth15010.BoneOverlay.Group.Coat";
        private const string PrefShowFingers = "Nakroth15010.BoneOverlay.Group.Fingers";
        private const string PrefShowFace = "Nakroth15010.BoneOverlay.Group.Face";
        private const string PrefMinimized = "Nakroth15010.BoneOverlay.Minimized";

        private const string MenuRoot = "Tools/Nakroth 15010/";
        private const string MenuShowBones = MenuRoot + "Show Clickable Bone Overlay";
        private const string MenuRebindR = MenuRoot + "Free Key 'R' for Blender Rotate (Unity Scale -> Shift+R)";
        private const string MenuRestoreR = MenuRoot + "Restore Unity Default Shortcuts (R = Scale)";
        private const string MenuClearRot = MenuRoot + "Clear Transform/Clear Rotation (Alt+R)";
        private const string MenuClearLoc = MenuRoot + "Clear Transform/Clear Location (Alt+G)";
        private const string MenuClearScale = MenuRoot + "Clear Transform/Clear Scale (Alt+S)";
        private const string MenuClearAll = MenuRoot + "Clear Transform/Clear All (Alt+Shift+R)";

        private static bool _showBones;
        private static bool _boneXRay;
        private static bool _showBody;
        private static bool _showWeapons;
        private static bool _showHair;
        private static bool _showCoat;
        private static bool _showFingers;
        private static bool _showFace;
        private static bool _minimized;

        private static Transform _cachedCharacterRoot;
        private static readonly List<BoneEntry> _cachedBones = new List<BoneEntry>(256);
        private static int _cachedChildSignature = -1;
        private static readonly HashSet<Transform> _selectedSet = new HashSet<Transform>();
        private static Transform _hoveredBone;
        private static Rect _lastHudRect;

        private static string _cachedUnityScaleId;
        private static bool _cachedScaleUsesBareR;
        private static double _nextShortcutCheckTime;
        private static FieldInfo _ubcCurrentModeField;
        private static bool _ubcFieldLookedUp;

        private static GUIStyle _panelStyle;
        private static GUIStyle _pillOnStyle;
        private static GUIStyle _pillOffStyle;
        private static GUIStyle _clearBtnStyle;
        private static GUIStyle _actionBtnStyle;
        private static GUIStyle _statusLabelStyle;
        private static GUIStyle _boneTagStyle;
        private static Texture2D _texDarkBg;
        private static Texture2D _texPillOn;
        private static Texture2D _texPillOff;
        private static Texture2D _texClearBtn;
        private static Texture2D _texActionBtn;
        private static Texture2D _texBannerBg;

        private static readonly Color ColBody = new Color(0.22f, 0.85f, 1.00f, 0.92f);
        private static readonly Color ColWeapons = new Color(1.00f, 0.82f, 0.25f, 0.95f);
        private static readonly Color ColHair = new Color(0.50f, 0.78f, 1.00f, 0.88f);
        private static readonly Color ColCoat = new Color(0.76f, 0.52f, 0.99f, 0.88f);
        private static readonly Color ColFingers = new Color(0.30f, 0.87f, 0.52f, 0.88f);
        private static readonly Color ColFace = new Color(0.98f, 0.45f, 0.55f, 0.88f);
        private static readonly Color ColSelected = new Color(1.00f, 0.62f, 0.11f, 1.00f);

        static NakrothBoneOverlay()
        {
            LoadPrefs();

            SceneView.duringSceneGui -= OnDuringSceneGUI;
            SceneView.duringSceneGui += OnDuringSceneGUI;

            Selection.selectionChanged -= OnSelectionChanged;
            Selection.selectionChanged += OnSelectionChanged;
        }

        private static void LoadPrefs()
        {
            _showBones = EditorPrefs.GetBool(PrefShowBones, true);
            _boneXRay = EditorPrefs.GetBool(PrefBoneXRay, true);
            _showBody = EditorPrefs.GetBool(PrefShowBody, true);
            _showWeapons = EditorPrefs.GetBool(PrefShowWeapons, true);
            _showHair = EditorPrefs.GetBool(PrefShowHair, false);
            _showCoat = EditorPrefs.GetBool(PrefShowCoat, false);
            _showFingers = EditorPrefs.GetBool(PrefShowFingers, false);
            _showFace = EditorPrefs.GetBool(PrefShowFace, false);
            _minimized = EditorPrefs.GetBool(PrefMinimized, false);
        }

        private static void SavePrefs()
        {
            EditorPrefs.SetBool(PrefShowBones, _showBones);
            EditorPrefs.SetBool(PrefBoneXRay, _boneXRay);
            EditorPrefs.SetBool(PrefShowBody, _showBody);
            EditorPrefs.SetBool(PrefShowWeapons, _showWeapons);
            EditorPrefs.SetBool(PrefShowHair, _showHair);
            EditorPrefs.SetBool(PrefShowCoat, _showCoat);
            EditorPrefs.SetBool(PrefShowFingers, _showFingers);
            EditorPrefs.SetBool(PrefShowFace, _showFace);
            EditorPrefs.SetBool(PrefMinimized, _minimized);
        }

        // ---------------------------------------------------------------------
        // Menu Items
        // ---------------------------------------------------------------------

        [MenuItem(MenuShowBones, false, 20)]
        private static void ToggleShowBonesMenu()
        {
            _showBones = !_showBones;
            SavePrefs();
            SceneView.RepaintAll();
        }

        [MenuItem(MenuShowBones, true)]
        private static bool ToggleShowBonesMenuValidate()
        {
            Menu.SetChecked(MenuShowBones, _showBones);
            return true;
        }

        [MenuItem(MenuClearRot, false, 30)]
        private static void OnMenuClearRotation() => ClearSelectedTransform(clearLoc: false, clearRot: true, clearScale: false);

        [MenuItem(MenuClearLoc, false, 31)]
        private static void OnMenuClearLocation() => ClearSelectedTransform(clearLoc: true, clearRot: false, clearScale: false);

        [MenuItem(MenuClearScale, false, 32)]
        private static void OnMenuClearScale() => ClearSelectedTransform(clearLoc: false, clearRot: false, clearScale: true);

        [MenuItem(MenuClearAll, false, 33)]
        private static void OnMenuClearAll() => ClearSelectedTransform(clearLoc: true, clearRot: true, clearScale: true);

        [MenuItem(MenuRebindR, false, 21)]
        private static void FreeKeyRFromUnityScale()
        {
            try
            {
                IShortcutManager manager = ShortcutManager.instance;
                if (manager == null) return;

                if (manager.IsProfileReadOnly(manager.activeProfileId))
                {
                    bool exists = false;
                    foreach (string pid in manager.GetAvailableProfileIds())
                    {
                        if (pid == BlenderProfileId) { exists = true; break; }
                    }
                    if (!exists)
                        manager.CreateProfile(BlenderProfileId);
                    manager.activeProfileId = BlenderProfileId;
                }

                string scaleId = FindUnityScaleShortcutId();
                if (!string.IsNullOrEmpty(scaleId))
                {
                    manager.RebindShortcut(scaleId, new ShortcutBinding(new KeyCombination(KeyCode.R, ShortcutModifiers.Shift)));
                    Debug.Log($"[NakrothBoneOverlay] Đã chuyển Unity '{scaleId}' sang Shift+R để phím R dùng thoải mái cho UnityBlenderControl.");
                }

                _nextShortcutCheckTime = 0d;
                SceneView.RepaintAll();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[NakrothBoneOverlay] Không thể đổi shortcut Scale: {ex.Message}");
            }
        }

        [MenuItem(MenuRestoreR, false, 22)]
        private static void RestoreUnityDefaultShortcuts()
        {
            try
            {
                IShortcutManager manager = ShortcutManager.instance;
                if (manager == null) return;

                if (manager.activeProfileId == BlenderProfileId)
                {
                    manager.activeProfileId = ShortcutManager.defaultProfileId;
                }
                else if (!manager.IsProfileReadOnly(manager.activeProfileId))
                {
                    string scaleId = FindUnityScaleShortcutId();
                    if (!string.IsNullOrEmpty(scaleId))
                        manager.ClearShortcutOverride(scaleId);
                }

                _nextShortcutCheckTime = 0d;
                Debug.Log("[NakrothBoneOverlay] Đã khôi phục phím tắt mặc định của Unity (R = Scale).");
                SceneView.RepaintAll();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[NakrothBoneOverlay] Không thể khôi phục phím tắt mặc định: {ex.Message}");
            }
        }

        private static string FindUnityScaleShortcutId()
        {
            if (!string.IsNullOrEmpty(_cachedUnityScaleId))
                return _cachedUnityScaleId;

            try
            {
                foreach (string id in ShortcutManager.instance.GetAvailableShortcutIds())
                {
                    if (id == "Tools/Scale" || id == "Main View/Scale")
                    {
                        _cachedUnityScaleId = id;
                        return id;
                    }
                }
            }
            catch
            {
                // Ignore during reload
            }
            return null;
        }

        private static bool IsUnityScaleOnBareR()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now < _nextShortcutCheckTime)
                return _cachedScaleUsesBareR;

            _nextShortcutCheckTime = now + 2.0d;
            _cachedScaleUsesBareR = false;

            string scaleId = FindUnityScaleShortcutId();
            if (string.IsNullOrEmpty(scaleId)) return false;

            try
            {
                ShortcutBinding binding = ShortcutManager.instance.GetShortcutBinding(scaleId);
                foreach (KeyCombination combo in binding.keyCombinationSequence)
                {
                    if (combo.keyCode == KeyCode.R && combo.modifiers == ShortcutModifiers.None)
                    {
                        _cachedScaleUsesBareR = true;
                        break;
                    }
                }
            }
            catch
            {
                // Ignore
            }
            return _cachedScaleUsesBareR;
        }

        // ---------------------------------------------------------------------
        // Selection Guard & UnityBlenderControl Detection
        // ---------------------------------------------------------------------

        private static void OnSelectionChanged()
        {
            Transform active = Selection.activeTransform;
            if (active != null && active.root != null &&
                (active.root.name == "__ShowHighDetailVisual" || active.root.name == "__AoV_2DPlanarShadowProxies"))
            {
                Transform heroRoot = ResolveCharacterRoot();
                if (heroRoot != null)
                {
                    EditorApplication.delayCall += () =>
                    {
                        if (Selection.activeTransform != null && Selection.activeTransform.root != null &&
                            (Selection.activeTransform.root.name == "__ShowHighDetailVisual" ||
                             Selection.activeTransform.root.name == "__AoV_2DPlanarShadowProxies"))
                        {
                            Selection.activeTransform = heroRoot;
                        }
                    };
                }
                return;
            }

            RefreshSelectedSet();
            TryUpdateCharacterRootFromSelection();
            SceneView.RepaintAll();
        }

        private static bool IsUnityBlenderTransformActive()
        {
            if (!_ubcFieldLookedUp)
            {
                _ubcFieldLookedUp = true;
                Type t = Type.GetType("BlenderManager, Unity.UnityBlenderControl.Editor");
                if (t != null)
                    _ubcCurrentModeField = t.GetField("CurrentTransformMode", BindingFlags.Public | BindingFlags.Static);
            }
            return _ubcCurrentModeField != null && _ubcCurrentModeField.GetValue(null) != null;
        }

        private static void OnDuringSceneGUI(SceneView sceneView)
        {
            if (Application.isPlaying) return;

            HandleClearTransformHotkeys();

            Transform root = ResolveCharacterRoot();
            if (NakrothIKPoseRig.IsEnabled)
                NakrothIKPoseRig.EnsureSyncedForSceneGUI(root);

            if (_showBones || NakrothIKPoseRig.IsEnabled)
            {
                if (!sceneView.wantsMouseMove)
                    sceneView.wantsMouseMove = true;
                HandleAndDrawBoneOverlay(sceneView);
            }
            else
            {
                _hoveredBone = null;
            }

            DrawBoneHUD(sceneView);
        }

        private static void HandleClearTransformHotkeys()
        {
            Event e = Event.current;
            if (e == null || e.type != EventType.KeyDown) return;
            if (!e.alt || e.control || e.command) return;
            if (EditorGUIUtility.editingTextField || GUIUtility.hotControl != 0 || IsUnityBlenderTransformActive()) return;

            if (!e.shift)
            {
                if (e.keyCode == KeyCode.R)
                {
                    ClearSelectedTransform(clearLoc: false, clearRot: true, clearScale: false);
                    e.Use();
                }
                else if (e.keyCode == KeyCode.G)
                {
                    ClearSelectedTransform(clearLoc: true, clearRot: false, clearScale: false);
                    e.Use();
                }
                else if (e.keyCode == KeyCode.S)
                {
                    ClearSelectedTransform(clearLoc: false, clearRot: false, clearScale: true);
                    e.Use();
                }
            }
            else if (e.keyCode == KeyCode.R)
            {
                ClearSelectedTransform(clearLoc: true, clearRot: true, clearScale: true);
                e.Use();
            }
        }

        // ---------------------------------------------------------------------
        // Exact Screen-Space Bone & IK Control Picking (Same duringSceneGui Space!)
        // ---------------------------------------------------------------------

        private static Transform FindBoneUnderCursor(SceneView sceneView, Vector2 mousePos)
        {
            // Priority 1: Interactive IK Control Handles (Hips, Chest, Shoulders, Hands, Feet, Neck, Head, Poles)
            if (NakrothIKPoseRig.IsEnabled)
            {
                Transform ikHit = NakrothIKPoseRig.FindIKControlUnderCursor(sceneView);
                if (ikHit != null) return ikHit;
            }

            if (!_showBones) return null;

            Camera cam = sceneView != null ? sceneView.camera : null;
            if (cam == null) return null;

            Vector3 camPos = cam.transform.position;
            Vector3 camFwd = cam.transform.forward;

            // Pass 1: Exact native pixel distance from cursor to every visible joint dot
            Transform bestDot = null;
            float bestDotDist = float.MaxValue;

            for (int i = 0; i < _cachedBones.Count; i++)
            {
                BoneEntry entry = _cachedBones[i];
                if (entry.bone == null || !IsGroupVisible(entry.group)) continue;
                if (SceneVisibilityManager.instance.IsHidden(entry.bone.gameObject)) continue;

                Vector3 wp = entry.bone.position;
                if (Vector3.Dot(wp - camPos, camFwd) <= 0.01f) continue;

                float pixelDist = HandleUtility.DistanceToCircle(wp, 0f);
                float maxRadius = (entry.group == BoneGroup.Body || entry.group == BoneGroup.Weapons) ? 20f :
                                  (entry.group == BoneGroup.Face) ? 10f : 14f;

                if (pixelDist <= maxRadius && pixelDist < bestDotDist)
                {
                    bestDotDist = pixelDist;
                    bestDot = entry.bone;
                }
            }

            if (bestDot != null) return bestDot;

            // Pass 2: Clicking along a Body bone shaft selects its parent joint (Blender-style)
            Transform bestLineBone = null;
            float bestLineDist = 8f;

            for (int i = 0; i < _cachedBones.Count; i++)
            {
                BoneEntry entry = _cachedBones[i];
                if (entry.group != BoneGroup.Body || !_showBody) continue;
                if (entry.bone == null || entry.parent == null) continue;
                if (SceneVisibilityManager.instance.IsHidden(entry.bone.gameObject)) continue;

                Vector3 wp0 = entry.parent.position;
                Vector3 wp1 = entry.bone.position;
                if (Vector3.Dot(wp0 - camPos, camFwd) <= 0.01f || Vector3.Dot(wp1 - camPos, camFwd) <= 0.01f) continue;

                Vector2 p0 = HandleUtility.WorldToGUIPoint(wp0);
                Vector2 p1 = HandleUtility.WorldToGUIPoint(wp1);
                float segDist = HandleUtility.DistancePointToLineSegment(mousePos, p0, p1);
                if (segDist < bestLineDist)
                {
                    bestLineDist = segDist;
                    bestLineBone = entry.parent;
                }
            }

            return bestLineBone;
        }

        private static void HandleAndDrawBoneOverlay(SceneView sceneView)
        {
            // Allocate stable IMGUI control ID unconditionally on every event pass!
            int pickId = GUIUtility.GetControlID(BonePickControlHash, FocusType.Passive);

            Transform root = ResolveCharacterRoot();
            if (root == null || SceneVisibilityManager.instance.IsHidden(root.gameObject))
            {
                _hoveredBone = null;
                return;
            }

            EnsureBoneCache(root);
            if (_cachedBones.Count == 0)
            {
                _hoveredBone = null;
                return;
            }

            Event e = Event.current;
            if (e == null) return;

            bool mouseOverHud = _lastHudRect.Contains(e.mousePosition);
            bool otherControlDragging = GUIUtility.hotControl != 0 && GUIUtility.hotControl != pickId;
            bool canPick = !mouseOverHud && !otherControlDragging && Tools.current != Tool.View && !e.alt && !IsUnityBlenderTransformActive();

            // 1. Handle interactive picking events in the EXACT same duringSceneGui space!
            switch (e.type)
            {
                case EventType.Layout:
                    if (canPick && FindBoneUnderCursor(sceneView, e.mousePosition) != null)
                    {
                        // Distance 0.0f beats RectSelection & background meshes cleanly!
                        HandleUtility.AddControl(pickId, 0f);
                    }
                    break;

                case EventType.MouseMove:
                    Transform nextHover = canPick ? FindBoneUnderCursor(sceneView, e.mousePosition) : null;
                    if (nextHover != _hoveredBone)
                    {
                        _hoveredBone = nextHover;
                        sceneView.Repaint();
                    }
                    break;

                case EventType.MouseDown:
                    if (canPick && e.button == 0 && !e.alt && !e.control && !e.command)
                    {
                        Transform hitBone = FindBoneUnderCursor(sceneView, e.mousePosition);
                        if (hitBone != null)
                        {
                            GUIUtility.hotControl = pickId;
                            SelectBoneFromOverlay(hitBone, e.shift);
                            _hoveredBone = hitBone;
                            sceneView.Focus();
                            e.Use();
                            SceneView.RepaintAll();
                        }
                    }
                    break;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == pickId && e.button == 0)
                    {
                        e.Use();
                    }
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl == pickId && e.button == 0)
                    {
                        GUIUtility.hotControl = 0;
                        e.Use();
                        sceneView.Repaint();
                    }
                    break;

                case EventType.Repaint:
                    DrawBoneVisuals(sceneView);
                    break;
            }
        }

        private static void DrawBoneVisuals(SceneView sceneView)
        {
            EnsureStyles();
            RefreshSelectedSet();

            Camera cam = sceneView.camera;
            CompareFunction prevZTest = Handles.zTest;
            Color prevColor = Handles.color;
            Handles.zTest = _boneXRay ? CompareFunction.Always : CompareFunction.LessEqual;

            if (_showBones)
            {
                // Pass 1: Bone connector lines
                for (int i = 0; i < _cachedBones.Count; i++)
                {
                    BoneEntry entry = _cachedBones[i];
                    if (entry.bone == null || entry.parent == null || !IsGroupVisible(entry.group)) continue;
                    if (SceneVisibilityManager.instance.IsHidden(entry.bone.gameObject)) continue;

                    bool highlight = _selectedSet.Contains(entry.bone) || _selectedSet.Contains(entry.parent);
                    Color col = highlight ? ColSelected : GetGroupColor(entry.group);
                    col.a = highlight ? 0.95f : (entry.group == BoneGroup.Body ? 0.62f : 0.45f);

                    Handles.color = col;
                    float thickness = highlight ? 3.2f : (entry.group == BoneGroup.Body ? 2.4f : 1.6f);
                    Handles.DrawAAPolyLine(thickness, entry.parent.position, entry.bone.position);
                }

                // Pass 2: Dark-outlined joint dots + white hover ring + orange selected ring
                Transform activeBone = Selection.activeTransform;
                for (int i = 0; i < _cachedBones.Count; i++)
                {
                    BoneEntry entry = _cachedBones[i];
                    if (entry.bone == null || !IsGroupVisible(entry.group)) continue;
                    if (SceneVisibilityManager.instance.IsHidden(entry.bone.gameObject)) continue;

                    Vector3 pos = entry.bone.position;
                    bool isSelected = _selectedSet.Contains(entry.bone);
                    bool isHovered = entry.bone == _hoveredBone;
                    float handleSize = HandleUtility.GetHandleSize(pos);

                    float dotScale = entry.group == BoneGroup.Body ? 0.058f :
                                     entry.group == BoneGroup.Weapons ? 0.066f :
                                     entry.group == BoneGroup.Face ? 0.024f : 0.038f;
                    if (isSelected) dotScale *= 1.35f;
                    else if (isHovered) dotScale *= 1.25f;

                    float dotSize = handleSize * dotScale;

                    Handles.color = new Color(0.05f, 0.06f, 0.09f, 0.88f);
                    Handles.DotHandleCap(0, pos, Quaternion.identity, dotSize * 1.28f, EventType.Repaint);

                    Handles.color = isSelected ? ColSelected :
                                    isHovered ? Color.white : GetGroupColor(entry.group);
                    Handles.DotHandleCap(0, pos, Quaternion.identity, dotSize, EventType.Repaint);

                    if ((isSelected || isHovered) && cam != null)
                    {
                        Handles.color = isSelected ? ColSelected : Color.white;
                        Handles.DrawWireDisc(pos, cam.transform.forward, dotSize * 1.9f);

                        if (entry.bone == activeBone || isHovered)
                        {
                            Vector3 labelPos = pos + cam.transform.right * (dotSize * 2.4f) + cam.transform.up * (dotSize * 1.5f);
                            Handles.Label(labelPos, entry.bone.name, _boneTagStyle);
                        }
                    }
                }
            }

            // Pass 3: Interactive Full-Body IK Control Handles on top of bones
            if (NakrothIKPoseRig.IsEnabled)
            {
                NakrothIKPoseRig.DrawIKControls(sceneView, _hoveredBone, _boneTagStyle);
            }

            Handles.color = prevColor;
            Handles.zTest = prevZTest;
        }

        // ---------------------------------------------------------------------
        // Blender-Style Clear Transform (Rotation / Location / Scale / All)
        // ---------------------------------------------------------------------

        private static void ClearSelectedTransform(bool clearLoc, bool clearRot, bool clearScale)
        {
            if (!clearLoc && !clearRot && !clearScale) return;

            Transform[] selected = Selection.transforms;
            if (selected == null || selected.Length == 0) return;

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            string what = (clearLoc && clearRot && clearScale) ? "All" :
                          clearLoc ? "Location" :
                          clearRot ? "Rotation" : "Scale";
            string opName = $"Clear Transform ({what})";
            Undo.SetCurrentGroupName(opName);

            // 1. Handle any selected IK Control Handles
            bool clearedAnyIK = NakrothIKPoseRig.ClearSelectedIKTransform(clearLoc, clearRot, clearScale);

            // 2. Handle any regular Bones / Scene GameObjects (skipping IK proxies already cleared above)
            List<Transform> regular = new List<Transform>(selected.Length);
            for (int i = 0; i < selected.Length; i++)
            {
                Transform t = selected[i];
                if (t == null || EditorUtility.IsPersistent(t)) continue;
                if (NakrothIKPoseRig.IsIKProxy(t)) continue;
                regular.Add(t);
            }

            if (regular.Count > 0)
            {
                Undo.RecordObjects(regular.ToArray(), opName);
                for (int i = 0; i < regular.Count; i++)
                {
                    Transform t = regular[i];
                    Transform prefabSource = PrefabUtility.GetCorrespondingObjectFromSource(t);
                    GameObject prefabRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(t);
                    bool isChildPrefabBone = prefabSource != null && (prefabRoot == null || prefabRoot.transform != t);

                    if (clearLoc)
                        t.localPosition = isChildPrefabBone ? prefabSource.localPosition : Vector3.zero;
                    if (clearRot)
                        t.localRotation = isChildPrefabBone ? prefabSource.localRotation : Quaternion.identity;
                    if (clearScale)
                        t.localScale = isChildPrefabBone ? prefabSource.localScale : Vector3.one;

                    PrefabUtility.RecordPrefabInstancePropertyModifications(t);
                    EditorUtility.SetDirty(t);
                }

                Undo.FlushUndoRecordObjects();
                if (NakrothIKPoseRig.IsEnabled)
                    NakrothIKPoseRig.RefreshProxies();
            }

            if (clearedAnyIK || regular.Count > 0)
            {
                Undo.CollapseUndoOperations(group);
                SceneView.RepaintAll();
            }
        }

        // ---------------------------------------------------------------------
        // Character & Bone Discovery
        // ---------------------------------------------------------------------

        private static void RefreshSelectedSet()
        {
            _selectedSet.Clear();
            Transform[] sel = Selection.transforms;
            if (sel == null) return;
            for (int i = 0; i < sel.Length; i++)
            {
                if (sel[i] != null)
                    _selectedSet.Add(sel[i]);
            }
        }

        private static void TryUpdateCharacterRootFromSelection()
        {
            Transform t = Selection.activeTransform;
            while (t != null)
            {
                if (t.name == "__ShowHighDetailVisual")
                {
                    t = t.parent;
                    continue;
                }
                if (t.Find("Bip001") != null)
                {
                    if (_cachedCharacterRoot != t)
                    {
                        _cachedCharacterRoot = t;
                        _cachedChildSignature = -1;
                    }
                    return;
                }
                t = t.parent;
            }
        }

        private static Transform ResolveCharacterRoot()
        {
            if (_cachedCharacterRoot == null || !_cachedCharacterRoot.gameObject.activeInHierarchy)
                TryUpdateCharacterRootFromSelection();

            if (_cachedCharacterRoot == null)
            {
                AoVShowBattleModelDriver driver = UnityEngine.Object.FindAnyObjectByType<AoVShowBattleModelDriver>();
                if (driver != null && driver.transform.Find("Bip001") != null)
                {
                    _cachedCharacterRoot = driver.transform;
                    _cachedChildSignature = -1;
                }
            }
            return _cachedCharacterRoot;
        }

        private static void EnsureBoneCache(Transform root)
        {
            Transform bip = root.Find("Bip001");
            if (bip == null)
            {
                _cachedBones.Clear();
                return;
            }

            int sig = root.childCount * 1009 + bip.childCount * 37;
            if (_cachedChildSignature == sig && _cachedBones.Count > 0 && _cachedBones[0].bone == bip)
                return;

            _cachedBones.Clear();
            _cachedChildSignature = sig;

            CollectBonesRecursive(bip, null);

            Transform wL = root.Find("Bone_Weapon_L");
            if (wL != null) _cachedBones.Add(new BoneEntry { bone = wL, parent = null, group = BoneGroup.Weapons });
            Transform wR = root.Find("Bone_Weapon_R");
            if (wR != null) _cachedBones.Add(new BoneEntry { bone = wR, parent = null, group = BoneGroup.Weapons });
        }

        private static void CollectBonesRecursive(Transform current, Transform visualParent)
        {
            if (current == null) return;

            string n = current.name;
            if (ShouldSkipNode(current, n)) return;

            if (TryClassifyBone(n, out BoneGroup group))
            {
                _cachedBones.Add(new BoneEntry
                {
                    bone = current,
                    parent = visualParent,
                    group = group
                });
                visualParent = current;
            }

            int childCount = current.childCount;
            for (int i = 0; i < childCount; i++)
                CollectBonesRecursive(current.GetChild(i), visualParent);
        }

        private static bool ShouldSkipNode(Transform t, string name)
        {
            if (name.StartsWith("__Show", StringComparison.Ordinal) ||
                name.StartsWith("EF_", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("FX_", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("VFX", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Hanxin_", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("AoV_", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Trail") ||
                name.Contains("Spark") ||
                name.Contains("Nub"))
                return true;

            if (t.GetComponent<Renderer>() != null || t.GetComponent<ParticleSystem>() != null)
                return true;

            return false;
        }

        private static bool TryClassifyBone(string name, out BoneGroup group)
        {
            if (name.Contains("ForeTwist") || name.Contains("Shoulder") ||
                name.Contains("Ass") || name.Contains("Bone_TBody"))
            {
                group = BoneGroup.Body;
                return false;
            }

            if (name.Contains("Weapon")) { group = BoneGroup.Weapons; return true; }
            if (name.Contains("Hair")) { group = BoneGroup.Hair; return true; }
            if (name.Contains("Clothes") || name.Contains("Tie") || name.Contains("Moduan") ||
                name.Contains("Coat") || name.Contains("Cloth"))
            {
                group = BoneGroup.Coat;
                return true;
            }
            if (name.Contains("Finger")) { group = BoneGroup.Fingers; return true; }
            if (name.StartsWith("BN_head", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Eye") || name.Contains("Brow") || name.Contains("Mouth"))
            {
                group = BoneGroup.Face;
                return true;
            }
            if (name == "Bip001" || name.StartsWith("Bip001 ", StringComparison.Ordinal))
            {
                group = BoneGroup.Body;
                return true;
            }

            group = BoneGroup.Body;
            return false;
        }

        private static bool IsGroupVisible(BoneGroup g)
        {
            switch (g)
            {
                case BoneGroup.Body: return _showBody;
                case BoneGroup.Weapons: return _showWeapons;
                case BoneGroup.Hair: return _showHair;
                case BoneGroup.Coat: return _showCoat;
                case BoneGroup.Fingers: return _showFingers;
                case BoneGroup.Face: return _showFace;
                default: return false;
            }
        }

        private static Color GetGroupColor(BoneGroup g)
        {
            switch (g)
            {
                case BoneGroup.Body: return ColBody;
                case BoneGroup.Weapons: return ColWeapons;
                case BoneGroup.Hair: return ColHair;
                case BoneGroup.Coat: return ColCoat;
                case BoneGroup.Fingers: return ColFingers;
                case BoneGroup.Face: return ColFace;
                default: return ColBody;
            }
        }

        private static void SelectBoneFromOverlay(Transform bone, bool additiveShift)
        {
            if (!additiveShift)
            {
                Selection.activeTransform = bone;
                return;
            }

            List<UnityEngine.Object> list = new List<UnityEngine.Object>(Selection.objects);
            if (list.Contains(bone.gameObject))
                list.Remove(bone.gameObject);
            else
                list.Add(bone.gameObject);
            Selection.objects = list.ToArray();
        }

        // ---------------------------------------------------------------------
        // Compact Floating Scene View HUD
        // ---------------------------------------------------------------------

        private static void DrawBoneHUD(SceneView sceneView)
        {
            if (sceneView == null || sceneView.camera == null) return;
            EnsureStyles();

            float ppp = Mathf.Max(1f, EditorGUIUtility.pixelsPerPoint);
            float viewW = sceneView.camera.pixelWidth / ppp;
            float viewH = sceneView.camera.pixelHeight / ppp;

            Handles.BeginGUI();

            if (_minimized)
            {
                Rect miniRect = new Rect(10f, viewH - 32f, 96f, 24f);
                _lastHudRect = miniRect;
                if (GUI.Button(miniRect, "Bones [+]", _pillOnStyle))
                {
                    _minimized = false;
                    SavePrefs();
                }
            }
            else
            {
                bool ikOn = NakrothIKPoseRig.IsEnabled;
                bool showFixR = IsUnityScaleOnBareR();
                float barW = Mathf.Min(viewW - 20f, (ikOn ? 710f : 650f) + (showFixR ? 50f : 0f));
                float barH = 54f;
                Rect rect = new Rect((viewW - barW) * 0.5f, viewH - barH - 10f, barW, barH);
                _lastHudRect = rect;

                GUILayout.BeginArea(rect, _panelStyle);
                GUILayout.Space(3f);

                // Row 1: IK + Bone Visibility Group Filters
                GUILayout.BeginHorizontal();
                GUILayout.Space(6f);

                bool changed = false;

                // Full-Body IK controls (Hips, Chest, Shoulders, Arms, Elbows, Legs, Knees, Neck, Head)
                Color prevBg = GUI.backgroundColor;
                if (ikOn) GUI.backgroundColor = new Color(0.35f, 0.95f, 0.55f, 1f);
                if (GUILayout.Button(new GUIContent("IK", "Bật/Tắt IK Hông, Ngực, Vai, Tay, Khuỷu tay, Chân, Đầu gối, Cổ, Đầu"), ikOn ? _pillOnStyle : _pillOffStyle, GUILayout.Width(30f), GUILayout.Height(21f)))
                {
                    NakrothIKPoseRig.IsEnabled = !ikOn;
                    ikOn = NakrothIKPoseRig.IsEnabled;
                }
                GUI.backgroundColor = prevBg;

                if (ikOn)
                {
                    bool pinFeet = NakrothIKPoseRig.PinFeet;
                    if (GUILayout.Button(new GUIContent("PinFeet", "Giữ cố định 2 bàn chân khi kéo/xoay IK Hông"), pinFeet ? _pillOnStyle : _pillOffStyle, GUILayout.Width(52f), GUILayout.Height(21f)))
                        NakrothIKPoseRig.PinFeet = !pinFeet;

                    bool pinHands = NakrothIKPoseRig.PinHands;
                    if (GUILayout.Button(new GUIContent("PinHands", "Giữ cố định 2 bàn tay khi kéo/xoay IK Hông & Ngực"), pinHands ? _pillOnStyle : _pillOffStyle, GUILayout.Width(60f), GUILayout.Height(21f)))
                        NakrothIKPoseRig.PinHands = !pinHands;
                }

                GUILayout.Space(5f);

                if (DrawTogglePill("Bones", ref _showBones, 48f)) changed = true;
                if (_showBones)
                {
                    if (DrawTogglePill("XRay", ref _boneXRay, 40f)) changed = true;
                    GUILayout.Space(4f);
                    if (DrawTogglePill("Body", ref _showBody, 42f)) changed = true;
                    if (DrawTogglePill("Weapon", ref _showWeapons, 56f)) changed = true;
                    if (DrawTogglePill("Hair", ref _showHair, 38f)) changed = true;
                    if (DrawTogglePill("Coat", ref _showCoat, 40f)) changed = true;
                    if (DrawTogglePill("Fingers", ref _showFingers, 52f)) changed = true;
                    if (DrawTogglePill("Face", ref _showFace, 40f)) changed = true;
                }

                if (showFixR)
                {
                    GUILayout.Space(4f);
                    if (GUILayout.Button(new GUIContent("Fix R", "Chuyển Unity Scale sang Shift+R để dùng phím R của UnityBlenderControl"), _actionBtnStyle, GUILayout.Width(42f), GUILayout.Height(21f)))
                        FreeKeyRFromUnityScale();
                }

                GUILayout.FlexibleSpace();

                if (GUILayout.Button("–", _pillOffStyle, GUILayout.Width(22f), GUILayout.Height(21f)))
                {
                    _minimized = true;
                    changed = true;
                }
                GUILayout.Space(6f);
                GUILayout.EndHorizontal();

                if (changed)
                {
                    SavePrefs();
                    SceneView.RepaintAll();
                }

                GUILayout.Space(3f);

                // Row 2: Blender-style Clear Transform Buttons (Rot / Loc / Scale / All) + Live Status
                GUILayout.BeginHorizontal();
                GUILayout.Space(6f);

                GUILayout.Label("Clear:", _statusLabelStyle, GUILayout.Width(36f), GUILayout.Height(20f));
                if (GUILayout.Button(new GUIContent("Rot", "Clear Rotation về Rest Pose / 0° (Alt+R)"), _clearBtnStyle, GUILayout.Width(38f), GUILayout.Height(20f)))
                    ClearSelectedTransform(clearLoc: false, clearRot: true, clearScale: false);
                if (GUILayout.Button(new GUIContent("Loc", "Clear Location về Rest Pose / 0 (Alt+G)"), _clearBtnStyle, GUILayout.Width(38f), GUILayout.Height(20f)))
                    ClearSelectedTransform(clearLoc: true, clearRot: false, clearScale: false);
                if (GUILayout.Button(new GUIContent("Scale", "Clear Scale về Rest Pose / 1 (Alt+S)"), _clearBtnStyle, GUILayout.Width(44f), GUILayout.Height(20f)))
                    ClearSelectedTransform(clearLoc: false, clearRot: false, clearScale: true);
                if (GUILayout.Button(new GUIContent("All", "Clear Rotation + Location + Scale (Alt+Shift+R)"), _actionBtnStyle, GUILayout.Width(34f), GUILayout.Height(20f)))
                    ClearSelectedTransform(clearLoc: true, clearRot: true, clearScale: true);

                GUILayout.Space(8f);
                string ikLabel = NakrothIKPoseRig.GetControlLabel(Selection.activeTransform);
                string selText = !string.IsNullOrEmpty(ikLabel)
                    ? ikLabel
                    : (Selection.activeTransform != null
                        ? $"Bone: {Selection.activeTransform.name}"
                        : "Chọn IK / Bone / Object");
                GUILayout.Label($"{selText}  •  G/R + MMB: Trục • H/Alt+H: Ẩn/Hiện", _statusLabelStyle, GUILayout.Height(20f));
                GUILayout.Space(6f);
                GUILayout.EndHorizontal();

                GUILayout.EndArea();
            }

            Handles.EndGUI();
        }

        private static bool DrawTogglePill(string label, ref bool state, float width)
        {
            if (GUILayout.Button(label, state ? _pillOnStyle : _pillOffStyle, GUILayout.Width(width), GUILayout.Height(21f)))
            {
                state = !state;
                return true;
            }
            return false;
        }

        // ---------------------------------------------------------------------
        // IMGUI Styles
        // ---------------------------------------------------------------------

        private static void EnsureStyles()
        {
            if (_panelStyle != null && _texDarkBg != null && _texPillOn != null &&
                _texPillOff != null && _texClearBtn != null && _texActionBtn != null && _texBannerBg != null)
                return;

            _texDarkBg = MakeSolidTex(new Color(0.11f, 0.12f, 0.15f, 0.88f));
            _texPillOn = MakeSolidTex(new Color(0.18f, 0.52f, 0.78f, 0.95f));
            _texPillOff = MakeSolidTex(new Color(0.22f, 0.24f, 0.28f, 0.85f));
            _texClearBtn = MakeSolidTex(new Color(0.32f, 0.36f, 0.44f, 0.95f));
            _texActionBtn = MakeSolidTex(new Color(0.86f, 0.49f, 0.12f, 0.95f));
            _texBannerBg = MakeSolidTex(new Color(0.08f, 0.09f, 0.12f, 0.92f));

            _panelStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _texDarkBg },
                padding = new RectOffset(2, 2, 2, 2),
                margin = new RectOffset(0, 0, 0, 0)
            };

            _pillOnStyle = new GUIStyle(GUI.skin.button)
            {
                normal = { background = _texPillOn, textColor = Color.white },
                hover = { background = _texPillOn, textColor = Color.white },
                active = { background = _texPillOn, textColor = Color.white },
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(4, 4, 1, 1),
                margin = new RectOffset(2, 2, 0, 0)
            };

            _pillOffStyle = new GUIStyle(_pillOnStyle)
            {
                normal = { background = _texPillOff, textColor = new Color(0.78f, 0.81f, 0.86f, 1f) },
                hover = { background = _texPillOff, textColor = Color.white },
                active = { background = _texPillOn, textColor = Color.white },
                fontStyle = FontStyle.Normal
            };

            _clearBtnStyle = new GUIStyle(_pillOnStyle)
            {
                normal = { background = _texClearBtn, textColor = new Color(0.95f, 0.97f, 1f, 1f) },
                hover = { background = _texPillOn, textColor = Color.white },
                active = { background = _texActionBtn, textColor = Color.white },
                fontStyle = FontStyle.Bold
            };

            _actionBtnStyle = new GUIStyle(_pillOnStyle)
            {
                normal = { background = _texActionBtn, textColor = Color.white },
                hover = { background = _texActionBtn, textColor = Color.white },
                active = { background = _texActionBtn, textColor = Color.white }
            };

            _statusLabelStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = new Color(0.86f, 0.89f, 0.94f, 1f) },
                fontSize = 11,
                alignment = TextAnchor.MiddleLeft
            };

            _boneTagStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                normal = { background = _texBannerBg, textColor = new Color(1f, 0.86f, 0.45f, 1f) },
                fontSize = 11,
                padding = new RectOffset(5, 5, 2, 2)
            };
        }

        private static Texture2D MakeSolidTex(Color c)
        {
            Texture2D tex = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixel(0, 0, c);
            tex.Apply();
            return tex;
        }
    }
}
#endif
