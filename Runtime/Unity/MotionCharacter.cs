#nullable enable
using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Posefinder.Unity
{
    /// <summary>Input of a character: the predicted trajectory and the tags of the selectable clips. Implemented by a component next to the <see
    /// cref="MotionCharacter"/>, or assigned to <see cref="MotionCharacter.Input"/>.</summary>
    public interface IMotionInput : ITrajectory
    {
        /// <summary>Condition on the tags of the selectable frames.</summary>
        TagFilter Filter { get; }
    }

    /// <summary>Determines what moves the root of the character.</summary>
    public enum MovementMode
    {
        /// <summary>The game moves the transform. The rendered root follows within the limits of <see cref="MotionCharacter.RootOffset"/>.</summary>
        Simulation,
        /// <summary>The root motion of the clips moves the transform.</summary>
        RootMotion,
        /// <summary>The root motion of the clips moves the transform, which is pulled toward the position given by the game.</summary>
        Blended,
    }

    /// <summary>Determines the playback rate of a clip selected by the game while <see cref="MovementMode.Simulation"/> is active.</summary>
    public enum PathTiming
    {
        /// <summary>The game continues to move the transform. The clip is played at the frame that corresponds to its position.</summary>
        Simulation,
        /// <summary>The clip is played at its captured rate and moves the transform along its path.</summary>
        Clip,
    }

    /// <summary>Corrections of the recorded motion that assume a character on its feet.</summary>
    [Flags]
    public enum MotionFeature
    {
        None = 0,
        /// <summary>See <see cref="MotionCharacter.WarpStride"/>.</summary>
        StrideWarping = 1,
        /// <summary>See <see cref="MotionCharacter.LockFeet"/>.</summary>
        FootLocking = 2,
        /// <summary>Rotation of the pelvis toward the aim direction, see <see cref="MotionPoseLayer.HipTwist"/>.</summary>
        HipTwist = 4,
    }

    /// <summary>A movement state that disables corrections, for example hovering without foot locking. It is active while the input requests clips with one of its
    /// tags.</summary>
    [Serializable]
    public struct MotionState
    {
        [Tooltip("The state is active while the input requests clips with one of these comma-separated tags, for example hover.")]
        public string Tags;
        [Tooltip("Corrections that are not applied in this state.")]
        public MotionFeature Disabled;

        public MotionState(string tags, MotionFeature disabled) => (Tags, Disabled) = (tags, disabled);
    }

    /// <summary>Animates a Humanoid by motion matching: selects poses from a <see cref="MotionDatabase"/> and applies them with stride warping and foot
    /// locking.</summary>
    [RequireComponent(typeof(Animator))]
    [AddComponentMenu("Posefinder/Motion Character")]
    public sealed unsafe class MotionCharacter : MonoBehaviour
    {
        [Tooltip("Baked database the poses are selected from.")]
        [SerializeField] MotionDatabase? _database;
        [Tooltip("Clips with one of these comma-separated tags are not selected. Only used if no component implements IMotionInput.")]
        [SerializeField] string _excludedTags = "";
        [Tooltip("Simulation: the game moves the transform and the animation follows. Root Motion: the clips move the transform. Blended: the clips move the transform, which is pulled toward the position given by the game.")]
        [SerializeField] MovementMode _movement = MovementMode.Simulation;
        [Tooltip("Offset between the simulated and the rendered root.")]
        [SerializeField] RootOffsetSettings _rootOffset = RootOffsetSettings.Default;
        [Tooltip("Time in seconds in which half of the distance to the position given by the game is covered.")]
        [SerializeField, Min(0.01f)] float _blendHalfLife = 0.2f;
        [SerializeField] MatcherSettings _poseSearch = MatcherSettings.Default;
        [Tooltip("Adapts the length, direction and playback rate of the steps to the velocity of the character.")]
        [SerializeField] bool _warpStride = true;
        [SerializeField] StrideWarpSettings _strideWarping = StrideWarpSettings.Default;
        [Tooltip("Locks the feet to the ground during contacts, which prevents foot sliding.")]
        [SerializeField] bool _lockFeet = true;
        [SerializeField] FootLockSettings _footLocking = FootLockSettings.Default;
        [Tooltip("Movement states that disable corrections, for example hovering or crawling. Other states need no entry.")]
        [SerializeField] List<MotionState> _states = new();
        [Tooltip("Skips the animation of characters that are not visible to any camera. Disable it if the bones are needed regardless, for example for hit detection on a server.")]
        [SerializeField] bool _cullWhenInvisible = true;

        Animator _animator = null!;
        PlayableGraph _graph;
        AnimationScriptPlayable _playable, _feetPlayable;
        NativeArray<MuscleHandle> _muscles;
        NativeArray<float> _pose, _blendMemory;
        NativeArray<DrawnState> _state;
        MotionDatabase? _shown;
        IMotionInput? _input;
        readonly List<int> _events = new List<int>();
        RootPose _last, _body, _root, _rootBefore;
        /// <summary>Velocity of the simulated root in the space of the rendered root, in metres per second.</summary>
        System.Numerics.Vector2 _rootSpeed;
        /// <summary>Vertical velocity of the simulated root in metres per second.</summary>
        float _climbing;
        RootOffset _offset;
        float _clipTurn;
        bool _hasLast, _restart = true;
        int _step, _seenCuts;
        Stride _stride = Stride.None;
        WarpedPath? _path;
        PathTiming _pace;
        int _pathStart;
        /// <summary>Vertical offset of the rendered root while a clip is played along a path.</summary>
        float _lift;

        /// <summary>Whether a <see cref="MotionGroup"/> of the scene updates the character.</summary>
        internal bool Grouped;
        /// <summary>Whether the component is enabled.</summary>
        internal bool IsOn;
        /// <summary>Set by the debug view, which renders copies of the meshes.</summary>
        internal bool AlwaysSeen;
        /// <summary>Index within the group. Used to distribute searches over several frames.</summary>
        internal int Turn
        {
            set
            {
                _turn = value;
                _phase = value * 0.618034f % 1f;
                if (Matcher != null) Matcher.Phase = _phase;
            }
        }

        Renderer[]? _meshes;
        int _turn;
        float _phase, _waited, _dt, _size, _human;
        bool _stepped, _poses, _rested, _posing = true, _unposed;

        public Matcher? Matcher { get; private set; }
        public MotionDatabase? Database => _shown;
        public MovementMode Movement { get => _movement; set => _movement = value; }
        /// <summary>Limits of the offset between the simulated and the rendered root. Can be changed at any time.</summary>
        public RootOffsetSettings RootOffset { get => _rootOffset; set => _rootOffset = value; }
        /// <summary>The rendered root in world space. The transform stays at the simulated root.</summary>
        public RootPose RenderedRoot => _body;
        public bool WarpStride { get => _warpStride; set => _warpStride = value; }
        public bool LockFeet { get => _lockFeet; set => _lockFeet = value; }
        /// <summary>Movement states that disable corrections. The states whose tags are requested by the input are combined.</summary>
        public IReadOnlyList<MotionState> States => _states;
        /// <summary>Replaces the movement states.</summary>
        public void SetStates(IReadOnlyList<MotionState> states)
        {
            _states = new List<MotionState>(states);
            _statesOf = null;
        }
        /// <summary>Corrections the game disables at runtime, in addition to those of the current state.</summary>
        public MotionFeature DisabledFeatures { get; set; }

        /// <summary>Corrections that are disabled in this step.</summary>
        MotionFeature _off;
        ulong[] _stateTags = Array.Empty<ulong>();
        MotionDatabase? _statesOf;
        internal bool Applies(MotionFeature feature) => (_off & feature) == 0;

        void FindState()
        {
            _off = DisabledFeatures;
            if (_states.Count == 0) return;
            if (_statesOf != _shown || _stateTags.Length != _states.Count)
            {
                _statesOf = _shown;
                _stateTags = _states.ConvertAll(each => _shown!.AnyTag(each.Tags)).ToArray();
            }
            TagFilter requested = _input!.Filter;
            for (int i = 0; i < _stateTags.Length; i++) if (_stateTags[i] != 0 && requested.Requires(_stateTags[i])) _off |= _states[i].Disabled;
        }
        /// <summary>Whether characters that are not visible are not animated. Clips continue to advance if <see cref="EventTriggered"/> has listeners.</summary>
        public bool CullWhenInvisible { get => _cullWhenInvisible; set => _cullWhenInvisible = value; }
        /// <summary>Number of frames between two pose updates. 1 updates every frame, 2 every second frame. 0 suspends the character.</summary>
        public int PoseInterval { get; set; } = 1;
        /// <summary>Has to be called after renderers were added or removed at runtime. They are used by <see cref="CullWhenInvisible"/>.</summary>
        public void RefreshRenderers() => _meshes = null;
        public MatcherSettings PoseSearch
        {
            get => _poseSearch;
            set
            {
                _poseSearch = value;
                if (Matcher != null) Matcher.Settings = value;
            }
        }
        public Stride Stride => _stride;
        public FootState Feet => _state.IsCreated ? _state[0].Feet : default;
        /// <summary>Distance in metres by which the pelvis is currently lowered to reach the locked feet.</summary>
        public float PelvisOffset => _state.IsCreated ? _state[0].Lowered : 0f;
        /// <summary>Whether a clip selected by the game is playing, see <see cref="Play"/>.</summary>
        public bool IsPlaying => _path != null;
        /// <summary>The graph of this character. A <see cref="MotionModule"/> inserts playables into it.</summary>
        public PlayableGraph Graph => _graph;
        /// <summary>Yaw of the pelvis relative to the simulated root in radians, for example in the stance of an archer. The search selects clips that move in this
        /// orientation. Only used in <see cref="MovementMode.Simulation"/>.</summary>
        public float HipYaw { get; set; }
        /// <summary>Target of <see cref="HipYaw"/>, used for the prediction of the trajectory.</summary>
        public float HipYawTarget { get; set; }
        /// <summary>Time in seconds in which half of the rotation to the target is covered.</summary>
        public float HipYawHalfLife { get; set; } = 0.12f;
        /// <summary>Reduces the root offset. 0 applies the limits of <see cref="RootOffset"/>, 1 renders the character at the simulated root.</summary>
        public float RootLock { get; set; }
        /// <summary>Invoked with the name of an event when the current clip passes it.</summary>
        public event Action<string>? EventTriggered;

        /// <summary>Input of the character. By default the <see cref="IMotionInput"/> component on the same object.</summary>
        public IMotionInput? Input { get => _input; set => _input = value; }

        readonly TurnedWay _turned = new();

        /// <summary>The pose layer of this character, if there is one.</summary>
        internal MotionPoseLayer? PoseLayer;
        /// <summary>A layered clip controls the lower body. No searches are executed meanwhile. Afterwards the search continues from the rendered pose.</summary>
        internal bool GameLegs;
        /// <summary>Set while the character is in the air: the rendered root follows the simulated root without warping, feet are not locked, and the clip is played
        /// at <see cref="AirborneRate"/>.</summary>
        internal bool Airborne;
        internal float AirborneRate = 1f;
        /// <summary>Tags of clips that are only played by a module and not selected by the pose search.</summary>
        internal ulong ReservedTags;
        /// <summary>Weights of the foot targets of the pose search, left and right.</summary>
        internal Vector2 FeetShare = Vector2.one;
        /// <summary>Weight of the periodic vertical movement of the body.</summary>
        internal float Bob = 1f;
        internal DrawnState* State => (DrawnState*)_state.GetUnsafePtr();
        /// <summary>Velocity of the simulated root in the last step, in world space.</summary>
        public Vector3 RootVelocity => _root.ToWorldDirection(new System.Numerics.Vector3(_rootSpeed.X, _climbing, _rootSpeed.Y)).ToUnity();
        /// <summary>Whether the root follows the path of a clip, for example over an obstacle.</summary>
        internal bool HasPath => _path != null && Matcher is { Clip: >= 0 };
        /// <summary>Time in seconds until the end of the clip that moves the root.</summary>
        internal float PathLeft => Mathf.Max(0f, (Matcher!.HeldUntil - Matcher.Frame) / Matcher.ClipRange.FrameRate);
        /// <summary>Root pose on the path after a time in seconds, or before it if the time is negative.</summary>
        internal RootPose PathAt(float time)
            => _path!.At(Mathf.Min(Matcher!.Frame + time * Matcher.ClipRange.FrameRate, Matcher.HeldUntil) - _pathStart);
        /// <summary>Yaw of the rendered pelvis relative to its target in radians.</summary>
        internal float PelvisTurn => _state.IsCreated && !_gameLegs ? _state[0].PelvisTurn * Mathf.Deg2Rad : 0f;

        /// <summary>World yaw of the pelvis in the last rendered frame in radians.</summary>
        internal float DrawnHips => RestPose.Angles(_hips.rotation * _hipsStraight).x * Mathf.Deg2Rad;

        Transform _hips = null!;
        Quaternion _hipsStraight;
        bool _gameLegs;
        System.Numerics.Vector3[] _boneNow = Array.Empty<System.Numerics.Vector3>(), _boneSpeed = Array.Empty<System.Numerics.Vector3>();
        bool _hasBones;

        void Awake()
        {
            _animator = GetComponent<Animator>();
            _input ??= GetComponent<IMotionInput>();
        }

        void OnEnable()
        {
            if (_database != null) SetDatabase(_database);
            IsOn = true;
            if (!Grouped) MotionGroup.Adopt(this);
        }

        void OnDisable()
        {
            IsOn = false;
            MotionGroup.Drop(this);
            if (_graph.IsValid()) _graph.Destroy();
            _chain.Clear();
            foreach (MotionModule module in _modules) if (module.IsAttached) Detach(module);
            if (_muscles.IsCreated) _muscles.Dispose();
            if (_pose.IsCreated) _pose.Dispose();
            if (_blendMemory.IsCreated) _blendMemory.Dispose();
            if (_state.IsCreated) _state.Dispose();
            _shown = null;
            Matcher = null;
            _path = null;
            _lift = 0f;
            _restart = true;
            _hasLast = false;
            _posing = true;
            _stepped = _rested = _unposed = false;
            _waited = 0f;
        }

        /// <summary>Switches to another database. The current pose is blended.</summary>
        public void SetDatabase(MotionDatabase database)
        {
            if (!_animator.isHuman) throw new InvalidOperationException($"{name} requires a Humanoid avatar.");
            if (_graph.IsValid() && database.PoseWidth != _pose.Length)
                throw new InvalidOperationException($"{database.name} was baked with an incompatible version of this package. Bake it again.");
            _shown = database;
            if (Matcher == null) Matcher = new Matcher(database.Data) { Settings = _poseSearch, Phase = _phase };
            else Matcher.Use(database.Data);
            _human = _animator.humanScale;
            Measure();
            Matcher.Scale = _size / database.HumanScale;
            if (!_graph.IsValid()) Build(database);
            _searched = Array.ConvertAll(ToArray(database.Data.Database.Schema.Bones), bone => _animator.GetBoneTransform(Enum.Parse<HumanBodyBones>(bone)));
        }

        static string[] ToArray(IReadOnlyList<string> from)
        {
            var to = new string[from.Count];
            for (int i = 0; i < to.Length; i++) to[i] = from[i];
            return to;
        }

        /// <summary>The bones of the schema.</summary>
        Transform[] _searched = Array.Empty<Transform>();

        /// <summary>Determines the size of the character from the avatar and the scale of the transform.</summary>
        void Measure() => _size = _human * transform.lossyScale.y;

        /// <summary>Determines whether the character is updated in this frame, and whether a pose is applied.</summary>
        bool Due(ref float dt)
        {
            _waited += dt;
            // Clips that move the transform have to advance regardless of the visibility.
            bool seen = !_cullWhenInvisible || AlwaysSeen || _movement != MovementMode.Simulation || _path != null || _step < 2 || Seen();
            bool rests = PoseInterval <= 0 || !seen && EventTriggered == null;
            _poses = !rests && seen && (PoseInterval == 1 || _turn++ % PoseInterval == 0);
            if (_poses != _posing)
            {
                _posing = _poses;
                // In manual mode the bones keep their last pose.
                _graph.SetTimeUpdateMode(_poses ? DirectorUpdateMode.GameTime : DirectorUpdateMode.Manual);
                // A graph in manual mode is no longer scheduled. Changing the mode back does not schedule it again.
                if (_poses)
                {
                    _graph.Stop();
                    _graph.Play();
                }
            }
            if (rests)
            {
                _rested = true;
                return false;
            }
            if (seen && !_poses) return false;
            if (_rested)
            {
                foreach (MotionModule module in _modules) module.OnResumed(_waited - dt);
                NotifyTeleport();
                _rested = false;
            }
            else dt = Mathf.Min(_waited, 0.25f);
            _waited = 0f;
            if (_poses && _unposed)
            {
                // The character moved without pose updates, so the blend has no valid previous pose.
                _restart = true;
                foreach (MotionModule module in _modules) module.OnTeleported();
            }
            _unposed = !_poses;
            return true;
        }

        bool Seen()
        {
            _meshes ??= GetComponentsInChildren<Renderer>();
            foreach (Renderer mesh in _meshes) if (mesh != null && mesh.isVisible) return true;
            return _meshes.Length == 0;
        }

        void Build(MotionDatabase database)
        {
            var handles = new MuscleHandle[MuscleHandle.muscleHandleCount];
            MuscleHandle.GetMuscleHandles(handles);
            if (database.PoseWidth != PoseLayout.Joints + handles.Length)
                throw new InvalidOperationException($"{database.name} was baked with an incompatible version of this package. Bake it again.");
            _muscles = new NativeArray<MuscleHandle>(handles, Allocator.Persistent);
            _pose = new NativeArray<float>(database.PoseWidth, Allocator.Persistent);
            _state = new NativeArray<DrawnState>(1, Allocator.Persistent);
            _blendMemory = new NativeArray<float>(PoseBlend.Memory(database.PoseWidth), Allocator.Persistent);
            _state[0] = new DrawnState { Pose = (float*)_pose.GetUnsafePtr(), Blend = new PoseBlend((float*)_blendMemory.GetUnsafePtr(), database.PoseWidth) };

            _graph = PlayableGraph.Create($"Motion matching of {name}");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            _playable = AnimationScriptPlayable.Create(_graph, new MotionPoseJob { Muscles = _muscles, Memory = State });
            _feetPlayable = AnimationScriptPlayable.Create(_graph, new MotionFeetJob
            {
                Memory = State, Pelvis = Bind(HumanBodyBones.Hips), Leg = LegLength(), Spine = SpineHandles.Of(_animator),
                Left = Leg(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
                Right = Leg(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot),
            }, 1);
            AnimationPlayableOutput.Create(_graph, "Pose", _animator);
            _animator.applyRootMotion = false;
            _hips = _animator.GetBoneTransform(HumanBodyBones.Hips);
            _hipsStraight = Quaternion.Inverse(RestPose.Of(_animator, _hips));
            foreach (MotionModule module in _modules) Attach(module);
            Link();
            _graph.Play();
        }

        // --- Modules ---

        readonly List<MotionModule> _modules = new();
        readonly List<Playable> _chain = new();

        /// <summary>The enabled modules in execution order.</summary>
        public IReadOnlyList<MotionModule> Modules => _modules;
        /// <summary>Additional rotation of the torso, set by the game. The offsets of the modules are added to it.</summary>
        public TorsoOffset TorsoOffset { get; set; }

        internal void Add(MotionModule module)
        {
            if (_modules.Contains(module)) return;
            int at = _modules.Count;
            while (at > 0 && _modules[at - 1].Order > module.Order) at--;
            _modules.Insert(at, module);
            if (!_graph.IsValid()) return;
            Attach(module);
            Link();
        }

        internal void Remove(MotionModule module)
        {
            if (!_modules.Remove(module) || !module.IsAttached) return;
            Unlink();
            Detach(module);
            Link();
        }

        internal void Reattach(MotionModule module)
        {
            Unlink();
            Detach(module);
            Attach(module);
            Link();
        }

        void Attach(MotionModule module)
        {
            module.Playables = module.OnAttach(_graph);
            module.IsAttached = true;
        }

        void Detach(MotionModule module)
        {
            if (_graph.IsValid())
            {
                if (module.Playables.BeforeFootLocking.IsValid()) _graph.DestroySubgraph(module.Playables.BeforeFootLocking);
                if (module.Playables.AfterFootLocking.IsValid()) _graph.DestroySubgraph(module.Playables.AfterFootLocking);
            }
            module.Playables = default;
            module.IsAttached = false;
            module.OnDetach();
        }

        /// <summary>Connects pose, modules, foot locking and output.</summary>
        void Link()
        {
            Unlink();
            _chain.Add(_playable);
            foreach (MotionModule module in _modules) Append(module.Playables.BeforeFootLocking);
            Append(_feetPlayable);
            foreach (MotionModule module in _modules) Append(module.Playables.AfterFootLocking);
            _graph.GetOutputByType<AnimationPlayableOutput>(0).SetSourcePlayable(_chain[^1]);
        }

        void Append(Playable next)
        {
            if (!next.IsValid()) return;
            int input = next.GetInputCount() - 1;
            _graph.Connect(_chain[^1], 0, next, input);
            next.SetInputWeight(input, 1f);
            _chain.Add(next);
        }

        void Unlink()
        {
            for (int i = 1; i < _chain.Count; i++) _graph.Disconnect(_chain[i], _chain[i].GetInputCount() - 1);
            _chain.Clear();
        }

        TransformStreamHandle Bind(HumanBodyBones bone) => _animator.BindStreamTransform(_animator.GetBoneTransform(bone));

        float LegLength()
        {
            Vector3 knee = _animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg).position;
            return Vector3.Distance(_animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position, knee)
                + Vector3.Distance(knee, _animator.GetBoneTransform(HumanBodyBones.LeftFoot).position);
        }

        /// <summary>Has to be called after the character was moved discontinuously. Resets blending, trajectory history and foot locks.</summary>
        public void NotifyTeleport()
        {
            Matcher?.NotifyTeleport();
            foreach (MotionModule module in _modules) module.OnTeleported();
            _offset.Reset();
            _lift = 0f;
            _restart = true;
            _hasLast = false;
        }

        /// <summary>Plays a clip selected by the game, for example a traversal move. The pose search continues after its last frame or after a call to <see
        /// cref="Stop"/>.</summary>
        /// <param name="first">First frame in the database.</param>
        /// <param name="last">Last frame in the database.</param>
        /// <param name="path">Warped root path. Its frames are relative to the start of the clip.</param>
        /// <param name="pace">Whether the clip or the game moves the root during the clip.</param>
        public void Play(int first, int last, WarpedPath? path = null, PathTiming pace = PathTiming.Simulation)
        {
            if (Matcher == null) return;
            Matcher.Play(first, last);
            _path = path;
            _pace = _movement == MovementMode.Simulation ? pace : PathTiming.Clip;
            _pathStart = Matcher.ClipRange.Start;
        }

        public void Stop()
        {
            _path = null;
            if (Matcher != null && Matcher.IsHeld) Matcher.Release();
        }

        /// <summary>First part of a step: advances the clip, updates the root and queues a search if one is due.</summary>
        public void Begin(float dt, SearchBatch batch)
        {
            _stepped = Matcher != null && _shown != null && Due(ref dt);
            _dt = dt;
            if (!_stepped) return;
            if (!_gameLegs) Measure();
            _input ??= new TransformInput(transform, _shown!, _excludedTags);
            (_input as TransformInput)?.Look(dt);
            FindState();
            foreach (MotionModule module in _modules) module.BeforeSearch(dt);
            See(dt);
            RootPose stands = transform.ToRootPose();
            bool turns = _movement == MovementMode.Simulation && _path == null;
            _turned.Yaw = turns ? HipYaw : 0f;
            _turned.Goal = turns ? HipYawTarget : 0f;
            _turned.Ease = Mathf.Max(HipYawHalfLife, 1e-3f);
            _turned.Way = _input;
            _root = _body = new RootPose(stands.Position, stands.Yaw + _turned.Yaw);
            System.Numerics.Vector3 went = _hasLast && dt > 0f ? _last.ToLocalDirection(_root.Position - _rootBefore.Position) / dt : default;
            _rootSpeed = new System.Numerics.Vector2(went.X, went.Z);
            _climbing = went.Y;
            // During a path the character rotates with its clip, so an existing yaw offset is reduced gradually.
            float free = _path == null ? 1f - Mathf.Clamp01(RootLock) : 1f;
            var trail = new RootOffsetSettings(_rootOffset.HalfLife, _rootOffset.MaxTranslation * free, _rootOffset.MaxRotation * free, _rootOffset.MaxHeight);
            if (_gameLegs)
            {
                _offset.Reset();
                _lift = 0f;
                _events.Clear();
                return;
            }
            int clipBefore = Matcher!.Clip;
            float frameBefore = Matcher.Frame;
            _events.Clear();
            _clipTurn = 0f;
            Matcher.Advance(dt, _path == null ? Airborne ? AirborneRate : _stride.Playback : _pace == PathTiming.Simulation ? Pace(_path, dt) : _path.Rate(Matcher.Frame - _pathStart), _events);
            if (_path != null)
            {
                RootPose way = _path.At(Matcher.Frame - _pathStart);
                // On a path the rendered root follows the clip. Only the existing offset is reduced.
                _body = _offset.Step(way, _path.At(frameBefore - _pathStart).To(way), dt, trail);
                if (_pace == PathTiming.Clip) Place(_root = way);
                _lift = Mathf.Clamp(way.Position.Y - _root.Position.Y, -_rootOffset.MaxHeight, _rootOffset.MaxHeight);
                _body = new RootPose(new System.Numerics.Vector3(_body.Position.X, _root.Position.Y + _lift, _body.Position.Z), _body.Yaw);
                if (!Matcher.IsHeld) _path = null;
            }
            else if (_movement == MovementMode.Simulation)
            {
                _body = _offset.Step(_root, Airborne ? new RootPose(new System.Numerics.Vector3(_rootSpeed.X, 0f, _rootSpeed.Y) * dt, 0f)
                    : clipBefore >= 0 && clipBefore == Matcher.Clip ? ClipStep(frameBefore, Led()) : default, dt, trail);
                _lift = Mathf.Abs(_lift) < 1e-4f ? 0f : _lift * Mathf.Exp(-dt / 0.06f);
                _body = new RootPose(_body.Position + new System.Numerics.Vector3(0f, _lift, 0f), _body.Yaw);
            }
            else
            {
                if (clipBefore >= 0 && clipBefore == Matcher.Clip) FollowClip(frameBefore, dt);
                _root = _body;
                _offset.Reset();
            }

            foreach (int id in _events) EventTriggered?.Invoke(_shown!.EventNames[id]);
            TagFilter filter = _input.Filter;
            filter.None |= ReservedTags;
            batch.Ask(Matcher, _shown!, _body, _turned, filter);
        }

        /// <summary>Trajectory with the yaw of the pelvis instead of the yaw of the root.</summary>
        sealed class TurnedWay : ITrajectory
        {
            public ITrajectory Way = null!;
            public float Yaw, Goal, Ease;

            public RootPose At(float time)
            {
                RootPose at = Way.At(time);
                return new RootPose(at.Position, at.Yaw + Mathf.Lerp(Goal, Yaw, Mathf.Exp(-0.6931472f * time / Ease)));
            }
        }

        /// <summary>Playback rate at which the clip corresponds to the position of the simulated root.</summary>
        float Pace(WarpedPath path, float dt)
        {
            float frames = dt * Matcher!.ClipRange.FrameRate, from = Matcher.Frame - _pathStart;
            return frames > 0f ? (path.Follow(_root.Position, from, frames) - from) / frames : 1f;
        }

        /// <summary>Stride warping for the velocity of the simulated root.</summary>
        Stride Led()
        {
            System.Numerics.Vector2 clip = Matcher!.Data.Velocity(Matcher.NearestFrame, Matcher.ClipRange) * Matcher.Scale;
            Stride wanted = _warpStride && Applies(MotionFeature.StrideWarping) ? Stride.Fit(clip, _rootSpeed, _strideWarping) : Stride.None;
            // The playback rate is adapted to the rendered root. The stride scale compensates for the difference.
            return wanted.At(_stride.Playback);
        }

        /// <summary>Movement of the clip since <paramref name="frameBefore"/>, scaled to the character and warped.</summary>
        RootPose ClipStep(float frameBefore, Stride stride)
        {
            RootPose[] root = Matcher!.Data.Root;
            ClipRange clip = Matcher.ClipRange;
            RootPose from = Between(root, clip, frameBefore), to = Between(root, clip, Matcher.Frame);
            RootPose step = Matcher.Frame >= frameBefore ? from.To(to)
                : from.To(root[clip.End - 1]).Then(root[clip.Start].To(to));
            _clipTurn = step.Yaw;
            float s = Mathf.Sin(stride.Turn), c = Mathf.Cos(stride.Turn), size = Matcher.Scale * stride.Length;
            return new RootPose(new System.Numerics.Vector3((step.Position.X * c + step.Position.Z * s) * size, 0f, (step.Position.Z * c - step.Position.X * s) * size), step.Yaw);
        }

        void FollowClip(float frameBefore, float dt)
        {
            _body = _body.Then(ClipStep(frameBefore, Stride.None));
            if (_movement == MovementMode.Blended)
            {
                RootPose wanted = _input!.At(0f);
                float share = 1f - Mathf.Exp(-0.6931472f / _blendHalfLife * dt);
                _body = new RootPose(System.Numerics.Vector3.Lerp(_body.Position, wanted.Position, share),
                    _body.Yaw + MathF.IEEERemainder(wanted.Yaw - _body.Yaw, 2f * MathF.PI) * share);
            }
            Place(_body);
        }

        LegHandles Leg(HumanBodyBones thigh, HumanBodyBones shin, HumanBodyBones foot) => new LegHandles
        {
            Hip = Bind(thigh), Knee = Bind(shin), Ankle = Bind(foot),
            Hinge = Quaternion.Inverse(RestPose.Of(_animator, _animator.GetBoneTransform(thigh))) * Vector3.right,
        };

        /// <summary>Records the movement of the leg bones while a layered clip controls the lower body. The search continues from this state.</summary>
        void See(float dt)
        {
            if (!GameLegs && !_gameLegs) return;
            IReadOnlyList<string> bones = Matcher!.Data.Database.Schema.Bones;
            if (!_gameLegs)
            {
                _gameLegs = true;
                _hasBones = false;
                if (_boneNow.Length != bones.Count)
                {
                    _boneNow = new System.Numerics.Vector3[bones.Count];
                    _boneSpeed = new System.Numerics.Vector3[bones.Count];
                }
                Array.Clear(_boneSpeed, 0, _boneSpeed.Length);
                return;
            }
            // The transforms still contain the pose of the last frame.
            for (int i = 0; i < _searched.Length; i++)
            {
                System.Numerics.Vector3 at = _searched[i].position.ToNumerics();
                if (_hasBones && dt > 0f) _boneSpeed[i] = (at - _boneNow[i]) / dt;
                _boneNow[i] = at;
            }
            _hasBones = true;
            if (GameLegs) return;
            _gameLegs = false;
            var body = new RootPose(_last.Position, transform.ToRootPose().Yaw + HipYaw);
            for (int i = 0; i < _boneNow.Length; i++)
            {
                _boneNow[i] = body.ToLocalPoint(_boneNow[i]);
                _boneSpeed[i] = body.ToLocalDirection(_boneSpeed[i]);
            }
            System.Numerics.Vector3 went = dt > 0f ? body.ToLocalDirection(transform.position.ToNumerics() - _rootBefore.Position) / dt : default;
            Matcher.StartFrom(_boneNow, _boneSpeed, new System.Numerics.Vector2(went.X, went.Z));
            _restart = true;
            _stride = Stride.None;
        }

        static RootPose Between(RootPose[] root, ClipRange clip, float frame)
        {
            int a = Mathf.Clamp((int)frame, clip.Start, clip.End - 1), b = Mathf.Min(a + 1, clip.End - 1);
            float t = frame - a;
            return new RootPose(System.Numerics.Vector3.Lerp(root[a].Position, root[b].Position, t),
                root[a].Yaw + MathF.IEEERemainder(root[b].Yaw - root[a].Yaw, 2f * MathF.PI) * t);
        }

        void Place(RootPose body) => transform.SetPositionAndRotation(body.Position.ToUnity(), body.Rotation());

        /// <summary>Second part of a step: passes the selected frame to the animation jobs.</summary>
        public void End(float dt)
        {
            if (!_stepped || Matcher == null || _shown == null) return;
            dt = _dt;
            ref PoseInput now = ref State->Now;
            if (_poses)
            {
                TorsoOffset torso = TorsoOffset;
                now.BendTorso = true;
                foreach (MotionModule module in _modules)
                {
                    module.AfterSearch();
                    torso += module.TorsoOffset;
                    if (module.AppliesTorsoOffset) now.BendTorso = false;
                }
                now.HasTorso = !torso.IsZero;
                Quaternion facing = transform.rotation;
                now.Torso = now.HasTorso ? facing * torso.Rotation * Quaternion.Inverse(facing) : Quaternion.identity;
            }
            now.DeltaTime = dt;
            now.Size = _size;
            now.FeetShare = _gameLegs ? Vector2.zero : FeetShare;
            if (_gameLegs || Matcher.Clip < 0)
            {
                _last = _body;
                _rootBefore = _root;
                _hasLast = true;
                return;
            }
            int frame = Matcher.NearestFrame;
            System.Numerics.Vector2 clip = Matcher.Data.Velocity(frame, Matcher.ClipRange) * Matcher.Scale;
            System.Numerics.Vector2 speed = default;
            if (_hasLast && dt > 0f)
            {
                System.Numerics.Vector3 moved = _body.ToLocalDirection(_body.Position - _last.Position) / dt;
                speed = new System.Numerics.Vector2(moved.X, moved.Z);
            }
            bool cut = Matcher.Cuts != _seenCuts;
            _seenCuts = Matcher.Cuts;
            Stride fitted = _warpStride && Applies(MotionFeature.StrideWarping) && !Airborne && _path == null && _movement != MovementMode.RootMotion ? Stride.Fit(clip, speed, _strideWarping) : Stride.None;
            _stride = _stride.Ease(fitted, cut ? 1f : 1f - Mathf.Exp(-dt / 0.06f));

            if (_poses)
            {
                State->Poses = _shown.Poses;
                Matcher.Between(out now.First, out now.Second, out now.Between);
                now.Step = ++_step;
                now.Cuts = Matcher.Cuts;
                now.Blend = _poseSearch.BlendTime;
                now.Restart = _restart;
                now.Body = _body;
                now.Turned = _hasLast ? MathF.IEEERemainder(_body.Yaw - _last.Yaw, 2f * MathF.PI) - _clipTurn : 0f;
                now.Offset = new RootPose(_root.Position, _root.Yaw - _turned.Yaw).To(_body);
                now.Stride = _stride;
                now.ClipVelocity = clip;
                now.Contacts = Matcher.Data.Contacts[frame];
                now.LockFeet = _lockFeet && Applies(MotionFeature.FootLocking) && !Airborne;
                now.FootLock = _footLocking;
                now.Bob = Bob;
                _restart = false;
            }
            _last = _body;
            _rootBefore = _root;
            _hasLast = true;
        }
    }
}
