using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace GameDev.EditorTools
{
    public class MirrorToolWindow : EditorWindow
    {
        public enum MirrorAxis
        {
            X, // Left / Right (YZ Plane)
            Y, // Up / Down (XZ Plane)
            Z  // Front / Back (XY Plane)
        }

        public enum PivotMode
        {
            SelectionCenter,
            WorldOrigin,
            IndividualPivot,
            CustomReferenceObject,
            CustomPosition
        }

        public enum MirrorMethod
        {
            InvertScale,       // Negate scale on mirror axis (exact geometric reflection)
            RotateOnly         // Reflect orientation without negative scale
        }

        public enum ActionMode
        {
            DuplicateAndMirror, // Duplicate objects and mirror them
            MirrorInPlace       // Mirror selected objects directly
        }

        public enum ParentingMode
        {
            SameParent,
            SceneRoot,
            NewMirrorGroup
        }

        [SerializeField] private MirrorAxis mirrorAxis = MirrorAxis.X;
        [SerializeField] private PivotMode pivotMode = PivotMode.SelectionCenter;
        [SerializeField] private MirrorMethod mirrorMethod = MirrorMethod.InvertScale;
        [SerializeField] private ActionMode actionMode = ActionMode.DuplicateAndMirror;
        [SerializeField] private ParentingMode parentingMode = ParentingMode.SameParent;

        [SerializeField] private Transform customPivotTransform;
        [SerializeField] private Vector3 customPivotPosition = Vector3.zero;
        [SerializeField] private string namePrefix = "";
        [SerializeField] private string nameSuffix = "_Mirror";

        [SerializeField] private bool showPreviewPlane = true;
        [SerializeField] private float previewPlaneSize = 10f;

        private Vector2 scrollPos;
        private GUIStyle headerStyle;
        private GUIStyle subHeaderStyle;

        [MenuItem("Tools/Mirror Tool", false, 100)]
        [MenuItem("Tools/Create Mirror", false, 101)]
        public static void ShowWindow()
        {
            MirrorToolWindow window = GetWindow<MirrorToolWindow>("Mirror Tool");
            window.minSize = new Vector2(340, 480);
            window.Show();
        }

        [MenuItem("GameObject/Mirror Selected", false, 49)]
        public static void ShowWindowFromContext()
        {
            ShowWindow();
        }

        private void OnEnable()
        {
            SceneView.duringSceneGui += OnSceneGUI;
            Selection.selectionChanged += OnSelectionChanged;
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
            Selection.selectionChanged -= OnSelectionChanged;
        }

        private void OnSelectionChanged()
        {
            Repaint();
            SceneView.RepaintAll();
        }

        private void OnGUI()
        {
            InitStyles();

            scrollPos = EditorGUILayout.BeginScrollView(scrollPos);

            // Title Header
            EditorGUILayout.Space(8);
            GUILayout.Label("🪞 Object Mirror Tool", headerStyle);
            EditorGUILayout.LabelField("Duplicate & mirror selected objects across any axis", EditorStyles.miniLabel);
            EditorGUILayout.Space(6);

            // Selection Info Box
            List<GameObject> rootObjects = GetSelectedRootObjects();
            DrawSelectionBox(rootObjects);

            EditorGUILayout.Space(6);

            // Section: Mirror Settings
            GUILayout.Label("Axis & Plane Settings", subHeaderStyle);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            // Axis Selection (Toolbar)
            EditorGUILayout.LabelField("Mirror Axis:", EditorStyles.boldLabel);
            string[] axisLabels = { "X (Left / Right)", "Y (Up / Down)", "Z (Front / Back)" };
            mirrorAxis = (MirrorAxis)GUILayout.Toolbar((int)mirrorAxis, axisLabels, GUILayout.Height(26));

            EditorGUILayout.Space(4);

            // Pivot Selection
            pivotMode = (PivotMode)EditorGUILayout.EnumPopup(new GUIContent("Pivot / Center", "Point or plane across which objects are mirrored"), pivotMode);

            if (pivotMode == PivotMode.CustomReferenceObject)
            {
                customPivotTransform = (Transform)EditorGUILayout.ObjectField("Reference Transform", customPivotTransform, typeof(Transform), true);
                if (customPivotTransform == null)
                {
                    EditorGUILayout.HelpBox("Drag a GameObject or Transform here to act as the mirror pivot.", MessageType.Info);
                }
            }
            else if (pivotMode == PivotMode.CustomPosition)
            {
                customPivotPosition = EditorGUILayout.Vector3Field("Mirror Position", customPivotPosition);
            }

            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(6);

            // Section: Mirror Method & Options
            GUILayout.Label("Mirror Method & Parenting", subHeaderStyle);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            mirrorMethod = (MirrorMethod)EditorGUILayout.EnumPopup(new GUIContent("Mirror Method", "Invert Scale flips the mesh geometry. Rotate Only keeps positive scale for symmetrical assets."), mirrorMethod);
            if (mirrorMethod == MirrorMethod.InvertScale)
            {
                EditorGUILayout.HelpBox("Invert Scale flips geometry 1:1 on the selected axis (standard for 3D/2D).", MessageType.None);
            }
            else
            {
                EditorGUILayout.HelpBox("Rotate Only preserves positive scale (best for symmetrical props or assets with scale constraints).", MessageType.None);
            }

            actionMode = (ActionMode)EditorGUILayout.EnumPopup(new GUIContent("Action Mode", "Duplicate & Mirror creates new objects. Mirror In-Place modifies existing objects."), actionMode);

            if (actionMode == ActionMode.DuplicateAndMirror)
            {
                parentingMode = (ParentingMode)EditorGUILayout.EnumPopup(new GUIContent("Parenting", "Hierarchy location for the newly created mirrored objects"), parentingMode);

                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField("Naming Pattern:", EditorStyles.boldLabel);
                namePrefix = EditorGUILayout.TextField("Name Prefix", namePrefix);
                nameSuffix = EditorGUILayout.TextField("Name Suffix", nameSuffix);

                if (rootObjects.Count > 0)
                {
                    string example = namePrefix + rootObjects[0].name + nameSuffix;
                    EditorGUILayout.LabelField($"Preview: \"{example}\"", EditorStyles.miniLabel);
                }
            }

            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(6);

            // Section: Scene View Gizmo Preview
            GUILayout.Label("Scene View Preview", subHeaderStyle);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            showPreviewPlane = EditorGUILayout.Toggle(new GUIContent("Show Mirror Plane", "Draw a visual mirror plane grid in the Scene View"), showPreviewPlane);
            if (showPreviewPlane)
            {
                previewPlaneSize = EditorGUILayout.Slider("Plane Visual Size", previewPlaneSize, 1f, 100f);
            }
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(12);

            // Main Action Button: Create Mirror
            GUI.enabled = rootObjects.Count > 0;
            string buttonText = actionMode == ActionMode.DuplicateAndMirror ? "✨ Create Mirror" : "🔄 Mirror In-Place";
            GUI.backgroundColor = rootObjects.Count > 0 ? new Color(0.2f, 0.75f, 0.35f) : Color.gray;

            if (GUILayout.Button(buttonText, GUILayout.Height(42)))
            {
                ExecuteMirror(rootObjects);
            }

            GUI.backgroundColor = Color.white;
            GUI.enabled = true;

            if (rootObjects.Count == 0)
            {
                EditorGUILayout.HelpBox("Please select one or more GameObjects in the Hierarchy or Scene to enable the button.", MessageType.Warning);
            }

            EditorGUILayout.Space(12);
            EditorGUILayout.EndScrollView();
        }

        private void InitStyles()
        {
            if (headerStyle == null)
            {
                headerStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    fontSize = 15,
                    fontStyle = FontStyle.Bold
                };
            }

            if (subHeaderStyle == null)
            {
                subHeaderStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    fontSize = 11,
                    fontStyle = FontStyle.Bold
                };
            }
        }

        private void DrawSelectionBox(List<GameObject> rootObjects)
        {
            if (rootObjects.Count == 0)
            {
                EditorGUILayout.HelpBox("No GameObjects selected. Select objects in Hierarchy to mirror.", MessageType.Warning);
            }
            else
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField($"✓ Selected {rootObjects.Count} object(s):", EditorStyles.boldLabel);
                int displayCount = Mathf.Min(rootObjects.Count, 3);
                for (int i = 0; i < displayCount; i++)
                {
                    EditorGUILayout.LabelField($"  • {rootObjects[i].name}", EditorStyles.miniLabel);
                }
                if (rootObjects.Count > 3)
                {
                    EditorGUILayout.LabelField($"  ... and {rootObjects.Count - 3} more", EditorStyles.miniLabel);
                }
                EditorGUILayout.EndVertical();
            }
        }

        private List<GameObject> GetSelectedRootObjects()
        {
            GameObject[] selected = Selection.gameObjects;
            List<GameObject> roots = new List<GameObject>();

            if (selected == null || selected.Length == 0)
                return roots;

            HashSet<GameObject> selectedSet = new HashSet<GameObject>(selected);

            foreach (var go in selected)
            {
                if (go == null) continue;

                // Check if any ancestor of go is also selected
                bool hasSelectedAncestor = false;
                Transform parent = go.transform.parent;
                while (parent != null)
                {
                    if (selectedSet.Contains(parent.gameObject))
                    {
                        hasSelectedAncestor = true;
                        break;
                    }
                    parent = parent.parent;
                }

                if (!hasSelectedAncestor)
                {
                    roots.Add(go);
                }
            }

            return roots;
        }

        private Vector3 GetPlaneNormal()
        {
            switch (mirrorAxis)
            {
                case MirrorAxis.X: return Vector3.right;
                case MirrorAxis.Y: return Vector3.up;
                case MirrorAxis.Z: return Vector3.forward;
                default: return Vector3.right;
            }
        }

        private Vector3 GetPivotPoint(List<GameObject> objects)
        {
            switch (pivotMode)
            {
                case PivotMode.WorldOrigin:
                    return Vector3.zero;

                case PivotMode.CustomReferenceObject:
                    return customPivotTransform != null ? customPivotTransform.position : Vector3.zero;

                case PivotMode.CustomPosition:
                    return customPivotPosition;

                case PivotMode.SelectionCenter:
                case PivotMode.IndividualPivot:
                default:
                    return CalculateSelectionCenter(objects);
            }
        }

        private Vector3 CalculateSelectionCenter(List<GameObject> objects)
        {
            if (objects == null || objects.Count == 0)
                return Vector3.zero;

            Bounds combinedBounds = new Bounds();
            bool hasBounds = false;

            foreach (var go in objects)
            {
                if (go == null) continue;

                Renderer[] renderers = go.GetComponentsInChildren<Renderer>();
                foreach (var r in renderers)
                {
                    if (!hasBounds)
                    {
                        combinedBounds = r.bounds;
                        hasBounds = true;
                    }
                    else
                    {
                        combinedBounds.Encapsulate(r.bounds);
                    }
                }
            }

            if (hasBounds)
            {
                return combinedBounds.center;
            }

            // Fallback: average transform positions
            Vector3 sum = Vector3.zero;
            int count = 0;
            foreach (var go in objects)
            {
                if (go != null)
                {
                    sum += go.transform.position;
                    count++;
                }
            }

            return count > 0 ? (sum / count) : Vector3.zero;
        }

        private void ExecuteMirror(List<GameObject> rootObjects)
        {
            if (rootObjects == null || rootObjects.Count == 0)
                return;

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(actionMode == ActionMode.DuplicateAndMirror ? "Create Mirror Objects" : "Mirror Objects In-Place");

            Vector3 globalPivot = GetPivotPoint(rootObjects);
            Vector3 normal = GetPlaneNormal();

            List<GameObject> createdObjects = new List<GameObject>();
            Transform mirrorGroupTransform = null;

            if (actionMode == ActionMode.DuplicateAndMirror && parentingMode == ParentingMode.NewMirrorGroup)
            {
                GameObject groupGo = new GameObject("Mirrored_Objects_Group");
                Undo.RegisterCreatedObjectUndo(groupGo, "Create Mirror Group");
                mirrorGroupTransform = groupGo.transform;
            }

            foreach (GameObject original in rootObjects)
            {
                if (original == null) continue;

                GameObject target;
                if (actionMode == ActionMode.DuplicateAndMirror)
                {
                    target = Instantiate(original);
                    target.name = namePrefix + original.name + nameSuffix;

                    // Parenting
                    if (parentingMode == ParentingMode.SameParent)
                    {
                        target.transform.SetParent(original.transform.parent, true);
                    }
                    else if (parentingMode == ParentingMode.NewMirrorGroup)
                    {
                        target.transform.SetParent(mirrorGroupTransform, true);
                    }
                    else // SceneRoot
                    {
                        target.transform.SetParent(null, true);
                    }
                }
                else
                {
                    target = original;
                    Undo.RecordObject(target.transform, "Mirror Transform In-Place");
                }

                Vector3 currentPivot = (pivotMode == PivotMode.IndividualPivot) ? original.transform.position : globalPivot;

                // 1. Mirror World Position
                Vector3 newWorldPosition = ReflectPosition(original.transform.position, currentPivot, normal);
                target.transform.position = newWorldPosition;

                // 2. Mirror World Rotation & Local Scale
                if (mirrorMethod == MirrorMethod.InvertScale)
                {
                    ApplyScaleInversionMirror(original.transform, target.transform, normal, mirrorAxis);
                }
                else
                {
                    ApplyRotationMirror(original.transform, target.transform, normal, mirrorAxis);
                }

                if (actionMode == ActionMode.DuplicateAndMirror)
                {
                    Undo.RegisterCreatedObjectUndo(target, "Create Mirrored Object");
                }

                createdObjects.Add(target);
            }

            Undo.CollapseUndoOperations(undoGroup);

            if (actionMode == ActionMode.DuplicateAndMirror && createdObjects.Count > 0)
            {
                Selection.objects = createdObjects.ToArray();
            }

            SceneView.RepaintAll();
            Debug.Log($"[Mirror Tool] Successfully {(actionMode == ActionMode.DuplicateAndMirror ? "created mirror for" : "mirrored")} {createdObjects.Count} object(s) across {mirrorAxis} axis.");
        }

        private Vector3 ReflectPosition(Vector3 point, Vector3 planePoint, Vector3 planeNormal)
        {
            float dist = Vector3.Dot(point - planePoint, planeNormal);
            return point - 2f * dist * planeNormal;
        }

        private void ApplyScaleInversionMirror(Transform source, Transform target, Vector3 planeNormal, MirrorAxis axis)
        {
            Vector3 fwdRefl = Vector3.Reflect(source.forward, planeNormal);
            Vector3 upRefl = Vector3.Reflect(source.up, planeNormal);

            Quaternion newRotation;
            Vector3 newScale = source.localScale;

            switch (axis)
            {
                case MirrorAxis.X:
                    newRotation = Quaternion.LookRotation(fwdRefl, upRefl);
                    newScale.x = -newScale.x;
                    break;
                case MirrorAxis.Y:
                    newRotation = Quaternion.LookRotation(fwdRefl, -upRefl);
                    newScale.y = -newScale.y;
                    break;
                case MirrorAxis.Z:
                    newRotation = Quaternion.LookRotation(-fwdRefl, upRefl);
                    newScale.z = -newScale.z;
                    break;
                default:
                    newRotation = source.rotation;
                    break;
            }

            target.rotation = newRotation;
            target.localScale = newScale;
        }

        private void ApplyRotationMirror(Transform source, Transform target, Vector3 planeNormal, MirrorAxis axis)
        {
            Vector3 fwdRefl = Vector3.Reflect(source.forward, planeNormal);
            Vector3 upRefl = Vector3.Reflect(source.up, planeNormal);

            Vector3 validUp;
            switch (axis)
            {
                case MirrorAxis.X:
                    validUp = upRefl;
                    break;
                case MirrorAxis.Y:
                    validUp = -upRefl;
                    break;
                case MirrorAxis.Z:
                    validUp = upRefl;
                    fwdRefl = -fwdRefl;
                    break;
                default:
                    validUp = upRefl;
                    break;
            }

            if (fwdRefl.sqrMagnitude > 0.0001f && validUp.sqrMagnitude > 0.0001f)
            {
                target.rotation = Quaternion.LookRotation(fwdRefl, validUp);
            }
            target.localScale = source.localScale;
        }

        private void OnSceneGUI(SceneView sceneView)
        {
            if (!showPreviewPlane)
                return;

            List<GameObject> rootObjects = GetSelectedRootObjects();
            if (rootObjects.Count == 0 && pivotMode == PivotMode.SelectionCenter)
                return;

            Vector3 pivot = GetPivotPoint(rootObjects);
            Vector3 normal = GetPlaneNormal();

            Vector3 tangent1, tangent2;
            switch (mirrorAxis)
            {
                case MirrorAxis.X:
                    tangent1 = Vector3.up * previewPlaneSize;
                    tangent2 = Vector3.forward * previewPlaneSize;
                    break;
                case MirrorAxis.Y:
                    tangent1 = Vector3.right * previewPlaneSize;
                    tangent2 = Vector3.forward * previewPlaneSize;
                    break;
                case MirrorAxis.Z:
                default:
                    tangent1 = Vector3.right * previewPlaneSize;
                    tangent2 = Vector3.up * previewPlaneSize;
                    break;
            }

            Vector3[] corners = new Vector3[]
            {
                pivot - tangent1 - tangent2,
                pivot + tangent1 - tangent2,
                pivot + tangent1 + tangent2,
                pivot - tangent1 + tangent2
            };

            // Draw translucent plane quad and border outline
            Color fillColor = new Color(0.15f, 0.65f, 1f, 0.12f);
            Color outlineColor = new Color(0.2f, 0.8f, 1f, 0.85f);
            Handles.DrawSolidRectangleWithOutline(corners, fillColor, outlineColor);

            // Draw center axes & normal vector
            Handles.color = outlineColor;
            Handles.DrawLine(pivot - tangent1, pivot + tangent1);
            Handles.DrawLine(pivot - tangent2, pivot + tangent2);

            Handles.color = new Color(1f, 0.85f, 0.2f, 0.9f);
            float arrowLen = previewPlaneSize * 0.35f;
            Handles.DrawLine(pivot, pivot + normal * arrowLen);
            Handles.ConeHandleCap(0, pivot + normal * arrowLen, Quaternion.FromToRotation(Vector3.forward, normal), arrowLen * 0.2f, EventType.Repaint);

            // Text Label in Scene
            GUIStyle labelStyle = new GUIStyle();
            labelStyle.normal.textColor = Color.white;
            labelStyle.fontSize = 12;
            labelStyle.fontStyle = FontStyle.Bold;
            Handles.Label(pivot + normal * (arrowLen * 1.15f), $"Mirror Plane [{mirrorAxis}]", labelStyle);
        }
    }
}
