#nullable enable
using Unity.Burst;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Posefinder.Unity
{
    /// <summary>Turns the head and the neck toward a point. The pose search is not affected, because neither of them is part of a schema by default. It runs after all other
    /// modules of the package.</summary>
    [AddComponentMenu("Posefinder/Motion Head Look")]
    public sealed class MotionHeadLook : MotionModule
    {
        [Tooltip("Weight of the target against the direction of the head in the pose.")]
        [SerializeField, Range(0f, 1f)] float _weight = 1f;
        [Tooltip("Weight while the pose layer plays an action. An action clip usually turns the head itself.")]
        [SerializeField, Range(0f, 1f)] float _actionWeight = 0.5f;
        [Tooltip("Weight of the aim direction of the pose layer while it shows an aimed pose and no target is set.")]
        [SerializeField, Range(0f, 1f)] float _aimWeight;
        [SerializeField] HeadLookSettings _settings = HeadLookSettings.Default;

        public override int Order => 100;

        /// <summary>The point to look at in world space, or null.</summary>
        public Vector3? Target { get; set; }
        /// <summary>Weight of the target against the direction of the head in the pose.</summary>
        public float Weight { get => _weight; set => _weight = Mathf.Clamp01(value); }
        /// <summary>Weight while the pose layer plays an action.</summary>
        public float ActionWeight { get => _actionWeight; set => _actionWeight = Mathf.Clamp01(value); }
        /// <summary>Weight of the aim direction while the pose layer shows an aimed pose and no target is set.</summary>
        public float AimWeight { get => _aimWeight; set => _aimWeight = Mathf.Clamp01(value); }
        public HeadLookSettings Settings { get => _settings; set => _settings = value; }
        /// <summary>Current direction and weight, for games that apply the pose themselves.</summary>
        public HeadLook State => _look;

        HeadLook _look;
        Transform? _head;
        NativeArray<HeadInput> _now;
        float _dt;

        protected override ModulePlayables OnAttach(PlayableGraph graph)
        {
            Animator animator = GetComponent<Animator>();
            _head = animator.GetBoneTransform(HumanBodyBones.Head);
            if (_head == null) return default;
            Transform? neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            _now = new NativeArray<HeadInput>(1, Allocator.Persistent);
            var job = new HeadJob { Now = _now, Head = animator.BindStreamTransform(_head), Straight = RestPose.Of(animator, _head), HasNeck = neck != null };
            if (neck != null) job.Neck = animator.BindStreamTransform(neck);
            return new ModulePlayables { AfterFeet = AnimationScriptPlayable.Create(graph, job, 1) };
        }

        protected override void OnDetach()
        {
            if (_now.IsCreated) _now.Dispose();
        }

        protected override void OnTeleported() => _look.Reset();

        protected override void BeforeSearch(float deltaTime) => _dt = deltaTime;

        protected override void AfterSearch()
        {
            MotionPoseLayer? layer = Character.Module<MotionPoseLayer>();
            var facing = Quaternion.Euler(0f, Character.RenderedRoot.Yaw * Mathf.Rad2Deg, 0f);
            Vector3 way = default;
            float weight = 0f;
            if (Target is { } target)
            {
                way = target - Eyes;
                weight = _weight * Mathf.Lerp(1f, _actionWeight, layer != null ? layer.ActionWeight(HumanBodyBones.Head) : 0f);
            }
            else if (_aimWeight > 0f && layer != null && layer.IsAiming) (way, weight) = (layer.CurrentAim, _aimWeight);
            if (way.sqrMagnitude < 1e-4f) weight = 0f;
            Vector3 angles = weight > 0f ? RestPose.Angles(Quaternion.LookRotation(Quaternion.Inverse(facing) * way)) : default;
            _look.Step(angles.x, angles.y, weight, _dt, _settings);
            if (!_now.IsCreated) return;
            _now[0] = new HeadInput { Wanted = facing * Quaternion.Euler(-_look.Pitch, _look.Yaw, 0f), Weight = _look.Weight, NeckShare = Mathf.Clamp01(_settings.NeckShare) };
        }

        Vector3 Eyes => Character.Rig is { } rig ? transform.position + transform.rotation * rig.PositionOf(HumanBodyBones.Head) : _head != null ? _head.position : transform.position;

        protected override void OnDrawDebug(MotionDebugDraw draw)
        {
            if (_look.Weight < 0.01f) return;
            Vector3 way = Quaternion.Euler(-_look.Pitch, Character.RenderedRoot.Yaw * Mathf.Rad2Deg + _look.Yaw, 0f) * Vector3.forward;
            draw.Arrow(Eyes, way * (0.4f * _look.Weight), new Color(0.48f, 0.30f, 0.86f));
            draw.Value("Head look", $"{_look.Yaw:F0}\u00b0, {_look.Pitch:F0}\u00b0, {_look.Weight:F2}");
        }
    }

    struct HeadInput
    {
        /// <summary>Upright rotation of the head in the direction of the target.</summary>
        public Quaternion Wanted;
        public float Weight, NeckShare;
    }

    [BurstCompile]
    struct HeadJob : IAnimationJob
    {
        [ReadOnly] public NativeArray<HeadInput> Now;
        public TransformStreamHandle Head, Neck;
        /// <summary>Rotation of the head bone in the T-pose.</summary>
        public Quaternion Straight;
        public bool HasNeck;

        public void ProcessRootMotion(AnimationStream stream) { }

        public void ProcessAnimation(AnimationStream stream)
        {
            HeadInput now = Now[0];
            if (now.Weight <= 1e-3f) return;
            Quaternion was = Head.GetRotation(stream), looks = Quaternion.Slerp(was, now.Wanted * Straight, now.Weight);
            if (HasNeck) Neck.SetRotation(stream, Quaternion.Slerp(Quaternion.identity, looks * Quaternion.Inverse(was), now.NeckShare) * Neck.GetRotation(stream));
            Head.SetRotation(stream, looks);
        }
    }
}
