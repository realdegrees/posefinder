#nullable enable
using System;
using System.Numerics;

namespace Posefinder
{
    /// <summary>Strength, extent and duration of a flinch. Lengths are for an adult and are multiplied by the size of the character.</summary>
    [Serializable]
    public struct FlinchSettings
    {
        /// <summary>Distance in metres by which a hit at <see cref="FullSpeed"/> moves the body at the point of impact. A faster or slower hit moves it in proportion, up to
        /// <see cref="MaxOffset"/>.</summary>
        public float Strength;
        /// <summary>Speed in metres per second at which a hit has its full strength.</summary>
        public float FullSpeed;
        /// <summary>Distance in metres from the point of impact at which the effect is half as strong.</summary>
        public float Spread;
        /// <summary>Distance in metres that no part of the body exceeds, however many hits arrive at once.</summary>
        public float MaxOffset;
        /// <summary>Time in seconds after which a flinch is over.</summary>
        public float Recovery;

        /// <summary>Distance in metres of one hit at a speed in metres per second.</summary>
        public float OffsetOf(float speed) => MathF.Min(Strength * speed / MathF.Max(FullSpeed, 0.01f), MaxOffset);

        public static FlinchSettings Default => new FlinchSettings { Strength = 0.25f, FullSpeed = 10f, Spread = 0.25f, MaxOffset = 0.35f, Recovery = 0.4f };
    }

    /// <summary>
    /// Displacement of one point of the body after hits. Every point moves in the direction of the hit, less the farther it is from the point of impact. Since neighbouring
    /// points move by different distances, the bones between them turn: a hit on the shoulder twists the torso, one on the stomach folds it. The result does not depend
    /// on the frame rate.
    /// </summary>
    public struct FlinchPoint
    {
        /// <summary>After this many time constants a critically damped spring has 4 % of its largest displacement left.</summary>
        const float Constants = 6f;

        Vector3 _velocity;

        /// <summary>Displacement in metres.</summary>
        public Vector3 Offset { get; private set; }
        public bool Moves => Offset != Vector3.Zero || _velocity != Vector3.Zero;

        /// <summary>Adds a hit to the movement the point already has.</summary>
        /// <param name="direction">Direction of the hit. Its length does not count.</param>
        /// <param name="offset">Largest displacement of this point in metres.</param>
        public void Hit(Vector3 direction, float offset, float recovery)
        {
            float length = Real.Sqrt(direction.LengthSquared());
            if (length < 1e-6f) return;
            // The spring reaches this displacement after one time constant.
            _velocity += direction * (offset * Rate(recovery) * MathF.E / length);
        }

        public void Step(float dt, float recovery)
        {
            if (dt <= 0f || !Moves) return;
            float rate = Rate(recovery), left = Real.Exp(-rate * dt);
            Vector3 push = (_velocity + Offset * rate) * dt;
            Offset = (Offset + push) * left;
            _velocity = (_velocity - push * rate) * left;
            if (Offset.LengthSquared() < 1e-9f && _velocity.LengthSquared() < 1e-7f) this = default;
        }

        /// <summary>Share of a hit that reaches a point.</summary>
        /// <param name="away">Distance between the point and the point of impact in metres.</param>
        /// <param name="spread">Distance in metres at which the effect is half as strong.</param>
        public static float ShareAt(float away, float spread) => Real.Pow(0.5f, away / MathF.Max(spread, 1e-3f));

        /// <summary>Factor for all points of a body whose largest displacement is <paramref name="largest"/>, so that it approaches the limit instead of stopping at it.</summary>
        public static float Limit(float largest, float most) => largest > 1e-5f ? MathF.Max(most, 0f) * MathF.Tanh(largest / MathF.Max(most, 1e-5f)) / largest : 1f;

        static float Rate(float recovery) => Constants / MathF.Max(recovery, 0.01f);
    }
}
