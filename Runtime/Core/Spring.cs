#nullable enable
using System;

namespace Posefinder
{
    /// <summary>A critically damped value: it reaches its target without overshooting and starts without a jump in velocity.</summary>
    public struct Spring
    {
        // Solution of (1 + x) * exp(-x) = 0.5.
        const float Half = 1.6783470f;

        public float Value, Velocity;

        /// <param name="halfLife">Time in seconds in which half of a change is covered. 0 applies the target immediately.</param>
        public float Step(float target, float halfLife, float dt)
        {
            if (halfLife <= 1e-4f)
            {
                (Value, Velocity) = (target, 0f);
                return Value;
            }
            float rate = Half / halfLife, left = Real.Exp(-rate * dt), off = Value - target, push = Velocity + off * rate;
            Value = target + (off + push * dt) * left;
            Velocity = (Velocity - push * rate * dt) * left;
            return Value;
        }
    }
}
