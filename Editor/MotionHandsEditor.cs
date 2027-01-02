#nullable enable
using Posefinder.Unity;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Inspector of <see cref="MotionHands"/>: how an object is held under the base pose and under an aimed pose.</summary>
    [CustomEditor(typeof(MotionHands))]
    public sealed class MotionHandsEditor : UnityEditor.Editor
    {
        public override bool RequiresConstantRepaint() => Application.isPlaying;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            Style("_carry", "Base Pose");
            Style("_aim", "Aimed Pose");
            serializedObject.ApplyModifiedProperties();
            if (!Application.isPlaying) return;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Runtime State", EditorStyles.boldLabel);
            Transform? held = ((MotionHands)target).Held;
            EditorGUILayout.LabelField("Held Object", held != null ? held.name : "None");
        }

        void Style(string name, string title)
        {
            SerializedProperty style = serializedObject.FindProperty(name), anchor = style.FindPropertyRelative("Anchor");
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(new GUIContent(title, serializedObject.FindProperty(name).tooltip), EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(anchor, new GUIContent("Anchor", "What the object keeps its place to. Pose follows every movement of the clip, Body only the character, Shoulders the torso, Aim the aim direction."));
            using (new EditorGUI.DisabledScope(anchor.enumValueIndex == (int)HoldAnchor.Pose))
                EditorGUILayout.Slider(style.FindPropertyRelative("Steadiness"), 0f, 1f, new GUIContent("Steadiness", "Share of the hand movement relative to the anchor that is removed, for example steps and breathing."));
            EditorGUILayout.Slider(style.FindPropertyRelative("Firmness"), 0f, 1f, new GUIContent("Firmness", "How firmly the object is held. 1 suppresses the effect of its weight."));
        }
    }
}
