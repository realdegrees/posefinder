#nullable enable
using System;

namespace Posefinder
{
    /// <summary>
    /// Recognizes a flight of stairs and keeps a smoothed body close to it. The smoothing of a single step is still in progress when the next step begins, so that the body
    /// would stay above the whole flight on the way down and below it on the way up. On a flight the offset is reduced over a height instead of a time. Single steps are not
    /// changed.
    /// </summary>
    public struct StairFlight
    {
        float _fell, _rose;
        bool _goesDown, _goesUp;

        /// <summary>Speed in metres per second at which the body goes down a flight. 0 without one.</summary>
        public float Down { get; private set; }
        /// <summary>Speed in metres per second at which the body goes up a flight. 0 without one.</summary>
        public float Up { get; private set; }
        /// <summary>Drop in metres per metre of a flight on the way down. 0 without one.</summary>
        public float Slope { get; private set; }

        /// <param name="rise">Change of the height in this step that the slope of the ground does not explain.</param>
        /// <param name="distance">Horizontal distance in metres covered in this step.</param>
        /// <param name="highest">Height in metres of the highest single step. More than that within <paramref name="length"/> is a flight, until less than half of it is left.</param>
        /// <param name="length">Distance in metres over which the height is added up.</param>
        public void Step(float rise, float distance, float dt, float highest, float length = 1.5f)
        {
            float kept = Real.Exp(-distance / length);
            _fell = MathF.Max(0f, _fell * kept - rise);
            _rose = MathF.Max(0f, _rose * kept + rise);
            _goesDown = _fell > (_goesDown ? highest * 0.5f : highest);
            _goesUp = _rose > (_goesUp ? highest * 0.5f : highest);
            Slope = _goesDown ? _fell / length : 0f;
            Down = _goesDown && dt > 0f ? _fell / length * distance / dt : 0f;
            Up = _goesUp && dt > 0f ? _rose / length * distance / dt : 0f;
        }

        /// <summary>The share of an offset that remains after this step: of one above the stairs on the way down, and of one below them on the way up. 1 for every other.</summary>
        /// <param name="lag">Average distance in metres between the body and the flight. Lower values follow each step more closely.</param>
        public readonly float Share(float offset, float dt, float lag) => Real.Exp(-(offset > 0f ? Down : Up) * dt / MathF.Max(lag, 1e-3f));

        /// <summary>Length of the steps on the way down a flight relative to flat ground. With steps as long as on flat ground the front foot would land several steps lower than the
        /// other one and pull the body down. The feet of a run never stand together, so that its steps are shortened by half as much. 1 without a flight.</summary>
        /// <param name="shortest">Length of the steps of a walk on steep stairs.</param>
        /// <param name="speed">Horizontal speed in metres per second of a character of the height of an adult.</param>
        public readonly float StepScale(float shortest, float speed)
        {
            const float Steep = 0.6f, Walk = 2f, Run = 4f;
            float share = MathF.Min(Slope / Steep, 1f) * (1f - 0.5f * Math.Clamp((speed - Walk) / (Run - Walk), 0f, 1f));
            return 1f + (shortest - 1f) * share;
        }

        public void Reset()
        {
            _fell = _rose = 0f;
            _goesDown = _goesUp = false;
            Down = Up = Slope = 0f;
        }
    }
}
