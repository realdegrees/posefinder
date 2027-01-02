#nullable enable
using System;
using System.Numerics;

namespace Posefinder
{
    /// <summary>Scales how far the body swings past the root when a character stops. In a recorded stop the body trails behind the root while braking, passes it once
    /// the root stands, and returns. Only the part past the root is scaled.</summary>
    public struct StopSwing
    {
        /// <summary>Speeds of the root in metres per second above which it counts as moving and below which it counts as standing.</summary>
        const float Moves = 0.6f, Stands = 0.2f;
        /// <summary>Half-life in seconds of the difference that remains when the scaling starts or ends.</summary>
        const float HalfLife = 0.06f;

        Vector2 _way, _last, _left;
        bool _moving, _stopped, _passed, _scales;

        /// <param name="body">Horizontal position of the body relative to the root, in world axes.</param>
        /// <param name="velocity">Horizontal velocity of the root in metres per second, in world axes.</param>
        /// <param name="share">Share of the swing that is kept. 1 changes nothing, 0 stops the body above the root.</param>
        /// <returns>The displacement of the body.</returns>
        public Vector2 Step(Vector2 body, Vector2 velocity, float share, float dt)
        {
            float speed = Real.Sqrt(velocity.LengthSquared());
            _moving = speed > (_moving ? Stands : Moves);
            if (_moving)
            {
                _way = velocity / speed;
                _stopped = true;
                _passed = false;
            }
            float ahead = Vector2.Dot(body, _way);
            // The swing is over when the body has returned to the root. Later movement of the body belongs to the next clip.
            if (!_moving && _passed && ahead <= 0f) _stopped = false;
            bool scales = !_moving && _stopped && ahead > 0f && share < 1f;
            _passed |= scales;
            Vector2 wanted = scales ? _way * (-ahead * (1f - share)) : default;
            if (scales != _scales) _left = _last - wanted;
            _scales = scales;
            _left *= Real.Exp(-0.6931472f * dt / HalfLife);
            return _last = wanted + _left;
        }

        public void Reset() => this = default;
    }
}
