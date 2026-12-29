#nullable enable
using System;
using UnityEngine;

namespace Posefinder.Unity
{
    /// <summary>Default input that extrapolates the trajectory from the movement of the transform. An <see cref="IMotionInput"/> that uses the player input provides
    /// changes of direction earlier.</summary>
    sealed class TransformInput : IMotionInput
    {
        /// <summary>Time constant in seconds of the velocity filter.</summary>
        const float Calm = 0.05f;

        readonly Transform _body;
        RootPose _last;
        /// <summary>Maximum extrapolated rotation in radians.</summary>
        const float MaxTurn = 2.1f;

        System.Numerics.Vector3 _velocity, _before;
        float _turning, _curving;
        bool _begun;

        public TransformInput(Transform body, MotionDatabase database, string excludedTags)
        {
            _body = body;
            string[] tags = Array.ConvertAll(excludedTags.Split(','), tag => tag.Trim());
            Filter = new TagFilter { None = database.Tags(Array.FindAll(tags, tag => tag.Length > 0)) };
        }

        public TagFilter Filter { get; }

        public void Look(float dt)
        {
            RootPose now = _body.ToRootPose();
            if (_begun && dt > 0f)
            {
                float share = 1f - Mathf.Exp(-dt / Calm);
                System.Numerics.Vector3 velocity = (now.Position - _last.Position) / dt;
                _velocity += (new System.Numerics.Vector3(velocity.X, 0f, velocity.Z) - _velocity) * share;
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

        public RootPose At(float time)
        {
            RootPose now = _body.ToRootPose();
            var flat = new System.Numerics.Vector2(_velocity.X, _velocity.Z);
            float turns = MathF.Abs(_curving) > 1e-3f ? MathF.Min(time, MaxTurn / MathF.Abs(_curving)) : time;
            System.Numerics.Vector2 way = Prediction.Turning(flat, flat, 0f, _curving, turns);
            if (time > turns)
            {
                float turned = _curving * turns, s = MathF.Sin(turned), c = MathF.Cos(turned);
                way += new System.Numerics.Vector2(flat.X * c + flat.Y * s, flat.Y * c - flat.X * s) * (time - turns);
            }
            return new RootPose(now.Position + new System.Numerics.Vector3(way.X, 0f, way.Y), now.Yaw + _turning * (MathF.Abs(_turning) > 1e-3f ? MathF.Min(time, MaxTurn / MathF.Abs(_turning)) : time));
        }
    }
}
