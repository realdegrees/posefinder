#nullable enable
using System;

namespace Posefinder
{
    /// <summary>Limits of the rotation of the head toward a target.</summary>
    [Serializable]
    public struct HeadLookSettings
    {
        /// <summary>Maximum angles in degrees relative to the facing of the character. Targets beyond them are followed up to the limit.</summary>
        public float MaxYaw, MaxPitch;
        /// <summary>Angle in degrees to the side beyond which the target is released, for example when it is behind the character.</summary>
        public float ReleaseAngle;
        /// <summary>Time in seconds in which half of a rotation is covered.</summary>
        public float HalfLife;
        /// <summary>Share of the neck in the rotation. The head covers the remainder.</summary>
        public float NeckShare;

        public static HeadLookSettings Default => new HeadLookSettings { MaxYaw = 75f, MaxPitch = 40f, ReleaseAngle = 115f, HalfLife = 0.12f, NeckShare = 0.4f };
    }

    /// <summary>Direction of a head that follows a target. Angles are in degrees relative to the facing of the character.</summary>
    public struct HeadLook
    {
        /// <summary>Angle in degrees by which a released target has to come closer to be followed again.</summary>
        const float Margin = 10f;

        Spring _yaw, _pitch, _weight;
        bool _follows;

        /// <summary>Current direction, positive to the right and up.</summary>
        public float Yaw => _yaw.Value;
        public float Pitch => _pitch.Value;
        /// <summary>Current weight of the direction against that of the pose, from 0 to 1.</summary>
        public float Weight => Math.Clamp(_weight.Value, 0f, 1f);

        /// <param name="yaw">Direction of the target.</param>
        /// <param name="weight">Requested weight. 0 if there is no target.</param>
        public void Step(float yaw, float pitch, float weight, float dt, in HeadLookSettings settings)
        {
            yaw = MathF.IEEERemainder(yaw, 360f);
            _follows = weight > 0f && MathF.Abs(yaw) <= (_follows ? settings.ReleaseAngle : settings.ReleaseAngle - Margin);
            if (_follows)
            {
                yaw = Math.Clamp(yaw, -settings.MaxYaw, settings.MaxYaw);
                pitch = Math.Clamp(pitch, -settings.MaxPitch, settings.MaxPitch);
                // Without weight the direction is not visible and starts at the target.
                float ease = _weight.Value < 1e-3f ? 0f : settings.HalfLife;
                _yaw.Step(yaw, ease, dt);
                _pitch.Step(pitch, ease, dt);
            }
            _weight.Step(_follows ? weight : 0f, settings.HalfLife, dt);
        }

        public void Reset() => this = default;
    }
}
