#nullable enable
using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Posefinder.Unity
{
    /// <summary>Direction in the local space of a bone that is aligned with the aim direction, for example the arrow of a bow.</summary>
    [Serializable]
    public struct AimAxis
    {
        public Transform? Bone;
        /// <summary>Direction in the local space of the bone.</summary>
        public Vector3 Axis;

        public AimAxis(Transform bone, Vector3 axis) => (Bone, Axis) = (bone, axis);
    }

    /// <summary>A clip with its weight on each part of the body, from 0 to 1. The remainder is controlled by the locomotion. Omitted weights use defaults: the
    /// weight of a hand is 1 if its arm has a weight, the torso follows the clip except in a moving base pose, and the head follows the clip only in a played
    /// pose.</summary>
    [Serializable]
    public struct LayerPose : IEquatable<LayerPose>
    {
        const float Fits = float.NaN;

        public AnimationClip? Clip;
        [Range(0f, 1f)] public float LeftArm, RightArm;
        /// <summary>Weights of the fingers. Additional transforms of the mask always follow the clip.</summary>
        [Range(0f, 1f)] public float LeftHand, RightHand;
        /// <summary>Weight of the torso rotation. For aimed poses it is also the weight of the alignment.</summary>
        [Range(0f, 1f)] public float Torso;
        [Range(0f, 1f)] public float Head;

        public LayerPose(AnimationClip? clip, float leftArm = 1f, float rightArm = 1f, float? leftHand = null, float? rightHand = null, float? torso = null, float? head = null)
        {
            Clip = clip;
            LeftArm = leftArm;
            RightArm = rightArm;
            LeftHand = leftHand ?? Fits;
            RightHand = rightHand ?? Fits;
            Torso = torso ?? Fits;
            Head = head ?? Fits;
        }

        public static implicit operator LayerPose(AnimationClip? clip) => new(clip);

        /// <summary>Replaces omitted weights by defaults.</summary>
        internal LayerPose Fitted(float chest, float head)
        {
            LayerPose fitted = this;
            if (float.IsNaN(LeftHand)) fitted.LeftHand = LeftArm > 0f ? 1f : 0f;
            if (float.IsNaN(RightHand)) fitted.RightHand = RightArm > 0f ? 1f : 0f;
            if (float.IsNaN(Torso)) fitted.Torso = chest;
            if (float.IsNaN(Head)) fitted.Head = head;
            return fitted;
        }

        /// <summary>Interpolates the weights. The clip is taken from the first pose.</summary>
        internal static LayerPose Between(in LayerPose a, in LayerPose b, float share) => share <= 0f ? a : new(a.Clip, Mathf.Lerp(a.LeftArm, b.LeftArm, share),
            Mathf.Lerp(a.RightArm, b.RightArm, share), Mathf.Lerp(a.LeftHand, b.LeftHand, share), Mathf.Lerp(a.RightHand, b.RightHand, share),
            Mathf.Lerp(a.Torso, b.Torso, share), Mathf.Lerp(a.Head, b.Head, share));

        internal LayerWeights Weights => new(LeftArm, RightArm, LeftHand, RightHand, Torso, Head, 0f);

        public bool Equals(LayerPose other) => Clip == other.Clip && LeftArm == other.LeftArm && RightArm == other.RightArm && LeftHand == other.LeftHand
            && RightHand == other.RightHand && Torso == other.Torso && Head == other.Head;
    }

    /// <summary>Weights of the locomotion while an action clip plays and the character moves, from 0 to 1.</summary>
    [Serializable]
    public struct LocomotionBlend
    {
        [Tooltip("Weight of the locomotion's torso rotation (yaw and roll with each step) added to the clip.")]
        [Range(0f, 1f)] public float TorsoRotation;
        [Tooltip("Weight of the locomotion's lean added to the clip.")]
        [Range(0f, 1f)] public float TorsoLean;
        [Tooltip("Weight of the clip's pelvis height while the pose search controls the legs. 0 uses the pelvis height of the locomotion, which drops at a start. The legs are adapted by inverse kinematics.")]
        [Range(0f, 1f)] public float PelvisHeight;
        [Tooltip("Weight of the locomotion's arm swing. It replaces the clip's arm motion by this share, scaled by speed.")]
        [Range(0f, 1f)] public float ArmSwing;
        [Tooltip("Weight of the hand stabilization inside the time range set by StabilizeHands. 1 keeps the hands and the weapon exactly on the clip's path.")]
        [Range(0f, 1f)] public float Stabilization;
        [Tooltip("Weight of an early release of the upper body to the base pose and the locomotion after the action. 0 plays the clip to its end.")]
        [Range(0f, 1f)] public float Release;
        [Tooltip("Duration of the release in seconds at running speed. It takes longer at lower speeds.")]
        [Range(0.05f, 1.5f)] public float ReleaseTime;

        public static LocomotionBlend Default => new() { TorsoRotation = 0.4f, TorsoLean = 0.4f, PelvisHeight = 0.5f, ArmSwing = 0f, Stabilization = 1f, Release = 0f, ReleaseTime = 0.35f };
    }

    /// <summary>Current weights of the layered clips per part of the body, from 0 to 1.</summary>
    public readonly struct LayerWeights
    {
        public readonly float LeftArm, RightArm, LeftHand, RightHand, Torso, Head, LowerBody;

        public LayerWeights(float leftArm, float rightArm, float leftHand, float rightHand, float chest, float head, float legs)
            => (LeftArm, RightArm, LeftHand, RightHand, Torso, Head, LowerBody) = (leftArm, rightArm, leftHand, rightHand, chest, head, legs);

        /// <summary>Interpolates the weights, with a separate factor for the lower body.</summary>
        internal static LayerWeights Between(in LayerWeights a, in LayerWeights b, float above, float legs) => new(Mathf.Lerp(a.LeftArm, b.LeftArm, above),
            Mathf.Lerp(a.RightArm, b.RightArm, above), Mathf.Lerp(a.LeftHand, b.LeftHand, above), Mathf.Lerp(a.RightHand, b.RightHand, above),
            Mathf.Lerp(a.Torso, b.Torso, above), Mathf.Lerp(a.Head, b.Head, above), Mathf.Lerp(a.LowerBody, b.LowerBody, legs));
    }

    /// <summary>
    /// Plays clips of the game on top of the pose search: a permanent base pose, such as holding a weapon, and individual poses and actions. One clip controls the
    /// upper body at a time. The lower body is controlled by the pose search or by the clip. Transitions are inertially blended. The weights per part of the body
    /// are defined by a <see cref="LayerPose"/>. For aimed poses the torso is aligned with the aim direction, the pelvis follows within the limits of <see
    /// cref="HipTwist"/>, and the spine compensates for the remainder.
    /// </summary>
    [AddComponentMenu("Posefinder/Motion Pose Layer")]
    public sealed unsafe class MotionPoseLayer : MotionModule
    {
        [Tooltip("Base pose while the character stands.")]
        [SerializeField] LayerPose _standing = new LayerPose(null).Fitted(1f, 0f);
        [Tooltip("Base pose while the character moves. If empty, the standing pose is used.")]
        [SerializeField] LayerPose _moving = new LayerPose(null).Fitted(0f, 0f);
        [Tooltip("Base pose while the character crouches. If empty, the standing pose is used.")]
        [SerializeField] LayerPose _crouched = new LayerPose(null).Fitted(0f, 0f);
        [Tooltip("Arms, fingers and additional transforms, such as weapon bones, that are controlled by the layered clips. If empty, both arms with all fingers are used. Torso and head are controlled by the pose weights.")]
        [SerializeField] AvatarMask? _mask;
        [Tooltip("Weight of the periodic torso motion of the locomotion (steps and breathing) under the base pose.")]
        [Range(0f, 1f), SerializeField] float _locomotionWeight = 0.65f;
        [Tooltip("Weight of the periodic torso motion of the locomotion under a pose that is aligned with the aim direction. The alignment is not affected.")]
        [Range(0f, 1f), SerializeField] float _aimLocomotionWeight = 0.5f;
        [Tooltip("Weights of the locomotion while an action clip plays and the character moves.")]
        [SerializeField] LocomotionBlend _actionBlend = LocomotionBlend.Default;
        [Tooltip("Distribution of additional torso rotation over the spine bones, from the lowest to the highest.")]
        [SerializeField] Vector3 _spineWeights = new Vector3(0.4f, 0.35f, 0.25f);
        [Tooltip("Limits of the rotation between pelvis and torso.")]
        [SerializeField] TwistSettings _hipTwist = TwistSettings.Default;

        /// <summary>Speeds in metres per second above which the character counts as moving and below which it counts as standing.</summary>
        const float Moves = 0.6f, Stops = 0.3f;
        /// <summary>Speed in metres per second from which the release has its full rate.</summary>
        const float Runs = 3f;

        MotionCharacter _character => Character;
        Animator _animator = null!;
        ClipFacing _stands = null!;
        AnimationMixerPlayable _clips;
        AnimationScriptPlayable _layers;
        readonly Dictionary<AnimationClip, int> _slots = new();
        NativeArray<BodyJoint> _joints;
        NativeArray<BodyMemory> _memory;
        NativeArray<BodyBlend> _blend;
        NativeArray<BodyInput> _now;
        int _slot, _under;
        Twist _waist;
        Vector3 _stood;
        AnimationClip? _shown, _raised;
        AimAxis _line;
        TransformStreamHandle _lineBone;
        float _time, _legsUntil, _keepFrom, _keepUntil, _released, _seconds, _speed;
        bool _isStart, _walks, _legsGiven, _legsShown, _isNew, _let, _fresh;

        /// <summary>Selects the crouched base pose.</summary>
        public bool Crouching { get; set; }
        /// <summary>Disables the layer temporarily, for example while the hands are used for climbing.</summary>
        public bool Suspended { get; set; }
        /// <summary>Has to be set while the character is airborne. The pelvis is then not rotated toward the aim direction.</summary>
        public bool Airborne { get; set; }
        /// <summary>The hands that a traversal move uses. The layer does not control their arms until the move is complete.</summary>
        internal Hands UsedHands;
        /// <summary>World direction for aimed poses, including pitch. Null uses the facing of the character.</summary>
        public Vector3? AimDirection { get; set; }
        /// <summary>Current time of the played clip in seconds. It advances automatically and can be set in every step to synchronize it with the game.</summary>
        public float ClipTime { get => _time; set => _time = value; }
        public AnimationClip? ActiveClip => _raised;
        /// <summary>The clip that currently controls the upper body, or null.</summary>
        public AnimationClip? CurrentClip => _shown;
        /// <summary>Whether the played clip currently controls the lower body.</summary>
        public bool IsFullBody => _raised != null && _legsShown;
        /// <summary>Weight of the periodic torso motion of the locomotion under the base pose.</summary>
        public float LocomotionWeight { get => _locomotionWeight; set => _locomotionWeight = Mathf.Clamp01(value); }
        public float AimLocomotionWeight { get => _aimLocomotionWeight; set => _aimLocomotionWeight = Mathf.Clamp01(value); }
        /// <summary>Default weights of the locomotion for action clips.</summary>
        public LocomotionBlend ActionBlend { get => _actionBlend; set => _actionBlend = value; }
        /// <summary>Progress of the release of the played clip, from 0 to 1.</summary>
        public float ReleaseWeight => _raised == null ? 0f : _blending.Release * Mathf.SmoothStep(0f, 1f, _released);
        public TwistSettings HipTwist { get => _hipTwist; set => _hipTwist = value; }
        /// <summary>Distribution of additional torso rotation over the spine bones, from the lowest to the highest.</summary>
        public Vector3 SpineWeights { get => _spineWeights; set => _spineWeights = value; }
        /// <summary>Current weights including transitions.</summary>
        public LayerWeights Weights => _shares;

        /// <summary>Sets the base pose, for example after a weapon change.</summary>
        public void SetBasePose(LayerPose standing, LayerPose moving, LayerPose crouched, AvatarMask? mask = null, float blendTime = 0.2f)
        {
            bool sameMask = mask == null || mask == _mask;
            (_standing, _moving, _crouched) = (standing.Fitted(1f, 0f), moving.Fitted(0f, 0f), crouched.Fitted(0f, 0f));
            if (!sameMask)
            {
                _mask = mask;
                Reattach();
            }
            _seconds = blendTime;
        }

        /// <summary>Plays a clip on top of the base pose. A non-looping clip holds its last frame until <see cref="Stop"/> is called.</summary>
        /// <param name="pose">Clip and weights. A clip without weights controls the complete upper body.</param>
        /// <param name="fullBodyUntil">Time of the clip in seconds up to which it also controls the lower body. Afterwards the pose search takes over as soon as the
        /// character moves, starting from the rendered pose. 0 never controls the lower body, infinity always.</param>
        /// <param name="aimAxis">Bone direction that is aligned with <see cref="AimDirection"/>. By default the forward direction of the clip.</param>
        /// <param name="blendTime">Duration of the transition in seconds.</param>
        /// <param name="blend">Weights of the locomotion for this clip. <see cref="ActionBlend"/> by default.</param>
        /// <remarks>A clip played with <paramref name="fullBodyUntil"/> or <see cref="StabilizeHands"/> is an action: the rotation and lean of the locomotion are
        /// added to it while the character moves, see <see cref="LocomotionBlend"/>. Other clips are poses that stay
        /// aligned with the aim direction.</remarks>
        public void Play(LayerPose pose, float fullBodyUntil = 0f, AimAxis aimAxis = default, float blendTime = 0.2f, LocomotionBlend? blend = null)
        {
            AnimationClip? clip = pose.Clip;
            if (clip == null) throw new ArgumentException("The pose has no clip.", nameof(pose));
            _raised = clip;
            _raisedPose = pose.Fitted(1f, 1f);
            _time = 0f;
            _isNew = true;
            _legsUntil = fullBodyUntil;
            _legsGiven = fullBodyUntil <= 0f;
            (_keepFrom, _keepUntil) = (float.PositiveInfinity, float.NegativeInfinity);
            _released = 0f;
            _blending = blend ?? _actionBlend;
            _line = aimAxis;
            _seconds = blendTime;
            if (aimAxis.Bone != null) _lineBone = _animator.BindStreamTransform(aimAxis.Bone);
            _stands = ClipFacing.Of(_animator, clip);
        }

        /// <summary>Keeps the hands and attached objects on the path of the clip during a time range, for example while a weapon can hit. Pelvis and spine continue
        /// to react to the locomotion, and the arms compensate by inverse kinematics. Call it after <see cref="Play"/>, and again for each further range. The
        /// release starts after the range.</summary>
        /// <param name="from">Start time of the range in the clip in seconds.</param>
        /// <param name="until">End time of the range in the clip in seconds. Infinity extends it to the end.</param>
        public void StabilizeHands(float from, float until) => (_keepFrom, _keepUntil) = (from, until);

        /// <summary>Duration of the transition into and out of the stabilization in seconds.</summary>
        const float KeepEase = 0.12f;

        /// <summary>Whether the played clip is an action and not a pose aligned with the aim direction.</summary>
        bool Acts => _legsUntil > 0f || _keepUntil >= _keepFrom;

        /// <summary>Current weight of the hand stabilization.</summary>
        float Keeps
        {
            get
            {
                if (_raised == null || _keepUntil < _keepFrom) return 0f;
                float off = Mathf.Max(_keepFrom - _time, _time - _keepUntil);
                return Mathf.SmoothStep(1f, 0f, off / KeepEase);
            }
        }

        /// <summary>Ends the played clip and returns to the base pose.</summary>
        public void Stop(float blendTime = 0.2f)
        {
            if (_raised == null) return;
            _raised = null;
            _seconds = blendTime;
        }

        /// <summary>Samples clips in advance, for example during loading. Otherwise a clip is sampled when it is played for the first time, which takes one to two
        /// milliseconds per clip and avatar.</summary>
        public void Preload(params AnimationClip[] clips)
        {
            foreach (AnimationClip clip in clips)
            {
                ClipFacing.Of(_animator, clip);
                if (IsAttached) Slot(clip);
            }
        }

        internal override bool AppliesTorsoOffset => true;

        protected override void OnEnable()
        {
            _animator = GetComponent<Animator>();
            base.OnEnable();
            _character.PoseLayer = this;
            // The first sampled clip takes about ten times as long as the following ones.
            if (_standing.Clip != null) ClipFacing.Of(_animator, _standing.Clip);
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            if (_character != null && _character.PoseLayer == this) _character.PoseLayer = null;
        }

        protected internal override ModulePlayables OnAttach(PlayableGraph graph)
        {
            _joints = BodyJoint.Of(_animator, _mask);
            _memory = new NativeArray<BodyMemory>(_joints.Length, Allocator.Persistent);
            _blend = new NativeArray<BodyBlend>(1, Allocator.Persistent);
            _now = new NativeArray<BodyInput>(1, Allocator.Persistent);
            _slot = _under = -1;
            _laid = false;
            _clips = AnimationMixerPlayable.Create(graph, 0);
            _layers = AnimationScriptPlayable.Create(graph, new BodyJob
            {
                Joints = _joints, Memory = _memory, Blend = _blend, Input = _now, State = _character.State, Spine = SpineHandles.Of(_animator),
                Pelvis = _animator.BindStreamTransform(_animator.GetBoneTransform(HumanBodyBones.Hips)),
                Straight = Quaternion.Inverse(RestPose.Of(_animator, BodyJoint.Chest(_animator))), Left = BodyArm.Of(_animator, true), Right = BodyArm.Of(_animator, false),
            }, 2);
            graph.Connect(_clips, 0, _layers, 0);
            _layers.SetInputWeight(0, 0f);
            _isStart = _fresh = true;
            _shown = null;
            return new ModulePlayables
            {
                BeforeFootLocking = _layers,
                AfterFootLocking = AnimationScriptPlayable.Create(graph, new RememberJob { Joints = _joints, Memory = _memory, Blend = _blend }, 1),
            };
        }

        protected internal override void OnDetach()
        {
            _slots.Clear();
            _plays.Clear();
            _joints.Dispose();
            _memory.Dispose();
            _blend.Dispose();
            _now.Dispose();
            _character.GameLegs = false;
            _character.HipYaw = _character.HipYawTarget = _character.RootLock = 0f;
            _character.Bob = _character.FeetShare = 1f;
            _shares = _sharesBefore = default;
            _waist.Reset();
        }

        /// <summary>Resets the state after a discontinuous movement.</summary>
        protected internal override void OnTeleported()
        {
            _fresh = true;
            _waist.Reset();
            _stood = transform.position;
        }

        /// <summary>Advances the played clip by the time without updates.</summary>
        protected internal override void OnResumed(float seconds)
        {
            if (_raised != null) _time += seconds;
        }

        /// <summary>Determines the weights and the yaw of the pelvis for this step.</summary>
        protected internal override void BeforeSearch(float dt)
        {
            if (!IsAttached) return;
            if (_isStart) _stood = transform.position;
            _isStart = false;
            if (dt <= 0f) return;
            Vector3 went = transform.position - _stood;
            _stood = transform.position;
            _speed = new Vector2(went.x, went.z).magnitude / dt;
            _walks = _speed > (_walks ? Stops : Moves);
            if (_raised != null)
            {
                if (!_isNew) _time += dt;
                if (!_legsGiven && _time >= _legsUntil && _walks) _legsGiven = true;
                if (Acts && _legsGiven && _time >= Mathf.Max(_legsUntil, _keepUntil)) _released = Mathf.Min(1f, _released + dt / Mathf.Max(_blending.ReleaseTime, 0.01f) * Mathf.Clamp01(_speed / Runs));
            }

            LayerPose pose = Crouching ? _crouched : _walks || _raised != null ? _moving : _standing;
            if (pose.Clip == null)
            {
                // The standing clip with the torso and head weights of the requested pose.
                (float chest, float head) = (pose.Torso, pose.Head);
                pose = _standing;
                (pose.Torso, pose.Head) = (chest, head);
            }
            if (!_character.IsPlaying) UsedHands = Hands.None;
            if (UsedHands != Hands.None)
            {
                (pose.Torso, pose.Head) = (0f, 0f);
                if ((UsedHands & Hands.Left) != 0) (pose.LeftArm, pose.LeftHand) = (0f, 0f);
                if ((UsedHands & Hands.Right) != 0) (pose.RightArm, pose.RightHand) = (0f, 0f);
            }
            _after = pose;
            if (_raised != null) pose = _raisedPose;
            AnimationClip? now = Suspended || UsedHands == Hands.Both ? null : pose.Clip;
            bool legs = now != null && _raised != null && !_legsGiven;
            bool walkedHold = now != null && _raised == null && (_walks || Crouching);
            // The control of the torso changes with the clip and between standing and moving.
            bool upper = now != _shown || now != null && !pose.Equals(_pose) || walkedHold != _runs || _isNew;
            bool lower = legs != _legsShown || _isNew && legs;
            _runs = walkedHold;
            BodyBlend blend = _blend[0];
            if (_fresh)
            {
                blend = default;
                _fresh = false;
            }
            else
            {
                if (upper) blend.Cut(1, _seconds > 0f ? _seconds : 0.25f);
                if (lower) blend.Cut(0, _seconds > 0f ? _seconds : 0.25f);
            }
            _seconds = 0f;
            blend.Step++;
            blend.DeltaTime = dt;
            blend.Advance(dt);
            _blend[0] = blend;
            _legsShown = legs;
            _isNew = false;
            _let = now == null;
            _shown = now;
            _pose = pose;
            float released = ReleaseWeight;
            if (_raised != null && Acts && !_legsShown) (pose.LeftArm, pose.RightArm) = (Swung(pose.LeftArm), Swung(pose.RightArm));
            _drawn = LayerPose.Between(pose, _after.Clip != null ? _after : default, released);
            LayerWeights target = now != null ? _drawn.Weights : default;
            target = LayerWeights.Between(target, new LayerWeights(0f, 0f, 0f, 0f, 0f, 0f, legs ? 1f : 0f), 0f, 1f);
            _sharesBefore = LayerWeights.Between(_sharesBefore, _shares, upper ? 1f : 0f, lower ? 1f : 0f);
            _shares = LayerWeights.Between(_sharesBefore, target, blend.ShareOf(1), blend.ShareOf(0));

            _character.GameLegs = legs;
            _character.FeetShare = legs ? 0f : blend.ShareOf(0);
            bool raised = now != null && _raised != null;
            // The pelvis continues from its rendered yaw.
            if (lower || !raised) _from = legs || lower ? _character.DrawnHips : _character.RenderedRoot.Yaw;
            _character.RootLock = raised ? 1f - released : 0f;
            _character.Bob = raised ? Mathf.Lerp(_aimLocomotionWeight, 1f, released) : 1f;
            _character.HipYawHalfLife = _hipTwist.HalfLife;
            Turn(raised && !legs, dt);
        }

        /// <summary>Weight of the clip on an arm after the arm swing of the locomotion has been applied.</summary>
        float Swung(float arm) => arm * (1f - _blending.ArmSwing * Mathf.Clamp01(_speed / Runs));

        LocomotionBlend _blending;
        LayerPose _pose, _raisedPose;
        /// <summary>The base pose the played clip is released to, and the interpolated weights.</summary>
        LayerPose _after, _drawn;
        LayerWeights _shares, _sharesBefore;
        bool _runs;
        float _from;

        void Turn(bool turned, float dt)
        {
            if (!turned || _character.IsPlaying)
            {
                _waist.Reset();
                // Returns to the facing of the character with the half-life of the pelvis.
                float left = _legsShown || _character.IsPlaying ? 0f : _character.HipYaw * Mathf.Exp(-0.6931472f * dt / Mathf.Max(_hipTwist.HalfLife, 1e-3f));
                _character.HipYaw = Mathf.Abs(left) > 0.01f ? left : 0f;
                _character.HipYawTarget = 0f;
                return;
            }
            float facing = transform.eulerAngles.y * Mathf.Deg2Rad;
            Vector3 aim = AimDirection is { } to && to.sqrMagnitude > 1e-6f ? to : transform.forward;
            float time = _raised!.isLooping ? Mathf.Repeat(_time, _raised.length) : _time;
            _waist.Step(Mathf.Atan2(aim.x, aim.z), _stands.Hips(time) * _raisedPose.Torso, _stands.Chest(time) * _raisedPose.Torso, _character.PelvisTurn, _speed, !Airborne, _from, dt, _hipTwist);
            float turns = Mathf.Deg2Rad * (1f - ReleaseWeight);
            _character.HipYaw = Mathf.DeltaAngle(0f, (_waist.Hips - facing) * Mathf.Rad2Deg) * turns;
            _character.HipYawTarget = Mathf.DeltaAngle(0f, (_waist.Goal - facing) * Mathf.Rad2Deg) * turns;
        }

        /// <summary>Passes the input to the animation job.</summary>
        protected internal override void AfterSearch()
        {
            if (!IsAttached) return;
            BodyInput job = default;
            job.Who = _let ? ChestOwner.Search : _raised != null ? ChestOwner.Raised : _runs ? ChestOwner.Run : ChestOwner.Hold;
            job.Legs = _legsShown;
            float released = ReleaseWeight;
            job.Release = released;
            job.Acts = _raised != null && Acts;
            job.Keep = Keeps * _blending.Stabilization;
            (job.AddedRotation, job.AddedLean, job.PelvisHeight) = (_blending.TorsoRotation, _blending.TorsoLean, _blending.PelvisHeight * (1f - released));
            (job.AfterChest, job.AfterHead) = _after.Clip != null ? (_after.Torso, _after.Head) : (0f, 0f);
            job.Arms = new Vector2(_drawn.LeftArm, _drawn.RightArm);
            job.Hands = new Vector2(_drawn.LeftHand, _drawn.RightHand);
            (job.Chest, job.Head) = (_pose.Torso, _pose.Head);
            job.Facing = transform.rotation;
            job.Rendered = Quaternion.Euler(0f, _character.RenderedRoot.Yaw * Mathf.Rad2Deg, 0f);
            job.Shares = Vector3.Max(_spineWeights, Vector3.one * 0.01f);
            job.Swing = _raised != null ? Mathf.Lerp(_aimLocomotionWeight, _locomotionWeight, released) : _locomotionWeight;
            Vector3 aim = AimDirection is { } to && to.sqrMagnitude > 1e-6f ? to : transform.forward;
            job.Aim = Quaternion.LookRotation(aim);
            job.HasLine = _line.Bone != null;
            job.Line = _lineBone;
            job.Axis = _line.Axis;
            _now[0] = job;
            if (_laid == _let) _layers.SetInputWeight(0, _let ? 0f : 1f);
            _laid = !_let;
            if (_shown == null) return;
            int slot = Slot(_shown);
            if (slot != _slot)
            {
                if (_slot >= 0) _clips.SetInputWeight(_slot, 0f);
                _clips.SetInputWeight(slot, 1f);
                _slot = slot;
            }
            AnimationClipPlayable clip = _plays[slot];
            _holdTime += _blend[0].DeltaTime;
            // The base pose is blended with the clip in the mixer during the release.
            int under = released > 0f && _after.Clip != null && _after.Clip != _shown ? Slot(_after.Clip) : -1;
            if (_under >= 0 && _under != under && _under != slot) _clips.SetInputWeight(_under, 0f);
            if (under >= 0)
            {
                _clips.SetInputWeight(under, released);
                _plays[under].SetTime(Mathf.Repeat(_holdTime, Mathf.Max(_after.Clip!.length, 1e-3f)));
            }
            if (under >= 0 || _under >= 0) _clips.SetInputWeight(slot, under >= 0 ? 1f - released : 1f);
            _under = under;
            float time = _raised != null ? _time : _holdTime;
            float length = _shown.length;
            clip.SetTime(_shown.isLooping || _raised == null ? Mathf.Repeat(time, Mathf.Max(length, 1e-3f)) : Mathf.Min(time, length));
        }

        float _holdTime;
        bool _laid;
        readonly List<AnimationClipPlayable> _plays = new();

        int Slot(AnimationClip clip)
        {
            if (_slots.TryGetValue(clip, out int at)) return at;
            at = _clips.GetInputCount();
            _clips.SetInputCount(at + 1);
            AnimationClipPlayable playable = AnimationClipPlayable.Create(_character.Graph, clip);
            playable.SetSpeed(0d);
            playable.SetApplyFootIK(false);
            _character.Graph.Connect(playable, 0, _clips, at);
            _clips.SetInputWeight(at, 0f);
            _slots[clip] = at;
            _plays.Add(playable);
            return at;
        }
    }
}
