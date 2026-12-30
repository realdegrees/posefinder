#nullable enable
using Posefinder.Unity;
using UnityEngine;

namespace Posefinder.Sample
{
    /// <summary>Example for <see cref="MotionPoseLayer"/>: base poses for carrying a torch with different masks, and an attack that is played on top of the locomotion.</summary>
    [RequireComponent(typeof(MotionPoseLayer))]
    public sealed class TorchBearer : MonoBehaviour
    {
        public enum Grip { None, Relaxed, Firm, TwoHanded }

        [Tooltip("Base pose for one hand. A clip with a single frame is sufficient.")]
        public AnimationClip? carryPose;
        [Tooltip("Base pose for both hands.")]
        public AnimationClip? twoHandedPose;
        [Tooltip("Mask of the two-handed pose while the character stands.")]
        public PoseMask? twoHandedMask;
        [Tooltip("Full body attack clip.")]
        public AnimationClip? attackClip;
        [Tooltip("Mask of the one-handed pose while the character stands.")]
        public PoseMask? standingMask;
        [Tooltip("Mask of the one-handed pose while the character crouches.")]
        public PoseMask? crouchedMask;
        [Tooltip("Masks of the one-handed pose while the character moves. The remainder of the arm weight is the arm swing of the locomotion.")]
        public PoseMask? relaxedMask, firmMask;
        public GameObject? torch;

        /// <summary>Time of the attack clip in seconds at which the recovery starts. Up to this time the clip controls the lower body.</summary>
        public const float RecoveryStart = 0.8f;

        MotionPoseLayer _poseLayer = null!;

        public Grip CurrentGrip { get; private set; } = Grip.None;
        /// <summary>Whether the attack prevents the character from moving.</summary>
        public bool IsRooted => IsAttacking && _poseLayer.ClipTime < RecoveryStart;
        public bool IsAttacking => attackClip != null && _poseLayer.ActiveClip == attackClip;
        /// <summary>Progress of the recovery of the attack from 0 to 1. 1 if there is no attack.</summary>
        public float Recovery => IsAttacking ? Mathf.InverseLerp(RecoveryStart, attackClip!.length, _poseLayer.ClipTime) : 1f;

        void Awake() => _poseLayer = GetComponent<MotionPoseLayer>();
        void Start() => SetGrip(CurrentGrip == Grip.None ? Grip.Relaxed : CurrentGrip);

        public void SetGrip(Grip grip)
        {
            CurrentGrip = grip;
            if (torch != null) torch.SetActive(grip != Grip.None);
            _poseLayer.Suspended = grip == Grip.None;
            if (grip == Grip.None) return;

            bool both = grip == Grip.TwoHanded;
            AnimationClip? pose = both ? twoHandedPose : carryPose;
            _poseLayer.SetBasePoses(new[]
            {
                new BasePose(pose, both ? twoHandedMask : standingMask),
                // Without a mask, the default mask of the pose layer is used, which contains both arms.
                new BasePose(pose, both ? null : grip == Grip.Relaxed ? relaxedMask : firmMask, minSpeed: 0.6f),
                new BasePose(pose, both ? null : crouchedMask, tags: "crouch"),
            }, 0.35f);
            _poseLayer.Stop(0.35f);
        }

        /// <summary>Plays the attack. The clip controls the whole body until the recovery starts. Then the pose search controls the legs as soon as the character
        /// moves, and the clip continues on the upper body.</summary>
        public void Attack()
        {
            if (CurrentGrip != Grip.None) _poseLayer.Play(attackClip, fullBodyUntil: RecoveryStart, blendTime: 0.15f);
        }

        void Update()
        {
            if (IsAttacking && _poseLayer.ClipTime >= attackClip!.length) _poseLayer.Stop(0.35f);
        }

        void OnGUI()
        {
            Event now = Event.current;
            if (now.type == EventType.KeyDown && now.keyCode is >= KeyCode.Alpha1 and <= KeyCode.Alpha4) SetGrip((Grip)(now.keyCode - KeyCode.Alpha1));
            if (now.type == EventType.KeyDown && now.keyCode == KeyCode.Space) Attack();
        }
    }
}
