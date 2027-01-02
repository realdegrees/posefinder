#nullable enable
using System;
using System.Numerics;

namespace Posefinder
{
    /// <summary>Single precision math functions for code that also runs in jobs. Burst supports <see cref="Math"/> but not MathF: a single call of Exp, Pow, Sqrt and the like,
    /// also inside <see cref="Quaternion.Slerp"/> or <see cref="Quaternion.Normalize(Quaternion)"/>, lets all jobs run without Burst.</summary>
    static class Real
    {
        public static float Sin(float x) => (float)Math.Sin(x);
        public static float Cos(float x) => (float)Math.Cos(x);
        public static float Tan(float x) => (float)Math.Tan(x);
        public static float Asin(float x) => (float)Math.Asin(x);
        public static float Atan2(float y, float x) => (float)Math.Atan2(y, x);
        public static float Exp(float x) => (float)Math.Exp(x);
        public static float Sqrt(float x) => (float)Math.Sqrt(x);
        public static float Pow(float x, float y) => (float)Math.Pow(x, y);
        public static float Ceiling(float x) => (float)Math.Ceiling(x);

        public static Quaternion Normalize(Quaternion q)
        {
            float scale = 1f / Sqrt(q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W);
            return new Quaternion(q.X * scale, q.Y * scale, q.Z * scale, q.W * scale);
        }

        public static Quaternion Slerp(Quaternion a, Quaternion b, float t)
        {
            float cos = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W, sign = cos < 0f ? -1f : 1f, ofA = 1f - t, ofB = t;
            cos *= sign;
            if (cos <= 1f - 1e-6f)
            {
                float angle = (float)Math.Acos(cos), scale = 1f / Sin(angle);
                (ofA, ofB) = (Sin((1f - t) * angle) * scale, Sin(t * angle) * scale);
            }
            ofB *= sign;
            return new Quaternion(ofA * a.X + ofB * b.X, ofA * a.Y + ofB * b.Y, ofA * a.Z + ofB * b.Z, ofA * a.W + ofB * b.W);
        }

        /// <summary>The same angle in radians between -π and π.</summary>
        public static float Turn(float angle) => angle - 2f * MathF.PI * (float)Math.Floor(angle / (2f * MathF.PI) + 0.5f);

        /// <summary>Share of a distance that is covered in a step if half of it is covered in the half-life.</summary>
        public static float Share(float dt, float half) => half > 1e-4f ? 1f - Exp(-0.6931472f * dt / half) : 1f;
    }
}
