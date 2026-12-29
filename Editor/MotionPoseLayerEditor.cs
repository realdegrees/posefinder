#nullable enable
using Posefinder.Unity;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Inspector of <see cref="MotionPoseLayer"/>. In Play Mode it also shows which clip controls the upper and the lower body.</summary>
    [CustomEditor(typeof(MotionPoseLayer))]
    public sealed class MotionPoseLayerEditor : UnityEditor.Editor
    {
        public override bool RequiresConstantRepaint() => Application.isPlaying;

        SerializedProperty Of(string name) => serializedObject.FindProperty(name);

        void Field(string name, string label) => EditorGUILayout.PropertyField(Of(name), new GUIContent(label, Of(name).tooltip));

        static void Header(string title)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        }

        public override void OnInspectorGUI()
        {
            var layer = (MotionPoseLayer)target;
            serializedObject.Update();
            EditorGUILayout.LabelField("Base Pose", EditorStyles.boldLabel);
            Pose("_standing", "Standing");
            Pose("_moving", "Moving");
            Pose("_crouched", "Crouched");
            Field("_mask", "Avatar Mask");

            Header("Locomotion Influence");
            Field("_locomotionWeight", "Base Pose");
            Field("_aimLocomotionWeight", "Aim Pose");

            Header("Action Blending");
            SerializedProperty blend = Of("_actionBlend");
            foreach ((string name, string label) in new[] { ("TorsoRotation", "Torso Rotation"), ("TorsoLean", "Torso Lean"), ("PelvisHeight", "Pelvis Height"), ("ArmSwing", "Arm Swing"), ("Stabilization", "Hand Stabilization"),
                ("Release", "Release"), ("ReleaseTime", "Release Time") })
                EditorGUILayout.PropertyField(blend.FindPropertyRelative(name), new GUIContent(label, blend.FindPropertyRelative(name).tooltip));

            SerializedProperty twist = Of("_hipTwist");
            EditorGUILayout.Space();
            twist.isExpanded = EditorGUILayout.Foldout(twist.isExpanded, "Advanced", true);
            if (twist.isExpanded)
            {
                using var indent = new EditorGUI.IndentLevelScope();
                Value(twist, "MaxAngle", "Max Torso Twist", "Maximum angle in degrees between the chest and the pelvis. Beyond it the pelvis is rotated along.");
                Value(twist, "StepAngle", "Step Angle", "Angle in degrees by which the aim direction may change while standing before the character turns in place.");
                Value(twist, "HalfLife", "Pelvis Half-Life", "Time in seconds in which the pelvis covers half of a rotation.");
                Field("_spineWeights", "Spine Weights");
            }
            serializedObject.ApplyModifiedProperties();
            if (Application.isPlaying) Playing(layer);
        }

        static readonly (string field, string name, string tip)[] Parts =
        {
            ("LeftArm", "L", "Weight of the clip on the left arm. 0 leaves the arm to the locomotion."),
            ("RightArm", "R", "Weight of the clip on the right arm. 0 leaves the arm to the locomotion."),
            ("LeftHand", "L", "Weight of the clip on the fingers of the left hand."),
            ("RightHand", "R", "Weight of the clip on the fingers of the right hand."),
            ("Torso", "", "Weight of the clip on the rotation of the torso."),
            ("Head", "", "Weight of the clip on the rotation of the head."),
        };

        /// <summary>The clip and its weight on each part of the body.</summary>
        void Pose(string name, string label)
        {
            SerializedProperty hold = Of(name);
            EditorGUILayout.PropertyField(hold.FindPropertyRelative("Clip"), new GUIContent(label, hold.tooltip));
            if (hold.FindPropertyRelative("Clip").objectReferenceValue == null) return;
            Rect line = EditorGUI.IndentedRect(EditorGUILayout.GetControlRect());
            line.xMin += 14f;
            float was = EditorGUIUtility.labelWidth, wide = (line.width - 12f) / 6f;
            int indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            for (int i = 0; i < Parts.Length; i++)
            {
                (string field, string side, string tip) = Parts[i];
                string of = i switch { 0 => "Arms L", 2 => "Hands L", 4 => "Torso", 5 => "Head", _ => side };
                SerializedProperty part = hold.FindPropertyRelative(field);
                // The left fields carry the label of the pair and are wider.
                float from = i switch { 0 => 0f, 1 => 1.3f, 2 => 2f, 3 => 3.4f, 4 => 4.1f, _ => 5.1f }, to = i switch { 0 => 1.3f, 1 => 2f, 2 => 3.4f, 3 => 4.1f, 4 => 5.1f, _ => 6f };
                var at = new Rect(line.x + from * wide, line.y, (to - from) * wide - 4f + (i == 5 ? 12f : 0f), line.height);
                EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(new GUIContent(of)).x + 4f;
                EditorGUI.BeginChangeCheck();
                EditorGUI.showMixedValue = part.hasMultipleDifferentValues;
                float now = EditorGUI.FloatField(at, new GUIContent(of, tip), part.floatValue);
                EditorGUI.showMixedValue = false;
                if (EditorGUI.EndChangeCheck()) part.floatValue = Mathf.Clamp01(now);
            }
            EditorGUIUtility.labelWidth = was;
            EditorGUI.indentLevel = indent;
            EditorGUILayout.Space(3f);
        }

        static void Value(SerializedProperty of, string name, string label, string tip)
            => EditorGUILayout.PropertyField(of.FindPropertyRelative(name), new GUIContent(label, tip));

        static void Playing(MotionPoseLayer layer)
        {
            Header("Runtime State");
            EditorGUILayout.LabelField("Upper Body", layer.CurrentClip != null ? layer.CurrentClip.name : "Pose search");
            EditorGUILayout.LabelField("Lower Body", layer.IsFullBody ? layer.ActiveClip!.name : "Pose search");
        }
    }
}
