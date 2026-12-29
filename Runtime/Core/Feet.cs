#nullable enable
using System;
using System.Numerics;

namespace Posefinder
{
    [Serializable]
    public struct FootLockSettings
    {
        /// <summary>Maximum distance in metres between the locked foot and its position in the clip before the lock is released.</summary>
        public float Reach;
        /// <summary>Maximum duration in seconds of the blend from the released position to the clip.</summary>
        public float Release;
        /// <summary>Travel of the foot in the clip, in metres, after which the blend is complete at the latest. It shortens the blend for fast steps.</summary>
        public float Travel;
        /// <summary>Maximum speed of the foot in metres per second for a lock to start.</summary>
        public float Speed;
        /// <summary>Maximum rotation of the character relative to a locked foot in degrees.</summary>
        public float Twist;

        public static FootLockSettings Default => new FootLockSettings { Reach = 0.12f, Release = 0.15f, Travel = 0.5f, Speed = 1f, Twist = 40f };
    }

    /// <summary>Locks a foot to its ground position while the clip has a contact.</summary>
    public struct FootLock
    {
        Vector3 _held, _offset, _last;
        float _returned, _twist, _twistAtRelease;
        bool _spent, _begun, _stretched;

        public bool Planted { get; private set; }
        /// <summary>Rotation of the foot relative to the character in radians.</summary>
        public float Twist => _twist;

        /// <param name="foot">World position of the ball of the foot in the clip.</param>
        /// <param name="turned">Rotation of the character in this step in addition to the rotation of the clip, in radians.</param>
        /// <returns>The position to render.</returns>
        public Vector3 Step(Vector3 foot, bool contact, float turned, float dt, in FootLockSettings settings)
        {
            Vector3 moved = foot - _last;
            moved.Y = 0f;
            bool slow = !_begun || moved.LengthSquared() <= settings.Speed * settings.Speed * dt * dt;
            _begun = true;
            _last = foot;
            if (!contact) _spent = false;
            if (Planted)
            {
                Vector3 off = _held - foot;
                off.Y = 0f;
                if (contact && !_stretched && off.LengthSquared() <= settings.Reach * settings.Reach)
                {
                    float most = settings.Twist * (MathF.PI / 180f);
                    _twist = Math.Clamp(_twist - turned, -most, most);
                    return new Vector3(_held.X, foot.Y, _held.Z);
                }
                // After a release the foot is not locked again during the same contact, which would cause stuttering.
                _spent = contact;
                Planted = false;
                _offset = off;
                _twistAtRelease = _twist;
                _returned = 0f;
            }
            _stretched = false;
            _returned += settings.Release > 0f && settings.Travel > 0f ? MathF.Max(dt / settings.Release, Real.Sqrt(moved.LengthSquared()) / settings.Travel) : 1f;
            float t = MathF.Min(1f, _returned), left = 1f - t * t * (3f - 2f * t);
            Vector3 drawn = foot + _offset * left;
            _twist = _twistAtRelease * left;
            if (!contact || _spent || !slow) return drawn;
            Planted = true;
            _held = drawn;
            return drawn;
        }

        /// <summary>Reports the distance by which the leg did not reach the target during a release. The blend continues from the reached position.</summary>
        public void Fell(Vector3 by)
        {
            if (Planted || _returned >= 1f) return;
            float t = _returned, left = 1f - t * t * (3f - 2f * t);
            if (left > 0.1f) _offset += new Vector3(by.X, 0f, by.Z) / left;
        }

        /// <summary>Reports that the leg cannot reach the locked position. The lock is released in the next step.</summary>
        public void Stretch() => _stretched = Planted;

        public void Reset() => this = default;
    }

    [Serializable]
    public struct StrideWarpSettings
    {
        /// <summary>Range of the playback rate used to match the speed of the character.</summary>
        public float MinPlaybackRate, MaxPlaybackRate;
        /// <summary>Range of the stride scale that compensates for the remaining difference.</summary>
        public float MinStrideScale, MaxStrideScale;
        /// <summary>Maximum rotation of the legs toward the movement direction in degrees.</summary>
        public float Turn;

        public static StrideWarpSettings Default => new StrideWarpSettings
        {
            MinPlaybackRate = 0.85f, MaxPlaybackRate = 1.2f, MinStrideScale = 0.7f, MaxStrideScale = 1.3f, Turn = 40f,
        };
    }

    /// <summary>Stride and orientation warping: adapts the steps of a clip to the velocity of the character.</summary>
    public readonly struct Stride
    {
        /// <summary>Speed in metres per second below which no warping is applied.</summary>
        const float Still = 0.3f;
        /// <summary>Speed of the clip in metres per second from which warping is fully applied. Between the two values it is blended.</summary>
        const float Going = 1f;

        public readonly float Playback, Length;
        /// <summary>Rotation of the legs in radians, positive to the right.</summary>
        public readonly float Turn;

        Stride(float playback, float length, float turn)
        {
            Playback = playback;
            Length = length;
            Turn = turn;
        }

        public static readonly Stride None = new Stride(1f, 1f, 0f);

        /// <param name="clip">Horizontal velocity of the clip in character space.</param>
        /// <param name="body">Horizontal velocity of the character in character space.</param>
        public static Stride Fit(Vector2 clip, Vector2 body, in StrideWarpSettings settings)
        {
            float clipSpeed = clip.Length(), speed = body.Length();
            if (clipSpeed < Still || speed < Still) return None;
            float angle = MathF.IEEERemainder(MathF.Atan2(body.X, body.Y) - MathF.Atan2(clip.X, clip.Y), 2f * MathF.PI);
            float most = settings.Turn * MathF.PI / 180f;
            // If the angle exceeds twice the limit, the clip moves in a different direction, and a partial correction would only distort the legs.
            float turn = MathF.Abs(angle) > 2f * most ? 0f : Math.Clamp(angle, -most, most);
            float ratio = speed / clipSpeed;
            float playback = Math.Clamp(ratio, settings.MinPlaybackRate, settings.MaxPlaybackRate);
            float length = Math.Clamp(ratio / playback, settings.MinStrideScale, settings.MaxStrideScale);
            return new Stride(playback, length, turn);
        }

        /// <summary>Interpolates toward <paramref name="next"/> to avoid discontinuities at transitions.</summary>
        public Stride Ease(Stride next, float share) => new Stride(next.Playback, Length + (next.Length - Length) * share,
            Turn + (next.Turn - Turn) * share);

        /// <summary>The equivalent warping at another playback rate.</summary>
        public Stride At(float playback) => new Stride(playback, Playback * Length / playback, Turn);

        /// <summary>Warps the position of a foot in root space.</summary>
        /// <param name="centre">Pivot of the stride: the projection of the body center onto the ground.</param>
        /// <param name="clip">Horizontal velocity of the clip.</param>
        public Vector3 Apply(Vector3 foot, Vector3 centre, Vector2 clip)
        {
            float speed = Real.Sqrt(clip.LengthSquared());
            float share = Math.Clamp((speed - Still) / (Going - Still), 0f, 1f);
            if (share > 0f && Length != 1f)
            {
                Vector2 along = clip / speed;
                float ahead = (foot.X - centre.X) * along.X + (foot.Z - centre.Z) * along.Y;
                float more = ahead * (Length - 1f) * share;
                foot.X += along.X * more;
                foot.Z += along.Y * more;
            }
            if (Turn == 0f) return foot;
            float s = Real.Sin(Turn), c = Real.Cos(Turn), x = foot.X - centre.X, z = foot.Z - centre.Z;
            return new Vector3(centre.X + x * c + z * s, foot.Y, centre.Z + z * c - x * s);
        }
    }

    public static class Contacts
    {
        /// <summary>Detects foot contacts from the movement of the foot.</summary>
        /// <param name="foot">World positions of the foot per frame.</param>
        /// <param name="height">Maximum height above the lowest position in metres.</param>
        /// <param name="speed">Maximum speed in metres per second.</param>
        public static bool[] Measure(ReadOnlySpan<Vector3> foot, float frameRate, float height = 0.05f, float speed = 0.4f)
        {
            float ground = float.PositiveInfinity;
            foreach (Vector3 at in foot) ground = MathF.Min(ground, at.Y);
            var stands = new bool[foot.Length];
            for (int i = 0; i < foot.Length; i++)
            {
                int before = Math.Max(0, i - 1), after = Math.Min(foot.Length - 1, i + 1);
                float moved = Vector3.Distance(foot[before], foot[after]) * frameRate / Math.Max(1, after - before);
                stands[i] = foot[i].Y - ground <= height && moved <= speed;
            }
            // Contacts and gaps of a single frame are treated as noise.
            for (int i = 1; i + 1 < stands.Length; i++)
                if (stands[i - 1] == stands[i + 1]) stands[i] = stands[i - 1];
            return stands;
        }
    }
}
