#nullable enable
using System;

namespace Posefinder
{
    /// <summary>Single precision math functions for code that also runs in jobs. Burst supports <see cref="Math"/> but not MathF.</summary>
    static class Real
    {
        public static float Sin(float x) => (float)Math.Sin(x);
        public static float Cos(float x) => (float)Math.Cos(x);
        public static float Sqrt(float x) => (float)Math.Sqrt(x);
    }
}
