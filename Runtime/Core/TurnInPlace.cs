#nullable enable
using System;

namespace Posefinder
{
    /// <summary>Determines when a standing character turns in place and how far its clips may be adapted.</summary>
    [Serializable]
    public struct TurnInPlaceSettings
    {
        /// <summary>Angle in degrees by which the aim direction may deviate from the pelvis before the character turns in place. Below it the feet stay planted.</summary>
        public float StartAngle;
        /// <summary>Time in seconds by which the rotation of the aim direction is extrapolated to select a clip.</summary>
        public float Anticipation;
        /// <summary>Maximum extrapolated rotation in degrees.</summary>
        public float MaxAnticipation;
        /// <summary>Limits of the factor by which the rotation of a clip is scaled to end at the aim direction. 1 leaves the clip unchanged.</summary>
        public float MinScale, MaxScale;

        public TurnInPlaceSettings(float start, float anticipation = 0.15f, float most = 50f, float min = 0.6f, float max = 1.4f)
        {
            StartAngle = start;
            Anticipation = anticipation;
            MaxAnticipation = most;
            MinScale = min;
            MaxScale = max;
        }

        public static TurnInPlaceSettings Default => new TurnInPlaceSettings(35f);
    }

    /// <summary>
    /// Yaw of the pelvis of a standing character whose upper body is aligned with an aim direction. The feet stay planted up to an angle. Beyond it a clip that turns
    /// in place rotates the pelvis, and it finishes its steps unless the aim direction returns or moves too far ahead. Angles are in radians.
    /// </summary>
    /// <remarks>A step consists of <see cref="Step"/>, a search with <see cref="Ahead"/> unless <see cref="Holds"/> is set, and <see cref="Found"/> after each
    /// search.</remarks>
    public struct TurnInPlace
    {
        const float Degree = MathF.PI / 180f;
        /// <summary>Time in seconds in which the measured angular velocity covers half of a change.</summary>
        const float Smoothing = 0.05f;
        /// <summary>Maximum time in seconds by which the aim direction is extrapolated to scale a clip. A longer one overshoots when the aim direction returns.</summary>
        const float Correction = 0.1f;
        /// <summary>Time in seconds after which the query has reached the aim direction.</summary>
        const float Reached = 0.3f;
        /// <summary>A clip is left if the aim direction returns by more than this angle, and if it ends this far before or behind the aim direction.</summary>
        const float Back = 10f * Degree, Before = 55f * Degree, Behind = 15f * Degree;
        /// <summary>Remaining angle above which the next clip follows a finished one directly.</summary>
        const float Again = 20f * Degree;
        /// <summary>Smallest rotation of a clip that turns in place, and the largest remaining angle of a completed turn without one.</summary>
        const float Least = 10f * Degree, Round = 0.05f;
        /// <summary>Number of searches without a clip that turns, after which the pelvis is rotated without one.</summary>
        const int Tries = 2;

        bool _known, _wants, _holds, _eases, _asked, _due;
        float _aim, _speed, _rest, _ahead, _left, _time, _easing;
        int _missed;

        /// <summary>Whether a turn is due or in progress.</summary>
        public readonly bool Wants => _wants;
        /// <summary>Whether the current clip finishes its steps, so that no other one is searched.</summary>
        public readonly bool Holds => _holds;

        public void Reset()
        {
            _known = _wants = _holds = _eases = _asked = _due = false;
            _aim = _speed = _rest = _ahead = _left = _time = _easing = 0f;
            _missed = 0;
        }

        /// <summary>Starts a turn in place below <see cref="TurnInPlaceSettings.StartAngle"/>, for example because the torso cannot be twisted any further.</summary>
        public void Start() => _asked = _wants = true;

        /// <summary>Rotates the pelvis to the aim direction without a clip for a time in seconds, for example when a character starts to aim.</summary>
        public void Ease(float time) => _easing = time;

        /// <param name="aim">Yaw toward which the pelvis turns.</param>
        /// <param name="hips">Current yaw of the pelvis.</param>
        /// <param name="clip">Rotation of the clip in this step.</param>
        /// <param name="halfLife">Time in seconds in which the pelvis covers half of a rotation without a clip.</param>
        /// <returns>New yaw of the pelvis.</returns>
        public float Step(float aim, float hips, float clip, float halfLife, float dt, in TurnInPlaceSettings settings)
        {
            if (!_known) _aim = aim;
            _known = true;
            if (dt > 0f) _speed += (Real.Turn(aim - _aim) / dt - _speed) * Real.Share(dt, Smoothing);
            _aim = aim;
            _rest = Real.Turn(aim - hips);

            bool plays = _time > 0f;
            float scale = 1f;
            if (plays && MathF.Abs(_left) > 2f * Degree)
            {
                float needed = _rest + _speed * MathF.Min(_time, MathF.Min(settings.Anticipation, Correction));
                scale = needed * _left > 0f ? Math.Clamp(needed / _left, settings.MinScale, settings.MaxScale) : settings.MinScale;
            }
            _rest -= clip * scale;
            _left -= clip;
            _time = MathF.Max(0f, _time - dt);

            float most = settings.MaxAnticipation * Degree;
            _ahead = Math.Clamp(_speed * settings.Anticipation, -most, most);
            float wanted = _rest + _ahead;
            if (plays && _time <= 0f) _wants = MathF.Abs(wanted) > Again;
            _due = _asked || MathF.Abs(_rest) > settings.StartAngle * Degree;
            _wants |= _due;
            _asked = false;
            // An aim direction that returns to where the feet can stay planted needs no turn to the other side.
            if (_time > 0f && !_due && Returns(wanted))
            {
                _left = _time = 0f;
                _wants = false;
            }
            _holds = _time > 0f && !Misses(wanted, in settings);

            if (_eases || _easing > 0f)
            {
                _rest -= _rest * Real.Share(dt, halfLife);
                _easing = MathF.Max(0f, _easing - dt);
                if (MathF.Abs(_rest) < Round)
                {
                    _eases = _wants = false;
                    _easing = 0f;
                }
            }
            return aim - _rest;
        }

        readonly bool Returns(float wanted) => wanted * _left < 0f && MathF.Abs(wanted) > Back;

        /// <summary>Whether the clip ends too far from the aim direction.</summary>
        readonly bool Misses(float wanted, in TurnInPlaceSettings settings)
        {
            float off = MathF.Abs(wanted), left = MathF.Abs(_left);
            if (wanted * _left < 0f) return Returns(wanted);
            return off > left * settings.MaxScale + Before || left * settings.MinScale > off + Behind;
        }

        /// <summary>Predicted rotation of the pelvis after a time in seconds, for the trajectory of the query.</summary>
        public readonly float Ahead(float time, in TurnInPlaceSettings settings)
        {
            const float Most = 175f * Degree;
            if (!_wants) return 0f;
            float aim = settings.Anticipation > 0f ? _ahead * MathF.Min(1f, time / settings.Anticipation) : 0f;
            return Math.Clamp((_rest + aim) * MathF.Min(1f, time / Reached), -Most, Most);
        }

        /// <summary>Has to be called after each search.</summary>
        /// <param name="turn">Rotation of the current clip until it has finished its steps.</param>
        /// <param name="time">Time in seconds until then.</param>
        public void Found(float turn, float time)
        {
            _left = _time = 0f;
            _holds = false;
            if (!_wants) return;
            if (MathF.Abs(turn) >= Least && turn * (_rest + _ahead) > 0f)
            {
                _left = turn;
                _time = time;
                _holds = true;
                _eases = false;
                _missed = 0;
                return;
            }
            if (_eases || ++_missed < Tries) return;
            _missed = 0;
            _wants = _eases = _due;
        }
    }
}
