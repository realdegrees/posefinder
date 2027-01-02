#nullable enable
using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Posefinder.Unity
{
    /// <summary>Finds the ground for a <see cref="MotionFootIK"/>, for games that do not use the colliders of the scene for it.</summary>
    public interface IGroundSource
    {
        /// <summary>Finds the highest ground below a point.</summary>
        /// <param name="distance">Length of the search downward in metres.</param>
        bool FindGround(Vector3 from, float distance, out float height, out Vector3 normal);
    }

    /// <summary>Places the feet on slopes, stairs and uneven ground and lowers the pelvis as far as the lower foot needs. On flat ground the pose does not change. The pose search
    /// and the root are not affected.</summary>
    [AddComponentMenu("Posefinder/Motion Foot IK")]
    public sealed unsafe class MotionFootIK : MotionModule, IGroundSource
    {
        /// <summary>Distance in metres between the root and the ground up to which the character is on the ground.</summary>
        const float Near = 0.15f;
        /// <summary>Distance in metres around the root in which the ground counts for that.</summary>
        const float Radius = 0.25f;
        /// <summary>Distance in metres over which the slope under the body is averaged.</summary>
        const float Average = 0.3f;
        /// <summary>Distance in metres over which the height of a flight of stairs is added up.</summary>
        const float StairLength = 1.5f;
        /// <summary>Time in seconds that is searched for the next step.</summary>
        const float Sight = 0.9f;
        /// <summary>Distance in metres and time in seconds for which the ground found under a point is used again.</summary>
        const float SamePoint = 0.004f, SameTime = 0.1f;

        static readonly RaycastHit[] Hits = new RaycastHit[8];

        [Tooltip("Layers of the ground.")]
        [SerializeField] LayerMask _groundLayers = Physics.DefaultRaycastLayers;
        [SerializeField, Range(0f, 1f)] float _weight = 1f;
        [Tooltip("The feet are not placed while the input requests clips with one of these comma-separated tags, for example prone.")]
        [SerializeField] string _excludedTags = "";
        [Tooltip("Shortest time in seconds in which the body follows its controller up or down a step. A slow body takes longer. 0 moves it at once.")]
        [SerializeField, Range(0f, 0.5f)] float _stepSmoothing = 0.12f;
        [Tooltip("Distance in metres over which the body gets onto or off a step. A slower body takes longer for it.")]
        [SerializeField, Range(0f, 1f)] float _stepDistance = 0.35f;
        [Tooltip("Longest time in seconds in which the body gets onto or off a step, however slow it is.")]
        [SerializeField, Range(0f, 1f)] float _maxStepTime = 0.4f;
        [Tooltip("Distance in metres by which the body stays behind on a flight of stairs, above it on the way down and below it on the way up. Lower values follow each step more closely, higher values are smoother.")]
        [SerializeField, Range(0.01f, 0.5f)] float _stairLag = 0.24f;
        [Tooltip("Length of the steps of a walk on the way down steep stairs, relative to flat ground. They are faster in return, and a run is shortened by half as much. Lower values keep the pelvis higher. 1 keeps the steps of the clip.")]
        [SerializeField, Range(0.4f, 1f)] float _stairStepLength = 0.5f;
        [Tooltip("Steepest ground in degrees to which the feet are aligned. Steeper ground is the side of an object: its height counts, its slope does not. Use the slope limit of the controller.")]
        [SerializeField, Range(0f, 89f)] float _maxSlope = 50f;
        [SerializeField] FootPlacementSettings _settings = FootPlacementSettings.Default;

        /// <summary>Runs after the pose layer and before the flinch, which keeps the feet where they are.</summary>
        public override int Order => 10;
        protected override bool RequiresAnimator => true;

        /// <summary>Layers of the ground. Not used with an own <see cref="Ground"/>.</summary>
        public LayerMask GroundLayers { get => _groundLayers; set => _groundLayers = value; }
        /// <summary>Weight of the corrections. At 0 the module has no effect.</summary>
        public float Weight { get => _weight; set => _weight = Mathf.Clamp01(value); }
        /// <summary>The feet are not placed while the input requests clips with one of these tags.</summary>
        public string ExcludedTags { get => _excludedTags; set => (_excludedTags, _tagsOf) = (value, null); }
        /// <summary>Shortest time in seconds in which the body follows its controller up or down a step. A slow body takes longer.</summary>
        public float StepSmoothing { get => _stepSmoothing; set => _stepSmoothing = Mathf.Max(value, 0f); }
        /// <summary>Distance in metres over which the body gets onto or off a step. A slower body takes longer for it.</summary>
        public float StepDistance { get => _stepDistance; set => _stepDistance = Mathf.Max(value, 0f); }
        /// <summary>Longest time in seconds in which the body gets onto or off a step.</summary>
        public float MaxStepTime { get => _maxStepTime; set => _maxStepTime = Mathf.Max(value, 0f); }
        /// <summary>Distance in metres by which the body stays behind on a flight of stairs, in both directions. Lower values follow each step more closely.</summary>
        public float StairLag { get => _stairLag; set => _stairLag = Mathf.Max(value, 0.01f); }
        /// <summary>Length of the steps of a walk on the way down steep stairs, relative to flat ground. They are faster in return, and a run is shortened by half as much. 1 keeps the
        /// steps of the clip.</summary>
        public float StairStepLength { get => _stairStepLength; set => _stairStepLength = Mathf.Clamp(value, 0.4f, 1f); }
        /// <summary>Steepest ground in degrees to which the feet are aligned. Steeper ground is the side of an object: its height counts, its slope does not.</summary>
        public float MaxSlope { get => _maxSlope; set => _maxSlope = Mathf.Clamp(value, 0f, 89f); }
        public FootPlacementSettings Settings { get => _settings; set => _settings = value; }
        /// <summary>Source of the ground. By default the colliders on <see cref="GroundLayers"/>, without those of the character.</summary>
        public IGroundSource? Ground { get; set; }
        /// <summary>Whether the character is on the ground, if the game knows it. By default the module determines it from the distance to the ground.</summary>
        public bool? IsGrounded { get; set; }
        /// <summary>Height in metres by which the body is above its controller while it gets onto or off a step.</summary>
        public float StepOffset => _smoothing.Offset;
        /// <summary>Distance in metres by which the pelvis is lowered.</summary>
        public float PelvisDrop => _memory.IsCreated ? _memory[0].Placement.Drop : 0f;

        NativeArray<FootIKInput> _now;
        NativeArray<FootIKMemory> _memory;
        StepSmoothing _smoothing;
        StairFlight _stairs;
        PointGround _leftLanding, _rightLanding;
        PointGround _leftAnkle, _leftToes, _rightAnkle, _rightToes;
        MotionDatabase? _tagsOf;
        ulong _excluded;
        float _dt, _before;
        Vector2 _slope;
        int _step;
        bool _hasBefore;

        protected override ModulePlayables OnAttach(PlayableGraph graph)
        {
            Animator animator = GetComponent<Animator>();
            _now = new NativeArray<FootIKInput>(1, Allocator.Persistent);
            _memory = new NativeArray<FootIKMemory>(1, Allocator.Persistent);
            OnTeleported();
            var job = new FootIKJob
            {
                Now = _now, Memory = _memory, Legs = LegHandles.Of(animator), Rig = LegRig.Of(animator),
                Left = Foot(animator, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes, animator.leftFeetBottomHeight),
                Right = Foot(animator, HumanBodyBones.RightFoot, HumanBodyBones.RightToes, animator.rightFeetBottomHeight),
            };
            return new ModulePlayables { AfterFeet = AnimationScriptPlayable.Create(graph, job, 1) };
        }

        /// <summary>The tip of the toes is at the height of the sole, beyond the bone by a part of its distance from the ankle.</summary>
        static FootSole Foot(Animator animator, HumanBodyBones ankle, HumanBodyBones toes, float sole)
        {
            const float Beyond = 1.35f, WithoutToes = 2f;
            float scale = Mathf.Max(animator.transform.lossyScale.y, 1e-4f);
            sole *= animator.humanScale;
            Transform foot = animator.GetBoneTransform(ankle), toe = animator.GetBoneTransform(toes);
            Quaternion straight = RestPose.Of(animator, foot);
            if (toe == null) return new FootSole { Height = sole, Tip = Quaternion.Inverse(straight) * new Vector3(0f, -sole, sole * WithoutToes) };
            Vector3 to = straight * Quaternion.Inverse(foot.rotation) * (toe.position - foot.position) / scale, tip = new(to.x * Beyond, -sole, to.z * Beyond);
            return new FootSole { Height = sole, HasToes = true, Toes = animator.BindStreamTransform(toe), Tip = Quaternion.Inverse(RestPose.Of(animator, toe)) * (tip - to) };
        }

        protected override void OnDetach()
        {
            if (_now.IsCreated) _now.Dispose();
            if (_memory.IsCreated) _memory.Dispose();
        }

        protected override void OnTeleported()
        {
            _leftLanding = _rightLanding = _leftAnkle = _leftToes = _rightAnkle = _rightToes = default;
            _smoothing.Reset();
            _stairs.Reset();
            StepScale = 1f;
            _hasBefore = false;
            if (_memory.IsCreated) _memory[0] = default;
        }

        protected override void OnResumed(float seconds) => OnTeleported();

        protected override void BeforeSearch(float deltaTime) => _dt = deltaTime;

        protected override void AfterSearch()
        {
            if (!_now.IsCreated) return;
            ref FootIKMemory memory = ref UnsafeUtility.AsRef<FootIKMemory>(_memory.GetUnsafePtr());
            float size = Character.Matcher?.Scale ?? 1f, up = _settings.MaxRaise * size, down = (_settings.MaxDrop + 0.3f) * size;
            Vector3 root = Character.RenderedRoot.Position.ToUnity();
            bool moves = Character.IsPlaying || Character.Module<MotionAirborne>() is { IsAirborne: true };
            bool stands = !moves && (IsGrounded ?? IsOnGround(root, up, size)), on = stands && _weight > 0f && !IsExcluded;
            Smooth(root, stands, up, size);
            Vector3 goes = Character.RootVelocity;
            StepScale = on ? Mathf.Lerp(1f, _stairs.StepScale(_stairStepLength, new Vector2(goes.x, goes.z).magnitude / size), _weight) : 1f;

            var input = new FootPlacementInput { DeltaTime = _dt, Active = on, Quick = !stands, Root = root.y + _smoothing.Offset, Lift = _smoothing.Offset, Descent = _stairs.Down };
            input.LeftPlane = input.RightPlane = input.Root;
            if (memory.Known && (on || memory.Placement.Shows))
            {
                // The Animator evaluates the pose later, so the ground is searched where the feet are expected.
                Look(ref _leftAnkle, memory.Left.Ahead, up, down);
                Look(ref _leftToes, memory.LeftToes.Ahead, up, down);
                Look(ref _rightAnkle, memory.Right.Ahead, up, down);
                Look(ref _rightToes, memory.RightToes.Ahead, up, down);
                input.LeftStep = Next(0, ref _leftLanding, up, down);
                input.RightStep = Next(1, ref _rightLanding, up, down);
            }
            FootPlacementSettings settings = _settings;
            settings.MaxDrop *= size;
            settings.MaxRaise *= size;
            _now[0] = new FootIKInput
            {
                Step = ++_step, Input = input, Settings = settings, Weight = _weight, Size = transform.lossyScale.y, HasGround = memory.Known,
                LeftAnkle = _leftAnkle, LeftToes = _leftToes, RightAnkle = _rightAnkle, RightToes = _rightToes,
            };
        }

        /// <summary>A controller can stand on an edge beside its center.</summary>
        bool IsOnGround(Vector3 root, float up, float size)
        {
            Vector3 from = root + Vector3.up * up, ahead = transform.forward * (Radius * size), aside = transform.right * (Radius * size);
            return Below(from) || Below(from + ahead) || Below(from - ahead) || Below(from + aside) || Below(from - aside);

            bool Below(Vector3 at) => Find(at, up + Near * size, out _, out _);
        }

        /// <summary>Smooths the change of the height that the slope of the ground does not explain.</summary>
        void Smooth(Vector3 root, bool stands, float up, float size)
        {
            Vector3 went = Character.RootVelocity * _dt;
            float rise = root.y - _before, largest = _settings.MaxRaise * size;
            bool walked = _hasBefore && stands;
            (_before, _hasBefore) = (root.y, stands);
            if (!stands || _stepSmoothing <= 0f || _dt <= 0f)
            {
                _smoothing.Step(0f, 0f, _stepSmoothing, largest, _dt, _stepDistance, _maxStepTime);
                _stairs.Reset();
                return;
            }
            // The slope is averaged over a short distance. The body then follows a ramp exactly and is carried evenly over bumps.
            Vector2 slope = Find(root + Vector3.up * up, up + Near * size, out _, out Vector3 normal) && normal.y > Mathf.Cos(_maxSlope * Mathf.Deg2Rad) ? new Vector2(-normal.x, -normal.z) / normal.y : default;
            float moved = new Vector2(went.x, went.z).magnitude;
            _slope = walked ? Vector2.Lerp(_slope, slope, 1f - Mathf.Exp(-moved / (Average * size))) : slope;
            float explained = _slope.x * went.x + _slope.y * went.z;
            float left = walked ? rise - explained : 0f;
            if (Mathf.Abs(left) > largest) left = 0f;
            _smoothing.Step(left, moved / (_dt * size), _stepSmoothing, largest, _dt, _stepDistance, _maxStepTime);
            _stairs.Step(left, moved, _dt, largest, StairLength * size);
            _smoothing.Keep(_stairs.Share(_smoothing.Offset, _dt, _stairLag * size));
        }

        FootStep Next(int foot, ref PointGround landing, float up, float down)
        {
            bool lands = Character.FindNextStep(foot, Sight, out NextStep next);
            var step = new FootStep { Known = next.HasSteps, Stands = next.Stands, Lands = lands ? next.Time : Sight };
            if (step.Stands || !lands) return step;
            Look(ref landing, next.Position, up, down);
            (step.LandHit, step.LandHeight) = (landing.Hit, landing.Height);
            return step;
        }

        void Look(ref PointGround point, Vector3 at, float up, float down)
        {
            point.Left -= _dt;
            if (point.Left > 0f && (at - point.At).sqrMagnitude < SamePoint * SamePoint) return;
            point.At = at;
            point.Left = SameTime;
            point.Hit = Find(at + Vector3.up * up, up + down, out point.Height, out point.Normal);
            if (point.Hit && point.Normal.y >= Mathf.Cos(_maxSlope * Mathf.Deg2Rad)) return;
            point.Normal = Vector3.up;
            point.Left = 0f;
        }

        bool Find(Vector3 from, float distance, out float height, out Vector3 normal) => (Ground ?? this).FindGround(from, distance, out height, out normal);

        bool IGroundSource.FindGround(Vector3 from, float distance, out float height, out Vector3 normal)
        {
            (height, normal) = (float.NegativeInfinity, Vector3.up);
            int count = Physics.RaycastNonAlloc(from, Vector3.down, Hits, distance, _groundLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (Hits[i].point.y > height && !Hits[i].transform.IsChildOf(transform)) (height, normal) = (Hits[i].point.y, Hits[i].normal);
            return height > float.NegativeInfinity;
        }

        bool IsExcluded
        {
            get
            {
                if (_tagsOf != Character.Database) (_tagsOf, _excluded) = (Character.Database, Character.Database != null ? Character.Database.AnyTag(_excludedTags) : 0);
                return _excluded != 0 && Character.Input is { } input && input.Filter.Requires(_excluded);
            }
        }

        protected override void OnDrawDebug(MotionDebugDraw draw)
        {
            if (!_memory.IsCreated || !_memory[0].Placement.Shows) return;
            var color = new Color(0.16f, 0.62f, 0.56f);
            foreach (PointGround each in new[] { _leftAnkle, _leftToes, _rightAnkle, _rightToes })
                if (each.Hit) draw.Point(new Vector3(each.At.x, each.Height, each.At.z), color);
            draw.Value("Pelvis", $"{-PelvisDrop * 100f:F0} cm");
        }
    }

    /// <summary>The ground below a point.</summary>
    struct PointGround
    {
        public bool Hit;
        public Vector3 At, Normal;
        public float Height, Left;

        /// <summary>Height of the same ground next to the point.</summary>
        public readonly float HeightAt(Vector3 at) => Height - (Normal.x * (at.x - At.x) + Normal.z * (at.z - At.z)) / Normal.y;
    }

    /// <summary>A moving point in the last two steps.</summary>
    struct MovingPoint
    {
        Vector3 _at, _before;

        /// <summary>Expected position in the next step.</summary>
        public readonly Vector3 Ahead => _at + (_at - _before);

        public void Add(Vector3 at, bool continues)
        {
            _before = continues ? _at : at;
            _at = at;
        }
    }

    struct FootSole
    {
        /// <summary>Height of the ankle above the sole.</summary>
        public float Height;
        public bool HasToes;
        public TransformStreamHandle Toes;
        /// <summary>Tip of the toes in the space of the bone of the toes, or of the foot without one.</summary>
        public Vector3 Tip;
    }

    struct FootIKInput
    {
        /// <summary>Incremented in every step. Repeated evaluations of the same step do not change the state.</summary>
        public int Step;
        public FootPlacementInput Input;
        public FootPlacementSettings Settings;
        public float Weight, Size;
        public bool HasGround;
        public PointGround LeftAnkle, LeftToes, RightAnkle, RightToes;
    }

    struct FootIKMemory
    {
        public int Step;
        public FootPlacement Placement;
        /// <summary>The feet of the animation in the last steps.</summary>
        public bool Known;
        public MovingPoint Left, LeftToes, Right, RightToes;
    }

    [BurstCompile]
    struct FootIKJob : IAnimationJob
    {
        [ReadOnly] public NativeArray<FootIKInput> Now;
        public NativeArray<FootIKMemory> Memory;
        public LegHandles Legs;
        public LegRig Rig;
        public FootSole Left, Right;

        public void ProcessRootMotion(AnimationStream stream) { }

        public void ProcessAnimation(AnimationStream stream)
        {
            FootIKInput now = Now[0];
            if (now.Step == 0) return;
            FootIKMemory memory = Memory[0];
            Legs.Stream = stream;
            Vector3 left = Legs.GetPosition(LegBone.LeftFoot), right = Legs.GetPosition(LegBone.RightFoot);
            Quaternion leftTurn = Legs.GetRotation(LegBone.LeftFoot), rightTurn = Legs.GetRotation(LegBone.RightFoot);
            float lift = now.Input.Lift;
            if (memory.Step != now.Step)
            {
                memory.Step = now.Step;
                Vector3 leftTip = Tip(stream, in Left, left, leftTurn, now.Size), rightTip = Tip(stream, in Right, right, rightTurn, now.Size);
                memory.Left.Add(left, memory.Known);
                memory.LeftToes.Add(leftTip, memory.Known);
                memory.Right.Add(right, memory.Known);
                memory.RightToes.Add(rightTip, memory.Known);
                memory.Known = true;
                FootPlacementInput input = now.Input;
                input.Sole = (Left.Height + Right.Height) * 0.5f * now.Size;
                Vector3 up = Vector3.up * lift;
                input.Left = Pose(LegBone.LeftThigh, left, leftTip, up);
                input.Right = Pose(LegBone.RightThigh, right, rightTip, up);
                if (now.HasGround)
                {
                    input.LeftGround = Under(in input.Left, in now.LeftAnkle, in now.LeftToes);
                    input.RightGround = Under(in input.Right, in now.RightAnkle, in now.RightToes);
                }
                memory.Placement.Step(in input, in now.Settings);
                Memory[0] = memory;
            }
            PlacedFoot toLeft = memory.Placement.Left, toRight = memory.Placement.Right;
            float drop = memory.Placement.Drop;
            if (drop != 0f || lift != 0f || Moves(in toLeft) || Moves(in toRight))
            {
                Legs.SetPosition(LegBone.Pelvis, Legs.GetPosition(LegBone.Pelvis) + Vector3.up * ((lift - drop) * now.Weight));
                Place(LegBone.LeftThigh, left, leftTurn, in toLeft, lift, now.Weight);
                Place(LegBone.RightThigh, right, rightTurn, in toRight, lift, now.Weight);
            }
            Legs.Stream = default;
        }

        FootPose Pose(LegBone thigh, Vector3 ankle, Vector3 toes, Vector3 lift)
        {
            Vector3 hip = Legs.GetPosition(thigh), knee = Legs.GetPosition(thigh + 1);
            return new FootPose
            {
                Ankle = (ankle + lift).ToNumerics(), Toes = (toes + lift).ToNumerics(), Hip = (hip + lift).ToNumerics(),
                LegLength = Vector3.Distance(hip, knee) + Vector3.Distance(knee, ankle),
            };
        }

        void Place(LegBone thigh, Vector3 foot, Quaternion turn, in PlacedFoot placed, float lift, float weight)
        {
            Rig.Solve(ref Legs, thigh, foot + (placed.Offset.ToUnity() + Vector3.up * lift) * weight);
            Quaternion tilt = placed.East == 0f && placed.North == 0f ? Quaternion.identity : Quaternion.FromToRotation(Vector3.up, placed.Normal.ToUnity());
            Legs.SetRotation(thigh + 2, Quaternion.Slerp(Quaternion.identity, tilt, weight) * turn);
        }

        static bool Moves(in PlacedFoot foot) => foot.Offset != System.Numerics.Vector3.Zero || foot.East != 0f || foot.North != 0f;

        static Vector3 Tip(AnimationStream stream, in FootSole sole, Vector3 foot, Quaternion turn, float size)
            => sole.HasToes ? sole.Toes.GetPosition(stream) + sole.Toes.GetRotation(stream) * sole.Tip * size : foot + turn * sole.Tip * size;

        static FootGround Under(in FootPose foot, in PointGround ankle, in PointGround toes)
            => FootGround.Under(in foot, ankle.Hit, ankle.HeightAt(foot.Ankle.ToUnity()), ankle.Normal.ToNumerics(), toes.Hit, toes.HeightAt(foot.Toes.ToUnity()), toes.Normal.ToNumerics());
    }
}
