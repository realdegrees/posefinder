#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Posefinder.Unity;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Inspector of <see cref="MotionDatabase"/>: size, state of the bake, coverage of speeds and directions, and the list of clips.</summary>
    [CustomEditor(typeof(MotionDatabase))]
    public sealed class MotionDatabaseEditor : UnityEditor.Editor
    {
        const int Shown = 200;

        MotionSource? _source;
        string _changes = "", _find = "";
        int _tag;
        (int way, int ring) _picked = (-1, -1);
        Coverage? _coverage;
        readonly List<string> _gaps = new List<string>();
        ulong[] _clipTags = Array.Empty<ulong>();
        readonly Dictionary<string, string> _files = new Dictionary<string, string>();
        Vector2 _scroll;

        public override bool RequiresConstantRepaint() => true;

        void OnEnable()
        {
            EditorApplication.projectChanged += Look;
            Look();
        }

        void OnDisable() => EditorApplication.projectChanged -= Look;

        void Look()
        {
            var database = (MotionDatabase)target;
            _source = null;
            foreach (string guid in AssetDatabase.FindAssets("t:MotionSource"))
            {
                var each = AssetDatabase.LoadAssetAtPath<MotionSource>(AssetDatabase.GUIDToAssetPath(guid));
                if (each != null && each.database == database) _source = each;
            }
            _changes = _source == null ? "" : MotionBaker.Changes(_source);
            _files.Clear();
            if (_source != null)
                foreach (string path in MotionBaker.Files(_source).Keys) _files[Path.GetFileNameWithoutExtension(path)] = path;
            _coverage = null;
            _gaps.Clear();
            if (!database.IsBaked) return;
            MotionData data = database.Data;
            _clipTags = new ulong[data.Database.Clips.Count];
            for (int c = 0; c < _clipTags.Length; c++)
                for (int f = data.Database.Clips[c].Start; f < data.Database.Clips[c].End; f++) _clipTags[c] |= data.Database.Tags[f];
            // Tags with little travel, such as idles and stops, are not checked for missing directions.
            for (int t = 0; t < database.TagNames.Count; t++)
            {
                var covers = new Coverage(data, 1UL << t);
                if (covers.Seconds < 5f || covers.Standing > covers.Seconds * 0.4f) continue;
                List<string> gaps = covers.Gaps();
                // Movements that only exist in one direction, such as jumps and climbs, have no gaps.
                if (gaps.Count is > 0 and < 7) _gaps.Add($"{database.TagNames[t]}: {string.Join(", ", gaps)}");
            }
        }

        public override void OnInspectorGUI()
        {
            var database = (MotionDatabase)target;
            if (!database.IsBaked)
            {
                EditorGUILayout.HelpBox("This database contains no data. Bake it from its Motion Source.", MessageType.Warning);
                Source();
                return;
            }
            MotionData data = database.Data;
            _coverage ??= new Coverage(data, _tag == 0 ? 0 : 1UL << (_tag - 1));
            float seconds = 0f;
            foreach (ClipRange clip in data.Database.Clips) seconds += (clip.End - clip.Start) / clip.FrameRate;
            using (new EditorGUILayout.HorizontalScope())
            {
                Number(data.Database.Clips.Count.ToString(), "Clips");
                Number(seconds < 90f ? $"{seconds:F0} s" : $"{seconds / 60f:F0} min", "Duration");
                Number($"{database.Size / 1048576f:F0} MB", "Memory");
            }
            EditorGUILayout.Space(4f);
            if (_source == null) EditorGUILayout.HelpBox("No Motion Source in this project references this database. It can be used but not baked again.", MessageType.Info);
            else if (_changes.Length > 0)
            {
                EditorGUILayout.HelpBox(_changes, MessageType.Warning);
                if (GUILayout.Button("Bake", GUILayout.Height(26f))) Bake();
            }
            else EditorGUILayout.HelpBox("The database is up to date.", MessageType.None);
            if (_source != null) Source();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Coverage", EditorStyles.boldLabel);
            var names = new string[database.TagNames.Count + 1];
            names[0] = "All";
            for (int t = 1; t < names.Length; t++) names[t] = database.TagNames[t - 1];
            int tag = EditorGUILayout.Popup("Tag", Mathf.Min(_tag, names.Length - 1), names);
            if (tag != _tag)
            {
                _tag = tag;
                _coverage = new Coverage(data, tag == 0 ? 0 : 1UL << (tag - 1));
                _picked = (-1, -1);
            }
            Rect chart = GUILayoutUtility.GetRect(100f, 260f, GUILayout.ExpandWidth(true));
            (int way, int ring) under = _coverage.Draw(chart, _picked);
            if (Event.current.type == EventType.MouseDown && chart.Contains(Event.current.mousePosition))
            {
                _picked = under == _picked ? (-1, -1) : under;
                Event.current.Use();
            }
            (int way, int ring) told = under.way >= 0 ? under : _picked;
            EditorGUILayout.LabelField(told.way < 0 ? $"{_coverage.Seconds:F0} s total, {_coverage.Standing:F0} s stationary"
                : $"{Coverage.Name(told.way)}, {told.ring} to {told.ring + 1} m/s: {_coverage.At(told.way, told.ring):F1} s in {_coverage.ClipsAt(told.way, told.ring).Count} clips",
                EditorStyles.centeredGreyMiniLabel);
            if (_gaps.Count > 0) EditorGUILayout.HelpBox("Directions without clips\n" + string.Join("\n", _gaps), MessageType.Info);

            EditorGUILayout.Space();
            Clips(database, data);
        }

        static void Number(string value, string of)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUILayout.Label(value, new GUIStyle(EditorStyles.boldLabel) { fontSize = 17, alignment = TextAnchor.MiddleCenter });
                GUILayout.Label(of, EditorStyles.centeredGreyMiniLabel);
            }
        }

        void Source()
        {
            using (new EditorGUI.DisabledScope(true)) EditorGUILayout.ObjectField("Motion Source", _source, typeof(MotionSource), false);
        }

        void Bake()
        {
            MotionBaker.Bake(_source!);
            Look();
        }

        void Clips(MotionDatabase database, MotionData data)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Clips", EditorStyles.boldLabel, GUILayout.Width(60f));
                _find = EditorGUILayout.TextField(_find, EditorStyles.toolbarSearchField);
            }
            ulong tag = _tag == 0 ? 0 : 1UL << (_tag - 1);
            ICollection<int>? only = _picked.way < 0 ? null : new HashSet<int>(_coverage!.ClipsAt(_picked.way, _picked.ring));
            int listed = 0;
            _scroll = EditorGUILayout.BeginScrollView(_scroll, GUILayout.Height(300f));
            for (int c = 0; c < data.Database.Clips.Count; c++)
            {
                ClipRange clip = data.Database.Clips[c];
                if ((_clipTags[c] & tag) != tag || (only != null && !only.Contains(c))) continue;
                if (_find.Length > 0 && clip.Name.IndexOf(_find, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (listed++ >= Shown) continue;
                Rect row = EditorGUILayout.GetControlRect(false, 18f);
                if (Event.current.type == EventType.Repaint && row.Contains(Event.current.mousePosition)) EditorGUI.DrawRect(row, new Color(0.5f, 0.7f, 0.9f, 0.18f));
                bool here = _files.TryGetValue(clip.Name, out string? path);
                GUI.Label(new Rect(row.x + 2f, row.y, row.width - 190f, row.height), new GUIContent(clip.Name, here ? "Open in Clip Annotations" : "The source file is not in the project"), here ? EditorStyles.label : EditorStyles.miniLabel);
                GUI.Label(new Rect(row.xMax - 186f, row.y, 130f, row.height), string.Join(", ", Names(database, _clipTags[c])), EditorStyles.miniLabel);
                GUI.Label(new Rect(row.xMax - 52f, row.y, 50f, row.height), $"{(clip.End - clip.Start) / clip.FrameRate:F1} s", new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight });
                if (!here || Event.current.type != EventType.MouseDown || !row.Contains(Event.current.mousePosition)) continue;
                ClipAnnotationsWindow.Show(path!);
                Event.current.Use();
            }
            EditorGUILayout.EndScrollView();
            string more = listed > Shown ? $"Showing {Shown} of {listed} clips" : listed == 0 ? "No matching clips" : $"{listed} clips";
            EditorGUILayout.LabelField(more, EditorStyles.centeredGreyMiniLabel);
        }

        static IEnumerable<string> Names(MotionDatabase database, ulong tags)
        {
            for (int t = 0; t < database.TagNames.Count; t++)
                if ((tags & 1UL << t) != 0) yield return database.TagNames[t];
        }
    }
}
