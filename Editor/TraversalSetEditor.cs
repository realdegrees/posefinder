#nullable enable
using System;
using System.Collections.Generic;
using Posefinder.Unity;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Inspector of <see cref="TraversalSet"/>: the list of moves with their obstacle sizes and clips, and a preview of the selection.</summary>
    [CustomEditor(typeof(TraversalSet))]
    public sealed class TraversalSetEditor : UnityEditor.Editor
    {
        static float _height = 1f, _depth = 0.3f, _speed = 4f;
        static readonly string[] Kinds = { "Over the obstacle", "Onto the obstacle" };
        string _said = "";
        string[] _clips = Array.Empty<string>();
        MotionDatabase? _of;

        public override void OnInspectorGUI()
        {
            var climbs = (TraversalSet)target;
            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_database"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_repetitionCost"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_pace"));
            serializedObject.ApplyModifiedProperties();
            if (climbs.Database is not { IsBaked: true } database)
            {
                EditorGUILayout.HelpBox("Assign the Motion Database of the character.", MessageType.Info);
                return;
            }
            Names(database);
            Database data = database.Data.Database;

            EditorGUILayout.Space();
            SerializedProperty moves = serializedObject.FindProperty("_moves");
            for (int i = 0; i < moves.arraySize; i++)
                if (Move(climbs, data, moves, i)) break;
            serializedObject.ApplyModifiedProperties();

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Add Move")) Change(climbs, "Add Traversal Move", () => climbs.Moves.Add(new TraversalMove()));
                if (climbs.Moves.Count == 0 && SampleSetup.HasClimbs(database) && GUILayout.Button("Add Game Animation Sample Moves"))
                {
                    Change(climbs, "Add Sample Traversal Moves", () => climbs.Moves.AddRange(SampleSetup.Climbs(database)));
                    Measure(climbs, database, All(climbs));
                }
            }
            if (_said.Length > 0) EditorGUILayout.HelpBox(_said, MessageType.Warning);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Selection Preview", EditorStyles.boldLabel);
            _height = EditorGUILayout.Slider("Obstacle Height", _height, 0.1f, 4f);
            _depth = EditorGUILayout.Slider("Obstacle Depth", _depth, 0f, 3f);
            _speed = EditorGUILayout.Slider("Approach Speed", _speed, 0f, 8f);
            _free = (Hands)EditorGUILayout.EnumFlagsField("Free Hands", _free);
            EditorGUILayout.LabelField("Selected Move", Tried(climbs), EditorStyles.boldLabel);
        }

        static Hands _free = Hands.Both;

        static string Tried(TraversalSet climbs)
        {
            try
            {
                return climbs.Pick(_height, _depth, _speed, _free) is { } move ? move.name : "None";
            }
            catch (ArgumentException)
            {
                return "None, a move is invalid";
            }
        }

        /// <returns>True if the list was changed and has to be redrawn.</returns>
        bool Move(TraversalSet climbs, Database data, SerializedProperty moves, int i)
        {
            SerializedProperty move = moves.GetArrayElementAtIndex(i);
            SerializedProperty Of(string name) => move.FindPropertyRelative(name);
            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            using (new EditorGUILayout.HorizontalScope())
            {
                Of("enabled").boolValue = EditorGUILayout.Toggle(Of("enabled").boolValue, GUILayout.Width(16f));
                GUILayout.Space(12f);
                using (new EditorGUI.DisabledScope(!Of("enabled").boolValue)) move.isExpanded = EditorGUILayout.Foldout(move.isExpanded, Of("name").stringValue, true);
                GUILayout.FlexibleSpace();
                GUILayout.Label($"{Of("minHeight").floatValue:0.##} to {Of("maxHeight").floatValue:0.##} m high", EditorStyles.miniLabel);
            }
            string wrong = "";
            foreach (TraversalClip clip in climbs.Moves[i].clips) if (wrong.Length == 0) wrong = TraversalPlanner.Wrong(data, climbs.Moves[i], clip);
            if (wrong.Length > 0 && Of("enabled").boolValue) EditorGUILayout.HelpBox(wrong, MessageType.Error);
            if (!move.isExpanded) return false;

            using var indent = new EditorGUI.IndentLevelScope();
            EditorGUILayout.PropertyField(Of("name"));
            Of("kind").enumValueIndex = EditorGUILayout.Popup(new GUIContent("Type", "Whether the character lands behind the obstacle or stays on top of it."), Of("kind").enumValueIndex, Array.ConvertAll(Kinds, kind => new GUIContent(kind)));
            Range("Obstacle Height", "Range of obstacle heights in metres this move is used for.", Of("minHeight"), Of("maxHeight"));
            Range("Obstacle Depth", "Range of obstacle depths in metres this move is used for.", Of("minDepth"), Of("maxDepth"));
            EditorGUILayout.PropertyField(Of("speed"), new GUIContent("Approach Speed", "Speed in metres per second the clips were captured at. If several moves suit an obstacle, the one closest to the speed of the character is selected."));

            SerializedProperty clips = Of("clips");
            for (int c = 0; c < clips.arraySize; c++)
                if (Clip(clips, c)) return true;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(16f);
                if (GUILayout.Button("Add Clip")) clips.arraySize++;
                using (new EditorGUI.DisabledScope(clips.arraySize == 0))
                    if (GUILayout.Button(new GUIContent("Measure Clips", "Detects the obstacle position and the contact times from the clips.")))
                    {
                        serializedObject.ApplyModifiedProperties();
                        Measure(climbs, climbs.Database!, climbs.Moves[i].clips);
                        return true;
                    }
                if (GUILayout.Button("Remove Move"))
                {
                    moves.DeleteArrayElementAtIndex(i);
                    return true;
                }
            }
            return false;
        }

        bool Clip(SerializedProperty clips, int c)
        {
            SerializedProperty clip = clips.GetArrayElementAtIndex(c), name = clip.FindPropertyRelative("clip");
            using (new EditorGUILayout.HorizontalScope())
            {
                clip.isExpanded = EditorGUI.Foldout(GUILayoutUtility.GetRect(28f, 18f, GUILayout.Width(28f)), clip.isExpanded, "", true);
                int at = Array.IndexOf(_clips, name.stringValue), now = EditorGUILayout.Popup(at, _clips);
                if (now != at) name.stringValue = _clips[now];
                if (GUILayout.Button("Remove", GUILayout.Width(64f)))
                {
                    clips.DeleteArrayElementAtIndex(c);
                    return true;
                }
            }
            if (!clip.isExpanded) return false;
            using var indent = new EditorGUI.IndentLevelScope();
            void Field(string field, string label, string tip) => EditorGUILayout.PropertyField(clip.FindPropertyRelative(field), new GUIContent(label, tip));
            Field("distance", "Obstacle Distance", "Distance in metres from the start of the clip to the front of the obstacle.");
            Field("top", "Obstacle Height", "Height of the captured obstacle in metres.");
            Field("hands", "Hands", "Hands that touch the obstacle. The move is only used if they are free.");
            Field("motion", "Motion", "Clips with the same entry show the same motion, for example with the other foot leading, and do not count as a change from each other. Empty: the clip is a motion of its own.");
            Field("takeoff", "Takeoff", "Time in seconds at which the last foot leaves the ground.");
            Field("contact", "Hand Contact", "Time in seconds at which a hand reaches the edge.");
            Field("release", "Hand Release", "Time in seconds at which the last hand leaves the edge.");
            Field("landing", "Landing", "Time in seconds at which a foot reaches the ground.");
            return false;
        }

        static void Range(string label, string tip, SerializedProperty from, SerializedProperty to)
        {
            Rect line = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), new GUIContent(label, tip));
            int indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            float half = (line.width - 22f) * 0.5f;
            from.floatValue = EditorGUI.FloatField(new Rect(line.x, line.y, half, line.height), from.floatValue);
            EditorGUI.LabelField(new Rect(line.x + half + 4f, line.y, 18f, line.height), "to");
            to.floatValue = EditorGUI.FloatField(new Rect(line.x + half + 22f, line.y, half, line.height), to.floatValue);
            EditorGUI.indentLevel = indent;
        }

        void Names(MotionDatabase database)
        {
            if (_of == database) return;
            _of = database;
            IReadOnlyList<ClipRange> clips = database.Data.Database.Clips;
            _clips = new string[clips.Count];
            for (int i = 0; i < _clips.Length; i++) _clips[i] = clips[i].Name;
        }

        static List<TraversalClip> All(TraversalSet climbs)
        {
            var all = new List<TraversalClip>();
            foreach (TraversalMove move in climbs.Moves) all.AddRange(move.clips);
            return all;
        }

        void Measure(TraversalSet climbs, MotionDatabase database, IReadOnlyList<TraversalClip> clips)
        {
            MotionSource? source = TraversalReader.SourceOf(database);
            if (source == null) _said = "The clips cannot be measured: the Motion Source of this database is not in the project.";
            else Change(climbs, "Measure Traversal Clips", () => _said = TraversalReader.Measure(source, clips));
        }

        void Change(TraversalSet climbs, string what, Action change)
        {
            serializedObject.ApplyModifiedProperties();
            Undo.RecordObject(climbs, what);
            change();
            climbs.Changed();
            EditorUtility.SetDirty(climbs);
            serializedObject.Update();
        }
    }
}
