#nullable enable
using UnityEngine;

namespace Posefinder.Unity
{
    /// <remarks>Without overloads: Burst does not find the right one of them from another assembly if they have parameters of System.Numerics.</remarks>
    public static class Conversions
    {
        public static Vector3 ToUnity(this System.Numerics.Vector3 v) => new Vector3(v.X, v.Y, v.Z);
        public static System.Numerics.Vector3 ToNumerics(this Vector3 v) => new System.Numerics.Vector3(v.x, v.y, v.z);
        public static Quaternion ToUnityRotation(this System.Numerics.Quaternion q) => new Quaternion(q.X, q.Y, q.Z, q.W);
        public static System.Numerics.Quaternion ToNumericsRotation(this Quaternion q) => new System.Numerics.Quaternion(q.x, q.y, q.z, q.w);
        public static Quaternion Rotation(this RootPose pose) => Quaternion.Euler(0f, pose.Yaw * Mathf.Rad2Deg, 0f);

        /// <summary>Position and yaw of a transform.</summary>
        public static RootPose ToRootPose(this Transform transform)
        {
            Vector3 forward = transform.forward;
            return new RootPose(transform.position.ToNumerics(), Mathf.Atan2(forward.x, forward.z));
        }
    }
}
