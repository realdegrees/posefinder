#nullable enable
using Posefinder.Unity;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Inspector of <see cref="MotionFlinch"/>. In play mode it can hit the character.</summary>
    [CustomEditor(typeof(MotionFlinch)), CanEditMultipleObjects]
    public sealed class MotionFlinchEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            SerializedProperty settings = serializedObject.FindProperty("_settings"), weight = serializedObject.FindProperty("_actionWeight");
            Slider("Strength", "Strength", "Distance in metres by which a hit at full speed moves the body at the point of impact.", 0f, 0.5f);
            Slider("FullSpeed", "Full Speed", "Speed in m/s at which a hit has its full strength. A faster or slower hit moves the body in proportion, up to Max Offset.", 0.5f, 50f);
            Slider("Spread", "Spread", "Distance in metres from the point of impact at which the effect is half as strong. Small values keep it local, large ones move the whole body.", 0.05f, 1.5f);
            Slider("MaxOffset", "Max Offset", "Distance in metres that several hits together approach but do not exceed.", 0f, 0.6f);
            Slider("Recovery", "Recovery", "Time in seconds after which a flinch is over.", 0.05f, 1.5f);
            EditorGUILayout.PropertyField(weight, new GUIContent("Weight in Actions", weight.tooltip));
            SerializedProperty held = serializedObject.FindProperty("_heldFollow"), action = serializedObject.FindProperty("_actionFollow");
            EditorGUILayout.PropertyField(held, new GUIContent("Held Objects Follow", held.tooltip));
            EditorGUILayout.PropertyField(action, new GUIContent("Action Hands Follow", action.tooltip));
            serializedObject.ApplyModifiedProperties();
            if (!Application.isPlaying) return;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Test Hit From", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
                foreach ((string name, Vector3 from) in new[] { ("Front", Vector3.forward), ("Left", Vector3.left), ("Right", Vector3.right), ("Behind", Vector3.back) })
                    if (GUILayout.Button(name))
                        foreach (MotionFlinch flinch in targets)
                            if (flinch.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.RightUpperArm) is { } shoulder)
                                flinch.Hit(shoulder.position + flinch.transform.rotation * from * 0.1f, flinch.transform.rotation * -from * flinch.Settings.FullSpeed);

            void Slider(string name, string label, string tip, float from, float to)
                => EditorGUILayout.Slider(settings.FindPropertyRelative(name), from, to, new GUIContent(label, tip));
        }
    }
}
