#nullable enable
using Posefinder.Unity;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Inspector of <see cref="MotionHeadLook"/>.</summary>
    [CustomEditor(typeof(MotionHeadLook)), CanEditMultipleObjects]
    public sealed class MotionHeadLookEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            foreach ((string name, string label) in new[] { ("_weight", "Weight"), ("_actionWeight", "Weight in Actions"), ("_aimWeight", "Aim Direction") })
                EditorGUILayout.PropertyField(serializedObject.FindProperty(name), new GUIContent(label, serializedObject.FindProperty(name).tooltip));
            SerializedProperty settings = serializedObject.FindProperty("_settings");
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Limits", EditorStyles.boldLabel);
            Slider("MaxYaw", "Max Yaw", "Maximum angle to the side in degrees. Targets beyond it are followed up to this angle.", 0f, 90f);
            Slider("MaxPitch", "Max Pitch", "Maximum angle up and down in degrees.", 0f, 80f);
            Slider("ReleaseAngle", "Release Angle", "Angle to the side in degrees beyond which the target is released.", 20f, 180f);
            Slider("HalfLife", "Half-Life", "Time in seconds in which half of a rotation is covered.", 0f, 0.5f);
            Slider("NeckShare", "Neck Share", "Share of the neck in the rotation.", 0f, 1f);
            serializedObject.ApplyModifiedProperties();

            void Slider(string name, string label, string tip, float from, float to)
                => EditorGUILayout.Slider(settings.FindPropertyRelative(name), from, to, new GUIContent(label, tip));
        }
    }
}
