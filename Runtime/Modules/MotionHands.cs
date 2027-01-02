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
    /// <summary>An object in the hands of a character.</summary>
    [Serializable]
    public struct HeldObject
    {
        [Tooltip("Weight of the object. A heavier object trails further behind on starts, stops and turns. 0 has no effect.")]
        [Range(0f, 1f)] public float Weight;
        [Tooltip("How far the object swings past its place before it comes to rest.")]
        [Range(0f, 1f)] public float Swing;
        [Tooltip("Balance point in the local space of the object, for example near the hand for a stick or near the head for a hammer.")]
        public Vector3 Balance;
        [Tooltip("The second hand is moved along with the object.")]
        public bool TwoHanded;
        [Tooltip("Position and rotation of the second hand on the object. If empty, the second hand keeps its place from the pose relative to the first hand.")]
        public Transform? SecondGrip;

        public HeldObject(float weight, Vector3 balance, float swing = 0.3f, bool twoHanded = false, Transform? secondGrip = null)
            => (Weight, Balance, Swing, TwoHanded, SecondGrip) = (weight, balance, swing, twoHanded || secondGrip != null, secondGrip);
    }

    /// <summary>
    /// Moves the hands by inverse kinematics: a held object trails behind according to its weight or is held steady, the second hand stays on its grip, and free hands reach
    /// for points in the world. One hand leads and the other follows the object. Everything is applied after the pose layer and the foot targets. While <see
    /// cref="MotionPoseLayer.StabilizeHands"/> keeps the hands on the path of an action, held objects are not moved.
    /// </summary>
    [AddComponentMenu("Posefinder/Motion Hands")]
    public sealed unsafe class MotionHands : MotionModule
    {
        [Tooltip("How an object is held under the base pose.")]
        [SerializeField] HoldStyle _carry = HoldStyle.Carry;
        [Tooltip("How an object is held while the pose layer shows an aimed pose.")]
        [SerializeField] HoldStyle _aim = HoldStyle.Aim;

        public override int Order => 50;

        /// <summary>How an object is held under the base pose. A change is blended.</summary>
        public HoldStyle CarryStyle { get => _carry; set => _carry = value; }
        /// <summary>How an object is held while the pose layer shows an aimed pose. A change is blended.</summary>
        public HoldStyle AimStyle { get => _aim; set => _aim = value; }
        /// <summary>Offset of the held object in metres to the right, up and forward, relative to the aim direction or, without an aimed pose, to the facing of the
        /// character. Set by the game in every frame, for example for an impulse, breathing or an object that is drawn in near a wall.</summary>
        public Vector3 HandOffset { get; set; }
        /// <summary>Additional rotation of the held object about the hand in degrees: pitch, yaw and roll in the same axes as <see cref="HandOffset"/>.</summary>
        public Vector3 HandRotation { get; set; }
        /// <summary>The held object, or null.</summary>
        public Transform? Held => _held;

        struct Goal
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public bool Turns, Active;
            public float Progress, Rate;

            public void Advance(float dt) => Progress = Mathf.MoveTowards(Progress, Active ? 1f : 0f, Rate * dt);
        }

        Animator _animator = null!;
        Transform? _held;
        HeldObject _object;
        bool _left, _holds;
        float _hold, _rate, _dt;
        Goal _toLeft, _toRight;
        int _step;
        NativeArray<HandsInput> _now;
        NativeArray<HandsState> _state;

        /// <summary>Starts to hold an object. It has to be a child of the leading hand, so that it moves with it.</summary>
        /// <param name="lead">The hand the object is attached to.</param>
        public void Hold(Transform held, HeldObject settings, Hands lead = Hands.Right, float blendTime = 0.2f)
        {
            if (lead is not (Hands.Left or Hands.Right)) throw new ArgumentException("One hand has to lead.", nameof(lead));
            bool left = lead == Hands.Left;
            if (left != _left)
            {
                _hold = 0f;
                if (_state.IsCreated) _state[0] = default;
            }
            (_held, _object, _left, _holds, _rate) = (held, settings, left, true, 1f / Mathf.Max(blendTime, 1e-3f));
        }

        /// <summary>Ends the hold. The hands return to the pose.</summary>
        public void Release(float blendTime = 0.2f) => (_holds, _rate) = (false, 1f / Mathf.Max(blendTime, 1e-3f));

        /// <summary>Moves a hand to a point in world space. Call it in every frame to follow a moving target, and <see cref="LetGo"/> to end it. A hand that reaches leaves the
        /// held object.</summary>
        /// <param name="rotation">Rotation of the hand bone. Without a value the rotation of the pose is kept.</param>
        public void Reach(Hands hand, Vector3 position, Quaternion? rotation = null, float blendTime = 0.25f)
        {
            if ((hand & Hands.Left) != 0) Set(ref _toLeft);
            if ((hand & Hands.Right) != 0) Set(ref _toRight);

            void Set(ref Goal goal)
            {
                (goal.Position, goal.Active, goal.Rate) = (position, true, 1f / Mathf.Max(blendTime, 1e-3f));
                (goal.Rotation, goal.Turns) = (rotation ?? Quaternion.identity, rotation.HasValue);
            }
        }

        /// <summary>Returns a hand to the pose or to the held object.</summary>
        public void LetGo(Hands hand, float blendTime = 0.25f)
        {
            float rate = 1f / Mathf.Max(blendTime, 1e-3f);
            if ((hand & Hands.Left) != 0) (_toLeft.Active, _toLeft.Rate) = (false, rate);
            if ((hand & Hands.Right) != 0) (_toRight.Active, _toRight.Rate) = (false, rate);
        }

        /// <summary>Weight with which a hand holds the object, from 0 to 1.</summary>
        public float HoldWeight(Hands hand) => _object.TwoHanded || hand == (_left ? Hands.Left : Hands.Right) ? _hold : 0f;

        /// <summary>Whether a hand has arrived at its point.</summary>
        public bool HasReached(Hands hand) => ((hand & Hands.Left) == 0 || _toLeft.Progress >= 1f) && ((hand & Hands.Right) == 0 || _toRight.Progress >= 1f);

        protected override ModulePlayables OnAttach(PlayableGraph graph)
        {
            _animator = GetComponent<Animator>();
            _now = new NativeArray<HandsInput>(1, Allocator.Persistent);
            _state = new NativeArray<HandsState>(1, Allocator.Persistent);
            return new ModulePlayables
            {
                AfterFeet = AnimationScriptPlayable.Create(graph, new HandsJob
                {
                    Now = _now, State = (HandsState*)_state.GetUnsafePtr(), Left = ArmHandles.Of(_animator, true), Right = ArmHandles.Of(_animator, false),
                    Chest = _animator.BindStreamTransform(BodyJoint.Chest(_animator)),
                }, 1),
            };
        }

        /// <summary>For jobs of other modules that move the hands apart, see <see cref="HandsAccess"/>. Has to be read in every step.</summary>
        public HandsAccess Access => new() { State = IsAttached && _hold > 0f ? (HandsState*)_state.GetUnsafePtr() : null };

        protected override void OnDetach()
        {
            _now.Dispose();
            _state.Dispose();
        }

        protected override void OnTeleported()
        {
            if (_state.IsCreated) _state[0] = default;
        }

        protected override void BeforeSearch(float deltaTime)
        {
            _dt = deltaTime;
            _toLeft.Advance(deltaTime);
            _toRight.Advance(deltaTime);
            if (_holds && _held == null) _holds = false;
            _hold = Mathf.MoveTowards(_hold, _holds ? 1f : 0f, _rate * deltaTime);
        }

        protected override void AfterSearch()
        {
            if (!IsAttached) return;
            MotionPoseLayer? layer = Character.Module<MotionPoseLayer>();
            bool aims = layer != null && layer.IsAiming;
            RootPose root = Character.RenderedRoot;
            HandsInput now = _now[0];
            now.Step = ++_step;
            ((HandsState*)_state.GetUnsafePtr())->LeadsLeft = _left;
            now.DeltaTime = _dt;
            now.Size = _animator.humanScale * transform.lossyScale.y;
            now.Root = new Placement(root.Position, root.Rotation().ToNumericsRotation());
            now.Aim = aims ? Quaternion.LookRotation(layer!.CurrentAim) : root.Rotation();
            now.Velocity = Character.RootVelocity.ToNumerics();
            now.Style = aims ? _aim : _carry;
            now.Hold = Mathf.SmoothStep(0f, 1f, _hold) * (1f - (layer != null ? layer.HandStabilization : 0f));
            now.LeadsLeft = _left;
            now.Offset = HandOffset;
            now.Turn = Quaternion.Euler(HandRotation);
            if (_held != null)
            {
                Transform hand = _animator.GetBoneTransform(_left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                Quaternion back = Quaternion.Inverse(hand.rotation);
                // The object is a child of the hand, so its place in the hand is the same in every pose.
                now.Balance = (back * (_held.TransformPoint(_object.Balance) - hand.position)).ToNumerics();
                (now.Weight, now.Swing, now.TwoHanded, now.HasGrip) = (_object.Weight, _object.Swing, _object.TwoHanded, _object.SecondGrip != null);
                if (_object.SecondGrip is { } grip && grip != null) now.Grip = new Placement((back * (grip.position - hand.position)).ToNumerics(), (back * grip.rotation).ToNumericsRotation());
            }
            now.ToLeft = Of(_toLeft);
            now.ToRight = Of(_toRight);
            _now[0] = now;
        }

        static HandGoal Of(in Goal goal)
            => new() { Position = goal.Position, Rotation = goal.Rotation, Turns = goal.Turns, Weight = Mathf.SmoothStep(0f, 1f, goal.Progress) };

        protected override void OnDrawDebug(MotionDebugDraw draw)
        {
            if (!IsAttached) return;
            var color = new Color(0.02f, 0.66f, 0.68f);
            if (_toLeft.Progress > 0f) draw.Point(_toLeft.Position, color);
            if (_toRight.Progress > 0f) draw.Point(_toRight.Position, color);
            if (_hold <= 0f || _held == null) return;
            // The line leads from the place in the pose to the balance point.
            Vector3 balance = _held.TransformPoint(_object.Balance), trail = _state[0].Motion.Trail.ToUnity();
            draw.Point(balance, color, 0.022f);
            if (trail.magnitude > 0.005f) draw.Line(balance - trail, balance, color, 0.006f);
            draw.Value("Held object trails", $"{trail.magnitude * 100f:F0} cm");
        }
    }

    struct HandGoal
    {
        public Vector3 Position;
        public Quaternion Rotation;
        public bool Turns;
        public float Weight;
    }

    struct HandsInput
    {
        public int Step;
        public float DeltaTime, Size;
        /// <summary>The rendered root, and the aim direction or the facing.</summary>
        public Placement Root;
        public Quaternion Aim;
        public System.Numerics.Vector3 Velocity;
        public HoldStyle Style;
        /// <summary>Weight of the whole hold.</summary>
        public float Hold;
        public bool LeadsLeft, TwoHanded, HasGrip;
        /// <summary>Balance point and second grip in the space of the leading hand.</summary>
        public System.Numerics.Vector3 Balance;
        public Placement Grip;
        public float Weight, Swing;
        public Vector3 Offset;
        public Quaternion Turn;
        public HandGoal ToLeft, ToRight;
    }

    /// <summary>Keeps an object in place and in both hands while the job of another module moves the body. That module has to run before <see cref="MotionHands"/>,
    /// with an <see cref="MotionModule.Order"/> below 50.</summary>
    public unsafe struct HandsAccess
    {
        [NativeDisableUnsafePtrRestriction] internal HandsState* State;

        /// <summary>Remembers how the hands lay on the object before the change. Does nothing while no object is held.</summary>
        public readonly void Remember(Vector3 left, Quaternion leftTurned, Vector3 right, Quaternion rightTurned)
        {
            if (State == null) return;
            Placement ofLeft = new(left.ToNumerics(), leftTurned.ToNumericsRotation()), ofRight = new(right.ToNumerics(), rightTurned.ToNumericsRotation());
            (State->Displaced, State->Lead, State->Other) = (true, State->LeadsLeft ? ofLeft : ofRight, State->LeadsLeft ? ofRight : ofLeft);
        }

        /// <summary>Lets the object rest on the chest as it was before the change, so that the object does not move with it.</summary>
        /// <param name="leftFollow">How much the object moves with the chest if the left hand leads, from 0 to 1.</param>
        /// <param name="rightFollow">The same for the right hand.</param>
        public readonly void KeepChest(Vector3 position, Quaternion rotation, float leftFollow, float rightFollow)
        {
            if (State == null) return;
            (State->ChestPosition, State->ChestRotation, State->ChestKept) = (position, rotation, 1f - (State->LeadsLeft ? leftFollow : rightFollow));
        }
    }

    /// <summary>State of the hands in native memory, because jobs are copied.</summary>
    struct HandsState
    {
        public int Step;
        public HeldMotion Motion;
        /// <summary>Filtered position of the chest relative to the rendered root, on which an aimed hold rests.</summary>
        public System.Numerics.Vector3 Shoulders;
        /// <summary>Weight of the second hand on the object.</summary>
        public Spring Second;
        public bool Begun, LeadsLeft;
        /// <summary>Whether another change to the pose moved the hands apart, and how they lay before it.</summary>
        public bool Displaced;
        public Placement Lead, Other;
        /// <summary>The chest before that change, and how much of it counts.</summary>
        public Vector3 ChestPosition;
        public Quaternion ChestRotation;
        public float ChestKept;
    }

    [BurstCompile]
    unsafe struct HandsJob : IAnimationJob
    {
        [ReadOnly] public NativeArray<HandsInput> Now;
        [NativeDisableUnsafePtrRestriction] public HandsState* State;
        public ArmHandles Left, Right;
        public TransformStreamHandle Chest;

        public void ProcessRootMotion(AnimationStream stream) { }

        public void ProcessAnimation(AnimationStream stream)
        {
            HandsInput now = Now[0];
            // Repeated evaluations of the same step do not change the state.
            float dt = State->Step != now.Step ? now.DeltaTime : 0f;
            State->Step = now.Step;
            ref ArmHandles lead = ref now.LeadsLeft ? ref Left : ref Right;
            ref ArmHandles other = ref now.LeadsLeft ? ref Right : ref Left;
            HandGoal toLead = now.LeadsLeft ? now.ToLeft : now.ToRight, toOther = now.LeadsLeft ? now.ToRight : now.ToLeft;

            Placement hand = Of(stream, ref lead), second = Of(stream, ref other);
            if (now.Hold > 0f) Carry(stream, ref lead, hand, now, dt);
            else
            {
                State->Motion.Reset();
                State->Begun = false;
            }
            Reach(stream, ref lead, toLead);
            Placement led = Of(stream, ref lead);
            float shares = 0f;
            if (now.TwoHanded && now.Hold > 0f)
            {
                Placement between = State->Displaced ? State->Lead.To(State->Other) : hand.To(second);
                Placement grip = led.Then(now.HasGrip ? now.Grip : between);
                Vector3 to = grip.Position.ToUnity();
                // The hand leaves the object before the arm would be stretched completely.
                float near = Mathf.InverseLerp(1.06f, 0.98f, Vector3.Distance(other.Upper.GetPosition(stream), to) / other.Length);
                shares = Mathf.Clamp01(State->Second.Step(near, 0.05f, dt)) * now.Hold * (1f - toOther.Weight);
                other.Reach(stream, to, grip.Rotation.ToUnityRotation(), shares);
            }
            Reach(stream, ref other, toOther);
            (State->Displaced, State->ChestKept) = (false, 0f);
        }

        void Carry(AnimationStream stream, ref ArmHandles lead, in Placement hand, in HandsInput now, float dt)
        {
            Vector3 at = Chest.GetPosition(stream);
            Quaternion stands = Chest.GetRotation(stream);
            if (State->ChestKept > 0f) (at, stands) = (Vector3.Lerp(at, State->ChestPosition, State->ChestKept), Quaternion.Slerp(stands, State->ChestRotation, State->ChestKept));
            System.Numerics.Vector3 chest = at.ToNumerics();
            System.Numerics.Vector3 shoulders = now.Root.To(new Placement(chest, System.Numerics.Quaternion.Identity)).Position;
            State->Shoulders = State->Begun ? System.Numerics.Vector3.Lerp(State->Shoulders, shoulders, 1f - Mathf.Exp(-0.6931472f * dt / 0.35f)) : shoulders;
            State->Begun = true;
            Placement anchor = now.Style.Anchor switch
            {
                HoldAnchor.Body => now.Root,
                HoldAnchor.Shoulders => new Placement(chest, stands.ToNumericsRotation()),
                HoldAnchor.Aim => new Placement(now.Root.ToWorld(State->Shoulders), now.Aim.ToNumericsRotation()),
                _ => hand,
            };
            Placement to = State->Motion.Step(hand, anchor, chest, now.Balance, now.Root.Position, now.Velocity, now.Weight, now.Swing, now.Style, now.Size, dt);
            at = to.Position.ToUnity() + now.Aim * now.Offset;
            Quaternion turned = now.Aim * now.Turn * Quaternion.Inverse(now.Aim) * to.Rotation.ToUnityRotation();
            // An arm without a correction keeps the exact pose, also when it is stretched.
            if ((at - hand.Position.ToUnity()).sqrMagnitude < 1e-8f && Quaternion.Angle(turned, hand.Rotation.ToUnityRotation()) < 0.05f) return;
            lead.Reach(stream, at, turned, now.Hold);
        }

        static void Reach(AnimationStream stream, ref ArmHandles arm, in HandGoal goal)
        {
            if (goal.Weight > 0f) arm.Reach(stream, goal.Position, goal.Turns ? goal.Rotation : arm.Hand.GetRotation(stream), goal.Weight);
        }

        static Placement Of(AnimationStream stream, ref ArmHandles arm) => new(arm.Hand.GetPosition(stream).ToNumerics(), arm.Hand.GetRotation(stream).ToNumericsRotation());
    }
}
