#nullable enable
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Posefinder.Unity
{
    /// <summary>Lets the body give way where it is hit and spring back. The effect is strongest at the point of impact and fades with the distance from it. The feet keep their
    /// place on the ground or their step. The pose search and the root are not affected.</summary>
    [AddComponentMenu("Posefinder/Motion Flinch")]
    public sealed unsafe class MotionFlinch : MotionModule
    {
        /// <summary>Half-life in seconds with which the weight changes between movement and action.</summary>
        const float Ease = 0.06f;
        /// <summary>Share of its own displacement that a joint of an arm passes on to the next one, so that the arms come along with the shoulders.</summary>
        const float Carries = 0.8f;
        /// <summary>Distance in metres from the head bone to the top of the head.</summary>
        const float Crown = 0.2f;

        [Tooltip("Weight while the pose layer plays an action or shows an aimed pose, and during traversal moves.")]
        [SerializeField, Range(0f, 1f)] float _actionWeight = 0.5f;
        [Tooltip("How much a hand that holds an object follows the flinch. 1 moves the object along with the body, at 0 it keeps its place.")]
        [SerializeField, Range(0f, 1f)] float _heldFollow = 1f;
        [Tooltip("How much the hands follow the flinch while the pose layer plays an action or shows an aimed pose. At 0 a strike or a shot goes where it was aimed, at 1 it is thrown off.")]
        [SerializeField, Range(0f, 1f)] float _actionFollow;
        [SerializeField] FlinchSettings _settings = FlinchSettings.Default;

        /// <summary>Runs after the pose layer and before the hands, so that a second hand stays on its object.</summary>
        public override int Order => 25;

        /// <summary>Weight while the pose layer plays an action or shows an aimed pose, and during traversal moves.</summary>
        public float ActionWeight { get => _actionWeight; set => _actionWeight = Mathf.Clamp01(value); }
        /// <summary>How much a hand that holds an object follows the flinch, from 0 to 1.</summary>
        public float HeldFollow { get => _heldFollow; set => _heldFollow = Mathf.Clamp01(value); }
        /// <summary>How much the hands of an action or an aimed pose follow the flinch, from 0 to 1.</summary>
        public float ActionFollow { get => _actionFollow; set => _actionFollow = Mathf.Clamp01(value); }
        /// <summary>Hands for which <see cref="ActionFollow"/> applies in addition to those of the pose layer, for games that play their actions without it.</summary>
        public Hands ActionHands { get; set; }
        public FlinchSettings Settings { get => _settings; set => _settings = value; }
        /// <summary>Current displacement in metres of the part of the body that moves most.</summary>
        public float Offset { get; private set; }

        readonly FlinchPoint[] _points = new FlinchPoint[FlinchJob.Points];
        readonly Transform?[] _bones = new Transform?[FlinchJob.Points];
        NativeArray<Vector3> _now;
        NativeArray<TransformStreamHandle> _joints;
        NativeArray<FlinchHands> _hands;
        Vector3 _headUp;
        Spring _weight;
        Vector3 _point, _push;
        float _since = float.PositiveInfinity, _dt;

        /// <summary>Call this when the character is hit. Several hits add up to the limit in the settings.</summary>
        /// <param name="point">The point that was hit, in world space.</param>
        /// <param name="velocity">Velocity of what hit it, in metres per second. Only its direction counts if its length is always the same.</param>
        public void Hit(Vector3 point, Vector3 velocity)
        {
            float speed = velocity.magnitude, size = Size;
            if (!_now.IsCreated || speed < 1e-3f) return;
            System.Numerics.Vector3 push = (Quaternion.Inverse(Facing) * velocity).ToNumerics();
            float carried = 0f;
            for (int i = 0; i < FlinchJob.Points; i++)
            {
                if (PlaceOf(i) is not { } place) continue;
                float share = FlinchPoint.ShareAt(Vector3.Distance(place, point), _settings.Spread * size);
                if (FlinchJob.Carried(i)) share = Mathf.Max(share, carried * Carries);
                carried = share;
                _points[i].Hit(push, _settings.OffsetOf(speed) * share * size, _settings.Recovery);
            }
            (_point, _push, _since) = (transform.InverseTransformPoint(point), transform.InverseTransformDirection(velocity / speed), 0f);
        }

        protected override ModulePlayables OnAttach(PlayableGraph graph)
        {
            Animator animator = GetComponent<Animator>();
            _now = new NativeArray<Vector3>(FlinchJob.Points, Allocator.Persistent);
            for (int i = 0; i < FlinchJob.Points; i++) _bones[i] = i == FlinchJob.Top ? null : animator.GetBoneTransform(FlinchJob.Bones[i]);
            Transform head = _bones[FlinchJob.Head]!;
            _headUp = Quaternion.Inverse(RestPose.Of(animator, head)) * Vector3.up * Crown;
            OnTeleported();
            _hands = new NativeArray<FlinchHands>(1, Allocator.Persistent);
            _joints = new NativeArray<TransformStreamHandle>(FlinchJob.Points, Allocator.Persistent);
            int has = 1 << FlinchJob.Top;
            for (int i = 0; i < FlinchJob.Points; i++)
            {
                if (_bones[i] == null) continue;
                has |= 1 << i;
                _joints[i] = animator.BindStreamTransform(_bones[i]);
            }
            return new ModulePlayables
            {
                AfterFeet = AnimationScriptPlayable.Create(graph, new FlinchJob
                {
                    Now = _now, Joints = _joints, Hands = _hands, Legs = LegHandles.Of(animator), Left = ArmHandles.Of(animator, true), Right = ArmHandles.Of(animator, false), Rig = LegRig.Of(animator), HeadUp = _headUp * Size, Has = has,
                }, 1),
            };
        }

        protected override void OnDetach()
        {
            if (_now.IsCreated) _now.Dispose();
            if (_joints.IsCreated) _joints.Dispose();
            if (_hands.IsCreated) _hands.Dispose();
        }

        protected override void OnTeleported()
        {
            System.Array.Clear(_points, 0, _points.Length);
            (_since, Offset) = (float.PositiveInfinity, 0f);
        }

        protected override void OnResumed(float seconds) => Step(seconds);

        protected override void BeforeSearch(float deltaTime) => Step(deltaTime);

        void Step(float dt)
        {
            _dt = dt;
            _since += dt;
            for (int i = 0; i < _points.Length; i++) _points[i].Step(dt, _settings.Recovery);
        }

        protected override void AfterSearch()
        {
            MotionPoseLayer? layer = Character.Module<MotionPoseLayer>();
            float acts = Character.IsPlaying || layer != null && layer.IsAiming ? 1f : layer != null ? layer.ActionWeight(HumanBodyBones.Chest) : 0f;
            _weight.Step(Mathf.Lerp(1f, _actionWeight, acts), Offset < 1e-3f ? 0f : Ease, _dt);
            float largest = 0f;
            foreach (FlinchPoint each in _points) largest = Mathf.Max(largest, each.Offset.Length());
            float keeps = FlinchPoint.Limit(largest, _settings.MaxOffset * Size) * _weight.Value;
            Offset = largest * keeps;
            MotionHands? hands = Character.Module<MotionHands>();
            _hands[0] = new FlinchHands
            {
                Access = Offset > 0f && hands != null ? hands.Access : default,
                LeftFollow = Follow(Hands.Left, HumanBodyBones.LeftHand, layer, hands), RightFollow = Follow(Hands.Right, HumanBodyBones.RightHand, layer, hands),
            };
            Quaternion facing = Facing;
            for (int i = 0; i < _points.Length; i++) _now[i] = facing * _points[i].Offset.ToUnity() * keeps;
        }

        /// <summary>An action decides over an object that is held during it.</summary>
        float Follow(Hands hand, HumanBodyBones bone, MotionPoseLayer? layer, MotionHands? hands)
        {
            float holds = Mathf.Max(hands != null ? hands.HoldWeight(hand) : 0f, layer != null ? layer.HandStabilization : 0f);
            float acts = (ActionHands & hand) != 0 || layer != null && layer.IsAiming ? 1f : layer != null ? layer.ActionWeight(bone) : 0f;
            return Mathf.Lerp(Mathf.Lerp(1f, _heldFollow, holds), _actionFollow, acts);
        }

        float Size => Character.Matcher?.Scale ?? 1f;

        Quaternion Facing => Quaternion.Euler(0f, Character.RenderedRoot.Yaw * Mathf.Rad2Deg, 0f);

        Vector3? PlaceOf(int i)
        {
            if (i != FlinchJob.Top) return _bones[i] is { } bone ? bone.position : null;
            Transform head = _bones[FlinchJob.Head]!;
            return head.position + head.rotation * _headUp * Size;
        }

        protected override void OnDrawDebug(MotionDebugDraw draw)
        {
            if (_since > _settings.Recovery) return;
            Vector3 push = transform.TransformDirection(_push) * 0.35f;
            draw.Arrow(transform.TransformPoint(_point) - push, push, new Color(0.90f, 0.35f, 0.20f));
            draw.Value("Flinch", $"{Offset * 100f:F0} cm");
        }
    }

    struct FlinchHands
    {
        public HandsAccess Access;
        /// <summary>Share of the displacement with which each hand moves.</summary>
        public float LeftFollow, RightFollow;
    }

    /// <summary>Displaces the joints of the body. Each bone turns as the line to its next joint does, the feet keep their place.</summary>
    [BurstCompile]
    unsafe struct FlinchJob : IAnimationJob
    {
        public const int Head = 5, Top = 6, Points = 17;
        const int Chest = 2, UpperChest = 3, LeftArm = 7, RightArm = 10, LeftLeg = 13, RightLeg = 15;
        /// <summary>Share by which the hips sink when they are displaced or a knee is pushed in the direction it bends.</summary>
        const float Sinks = 0.35f;

        /// <summary>Share of their displacement by which the hips sink at most to keep a foot in reach.</summary>
        const float MostSinks = 0.5f;
        /// <summary>Fraction of the length of a leg that it may be stretched to.</summary>
        const float Stretch = 0.97f;

        /// <summary>The displaced joints. <see cref="Top"/> is the top of the head.</summary>
        public static readonly HumanBodyBones[] Bones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.Head, HumanBodyBones.LastBone,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg,
        };

        /// <summary>Displacement of each joint in world space.</summary>
        [ReadOnly] public NativeArray<Vector3> Now;
        [ReadOnly] public NativeArray<TransformStreamHandle> Joints;
        [ReadOnly] public NativeArray<FlinchHands> Hands;
        public LegHandles Legs;
        public ArmHandles Left, Right;
        public LegRig Rig;
        /// <summary>From the head bone to the top of the head, in the space of the bone.</summary>
        public Vector3 HeadUp;
        /// <summary>One bit per joint the avatar has.</summary>
        public int Has;

        public void ProcessRootMotion(AnimationStream stream) { }

        public void ProcessAnimation(AnimationStream stream)
        {
            bool moves = false;
            for (int i = 0; i < Points; i++) moves |= Now[i].sqrMagnitude > 1e-8f;
            if (!moves) return;

            Vector3* was = stackalloc Vector3[Points];
            Quaternion* turned = stackalloc Quaternion[Points];
            for (int i = 0; i < Points; i++)
                if (i != Top && Exists(i)) (was[i], turned[i]) = (Joints[i].GetPosition(stream), Joints[i].GetRotation(stream));
            FlinchHands hands = Hands[0];
            hands.Access.Remember(was[LeftArm + 2], turned[LeftArm + 2], was[RightArm + 2], turned[RightArm + 2]);
            int chest = Exists(UpperChest) ? UpperChest : Exists(Chest) ? Chest : Chest - 1;
            hands.Access.KeepChest(was[chest], turned[chest], hands.LeftFollow, hands.RightFollow);
            was[Top] = was[Head] + turned[Head] * HeadUp;
            Legs.Stream = stream;
            Vector3 leftFoot = Legs.GetPosition(LegBone.LeftFoot), rightFoot = Legs.GetPosition(LegBone.RightFoot);
            Quaternion leftStands = Legs.GetRotation(LegBone.LeftFoot), rightStands = Legs.GetRotation(LegBone.RightFoot);

            float sinks = Sinks * Mathf.Max(Now[0].magnitude, Mathf.Max(Bends(was, LeftLeg, leftFoot), Bends(was, RightLeg, rightFoot)));
            Joints[0].SetPosition(stream, was[0] + Now[0] + Vector3.down * sinks);
            Vector3 hips = was[RightLeg] - was[LeftLeg], hipsNow = hips + Now[RightLeg] - Now[LeftLeg];
            Vector3 shoulders = was[RightArm] - was[LeftArm], shouldersNow = shoulders + Now[RightArm] - Now[LeftArm];
            for (int i = 0; i <= Head; i++)
            {
                if (!Exists(i)) continue;
                // The spine starts close to the hips, so that line would turn them too much.
                int next = i == 0 ? Chest : i + 1;
                while (!Exists(next)) next++;
                Vector3 up = was[next] - was[i], upNow = up + Now[next] - Now[i];
                float share = i / (float)UpperChest;
                Quaternion turn = i > UpperChest
                    ? Quaternion.FromToRotation(up, upNow)
                    : Frame(upNow, Vector3.Lerp(hipsNow, shouldersNow, share)) * Quaternion.Inverse(Frame(up, Vector3.Lerp(hips, shoulders, share)));
                Joints[i].SetRotation(stream, turn * turned[i]);
            }
            for (int arm = LeftArm; arm <= RightArm; arm += RightArm - LeftArm)
                for (int i = arm; i < arm + 2; i++)
                    Joints[i].SetRotation(stream, Quaternion.FromToRotation(was[i + 1] - was[i], was[i + 1] + Now[i + 1] - was[i] - Now[i]) * turned[i]);

            // Hips that moved away from a foot sink until the leg reaches it again. A foot far behind in a stride would pull them down too much and lets go instead.
            float more = Mathf.Min(Mathf.Max(Beyond(stream, was, LeftLeg, leftFoot), Beyond(stream, was, RightLeg, rightFoot)), MostSinks * Now[0].magnitude);
            Joints[0].SetPosition(stream, Joints[0].GetPosition(stream) + Vector3.down * more);
            Leg(stream, was, turned, LeftLeg, LegBone.LeftThigh, leftFoot, leftStands);
            Leg(stream, was, turned, RightLeg, LegBone.RightThigh, rightFoot, rightStands);
            Legs.Stream = default;
            Keep(stream, ref Left, was[LeftArm + 2], turned[LeftArm + 2], hands.LeftFollow);
            Keep(stream, ref Right, was[RightArm + 2], turned[RightArm + 2], hands.RightFollow);
        }

        /// <summary>Returns a hand to its place before the flinch. The body moves under it.</summary>
        static void Keep(AnimationStream stream, ref ArmHandles arm, Vector3 at, Quaternion turned, float follow)
        {
            if (follow < 1f) arm.Reach(stream, at, turned, 1f - follow);
        }

        /// <summary>Distance in metres by which a knee is pushed in the direction it bends. A straight leg has no such direction.</summary>
        float Bends(Vector3* was, int leg, Vector3 foot)
        {
            Vector3 down = foot - was[leg], aside = was[leg + 1] - was[leg];
            aside -= down * (Vector3.Dot(aside, down) / Mathf.Max(down.sqrMagnitude, 1e-6f));
            return Mathf.Max(0f, Vector3.Dot(Now[leg + 1], aside) / (aside.magnitude + 0.02f));
        }

        /// <summary>Height in metres by which a thigh has to sink for its foot to be in reach.</summary>
        float Beyond(AnimationStream stream, Vector3* was, int leg, Vector3 foot)
        {
            float full = Vector3.Distance(was[leg], was[leg + 1]) + Vector3.Distance(was[leg + 1], foot), reach = Mathf.Max(full * Stretch, Vector3.Distance(was[leg], foot));
            Vector3 to = Joints[leg].GetPosition(stream) - foot;
            float aside = to.x * to.x + to.z * to.z;
            return Mathf.Max(0f, to.y - Mathf.Sqrt(Mathf.Max(reach * reach - aside, 0f)));
        }

        void Leg(AnimationStream stream, Vector3* was, Quaternion* turned, int i, LegBone bone, Vector3 foot, Quaternion stands)
        {
            Vector3 thigh = Joints[i].GetPosition(stream);
            Joints[i].SetRotation(stream, Quaternion.FromToRotation(was[i + 1] - was[i], was[i + 1] + Now[i + 1] - thigh) * turned[i]);
            Vector3 knee = Joints[i + 1].GetPosition(stream);
            Joints[i + 1].SetRotation(stream, Quaternion.FromToRotation(foot - was[i + 1], foot - knee) * turned[i + 1]);
            Rig.Solve(ref Legs, bone, foot);
            // A knee that was pushed past its straight position bends the right way only now.
            if ((Legs.GetPosition(bone + 2) - foot).sqrMagnitude > 1e-6f) Rig.Solve(ref Legs, bone, foot);
            Legs.SetRotation(bone + 2, stands);
        }

        /// <summary>Whether a joint hangs from the one before it.</summary>
        public static bool Carried(int joint) => joint is > LeftArm and < RightArm or > RightArm and < LeftLeg;

        bool Exists(int joint) => (Has & 1 << joint) != 0;

        static Quaternion Frame(Vector3 up, Vector3 right) => Quaternion.LookRotation(Vector3.Cross(right, up), up);
    }
}
