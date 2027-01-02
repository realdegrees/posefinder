#nullable enable
using System;

namespace Posefinder
{
    /// <summary>
    /// Smooths the height of a body whose controller moves it onto a step at once. The body covers the step on a curve that continues its current vertical speed, so that it
    /// also moves evenly over a flight of stairs. A slope causes no offset, because the change of height it explains is not passed to it.
    /// </summary>
    public struct StepSmoothing
    {
        float _from, _speed, _gone, _lasts;

        /// <summary>Height in metres of the rendered body above the simulated one.</summary>
        public float Offset { get; private set; }

        /// <param name="rise">Change of the height in this step that the slope of the ground does not explain.</param>
        /// <param name="speed">Horizontal speed in metres per second, divided by the size of the character.</param>
        /// <param name="seconds">Shortest duration in seconds.</param>
        /// <param name="limit">Largest offset in metres.</param>
        /// <param name="distance">Distance in metres over which a slow body gets onto a step.</param>
        /// <param name="longest">Longest duration in seconds.</param>
        public void Step(float rise, float speed, float seconds, float limit, float dt, float distance = 0.35f, float longest = 0.4f)
        {
            if (rise != 0f)
            {
                _speed = Speed;
                _from = Math.Clamp(Offset - rise, -limit, limit);
                _gone = 0f;
                _lasts = Math.Clamp(speed > 1e-3f ? distance / speed : longest, seconds, MathF.Max(longest, seconds));
                // A body that is already fast gets there earlier instead of passing it.
                if (_from * _speed < 0f) _lasts = MathF.Min(_lasts, -3f * _from / _speed);
            }
            if (_lasts <= 0f) return;
            _gone += dt;
            float u = _gone / _lasts;
            if (u >= 1f)
            {
                Reset();
                return;
            }
            Offset = _from * (1f + u * u * (2f * u - 3f)) + _speed * _lasts * u * (1f - u) * (1f - u);
        }

        /// <summary>Reduces the offset to a share of it.</summary>
        public void Keep(float share)
        {
            _from *= share;
            _speed *= share;
            Offset *= share;
        }

        /// <summary>Change of the offset in metres per second.</summary>
        readonly float Speed
        {
            get
            {
                if (_lasts <= 0f) return 0f;
                float u = _gone / _lasts;
                return _from / _lasts * 6f * u * (u - 1f) + _speed * (1f - u) * (1f - 3f * u);
            }
        }

        public void Reset() => this = default;
    }
}
