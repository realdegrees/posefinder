#nullable enable
using System;

namespace Posefinder
{
    /// <summary>Separates the periodic motion of a curve, caused by steps or breathing, from its trend. Computed during the bake, so that no filter state is
    /// required at runtime.</summary>
    public static class Swing
    {
        /// <summary>Speed in metres per second below which no stride is measured.</summary>
        const float Walking = 0.3f;
        /// <summary>Stride duration in seconds used where no stride is found.</summary>
        const float Usual = 0.8f;

        /// <summary>Stride duration in frames around each frame, measured between two contacts of the same foot. 0 while the character stands.</summary>
        /// <param name="speed">Horizontal speed of the root per frame in metres per second.</param>
        /// <param name="contacts">Foot contacts per frame: 1 for the left foot, 2 for the right foot.</param>
        public static float[] Strides(ReadOnlySpan<float> speed, ReadOnlySpan<byte> contacts, float frameRate)
        {
            int frames = speed.Length;
            var strides = new float[frames];
            var sum = new float[frames];
            var found = new int[frames];
            for (int side = 1; side <= 2; side++)
            {
                int last = -1;
                for (int f = 1; f < frames; f++)
                {
                    if ((contacts[f] & side) == 0 || (contacts[f - 1] & side) != 0) continue;
                    float took = (f - last) / frameRate;
                    if (last >= 0 && took > 0.3f && took < 1.6f)
                        for (int i = last; i <= f; i++)
                        {
                            sum[i] += f - last;
                            found[i]++;
                        }
                    last = f;
                }
            }
            for (int f = 0; f < frames; f++)
            {
                if (speed[f] < Walking) continue;
                float nearest = Usual * frameRate;
                for (int away = 0; away < frames && away < frameRate; away++)
                {
                    int at = f - away >= 0 && found[f - away] > 0 ? f - away : f + away < frames && found[f + away] > 0 ? f + away : -1;
                    if (at < 0) continue;
                    nearest = sum[at] / found[at];
                    break;
                }
                strides[f] = nearest;
            }
            return strides;
        }

        /// <summary>The deviation of a curve from its local linear trend over one stride, or from its average while the character stands.</summary>
        /// <param name="loops">Whether the clip loops.</param>
        public static float[] Of(ReadOnlySpan<float> curve, ReadOnlySpan<float> strides, bool loops)
        {
            int frames = curve.Length, lap = frames - 1;
            float all = 0f;
            int stood = 0;
            for (int f = 0; f < frames; f++)
                if (strides[f] <= 0f)
                {
                    all += curve[f];
                    stood++;
                }
            if (stood > 0) all /= stood;
            var swing = new float[frames];
            for (int f = 0; f < frames; f++)
            {
                if (strides[f] <= 0f)
                {
                    swing[f] = curve[f] - all;
                    continue;
                }
                // Triangular window with a width of two strides, which cancels motion with the period of a stride.
                float half = MathF.Min(strides[f], loops ? lap : frames);
                float w = 0f, x = 0f, y = 0f, xx = 0f, xy = 0f;
                for (int i = (int)MathF.Ceiling(-half); i <= half; i++)
                {
                    int at = f + i;
                    if (loops) at = ((at % lap) + lap) % lap;
                    else if (at < 0 || at >= frames) continue;
                    float share = 1f - MathF.Abs(i) / (half + 1e-3f);
                    w += share;
                    x += share * i;
                    y += share * curve[at];
                    xx += share * i * i;
                    xy += share * i * curve[at];
                }
                float spread = w * xx - x * x;
                float slope = spread > 1e-6f ? (w * xy - x * y) / spread : 0f;
                swing[f] = curve[f] - (y - slope * x) / w;
            }
            return swing;
        }
    }
}
