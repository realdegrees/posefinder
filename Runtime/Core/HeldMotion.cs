#nullable enable
using System;
using System.Numerics;

namespace Posefinder
{
    /// <summary>What a held object keeps its place to.</summary>
    public enum HoldAnchor
    {
        /// <summary>The pose. The object follows every movement of the hands in the clip.</summary>
        Pose,
        /// <summary>The root of the character. Steps and breathing do not reach the object.</summary>
        Body,
        /// <summary>The chest. The object follows the torso but not the movement of the arms.</summary>
        Shoulders,
        /// <summary>The aim direction at the height of the shoulders.</summary>
        Aim,
    }

    /// <summary>How an object is held in a pose.</summary>
    [Serializable]
    public struct HoldStyle
    {
        public HoldAnchor Anchor;
        /// <summary>Share of the hand movement relative to the anchor that is removed, from 0 to 1.</summary>
        public float Steadiness;
        /// <summary>How firmly the object is held, from 0 to 1. 1 suppresses the effect of its weight.</summary>
        public float Firmness;

        public HoldStyle(HoldAnchor anchor, float steadiness, float firmness) => (Anchor, Steadiness, Firmness) = (anchor, steadiness, firmness);

        /// <summary>Loose, on the path of the pose.</summary>
        public static HoldStyle Carry => new HoldStyle(HoldAnchor.Pose, 0f, 0f);
        /// <summary>Firm, so that an aimed object points exactly in the aim direction.</summary>
        public static HoldStyle Aim => new HoldStyle(HoldAnchor.Pose, 0f, 1f);
    }

    /// <summary>Position and rotation in three axes.</summary>
    public struct Placement
    {
        public Vector3 Position;
        public Quaternion Rotation;

        public Placement(Vector3 position, Quaternion rotation) => (Position, Rotation) = (position, rotation);

        public readonly Vector3 ToWorld(Vector3 local) => Position + Vector3.Transform(local, Rotation);
        public readonly Placement Then(in Placement local) => new Placement(ToWorld(local.Position), Real.Normalize(Rotation * local.Rotation));
        /// <summary>Expresses <paramref name="other"/> in the local space of this placement.</summary>
        public readonly Placement To(in Placement other)
        {
            Quaternion back = Quaternion.Conjugate(Rotation);
            return new Placement(Vector3.Transform(other.Position - Position, back), Real.Normalize(back * other.Rotation));
        }
    }

    /// <summary>
    /// Movement of the hand that holds an object, compared to the pose. A steady hold removes the movement relative to its anchor. The weight of the object lets it
    /// trail behind on starts, stops and turns: its balance point is held by a spring, and hand and object are rotated about the chest until it is reached.
    /// </summary>
    public struct HeldMotion
    {
        /// <summary>Time in seconds in which the steady place covers half of a change of the pose, and the maximum distance to the pose in metres.</summary>
        const float PlaceHalfLife = 0.35f, Furthest = 0.12f;
        /// <summary>Time in seconds in which a change of the style is half complete.</summary>
        const float StyleHalfLife = 0.08f;
        /// <summary>Frequency of the spring in Hz for an object without weight and for one with the full weight.</summary>
        const float Light = 8f, Heavy = 1.3f;
        /// <summary>Damping ratio of an object with the full swing.</summary>
        const float Loose = 0.3f;
        /// <summary>Maximum displacement of the balance point relative to its distance from the chest, about 25 degrees.</summary>
        const float Most = 0.45f;
        /// <summary>Maximum distance in metres by which the object is drawn toward the chest or pushed away from it.</summary>
        const float Bend = 0.08f;
        const float Smoothing = 12f, LongestStep = 1f / 120f;

        Placement _place;
        Vector3 _at, _rate, _velocity, _push, _balance;
        Spring _steady, _loose;
        HoldAnchor _anchor;
        bool _begun;

        /// <summary>Displacement of the balance point in the last step in metres.</summary>
        public Vector3 Trail { get; private set; }

        /// <param name="hand">The hand in the pose.</param>
        /// <param name="anchor">The anchor of the style.</param>
        /// <param name="chest">Position of the chest.</param>
        /// <param name="balance">Balance point of the object in the space of the hand.</param>
        /// <param name="root">Position of the character.</param>
        /// <param name="velocity">Velocity of the character in metres per second.</param>
        /// <param name="weight">Weight of the object from 0 to 1.</param>
        /// <param name="swing">How far the object swings past its place after a stop, from 0 to 1.</param>
        /// <param name="size">Size of the character. 1 is an adult.</param>
        /// <returns>The place of the hand.</returns>
        public Placement Step(in Placement hand, in Placement anchor, Vector3 chest, Vector3 balance, Vector3 root, Vector3 velocity, float weight, float swing, in HoldStyle style,
            float size, float dt)
        {
            float loose = Math.Clamp(weight, 0f, 1f) * (1f - Math.Clamp(style.Firmness, 0f, 1f));
            if (!_begun)
            {
                _steady.Value = style.Steadiness;
                _loose.Value = loose;
                _place = anchor.To(hand);
                _anchor = style.Anchor;
            }
            // The place continues from the one that was shown, so a new anchor does not cause a jump.
            else if (_anchor != style.Anchor)
            {
                _place = anchor.To(_shown.Then(_handBefore.To(hand)));
                _anchor = style.Anchor;
            }
            float steady = Math.Clamp(_steady.Step(style.Anchor == HoldAnchor.Pose ? 0f : style.Steadiness, StyleHalfLife, dt), 0f, 1f);
            loose = Math.Clamp(_loose.Step(loose, StyleHalfLife, dt), 0f, 1f);

            Placement wanted = anchor.To(hand);
            float share = 1f - Real.Exp(-0.6931472f * dt / PlaceHalfLife);
            _place = new Placement(Vector3.Lerp(_place.Position, wanted.Position, share), Real.Slerp(_place.Rotation, wanted.Rotation, share));
            Vector3 off = _place.Position - wanted.Position;
            float far = Real.Sqrt(off.LengthSquared()), most = Furthest * size;
            if (far > most)
            {
                _place.Position = wanted.Position + off * (most / far);
                // A new pose moves the hands further than steps do. The rotation then catches up as well.
                _place.Rotation = Real.Slerp(_place.Rotation, wanted.Rotation, 1f - most / far);
            }
            Placement held = anchor.Then(_place), rest = new Placement(Vector3.Lerp(hand.Position, held.Position, steady), Real.Slerp(hand.Rotation, held.Rotation, steady));
            _shown = rest;
            _handBefore = hand;

            // Another object continues the movement of the previous one.
            if (_begun && balance != _balance) _at += rest.ToWorld(balance) - rest.ToWorld(_balance);
            _balance = balance;
            // Relative to the character, so that a constant velocity causes no displacement. Acceleration pushes the object back.
            Vector3 there = rest.ToWorld(balance), place = there - root;
            if (!_begun || dt <= 0f)
            {
                if (!_begun) (_at, _rate, _push, _velocity) = (place, default, default, velocity);
                _begun = true;
            }
            else
            {
                _push += ((velocity - _velocity) / dt - _push) * (1f - Real.Exp(-Smoothing * dt));
                _velocity = velocity;
                Follow(place, loose, swing, dt);
            }
            if (loose < 1e-3f)
            {
                (_at, _rate, Trail) = (place, default, default);
                return rest;
            }
            Vector3 lever = there - chest, trail = _at - place;
            // Footfalls would tip the object with every step.
            trail.Y = 0f;
            float length = Real.Sqrt(lever.LengthSquared()), longest = length * Most, trails = Real.Sqrt(trail.LengthSquared());
            if (length < 1e-3f) return rest;
            if (trails > longest)
            {
                trail *= longest / trails;
                _at = new Vector3(place.X + trail.X, _at.Y, place.Z + trail.Z);
                _rate = default;
            }
            Trail = trail;
            Vector3 to = lever + trail;
            float reaches = Real.Sqrt(to.LengthSquared());
            Quaternion turn = Between(lever / length, to / reaches);
            // A rotation cannot bring the object closer to the chest or away from it. The arms bend for that part.
            Vector3 drawn = to / reaches * Math.Clamp(reaches - length, -Bend * size, Bend * size);
            return new Placement(chest + Vector3.Transform(rest.Position - chest, turn) + drawn, Real.Normalize(turn * rest.Rotation));
        }

        Placement _shown, _handBefore;

        void Follow(Vector3 place, float loose, float swing, float dt)
        {
            float rate = 2f * MathF.PI * Light * Real.Pow(Heavy / Light, loose), damping = 1f + (Loose - 1f) * Math.Clamp(swing, 0f, 1f);
            int steps = Math.Max(1, (int)Real.Ceiling(MathF.Min(dt, 0.25f) / LongestStep));
            float h = MathF.Min(dt, 0.25f) / steps, less = 1f / (1f + 2f * damping * rate * h + rate * rate * h * h);
            for (int i = 0; i < steps; i++)
            {
                _rate = (_rate + ((place - _at) * (rate * rate) - _push) * h) * less;
                _at += _rate * h;
            }
        }

        /// <summary>Shortest rotation between two directions. It does not roll the object about the direction from the chest.</summary>
        static Quaternion Between(Vector3 from, Vector3 to)
        {
            Vector3 axis = Vector3.Cross(from, to);
            return Real.Normalize(new Quaternion(axis.X, axis.Y, axis.Z, 1f + Vector3.Dot(from, to)));
        }

        public void Reset() => this = default;
    }
}
