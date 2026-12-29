#nullable enable
using Posefinder.Unity;
using UnityEngine;

namespace Posefinder.Sample
{
    /// <summary>Example for <see cref="MotionPoseLayer"/>: three base poses for carrying a torch, and an attack that is played on top of the locomotion.</summary>
    [RequireComponent(typeof(MotionPoseLayer))]
    public sealed class TorchBearer : MonoBehaviour
    {
        public enum Grip { None, Relaxed, Firm, TwoHanded }

        [Tooltip("Base pose for one hand. A clip with a single frame is sufficient.")]
        public AnimationClip? carryPose;
        [Tooltip("Base pose for both hands.")]
        public AnimationClip? twoHandedPose;
        [Tooltip("Full body attack clip.")]
        public AnimationClip? attackClip;
        public AvatarMask? avatarMask;
        public GameObject? torch;
        [Tooltip("Weight of the base pose on the right arm while moving. The remainder is the arm swing of the locomotion.")]
        [Range(0f, 1f)] public float relaxedWeight = 0.6f, firmWeight = 0.9f;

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

            if (grip == Grip.TwoHanded) _poseLayer.SetBasePose(twoHandedPose, twoHandedPose, twoHandedPose, avatarMask, 0.35f);
            else
            {
                // The left arm has weight 0 and is controlled by the locomotion.
                float weight = grip == Grip.Relaxed ? relaxedWeight : firmWeight;
                _poseLayer.SetBasePose(new LayerPose(carryPose, 0f, 1f), new LayerPose(carryPose, 0f, weight), new LayerPose(carryPose, 0f, 1f), avatarMask, 0.35f);
            }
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
