#nullable enable
using System;
using System.Numerics;

namespace Posefinder
{
    /// <summary>Position and yaw of a character. Y is up. Yaw 0 faces +Z, positive yaw rotates toward +X.</summary>
    public readonly struct RootPose
    {
        public readonly Vector3 Position;
        /// <summary>Yaw in radians.</summary>
        public readonly float Yaw;

        public RootPose(Vector3 position, float yaw)
        {
            Position = position;
            Yaw = yaw;
        }

        public Vector2 Forward => new Vector2(Real.Sin(Yaw), Real.Cos(Yaw));

        /// <summary>Transforms a direction from world to local space.</summary>
        public Vector3 ToLocalDirection(Vector3 world)
        {
            float s = Real.Sin(Yaw), c = Real.Cos(Yaw);
            return new Vector3(world.X * c - world.Z * s, world.Y, world.X * s + world.Z * c);
        }

        public Vector3 ToLocalPoint(Vector3 world) => ToLocalDirection(world - Position);

        public Vector3 ToWorldDirection(Vector3 local)
        {
            float s = Real.Sin(Yaw), c = Real.Cos(Yaw);
            return new Vector3(local.X * c + local.Z * s, local.Y, local.Z * c - local.X * s);
        }

        public Vector3 ToWorldPoint(Vector3 local) => Position + ToWorldDirection(local);

        /// <summary>Applies a pose given in the local space of this one.</summary>
        public RootPose Then(RootPose local) => new RootPose(ToWorldPoint(local.Position), Yaw + local.Yaw);

        /// <summary>Expresses <paramref name="other"/> in the local space of this pose. The yaw is the shortest rotation.</summary>
        public RootPose To(RootPose other) => new RootPose(ToLocalPoint(other.Position), Real.Turn(other.Yaw - Yaw));
    }
}
