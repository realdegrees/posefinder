#nullable enable
using Posefinder.Unity;
using UnityEditor;
using UnityEditorInternal;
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
            _poses ??= Poses();
            _poses.DoLayoutList();
            Unknown(layer);

            Header("Locomotion Influence");
            Field("_locomotionWeight", "Base Pose");
            Field("_aimLocomotionWeight", "Aim Pose");

            Header("Locomotion During Actions");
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
                Field("_baseMask", "Default Base Mask");
                Field("_playMask", "Default Play Mask");
            }
            serializedObject.ApplyModifiedProperties();
            if (Application.isPlaying) Playing(layer);
        }

        /// <summary>Reports tags that the database of the character does not contain.</summary>
        static void Unknown(MotionPoseLayer layer)
        {
            MotionDatabase? database = layer.TryGetComponent(out MotionCharacter character) ? character.Database : null;
            if (database == null) return;
            foreach (BasePose pose in layer.BasePoses)
                foreach (string tag in (pose.Tags ?? "").Split(','))
                    if (tag.Trim().Length > 0 && !database.HasTag(tag.Trim())) EditorGUILayout.HelpBox($"{database.name} does not contain the tag \"{tag.Trim()}\".", MessageType.Warning);
        }

        ReorderableList? _poses;

        /// <summary>The list of base poses, two lines per entry: clip and mask, and the conditions.</summary>
        ReorderableList Poses()
        {
            SerializedProperty poses = Of("_basePoses");
            float line = EditorGUIUtility.singleLineHeight, gap = EditorGUIUtility.standardVerticalSpacing;
            return new ReorderableList(serializedObject, poses, true, true, true, true)
            {
                elementHeight = 2f * line + gap + 8f,
                drawHeaderCallback = at => EditorGUI.LabelField(at, new GUIContent("Base Poses", poses.tooltip)),
                drawElementCallback = (at, i, _, _) =>
                {
                    SerializedProperty pose = poses.GetArrayElementAtIndex(i);
                    float half = (at.width - 8f) * 0.5f, was = EditorGUIUtility.labelWidth;
                    void Cell(string field, string label, int column, int row)
                    {
                        SerializedProperty of = pose.FindPropertyRelative(field);
                        EditorGUIUtility.labelWidth = column == 0 ? 72f : 40f;
                        EditorGUI.PropertyField(new Rect(at.x + column * (half + 8f), at.y + 4f + row * (line + gap), half, line), of, new GUIContent(label, of.tooltip));
                    }
                    Cell(nameof(BasePose.Clip), "Clip", 0, 0);
                    Cell(nameof(BasePose.Mask), "Mask", 1, 0);
                    Cell(nameof(BasePose.MinSpeed), "Min Speed", 0, 1);
                    Cell(nameof(BasePose.Tags), "Tags", 1, 1);
                    EditorGUIUtility.labelWidth = was;
                },
            };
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
