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

            Header("Aiming");
            Field("_aimHalfLife", "Aim Half-Life");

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
                Value(twist, "HalfLife", "Pelvis Half-Life", "Time in seconds in which the pelvis covers half of a rotation that no clip carries out.");
                Value(twist, "Anticipation", "Turn: Anticipation", "Time in seconds by which the rotation of the aim direction is extrapolated to select a turn in place.");
                Value(twist, "MaxAnticipation", "Turn: Max Anticipation", "Maximum extrapolated rotation in degrees.");
                Value(twist, "MinTurnScale", "Turn: Min Scale", "Lower limit of the factor by which the rotation of a turn in place is scaled to end at the aim direction.");
                Value(twist, "MaxTurnScale", "Turn: Max Scale", "Upper limit of the factor by which the rotation of a turn in place is scaled to end at the aim direction.");
                Field("_noHipTwistTags", "No Hip Twist Tags");
                Value(twist, "WalkSpeed", "Twist: Walk Speed", "Speed in metres per second above which an aiming character counts as walking and turns to the stance of its clip.");
                Value(twist, "StandSpeed", "Twist: Stand Speed", "Speed in metres per second below which an aiming character counts as standing.");
                Field("_moveSpeed", "Move Speed");
                Field("_standSpeed", "Stand Speed");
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
            var named = new System.Collections.Generic.List<string> { layer.NoHipTwistTags };
            foreach (BasePose pose in layer.BasePoses) named.Add(pose.Tags);
            foreach (string tags in named)
                foreach (string tag in (tags ?? "").Split(','))
                    if (tag.Trim().Length > 0 && !database.HasTag(tag.Trim())) EditorGUILayout.HelpBox($"{database.name} does not contain the tag \"{tag.Trim()}\".", MessageType.Warning);
        }

        ReorderableList? _poses;

        /// <summary>The list of base poses, four lines per entry: clip and mask, the conditions, and the hold.</summary>
        ReorderableList Poses()
        {
            SerializedProperty poses = Of("_basePoses");
            float line = EditorGUIUtility.singleLineHeight, gap = EditorGUIUtility.standardVerticalSpacing;
            return new ReorderableList(serializedObject, poses, true, true, true, true)
            {
                elementHeight = 4f * line + 3f * gap + 8f,
                drawHeaderCallback = at => EditorGUI.LabelField(at, new GUIContent("Base Poses", poses.tooltip)),
                // A new entry copies the last one. Unity fills the first entry of an empty list with zeros.
                onAddCallback = _ =>
                {
                    if (poses.arraySize++ == 0) poses.GetArrayElementAtIndex(0).FindPropertyRelative(nameof(BasePose.HandMotion)).floatValue = 1f;
                },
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
                    void Line(string field, string label, int row)
                    {
                        SerializedProperty of = pose.FindPropertyRelative(field);
                        EditorGUIUtility.labelWidth = 72f;
                        EditorGUI.PropertyField(new Rect(at.x, at.y + 4f + row * (line + gap), at.width, line), of, new GUIContent(label, of.tooltip));
                    }
                    Cell(nameof(BasePose.Clip), "Clip", 0, 0);
                    Cell(nameof(BasePose.Mask), "Mask", 1, 0);
                    Cell(nameof(BasePose.MinSpeed), "Min Speed", 0, 1);
                    Cell(nameof(BasePose.Tags), "Tags", 1, 1);
                    Line(nameof(BasePose.Steadiness), "Steadiness", 2);
                    Rect kept = new(at.x, at.y + 4f + 3f * (line + gap), 72f + line, line);
                    EditorGUIUtility.labelWidth = 72f;
                    SerializedProperty keeps = pose.FindPropertyRelative(nameof(BasePose.KeepHandAngle)), motion = pose.FindPropertyRelative(nameof(BasePose.HandMotion));
                    EditorGUI.PropertyField(kept, keeps, new GUIContent("Keep Hands", keeps.tooltip));
                    using (new EditorGUI.DisabledScope(!keeps.boolValue))
                    {
                        EditorGUIUtility.labelWidth = 84f;
                        EditorGUI.PropertyField(new Rect(kept.xMax + 8f, kept.y, at.width - kept.width - 8f, line), motion, new GUIContent("Hand Motion", motion.tooltip));
                    }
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
