#nullable enable
using System;

namespace Posefinder
{
    /// <summary>Limits within which a clip is played faster or slower to fit its path, see <see cref="PathPace"/>.</summary>
    [Serializable]
    public struct PathPaceSettings
    {
        /// <summary>Slowest and fastest playback rate.</summary>
        public float MinRate, MaxRate;
        /// <summary>Fastest upward movement in metres per second. The clip is not accelerated beyond it, so that a character that starts close to a wall is not thrown
        /// up. 0 sets no limit.</summary>
        public float MaxRise;

        public PathPaceSettings(float minRate, float maxRate, float maxRise)
        {
            MinRate = minRate;
            MaxRate = maxRate;
            MaxRise = maxRise;
        }

        /// <summary>Rates from 0.6 to 1.6 and 10 metres per second upward.</summary>
        public static PathPaceSettings Default => new PathPaceSettings(0.6f, 1.6f, 10f);
    }

    /// <summary>Playback rate of a clip whose path was warped to an obstacle. A shortened path is covered faster and an extended one more slowly, so that the character keeps
    /// its speed instead of braking in front of an obstacle or being accelerated over it.</summary>
    public static class PathPace
    {
        /// <param name="seconds">Duration of the part in the clip.</param>
        /// <param name="way">Horizontal length of the warped path in metres.</param>
        /// <param name="enter">Horizontal speed of the character before it in metres per second.</param>
        /// <param name="leave">Horizontal speed after it in metres per second.</param>
        /// <param name="rise">Fastest upward movement on the warped path at the captured rate in metres per second.</param>
        /// <param name="most">Rate at which the clip is as fast as the character in its fastest moment. It is not accelerated beyond it, so a part in which it stands still is
        /// not made up for in the rest.</param>
        public static float Rate(float seconds, float way, float enter, float leave, float rise, in PathPaceSettings settings, float most = float.PositiveInfinity)
        {
            float mean = (enter + leave) * 0.5f;
            if (seconds <= 0f || mean <= 0f) return 1f;
            float rate = way * settings.MaxRate > seconds * mean ? seconds * mean / way : settings.MaxRate;
            // A clip that already moves or rises faster than the limit keeps its captured rate.
            if (rate > 1f && rate > most) rate = MathF.Max(1f, most);
            if (settings.MaxRise > 0f && rate > 1f && rise * rate > settings.MaxRise) rate = MathF.Max(1f, settings.MaxRise / rise);
            return MathF.Max(rate, settings.MinRate);
        }
    }
}
