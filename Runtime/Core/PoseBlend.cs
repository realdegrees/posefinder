#nullable enable
using System;

namespace Posefinder
{
    /// <summary>
    /// Inertial blend between two clips, following the idea of "Dead Blending" by Daniel Holden: the last displayed pose is extrapolated with decaying velocity
    /// while the new clip is faded in. The new clip is not modified, so the blend does not overshoot, and one stored pose is sufficient for any number of
    /// consecutive transitions.
    /// </summary>
    public unsafe struct PoseBlend
    {
        /// <summary>Number of floats required for poses of <paramref name="width"/> values.</summary>
        public static int Memory(int width) => width * 4;

        /// <summary>Time in seconds in which the extrapolated velocity is halved.</summary>
        const float HalfLife = 0.05f;

        /// <summary>Last displayed pose and its velocity, and the extrapolated pose and velocity since the transition.</summary>
        float* _shown, _speed, _carried, _carriedSpeed;
        int _width;
        float _elapsed, _duration;
        /// <summary>Rotation from the extrapolated to the new pose in the last step.</summary>
        float _turnX, _turnY, _turnZ;
        bool _hasShown, _hasSpeed, _blending;

        public bool Blending => _blending;

        /// <param name="memory">Memory of the size returned by <see cref="Memory"/>. It has to remain valid while the blend is in use.</param>
        public PoseBlend(float* memory, int width)
        {
            this = default;
            _shown = memory;
            _speed = memory + width;
            _carried = memory + width * 2;
            _carriedSpeed = memory + width * 3;
            _width = width;
        }

        /// <summary>Returns a copy of the blend that uses other memory of the same size.</summary>
        public PoseBlend CopyTo(float* memory)
        {
            for (int i = 0; i < Memory(_width); i++) memory[i] = _shown[i];
            PoseBlend copy = this;
            copy._shown = memory;
            copy._speed = memory + _width;
            copy._carried = memory + _width * 2;
            copy._carriedSpeed = memory + _width * 3;
            return copy;
        }

        /// <summary>Starts a transition with the next step. It is complete after <paramref name="duration"/> seconds.</summary>
        public void Cut(float duration)
        {
            if (!_hasShown || duration <= 0f)
            {
                _blending = false;
                return;
            }
            for (int i = 0; i < _width; i++)
            {
                _carried[i] = _shown[i];
                _carriedSpeed[i] = _hasSpeed ? _speed[i] : 0f;
            }
            _turnX = _turnY = _turnZ = 0f;
            _elapsed = 0f;
            _duration = duration;
            _blending = true;
        }

        /// <summary>Discards the stored pose, for example after a teleport.</summary>
        public void Reset() => _hasShown = _hasSpeed = _blending = false;

        /// <summary>Replaces the pose of the clip with the blended pose.</summary>
        public void Step(float* pose, float dt)
        {
            if (_blending)
            {
                _elapsed += dt;
                float t = _elapsed / _duration;
                if (t >= 1f) _blending = false;
                else Mix(pose, dt, t * t * (3f - 2f * t));
            }
            Remember(pose, dt);
        }

        void Mix(float* pose, float dt, float share)
        {
            const float rate = 0.6931472f / HalfLife;
            float left = (float)Math.Exp(-rate * dt);
            float travelled = (1f - left) / rate;
            for (int i = 0; i < _width; i++)
            {
                if (IsRotation(i)) continue;
                _carried[i] += _carriedSpeed[i] * travelled;
                _carriedSpeed[i] *= left;
                pose[i] = _carried[i] + (pose[i] - _carried[i]) * share;
            }
            float* rotation = pose + PoseLayout.BodyRotation;
            float* carried = _carried + PoseLayout.BodyRotation;
            float* speed = _carriedSpeed + PoseLayout.BodyRotation;
            PoseMath.Rotate(carried, speed, travelled);
            for (int i = 0; i < 3; i++) speed[i] *= left;
            float* turn = stackalloc float[3];
            PoseMath.Turn(carried, rotation, turn);
            Continue(turn);
            for (int i = 0; i < 4; i++) rotation[i] = carried[i];
            PoseMath.Rotate(rotation, turn, share);
        }

        /// <summary>Keeps the direction of the rotation. If the new pose turns past half a turn during the transition, the shorter way round changes sides, and the body would jump to
        /// it.</summary>
        void Continue(float* turn)
        {
            float angle = (float)Math.Sqrt(turn[0] * turn[0] + turn[1] * turn[1] + turn[2] * turn[2]);
            if (turn[0] * _turnX + turn[1] * _turnY + turn[2] * _turnZ < 0f && angle > MathF.PI * 0.5f)
            {
                float other = 1f - 2f * MathF.PI / angle;
                for (int i = 0; i < 3; i++) turn[i] *= other;
            }
            (_turnX, _turnY, _turnZ) = (turn[0], turn[1], turn[2]);
        }

        void Remember(float* pose, float dt)
        {
            if (dt <= 0f && _hasShown) return;
            _hasSpeed = _hasShown && dt > 1e-6f;
            if (_hasSpeed)
            {
                for (int i = 0; i < _width; i++)
                    if (!IsRotation(i)) _speed[i] = (pose[i] - _shown[i]) / dt;
                float* turn = _speed + PoseLayout.BodyRotation;
                PoseMath.Turn(_shown + PoseLayout.BodyRotation, pose + PoseLayout.BodyRotation, turn);
                for (int i = 0; i < 3; i++) turn[i] /= dt;
            }
            for (int i = 0; i < _width; i++) _shown[i] = pose[i];
            _hasShown = true;
        }

        static bool IsRotation(int i) => i >= PoseLayout.BodyRotation && i < PoseLayout.BodyRotation + 4;
    }
}
