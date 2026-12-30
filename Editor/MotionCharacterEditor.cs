#nullable enable
using System.Collections.Generic;
using Posefinder.Unity;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Inspector of <see cref="MotionCharacter"/>. In Play Mode it also shows the state of the pose search.</summary>
    [CustomEditor(typeof(MotionCharacter))]
    public sealed class MotionCharacterEditor : UnityEditor.Editor
    {
        MotionDebugView? _view;

        public override bool RequiresConstantRepaint() => Application.isPlaying;

        SerializedProperty Of(string name) => serializedObject.FindProperty(name);

        public override void OnInspectorGUI()
        {
            var character = (MotionCharacter)target;
            serializedObject.Update();
            EditorGUILayout.PropertyField(Of("_database"), new GUIContent("Motion Database", Of("_database").tooltip));
            Problems(character);

            SerializedProperty offset = Of("_rootOffset");
            Header("Root Offset");
            Slider(offset.FindPropertyRelative("HalfLife"), "Half-Life", "Time in seconds in which the offset between the simulated and the rendered root is halved.", 0.02f, 0.4f, "s");
            Slider(offset.FindPropertyRelative("MaxTranslation"), "Max Translation", "Maximum distance between the simulated and the rendered root. The transform always stays at the simulated root.", 0f, 1f, "m");
            Slider(offset.FindPropertyRelative("MaxRotation"), "Max Rotation", "Maximum angle between the simulated and the rendered root.", 0f, 120f, "°");
            Slider(offset.FindPropertyRelative("MaxHeight"), "Max Height", "Maximum vertical distance between the simulated and the rendered root during a traversal clip.", 0f, 1f, "m");

            Header("Feet");
            EditorGUILayout.PropertyField(Of("_lockFeet"), new GUIContent("Foot Locking", Of("_lockFeet").tooltip));
            EditorGUILayout.PropertyField(Of("_warpStride"), new GUIContent("Stride Warping", Of("_warpStride").tooltip));

            EditorGUILayout.Space();
            (_list ??= States()).DoLayoutList();
            if (character.Database is { } database)
                foreach (MotionState state in character.States)
                    foreach (string tag in (state.Tags ?? "").Split(','))
                        if (tag.Trim().Length > 0 && !database.HasTag(tag.Trim())) EditorGUILayout.HelpBox($"{database.name} does not contain the tag \"{tag.Trim()}\".", MessageType.Warning);

            SerializedProperty search = Of("_poseSearch");
            EditorGUILayout.Space();
            search.isExpanded = EditorGUILayout.Foldout(search.isExpanded, "Advanced", true);
            if (search.isExpanded) Advanced(search);
            serializedObject.ApplyModifiedProperties();
            if (Application.isPlaying && character.Matcher is { Clip: >= 0 }) Playing(character);
        }

        ReorderableList? _list;

        /// <summary>One line per movement state: its tags and what it disables.</summary>
        ReorderableList States()
        {
            SerializedProperty states = Of("_states");
            return new ReorderableList(serializedObject, states, true, true, true, true)
            {
                drawHeaderCallback = at => EditorGUI.LabelField(at, new GUIContent("Movement States", states.tooltip)),
                drawNoneElementCallback = at => EditorGUI.LabelField(at, "All corrections apply in every state", EditorStyles.miniLabel),
                drawElementCallback = (at, i, _, _) =>
                {
                    SerializedProperty state = states.GetArrayElementAtIndex(i);
                    float half = (at.width - 8f) * 0.5f, was = EditorGUIUtility.labelWidth;
                    void Cell(string field, string label, float width, int column)
                    {
                        SerializedProperty of = state.FindPropertyRelative(field);
                        EditorGUIUtility.labelWidth = width;
                        EditorGUI.PropertyField(new Rect(at.x + column * (half + 8f), at.y + 1f, half, EditorGUIUtility.singleLineHeight), of, new GUIContent(label, of.tooltip));
                    }
                    Cell(nameof(MotionState.Tags), "Tags", 36f, 0);
                    Cell(nameof(MotionState.Disabled), "Disabled", 56f, 1);
                    EditorGUIUtility.labelWidth = was;
                },
            };
        }

        static void Header(string title)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        }

        static void Slider(SerializedProperty value, string label, string tip, float least, float most, string unit)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            EditorGUILayout.Slider(value, least, most, new GUIContent(label, tip));
            GUILayout.Label(unit, GUILayout.Width(14f));
        }

        void Problems(MotionCharacter character)
        {
            var database = Of("_database").objectReferenceValue as MotionDatabase;
            if (database == null)
                EditorGUILayout.HelpBox("No Motion Database assigned. Create one with Assets > Create > Posefinder > Motion Source and bake it.", MessageType.Warning);
            else if (!database.IsBaked) EditorGUILayout.HelpBox($"{database.name} contains no data. Bake it from its Motion Source.", MessageType.Error);
            Animator animator = character.GetComponent<Animator>();
            if (animator.avatar == null || !animator.avatar.isHuman)
                EditorGUILayout.HelpBox("The Animator requires a Humanoid avatar. Set Animation Type to Humanoid in the Rig tab of the model's import settings.", MessageType.Error);
            if (animator.runtimeAnimatorController != null)
                EditorGUILayout.HelpBox("The Animator Controller of this Animator has no effect. Its output is overridden by Motion Character.", MessageType.Info);
            if (character.GetComponent<IMotionInput>() != null || (Application.isPlaying && character.Input is { } input && input is not TransformInput)) return;
            EditorGUILayout.HelpBox("No component implements IMotionInput. The trajectory is extrapolated from the movement of the transform. An IMotionInput component that "
                + "predicts the movement from the player input improves starts, stops and turns.", MessageType.Info);
            EditorGUILayout.PropertyField(Of("_excludedTags"), new GUIContent("Excluded Tags", Of("_excludedTags").tooltip));
        }

        void Advanced(SerializedProperty search)
        {
            using var indent = new EditorGUI.IndentLevelScope();
            EditorGUILayout.PropertyField(Of("_movement"), new GUIContent("Movement Mode", Of("_movement").tooltip));
            if (Of("_movement").enumValueIndex == (int)MovementMode.Blended) EditorGUILayout.PropertyField(Of("_blendHalfLife"), new GUIContent("Blend Half-Life", Of("_blendHalfLife").tooltip));
            EditorGUILayout.LabelField("Pose Search", EditorStyles.miniBoldLabel);
            Each(search, ("SearchInterval", "Search Interval", "Time in seconds between two pose searches."),
                ("ContinuingPoseBias", "Continuing Pose Bias", "Cost by which another frame has to be lower than the current one before the search switches to it. Higher values reduce the number of transitions."),
                ("BlendTime", "Blend Time", "Duration of the inertial blend to a new clip in seconds."),
                ("ReselectHistory", "Reselect History", "Time in seconds during which recently played frames of the current clip are not selected again."),
                ("JumpThreshold", "Pose Jump Threshold", "Frames of the current clip that are less than this time in seconds ahead are not selected."),
                ("TrajectoryTolerance", "Trajectory Tolerance", "Deviation of the desired trajectory in metres that triggers a search before the interval has elapsed."));
            if (Of("_warpStride").boolValue) EditorGUILayout.PropertyField(Of("_strideWarping"), new GUIContent("Stride Warping Limits"), true);
            if (Of("_lockFeet").boolValue) EditorGUILayout.PropertyField(Of("_footLocking"), new GUIContent("Foot Locking Limits"), true);
            EditorGUILayout.PropertyField(Of("_cullWhenInvisible"), new GUIContent("Cull When Invisible", Of("_cullWhenInvisible").tooltip));
        }

        static void Each(SerializedProperty of, params (string name, string label, string tip)[] values)
        {
            foreach ((string name, string label, string tip) in values) EditorGUILayout.PropertyField(of.FindPropertyRelative(name), new GUIContent(label, tip));
        }

        void Playing(MotionCharacter character)
        {
            Header("Runtime State");
            Matcher matcher = character.Matcher!;
            ClipRange clip = matcher.ClipRange;
            float length = (clip.End - clip.Start) / clip.FrameRate, at = (matcher.Frame - clip.Start) / clip.FrameRate;
            EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(false, 20f), at / length, $"{clip.Name}   {at:F2} / {length:F2} s");
            RootPose drawn = character.RenderedRoot, root = character.transform.ToRootPose();
            float off = new System.Numerics.Vector2(drawn.Position.X - root.Position.X, drawn.Position.Z - root.Position.Z).Length();
            EditorGUILayout.LabelField("Root Offset", $"{off:F2} m");
            if (_view == null) _view = character.GetComponent<MotionDebugView>();
            if (_view == null)
            {
                if (GUILayout.Button("Add Debug View")) _view = character.gameObject.AddComponent<MotionDebugView>();
                return;
            }
            Bars("Cost per Channel", _view.Costs());
            EditorGUILayout.LabelField("Pose Candidates", EditorStyles.miniBoldLabel);
            foreach (MotionDebugView.Candidate candidate in _view.Closest())
                EditorGUILayout.LabelField($"{candidate.Clip}, {candidate.Time:F2} s", $"Cost {candidate.Cost:F2}", EditorStyles.miniLabel);
        }

        static void Bars(string title, IReadOnlyList<(string channel, float cost)> costs)
        {
            EditorGUILayout.LabelField(title, EditorStyles.miniBoldLabel);
            float most = 0.5f;
            foreach ((_, float cost) in costs) most = Mathf.Max(most, cost);
            foreach ((string channel, float cost) in costs)
            {
                if (cost < most * 0.03f) continue;
                Rect row = EditorGUILayout.GetControlRect(false, 14f);
                GUI.Label(new Rect(row.x, row.y, 130f, row.height), channel, EditorStyles.miniLabel);
                EditorGUI.DrawRect(new Rect(row.x + 132f, row.y + 3f, (row.width - 175f) * cost / most, 8f), new Color(0.4f, 0.75f, 0.9f));
                GUI.Label(new Rect(row.xMax - 40f, row.y, 40f, row.height), cost.ToString("F1"), EditorStyles.miniLabel);
            }
        }
    }
}
