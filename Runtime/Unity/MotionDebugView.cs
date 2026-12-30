#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Posefinder.Unity
{
    /// <summary>The layers of the <see cref="MotionDebugView"/>.</summary>
    [Flags]
    public enum MotionDebugLayers
    {
        None = 0,
        /// <summary>Path of the character over the last seconds.</summary>
        History = 1 << 0,
        /// <summary>Predicted trajectory the pose search is queried with, with a point and a heading at every sampled time.</summary>
        Query = 1 << 1,
        /// <summary>Trajectory of the selected clip around its current frame, sampled at the same times.</summary>
        Match = 1 << 2,
        /// <summary>Current and desired velocity. The length is proportional to the speed.</summary>
        Velocity = 1 << 3,
        /// <summary>Positions and velocities of the bones compared by the search, in the selected frame.</summary>
        PoseFeatures = 1 << 4,
        /// <summary>Feet that are locked to the ground.</summary>
        FootLocking = 1 << 5,
        /// <summary>Distance between the simulated and the rendered root.</summary>
        RootOffset = 1 << 6,
        /// <summary>Body colored by the weight of layered clips.</summary>
        LayerWeights = 1 << 7,
        /// <summary>Selected clip, closest candidates and cost per channel as text.</summary>
        Panel = 1 << 8,
        /// <summary>Names of the colors.</summary>
        Legend = 1 << 9,
        /// <summary>Output of the modules, see <see cref="MotionModule.OnDrawDebug"/>.</summary>
        Modules = 1 << 10,
        All = ~0,
    }

    /// <summary>
    /// Draws the state of the motion matching in the Game view and in builds: trajectories, velocities, pose features, foot locking, root offset, the
    /// weights of layered clips and the cost of the pose search.
    /// </summary>
    [RequireComponent(typeof(MotionCharacter))]
    [AddComponentMenu("Posefinder/Motion Debug View")]
    public sealed class MotionDebugView : MonoBehaviour
    {
        const int Candidates = 5, Samples = 33;
        /// <summary>Duration of the drawn history in seconds.</summary>
        const float Past = 1.5f;
        /// <summary>Height of the lines above the ground and half of their width, in metres.</summary>
        const float Above = 0.025f, Wide = 0.016f, Narrow = 0.010f;

        public static readonly Color HistoryColor = new(0.36f, 0.41f, 0.48f), QueryColor = new(0.98f, 0.60f, 0.05f), MatchColor = new(0.05f, 0.56f, 0.90f),
            VelocityColor = new(0.13f, 0.66f, 0.36f), DesiredColor = new(0.86f, 0.20f, 0.55f), FeatureColor = new(0.48f, 0.30f, 0.86f), LockColor = new(0.02f, 0.66f, 0.68f),
            OffsetColor = new(0.85f, 0.16f, 0.16f);
        static readonly Color Search = new(0.27f, 0.52f, 0.86f), Half = new(0.86f, 0.80f, 0.74f), Clip = new(0.95f, 0.42f, 0.08f);

        [SerializeField] MotionDebugLayers _layers = MotionDebugLayers.All;
        [Tooltip("Length of all velocity arrows in metres per m/s.")]
        [SerializeField, Range(0.02f, 0.3f)] float _arrowScale = 0.11f;
        [Tooltip("Time constant in seconds of the filter for the drawn trajectory of the selected clip. 0 draws the unfiltered trajectory. The pose search is not affected.")]
        [SerializeField, Range(0f, 0.5f)] float _matchSmoothing = 0.1f;
        [SerializeField, HideInInspector] Shader? _bodyShader;
        [SerializeField, HideInInspector] Shader? _lineShader;

        /// <summary>The visible layers.</summary>
        public MotionDebugLayers Layers { get => _layers; set => _layers = value; }

        /// <summary>Length of all velocity arrows in metres per m/s.</summary>
        public float ArrowScale { get => _arrowScale; set => _arrowScale = value; }
        /// <summary>Time constant in seconds of the filter for the drawn trajectory of the selected clip. 0 disables it.</summary>
        public float MatchSmoothing { get => _matchSmoothing; set => _matchSmoothing = value; }

        bool Has(MotionDebugLayers layer) => (_layers & layer) != 0;

        MotionCharacter _character = null!;
        readonly int[] _frames = new int[Candidates];
        readonly float[] _costs = new float[Candidates];
        float[] _row = Array.Empty<float>();
        float[] _parts = Array.Empty<float>();
        int _found;

        /// <summary>A candidate of the pose search.</summary>
        public readonly struct Candidate
        {
            public readonly string Clip;
            /// <summary>Time in the clip in seconds.</summary>
            public readonly float Time;
            public readonly float Cost;

            public Candidate(string clip, float time, float cost) => (Clip, Time, Cost) = (clip, time, cost);
        }

        void Awake() => _character = GetComponent<MotionCharacter>();

        /// <summary>The clips with the lowest cost for the last query, in ascending order.</summary>
        public IReadOnlyList<Candidate> Closest()
        {
            var candidates = new List<Candidate>();
            if (_character.Matcher is not { Clip: >= 0 } matcher || !Look(matcher)) return candidates;
            Database db = matcher.Data.Database;
            for (int i = 0; i < _found; i++)
            {
                ClipRange clip = db.Clips[db.ClipAt(_frames[i])];
                candidates.Add(new Candidate(clip.Name, (_frames[i] - clip.Start) / clip.FrameRate, _costs[i]));
            }
            return candidates;
        }

        /// <summary>The cost of the current frame per channel.</summary>
        public IReadOnlyList<(string channel, float cost)> Costs()
        {
            var costs = new List<(string, float)>();
            if (_character.Matcher is not { Clip: >= 0 } matcher || !Look(matcher)) return costs;
            Schema schema = matcher.Data.Database.Schema;
            if (_parts.Length != schema.Channels.Count) _parts = new float[schema.Channels.Count];
            Explain.Costs(matcher.Data.Database, _row, matcher.NearestFrame, _parts);
            for (int i = 0; i < _parts.Length; i++) costs.Add((Name(schema, schema.Channels[i]), _parts[i]));
            return costs;
        }

        public static string Name(Schema schema, Channel channel) => channel.Kind switch
        {
            ChannelKind.BonePosition => $"{schema.Bones[channel.Bone]} position",
            ChannelKind.BoneVelocity => $"{schema.Bones[channel.Bone]} velocity",
            ChannelKind.TrajectoryPosition => $"Position {channel.Time:+0.0;-0.0} s",
            ChannelKind.TrajectoryFacing => $"Heading {channel.Time:+0.0;-0.0} s",
            _ => "Root velocity",
        };

        bool Look(Matcher matcher)
        {
            if (matcher.LastQuery.Length != matcher.Data.Database.Schema.Stride) return false;
            _row = matcher.LastQuery;
            _found = Explain.Candidates(matcher.Data.Database, _row, matcher.LastFilter, _frames, _costs);
            return true;
        }

        /// <summary>All enabled views. Panel and legend are only drawn once, all other layers for every character.</summary>
        static readonly List<MotionDebugView> Enabled = new();

        bool IsFirstWith(MotionDebugLayers layer)
        {
            foreach (MotionDebugView view in Enabled) if (view.Has(layer)) return view == this;
            return false;
        }

        void OnEnable() => Enabled.Add(this);

        void OnDisable()
        {
            Enabled.Remove(this);
            Undress();
            _lines.Release();
            _history.Clear();
        }

        // Executed after the characters were updated and animated.
        void LateUpdate()
        {
            bool body = Has(MotionDebugLayers.LayerWeights);
            if (body != _dressed.Count > 0) { if (body) DressUp(); else Undress(); }
            if (_dressed.Count > 0) Paint();
            Draw();
        }

        /// <summary>Length of the array in the shader. The last value is always 0 and belongs to bones that no clip can control.</summary>
        const int Joints = 256;
        readonly float[] _weights = new float[Joints];
        MotionPoseLayer? _dressedFor;
        int _dressedJoints;

        void Paint()
        {
            MotionPoseLayer? layer = _character.PoseLayer;
            int joints = layer != null ? layer.JointCount : 0;
            if (layer != _dressedFor || joints != _dressedJoints)
            {
                // Vertices refer to the joints of the pose layer.
                Undress();
                DressUp();
            }
            for (int i = 0; i < joints && i < Joints - 1; i++) _weights[i] = layer!.DrawnWeight(i);
            foreach (Dressed each in _dressed) each.Show(_weights);
        }

        /// <summary>Copy of a mesh with vertex colors that show the weights of the layered clips.</summary>
        sealed class Dressed
        {
            readonly SkinnedMeshRenderer _from, _shown;
            readonly Material[] _looks;
            static readonly int WeightsId = Shader.PropertyToID("_Weights");

            public Dressed(SkinnedMeshRenderer from, Func<Transform, int> jointOf, Shader shader)
            {
                _from = from;
                Mesh mesh = Object.Instantiate(from.sharedMesh);
                Transform[] bones = from.bones;
                var joints = new int[bones.Length];
                for (int i = 0; i < bones.Length; i++) joints[i] = jointOf(bones[i]);
                List<Vector4> at = new(mesh.vertexCount), much = new(mesh.vertexCount);
                foreach (BoneWeight weight in mesh.boneWeights)
                {
                    at.Add(new Vector4(joints[weight.boneIndex0], joints[weight.boneIndex1], joints[weight.boneIndex2], joints[weight.boneIndex3]));
                    much.Add(new Vector4(weight.weight0, weight.weight1, weight.weight2, weight.weight3));
                }
                mesh.SetUVs(3, at);
                mesh.SetUVs(4, much);

                var skin = new GameObject(from.name + " (debug)") { hideFlags = HideFlags.DontSave, layer = from.gameObject.layer };
                skin.transform.SetParent(from.transform, false);
                _shown = skin.AddComponent<SkinnedMeshRenderer>();
                _shown.sharedMesh = mesh;
                _shown.bones = bones;
                _shown.rootBone = from.rootBone;
                _shown.localBounds = from.localBounds;
                Material[] was = from.sharedMaterials;
                _looks = new Material[was.Length];
                for (int i = 0; i < was.Length; i++)
                {
                    _looks[i] = new Material(shader);
                    _looks[i].SetColor("_Search", Search);
                    _looks[i].SetColor("_Half", Half);
                    _looks[i].SetColor("_Clip", Clip);
                    string? picture = was[i] == null ? null : was[i].HasProperty("_BaseMap") ? "_BaseMap" : was[i].HasProperty("_MainTex") ? "_MainTex" : null;
                    if (picture != null) _looks[i].SetTexture("_Picture", was[i].GetTexture(picture));
                }
                _shown.sharedMaterials = _looks;
                from.forceRenderingOff = true;
            }

            public void Show(float[] weights)
            {
                if (_from == null || _shown == null) return;
                _shown.enabled = _from.enabled;
                for (int i = 0; i < _shown.sharedMesh.blendShapeCount; i++) _shown.SetBlendShapeWeight(i, _from.GetBlendShapeWeight(i));
                foreach (Material look in _looks) look.SetFloatArray(WeightsId, weights);
            }

            public void Remove()
            {
                if (_from != null) _from.forceRenderingOff = false;
                if (_shown == null) return;
                Destroy(_shown.sharedMesh);
                foreach (Material look in _looks) Destroy(look);
                Destroy(_shown.gameObject);
            }
        }

        readonly List<Dressed> _dressed = new();
        bool _told;

        void DressUp()
        {
            Shader? shader = _bodyShader != null ? _bodyShader : Shader.Find("Hidden/Posefinder/Debug Body");
            var animator = GetComponent<Animator>();
            if (shader == null || !animator.isHuman) return;
            MotionPoseLayer? layer = _dressedFor = _character.PoseLayer;
            _dressedJoints = layer != null ? layer.JointCount : 0;
            int JointOf(Transform bone)
            {
                int joint = layer != null ? layer.JointOf(bone) : -1;
                return joint >= 0 && joint < Joints - 1 ? joint : Joints - 1;
            }
            foreach (SkinnedMeshRenderer skin in GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (skin.sharedMesh == null || skin.forceRenderingOff) continue;
                if (skin.sharedMesh.isReadable) _dressed.Add(new Dressed(skin, JointOf, shader));
                else if (!_told) Debug.LogWarning($"{skin.sharedMesh.name} cannot be colored by layer weight. Enable Read/Write in its import settings.", skin);
            }
            _told = true;
            _character.AlwaysSeen = _dressed.Count > 0;
        }

        void Undress()
        {
            foreach (Dressed each in _dressed) each.Remove();
            _dressed.Clear();
            _character.AlwaysSeen = false;
        }

        // --- Lines ---

        readonly DebugLines _lines = new();
        MotionDebugDraw? _draw;
        readonly List<(float time, Vector3 at)> _history = new();
        readonly Vector3[] _points = new Vector3[Samples];
        readonly List<Vector3> _past = new();

        void Draw()
        {
            _lines.Clear();
            _draw ??= new MotionDebugDraw(_lines);
            _draw.Values.Clear();
            if (_character.Matcher is { Clip: >= 0 } matcher)
            {
                if (Has(MotionDebugLayers.Modules))
                {
                    _draw.ArrowScale = ArrowScale;
                    foreach (MotionModule module in _character.Modules) module.OnDrawDebug(_draw);
                }
                RootPose body = _character.RenderedRoot;
                Vector3 ground = body.Position.ToUnity();
                _history.Add((Time.time, ground));
                if (_history.Count > 1 && Vector3.Distance(_history[^2].at, ground) > 1.5f) _history.RemoveRange(0, _history.Count - 1);
                while (Time.time - _history[0].time > Past) _history.RemoveAt(0);

                (float first, float last) = Range(matcher.Data.Database.Schema);
                if (Has(MotionDebugLayers.History)) History();
                if (Has(MotionDebugLayers.Match)) Match(matcher, body, first, last);
                if (_character.Input is { } source)
                {
                    if (Has(MotionDebugLayers.Query)) Query(matcher, source, last);
                    if (Has(MotionDebugLayers.Velocity)) Velocity(source);
                }
                if (Has(MotionDebugLayers.PoseFeatures)) Features(matcher, body);
                if (Has(MotionDebugLayers.FootLocking))
                {
                    FootState feet = _character.Feet;
                    if (feet.LeftPlanted) _lines.Ring(new Vector3(feet.Left.x, ground.y + Above, feet.Left.z), 0.12f, LockColor, Wide);
                    if (feet.RightPlanted) _lines.Ring(new Vector3(feet.Right.x, ground.y + Above, feet.Right.z), 0.12f, LockColor, Wide);
                }
                if (Has(MotionDebugLayers.RootOffset) && Vector3.Distance(transform.position, ground) > 0.01f)
                {
                    _lines.Line(transform.position + Vector3.up * Above, ground + Vector3.up * Above, OffsetColor, Narrow);
                    _lines.Point(transform.position + Vector3.up * Above, OffsetColor, 0.03f);
                }
            }
            _lines.Render(name + " (debug lines)", _lineShader != null ? _lineShader : Shader.Find("Hidden/Posefinder/Debug Lines"));
        }

        static (float first, float last) Range(Schema schema)
        {
            float first = 0f;
            foreach (Channel channel in schema.Channels)
                if (channel.Kind == ChannelKind.TrajectoryPosition) first = Mathf.Min(first, channel.Time);
            return (first, schema.Furthest);
        }

        void History()
        {
            if (_history.Count < 2) return;
            _past.Clear();
            foreach ((_, Vector3 at) in _history) _past.Add(at + Vector3.up * (Above * 0.6f));
            _lines.Curve(_past, _past.Count, HistoryColor, Wide, 0f, 1f);
        }

        void Query(Matcher matcher, IMotionInput source, float last)
        {
            for (int i = 0; i < Samples; i++) _points[i] = source.At(last * i / (Samples - 1f)).Position.ToUnity() + Vector3.up * (Above * 1.6f);
            _lines.Curve(_points, Samples, QueryColor, Wide, 1f, 1f);
            foreach (Channel channel in matcher.Data.Database.Schema.Channels)
                if (channel.Kind == ChannelKind.TrajectoryPosition && channel.Time > 0f) Sample(source.At(channel.Time), QueryColor, Above * 1.6f, 0.045f);
        }

        void Match(Matcher matcher, RootPose body, float first, float last)
        {
            ClipRange clip = matcher.ClipRange;
            int now = matcher.NearestFrame;
            RootPose from = matcher.Data.Root[now];
            // Relative to the character, so that the filter does not cause a lag during steady movement.
            RootPose Local(float time)
            {
                float frame = Mathf.Clamp(now + time * clip.FrameRate, clip.Start, clip.End - 1);
                int a = Mathf.Min((int)frame, clip.End - 2);
                RootPose x = from.To(matcher.Data.Root[a]), y = from.To(matcher.Data.Root[a + 1]);
                return new RootPose(System.Numerics.Vector3.Lerp(x.Position, y.Position, frame - a) * matcher.Scale, x.Yaw + (y.Yaw - x.Yaw) * (frame - a));
            }
            float share = _matchTime > 0f && Time.time - _matchTime < 0.25f && _matchSmoothing > 0f ? 1f - Mathf.Exp((_matchTime - Time.time) / _matchSmoothing) : 1f;
            _matchTime = Time.time;
            for (int i = 0; i < Samples; i++)
            {
                RootPose at = Local(Mathf.Lerp(first, last, i / (Samples - 1f))), was = _match[i];
                _match[i] = new RootPose(System.Numerics.Vector3.Lerp(was.Position, at.Position, share), was.Yaw + Mathf.DeltaAngle(was.Yaw * Mathf.Rad2Deg, at.Yaw * Mathf.Rad2Deg) * Mathf.Deg2Rad * share);
            }
            RootPose World(RootPose local)
            {
                RootPose at = body.Then(local);
                return new RootPose(new System.Numerics.Vector3(at.Position.X, body.Position.Y, at.Position.Z), at.Yaw);
            }
            for (int i = 0; i < Samples; i++) _points[i] = World(_match[i]).Position.ToUnity() + Vector3.up * Above;
            _lines.Curve(_points, Samples, MatchColor, Wide, 0.35f, 1f);
            foreach (Channel channel in matcher.Data.Database.Schema.Channels)
            {
                if (channel.Kind != ChannelKind.TrajectoryPosition) continue;
                float at = Mathf.InverseLerp(first, last, channel.Time) * (Samples - 1f);
                int i = Mathf.Min((int)at, Samples - 2);
                RootPose x = _match[i], y = _match[i + 1];
                Sample(World(new RootPose(System.Numerics.Vector3.Lerp(x.Position, y.Position, at - i), x.Yaw + (y.Yaw - x.Yaw) * (at - i))), MatchColor, Above, 0.038f);
            }
        }

        readonly RootPose[] _match = new RootPose[Samples];
        float _matchTime;

        /// <summary>A sampled time of a trajectory: its position and heading.</summary>
        void Sample(RootPose at, Color color, float above, float radius)
        {
            Vector3 point = at.Position.ToUnity() + Vector3.up * above;
            _lines.Point(point, color, radius);
            _lines.Arrow(point, at.Rotation() * Vector3.forward * 0.16f, color, Narrow);
        }

        void Velocity(IMotionInput source)
        {
            // The offset is long enough for the acceleration to be complete and short enough for the direction to be current on a curve.
            const float Step = 0.05f, last = 0.25f;
            Vector3 hips = Hips, now = _character.RootVelocity;
            Vector3 wanted = ((source.At(last).Position - source.At(last - Step).Position) / Step).ToUnity();
            now.y = wanted.y = 0f;
            _lines.Arrow(hips, now * ArrowScale, VelocityColor, Wide);
            _lines.Arrow(hips + Vector3.up * 0.07f, wanted * ArrowScale, DesiredColor, Wide);
        }

        Vector3 Hips => GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips).position;

        void Features(Matcher matcher, RootPose body)
        {
            Database db = matcher.Data.Database;
            Schema schema = db.Schema;
            int row = matcher.NearestFrame * schema.Stride;
            Vector3 Read(int channel)
            {
                int at = schema.Offset(channel);
                float Of(int i) => db.Scale[i] > 0f ? db.Rows[row + i] / db.Scale[i] + db.Mean[i] : db.Mean[i];
                return new Vector3(Of(at), Of(at + 1), Of(at + 2)) * matcher.Scale;
            }
            for (int c = 0; c < schema.Channels.Count; c++)
            {
                Channel position = schema.Channels[c];
                if (position.Kind != ChannelKind.BonePosition) continue;
                Vector3 at = body.ToWorldPoint(Read(c).ToNumerics()).ToUnity();
                _lines.Point(at, FeatureColor, 0.036f);
                for (int v = 0; v < schema.Channels.Count; v++)
                    if (schema.Channels[v].Kind == ChannelKind.BoneVelocity && schema.Channels[v].Bone == position.Bone)
                        _lines.Arrow(at, body.ToWorldDirection(Read(v).ToNumerics()).ToUnity() * ArrowScale, FeatureColor, Narrow);
            }
        }

        // --- Text ---

        /// <summary>Labels and colors of the legend.</summary>
        public static readonly (MotionDebugLayers layer, string name, Color color)[] Colors =
        {
            (MotionDebugLayers.Query, "Query trajectory", QueryColor), (MotionDebugLayers.Match, "Matched trajectory", MatchColor), (MotionDebugLayers.History, "Path history", HistoryColor),
            (MotionDebugLayers.Velocity, "Current velocity", VelocityColor), (MotionDebugLayers.Velocity, "Desired velocity", DesiredColor), (MotionDebugLayers.PoseFeatures, "Pose features", FeatureColor),
            (MotionDebugLayers.FootLocking, "Locked foot", LockColor), (MotionDebugLayers.RootOffset, "Root offset", OffsetColor),
        };

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || _character.Matcher is not { Clip: >= 0 } matcher) return;
            const float Line = 18f, Width = 330f;
            var plain = new GUIStyle(GUI.skin.label) { fontSize = 12, padding = new RectOffset(), alignment = TextAnchor.MiddleLeft, normal = { textColor = new Color(0.86f, 0.88f, 0.91f) } };
            var title = new GUIStyle(plain) { fontStyle = FontStyle.Bold, normal = { textColor = Color.white } };
            var number = new GUIStyle(plain) { alignment = TextAnchor.MiddleRight };
            if (IsFirstWith(MotionDebugLayers.Legend)) Legend(plain, Line);
            if (!IsFirstWith(MotionDebugLayers.Panel)) return;

            IReadOnlyList<Candidate> closest = Closest();
            IReadOnlyList<(string channel, float cost)> costs = Costs();
            var row = new Rect(24f, 22f, Width, Line);
            int values = _draw?.Values.Count ?? 0;
            Fill(new Rect(12f, 12f, Width + 24f, (14.5f + closest.Count + costs.Count + (values > 0 ? values + 1.5f : 0f)) * Line + 20f), new Color(0.07f, 0.08f, 0.10f, 0.82f));
            void Text(string text, GUIStyle style, string right = "")
            {
                style.Draw(row, text, false, false, false, false);
                if (right.Length > 0) number.Draw(row, right, false, false, false, false);
                row.y += Line;
            }
            void Bar(string name, float share, Color color, string right)
            {
                Fill(new Rect(row.x + 130f, row.y + 5f, 140f, 8f), new Color(1f, 1f, 1f, 0.10f));
                Fill(new Rect(row.x + 130f, row.y + 5f, 140f * Mathf.Clamp01(share), 8f), color);
                Text(name, plain, right);
            }

            ClipRange clip = matcher.ClipRange;
            Text(clip.Name, title, $"{(matcher.Frame - clip.Start) / clip.FrameRate:F2} s");
            Text("Playback rate", plain, $"{_character.Stride.Playback:F2}");
            Text("Stride scale", plain, $"{_character.Stride.Length:F2}");
            row.y += Line * 0.5f;
            Text("Layer weights", title);
            MotionPoseLayer? layer = _character.PoseLayer;
            foreach ((string name, HumanBodyBones first, HumanBodyBones last) in WeightRows)
            {
                float share = layer != null ? layer.AverageWeight(first, last) : 0f;
                Bar(name, share, share < 0.5f ? Color.Lerp(Search, Half, share * 2f) : Color.Lerp(Half, Clip, share * 2f - 1f), $"{share:F2}");
            }
            row.y += Line * 0.5f;
            Text("Candidates", title, "Cost");
            float worst = 1e-3f;
            foreach (Candidate candidate in closest) worst = Mathf.Max(worst, candidate.Cost);
            foreach (Candidate candidate in closest)
            {
                Fill(new Rect(row.x - 8f, row.y + 3f, 3f, Line - 6f), Heat(candidate.Cost / worst));
                Text($"{candidate.Clip}, {candidate.Time:F2} s", plain, $"{candidate.Cost:F2}");
            }
            row.y += Line * 0.5f;
            Text("Cost per channel", title, $"{matcher.LastResult.Cost:F2}");
            float most = 0.5f;
            foreach ((_, float cost) in costs) most = Mathf.Max(most, cost);
            foreach ((string channel, float cost) in costs) Bar(channel, cost / most, Heat(cost / most), $"{cost:F2}");
            if (values == 0) return;
            row.y += Line * 0.5f;
            Text("Modules", title);
            foreach ((string name, string value) in _draw!.Values) Text(name, plain, value);
        }

        /// <summary>Rows of the panel, each with the average weight of a range of bones.</summary>
        static readonly (string name, HumanBodyBones first, HumanBodyBones last)[] WeightRows =
        {
            ("Head", HumanBodyBones.Head, HumanBodyBones.Head), ("Torso", HumanBodyBones.Spine, HumanBodyBones.Spine),
            ("Left arm", HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftUpperArm), ("Right arm", HumanBodyBones.RightUpperArm, HumanBodyBones.RightUpperArm),
            ("Left fingers", HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftLittleDistal), ("Right fingers", HumanBodyBones.RightThumbProximal, HumanBodyBones.RightLittleDistal),
            ("Left leg", HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftUpperLeg), ("Right leg", HumanBodyBones.RightUpperLeg, HumanBodyBones.RightUpperLeg),
        };

        /// <summary>Color scale from green for low to red for high costs.</summary>
        static Color Heat(float share) => Color.HSVToRGB(Mathf.Lerp(0.36f, 0f, share), 0.72f, 0.86f);

        void Legend(GUIStyle style, float line)
        {
            int count = 0;
            foreach ((MotionDebugLayers layer, _, _) in Colors) if (Has(layer)) count++;
            if (count == 0) return;
            var row = new Rect(Screen.width - 172f, 22f, 150f, line);
            Fill(new Rect(row.x - 12f, 12f, 172f, count * line + 20f), new Color(0.07f, 0.08f, 0.10f, 0.82f));
            foreach ((MotionDebugLayers layer, string name, Color color) in Colors)
            {
                if (!Has(layer)) continue;
                Fill(new Rect(row.x, row.y + line * 0.5f - 1.5f, 18f, 3f), color);
                style.Draw(new Rect(row.x + 26f, row.y, row.width, line), name, false, false, false, false);
                row.y += line;
            }
        }

        static void Fill(Rect at, Color color)
        {
            Color was = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(at, Texture2D.whiteTexture);
            GUI.color = was;
        }
    }
}
