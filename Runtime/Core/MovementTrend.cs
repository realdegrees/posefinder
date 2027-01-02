#nullable enable
using System;
using System.Numerics;

namespace Posefinder
{
    /// <summary>Extrapolates the trajectory of a character from its past movement, for characters whose input is not known. It continues the measured speed, curve and
    /// rotation. A character that slows down is predicted to come to rest at the measured deceleration.</summary>
    public struct MovementTrend
    {
        /// <summary>Time constant in seconds of the velocity filter.</summary>
        const float Calm = 0.05f;
        /// <summary>Time in seconds for which a deceleration has to last. Longer than a physics step, because a transform that is moved by physics stands still in
        /// some frames.</summary>
        const float Lasting = 0.02f;
        /// <summary>Maximum extrapolated rotation in radians.</summary>
        const float MaxTurn = 2.1f;

        RootPose _last;
        Vector3 _velocity, _before;
        float _turning, _curving, _least, _leastBefore, _since;
        bool _begun;

        /// <summary>Deceleration in metres per second squared. 0 if the character keeps its speed or accelerates.</summary>
        public readonly float Braking => MathF.Max(0f, MathF.Min(_least, _leastBefore));

        /// <summary>Call this once per frame after the character was moved.</summary>
        public void Look(RootPose now, float dt)
        {
            if (_begun && dt > 0f)
            {
                float share = 1f - MathF.Exp(-dt / Calm), speed = _velocity.Length();
                Vector3 velocity = (now.Position - _last.Position) / dt;
                _velocity += (new Vector3(velocity.X, 0f, velocity.Z) - _velocity) * share;
                float slowing = (speed - _velocity.Length()) / dt;
                _since += dt;
                if (_since > Lasting) (_leastBefore, _least, _since) = (_least, slowing, 0f);
                else _least = MathF.Min(_least, slowing);
                if (_before.LengthSquared() > 0.25f && _velocity.LengthSquared() > 0.25f)
                {
                    float curving = MathF.IEEERemainder(MathF.Atan2(_velocity.X, _velocity.Z) - MathF.Atan2(_before.X, _before.Z), 2f * MathF.PI) / dt;
                    _curving += (curving - _curving) * share;
                }
                else _curving = 0f;
                _before = _velocity;
                _turning += (MathF.IEEERemainder(now.Yaw - _last.Yaw, 2f * MathF.PI) / dt - _turning) * share;
            }
            _begun = true;
            _last = now;
        }

        /// <param name="now">Current position and yaw.</param>
        /// <param name="time">Seconds from now.</param>
        public readonly RootPose At(RootPose now, float time)
        {
            float braking = Braking, speed = _velocity.Length();
            var flat = new Vector2(_velocity.X, _velocity.Z);
            // While the character slows down, the filtered velocity is higher than the actual one.
            if (braking > 0f && speed > 0f) flat *= MathF.Max(0f, 1f - braking * Calm / speed);
            float turns = MathF.Abs(_curving) > 1e-3f ? MathF.Min(time, MaxTurn / MathF.Abs(_curving)) : time;
            Vector2 way = Prediction.Turning(flat, Vector2.Zero, braking, _curving, turns);
            if (time > turns)
            {
                float turned = _curving * turns, s = MathF.Sin(turned), c = MathF.Cos(turned), left = flat.Length();
                var on = new Vector2(flat.X * c + flat.Y * s, flat.Y * c - flat.X * s);
                if (left > 0f) on *= MathF.Max(0f, 1f - braking * turns / left);
                way += Prediction.Constant(on, Vector2.Zero, braking, time - turns);
            }
            return new RootPose(now.Position + new Vector3(way.X, 0f, way.Y), now.Yaw + _turning * (MathF.Abs(_turning) > 1e-3f ? MathF.Min(time, MaxTurn / MathF.Abs(_turning)) : time));
        }
    }
}
