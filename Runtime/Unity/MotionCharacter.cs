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
        /// <summary>Velocity the player asks for in world space, in metres per second and without the acceleration to it. Only the debug view uses it. Without a value
        /// it is estimated from the trajectory.</summary>
        System.Numerics.Vector3? DesiredVelocity => null;
    }

    /// <summary>Skeleton of a character whose final pose is computed by the game instead of an Animator. See <see cref="MotionCharacter.Rig"/>.</summary>
    public interface IPoseRig
    {
        /// <summary><see cref="Animator.humanScale"/> of the avatar the pose is applied to.</summary>
        float HumanScale { get; }
        /// <summary>Position of a bone in the last rendered pose relative to the transform of the character, in metres and in the rotation of the transform. It is
        /// read on the main thread during <see cref="MotionGroup.Step"/>, while a module determines the whole pose.</summary>
        Vector3 PositionOf(HumanBodyBones bone);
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
    }

    /// <summary>A movement state that disables corrections, for example hovering without stride warping. It is active while the input requests clips with one of its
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

    /// <summary>When and where a foot is set down, see <see cref="MotionCharacter.FindNextStep"/>.</summary>
    public struct NextStep
    {
        /// <summary>Whether the clip controls the steps.</summary>
        public bool HasSteps;
        /// <summary>Whether the foot is on the ground now. <see cref="Time"/> and <see cref="Position"/> are not set in this case.</summary>
        public bool Stands;
        /// <summary>Time in seconds until the foot is set down.</summary>
        public float Time;
        /// <summary>Predicted position of the ankle at that time in world space, at the height of the rendered root.</summary>
        public Vector3 Position;
    }

    /// <summary>Animates a Humanoid by motion matching: selects poses from a <see cref="MotionDatabase"/> and applies them with stride warping.</summary>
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
        [Tooltip("How far the body swings past the root after a stop. 1 is the clip as recorded, 0 stops the body above the root. The feet stay in place.")]
        [SerializeField, Range(0f, 1f)] float _stopSwing = 1f;
        [Tooltip("Time in seconds in which half of the distance to the position given by the game is covered.")]
        [SerializeField, Min(0.01f)] float _blendHalfLife = 0.2f;
        [SerializeField] MatcherSettings _poseSearch = MatcherSettings.Default;
        [Tooltip("Adapts the length, direction and playback rate of the steps to the velocity of the character.")]
        [SerializeField] bool _warpStride = true;
        [SerializeField] StrideWarpSettings _strideWarping = StrideWarpSettings.Default;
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
        public StrideWarpSettings StrideWarping { get => _strideWarping; set => _strideWarping = value; }
        /// <summary>How far the body swings past the root after a stop, from 0 to 1. 1 is the clip as recorded, 0 stops the body above the root.</summary>
        public float StopSwing { get => _stopSwing; set => _stopSwing = Mathf.Clamp01(value); }
        /// <summary>The rendered root in world space. The transform stays at the simulated root.</summary>
        public RootPose RenderedRoot => _body;
        public bool WarpStride { get => _warpStride; set => _warpStride = value; }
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
        bool Applies(MotionFeature feature) => (_off & feature) == 0;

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
        /// <summary>Skips the pose update while it is set, for games that distribute the updates of distant characters themselves. The skipped time is part of the next
        /// update.</summary>
        public bool SkipPose { get; set; }
        /// <summary>Time step of this character in seconds, for games with an own clock, for example in a replay. Without a value the time step of the group is
        /// used. 0 holds the pose. The motion cannot be played backwards, so a negative value holds it as well.</summary>
        public float? DeltaTime { get; set; }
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
        /// <summary>Predicts when and where a foot is set down in the current clip. False if the clip does not control the steps, as in a jump or on a path, or if the foot is
        /// not set down in time.</summary>
        /// <param name="foot">0 for the left foot, 1 for the right.</param>
        /// <param name="within">Time in seconds that is searched.</param>
        /// <param name="step">Its <see cref="NextStep.Stands"/> is also valid if the method returns false because of the time.</param>
        public bool FindNextStep(int foot, float within, out NextStep step)
        {
            step = default;
            if (Matcher is not { Clip: >= 0 } matcher || _shown == null || _gameLegs || _path != null || ClipRate != null) return false;
            float time = matcher.ContactChange(foot, within, Mathf.Max(_stride.Playback, 0.01f), out step.Stands, out int frame);
            step.HasSteps = true;
            if (step.Stands || time < 0f) return step.Stands;
            PoseView poses = _shown.Poses;
            int at = PoseLayout.Feet + foot * 3;
            var centre = new System.Numerics.Vector3(poses[frame, PoseLayout.BodyPosition], 0f, poses[frame, PoseLayout.BodyPosition + 2]);
            System.Numerics.Vector3 local = _stride.Apply(new System.Numerics.Vector3(poses[frame, at], poses[frame, at + 1], poses[frame, at + 2]), centre,
                matcher.Data.Velocity(frame, matcher.ClipRange) * matcher.Scale);
            Vector3 went = RootVelocity * time;
            step.Time = time;
            step.Position = _body.ToWorldPoint(local * _size).ToUnity() + new Vector3(went.x, 0f, went.z);
            return true;
        }
        /// <summary>The pose for jobs of the game. See <see cref="PoseAccess"/>.</summary>
        public PoseAccess PoseAccess => _state.IsCreated ? new PoseAccess { State = State } : default;
        /// <summary>Whether a clip selected by the game is playing, see <see cref="Play"/>.</summary>
        public bool IsPlaying => _path != null;
        /// <summary>The graph of this character. A <see cref="MotionModule"/> inserts playables into it.</summary>
        public PlayableGraph Graph => _graph;
        /// <summary>Replaces the Animator: no graph is created, and the game evaluates every step itself with <see cref="PoseAccess"/> and applies the pose. Modules
        /// are updated, but <see cref="MotionModule.OnAttach"/> is not called and torso offsets are not applied. Some modules require the Animator, see <see
        /// cref="MotionModule.RequiresAnimator"/>.
        /// Has to be set before the database, or while the component is disabled.</summary>
        public IPoseRig? Rig
        {
            get => _rig;
            set
            {
                if (_state.IsCreated && value != _rig) throw new InvalidOperationException($"The rig of {name} can only be changed while the component is disabled.");
                _rig = value;
            }
        }
        IPoseRig? _rig;
        /// <summary>Yaw of the pelvis relative to the simulated root in radians, for example in the stance of an archer. The search selects clips that move in this
        /// orientation. Only used in <see cref="MovementMode.Simulation"/>.</summary>
        public float HipYaw { get; set; }
        /// <summary>Target of <see cref="HipYaw"/>, used for the prediction of the trajectory.</summary>
        public float HipYawTarget { get; set; }
        /// <summary>Time in seconds in which half of the rotation to the target is covered.</summary>
        public float HipYawHalfLife { get; set; } = 0.12f;
        /// <summary>Predicted rotation of the pelvis in world space after a time in seconds, for a pelvis that does not rotate with the character. It replaces <see
        /// cref="HipYawTarget"/> while it is set.</summary>
        public Func<float, float>? HipYawPrediction { get; set; }
        /// <summary>Rotation of the current clip in the next step in radians.</summary>
        public float ClipTurn(float dt) => Matcher?.TurnIn(dt, ClipRate ?? _stride.Playback) ?? 0f;
        /// <summary>Reduces the root offset. 0 applies the limits of <see cref="RootOffset"/>, 1 renders the character at the simulated root.</summary>
        public float RootLock { get; set; }
        /// <summary>Invoked with the name of an event when the current clip passes it.</summary>
        public event Action<string>? EventTriggered;

        /// <summary>Input of the character. By default the <see cref="IMotionInput"/> component on the same object.</summary>
        public IMotionInput? Input { get => _input; set => _input = value; }

        readonly TurnedWay _turned = new();

        /// <summary>What the modules have determined together in this step, see the properties of the same name in <see cref="MotionModule"/>.</summary>
        internal float? ClipRate;
        internal ulong ReservedTags;
        Vector2 _feetWeight = Vector2.one;
        float _bobWeight = 1f, _stepScale = 1f;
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
        public float PelvisTurn => _state.IsCreated && !_gameLegs ? _state[0].PelvisTurn * Mathf.Deg2Rad : 0f;

        /// <summary>World yaw of the pelvis in the last rendered frame in radians. Requires the Animator.</summary>
        public float PelvisYaw => RestPose.Angles(_hips.rotation * _hipsStraight).x * Mathf.Deg2Rad;

        Transform _hips = null!;
        Quaternion _hipsStraight;
        bool _gameLegs;
        /// <summary>Share of the whole pose a module determines in this step.</summary>
        float _taken;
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
            if (_rig == null && !_animator.isHuman) throw new InvalidOperationException($"{name} requires a Humanoid avatar.");
            if (_state.IsCreated && database.PoseWidth != _pose.Length)
                throw new InvalidOperationException($"{database.name} was baked with an incompatible version of this package. Bake it again.");
            // Kept for the next time the component is enabled.
            _database = _shown = database;
            if (Matcher == null) Matcher = new Matcher(database.Data) { Settings = _poseSearch, Phase = _phase };
            else Matcher.Use(database.Data);
            _human = _rig?.HumanScale ?? _animator.humanScale;
            Measure();
            Matcher.Scale = _size / database.HumanScale;
            if (!_state.IsCreated) Build(database);
            _schemaBones = Array.ConvertAll(ToArray(database.Data.Database.Schema.Bones), Enum.Parse<HumanBodyBones>);
            _searched = _rig != null ? Array.Empty<Transform>() : Array.ConvertAll(_schemaBones, _animator.GetBoneTransform);
        }

        static string[] ToArray(IReadOnlyList<string> from)
        {
            var to = new string[from.Count];
            for (int i = 0; i < to.Length; i++) to[i] = from[i];
            return to;
        }

        /// <summary>The bones of the schema.</summary>
        Transform[] _searched = Array.Empty<Transform>();
        HumanBodyBones[] _schemaBones = Array.Empty<HumanBodyBones>();

        /// <summary>Determines the size of the character from the avatar and the scale of the transform.</summary>
        void Measure() => _size = _human * transform.lossyScale.y;

        /// <summary>Determines whether the character is updated in this frame, and whether a pose is applied.</summary>
        bool Due(ref float dt)
        {
            dt = DeltaTime ?? dt;
            if (dt <= 0f)
            {
                // After a teleport the pose has to be selected again.
                if (_gameLegs || _step > 0 && !_restart) return false;
                dt = 1e-3f;
            }
            _waited += dt;
            // Clips that move the transform have to advance regardless of the visibility.
            bool seen = !_cullWhenInvisible || AlwaysSeen || _movement != MovementMode.Simulation || _path != null || _step < 2 || Seen();
            bool rests = PoseInterval <= 0 || !seen && EventTriggered == null;
            _poses = !rests && seen && !SkipPose && (PoseInterval == 1 || _turn++ % PoseInterval == 0);
            if (_poses != _posing)
            {
                _posing = _poses;
                // In manual mode the bones keep their last pose.
                if (_graph.IsValid()) _graph.SetTimeUpdateMode(_poses ? DirectorUpdateMode.GameTime : DirectorUpdateMode.Manual);
                // A graph in manual mode is no longer scheduled. Changing the mode back does not schedule it again.
                if (_poses && _graph.IsValid())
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
            else dt = _waited;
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
            foreach (MotionModule module in _modules) Check(module);
            if (database.PoseWidth != PoseLayout.Joints + PoseAccess.MuscleCount)
                throw new InvalidOperationException($"{database.name} was baked with an incompatible version of this package. Bake it again.");
            _pose = new NativeArray<float>(database.PoseWidth, Allocator.Persistent);
            _state = new NativeArray<DrawnState>(1, Allocator.Persistent);
            _blendMemory = new NativeArray<float>(PoseBlend.Memory(database.PoseWidth), Allocator.Persistent);
            _state[0] = new DrawnState { Pose = (float*)_pose.GetUnsafePtr(), Blend = new PoseBlend((float*)_blendMemory.GetUnsafePtr(), database.PoseWidth), Legs = LegRig.Of(_animator) };
            if (_rig != null) return;

            var handles = new MuscleHandle[MuscleHandle.muscleHandleCount];
            MuscleHandle.GetMuscleHandles(handles);
            _muscles = new NativeArray<MuscleHandle>(handles, Allocator.Persistent);
            _graph = PlayableGraph.Create($"Motion matching of {name}");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            _playable = AnimationScriptPlayable.Create(_graph, new MotionPoseJob { Muscles = _muscles, Memory = State });
            _feetPlayable = AnimationScriptPlayable.Create(_graph, new MotionFeetJob { Memory = State, Legs = LegHandles.Of(_animator), Spine = SpineHandles.Of(_animator) }, 1);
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
        /// <summary>The connected parts: the playable that receives the pose of the previous part, its input, and the playable with the resulting pose.</summary>
        readonly List<(Playable Entry, int Input, Playable Playable)> _chain = new();

        /// <summary>The enabled modules in execution order.</summary>
        public IReadOnlyList<MotionModule> Modules => _modules;
        /// <summary>The first enabled module of a type, or null. Modules find each other with it.</summary>
        public T? Module<T>() where T : MotionModule
        {
            foreach (MotionModule module in _modules) if (module is T found) return found;
            return null;
        }
        /// <summary>Additional rotation of the torso, set by the game. The offsets of the modules are added to it.</summary>
        public TorsoOffset TorsoOffset { get; set; }

        internal void Add(MotionModule module)
        {
            if (_modules.Contains(module)) return;
            if (_state.IsCreated) Check(module);
            int at = _modules.Count;
            while (at > 0 && _modules[at - 1].Order > module.Order) at--;
            _modules.Insert(at, module);
            if (!_graph.IsValid()) return;
            Attach(module);
            Link();
        }

        void Check(MotionModule module)
        {
            if (_rig != null && module.RequiresAnimator)
                throw new InvalidOperationException($"The {module.GetType().Name} of {name} requires an Animator, so it cannot be used with a rig.");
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
                if (module.Playables.BeforeFeet.IsValid()) _graph.DestroySubgraph(module.Playables.BeforeFeet);
                if (module.Playables.AfterFeet.IsValid()) _graph.DestroySubgraph(module.Playables.AfterFeet);
            }
            module.Playables = default;
            module.IsAttached = false;
            module.OnDetach();
        }

        /// <summary>Connects pose, modules, foot targets and output.</summary>
        void Link()
        {
            Unlink();
            _chain.Add((_playable, 0, _playable));
            foreach (MotionModule module in _modules) Append(module.Playables.BeforeFeet, module.Playables);
            Append(_feetPlayable, default);
            foreach (MotionModule module in _modules) Append(module.Playables.AfterFeet, module.Playables);
            _graph.GetOutputByType<AnimationPlayableOutput>(0).SetSourcePlayable(_chain[^1].Playable);
        }

        void Append(Playable next, in ModulePlayables of)
        {
            if (!next.IsValid()) return;
            Playable entry = of.Entry.IsValid() ? of.Entry : next;
            int input = of.PoseInput ?? entry.GetInputCount() - 1;
            _graph.Connect(_chain[^1].Playable, 0, entry, input);
            entry.SetInputWeight(input, 1f);
            _chain.Add((entry, input, next));
        }

        void Unlink()
        {
            for (int i = 1; i < _chain.Count; i++) _graph.Disconnect(_chain[i].Entry, _chain[i].Input);
            _chain.Clear();
        }

        /// <summary>Has to be called after the character was moved discontinuously. Resets blending and trajectory history.</summary>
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
            Collect();
            See(dt);
            RootPose stands = transform.ToRootPose();
            bool turns = _movement == MovementMode.Simulation && _path == null;
            _turned.Yaw = turns ? HipYaw : 0f;
            _turned.Goal = turns ? HipYawTarget : 0f;
            _turned.Ease = Mathf.Max(HipYawHalfLife, 1e-3f);
            _turned.Way = _input;
            _root = _body = new RootPose(stands.Position, stands.Yaw + _turned.Yaw);
            (_turned.Turns, _turned.From) = (turns ? HipYawPrediction : null, _root.Yaw);
            System.Numerics.Vector3 went = _hasLast && dt > 0f ? _last.ToLocalDirection(_root.Position - _rootBefore.Position) / dt : default;
            _rootSpeed = new System.Numerics.Vector2(went.X, went.Z);
            _climbing = went.Y;
            // During a path the character rotates with its clip, so an existing yaw offset is reduced gradually.
            float free = _path == null ? 1f - Mathf.Clamp01(RootLock) : 1f;
            RootOffsetSettings trail = _rootOffset;
            (trail.MaxTranslation, trail.MaxRotation) = (trail.MaxTranslation * free, trail.MaxRotation * free);
            var moved = new RootPose(new System.Numerics.Vector3(_rootSpeed.X, 0f, _rootSpeed.Y) * dt, 0f);
            if (_gameLegs)
            {
                // The next clip takes over from a root that moves
                _offset.Follow(_root, moved, dt);
                _lift = 0f;
                _events.Clear();
                return;
            }
            int clipBefore = Matcher!.Clip;
            Matcher.AdaptsSteps = _warpStride && Applies(MotionFeature.StrideWarping) && ClipRate == null;
            float frameBefore = Matcher.Frame;
            _events.Clear();
            float playback = _path == null ? ClipRate ?? _stride.Playback : _pace == PathTiming.Simulation ? Pace(_path, dt) : _path.Rate(Matcher.Frame - _pathStart);
            float full = _path == null ? 0f : frameBefore + playback * dt * Matcher.ClipRange.FrameRate;
            Matcher.Advance(dt, playback, _events);
            if (_path != null)
            {
                RootPose way = _path.At(Matcher.Frame - _pathStart);
                // On a path the rendered root follows the clip. Only the existing offset is reduced.
                _body = _offset.Step(way, _path.At(frameBefore - _pathStart).To(way), dt, trail);
                if (_pace == PathTiming.Clip) Place(_root = Matcher.IsHeld ? way : _path.Beyond(Matcher.Frame - _pathStart, full - Matcher.Frame));
                _lift = Mathf.Clamp(way.Position.Y - _root.Position.Y, -_rootOffset.MaxHeight, _rootOffset.MaxHeight);
                _body = new RootPose(new System.Numerics.Vector3(_body.Position.X, _root.Position.Y + _lift, _body.Position.Z), _body.Yaw);
                if (!Matcher.IsHeld) _path = null;
            }
            else if (_movement == MovementMode.Simulation)
            {
                _body = _offset.Step(_root, ClipRate == null && clipBefore >= 0 && clipBefore == Matcher.Clip ? ClipStep(frameBefore, Led()) : moved, dt, trail, Stop(frameBefore, clipBefore));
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
            Matcher.RootVelocity = _path == null && _movement != MovementMode.RootMotion ? _rootSpeed : default;
            batch.Ask(Matcher, _shown!, _body, _turned, filter);
        }

        /// <summary>Combines what the modules ask for.</summary>
        void Collect()
        {
            (_taken, _bobWeight, _feetWeight, _stepScale, ClipRate, ReservedTags) = (0f, 1f, Vector2.one, 1f, null, 0);
            foreach (MotionModule module in _modules)
            {
                _taken = Mathf.Max(_taken, module.PoseWeight);
                _bobWeight *= module.BobWeight;
                _feetWeight *= module.FeetWeight;
                _stepScale *= Mathf.Clamp(module.StepScale, 0.3f, 3f);
                ClipRate ??= module.ClipRate;
                ReservedTags |= module.ReservedTags;
            }
        }

        /// <summary>Trajectory with the yaw of the pelvis instead of the yaw of the root.</summary>
        sealed class TurnedWay : ITrajectory
        {
            public ITrajectory Way = null!;
            public float Yaw, Goal, Ease, From;
            public Func<float, float>? Turns;

            public RootPose At(float time)
            {
                RootPose at = Way.At(time);
                if (Turns != null) return new RootPose(at.Position, From + Turns(time));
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
            Stride wanted = _warpStride && Applies(MotionFeature.StrideWarping) ? Stride.Fit(clip, _rootSpeed, _strideWarping, Matcher.Pace).Scaled(_stepScale) : Stride.None;
            // The playback rate is adapted to the rendered root. The stride scale compensates for the difference.
            return wanted.At(_stride.Playback);
        }

        /// <summary>The rest of the played clip if it ends in a stand and the simulated root is about to stand as well.</summary>
        StopWay Stop(float frameBefore, int clipBefore)
        {
            const float Soon = 1f, Before = 0.9f, Stands = 0.1f;
            if (_rootOffset.AfterStop != StopOffset.Settle || ClipRate != null || clipBefore < 0 || clipBefore != Matcher!.Clip || Matcher.ClipRange.Loops) return default;
            ClipRange clip = Matcher.ClipRange;
            if (Matcher.Data.Velocity(clip.End - 1, clip).Length() > Stands) return default;
            System.Numerics.Vector3 goal = _input!.At(Soon).Position, still = goal - _input.At(Before).Position;
            still.Y = 0f;
            if (still.Length() > Stands * (Soon - Before)) return default;
            RootPose[] root = Matcher.Data.Root;
            RootPose from = Between(root, clip, frameBefore);
            float length = 0f;
            System.Numerics.Vector3 last = from.Position;
            for (int i = Mathf.Min((int)frameBefore + 1, clip.End - 1); i < clip.End; i++)
            {
                length += System.Numerics.Vector3.Distance(last, root[i].Position);
                last = root[i].Position;
            }
            return new StopWay(goal, from.To(root[clip.End - 1]).Position * Matcher.Scale, length * Matcher.Scale);
        }

        /// <summary>Movement of the clip since <paramref name="frameBefore"/>, scaled to the character and warped.</summary>
        RootPose ClipStep(float frameBefore, Stride stride)
        {
            RootPose[] root = Matcher!.Data.Root;
            ClipRange clip = Matcher.ClipRange;
            RootPose from = Between(root, clip, frameBefore), to = Between(root, clip, Matcher.Frame);
            RootPose step = Matcher.Frame >= frameBefore ? from.To(to)
                : from.To(root[clip.End - 1]).Then(root[clip.Start].To(to));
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

        /// <summary>Records the movement of the leg bones while a module controls the lower body. The search continues from this state.</summary>
        void See(float dt)
        {
            bool taken = _taken >= 1f;
            if (!taken && !_gameLegs) return;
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
            // The bones still have the pose of the last frame, but have already moved with the transform.
            transform.GetPositionAndRotation(out Vector3 stands, out Quaternion faces);
            for (int i = 0; i < _schemaBones.Length; i++)
            {
                System.Numerics.Vector3 at = (_rig != null ? stands + faces * _rig.PositionOf(_schemaBones[i]) : _searched[i].position).ToNumerics();
                if (_hasBones && dt > 0f) _boneSpeed[i] = (at - _boneNow[i]) / dt;
                _boneNow[i] = at;
            }
            _hasBones = true;
            if (taken) return;
            _gameLegs = false;
            var body = new RootPose(stands.ToNumerics(), transform.ToRootPose().Yaw + HipYaw);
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
            now.FeetShare = _gameLegs ? Vector2.zero : _feetWeight * (1f - Mathf.Clamp01(_taken));
            if (_gameLegs || Matcher.Clip < 0)
            {
                _last = _body;
                _rootBefore = _root;
                _hasLast = true;
                return;
            }
            int frame = Matcher.NearestFrame;
            System.Numerics.Vector2 clip = Matcher.Data.Velocity(frame, Matcher.ClipRange) * Matcher.Scale;
            System.Numerics.Vector2 speed = default, velocity = default;
            if (_hasLast && dt > 0f)
            {
                System.Numerics.Vector3 went = (_body.Position - _last.Position) / dt, moved = _body.ToLocalDirection(went);
                velocity = new System.Numerics.Vector2(went.X, went.Z);
                speed = new System.Numerics.Vector2(moved.X, moved.Z);
            }
            bool cut = Matcher.Cuts != _seenCuts;
            _seenCuts = Matcher.Cuts;
            Stride fitted = _warpStride && Applies(MotionFeature.StrideWarping) && ClipRate == null && _path == null && _movement != MovementMode.RootMotion ? Stride.Fit(clip, speed, _strideWarping, Matcher.Pace).Scaled(_stepScale) : Stride.None;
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
                now.Offset = new RootPose(_root.Position, _root.Yaw - _turned.Yaw).To(_body);
                now.BodyVelocity = velocity;
                now.StopSwing = ClipRate != null || _path != null ? 1f : _stopSwing;
                now.Stride = _stride;
                now.ClipVelocity = clip;
                now.Contacts = Matcher.Data.Contacts[frame];
                now.Bob = _bobWeight;
                _restart = false;
            }
            _last = _body;
            _rootBefore = _root;
            _hasLast = true;
        }
    }
}
