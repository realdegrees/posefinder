#nullable enable
using System;

namespace Posefinder
{
    /// <summary>Low-pass filter for the pelvis yaw of a layered clip. The legs follow the filtered yaw, the spine compensates for the difference.</summary>
    public static class YawTrend
    {
        /// <param name="yaw">Yaw of the pelvis relative to the character per frame, in radians.</param>
        /// <param name="seconds">Rotations shorter than approximately this time are removed.</param>
        /// <param name="fastest">Maximum angular velocity of the result in radians per second.</param>
        public static float[] Of(ReadOnlySpan<float> yaw, float frameRate, float seconds = 0.35f, float fastest = 6f)
        {
            int frames = yaw.Length;
            var whole = new float[frames];
            for (int f = 0; f < frames; f++) whole[f] = f == 0 ? yaw[0] : whole[f - 1] + MathF.IEEERemainder(yaw[f] - whole[f - 1], 2f * MathF.PI);
            var smooth = new float[frames];
            float half = seconds * frameRate;
            for (int f = 0; f < frames; f++)
            {
                float sum = 0f, weight = 0f;
                for (int i = -(int)half; i <= (int)half; i++)
                {
                    // Before and after the clip the pose is held.
                    float share = 1f - MathF.Abs(i) / (half + 1f);
                    sum += share * whole[Math.Clamp(f + i, 0, frames - 1)];
                    weight += share;
                }
                smooth[f] = sum / weight;
            }
            float most = fastest / frameRate;
            for (int f = 1; f < frames; f++) smooth[f] = Math.Clamp(smooth[f], smooth[f - 1] - most, smooth[f - 1] + most);
            return smooth;
        }
    }
}
