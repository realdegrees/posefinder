#nullable enable
using System;
using System.Numerics;

namespace Posefinder
{
    /// <summary>Limits of the rotation between the pelvis and an aimed upper body, and settings of the turns in place, see <see cref="TurnInPlace"/>.</summary>
    [Serializable]
    public struct TwistSettings
    {
        /// <summary>Maximum angle in degrees between the chest and the pelvis. Beyond it the pelvis is rotated along.</summary>
        public float MaxAngle;
        /// <summary>Angle in degrees by which the aim direction may change while standing before the character turns in place.</summary>
        public float StepAngle;
        /// <summary>Time in seconds in which the pelvis covers half of a rotation that no clip carries out.</summary>
        public float HalfLife;
        /// <summary>Speeds in metres per second above which the character counts as walking and below which it counts as standing. A walking character always turns
        /// to the stance of the clip, a standing one only beyond <see cref="StepAngle"/>.</summary>
        public float WalkSpeed, StandSpeed;
        /// <summary>Time in seconds by which the rotation of the aim direction is extrapolated to select a turn in place.</summary>
        public float Anticipation;
        /// <summary>Maximum extrapolated rotation in degrees.</summary>
        public float MaxAnticipation;
        /// <summary>Limits of the factor by which the rotation of a turn in place is scaled to end at the aim direction.</summary>
        public float MinTurnScale, MaxTurnScale;

        public TwistSettings(float most, float stay, float ease, float walk = 0.4f, float stand = 0.2f, float anticipation = 0.15f, float mostAnticipation = 50f, float minTurn = 0.6f,
            float maxTurn = 1.4f)
        {
            Anticipation = anticipation;
            MaxAnticipation = mostAnticipation;
            MinTurnScale = minTurn;
            MaxTurnScale = maxTurn;
            WalkSpeed = walk;
            StandSpeed = stand;
            MaxAngle = most;
            StepAngle = stay;
            HalfLife = ease;
        }

        public static TwistSettings Default => new TwistSettings(60f, 35f, 0.12f);

        internal readonly TurnInPlaceSettings Turns => new TurnInPlaceSettings(StepAngle, Anticipation, MaxAnticipation, MinTurnScale, MaxTurnScale);
    }

    /// <summary>
    /// Determines the yaw of the pelvis while the upper body is aligned with an aim direction, and thereby the distribution of the rotation between legs and spine.
    /// The pose search receives the resulting yaw, the spine compensates for the remainder. Angles are in radians. The angles of the clip and of the rendered pelvis
    /// are relative, all others are in world space.
    /// </summary>
    public struct Twist
    {
        /// <summary>Angle in radians before the twist limit at which a turn in place starts.</summary>
        const float Spare = 0.17f;
        const float Degree = MathF.PI / 180f;

        /// <summary>Number of half-lives in which the pelvis turns to the stance of the clip when the character starts to aim or stops.</summary>
        const float Settles = 4f;

        bool _begun, _walking, _stood;
        TurnInPlace _turn;
        TurnInPlaceSettings _turns;

        /// <summary>Current yaw of the pelvis.</summary>
        public float Hips { get; private set; }
        /// <summary>Target yaw of the pelvis.</summary>
        public float Goal { get; private set; }
        /// <summary>Whether the character stands and the pelvis is rotated by turns in place.</summary>
        public bool Stands { get; private set; }
        /// <summary>Whether a turn in place is due or in progress.</summary>
        public readonly bool Turns => Stands && _turn.Wants;
        /// <summary>Whether the current clip finishes its steps, so that no other one is searched.</summary>
        public readonly bool Holds => Stands && _turn.Holds;
        /// <summary>Predicted rotation of the pelvis of a standing character after a time in seconds.</summary>
        public readonly float Ahead(float time) => Stands ? _turn.Ahead(time, in _turns) : 0f;
        /// <summary>Has to be called after each search while the character stands, see <see cref="TurnInPlace.Found"/>.</summary>
        public void Found(float turn, float time) => _turn.Found(turn, time);

        /// <param name="aim">Yaw of the aim direction.</param>
        /// <param name="pose">Yaw of the pelvis in the clip relative to its aim direction.</param>
        /// <param name="chest">Yaw of the chest in the clip relative to its aim direction.</param>
        /// <param name="seen">Yaw of the rendered pelvis relative to <see cref="Hips"/>, caused by the clip and the warping.</param>
        /// <param name="clip">Rotation of the clip in this step.</param>
        /// <param name="speed">Horizontal speed of the character.</param>
        /// <param name="grounded">While airborne the pelvis only rotates if the twist limit requires it.</param>
        /// <param name="hips">Yaw of the pelvis when aiming starts.</param>
        public void Step(float aim, float pose, float chest, float seen, float clip, float speed, bool grounded, float hips, float dt, in TwistSettings settings)
        {
            float most = settings.MaxAngle * Degree, right = aim + pose;
            if (!_begun)
            {
                _begun = true;
                Hips = Goal = hips;
            }
            _walking = speed > (_walking ? settings.StandSpeed : settings.WalkSpeed);
            // The limit applies to the rendered pelvis, which oscillates with each step.
            float low = chest - most - seen, high = chest + most - seen;
            Stands = false;
            if (!grounded)
            {
                Goal = Hips;
                _turn.Reset();
            }
            else if (_walking)
            {
                Goal = right;
                _stood = false;
            }
            else
            {
                float off = MathF.Abs(Between(Hips, right)), twisted = MathF.Abs(Between(aim + chest, Hips));
                if (!_stood)
                {
                    _turn.Reset();
                    _turn.Ease(settings.HalfLife * Settles);
                }
                _stood = Stands = true;
                _turns = settings.Turns;
                if (twisted > most - Spare && off > Spare) _turn.Start();
                Hips = Goal = aim + Math.Clamp(Between(aim, _turn.Step(right, Hips, clip, settings.HalfLife, dt, in _turns)), low, high);
                return;
            }
            Goal = aim + Math.Clamp(Between(aim, Goal), low, high);
            float share = settings.HalfLife > 1e-4f ? 1f - MathF.Exp(-0.6931472f * MathF.Max(dt, 0f) / settings.HalfLife) : 1f;
            // Interpolated relative to the aim direction, so that the pelvis does not rotate through the opposite side.
            float from = Between(aim, Hips), to = Between(aim, Goal);
            Hips = aim + Math.Clamp(from + (to - from) * share, low, high);
        }

        public void Reset() => this = default;

        /// <summary>Shortest rotation between two angles.</summary>
        static float Between(float from, float to) => MathF.IEEERemainder(to - from, 2f * MathF.PI);
    }
}
