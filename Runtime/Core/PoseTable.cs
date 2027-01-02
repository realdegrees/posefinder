#nullable enable
using System;
using System.Collections.Generic;

namespace Posefinder
{
    /// <summary>Layout of a baked pose. Lengths are relative to the size of the source model, which retargets positions to the proportions of the
    /// character.</summary>
    public static class PoseLayout
    {
        /// <summary>Position of the body center relative to the root. 3 values.</summary>
        public const int BodyPosition = 0;
        /// <summary>Rotation of the body relative to the root, as a quaternion. 4 values.</summary>
        public const int BodyRotation = 3;
        /// <summary>Positions of the feet relative to the root. 3 values each, left first.</summary>
        public const int Feet = 7;
        /// <summary>Positions of the balls of the feet relative to the root. 3 values each, left first.</summary>
        public const int Balls = 13;
        /// <summary>Periodic part of the chest rotation in degrees: yaw to the right, backward pitch and roll with the right shoulder up. See <see
        /// cref="Swing"/>.</summary>
        public const int ChestSwing = 19;
        /// <summary>Periodic part of the body height.</summary>
        public const int Bob = 22;
        /// <summary>Yaw of the pelvis relative to the root in degrees.</summary>
        public const int PelvisTurn = 23;
        /// <summary>First of the muscle values, one per axis of rotation.</summary>
        public const int Joints = 24;
    }

    /// <summary>The baked poses of all frames, quantized to 16 bits per value.</summary>
    public sealed class PoseTable
    {
        /// <summary>Number of values per pose.</summary>
        public int Width { get; }
        public int FrameCount { get; }
        public ushort[] Values { get; }
        public float[] Min { get; }
        /// <summary>Quantization step per value.</summary>
        public float[] Step { get; }

        public PoseTable(int width, ushort[] values, float[] min, float[] step)
        {
            if (width <= PoseLayout.Joints || values.Length % width != 0 || min.Length != width || step.Length != width)
                throw new ArgumentException("The number of values is not a multiple of the pose width.");
            Width = width;
            FrameCount = values.Length / width;
            Values = values;
            Min = min;
            Step = step;
        }

        /// <param name="poses">One array per clip with its consecutive poses.</param>
        public static PoseTable Pack(int width, IReadOnlyList<float[]> poses)
        {
            var min = new float[width];
            var max = new float[width];
            Array.Fill(min, float.PositiveInfinity);
            Array.Fill(max, float.NegativeInfinity);
            int total = 0;
            foreach (float[] clip in poses)
            {
                if (clip.Length % width != 0) throw new ArgumentException("The number of values of a clip is not a multiple of the pose width.", nameof(poses));
                AlignRotations(clip, width);
                total += clip.Length;
                for (int i = 0; i < clip.Length; i++)
                {
                    int n = i % width;
                    if (clip[i] < min[n]) min[n] = clip[i];
                    if (clip[i] > max[n]) max[n] = clip[i];
                }
            }
            var step = new float[width];
            for (int n = 0; n < width; n++) step[n] = (max[n] - min[n]) / ushort.MaxValue;
            var values = new ushort[total];
            int at = 0;
            foreach (float[] clip in poses)
                for (int i = 0; i < clip.Length; i++, at++)
                {
                    int n = i % width;
                    values[at] = step[n] > 0f ? (ushort)MathF.Round((clip[i] - min[n]) / step[n]) : (ushort)0;
                }
            return new PoseTable(width, values, min, step);
        }

        // A quaternion and its negation describe the same rotation. Interpolation between frames requires matching signs.
        static void AlignRotations(float[] clip, int width)
        {
            for (int row = 0; row < clip.Length; row += width)
            {
                float dot = 0f;
                for (int i = 0; i < 4; i++)
                    dot += row == 0
                        ? i == 3 ? clip[PoseLayout.BodyRotation + 3] : 0f
                        : clip[row + PoseLayout.BodyRotation + i] * clip[row - width + PoseLayout.BodyRotation + i];
                if (dot >= 0f) continue;
                for (int i = 0; i < 4; i++) clip[row + PoseLayout.BodyRotation + i] *= -1f;
            }
        }
    }

    /// <summary>Unmanaged view of a <see cref="PoseTable"/> for jobs.</summary>
    public unsafe struct PoseView
    {
        public ushort* Values;
        public float* Min;
        public float* Step;
        public int Width;

        /// <summary>Interpolates between two frames. <paramref name="t"/> is 0 at the first and 1 at the second.</summary>
        public void Sample(int first, int second, float t, float* pose)
        {
            ushort* a = Values + (long)first * Width;
            ushort* b = Values + (long)second * Width;
            for (int i = 0; i < Width; i++) pose[i] = Min[i] + Step[i] * (a[i] + (b[i] - a[i]) * t);
            PoseMath.Normalize(pose + PoseLayout.BodyRotation);
        }

        /// <summary>One value of a frame.</summary>
        public float this[int frame, int value] => Min[value] + Step[value] * Values[(long)frame * Width + value];
    }

    /// <summary>Operations on quaternions stored as four consecutive floats x, y, z, w.</summary>
    public static unsafe class PoseMath
    {
        public static void Normalize(float* q)
        {
            float length = (float)Math.Sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]);
            if (length < 1e-9f)
            {
                q[0] = q[1] = q[2] = 0f;
                q[3] = 1f;
                return;
            }
            for (int i = 0; i < 4; i++) q[i] /= length;
        }

        /// <summary>Rotation from <paramref name="from"/> to <paramref name="to"/> as axis times angle in radians.</summary>
        public static void Turn(float* from, float* to, float* turn)
        {
            float x = to[3] * -from[0] + to[0] * from[3] + to[1] * -from[2] - to[2] * -from[1];
            float y = to[3] * -from[1] - to[0] * -from[2] + to[1] * from[3] + to[2] * -from[0];
            float z = to[3] * -from[2] + to[0] * -from[1] - to[1] * -from[0] + to[2] * from[3];
            float w = to[3] * from[3] + to[0] * from[0] + to[1] * from[1] + to[2] * from[2];
            if (w < 0f)
            {
                x = -x;
                y = -y;
                z = -z;
                w = -w;
            }
            float sine = (float)Math.Sqrt(x * x + y * y + z * z);
            float scale = sine < 1e-6f ? 2f : 2f * (float)Math.Atan2(sine, w) / sine;
            turn[0] = x * scale;
            turn[1] = y * scale;
            turn[2] = z * scale;
        }

        /// <summary>Rotates <paramref name="q"/> by <paramref name="scale"/> times a rotation given as axis times angle in radians.</summary>
        public static void Rotate(float* q, float* turn, float scale)
        {
            float x = turn[0] * scale, y = turn[1] * scale, z = turn[2] * scale;
            float angle = (float)Math.Sqrt(x * x + y * y + z * z);
            float s = angle < 1e-6f ? 0.5f : (float)Math.Sin(angle * 0.5f) / angle;
            float c = angle < 1e-6f ? 1f : (float)Math.Cos(angle * 0.5f);
            x *= s;
            y *= s;
            z *= s;
            float qx = q[0], qy = q[1], qz = q[2], qw = q[3];
            q[0] = c * qx + x * qw + y * qz - z * qy;
            q[1] = c * qy - x * qz + y * qw + z * qx;
            q[2] = c * qz + x * qy - y * qx + z * qw;
            q[3] = c * qw - x * qx - y * qy - z * qz;
            Normalize(q);
        }
    }
}
