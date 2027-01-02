#nullable enable
using Posefinder.Unity;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Inspector of <see cref="MotionDebugView"/> with one switch per layer.</summary>
    [CustomEditor(typeof(MotionDebugView)), CanEditMultipleObjects]
    public sealed class MotionDebugViewEditor : UnityEditor.Editor
    {
        static readonly (string title, (MotionDebugLayers layer, string label, string tip)[] layers)[] Groups =
        {
            ("Pose Search", new[]
            {
                (MotionDebugLayers.Query, "Predicted Path", "Trajectory the pose search is queried with. Points mark the compared times, arrows the headings."),
                (MotionDebugLayers.Match, "Selected Clip", "Trajectory of the selected clip around its current frame, at the same times."),
                (MotionDebugLayers.Candidates, "Possible Clips", "Trajectories of all clips the search could select, each from its best frame. The higher the cost, the fainter the line. Requires an additional search on the main thread for every character with this layer."),
                (MotionDebugLayers.Transitions, "Transitions", "Marks on the path where the playback changed to another clip or frame."),
                (MotionDebugLayers.PoseFeatures, "Pose Features", "Positions and velocities of the compared bones in the selected frame."),
            }),
            ("Character", new[]
            {
                (MotionDebugLayers.Desired, "Desired Velocity", "Velocity the player asks for."),
                (MotionDebugLayers.Root, "Root", "The rendered root on the ground, with a line to the simulated root."),
                (MotionDebugLayers.Velocity, "Velocity", "Current velocity."),
                (MotionDebugLayers.History, "Path History", "Path of the last 1.5 seconds."),
                (MotionDebugLayers.LayerWeights, "Layer Weights", "Body colored by the weight of layered clips."),
                (MotionDebugLayers.Modules, "Modules", "Output of the modules."),
            }),
            ("Text", new[]
            {
                (MotionDebugLayers.Status, "Status", "Current clip, its tags and its cost in one line."),
                (MotionDebugLayers.Legend, "Legend", "Names of the colors."),
                (MotionDebugLayers.Panel, "Panel", "Playback, layer weights, closest candidates and cost per channel."),
            }),
        };

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            SerializedProperty layers = serializedObject.FindProperty("_layers");
            foreach ((string title, (MotionDebugLayers layer, string label, string tip)[] rows) in Groups)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
                foreach ((MotionDebugLayers layer, string label, string tip) in rows) Switch(layers, (int)layer, label, tip);
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Display", EditorStyles.boldLabel);
            foreach (string name in new[] { "_trajectoryTime", "_arrowScale", "_matchSmoothing" }) EditorGUILayout.PropertyField(serializedObject.FindProperty(name));
            serializedObject.ApplyModifiedProperties();
        }

        static void Switch(SerializedProperty layers, int layer, string label, string tip)
        {
            Rect row = EditorGUILayout.GetControlRect();
            EditorGUI.showMixedValue = layers.hasMultipleDifferentValues;
            EditorGUI.BeginChangeCheck();
            bool on = EditorGUI.Toggle(row, new GUIContent(label, tip), (layers.intValue & layer) != 0);
            if (EditorGUI.EndChangeCheck()) layers.intValue = on ? layers.intValue | layer : layers.intValue & ~layer;
            EditorGUI.showMixedValue = false;
            float x = row.x + EditorGUIUtility.labelWidth + 24f;
            foreach ((MotionDebugLayers of, _, Color color) in MotionDebugView.Colors)
            {
                if ((int)of != layer) continue;
                EditorGUI.DrawRect(new Rect(x, row.center.y - 1.5f, 16f, 3f), color);
                x += 22f;
            }
        }
    }
}
