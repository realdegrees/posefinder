#nullable enable
using System.Collections.Generic;
using System.IO;
using Posefinder.Editor;
using Posefinder.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Posefinder.Sample.Editor
{
    /// <summary>Creates a scene with the sample character and a motion database of the project. The sample contains no animations.</summary>
    public static class SampleScene
    {
        const string Folder = "Assets/Posefinder Sample";
        // Asset GUIDs, independent of the import location.
        const string ManId = "b615ac00ba2045648b024238d98d0f95", ColorId = "ceb5397b23aa4247897a60439b2a16af", NormalId = "17841719360c453ba9a78e963ab51f69";

        [MenuItem("Tools/Posefinder/Build Sample Scene")]
        public static void Build()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) Build(Chosen());
        }

        /// <param name="database">Null creates the scene without a database. The sample then shows what is missing.</param>
        public static void Build(MotionDatabase? database)
        {
            string path = AssetDatabase.GetAssetPath(database);
            // Creating a scene unloads unreferenced assets, so it has to be done first.
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            Directory.CreateDirectory(Folder);
            AssetDatabase.Refresh();
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Floor";
            floor.transform.localScale = Vector3.one * 10f;
            floor.GetComponent<Renderer>().sharedMaterial = Tiles();
            Light();
            GameObject man = Place(path.Length == 0 ? null : AssetDatabase.LoadAssetAtPath<MotionDatabase>(path));
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), Folder + "/Sample Scene.unity");
            Selection.activeGameObject = man;
            if (path.Length == 0) Debug.LogWarning(Walker.Missing, man);
        }

        /// <summary>The selected database, or the only baked one in the project.</summary>
        static MotionDatabase? Chosen()
        {
            MotionDatabase? picked = Selection.activeObject is MotionSource source ? source.database : Selection.activeObject as MotionDatabase;
            if (picked != null && picked.IsBaked) return picked;
            var baked = new List<MotionDatabase>();
            foreach (string id in AssetDatabase.FindAssets("t:" + nameof(MotionDatabase)))
                if (AssetDatabase.LoadAssetAtPath<MotionDatabase>(AssetDatabase.GUIDToAssetPath(id)) is { IsBaked: true } each) baked.Add(each);
            return baked.Count == 1 ? baked[0] : null;
        }

        /// <summary>Grid texture with a cell size of 0.5 m, which makes foot sliding visible.</summary>
        static Material Tiles()
        {
            var picture = new Texture2D(2, 2, TextureFormat.RGB24, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            Color light = new Color(0.62f, 0.64f, 0.67f), dark = new Color(0.54f, 0.56f, 0.59f);
            picture.SetPixels(new[] { light, dark, dark, light });
            picture.Apply();
            AssetDatabase.CreateAsset(picture, Folder + "/Floor Tiles.asset");
            var floor = new Material(Surface()) { mainTexture = picture, mainTextureScale = Vector2.one * 100f };
            AssetDatabase.CreateAsset(floor, Folder + "/Floor.mat");
            return floor;
        }

        static void Light()
        {
            var sun = Object.FindAnyObjectByType<Light>();
            sun.transform.rotation = Quaternion.Euler(50f, -60f, 0f);
            // With the default bias the shadow starts beside the feet.
            (sun.shadowBias, sun.shadowNormalBias) = (0.01f, 0.1f);
            Camera.main!.fieldOfView = 36f;
        }

        static GameObject Place(MotionDatabase? database)
        {
            var man = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>(ManId));
            Dress(man);
            var character = man.AddComponent<MotionCharacter>();
            var set = new SerializedObject(character);
            set.FindProperty("_database").objectReferenceValue = database;
            set.ApplyModifiedPropertiesWithoutUndo();
            man.AddComponent<Walker>().view = Camera.main;
            man.AddComponent<MotionDebugView>().enabled = false;
            var group = new GameObject("Motion Group").AddComponent<MotionGroup>();
            var list = new SerializedObject(group);
            SerializedProperty characters = list.FindProperty("_characters");
            characters.arraySize = 1;
            characters.GetArrayElementAtIndex(0).objectReferenceValue = character;
            list.ApplyModifiedPropertiesWithoutUndo();
            return man;
        }

        /// <summary>Creates the materials for the render pipeline of the project.</summary>
        static void Dress(GameObject man)
        {
            var skin = man.GetComponentInChildren<SkinnedMeshRenderer>();
            Material[] looks = skin.sharedMaterials;
            for (int i = 0; i < looks.Length; i++)
            {
                string name = looks[i].name;
                looks[i] = new Material(Surface()) { mainTexture = Load<Texture2D>(ColorId) };
                looks[i].SetTexture("_BumpMap", Load<Texture2D>(NormalId));
                looks[i].EnableKeyword("_NORMALMAP");
                float shine = name.Contains("Eyes") ? 0.85f : name.Contains("Shorts") ? 0.08f : 0.36f;
                looks[i].SetFloat(looks[i].HasProperty("_Smoothness") ? "_Smoothness" : "_Glossiness", shine);
                AssetDatabase.CreateAsset(looks[i], $"{Folder}/{name}.mat");
            }
            skin.sharedMaterials = looks;
        }

        static T Load<T>(string id) where T : Object => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(id));

        static Shader Surface()
        {
            var pipeline = UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline;
            return pipeline != null ? pipeline.defaultShader : Shader.Find("Standard");
        }
    }
}
