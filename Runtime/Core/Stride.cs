#nullable enable
using System;
using System.Numerics;

namespace Posefinder
{
    [Serializable]
    public struct StrideWarpSettings
    {
        /// <summary>Share by which a clip is sped up or slowed down at most before the length of its steps changes as well.</summary>
        public float Range;
        /// <summary>Range of the stride scale. If the desired speed exceeds it, the playback rate changes further, so the steps match every speed.</summary>
        public float MinStrideScale, MaxStrideScale;
        /// <summary>Maximum rotation of the legs toward the movement direction in degrees.</summary>
        public float Turn;
        /// <summary>Speed of the character in metres per second below which the steps are not adapted. At least 0.1.</summary>
        public float MinSpeed;

        public static StrideWarpSettings Default => new StrideWarpSettings
        {
            Range = 0.1f, MinStrideScale = 0.6f, MaxStrideScale = 1.35f, Turn = 40f, MinSpeed = 0.1f,
        };
    }

    /// <summary>Stride and orientation warping: adapts the steps of a clip to the velocity of the character.</summary>
    public readonly struct Stride
    {
        /// <summary>Speed of the clip in metres per second below which no warping is applied.</summary>
        const float Still = 0.3f;
        /// <summary>Speed of the character in metres per second below which it counts as standing.</summary>
        const float Standing = 0.1f;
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
        /// <param name="pace">Speed of the selected clips relative to the desired speed, see <see cref="Matcher.Pace"/>. Only if the desired speed itself
        /// exceeds what the clips cover does the playback rate leave its range.</param>
        public static Stride Fit(Vector2 clip, Vector2 body, in StrideWarpSettings settings, float pace = 1f)
        {
            float clipSpeed = clip.Length(), speed = body.Length();
            if (clipSpeed < Still || speed < MathF.Max(settings.MinSpeed, Standing)) return None;
            float angle = Real.Turn(MathF.Atan2(body.X, body.Y) - MathF.Atan2(clip.X, clip.Y));
            float most = settings.Turn * MathF.PI / 180f;
            // If the angle exceeds twice the limit, the clip moves in a different direction, and a partial correction would only distort the legs.
            float turn = MathF.Abs(angle) > 2f * most ? 0f : Math.Clamp(angle, -most, most);
            float ratio = speed / clipSpeed;
            float least = 1f / (1f + settings.Range), greatest = 1f + settings.Range;
            float length = Math.Clamp(ratio / Math.Clamp(ratio, least, greatest), settings.MinStrideScale, settings.MaxStrideScale);
            // A clip that is slow for a moment, as in a turn, keeps to its range. Otherwise it would skip through the turn.
            float desired = 1f / MathF.Max(pace, 0.01f), beyond = desired / Math.Clamp(desired, least * settings.MinStrideScale, greatest * settings.MaxStrideScale);
            float playback = Math.Clamp(ratio / length, least * MathF.Min(beyond, 1f), greatest * MathF.Max(beyond, 1f));
            return new Stride(playback, length, turn);
        }

        /// <summary>Interpolates toward <paramref name="next"/> to avoid discontinuities at transitions.</summary>
        public Stride Ease(Stride next, float share) => new Stride(next.Playback, Length + (next.Length - Length) * share,
            Turn + (next.Turn - Turn) * share);

        /// <summary>The same speed with steps of another length: shorter steps are faster ones.</summary>
        public Stride Scaled(float steps) => new Stride(Playback / steps, Length * steps, Turn);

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
}
