#nullable enable
using System;
using System.Numerics;

namespace Posefinder
{
    /// <summary>Functions that predict the movement of a character for the trajectory of a query.</summary>
    public static class Prediction
    {
        /// <summary>Displacement with constant acceleration until the desired velocity is reached.</summary>
        public static Vector2 Constant(Vector2 velocity, Vector2 wanted, float acceleration, float time)
        {
            Vector2 change = wanted - velocity;
            float amount = change.Length();
            if (amount < 1e-6f || acceleration <= 0f) return velocity * time;
            float reached = amount / acceleration;
            float changing = MathF.Min(time, reached);
            Vector2 at = velocity * changing + change * (0.5f * changing * changing / reached);
            return at + wanted * (time - changing);
        }

        /// <summary>Displacement of a character whose movement direction rotates at a constant rate, for example while the camera is turned. The speed changes at a
        /// constant rate as in <see cref="Constant"/>.</summary>
        /// <param name="turning">Angular velocity in radians per second, positive from +Z toward +X.</param>
        public static Vector2 Turning(Vector2 velocity, Vector2 wanted, float acceleration, float turning, float time)
        {
            if (MathF.Abs(turning) < 1e-3f) return Constant(velocity, wanted, acceleration, time);
            Vector2 change = wanted - velocity;
            float amount = change.Length(), reached = amount < 1e-6f || acceleration <= 0f ? 0f : amount / acceleration;
            Complex start = new Complex(velocity.Y, velocity.X), end = new Complex(wanted.Y, wanted.X);
            if (acceleration <= 0f) end = start;
            float changing = MathF.Min(time, reached);
            Complex at = reached > 0f ? Integral(start, (end - start) / reached, 0.0, changing) : Complex.Zero;
            if (time > reached) at += Integral(end, Complex.Zero, reached, time);
            return new Vector2((float)at.Imaginary, (float)at.Real);

            // Integral of the velocity (a + b s), rotated by rate * s.
            Complex Integral(Complex a, Complex b, double from, double to) => Primitive(a, b, to) - Primitive(a, b, from);
            Complex Primitive(Complex a, Complex b, double s)
            {
                Complex rate = new Complex(0.0, turning), turned = Complex.Exp(rate * s);
                return turned * ((a + b * s) / rate - b / (rate * rate));
            }
        }

        /// <summary>Displacement with a critically damped transition to the desired velocity.</summary>
        /// <param name="response">Time in seconds in which 90 % of a change is reached from a constant velocity.</param>
        public static Vector2 Eased(Vector2 velocity, Vector2 acceleration, Vector2 wanted, float response, float time)
        {
            float rate = NineTenths / MathF.Max(response, 1e-4f);
            Vector2 off = velocity - wanted;
            Vector2 push = acceleration + off * rate;
            float left = MathF.Exp(-rate * time);
            return wanted * time + off * ((1f - left) / rate) + push * ((1f - left * (1f + rate * time)) / (rate * rate));
        }

        /// <summary>Yaw with a critically damped transition along the shortest rotation, in radians.</summary>
        public static float EasedYaw(float yaw, float turning, float wanted, float response, float time)
        {
            float rate = NineTenths / MathF.Max(response, 1e-4f);
            float off = MathF.IEEERemainder(yaw - wanted, 2f * MathF.PI);
            return wanted + (off + (turning + off * rate) * time) * MathF.Exp(-rate * time);
        }

        /// <summary>Time in seconds until a character in free fall reaches the ground. Infinite if it does not.</summary>
        /// <param name="height">Height above the ground in metres.</param>
        /// <param name="velocity">Vertical velocity in metres per second, positive upward.</param>
        /// <param name="gravity">Downward acceleration in metres per second squared, positive.</param>
        public static float TimeToLanding(float height, float velocity, float gravity)
        {
            float root = velocity * velocity + 2f * gravity * MathF.Max(height, 0f);
            return gravity > 0f ? (velocity + MathF.Sqrt(root)) / gravity : float.PositiveInfinity;
        }

        /// <summary>Change of the height of a character in free fall. After the landing it is constant.</summary>
        /// <param name="velocity">Vertical velocity in metres per second, positive upward.</param>
        /// <param name="gravity">Downward acceleration in metres per second squared, positive.</param>
        /// <param name="landing">Time until the landing in seconds, see <see cref="TimeToLanding"/>. Infinite if it is not known.</param>
        public static float Falling(float velocity, float gravity, float landing, float time)
        {
            time = MathF.Min(time, MathF.Max(landing, 0f));
            return (velocity - 0.5f * gravity * time) * time;
        }

        // Solution of (1 + x) * exp(-x) = 0.1.
        const float NineTenths = 3.8897202f;
    }
}
