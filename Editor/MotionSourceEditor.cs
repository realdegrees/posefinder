#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Inspector of <see cref="MotionSource"/>: model, clip folders, bake and tag rules.</summary>
    [CustomEditor(typeof(MotionSource))]
    public sealed class MotionSourceEditor : UnityEditor.Editor
    {
        string _said = "", _changes = "";
        bool _failed;
        List<(string guid, string path)> _gone = new List<(string, string)>();
        int _clips;
        bool _showGone;

        void OnEnable()
        {
            EditorApplication.projectChanged += Look;
            Look();
        }

        void OnDisable() => EditorApplication.projectChanged -= Look;

        void Look()
        {
            var source = (MotionSource)target;
            if (source == null || !AssetDatabase.Contains(source)) return;
            _gone = new PieceStore(source).Gone();
            _clips = MotionBaker.Files(source).Count;
            _changes = MotionBaker.Changes(source);
        }

        public override void OnInspectorGUI()
        {
            var source = (MotionSource)target;
            serializedObject.Update();
            Step("1. Source Model");
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(MotionSource.model)));
            string wrong = Wrong(source.model);
            if (wrong.Length > 0) EditorGUILayout.HelpBox(wrong, MessageType.Error);

            Step("2. Clip Folders");
            Folders();
            EditorGUILayout.LabelField($"{_clips} files with animation clips", EditorStyles.miniLabel);
            if (GUILayout.Button("Import Clips from the Game Animation Sample...")) SampleClipsWindow.Open();

            Step("3. Bake");
            if (_changes.Length > 0) EditorGUILayout.HelpBox(_changes, MessageType.Warning);
            using (new EditorGUI.DisabledScope(source.model == null || wrong.Length > 0 || _clips + _gone.Count == 0))
                if (GUILayout.Button("Bake", GUILayout.Height(30f))) Bake(source);
            if (_said.Length > 0) EditorGUILayout.HelpBox(_said, _failed ? MessageType.Error : MessageType.Info);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(MotionSource.database)), new GUIContent("Database", "Baked database. Its inspector shows the coverage and the list of clips."));

            Missing(source);
            EditorGUILayout.Space();
            SerializedProperty tags = serializedObject.FindProperty(nameof(MotionSource.tags));
            EditorGUILayout.PropertyField(tags, new GUIContent("Tag Rules", "Assign tags to clips by terms in their asset path. The game filters the pose search by tags."), true);
            _preferences ??= Preferences();
            _preferences.DoLayoutList();
            SerializedProperty fold = serializedObject.FindProperty(nameof(MotionSource.exclude));
            fold.isExpanded = EditorGUILayout.Foldout(fold.isExpanded, "Advanced", true);
            if (fold.isExpanded)
                using (new EditorGUI.IndentLevelScope())
                    foreach (string name in new[] { nameof(MotionSource.exclude), nameof(MotionSource.loops), nameof(MotionSource.rootBone), nameof(MotionSource.frameRate),
                        nameof(MotionSource.tail), nameof(MotionSource.trajectory), nameof(MotionSource.bones), nameof(MotionSource.rootVelocity) })
                        EditorGUILayout.PropertyField(serializedObject.FindProperty(name), true);
            if (serializedObject.ApplyModifiedProperties()) Look();
        }

        ReorderableList? _preferences;

        ReorderableList Preferences()
        {
            SerializedProperty list = serializedObject.FindProperty(nameof(MotionSource.preferences));
            return new ReorderableList(serializedObject, list, true, true, true, true)
            {
                drawHeaderCallback = at => EditorGUI.LabelField(at, new GUIContent("Clip Preferences", list.tooltip)),
                drawElementCallback = (at, i, _, _) =>
                {
                    SerializedProperty include = list.GetArrayElementAtIndex(i).FindPropertyRelative(nameof(MotionSource.ClipPreference.include)),
                        cost = list.GetArrayElementAtIndex(i).FindPropertyRelative(nameof(MotionSource.ClipPreference.cost));
                    float was = EditorGUIUtility.labelWidth, line = EditorGUIUtility.singleLineHeight;
                    EditorGUIUtility.labelWidth = 86f;
                    EditorGUI.PropertyField(new Rect(at.x, at.y + 2f, at.width - 108f, line), include, new GUIContent("Path Contains", include.tooltip));
                    EditorGUIUtility.labelWidth = 34f;
                    EditorGUI.PropertyField(new Rect(at.xMax - 100f, at.y + 2f, 100f, line), cost, new GUIContent("Cost", cost.tooltip));
                    EditorGUIUtility.labelWidth = was;
                },
                // Unity fills the first entry of an empty list with zeros instead of the defaults of the class.
                onAddCallback = _ =>
                {
                    list.arraySize++;
                    SerializedProperty added = list.GetArrayElementAtIndex(list.arraySize - 1);
                    var fresh = new MotionSource.ClipPreference();
                    added.FindPropertyRelative(nameof(MotionSource.ClipPreference.include)).stringValue = fresh.include;
                    added.FindPropertyRelative(nameof(MotionSource.ClipPreference.cost)).floatValue = fresh.cost;
                },
            };
        }

        static void Step(string title)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        }

        static string Wrong(GameObject? model)
        {
            if (model == null) return "";
            Animator? animator = model.GetComponent<Animator>();
            return animator != null && animator.avatar != null && animator.avatar.isHuman ? ""
                : $"{model.name} has no Humanoid avatar. Set Animation Type to Humanoid in the Rig tab of its import settings.";
        }

        void Folders()
        {
            SerializedProperty folders = serializedObject.FindProperty(nameof(MotionSource.folders));
            for (int i = 0; i < folders.arraySize; i++)
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.PropertyField(folders.GetArrayElementAtIndex(i), GUIContent.none);
                    if (!GUILayout.Button("Remove", GUILayout.Width(66f))) continue;
                    folders.GetArrayElementAtIndex(i).objectReferenceValue = null;
                    folders.DeleteArrayElementAtIndex(i);
                    break;
                }
            Rect drop = GUILayoutUtility.GetRect(0f, 34f, GUILayout.ExpandWidth(true));
            GUI.Box(drop, "Drag folders here", new GUIStyle(EditorStyles.helpBox) { alignment = TextAnchor.MiddleCenter });
            Event now = Event.current;
            if ((now.type != EventType.DragUpdated && now.type != EventType.DragPerform) || !drop.Contains(now.mousePosition)) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            if (now.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                foreach (UnityEngine.Object each in DragAndDrop.objectReferences)
                {
                    if (!AssetDatabase.IsValidFolder(AssetDatabase.GetAssetPath(each))) continue;
                    folders.arraySize++;
                    folders.GetArrayElementAtIndex(folders.arraySize - 1).objectReferenceValue = each;
                }
            }
            now.Use();
        }

        void Bake(MotionSource source)
        {
            serializedObject.ApplyModifiedProperties();
            _failed = false;
            try
            {
                _said = MotionBaker.Bake(source);
            }
            catch (InvalidOperationException problem)
            {
                (_failed, _said) = (true, problem.Message);
            }
            Look();
            GUIUtility.ExitGUI();
        }

        void Missing(MotionSource source)
        {
            if (_gone.Count == 0) return;
            _showGone = EditorGUILayout.Foldout(_showGone, $"{_gone.Count} baked clips without a source file", true);
            if (!_showGone) return;
            string remove = "";
            foreach ((string guid, string path) in _gone)
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(new GUIContent(Path.GetFileNameWithoutExtension(path), path));
                    if (GUILayout.Button("Remove", GUILayout.Width(70f))) remove = guid;
                }
            if (remove.Length == 0) return;
            new PieceStore(source).Remove(remove);
            (_failed, _said) = (false, "The clip is removed from the database by the next bake.");
            Look();
        }
    }
}
