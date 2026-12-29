#nullable enable
using System;
using System.Numerics;

namespace Posefinder
{
    /// <summary>Limits of the rotation between the pelvis and an aimed upper body.</summary>
    [Serializable]
    public struct TwistSettings
    {
        /// <summary>Maximum angle in degrees between the chest and the pelvis. Beyond it the pelvis is rotated along.</summary>
        public float MaxAngle;
        /// <summary>Angle in degrees by which the aim direction may change while standing before the character turns in place.</summary>
        public float StepAngle;
        /// <summary>Time in seconds in which the pelvis covers half of a rotation.</summary>
        public float HalfLife;

        public TwistSettings(float most, float stay, float ease)
        {
            MaxAngle = most;
            StepAngle = stay;
            HalfLife = ease;
        }

        public static TwistSettings Default => new TwistSettings(60f, 35f, 0.12f);
    }

    /// <summary>
    /// Determines the yaw of the pelvis while the upper body is aligned with an aim direction, and thereby the distribution of the rotation between legs and spine.
    /// The pose search receives the resulting yaw, the spine compensates for the remainder. Angles are in radians. The angles of the clip and of the rendered pelvis
    /// are relative, all others are in world space.
    /// </summary>
    public struct Twist
    {
        /// <summary>Speeds in metres per second above which the character counts as walking and below which it counts as standing.</summary>
        const float Walks = 0.4f, Stands = 0.2f;
        /// <summary>Remaining angle in radians at which a turn in place is complete.</summary>
        const float Round = 0.05f;
        /// <summary>Angle in radians before the twist limit at which a turn in place starts.</summary>
        const float Spare = 0.17f;
        const float Degree = MathF.PI / 180f;

        bool _begun, _walking, _stepping;

        /// <summary>Current yaw of the pelvis.</summary>
        public float Hips { get; private set; }
        /// <summary>Target yaw of the pelvis.</summary>
        public float Goal { get; private set; }

        /// <param name="aim">Yaw of the aim direction.</param>
        /// <param name="pose">Yaw of the pelvis in the clip relative to its aim direction.</param>
        /// <param name="chest">Yaw of the chest in the clip relative to its aim direction.</param>
        /// <param name="seen">Yaw of the rendered pelvis relative to <see cref="Hips"/>, caused by the clip and the warping.</param>
        /// <param name="speed">Horizontal speed of the character.</param>
        /// <param name="grounded">While airborne the pelvis only rotates if the twist limit requires it.</param>
        /// <param name="hips">Yaw of the pelvis when aiming starts.</param>
        public void Step(float aim, float pose, float chest, float seen, float speed, bool grounded, float hips, float dt, in TwistSettings settings)
        {
            float most = settings.MaxAngle * Degree, right = aim + pose;
            if (!_begun)
            {
                _begun = _stepping = true;
                Hips = Goal = hips;
            }
            _walking = speed > (_walking ? Stands : Walks);
            // The limit applies to the rendered pelvis, which oscillates with each step.
            float low = chest - most - seen, high = chest + most - seen;
            if (!grounded) Goal = Hips;
            else if (_walking)
            {
                Goal = right;
                // When the character stops, it turns to the stance of the clip.
                _stepping = true;
            }
            else
            {
                float off = MathF.Abs(Between(Hips, right)), twisted = MathF.Abs(Between(aim + chest, Hips));
                if (off > settings.StepAngle * Degree || twisted > most - Spare && off > Spare) _stepping = true;
                else if (off < Round) _stepping = false;
                Goal = _stepping ? right : Hips;
            }
            Goal = aim + Math.Clamp(Between(aim, Goal), low, high);
            float share = settings.HalfLife > 1e-4f ? 1f - MathF.Exp(-0.6931472f * MathF.Max(dt, 0f) / settings.HalfLife) : 1f;
            // Interpolated relative to the aim direction, so that the pelvis does not rotate through the opposite side.
            float from = Between(aim, Hips), to = Between(aim, Goal);
            Hips = aim + Math.Clamp(from + (to - from) * share, low, high);
        }

        public void Reset() => this = default;

        /// <summary>Shortest rotation between two angles.</summary>
        static float Between(float from, float to) => MathF.IEEERemainder(to - from, 2f * MathF.PI);
    }
}
