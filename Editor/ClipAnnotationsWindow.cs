#nullable enable
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Timeline editor for <see cref="ClipAnnotations"/>: tag ranges, ranges excluded from the search, foot contacts and events of a clip.</summary>
    public sealed class ClipAnnotationsWindow : EditorWindow
    {
        const float LabelWidth = 130f, RowHeight = 22f, Edge = 6f;

        enum Kind { Tag, NoEntry, Left, Right, Event }

        AnimationClip? _clip;
        GameObject? _model;
        ClipAnnotations _notes = new ClipAnnotations();
        string _path = "", _newTag = "", _newEvent = "";
        float _time;
        bool _changed;
        Vector2 _scroll;

        Kind _dragKind;
        int _dragIndex = -1;
        /// <summary>0 drags the start, 1 the end, 2 the whole range.</summary>
        int _dragPart;
        float _dragFrom;

        PreviewRenderUtility? _preview;
        GameObject? _actor;
        AnimationClip? _shownClip;
        Vector3[] _way = Array.Empty<Vector3>();
        float _turn = 140f;

        [MenuItem("Window/Posefinder/Clip Annotations")]
        public static void Open() => GetWindow<ClipAnnotationsWindow>("Clip Annotations").Follow();

        /// <summary>Opens the window with the clip of a file.</summary>
        public static void Show(string path)
        {
            Selection.activeObject = AssetDatabase.LoadMainAssetAtPath(path);
            EditorGUIUtility.PingObject(Selection.activeObject);
            Open();
        }

        void OnEnable() => Selection.selectionChanged += Follow;

        void OnDisable()
        {
            Selection.selectionChanged -= Follow;
            Ask();
            DropPreview();
        }

        void Follow()
        {
            AnimationClip? clip = Selection.activeObject as AnimationClip;
            if (clip == null && Selection.activeObject is GameObject)
                foreach (UnityEngine.Object each in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(Selection.activeObject)))
                    if (each is AnimationClip inside && !inside.name.StartsWith("__preview__")) clip = inside;
            if (clip == null || clip == _clip) return;
            Ask();
            _clip = clip;
            _path = AssetDatabase.GetAssetPath(clip);
            _model = AssetDatabase.LoadMainAssetAtPath(_path) as GameObject;
            _notes = ClipAnnotations.Beside(_path) ?? new ClipAnnotations();
            _time = 0f;
            _changed = false;
            _dragIndex = -1;
            Repaint();
        }

        void Ask()
        {
            if (!_changed || _clip == null) return;
            if (EditorUtility.DisplayDialog("Clip Annotations", $"Save the annotations of {_clip.name}?", "Save", "Discard")) Save();
            _changed = false;
        }

        void Save()
        {
            _notes.WriteBeside(_path);
            AssetDatabase.ImportAsset(ClipAnnotations.PathBeside(_path));
            _changed = false;
        }

        void OnGUI()
        {
            if (_clip == null)
            {
                EditorGUILayout.HelpBox("Select an animation clip or a model file that contains one.", MessageType.Info);
                return;
            }
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label($"{System.IO.Path.GetFileNameWithoutExtension(_path)}, {_clip.length:F2} s", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(!_changed))
                    if (GUILayout.Button("Save", EditorStyles.toolbarButton, GUILayout.Width(60f))) Save();
            }
            DrawPreview(GUILayoutUtility.GetRect(100f, 260f, GUILayout.ExpandWidth(true)));

            Rect slider = EditorGUILayout.GetControlRect(false, RowHeight);
            GUI.Label(new Rect(slider.x, slider.y, LabelWidth, slider.height), $"{_time:F2} s");
            _time = GUI.HorizontalSlider(new Rect(slider.x + LabelWidth, slider.y, slider.width - LabelWidth - 22f, slider.height), _time, 0f, _clip.length);

            using (var view = new EditorGUILayout.ScrollViewScope(_scroll))
            {
                _scroll = view.scrollPosition;
                Section("Tag Ranges");
                for (int i = 0; i < _notes.tags.Length; i++)
                {
                    ClipAnnotations.TagSpan span = _notes.tags[i];
                    if (Row(Kind.Tag, i, span.tag, ref span.start, ref span.end, new Color(0.35f, 0.6f, 0.9f))) { Remove(ref _notes.tags, i); break; }
                    _notes.tags[i] = span;
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    _newTag = EditorGUILayout.TextField(_newTag);
                    using (new EditorGUI.DisabledScope(_newTag.Trim().Length == 0))
                        if (GUILayout.Button("Add Tag Range", GUILayout.Width(120f)))
                        {
                            (float start, float end) = Fresh();
                            Add(ref _notes.tags, new ClipAnnotations.TagSpan { tag = _newTag.Trim(), start = start, end = end });
                        }
                }

                Section("Excluded from Search");
                Spans(Kind.NoEntry, ref _notes.noEntry, "Excluded", new Color(0.85f, 0.4f, 0.35f));
                if (GUILayout.Button("Add Range", GUILayout.Width(120f))) Add(ref _notes.noEntry, FreshSpan());

                Section("Foot Contacts");
                bool own = EditorGUILayout.ToggleLeft("Override the contacts detected during the bake", _notes.hasContacts);
                if (own != _notes.hasContacts)
                {
                    _notes.hasContacts = own;
                    _changed = true;
                }
                if (own)
                {
                    Spans(Kind.Left, ref _notes.left, "Left", new Color(0.4f, 0.75f, 0.5f));
                    Spans(Kind.Right, ref _notes.right, "Right", new Color(0.75f, 0.7f, 0.35f));
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("Add Left Contact", GUILayout.Width(120f))) Add(ref _notes.left, FreshSpan());
                        if (GUILayout.Button("Add Right Contact", GUILayout.Width(120f))) Add(ref _notes.right, FreshSpan());
                    }
                }

                Section("Events");
                for (int i = 0; i < _notes.events.Length; i++)
                {
                    ClipAnnotations.Mark mark = _notes.events[i];
                    float end = mark.time;
                    if (Row(Kind.Event, i, mark.name, ref mark.time, ref end, new Color(0.9f, 0.6f, 0.25f))) { Remove(ref _notes.events, i); break; }
                    _notes.events[i] = mark;
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    _newEvent = EditorGUILayout.TextField(_newEvent);
                    using (new EditorGUI.DisabledScope(_newEvent.Trim().Length == 0))
                        if (GUILayout.Button("Add Event", GUILayout.Width(120f))) Add(ref _notes.events, new ClipAnnotations.Mark { name = _newEvent.Trim(), time = _time });
                }
            }
            if (Event.current.rawType == EventType.MouseUp) _dragIndex = -1;
        }

        static void Section(string title)
        {
            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        }

        (float start, float end) Fresh() => (_time, Mathf.Min(_clip!.length, _time + Mathf.Max(0.1f, _clip.length * 0.15f)));

        ClipAnnotations.Span FreshSpan()
        {
            (float start, float end) = Fresh();
            return new ClipAnnotations.Span { start = start, end = end };
        }

        void Spans(Kind kind, ref ClipAnnotations.Span[] spans, string label, Color color)
        {
            for (int i = 0; i < spans.Length; i++)
            {
                ClipAnnotations.Span span = spans[i];
                if (Row(kind, i, label, ref span.start, ref span.end, color)) { Remove(ref spans, i); break; }
                spans[i] = span;
            }
        }

        /// <returns>True if the row was removed.</returns>
        bool Row(Kind kind, int index, string label, ref float start, ref float end, Color color)
        {
            Rect row = EditorGUILayout.GetControlRect(false, RowHeight);
            GUI.Label(new Rect(row.x, row.y, LabelWidth, row.height), label);
            bool gone = GUI.Button(new Rect(row.xMax - 20f, row.y + 1f, 20f, row.height - 3f), "x");
            var line = new Rect(row.x + LabelWidth, row.y + 2f, row.width - LabelWidth - 24f, row.height - 4f);
            float length = _clip!.length;
            EditorGUI.DrawRect(line, new Color(0f, 0f, 0f, 0.18f));
            bool point = kind == Kind.Event;
            float from = line.x + line.width * start / length, to = point ? from : line.x + line.width * end / length;
            Rect bar = point ? new Rect(from - 3f, line.y, 6f, line.height) : new Rect(from, line.y, Mathf.Max(3f, to - from), line.height);
            EditorGUI.DrawRect(bar, color);
            EditorGUI.DrawRect(new Rect(line.x + line.width * _time / length, line.y, 1f, line.height), Color.white);
            EditorGUIUtility.AddCursorRect(bar, point ? MouseCursor.SlideArrow : MouseCursor.Pan);
            if (!point)
            {
                EditorGUIUtility.AddCursorRect(new Rect(from - Edge, line.y, Edge * 2f, line.height), MouseCursor.ResizeHorizontal);
                EditorGUIUtility.AddCursorRect(new Rect(to - Edge, line.y, Edge * 2f, line.height), MouseCursor.ResizeHorizontal);
            }

            Event now = Event.current;
            float at = Mathf.Clamp((now.mousePosition.x - line.x) / line.width, 0f, 1f) * length;
            if (now.type == EventType.MouseDown && new Rect(bar.x - Edge, bar.y, bar.width + Edge * 2f, bar.height).Contains(now.mousePosition))
            {
                _dragKind = kind;
                _dragIndex = index;
                float x = now.mousePosition.x;
                _dragPart = point ? 2 : Mathf.Abs(x - from) <= Edge && Mathf.Abs(x - from) <= Mathf.Abs(x - to) ? 0 : Mathf.Abs(x - to) <= Edge ? 1 : 2;
                _dragFrom = at - start;
                now.Use();
            }
            else if (now.type == EventType.MouseDrag && _dragIndex == index && _dragKind == kind)
            {
                if (_dragPart == 0) start = Mathf.Min(at, end - 0.02f);
                else if (_dragPart == 1) end = Mathf.Max(at, start + 0.02f);
                else
                {
                    float width = end - start;
                    start = Mathf.Clamp(at - _dragFrom, 0f, length - width);
                    end = start + width;
                }
                _time = _dragPart == 1 ? end : start;
                _changed = true;
                now.Use();
                Repaint();
            }
            return gone;
        }

        void Add<T>(ref T[] list, T item)
        {
            Array.Resize(ref list, list.Length + 1);
            list[^1] = item;
            _changed = true;
        }

        void Remove<T>(ref T[] list, int index)
        {
            var left = new List<T>(list);
            left.RemoveAt(index);
            list = left.ToArray();
            _changed = true;
            _dragIndex = -1;
        }

        void DrawPreview(Rect rect)
        {
            if (_model == null || rect.width < 2f)
            {
                EditorGUI.HelpBox(rect, "No preview: the clip is not part of a model file. The timeline can still be edited.", MessageType.None);
                return;
            }
            Event now = Event.current;
            if (now.type == EventType.MouseDrag && rect.Contains(now.mousePosition) && _dragIndex < 0)
            {
                _turn += now.delta.x;
                now.Use();
                Repaint();
            }
            if (now.type != EventType.Repaint) return;
            if (_preview == null || _shownClip != _clip)
            {
                DropPreview();
                _preview = new PreviewRenderUtility();
                _actor = Instantiate(_model);
                _actor.hideFlags = HideFlags.HideAndDontSave;
                _preview.AddSingleGO(_actor);
                _shownClip = _clip;
                ReadPath();
            }
            _clip!.SampleAnimation(_actor, _time);
            var bounds = new Bounds();
            bool any = false;
            foreach (Transform each in Body(_actor!.transform).GetComponentsInChildren<Transform>())
                if (!any) { bounds = new Bounds(each.position, Vector3.zero); any = true; }
                else bounds.Encapsulate(each.position);
            float size = Mathf.Max(0.5f, bounds.extents.magnitude);
            _preview.camera.transform.rotation = Quaternion.Euler(12f, _turn, 0f);
            _preview.camera.transform.position = bounds.center - _preview.camera.transform.forward * size * 4f;
            _preview.camera.farClipPlane = size * 12f;
            _preview.camera.nearClipPlane = 0.01f * size;
            _preview.camera.fieldOfView = 32f;
            _preview.lights[0].transform.rotation = Quaternion.Euler(45f, _turn + 40f, 0f);
            _preview.lights[0].intensity = 1.2f;
            _preview.BeginPreview(rect, GUIStyle.none);
            _preview.camera.Render();
            if (_actor.GetComponentInChildren<Renderer>() == null) DrawBones(_actor.transform, _preview.camera);
            DrawPath(_preview.camera);
            _preview.EndAndDrawPreview(rect);
        }

        /// <summary>Draws the skeleton of files without a mesh.</summary>
        static void DrawBones(Transform root, Camera camera)
        {
            Handles.SetCamera(camera);
            Handles.color = new Color(0.9f, 0.62f, 0.38f);
            Transform from = Body(root);
            foreach (Transform bone in from.GetComponentsInChildren<Transform>())
                if (bone != from && (from != root || bone.parent != root)) Handles.DrawAAPolyLine(4f, bone.parent.position, bone.position);
        }

        /// <summary>The pelvis: the first bone from which the spine and the legs branch. Helper bones beside it, for example of attachments, are not part of the body.
        /// The whole model if it is not built like a body.</summary>
        static Transform Body(Transform root)
        {
            if (root.TryGetComponent(out Animator animator) && animator.isHuman) return animator.GetBoneTransform(HumanBodyBones.Hips);
            foreach (Transform bone in root.GetComponentsInChildren<Transform>())
            {
                int limbs = 0;
                foreach (Transform child in bone) if (Length(child) >= 3) limbs++;
                if (limbs >= 3) return bone;
            }
            return root;

            static int Length(Transform bone)
            {
                int longest = 0;
                foreach (Transform child in bone) longest = Mathf.Max(longest, Length(child));
                return longest + 1;
            }
        }

        /// <summary>Draws the root motion path and the current position on it.</summary>
        void DrawPath(Camera camera)
        {
            if (_way.Length == 0) return;
            Handles.SetCamera(camera);
            Handles.color = new Color(0.4f, 0.8f, 0.95f);
            Handles.DrawAAPolyLine(3f, _way);
            Handles.DrawSolidDisc(_way[Mathf.RoundToInt(_time / _clip!.length * (_way.Length - 1))], Vector3.up, 0.035f);
        }

        /// <summary>Samples the path of the first bone that moves horizontally: the root bone if there is one, otherwise the hips.</summary>
        void ReadPath()
        {
            const int Points = 60;
            var bones = new List<Transform>();
            for (Transform? each = _actor!.transform; each != null; each = each.childCount > 0 ? each.GetChild(0) : null) bones.Add(each);
            var ways = new Vector3[bones.Count][];
            for (int b = 0; b < ways.Length; b++) ways[b] = new Vector3[Points];
            for (int i = 0; i < Points; i++)
            {
                _clip!.SampleAnimation(_actor, _clip.length * i / (Points - 1));
                for (int b = 0; b < ways.Length; b++) ways[b][i] = new Vector3(bones[b].position.x, 0f, bones[b].position.z);
            }
            _way = Array.Empty<Vector3>();
            foreach (Vector3[] way in ways)
                if (Array.Exists(way, at => (at - way[0]).sqrMagnitude > 0.04f))
                {
                    _way = way;
                    return;
                }
        }

        void DropPreview()
        {
            if (_actor != null) DestroyImmediate(_actor);
            _preview?.Cleanup();
            _preview = null;
            _actor = null;
        }
    }
}
