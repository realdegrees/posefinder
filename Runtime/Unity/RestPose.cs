#nullable enable
using System.Collections.Generic;
using UnityEngine;

namespace Posefinder.Unity
{
    /// <summary>Orientation of bones in the T-pose of an avatar, independent of the local axes of the skeleton.</summary>
    public static class RestPose
    {
        /// <summary>Rotation of a bone in the T-pose relative to the Animator.</summary>
        public static Quaternion Of(Animator animator, Transform bone)
        {
            var rest = new Dictionary<string, Quaternion>();
            foreach (SkeletonBone each in animator.avatar.humanDescription.skeleton) rest[each.name] = each.rotation;
            Quaternion turned = Quaternion.identity;
            for (Transform at = bone; at != animator.transform && at != null; at = at.parent)
                turned = (rest.TryGetValue(at.name, out Quaternion own) ? own : at.localRotation) * turned;
            return turned;
        }

        /// <summary>Yaw to the right, backward pitch and roll with the right side up, in degrees.</summary>
        /// <param name="turned">Rotation relative to the upright, forward-facing orientation.</param>
        public static Vector3 Angles(Quaternion turned)
        {
            Vector3 ahead = turned * Vector3.forward, across = turned * Vector3.right;
            return new Vector3(Mathf.Atan2(ahead.x, ahead.z), Mathf.Asin(Mathf.Clamp(ahead.y, -1f, 1f)), Mathf.Asin(Mathf.Clamp(across.y, -1f, 1f))) * Mathf.Rad2Deg;
        }
    }
}
