#nullable enable
using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Posefinder.Unity
{
    /// <summary>Direction in the local space of a bone that is aligned with the aim direction, for example the direction in which a held object points.</summary>
    [Serializable]
    public struct AimAxis
    {
        public Transform? Bone;
        /// <summary>Direction in the local space of the bone.</summary>
        public Vector3 Axis;

        public AimAxis(Transform bone, Vector3 axis) => (Bone, Axis) = (bone, axis);
    }

    /// <summary>A clip and the mask that defines its weight on each bone. The remainder is controlled by the locomotion.</summary>
    [Serializable]
    public struct LayerPose : IEquatable<LayerPose>
    {
        public AnimationClip? Clip;
        /// <summary>If empty, the default mask of the <see cref="MotionPoseLayer"/> is used.</summary>
        public PoseMask? Mask;

        public LayerPose(AnimationClip? clip, PoseMask? mask = null) => (Clip, Mask) = (clip, mask);

        public static implicit operator LayerPose(AnimationClip? clip) => new(clip);

        public readonly bool Equals(LayerPose other) => Clip == other.Clip && Mask == other.Mask;
    }

    /// <summary>A base pose and the conditions under which it is used.</summary>
    [Serializable]
    public struct BasePose : IEquatable<BasePose>
    {
        [Tooltip("Clip of the pose. If empty, the clip of the first entry is used.")]
        public AnimationClip? Clip;
        [Tooltip("Weight of the clip on each bone. If empty, the default mask is used.")]
        public PoseMask? Mask;
        [Tooltip("Speed of the character in metres per second from which the pose is used. 0 uses it at every speed.")]
        [Min(0f)] public float MinSpeed;
        [Tooltip("The pose is only used while the character requests clips with one of these comma-separated tags, for example crouch. Empty uses it always.")]
        public string Tags;
        [Tooltip("Share by which the periodic torso motion of the locomotion (steps and breathing) is reduced under this pose. 0 uses the Base Pose influence of the component, 1 holds the torso still.")]
        [Range(0f, 1f)] public float Steadiness;
        [Tooltip("The hands keep their angle to the lower arm from the clip, also while the mask leaves part of the arm swing to the locomotion. A held object then swings with the lower arm, but the hand movement of the locomotion does not turn it.")]
        public bool KeepHandAngle;
        [Tooltip("Source of the kept angle: 0 is the first frame of the first entry, for example the pose of a standing character, 1 the clip of this entry.")]
        [Range(0f, 1f)] public float HandMotion;

        public BasePose(AnimationClip? clip, PoseMask? mask = null, float minSpeed = 0f, string tags = "", float steadiness = 0f, bool keepHandAngle = false, float handMotion = 1f)
        {
            (Clip, Mask, MinSpeed, Tags) = (clip, mask, minSpeed, tags);
            (Steadiness, KeepHandAngle, HandMotion) = (steadiness, keepHandAngle, handMotion);
        }

        public readonly bool Equals(BasePose other) => Clip == other.Clip && Mask == other.Mask && MinSpeed == other.MinSpeed && (Tags ?? "") == (other.Tags ?? "") && Hold.Equals(other.Hold);

        /// <summary>The settings that apply in addition to the clip and the mask.</summary>
        internal readonly (float Steadiness, bool KeepsHands, float HandMotion) Hold => (Steadiness, KeepHandAngle, KeepHandAngle ? HandMotion : 0f);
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
        [Tooltip("Weight of the hand stabilization inside the time range set by StabilizeHands. 1 keeps the hands and the held object exactly on the clip's path.")]
        [Range(0f, 1f)] public float Stabilization;
        [Tooltip("Weight of an early release of the upper body to the base pose and the locomotion after the action. 0 plays the clip to its end.")]
        [Range(0f, 1f)] public float Release;
        [Tooltip("Duration of the release in seconds at running speed. It takes longer at lower speeds.")]
        [Range(0.05f, 1.5f)] public float ReleaseTime;

        public static LocomotionBlend Default => new() { TorsoRotation = 0.4f, TorsoLean = 0.4f, PelvisHeight = 0.5f, ArmSwing = 0f, Stabilization = 1f, Release = 0f, ReleaseTime = 0.35f };
    }

    /// <summary>
    /// Plays clips of the game on top of the pose search: a permanent base pose, such as holding an object, and individual poses and actions. One clip controls the
    /// character at a time, with the weights of a <see cref="PoseMask"/>. Transitions are inertially blended. For aimed poses the torso is aligned with the aim direction, the pelvis follows within the limits of <see
    /// cref="HipTwist"/>, and the spine compensates for the remainder.
    /// </summary>
    [AddComponentMenu("Posefinder/Motion Pose Layer")]
    public sealed unsafe class MotionPoseLayer : MotionModule
    {
        [Tooltip("Base poses. The last entry whose conditions are met is used.")]
        [SerializeField] List<BasePose> _basePoses = new();
        [Tooltip("Mask of base poses without a mask of their own.")]
        [SerializeField] PoseMask? _baseMask;
        [Tooltip("Mask of played clips without a mask of their own.")]
        [SerializeField] PoseMask? _playMask;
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
        [Tooltip("Time in seconds in which an aimed pose covers half of a change of the aim direction. 0 follows exactly. Higher values make a held object appear heavier.")]
        [SerializeField, Min(0f)] float _aimHalfLife;
        [Tooltip("Speed in metres per second above which the character counts as moving, for the base pose and for actions.")]
        [SerializeField, Min(0f)] float _moveSpeed = 0.6f;
        [Tooltip("Speed in metres per second below which a moving character counts as standing.")]
        [SerializeField, Min(0f)] float _standSpeed = 0.3f;
        [Tooltip("The pelvis is not rotated toward the aim direction while the input requests clips with one of these comma-separated tags, for example hover or prone.")]
        [SerializeField] string _noHipTwistTags = "";

        /// <summary>Names of the masks in the package that are assigned if the fields are empty.</summary>
        const string BaseMask = "Arms", PlayMask = "Upper Body";
        /// <summary>Speed in metres per second from which the release has its full rate.</summary>
        const float Runs = 3f;

        MotionCharacter _character => Character;
        Animator _animator = null!;
        ClipFacing _stands = null!;
        AnimationMixerPlayable _clips;
        AnimationScriptPlayable _layers, _remember;
        readonly Dictionary<AnimationClip, int> _slots = new();
        NativeArray<BodyJoint> _joints;
        NativeArray<BodyMemory> _memory;
        NativeArray<BodyBlend> _blend;
        NativeArray<BodyInput> _now;
        /// <summary>Vertical offset of the pelvis, and its value while the playables are replaced.</summary>
        NativeArray<float> _pelvisOffset;
        float _keptOffset;
        NativeArray<Vector2> _weights;
        int _slot, _under;
        Twist _waist;
        /// <summary>Number of searches that <see cref="_waist"/> knows of.</summary>
        int _searches;
        float _twistShare;
        Func<float, float>? _ahead;
        Vector3 _stood;
        AnimationClip? _shown, _raised;
        AimAxis _line;
        TransformStreamHandle _lineBone;
        float _time, _legsUntil, _keepFrom, _keepUntil, _released, _seconds, _speed;
        bool _isStart, _walks, _legsGiven, _legsShown, _isNew, _let, _fresh;

        /// <summary>Disables the layer temporarily, for example while the hands are used for climbing.</summary>
        public bool Suspended { get; set; }
        /// <summary>Has to be set while the character is airborne. The pelvis is then not rotated toward the aim direction.</summary>
        public bool Airborne { get; set; }
        /// <summary>The hands that something else uses, for example a traversal move. The base pose does not control their arms while it is set. <see cref="MotionTraversal"/>
        /// sets it for its moves.</summary>
        public Hands UsedHands { get; set; }
        /// <summary>World direction for aimed poses, including pitch. Null uses the facing of the character.</summary>
        public Vector3? AimDirection { get; set; }
        /// <summary>The direction the pose is currently aligned with. It follows <see cref="AimDirection"/> with <see cref="AimHalfLife"/>.</summary>
        public Vector3 CurrentAim => _aims ? Quaternion.Euler(_aim.x, _aim.y, 0f) * Vector3.forward : Wanted;
        /// <summary>Time in seconds in which half of a change of the aim direction is covered. 0 follows exactly.</summary>
        public float AimHalfLife { get => _aimHalfLife; set => _aimHalfLife = Mathf.Max(0f, value); }
        Vector3 Wanted => AimDirection is { } to && to.sqrMagnitude > 1e-6f ? to.normalized : transform.forward;
        /// <summary>Pitch and yaw of the current aim direction in degrees.</summary>
        Vector2 _aim;
        bool _aims;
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
        /// <summary>Whether the pelvis is rotated toward the aim direction. Can be changed at any time, for example while the character hovers.</summary>
        public bool HipTwistEnabled { get; set; } = true;
        /// <summary>Comma-separated tags. The pelvis is not rotated toward the aim direction while the input requests clips with one of them.</summary>
        public string NoHipTwistTags { get => _noHipTwistTags; set => (_noHipTwistTags, _stale) = (value, true); }
        /// <summary>Distribution of additional torso rotation over the spine bones, from the lowest to the highest.</summary>
        public Vector3 SpineWeights { get => _spineWeights; set => _spineWeights = value; }
        /// <summary>The base poses. The last entry whose conditions are met is used.</summary>
        public IReadOnlyList<BasePose> BasePoses => _basePoses;
        /// <summary>Mask of base poses without a mask of their own.</summary>
        public PoseMask DefaultBaseMask { get => Ready(ref _baseMask, BaseMask); set => _baseMask = value; }
        /// <summary>Mask of played clips without a mask of their own.</summary>
        public PoseMask DefaultPlayMask { get => Ready(ref _playMask, PlayMask); set => _playMask = value; }

        static PoseMask Ready(ref PoseMask? mask, string name)
        {
            if (mask == null) mask = Resources.Load<PoseMask>("Posefinder/" + name);
            return mask != null ? mask : throw new InvalidOperationException($"The mask \"{name}\" of the package was not found. Assign a default mask to the Motion Pose Layer.");
        }

        /// <summary>Sets one base pose for all states, for example after a change of the held object or of the state of the character. It can be called at any time. A clip
        /// of null removes the base pose.</summary>
        public void SetBasePose(LayerPose pose, float blendTime = 0.2f)
        {
            var only = new BasePose(pose.Clip, pose.Mask);
            if (_basePoses.Count == 1 && _basePoses[0].Equals(only)) return;
            _basePoses.Clear();
            _basePoses.Add(only);
            Changed(blendTime);
        }

        /// <summary>Sets any number of base poses. The last entry whose conditions are met is used.</summary>
        public void SetBasePoses(IReadOnlyList<BasePose> poses, float blendTime = 0.2f)
        {
            if (poses.Count > 64) throw new ArgumentException("A character can have up to 64 base poses.", nameof(poses));
            bool same = poses.Count == _basePoses.Count;
            for (int i = 0; same && i < poses.Count; i++) same = _basePoses[i].Equals(poses[i]);
            if (same) return;
            _basePoses.Clear();
            for (int i = 0; i < poses.Count; i++) _basePoses.Add(poses[i]);
            Changed(blendTime);
        }

        void Changed(float blendTime)
        {
            _stale = true;
            _seconds = blendTime;
        }

        /// <summary>Plays a clip on top of the base pose. A non-looping clip holds its last frame until <see cref="Stop"/> is called.</summary>
        /// <param name="pose">Clip and mask. Without a mask, <see cref="DefaultPlayMask"/> is used.</param>
        /// <param name="fullBodyUntil">Time of the clip in seconds up to which it controls the pelvis and the legs regardless of the mask. Afterwards the pose search takes over as soon as the
        /// character moves, starting from the rendered pose. 0 leaves the legs to the mask, infinity controls them until the end.</param>
        /// <param name="aimAxis">Bone direction that is aligned with <see cref="AimDirection"/>. By default the forward direction of the clip.</param>
        /// <param name="blendTime">Duration of the transition in seconds.</param>
        /// <param name="blend">Weights of the locomotion for this clip. <see cref="ActionBlend"/> by default.</param>
        /// <param name="hipTwist">Limits of the rotation between pelvis and torso for this clip. <see cref="HipTwist"/> by default.</param>
        /// <remarks>A clip played with <paramref name="fullBodyUntil"/> or <see cref="StabilizeHands"/> is an action: the rotation and lean of the locomotion are
        /// added to it while the character moves, see <see cref="LocomotionBlend"/>. Other clips are poses that stay
        /// aligned with the aim direction.</remarks>
        public void Play(LayerPose pose, float fullBodyUntil = 0f, AimAxis aimAxis = default, float blendTime = 0.2f, LocomotionBlend? blend = null, TwistSettings? hipTwist = null)
        {
            AnimationClip? clip = pose.Clip;
            if (clip == null) throw new ArgumentException("The pose has no clip.", nameof(pose));
            _raised = clip;
            _raisedPose = new LayerPose(clip, pose.Mask != null ? pose.Mask : DefaultPlayMask);
            _time = 0f;
            _isNew = true;
            _legsUntil = fullBodyUntil;
            _legsGiven = fullBodyUntil <= 0f;
            (_keepFrom, _keepUntil) = (float.PositiveInfinity, float.NegativeInfinity);
            _released = 0f;
            _blending = blend ?? _actionBlend;
            _twist = hipTwist;
            _line = aimAxis;
            _seconds = blendTime;
            if (aimAxis.Bone != null) _lineBone = _animator.BindStreamTransform(aimAxis.Bone);
            _stands = ClipFacing.Of(_animator, clip);
        }

        /// <summary>Keeps the hands and attached objects on the path of the clip during a time range, for example while a held object has to follow its path. Pelvis and spine continue
        /// to react to the locomotion, and the arms compensate by inverse kinematics. Call it after <see cref="Play"/>, and again for each further range. The
        /// release starts after the range.</summary>
        /// <param name="from">Start time of the range in the clip in seconds.</param>
        /// <param name="until">End time of the range in the clip in seconds. Infinity extends it to the end.</param>
        public void StabilizeHands(float from, float until) => (_keepFrom, _keepUntil) = (from, until);

        /// <summary>Duration of the transition into and out of the stabilization in seconds.</summary>
        const float KeepEase = 0.12f;

        /// <summary>Whether a pose is shown that is aligned with the aim direction.</summary>
        public bool IsAiming => _raised != null && !Acts && _shown == _raised;
        /// <summary>Weight of the played action on a bone, or 0 if none is played.</summary>
        public float ActionWeight(HumanBodyBones bone) => _raised != null && Acts ? WeightOf(bone) * (1f - ReleaseWeight) : 0f;
        /// <summary>Weight of the hand stabilization in this step.</summary>
        public float HandStabilization => _raised != null && _shown == _raised ? Keeps * _blending.Stabilization * (1f - ReleaseWeight) : 0f;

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

        protected override bool AppliesTorsoOffset => true;
        protected override bool RequiresAnimator => true;

        protected override void OnEnable()
        {
            _animator = GetComponent<Animator>();
            base.OnEnable();
            // The first sampled clip takes about ten times as long as the following ones.
            if (_basePoses.Count > 0 && _basePoses[0].Clip is { } first && first != null) ClipFacing.Of(_animator, first);
        }

#if UNITY_EDITOR
        /// <summary>Two entries for one clip: the torso follows it while the character stands, and the locomotion while it moves.</summary>
        void Reset()
        {
            (_baseMask, _playMask) = (Resources.Load<PoseMask>("Posefinder/" + BaseMask), Resources.Load<PoseMask>("Posefinder/" + PlayMask));
            _basePoses = new List<BasePose> { new(null, Resources.Load<PoseMask>("Posefinder/Arms and Torso")), new(null, _baseMask, _moveSpeed) };
        }

        void OnValidate() => _stale = true;
#endif

        protected override ModulePlayables OnAttach(PlayableGraph graph)
        {
            Collect();
            _memory = new NativeArray<BodyMemory>(_joints.Length, Allocator.Persistent);
            _weights = new NativeArray<Vector2>(_joints.Length, Allocator.Persistent);
            _blend = new NativeArray<BodyBlend>(1, Allocator.Persistent);
            _now = new NativeArray<BodyInput>(1, Allocator.Persistent);
            _starts = new NativeArray<Quaternion>(0, Allocator.Persistent);
            _pelvisOffset = new NativeArray<float>(1, Allocator.Persistent) { [0] = _keptOffset };
            _slot = _under = -1;
            _laid = _aims = false;
            _clips = AnimationMixerPlayable.Create(graph, 0);
            _layers = AnimationScriptPlayable.Create(graph, new BodyJob
            {
                Joints = _joints, Memory = _memory, Weights = _weights, Starts = _starts, LeftHand = _jointOf[(int)HumanBodyBones.LeftHand], RightHand = _jointOf[(int)HumanBodyBones.RightHand], Blend = _blend, Input = _now, Pose = _character.PoseAccess, PelvisOffset = _pelvisOffset, Spine = SpineHandles.Of(_animator),
                Pelvis = _animator.BindStreamTransform(_animator.GetBoneTransform(HumanBodyBones.Hips)),
                Straight = Quaternion.Inverse(RestPose.Of(_animator, BodyJoint.Chest(_animator))), Left = ArmHandles.Of(_animator, true), Right = ArmHandles.Of(_animator, false),
            }, 2);
            graph.Connect(_clips, 0, _layers, 0);
            _layers.SetInputWeight(0, 0f);
            _isStart = _fresh = true;
            _shown = null;
            _remember = AnimationScriptPlayable.Create(graph, new RememberJob { Joints = _joints, Memory = _memory, Blend = _blend }, 1);
            return new ModulePlayables { BeforeFeet = _layers, AfterFeet = _remember };
        }

        protected override void OnDetach()
        {
            _slots.Clear();
            _plays.Clear();
            _joints.Dispose();
            _memory.Dispose();
            _weights.Dispose();
            _starts.Dispose();
            _startOf = null;
            _blend.Dispose();
            _now.Dispose();
            _keptOffset = _pelvisOffset[0];
            _pelvisOffset.Dispose();
            _character.HipYaw = _character.HipYawTarget = _character.RootLock = 0f;
            (PoseWeight, BobWeight, FeetWeight) = (0f, 1f, Vector2.one);
            _waist.Reset();
            Plant();
        }

        /// <summary>Resets the state after a discontinuous movement.</summary>
        protected override void OnTeleported()
        {
            _fresh = true;
            _waist.Reset();
            _stood = transform.position;
        }

        /// <summary>Advances the played clip by the time without updates.</summary>
        protected override void OnResumed(float seconds)
        {
            if (_raised != null) _time += seconds;
        }

        /// <summary>Determines the weights and the yaw of the pelvis for this step.</summary>
        protected override void BeforeSearch(float dt)
        {
            if (!IsAttached) return;
            if (_isStart) _stood = transform.position;
            _isStart = false;
            if (dt <= 0f) return;
            Vector3 went = transform.position - _stood;
            _stood = transform.position;
            _speed = new Vector2(went.x, went.z).magnitude / dt;
            _walks = _speed > (_walks ? _standSpeed : _moveSpeed);
            if (_raised != null)
            {
                if (!_isNew) _time += dt;
                if (!_legsGiven && _time >= _legsUntil && _walks) _legsGiven = true;
                if (Acts && _legsGiven && _time >= Mathf.Max(_legsUntil, _keepUntil)) _released = Mathf.Min(1f, _released + dt / Mathf.Max(_blending.ReleaseTime, 0.01f) * Mathf.Clamp01(_speed / Runs));
            }

            if (_raised == null || _released <= 0f) Choose();
            LayerPose pose = _raised != null ? _raisedPose : _base;
            AnimationClip? now = Suspended || UsedHands == Hands.Both ? null : pose.Clip;
            // The base pose leaves the hands to a traversal move, a played clip does not.
            Hands used = _raised != null ? Hands.None : UsedHands;
            bool legs = now != null && _raised != null && !_legsGiven;
            bool changes = now != null && Resolve(pose.Mask!, used);
            bool other = changes && (pose.Mask != _mask || used != _used);
            // With a part of the torso controlled by the locomotion, the arms compensate for its lean.
            var hold = _raised != null && _released <= 0f ? default : _baseHold;
            other |= now != null && _raised == null && !hold.Equals(_hold);
            bool walkedHold = now != null && _raised == null && (_walks || used != Hands.None || pose.Mask![HumanBodyBones.Spine] < 1f);
            bool upper = now != _shown || other || walkedHold != _runs || _isNew;
            bool lower = legs != _legsShown || _isNew && legs || upper && ((_partsNow | (changes ? _partsNext : Parts.None)) & Parts.Legs) != 0;
            if (upper || lower) Remember(upper, lower);
            _runs = walkedHold;
            _hold = hold;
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
            if (changes) Store(pose.Mask!, used);
            if (_raised != null) StoreAfter(UsedHands);
            float released = _releaseShown = ReleaseWeight;
            // The arm swing of the locomotion replaces a part of the clip's arm motion.
            _armShare = _raised != null && Acts && !_legsShown ? 1f - _blending.ArmSwing * Mathf.Clamp01(_speed / Runs) : 1f;

            PoseWeight = legs ? 1f : 0f;
            FeetWeight = legs ? Vector2.zero : blend.ShareOf(0) * (((_partsNow | _partsAfter) & Parts.Legs) != 0 ? new Vector2(1f - Target(_jointOf[(int)HumanBodyBones.LeftFoot]), 1f - Target(_jointOf[(int)HumanBodyBones.RightFoot])) : Vector2.one);
            bool raised = now != null && _raised != null;
            // The pelvis continues from its rendered yaw.
            if (lower || !raised) _from = legs || lower ? _character.PelvisYaw : _character.RenderedRoot.Yaw;
            _character.RootLock = raised ? 1f - released : 0f;
            BobWeight = raised ? Mathf.Lerp(_aimLocomotionWeight, 1f, released) : 1f;
            _character.HipYawHalfLife = Twisted.HalfLife;
            Follow(raised, dt);
            Turn(raised && !legs, dt);
        }

        // --- Base pose ---

        PoseCondition[] _conditions = Array.Empty<PoseCondition>();
        MotionDatabase? _conditionsOf;
        ulong _moving, _noTwist;
        bool _hasTags, _stale = true;

        /// <summary>Selects the base pose for the speed and the requested tags.</summary>
        void Choose()
        {
            if (_stale || _conditionsOf != _character.Database) Conditions();
            TagFilter requested = _hasTags && _character.Input is { } input ? input.Filter : default;
            int at = PoseCondition.Select(_conditions, _speed, requested, ref _moving);
            (_base, _baseHold) = (default, default);
            if (at < 0) return;
            BasePose entry = _basePoses[at];
            _baseHold = entry.Hold;
            AnimationClip? clip = entry.Clip != null ? entry.Clip : _basePoses[0].Clip;
            if (clip != null) _base = new LayerPose(clip, entry.Mask != null ? entry.Mask : DefaultBaseMask);
        }

        void Conditions()
        {
            if (_conditions.Length != _basePoses.Count) _conditions = new PoseCondition[_basePoses.Count];
            _conditionsOf = _character.Database;
            _stale = _hasTags = false;
            _noTwist = _conditionsOf != null ? _conditionsOf.AnyTag(_noHipTwistTags) : 0;
            for (int i = 0; i < _conditions.Length; i++)
            {
                var condition = new PoseCondition { MinSpeed = _basePoses[i].MinSpeed };
                if (!string.IsNullOrWhiteSpace(_basePoses[i].Tags))
                {
                    _hasTags = true;
                    if (_conditionsOf != null) condition.AnyTag = _conditionsOf.AnyTag(_basePoses[i].Tags);
                    condition.Never = condition.AnyTag == 0;
                }
                _conditions[i] = condition;
            }
        }

        // --- Weights per joint ---

        /// <summary>The bone of each joint, or -1 for other transforms.</summary>
        readonly List<int> _bones = new();
        readonly Dictionary<Transform, int> _joint = new();
        readonly int[] _jointOf = new int[(int)HumanBodyBones.LastBone];
        /// <summary>Joints of transforms outside the Humanoid skeleton by the name in the mask. -1 for bones of the Humanoid skeleton.</summary>
        readonly Dictionary<string, int> _others = new();
        /// <summary>Weights of the requested mask, and the rendered weights at the start of the current transition.</summary>
        float[] _next = Array.Empty<float>(), _before = Array.Empty<float>();
        PoseMask? _mask, _afterMask;
        int _version, _afterVersion;
        Hands _used, _afterUsed;
        /// <summary>Values of the last step.</summary>
        float _armShare = 1f, _releaseShown;
        /// <summary>Parts for which a mask has a weight, apart from the torso, the head and the arms.</summary>
        [Flags]
        enum Parts : byte { None = 0, Legs = 1, Neck = 2 }

        /// <summary>Parts of the current mask, of the requested one, and of the one after the release.</summary>
        Parts _partsNow, _partsNext, _partsAfter;

        void Collect()
        {
            var joints = new List<BodyJoint>();
            _bones.Clear();
            _others.Clear();
            _joint.Clear();
            BodyJoint.Collect(_animator, joints, _bones);
            Array.Fill(_jointOf, -1);
            for (int i = 0; i < _bones.Count; i++) _joint[_animator.GetBoneTransform((HumanBodyBones)_bones[i])] = _jointOf[_bones[i]] = i;
            _joints = new NativeArray<BodyJoint>(joints.ToArray(), Allocator.Persistent);
            (_next, _before) = (new float[joints.Count], new float[joints.Count]);
            _mask = _afterMask = null;
            _partsNow = _partsNext = _partsAfter = Parts.None;
        }

        /// <summary>Number of controlled bones and transforms.</summary>

        /// <summary>Reads the weights of a mask into <see cref="_next"/>. Returns false if they are already in use.</summary>
        bool Resolve(PoseMask mask, Hands used)
        {
            if (mask == _mask && mask.Version == _version && used == _used) return false;
            _partsNext = Read(mask, used);
            return true;
        }

        Parts Read(PoseMask mask, Hands used)
        {
            Bind(mask);
            Parts parts = Parts.None;
            for (int i = 0; i < _bones.Count; i++)
            {
                float weight = _bones[i] < 0 ? 0f : mask[(HumanBodyBones)_bones[i]];
                if (weight > 0f && used != Hands.None && Leaves((HumanBodyBones)_bones[i], used)) weight = 0f;
                _next[i] = weight;
                if (weight > 0f) parts |= _joints[i].Part switch { BodyPart.Legs => Parts.Legs, BodyPart.Neck => Parts.Neck, _ => Parts.None };
            }
            for (int i = 0; i < mask.Transforms.Count; i++)
                if (_others.TryGetValue(mask.Transforms[i].Name, out int at) && at >= 0) _next[at] = mask.Transforms[i].Weight;
            return parts;
        }

        /// <summary>Whether a traversal move that uses these hands controls a bone.</summary>
        static bool Leaves(HumanBodyBones bone, Hands used) => PoseMask.PartOf(bone) switch
        {
            AvatarMaskBodyPart.Body or AvatarMaskBodyPart.Head or AvatarMaskBodyPart.Root or AvatarMaskBodyPart.LeftLeg or AvatarMaskBodyPart.RightLeg => true,
            AvatarMaskBodyPart.LeftArm or AvatarMaskBodyPart.LeftFingers => (used & Hands.Left) != 0,
            _ => (used & Hands.Right) != 0,
        };

        /// <summary>Records the rendered weights at the start of a transition.</summary>
        void Remember(bool upper, bool lower)
        {
            for (int i = 0; i < _bones.Count; i++)
                if (_joints[i].Part == BodyPart.Legs ? lower : upper) _before[i] = WeightAt(i);
        }

        void Store(PoseMask mask, Hands used)
        {
            for (int i = 0; i < _bones.Count; i++) _weights[i] = new Vector2(_next[i], _weights[i].y);
            (_mask, _version, _used, _partsNow) = (mask, mask.Version, used, _partsNext);
        }

        /// <summary>Weights of the base pose, to which a played clip is released.</summary>
        void StoreAfter(Hands used)
        {
            PoseMask? mask = _base.Clip != null ? _base.Mask : null;
            if (mask == _afterMask && used == _afterUsed && (mask == null || mask.Version == _afterVersion)) return;
            _partsAfter = Parts.None;
            if (mask != null) _partsAfter = Read(mask, used);
            else Array.Clear(_next, 0, _next.Length);
            for (int i = 0; i < _bones.Count; i++) _weights[i] = new Vector2(_weights[i].x, _next[i]);
            (_afterMask, _afterVersion, _afterUsed) = (mask, mask != null ? mask.Version : 0, used);
        }

        /// <summary>Binds transforms that a mask refers to for the first time. This allocates memory once per transform.</summary>
        void Bind(PoseMask mask)
        {
            List<BodyJoint>? added = null;
            List<Transform>? from = null;
            int Add(Transform at, int bone)
            {
                if (_joint.TryGetValue(at, out int known)) return known;
                added ??= new List<BodyJoint>(_joints);
                (from ??= new List<Transform>()).Add(at);
                added.Add(new BodyJoint { Bone = _animator.BindStreamTransform(at), Part = BodyPart.Free, Moves = bone < 0, Scales = bone < 0, Holds = BodyJoint.HoldOf(_animator, at) });
                _bones.Add(bone);
                return _joint[at] = _bones.Count - 1;
            }
            foreach (HumanBodyBones bone in Face)
                if (mask[bone] > 0f && _jointOf[(int)bone] < 0 && _animator.GetBoneTransform(bone) is { } at && at != null) _jointOf[(int)bone] = Add(at, (int)bone);
            for (int i = 0; i < mask.Transforms.Count; i++)
            {
                string name = mask.Transforms[i].Name;
                if (string.IsNullOrEmpty(name) || _others.ContainsKey(name)) continue;
                // A transform that does not exist yet can be added later, for example with a held object.
                if (Find(name) is not { } other) continue;
                // Bones of the Humanoid skeleton have a weight of their own.
                _others[name] = IsHuman(other) ? -1 : Add(other, -1);
            }
            if (added == null) return;

            int known = _joints.Length;
            var joints = new NativeArray<BodyJoint>(added.ToArray(), Allocator.Persistent);
            var memory = new NativeArray<BodyMemory>(added.Count, Allocator.Persistent);
            var weights = new NativeArray<Vector2>(added.Count, Allocator.Persistent);
            NativeArray<BodyMemory>.Copy(_memory, memory, known);
            NativeArray<Vector2>.Copy(_weights, weights, known);
            Array.Resize(ref _next, added.Count);
            Array.Resize(ref _before, added.Count);
            for (int i = known; i < added.Count; i++)
            {
                Transform at = from![i - known];
                memory[i] = new BodyMemory { Shown = at.localRotation, Carried = at.localRotation, At = at.localPosition, CarriedAt = at.localPosition };
            }
            BodyJob layers = _layers.GetJobData<BodyJob>();
            (layers.Joints, layers.Memory, layers.Weights) = (joints, memory, weights);
            _layers.SetJobData(layers);
            RememberJob remember = _remember.GetJobData<RememberJob>();
            (remember.Joints, remember.Memory) = (joints, memory);
            _remember.SetJobData(remember);
            _joints.Dispose();
            _memory.Dispose();
            _weights.Dispose();
            (_joints, _memory, _weights) = (joints, memory, weights);
        }

        static readonly HumanBodyBones[] Face = { HumanBodyBones.LeftEye, HumanBodyBones.RightEye, HumanBodyBones.Jaw };

        /// <summary>A transform below the character by its path or name.</summary>
        Transform? Find(string name)
        {
            if (_animator.transform.Find(name) is { } found && found != null) return found;
            foreach (Transform each in _animator.GetComponentsInChildren<Transform>(true)) if (each.name == name && each != _animator.transform) return each;
            return null;
        }

        bool IsHuman(Transform at)
        {
            for (var bone = HumanBodyBones.Hips; bone < HumanBodyBones.LastBone; bone++) if (_animator.GetBoneTransform(bone) == at) return true;
            return false;
        }

        /// <summary>Weight of the clip on a joint at the end of the transition.</summary>
        float Target(int joint)
        {
            if (_let || joint < 0) return 0f;
            BodyJoint of = _joints[joint];
            if (_legsShown && of.Part == BodyPart.Legs) return 1f;
            Vector2 weight = _weights[joint];
            return Mathf.Lerp(of.Late ? weight.x * _armShare : weight.x, weight.y, _releaseShown);
        }

        float WeightAt(int joint)
            => joint < 0 || !IsAttached ? 0f : Mathf.Lerp(_before[joint], Target(joint), _blend[0].ShareOf(_joints[joint].Part == BodyPart.Legs ? 0 : 1));

        /// <summary>Current weight of the layered clip on a bone, including transitions.</summary>
        public float WeightOf(HumanBodyBones bone) => WeightAt(IsAttached ? _jointOf[(int)bone] : -1);

        /// <summary>Weight for the display. The neck without a weight of its own follows the torso.</summary>
        protected override float WeightOf(Transform bone)
        {
            int joint = IsAttached ? JointOf(bone) : -1;
            if (joint < 0) return 0f;
            float weight = WeightAt(joint);
            return _joints[joint].Part == BodyPart.Neck ? Mathf.Max(weight, WeightOf(HumanBodyBones.Spine)) : weight;
        }

        /// <summary>Joint that controls a transform: its own, or the one of the next parent. -1 if there is none.</summary>
        int JointOf(Transform? at)
        {
            for (; at != null && at != transform; at = at.parent) if (_joint.TryGetValue(at, out int joint)) return joint;
            return -1;
        }

        LocomotionBlend _blending;
        TwistSettings? _twist;
        /// <summary>Limits of the played clip.</summary>
        TwistSettings Twisted => _raised != null && _twist is { } own ? own : _hipTwist;
        /// <summary>Settings of the selected base pose, and those in effect.</summary>
        (float Steadiness, bool KeepsHands, float HandMotion) _baseHold, _hold;
        /// <summary>The played pose, and the base pose it is released to.</summary>
        LayerPose _raisedPose, _base;
        bool _runs;
        float _from;

        /// <summary>Moves the aim direction toward the one given by the game. An aim starts without a delay.</summary>
        void Follow(bool raised, float dt)
        {
            Vector3 angles = Quaternion.LookRotation(Wanted).eulerAngles;
            float share = !_aims || _aimHalfLife <= 1e-4f ? 1f : 1f - Mathf.Exp(-0.6931472f * dt / _aimHalfLife);
            // Yaw and pitch are interpolated separately, so the direction does not pass over the head.
            _aim = new Vector2(Mathf.LerpAngle(_aim.x, angles.x, share), Mathf.LerpAngle(_aim.y, angles.y, share));
            _aims = raised;
        }

        bool Twists => HipTwistEnabled && (_noTwist == 0 || _character.Input is not { } input || !input.Filter.Requires(_noTwist));

        void Turn(bool turned, float dt)
        {
            TwistSettings limits = Twisted;
            if (!turned || _character.IsPlaying || !Twists)
            {
                _waist.Reset();
                Plant();
                // Returns to the facing of the character with the half-life of the pelvis.
                float left = _legsShown || _character.IsPlaying ? 0f : _character.HipYaw * Mathf.Exp(-0.6931472f * dt / Mathf.Max(limits.HalfLife, 1e-3f));
                _character.HipYaw = Mathf.Abs(left) > 0.01f ? left : 0f;
                _character.HipYawTarget = 0f;
                return;
            }
            float facing = transform.eulerAngles.y * Mathf.Deg2Rad;
            Vector3 aim = CurrentAim;
            float time = _raised!.isLooping ? Mathf.Repeat(_time, _raised.length) : _time;
            if (_character.Matcher is { } matcher && (matcher.Searches != _searches || matcher.IsHalted))
            {
                _searches = matcher.Searches;
                _waist.Found(matcher.TurnLeft(out float left), left);
            }
            _waist.Step(Mathf.Atan2(aim.x, aim.z), _stands.Hips(time) * _raisedPose.Mask![HumanBodyBones.Spine], _stands.Chest(time) * _raisedPose.Mask![HumanBodyBones.Spine], _character.PelvisTurn, _character.ClipTurn(dt), _speed, !Airborne, _from, dt, limits);
            float turns = Mathf.Deg2Rad * (1f - ReleaseWeight);
            _character.HipYaw = Mathf.DeltaAngle(0f, (_waist.Hips - facing) * Mathf.Rad2Deg) * turns;
            _character.HipYawTarget = Mathf.DeltaAngle(0f, (_waist.Goal - facing) * Mathf.Rad2Deg) * turns;
            _twistShare = 1f - ReleaseWeight;
            Plant();
        }

        /// <summary>Passes the turns in place on to the search.</summary>
        void Plant()
        {
            _character.HipYawPrediction = _waist.Stands ? _ahead ??= time => _waist.Ahead(time) * _twistShare : null;
            if (_character.Matcher is { } matcher) (matcher.TurnsInPlace, matcher.HoldsClip) = (_waist.Turns, _waist.Holds);
        }

        /// <summary>Passes the input to the animation job.</summary>
        protected override void AfterSearch()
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
            (job.Chest, job.Head) = (Share(HumanBodyBones.Spine).x, Share(HumanBodyBones.Head).x);
            (job.AfterChest, job.AfterHead) = (Share(HumanBodyBones.Spine).y, Share(HumanBodyBones.Head).y);
            job.Lower = (_partsNow | (released > 0f ? _partsAfter : Parts.None)) != Parts.None;
            job.ArmShare = _armShare;
            job.Facing = transform.rotation;
            job.Rendered = Quaternion.Euler(0f, _character.RenderedRoot.Yaw * Mathf.Rad2Deg, 0f);
            job.Shares = Vector3.Max(_spineWeights, Vector3.one * 0.01f);
            float held = _locomotionWeight * (1f - _hold.Steadiness);
            job.Swing = _raised != null ? Mathf.Lerp(_aimLocomotionWeight, held, released) : held;
            job.HandKeep = _hold.KeepsHands ? _raised != null ? released : 1f : 0f;
            job.HandMotion = job.HandKeep > 0f && Starts() ? _hold.HandMotion : 1f;
            job.Aim = Quaternion.LookRotation(CurrentAim);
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
            int under = released > 0f && _base.Clip != null && _base.Clip != _shown ? Slot(_base.Clip) : -1;
            if (_under >= 0 && _under != under && _under != slot) _clips.SetInputWeight(_under, 0f);
            if (under >= 0)
            {
                _clips.SetInputWeight(under, released);
                _plays[under].SetTime(Mathf.Repeat(_holdTime, Mathf.Max(_base.Clip!.length, 1e-3f)));
            }
            if (under >= 0 || _under >= 0) _clips.SetInputWeight(slot, under >= 0 ? 1f - released : 1f);
            _under = under;
            float time = _raised != null ? _time : _holdTime;
            float length = _shown.length;
            clip.SetTime(_shown.isLooping || _raised == null ? Mathf.Repeat(time, Mathf.Max(length, 1e-3f)) : Mathf.Min(time, length));
        }

        /// <summary>Provides the bone rotations in the first frame of the first base pose. Returns false if they are not required.</summary>
        bool Starts()
        {
            AnimationClip? first = _basePoses.Count > 0 ? _basePoses[0].Clip : null;
            if (_hold.HandMotion >= 1f || first == null) return false;
            if (_startOf == first && _starts.Length == _joints.Length) return true;
            _startOf = first;
            IReadOnlyDictionary<string, Quaternion> start = ClipFacing.Of(_animator, first).Start;
            if (_starts.IsCreated) _starts.Dispose();
            _starts = new NativeArray<Quaternion>(_joints.Length, Allocator.Persistent);
            foreach ((Transform at, int joint) in _joint)
                _starts[joint] = start.TryGetValue(ClipFacing.PathOf(at, _animator.transform), out Quaternion turned) ? turned : at.localRotation;
            BodyJob layers = _layers.GetJobData<BodyJob>();
            layers.Starts = _starts;
            _layers.SetJobData(layers);
            return true;
        }

        NativeArray<Quaternion> _starts;
        AnimationClip? _startOf;

        /// <summary>Weights of the current clip and of the base pose on a bone.</summary>
        Vector2 Share(HumanBodyBones bone) => _jointOf[(int)bone] is var joint && joint >= 0 ? _weights[joint] : default;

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
