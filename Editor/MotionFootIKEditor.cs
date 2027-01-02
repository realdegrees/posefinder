#nullable enable
using Posefinder.Unity;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Inspector of <see cref="MotionFootIK"/>.</summary>
    [CustomEditor(typeof(MotionFootIK)), CanEditMultipleObjects]
    public sealed class MotionFootIKEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            SerializedProperty settings = serializedObject.FindProperty("_settings");
            Field("_groundLayers", "Ground Layers");
            Field("_weight", "Weight");
            Slider("MaxDrop", "Max Pelvis Drop", "Distance in metres by which the pelvis is lowered at most. It is lowered as far as the lower standing foot needs. Ground farther below is ignored.", 0f, 1f);
            Slider("MaxRaise", "Max Foot Offset", "Distance in metres by which a foot is moved up or down at most. Use a little more than the step height of the controller.", 0f, 1f);
            Slider("PelvisHalfLife", "Pelvis Half-Life", "Time in seconds in which the pelvis covers half of the distance to its new height.", 0f, 0.5f);
            Field("_maxSlope", "Max Slope");
            Field("_stepSmoothing", "Step Smoothing");
            Field("_stepDistance", "Step Distance");
            Field("_maxStepTime", "Max Step Time");
            Field("_stairLag", "Stair Lag");
            Field("_stairStepLength", "Stair Step Length");
            Field("_excludedTags", "Excluded Tags");
            settings.isExpanded = EditorGUILayout.Foldout(settings.isExpanded, "Advanced", true);
            if (settings.isExpanded)
            {
                Slider("MinLegLength", "Min Leg Length", "Shortest distance between hip and ankle as a share of the length of the leg. On a high step the foot stays below it, in the ground. Clips that bend the leg farther are not changed. 0 disables the limit.", 0f, 0.6f);
                Slider("MaxLegLength", "Max Leg Length", "Distance between hip and ankle as a share of the length of the leg up to which the lower leg is stretched on the way down stairs, before the pelvis is lowered. 0 lowers the pelvis by the whole depth.", 0f, 1f);
                Slider("PelvisLead", "Pelvis Lead", "Time in seconds before a foot lands on a flight of stairs at which the pelvis begins to be lowered for it. Only on the way down.", 0f, 0.5f);
                Slider("BlendIn", "Blend In", "Time in seconds in which the effect begins. At a jump it also ends in this time.", 0f, 1f);
                Slider("BlendOut", "Blend Out", "Time in seconds in which the effect ends.", 0f, 1f);
                Slider("FallTime", "Fall Time", "Time in seconds with which a foot follows ground that falls away under it.", 0f, 0.3f);
                Slider("ContactHeight", "Contact Height", "Height in metres above its place on the ground up to which a foot counts as standing.", 0f, 0.2f);
                Slider("ContactFade", "Contact Fade", "Distance in metres above the contact height over which a foot stops counting as standing.", 0f, 0.3f);
            }
            serializedObject.ApplyModifiedProperties();
            if (Application.isPlaying && targets.Length == 1) EditorGUILayout.LabelField("Pelvis", $"{-((MotionFootIK)target).PelvisDrop * 100f:F0} cm");

            void Field(string name, string label)
            {
                SerializedProperty field = serializedObject.FindProperty(name);
                EditorGUILayout.PropertyField(field, new GUIContent(label, field.tooltip));
            }
            void Slider(string name, string label, string tip, float from, float to)
                => EditorGUILayout.Slider(settings.FindPropertyRelative(name), from, to, new GUIContent(label, tip));
        }

        public override bool RequiresConstantRepaint() => Application.isPlaying;
    }
}
