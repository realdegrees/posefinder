#nullable enable
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Import window for the animation clips of the Game Animation Sample.</summary>
    public sealed class SampleClipsWindow : EditorWindow
    {
        static readonly string[] Groups = { "Walk", "Run", "Sprint", "Crouch", "Idle", "Slide", "Jump", "Traversal" };

        [SerializeField] string _folder = "", _engine = "", _to = "Assets/Sample Clips";
        [SerializeField] bool[] _groups = { true, true, true, true, true, true, true, true };
        [SerializeField] bool _allStyles, _advanced;
        SampleClips? _sample;
        string _said = "";

        [MenuItem("Tools/Posefinder/Import Game Animation Sample Clips")]
        public static void Open()
        {
            var window = GetWindow<SampleClipsWindow>("Import Sample Clips");
            window.minSize = new Vector2(420f, 430f);
        }

        void OnEnable()
        {
            _folder = EditorPrefs.GetString("Posefinder.Sample", _folder);
            EditorApplication.update += Tick;
        }

        void OnDisable()
        {
            EditorApplication.update -= Tick;
            _sample?.Stop();
        }

        void Tick()
        {
            if (_sample is not { Running: true }) return;
            string? said = _sample.Tick();
            if (said != null) _said = said;
            Repaint();
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("Exports the animation clips of a local copy of Epic's Game Animation Sample with the matching version of Unreal Engine and imports them into this project. "
                + "The clips are provided by Epic Games under the Fab Standard License.", EditorStyles.wordWrappedLabel);
            if (EditorGUILayout.LinkButton("Open the Game Animation Sample on Fab")) Application.OpenURL(SampleClips.Page);
            if (EditorGUILayout.LinkButton("Fab Standard License")) Application.OpenURL("https://www.fab.com/eula");
            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(_sample is { Running: true }))
            {
                string folder = Pick("Sample Project Folder", _folder), engine = _engine;
                _advanced = EditorGUILayout.Foldout(_advanced, "Advanced", true);
                if (_advanced)
                    using (new EditorGUI.IndentLevelScope())
                    {
                        engine = Pick("Unreal Engine Folder", _engine);
                        _allStyles = EditorGUILayout.Toggle(new GUIContent("All Styles", "Exports all movement styles instead of the neutral style only."), _allStyles);
                    }
                if (folder != _folder || engine != _engine)
                {
                    (_folder, _engine, _sample) = (folder, engine, null);
                    EditorPrefs.SetString("Posefinder.Sample", folder);
                }
                _sample ??= SampleClips.Look(_folder, _engine);
                if (_sample.Problem.Length > 0) EditorGUILayout.HelpBox(_sample.Problem, _folder.Length == 0 ? MessageType.Info : MessageType.Error);
                else EditorGUILayout.HelpBox($"Sample project and Unreal Engine {_sample.Version} found.", MessageType.None);

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Clip Categories", EditorStyles.boldLabel);
                for (int i = 0; i < Groups.Length; i += 4)
                    using (new EditorGUILayout.HorizontalScope())
                        for (int g = i; g < i + 4; g++) _groups[g] = GUILayout.Toggle(_groups[g], Groups[g], GUILayout.Width(95f));
                _to = EditorGUILayout.TextField(new GUIContent("Target Folder", "Folder in this project that receives the clips."), _to);
            }
            EditorGUILayout.Space();
            if (_sample is { Running: true })
            {
                Rect bar = GUILayoutUtility.GetRect(100f, 24f, GUILayout.ExpandWidth(true));
                EditorGUI.ProgressBar(bar, _sample.Wanted == 0 ? 0f : _sample.Done / (float)_sample.Wanted,
                    _sample.Wanted == 0 ? "Unreal Engine is loading the project. The first start takes several minutes." : $"{_sample.Done} of {_sample.Wanted} clips");
                if (!GUILayout.Button("Cancel")) return;
                _sample.Stop();
                _said = "Export cancelled. It continues from the current position when started again.";
                return;
            }
            var groups = new List<string>();
            for (int i = 0; i < Groups.Length; i++)
                if (_groups[i]) groups.Add(Groups[i]);
            bool inside = _to.StartsWith("Assets/") && _to.Length > 7;
            if (!inside) EditorGUILayout.HelpBox("The target folder must be inside this project, for example Assets/Sample Clips.", MessageType.Error);
            using (new EditorGUI.DisabledScope(_sample!.Problem.Length > 0 || groups.Count == 0 || !inside))
                if (GUILayout.Button("Export and Import", GUILayout.Height(30f)))
                {
                    _said = "";
                    _sample.Start(_to.TrimEnd('/'), _allStyles ? "" : "Neutral", string.Join(",", groups));
                }
            if (_said.Length > 0) EditorGUILayout.HelpBox(_said, MessageType.Info);
            if (!inside || !Directory.Exists(_to) || Directory.GetFiles(_to, "*.fbx", SearchOption.AllDirectories).Length == 0) return;
            if (GUILayout.Button("Bake Motion Database", GUILayout.Height(30f)))
            {
                MotionSource source = SampleSetup.Build(_to.TrimEnd('/'));
                _said = MotionBaker.Bake(source);
                Selection.activeObject = source.database != null ? source.database : source;
            }
        }

        static string Pick(string label, string path)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            path = EditorGUILayout.DelayedTextField(label, path);
            if (!GUILayout.Button("Browse", GUILayout.Width(62f))) return path;
            string picked = EditorUtility.OpenFolderPanel(label, Directory.Exists(path) ? path : "", "");
            GUIUtility.keyboardControl = 0;
            return picked.Length > 0 ? picked : path;
        }
    }
}
