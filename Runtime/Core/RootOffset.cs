#nullable enable
using System;
using System.Numerics;

namespace Posefinder
{
    /// <summary>Position of the rendered root after a stop.</summary>
    public enum StopOffset
    {
        /// <summary>The last steps of the stop end at the simulated root.</summary>
        Settle,
        /// <summary>The rendered root may overshoot and keeps the offset until the next movement.</summary>
        Keep,
    }

    /// <summary>The rest of a clip that ends in a stand.</summary>
    public readonly struct StopWay
    {
        /// <summary>World position at which the simulated root will stand.</summary>
        public readonly Vector3 Goal;
        /// <summary>Remaining displacement of the clip in the space of the rendered root.</summary>
        public readonly Vector3 Rest;
        /// <summary>Length of the remaining path of the clip in metres. 0 if no stop is in progress.</summary>
        public readonly float Length;

        public StopWay(Vector3 goal, Vector3 rest, float length)
        {
            Goal = goal;
            Rest = rest;
            Length = length;
        }
    }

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
        /// <summary>Whether a stop ends at the simulated root or keeps the offset.</summary>
        public StopOffset AfterStop;
        /// <summary>Whether the translation is corrected as fast as <see cref="HalfLife"/> requires. Otherwise it is corrected at most at half the speed of the clip or the
        /// simulated root, so that planted feet do not slide.</summary>
        public bool UnlimitedCorrection;

        public RootOffsetSettings(float catchUp, float distance, float angle, float height = 0.25f)
        {
            HalfLife = catchUp;
            MaxTranslation = distance;
            MaxRotation = angle;
            MaxHeight = height;
            AfterStop = StopOffset.Settle;
            UnlimitedCorrection = false;
        }

        /// <summary>No offset. The character is rendered at the simulated root.</summary>
        public static RootOffsetSettings None => default;
        /// <summary>Half-life 0.14 s, 0.45 m and 60 degrees.</summary>
        public static RootOffsetSettings Default => new RootOffsetSettings(0.14f, 0.45f, 60f);
    }

    /// <summary>
    /// Rendered root that follows the simulated root. The simulated root may start, stop and turn abruptly. The rendered root moves with the clip, reduces its
    /// offset to the simulated root exponentially and does not exceed the limits. The clip has to be warped to the velocity of the simulated root: the velocity of
    /// the rendered root includes the correction and would cause overshooting. The translation is corrected at most at half the speed of the clip or the
    /// simulated root, whichever is faster. Planted feet therefore do not slide after a stop, and the remaining offset is kept until the next movement.
    /// </summary>
    public struct RootOffset
    {
        /// <summary>Half-life in seconds of the adaptation to the velocity of a new clip.</summary>
        const float Settle = 0.03f;
        /// <summary>Maximum speed of the translation correction, relative to the speed of the clip or the simulated root.</summary>
        const float Correction = 0.5f;
        /// <summary>Maximum displacement per metre of the clip with which a stop is shortened or extended. Below 1, so the body never moves against its clip.</summary>
        const float Fitting = 0.85f;
        /// <summary>Half-life in seconds with which the displacement of a stop starts.</summary>
        const float Onset = 0.02f;

        RootPose _body, _speed, _root;
        Vector3 _fit;
        float _distance, _angle;
        bool _begun;

        public RootPose Body => _body;

        /// <param name="root">The simulated root.</param>
        /// <param name="clip">Root movement of the clip in this step, in the space of the rendered root.</param>
        /// <param name="stop">The rest of the clip before this step if it ends in a stand, otherwise the default value.</param>
        public RootPose Step(RootPose root, RootPose clip, float dt, in RootOffsetSettings settings, in StopWay stop = default)
        {
            if (!_begun || dt <= 0f)
            {
                if (!_begun) _body = _root = root;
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
            Vector3 off = led.Position - root.Position, went = root.Position - _root.Position;
            off.Y = went.Y = 0f;
            _root = root;
            float far = Real.Sqrt(off.LengthSquared());
            float fastest = MathF.Max(Real.Sqrt(_speed.Position.X * _speed.Position.X + _speed.Position.Z * _speed.Position.Z) * dt, Real.Sqrt(went.LengthSquared()));
            bool settles = stop.Length > 0f && settings.AfterStop == StopOffset.Settle;
            Vector3 fit = default;
            if (settles)
            {
                // The correction is distributed over the remaining path, so it is complete when the clip stands and zero while it does
                fit = (stop.Goal - _body.Position - new RootPose(default, _body.Yaw).ToWorldDirection(stop.Rest)) / MathF.Max(stop.Length, 0.01f);
                fit.Y = 0f;
                float needs = Real.Sqrt(fit.LengthSquared());
                if (needs > Fitting) fit *= Fitting / needs;
            }
            _fit = Vector3.Lerp(_fit, fit, Share(dt, Onset));
            off += _fit * (Real.Sqrt(_speed.Position.X * _speed.Position.X + _speed.Position.Z * _speed.Position.Z) * dt);
            far = Real.Sqrt(off.LengthSquared());
            float left = MathF.Min(settles ? far : far - MathF.Min(far * share, settings.UnlimitedCorrection ? far : fastest * Correction), _distance);
            if (far > 0f) off *= left / far;
            float turned = Real.Turn(led.Yaw - root.Yaw) * (1f - share);
            _body = new RootPose(root.Position + off, root.Yaw + Math.Clamp(turned, -_angle, _angle));
            return _body;
        }

        /// <summary>Rotates the rendered root to a yaw in radians before a step, for games that turn the body themselves. The clip then moves it in this direction. The simulated
        /// root has to be passed with the same yaw.</summary>
        public void Turn(float yaw)
        {
            if (_begun) _body = new RootPose(_body.Position, yaw);
        }

        /// <summary>Renders the character at the simulated root while something else than a matched clip moves it. The rendered root keeps this velocity for the
        /// clip that follows.</summary>
        /// <param name="step">Movement of the simulated root in this step, in its own space.</param>
        public void Follow(RootPose root, RootPose step, float dt)
        {
            _body = _root = root;
            _fit = default;
            if (dt > 0f) _speed = new RootPose(step.Position / dt, step.Yaw / dt);
            _begun = true;
        }

        public void Reset()
        {
            _body = _speed = _root = default;
            _fit = default;
            _distance = _angle = 0f;
            _begun = false;
        }

        static float Share(float dt, float half) => half > 1e-4f ? 1f - MathF.Exp(-0.6931472f * dt / half) : 1f;
    }
}
