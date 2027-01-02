#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Posefinder.Unity
{
    /// <summary>Baked motion matching database. Created by the bake of a Motion Source.</summary>
    [PreferBinarySerialization]
    public sealed class MotionDatabase : ScriptableObject
    {
        [Serializable]
        struct BakedChannel
        {
            public ChannelKind kind;
            public int bone;
            public float time;
            public float weight;
        }

        [Serializable]
        struct BakedClip
        {
            public string name;
            public float frameRate;
            public bool loops;
            public int start, end;
        }

        [Serializable]
        struct BakedEvent
        {
            public int frame, id;
        }

        [SerializeField, HideInInspector] string[] _bones = Array.Empty<string>();
        [SerializeField, HideInInspector] BakedChannel[] _channels = Array.Empty<BakedChannel>();
        [SerializeField, HideInInspector] BakedClip[] _clips = Array.Empty<BakedClip>();
        [SerializeField, HideInInspector] float[] _rows = Array.Empty<float>();
        [SerializeField, HideInInspector] ulong[] _tags = Array.Empty<ulong>();
        [SerializeField, HideInInspector] float[] _mean = Array.Empty<float>();
        [SerializeField, HideInInspector] float[] _scale = Array.Empty<float>();
        [SerializeField, HideInInspector] bool _hasPreference;
        [SerializeField, HideInInspector] int _poseWidth;
        [SerializeField, HideInInspector] ushort[] _poses = Array.Empty<ushort>();
        [SerializeField, HideInInspector] float[] _poseMin = Array.Empty<float>();
        [SerializeField, HideInInspector] float[] _poseStep = Array.Empty<float>();
        /// <summary>Position and yaw of the root, four values per frame.</summary>
        [SerializeField, HideInInspector] float[] _root = Array.Empty<float>();
        [SerializeField, HideInInspector] byte[] _contacts = Array.Empty<byte>();
        [SerializeField, HideInInspector] BakedEvent[] _events = Array.Empty<BakedEvent>();
        [SerializeField, HideInInspector] string[] _tagNames = Array.Empty<string>();
        [SerializeField, HideInInspector] string[] _eventNames = Array.Empty<string>();
        [SerializeField, HideInInspector] float _humanScale = 1f;
        [SerializeField, HideInInspector] string _bakedWith = "";

        MotionData? _data;
        PoseTable? _table;
        DatabaseView _view;
        PoseView _poseView;
        readonly List<GCHandle> _pins = new List<GCHandle>();

        public bool IsBaked => _clips.Length > 0;
        public IReadOnlyList<string> TagNames => _tagNames;
        public IReadOnlyList<string> EventNames => _eventNames;
        /// <summary><see cref="Animator.humanScale"/> of the source model.</summary>
        public float HumanScale => _humanScale;
        public int PoseWidth => _poseWidth;
        /// <summary>Hash of the bake settings, used to detect changes.</summary>
        public string BakedWith => _bakedWith;
        /// <summary>Memory use of the loaded data in bytes.</summary>
        public long Size => _rows.LongLength * 4 + _tags.LongLength * 8 + _poses.LongLength * 2 + _root.LongLength * 4 + _contacts.LongLength;

        public MotionData Data
        {
            get
            {
                Load();
                return _data!;
            }
        }

        /// <summary>Unmanaged view for jobs. Valid until the asset is unloaded or baked again.</summary>
        public DatabaseView View
        {
            get
            {
                Load();
                return _view;
            }
        }

        public PoseView Poses
        {
            get
            {
                Load();
                return _poseView;
            }
        }

        /// <summary>Whether the database contains a tag.</summary>
        public bool HasTag(string name) => Array.IndexOf(_tagNames, name) >= 0;

        /// <summary>Bit mask of the tags in a comma-separated list. Names the database does not contain are ignored.</summary>
        public ulong AnyTag(string? names)
        {
            ulong tags = 0;
            if (!string.IsNullOrWhiteSpace(names)) foreach (string name in names!.Split(',')) if (HasTag(name.Trim())) tags |= Tags(name.Trim());
            return tags;
        }

        /// <summary>Bit mask of tags given by name.</summary>
        public ulong Tags(params string[] names)
        {
            ulong tags = 0;
            foreach (string name in names)
            {
                int at = Array.IndexOf(_tagNames, name);
                if (at < 0) throw new ArgumentException($"{this.name} does not contain the tag \"{name}\". Available tags: {string.Join(", ", _tagNames)}.");
                tags |= 1UL << at;
            }
            return tags;
        }

        /// <summary>Stores the result of a bake.</summary>
        public void Store(MotionData data, PoseTable poses, IReadOnlyList<string> tagNames, IReadOnlyList<string> eventNames, float humanScale, string bakedWith)
        {
            Unload();
            Database db = data.Database;
            _bones = Copy(db.Schema.Bones);
            _channels = new BakedChannel[db.Schema.Channels.Count];
            for (int i = 0; i < _channels.Length; i++)
            {
                Channel c = db.Schema.Channels[i];
                _channels[i] = new BakedChannel { kind = c.Kind, bone = c.Bone, time = c.Time, weight = c.Weight };
            }
            _clips = new BakedClip[db.Clips.Count];
            for (int i = 0; i < _clips.Length; i++)
            {
                ClipRange c = db.Clips[i];
                _clips[i] = new BakedClip { name = c.Name, frameRate = c.FrameRate, loops = c.Loops, start = c.Start, end = c.End };
            }
            _hasPreference = db.Schema.HasPreference;
            _rows = db.Rows;
            _tags = db.Tags;
            _mean = db.Mean;
            _scale = db.Scale;
            _poseWidth = poses.Width;
            _poses = poses.Values;
            _poseMin = poses.Min;
            _poseStep = poses.Step;
            _root = new float[data.Root.Length * 4];
            for (int i = 0; i < data.Root.Length; i++)
            {
                RootPose root = data.Root[i];
                _root[i * 4] = root.Position.X;
                _root[i * 4 + 1] = root.Position.Y;
                _root[i * 4 + 2] = root.Position.Z;
                _root[i * 4 + 3] = root.Yaw;
            }
            _contacts = data.Contacts;
            _events = new BakedEvent[data.Events.Count];
            for (int i = 0; i < _events.Length; i++) _events[i] = new BakedEvent { frame = data.Events[i].Frame, id = data.Events[i].Id };
            _tagNames = Copy(tagNames);
            _eventNames = Copy(eventNames);
            _humanScale = humanScale;
            _bakedWith = bakedWith;
        }

        static string[] Copy(IReadOnlyList<string> from)
        {
            var to = new string[from.Count];
            for (int i = 0; i < to.Length; i++) to[i] = from[i];
            return to;
        }

        unsafe void Load()
        {
            if (_data != null) return;
            if (!IsBaked) throw new InvalidOperationException($"{name} has not been baked.");
            var channels = new Channel[_channels.Length];
            for (int i = 0; i < channels.Length; i++)
            {
                BakedChannel c = _channels[i];
                channels[i] = c.kind switch
                {
                    ChannelKind.BonePosition => Channel.BonePosition(c.bone, c.weight),
                    ChannelKind.BoneVelocity => Channel.BoneVelocity(c.bone, c.weight),
                    ChannelKind.TrajectoryPosition => Channel.TrajectoryPosition(c.time, c.weight),
                    ChannelKind.TrajectoryFacing => Channel.TrajectoryFacing(c.time, c.weight),
                    _ => Channel.RootVelocity(c.weight),
                };
            }
            var clips = new ClipRange[_clips.Length];
            for (int i = 0; i < clips.Length; i++)
                clips[i] = new ClipRange(_clips[i].name, _clips[i].frameRate, _clips[i].loops, _clips[i].start, _clips[i].end);
            var db = new Database(new Schema(_bones, channels, _hasPreference), clips, _rows, _tags, _mean, _scale);
            var root = new RootPose[db.FrameCount];
            for (int i = 0; i < root.Length; i++)
                root[i] = new RootPose(new System.Numerics.Vector3(_root[i * 4], _root[i * 4 + 1], _root[i * 4 + 2]), _root[i * 4 + 3]);
            var events = new MotionEvent[_events.Length];
            for (int i = 0; i < events.Length; i++) events[i] = new MotionEvent(_events[i].frame, _events[i].id);
            _table = new PoseTable(_poseWidth, _poses, _poseMin, _poseStep);

            _view = new DatabaseView
            {
                Rows = (float*)Pin(db.Rows), Tags = (ulong*)Pin(db.Tags), SmallBoxes = (float*)Pin(db.SmallBoxes),
                LargeBoxes = (float*)Pin(db.LargeBoxes), SmallTags = (ulong*)Pin(db.SmallTags), LargeTags = (ulong*)Pin(db.LargeTags),
                FrameCount = db.FrameCount, Stride = db.Schema.Stride,
            };
            _poseView = new PoseView
            {
                Values = (ushort*)Pin(_table.Values), Min = (float*)Pin(_table.Min), Step = (float*)Pin(_table.Step), Width = _table.Width,
            };
            _data = new MotionData(db, root, _contacts, events);
        }

        unsafe void* Pin(Array array)
        {
            GCHandle pin = GCHandle.Alloc(array, GCHandleType.Pinned);
            _pins.Add(pin);
            return (void*)pin.AddrOfPinnedObject();
        }

        void Unload()
        {
            foreach (GCHandle pin in _pins) pin.Free();
            _pins.Clear();
            _data = null;
            _table = null;
            _view = default;
            _poseView = default;
        }

        void OnDisable() => Unload();
    }
}
