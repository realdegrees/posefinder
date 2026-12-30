#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Posefinder.Unity;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Inspector of <see cref="PoseMask"/>: a weight for each body part, which can be expanded into its bones, and for other transforms.</summary>
    [CustomEditor(typeof(PoseMask)), CanEditMultipleObjects]
    public sealed class PoseMaskEditor : UnityEditor.Editor
    {
        static readonly (AvatarMaskBodyPart part, string name)[] Parts =
        {
            (AvatarMaskBodyPart.Head, "Head"), (AvatarMaskBodyPart.Body, "Torso"), (AvatarMaskBodyPart.LeftArm, "Left Arm"), (AvatarMaskBodyPart.RightArm, "Right Arm"),
            (AvatarMaskBodyPart.LeftFingers, "Left Fingers"), (AvatarMaskBodyPart.RightFingers, "Right Fingers"), (AvatarMaskBodyPart.Root, "Pelvis"),
            (AvatarMaskBodyPart.LeftLeg, "Left Leg"), (AvatarMaskBodyPart.RightLeg, "Right Leg"),
        };
        static readonly HashSet<AvatarMaskBodyPart> Open = new();

        public override void OnInspectorGUI()
        {
            string path = AssetDatabase.GetAssetPath(target);
            if (path.StartsWith("Packages/", StringComparison.Ordinal))
            {
                bool was = GUI.enabled;
                GUI.enabled = true;
                EditorGUILayout.HelpBox("This mask is part of a package. Create a copy to change its weights.", MessageType.Info);
                if (GUILayout.Button("Create Copy...")) Selection.activeObject = Copy((PoseMask)target) ?? target;
                GUI.enabled = was;
            }
            serializedObject.Update();
            EditorGUILayout.LabelField("Weight of the Clip", EditorStyles.boldLabel);
            SerializedProperty bones = serializedObject.FindProperty("_bones");
            foreach ((AvatarMaskBodyPart part, string name) in Parts) Part(bones, part, name);

            EditorGUILayout.Space();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_transforms"), new GUIContent("Other Transforms",
                "Transforms outside the Humanoid skeleton that the clip animates, for example attachment points. Each is identified by its name or its path below the character."));
            serializedObject.ApplyModifiedProperties();

            EditorGUILayout.Space();
            var from = (AvatarMask?)EditorGUILayout.ObjectField(new GUIContent("Import Avatar Mask", "Replaces all weights: 1 for the active parts and transforms of the Avatar Mask, 0 for all others."), null, typeof(AvatarMask), false);
            if (from == null) return;
            foreach (UnityEngine.Object each in targets)
            {
                Undo.RecordObject(each, "Import Avatar Mask");
                ((PoseMask)each).Set(from);
                EditorUtility.SetDirty(each);
            }
        }

        static void Part(SerializedProperty bones, AvatarMaskBodyPart part, string name)
        {
            var of = new List<SerializedProperty>();
            var named = new List<HumanBodyBones>();
            for (var bone = HumanBodyBones.Hips; bone < HumanBodyBones.LastBone; bone++)
                if (PoseMask.PartOf(bone) == part)
                {
                    of.Add(bones.GetArrayElementAtIndex((int)bone));
                    named.Add(bone);
                }
            bool mixed = false;
            float sum = 0f;
            foreach (SerializedProperty each in of)
            {
                sum += each.floatValue;
                mixed |= each.hasMultipleDifferentValues || !Mathf.Approximately(each.floatValue, of[0].floatValue);
            }

            // The spine is rotated as a whole, and the pelvis is a single bone.
            bool splits = part is not (AvatarMaskBodyPart.Body or AvatarMaskBodyPart.Root), open = splits && Open.Contains(part);
            Rect line = EditorGUILayout.GetControlRect(), label = line;
            label.width = EditorGUIUtility.labelWidth;
            if (splits)
            {
                bool now = EditorGUI.Foldout(label, open, name, true);
                if (now != open && now) Open.Add(part);
                else if (now != open) Open.Remove(part);
                open = now;
            }
            else EditorGUI.LabelField(label, name);
            line.xMin += EditorGUIUtility.labelWidth + 2f;
            EditorGUI.showMixedValue = mixed;
            EditorGUI.BeginChangeCheck();
            float weight = EditorGUI.Slider(line, sum / of.Count, 0f, 1f);
            if (EditorGUI.EndChangeCheck())
                foreach (SerializedProperty each in of) each.floatValue = weight;
            EditorGUI.showMixedValue = false;
            if (!open) return;
            using var indent = new EditorGUI.IndentLevelScope(2);
            for (int i = 0; i < of.Count; i++)
                EditorGUILayout.Slider(of[i], 0f, 1f, ObjectNames.NicifyVariableName(named[i].ToString()));
        }

        /// <summary>Saves a copy of a mask in the project. Null if the dialog was cancelled.</summary>
        internal static PoseMask? Copy(PoseMask? from)
        {
            string path = EditorUtility.SaveFilePanelInProject("Pose Mask", from != null ? from.name + " Copy" : "Pose Mask", "asset", "Location of the new Pose Mask.");
            if (path.Length == 0) return null;
            PoseMask made = from != null ? Instantiate(from) : CreateInstance<PoseMask>();
            made.name = Path.GetFileNameWithoutExtension(path);
            AssetDatabase.CreateAsset(made, path);
            return made;
        }
    }

    /// <summary>Object field for a <see cref="PoseMask"/> with a menu of all masks in the project and its packages.</summary>
    [CustomPropertyDrawer(typeof(PoseMask))]
    public sealed class PoseMaskDrawer : PropertyDrawer
    {
        public override void OnGUI(Rect at, SerializedProperty property, GUIContent label)
        {
            const float Wide = 20f;
            var menu = new Rect(at.xMax - Wide, at.y, Wide, at.height);
            at.width -= Wide + 2f;
            EditorGUI.ObjectField(at, property, typeof(PoseMask), label);
            if (!EditorGUI.DropdownButton(menu, new GUIContent("", "Select a mask, or create one"), FocusType.Passive)) return;
            SerializedObject of = property.serializedObject;
            string path = property.propertyPath;
            void Assign(PoseMask? mask)
            {
                of.Update();
                of.FindProperty(path).objectReferenceValue = mask;
                of.ApplyModifiedProperties();
            }
            var now = property.objectReferenceValue as PoseMask;
            var items = new GenericMenu();
            foreach (bool own in new[] { true, false })
            {
                foreach (string guid in AssetDatabase.FindAssets("t:" + nameof(PoseMask)))
                {
                    string file = AssetDatabase.GUIDToAssetPath(guid);
                    if (file.StartsWith("Assets/", StringComparison.Ordinal) != own) continue;
                    var mask = AssetDatabase.LoadAssetAtPath<PoseMask>(file);
                    items.AddItem(new GUIContent(mask.name), mask == now, () => Assign(mask));
                }
                items.AddSeparator("");
            }
            items.AddItem(new GUIContent("None"), now == null, () => Assign(null));
            items.AddSeparator("");
            items.AddItem(new GUIContent("New..."), false, () => { if (PoseMaskEditor.Copy(null) is { } made) Assign(made); });
            if (now != null) items.AddItem(new GUIContent("Copy and Assign..."), false, () => { if (PoseMaskEditor.Copy(now) is { } made) Assign(made); });
            else items.AddDisabledItem(new GUIContent("Copy and Assign..."));
            items.DropDown(menu);
        }
    }
}
