#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Posefinder.Unity
{
    /// <summary>
    /// Weight of a layered clip for each bone, from 0 (locomotion) to 1 (clip). The bones of the Humanoid skeleton are identified by <see cref="HumanBodyBones"/>,
    /// so a mask applies to every character. Other transforms, such as attachment points, are identified by their name or path. A mask can be changed at runtime:
    /// the new weights apply from the next step on. Replacing the mask of a pose by another mask starts a transition instead.
    /// </summary>
    [CreateAssetMenu(menuName = "Posefinder/Pose Mask", fileName = "PoseMask")]
    public sealed class PoseMask : ScriptableObject
    {
        /// <summary>Weight of a transform outside the Humanoid skeleton.</summary>
        [Serializable]
        public struct TransformWeight
        {
            [Tooltip("Name of the transform, or its path below the character.")]
            public string Name;
            [Range(0f, 1f)] public float Weight;

            public TransformWeight(string name, float weight) => (Name, Weight) = (name, weight);
        }

        [SerializeField] float[] _bones = new float[(int)HumanBodyBones.LastBone];
        [SerializeField] List<TransformWeight> _transforms = new();

        /// <summary>Incremented with every change.</summary>
        internal int Version { get; private set; }

        /// <summary>Transforms outside the Humanoid skeleton. Transforms that are not listed are not affected by the clip.</summary>
        public IReadOnlyList<TransformWeight> Transforms => _transforms;

        /// <summary>Weight of a bone. The spine bones share one weight, because the torso is rotated as a whole.</summary>
        public float this[HumanBodyBones bone]
        {
            get => _bones[(int)(IsSpine(bone) ? HumanBodyBones.Spine : bone)];
            set
            {
                value = Mathf.Clamp01(value);
                if (IsSpine(bone)) _bones[(int)HumanBodyBones.Spine] = _bones[(int)HumanBodyBones.Chest] = _bones[(int)HumanBodyBones.UpperChest] = value;
                else _bones[(int)bone] = value;
                Version++;
            }
        }

        /// <summary>Sets the weight of all bones of a body part.</summary>
        public PoseMask Set(AvatarMaskBodyPart part, float weight)
        {
            for (var bone = HumanBodyBones.Hips; bone < HumanBodyBones.LastBone; bone++)
                if (PartOf(bone) == part) this[bone] = weight;
            return this;
        }

        /// <summary>Sets the weight of a transform outside the Humanoid skeleton.</summary>
        public PoseMask Set(string transform, float weight)
        {
            var entry = new TransformWeight(transform, Mathf.Clamp01(weight));
            int at = _transforms.FindIndex(each => each.Name == transform);
            if (at < 0) _transforms.Add(entry);
            else _transforms[at] = entry;
            Version++;
            return this;
        }

        /// <summary>Takes the active body parts and transforms of an Avatar Mask with weight 1, and all others with weight 0.</summary>
        public PoseMask Set(AvatarMask mask)
        {
            for (var part = AvatarMaskBodyPart.Root; part <= AvatarMaskBodyPart.RightFingers; part++) Set(part, mask.GetHumanoidBodyPartActive(part) ? 1f : 0f);
            // The pelvis belongs to the legs. The root of an Avatar Mask only refers to root motion.
            this[HumanBodyBones.Hips] = Mathf.Min(this[HumanBodyBones.LeftUpperLeg], this[HumanBodyBones.RightUpperLeg]);
            _transforms.Clear();
            for (int i = 0; i < mask.transformCount; i++)
                if (mask.GetTransformActive(i) && mask.GetTransformPath(i).Length > 0) _transforms.Add(new TransformWeight(mask.GetTransformPath(i), 1f));
            Version++;
            return this;
        }

        /// <summary>The body part a bone belongs to. The pelvis is <see cref="AvatarMaskBodyPart.Root"/>.</summary>
        public static AvatarMaskBodyPart PartOf(HumanBodyBones bone) => bone switch
        {
            HumanBodyBones.Hips => AvatarMaskBodyPart.Root,
            HumanBodyBones.LeftUpperLeg or HumanBodyBones.LeftLowerLeg or HumanBodyBones.LeftFoot or HumanBodyBones.LeftToes => AvatarMaskBodyPart.LeftLeg,
            HumanBodyBones.RightUpperLeg or HumanBodyBones.RightLowerLeg or HumanBodyBones.RightFoot or HumanBodyBones.RightToes => AvatarMaskBodyPart.RightLeg,
            HumanBodyBones.Spine or HumanBodyBones.Chest or HumanBodyBones.UpperChest => AvatarMaskBodyPart.Body,
            HumanBodyBones.Neck or HumanBodyBones.Head or HumanBodyBones.LeftEye or HumanBodyBones.RightEye or HumanBodyBones.Jaw => AvatarMaskBodyPart.Head,
            HumanBodyBones.LeftShoulder or HumanBodyBones.LeftUpperArm or HumanBodyBones.LeftLowerArm or HumanBodyBones.LeftHand => AvatarMaskBodyPart.LeftArm,
            HumanBodyBones.RightShoulder or HumanBodyBones.RightUpperArm or HumanBodyBones.RightLowerArm or HumanBodyBones.RightHand => AvatarMaskBodyPart.RightArm,
            >= HumanBodyBones.LeftThumbProximal and <= HumanBodyBones.LeftLittleDistal => AvatarMaskBodyPart.LeftFingers,
            >= HumanBodyBones.RightThumbProximal and <= HumanBodyBones.RightLittleDistal => AvatarMaskBodyPart.RightFingers,
            _ => throw new ArgumentOutOfRangeException(nameof(bone)),
        };

        static bool IsSpine(HumanBodyBones bone) => bone is HumanBodyBones.Spine or HumanBodyBones.Chest or HumanBodyBones.UpperChest;

        void OnValidate()
        {
            if (_bones.Length != (int)HumanBodyBones.LastBone) Array.Resize(ref _bones, (int)HumanBodyBones.LastBone);
            Version++;
        }
    }
}
