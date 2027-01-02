#nullable enable
using System;
using System.Numerics;

namespace Posefinder
{
    public static class Contacts
    {
        /// <summary>Detects foot contacts from the movement of the foot.</summary>
        /// <param name="foot">World positions of the foot per frame.</param>
        /// <param name="height">Maximum height above the lowest position in metres.</param>
        /// <param name="speed">Maximum speed in metres per second.</param>
        public static bool[] Measure(ReadOnlySpan<Vector3> foot, float frameRate, float height = 0.05f, float speed = 0.4f)
        {
            float ground = float.PositiveInfinity;
            foreach (Vector3 at in foot) ground = MathF.Min(ground, at.Y);
            var stands = new bool[foot.Length];
            for (int i = 0; i < foot.Length; i++)
            {
                int before = Math.Max(0, i - 1), after = Math.Min(foot.Length - 1, i + 1);
                float moved = Vector3.Distance(foot[before], foot[after]) * frameRate / Math.Max(1, after - before);
                stands[i] = foot[i].Y - ground <= height && moved <= speed;
            }
            // Contacts and gaps of a single frame are treated as noise.
            for (int i = 1; i + 1 < stands.Length; i++)
                if (stands[i - 1] == stands[i + 1]) stands[i] = stands[i - 1];
            return stands;
        }
    }
}
