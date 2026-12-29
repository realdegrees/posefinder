#nullable enable
using System;
using System.Numerics;

namespace Posefinder
{
    /// <summary>Limits of the offset between the simulated and the rendered root.</summary>
    [Serializable]
    public struct RootOffsetSettings
    {
        /// <summary>Time in seconds in which the offset is halved.</summary>
        public float HalfLife;
        /// <summary>Maximum horizontal offset in metres. 0 renders the character at the simulated root.</summary>
        public float MaxTranslation;
        /// <summary>Maximum rotational offset in degrees.</summary>
        public float MaxRotation;
        /// <summary>Maximum vertical offset in metres while a clip is played along a <see cref="WarpedPath"/>.</summary>
        public float MaxHeight;

        public RootOffsetSettings(float catchUp, float distance, float angle, float height = 0.25f)
        {
            HalfLife = catchUp;
            MaxTranslation = distance;
            MaxRotation = angle;
            MaxHeight = height;
        }

        /// <summary>No offset. The character is rendered at the simulated root.</summary>
        public static RootOffsetSettings None => default;
        /// <summary>Half-life 0.14 s, 0.45 m and 60 degrees.</summary>
        public static RootOffsetSettings Default => new RootOffsetSettings(0.14f, 0.45f, 60f);
    }

    /// <summary>
    /// Rendered root that follows the simulated root. The simulated root may start, stop and turn abruptly. The rendered root moves with the clip, reduces its
    /// offset to the simulated root exponentially and does not exceed the limits. The clip has to be warped to the velocity of the simulated root: the velocity of
    /// the rendered root includes the correction and would cause overshooting.
    /// </summary>
    public struct RootOffset
    {
        /// <summary>Half-life in seconds of the adaptation to the velocity of a new clip.</summary>
        const float Settle = 0.03f;

        RootPose _body, _speed;
        float _distance, _angle;
        bool _begun;

        public RootPose Body => _body;

        /// <param name="root">The simulated root.</param>
        /// <param name="clip">Root movement of the clip in this step, in the space of the rendered root.</param>
        public RootPose Step(RootPose root, RootPose clip, float dt, in RootOffsetSettings settings)
        {
            if (!_begun || dt <= 0f)
            {
                if (!_begun) _body = root;
                _begun = true;
                return _body;
            }
            // An increased limit applies immediately. A reduced limit is approached gradually to avoid discontinuities.
            float tighten = Share(dt, 0.05f), most = settings.MaxRotation * (MathF.PI / 180f);
            _distance = settings.MaxTranslation >= _distance ? settings.MaxTranslation : _distance + (settings.MaxTranslation - _distance) * tighten;
            _angle = most >= _angle ? most : _angle + (most - _angle) * tighten;

            float settle = Share(dt, Settle);
            _speed = new RootPose(Vector3.Lerp(_speed.Position, clip.Position / dt, settle), _speed.Yaw + (clip.Yaw / dt - _speed.Yaw) * settle);
            RootPose led = _body.Then(new RootPose(_speed.Position * dt, _speed.Yaw * dt));

            float share = Share(dt, settings.HalfLife);
            Vector3 off = (led.Position - root.Position) * (1f - share);
            off.Y = 0f;
            float far = Real.Sqrt(off.LengthSquared());
            if (far > _distance) off *= _distance / far;
            float turned = MathF.IEEERemainder(led.Yaw - root.Yaw, 2f * MathF.PI) * (1f - share);
            _body = new RootPose(root.Position + off, root.Yaw + Math.Clamp(turned, -_angle, _angle));
            return _body;
        }

        public void Reset() => this = default;

        static float Share(float dt, float half) => half > 1e-4f ? 1f - MathF.Exp(-0.6931472f * dt / half) : 1f;
    }
}
