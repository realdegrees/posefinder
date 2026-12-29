#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Posefinder
{
    /// <summary>Target pose of the root at a frame of a clip. The path is warped toward it from <see cref="From"/> on, which allows warping to be restricted to the
    /// airborne part of a clip.</summary>
    public readonly struct WarpMark
    {
        public readonly int Frame;
        public readonly RootPose Pose;
        /// <summary>First frame that may be warped toward this mark. 0 starts at the previous mark.</summary>
        public readonly int From;

        public WarpMark(int frame, RootPose pose, int from = 0)
        {
            Frame = frame;
            From = from;
            Pose = pose;
        }
    }

    /// <summary>Root path of a clip, warped to pass through given poses. Between two marks the correction is distributed in proportion to the movement of the clip,
    /// so that stationary parts remain stationary. After the last mark the captured path continues.</summary>
    public sealed class WarpedPath
    {
        readonly RootPose[] _path;
        readonly WarpMark[] _marks;
        /// <summary>Progress toward the next mark per frame, horizontal and vertical.</summary>
        readonly float[] _along, _up;
        float _enter = 1f, _leave = 1f;
        int _last;

        public IReadOnlyList<WarpMark> Marks => _marks;

        /// <param name="path">Root path of the clip.</param>
        /// <param name="marks">Marks in ascending order of frames. The first one is the start pose.</param>
        public WarpedPath(RootPose[] path, IReadOnlyList<WarpMark> marks)
        {
            if (marks.Count == 0) throw new ArgumentException("At least one mark is required.", nameof(marks));
            _path = path;
            _marks = new WarpMark[marks.Count];
            for (int i = 0; i < _marks.Length; i++)
            {
                _marks[i] = marks[i];
                if (marks[i].Frame < 0 || marks[i].Frame >= path.Length || i > 0 && marks[i].Frame <= marks[i - 1].Frame)
                    throw new ArgumentException($"Mark {i} at frame {marks[i].Frame} is not in ascending order or is outside the clip.", nameof(marks));
            }
            _along = new float[path.Length];
            _up = new float[path.Length];
            for (int i = 0; i + 1 < _marks.Length; i++) Progress(FitsFrom(i + 1), _marks[i + 1].Frame);
            _last = path.Length - 1;
        }

        /// <summary>Frame at which warping toward a mark starts.</summary>
        int FitsFrom(int mark) => Math.Clamp(_marks[mark].From, _marks[mark - 1].Frame, _marks[mark].Frame - 1);

        /// <summary>Adjusts the playback rate at both ends to the speed of the character. The captured rate is reached when warping starts, and the exit speed after
        /// the last mark.</summary>
        /// <param name="frameRate">Frame rate of the clip.</param>
        /// <param name="enter">Speed before the clip in metres per second. The captured speed is used if it is 0 or less.</param>
        /// <param name="leave">Speed after the clip in metres per second.</param>
        /// <param name="last">Last frame that is played.</param>
        public void MeetSpeeds(float frameRate, float enter, float leave, int last)
        {
            _last = Math.Clamp(last, _marks[^1].Frame, _path.Length - 1);
            _enter = _marks.Length > 1 ? Share(enter, _marks[0].Frame, FitsFrom(1)) : 1f;
            _leave = Share(leave, _marks[^1].Frame, _last);

            float Share(float speed, int first, int end)
            {
                if (speed <= 0f || end <= first) return 1f;
                Vector3 way = AtFrame(end).Position - AtFrame(first).Position;
                float own = new Vector2(way.X, way.Z).Length() * frameRate / (end - first);
                return own < 0.5f ? 1f : Math.Clamp(speed / own, 0.6f, 1.25f);
            }
        }

        /// <summary>Playback rate at a frame while the clip drives the root.</summary>
        public float Rate(float frame)
        {
            int fits = _marks.Length > 1 ? FitsFrom(1) : _marks[0].Frame, lands = _marks[^1].Frame;
            if (frame < fits) return Between(_enter, 1f, (frame - _marks[0].Frame) / (fits - _marks[0].Frame));
            return frame > lands && _last > lands ? Between(1f, _leave, (frame - lands) / (_last - lands)) : 1f;

            static float Between(float a, float b, float t)
            {
                t = Math.Clamp(t, 0f, 1f);
                return a + (b - a) * t * t * (3f - 2f * t);
            }
        }

        void Progress(int first, int last)
        {
            float along = 0f, up = 0f;
            for (int frame = first + 1; frame <= last; frame++)
            {
                Vector3 step = _path[frame].Position - _path[frame - 1].Position;
                along += new Vector2(step.X, step.Z).Length();
                up += MathF.Abs(step.Y);
                _along[frame] = along;
                _up[frame] = up;
            }
            for (int frame = first; frame < last; frame++)
            {
                float time = (frame - first) / (float)(last - first);
                _along[frame] = frame == first ? 0f : along > 0.01f ? _along[frame] / along : time;
                _up[frame] = frame == first ? 0f : up > 0.01f ? _up[frame] / up : time;
            }
        }

        public RootPose At(float frame)
        {
            frame = Math.Clamp(frame, _marks[0].Frame, _path.Length - 1);
            int a = Math.Min((int)frame, _path.Length - 2);
            RootPose from = AtFrame(a), to = AtFrame(a + 1);
            float t = frame - a;
            return new RootPose(Vector3.Lerp(from.Position, to.Position, t),
                from.Yaw + MathF.IEEERemainder(to.Yaw - from.Yaw, 2f * MathF.PI) * t);
        }

        /// <summary>The frame that corresponds to the position of a root moved by the game. It never decreases. The playback rate is limited to the range 0.2 to 2,
        /// and is 1 where the clip does not move.</summary>
        /// <param name="from">The previous frame.</param>
        /// <param name="frames">Number of frames that would be advanced at the captured rate.</param>
        public float Follow(Vector3 body, float from, float frames)
        {
            float most = MathF.Min(from + frames * 2f, _path.Length - 1), frame = from;
            while (frame < most)
            {
                float next = MathF.Floor(frame) + 1f;
                Vector3 at = At(frame).Position, step = At(next).Position - at, off = body - at;
                float length = step.X * step.X + step.Z * step.Z;
                if (length < 1e-6f * (next - frame) * (next - frame))
                {
                    frame = MathF.Max(frame, from + frames);
                    break;
                }
                float share = (off.X * step.X + off.Z * step.Z) / length;
                if (share < 1f)
                {
                    frame += (next - frame) * MathF.Max(share, 0f);
                    break;
                }
                frame = next;
            }
            return MathF.Min(MathF.Max(frame, from + frames * 0.2f), most);
        }

        RootPose AtFrame(int frame)
        {
            int m = 0;
            while (m + 1 < _marks.Length && _marks[m + 1].Frame <= frame) m++;
            WarpMark mark = _marks[m];
            RootPose plain = mark.Pose.Then(_path[mark.Frame].To(_path[frame]));
            if (m + 1 == _marks.Length || frame == mark.Frame) return plain;
            WarpMark next = _marks[m + 1];
            if (frame <= FitsFrom(m + 1)) return plain;
            RootPose missed = mark.Pose.Then(_path[mark.Frame].To(_path[next.Frame]));
            Vector3 off = next.Pose.Position - missed.Position;
            float along = _along[frame];
            return new RootPose(plain.Position + new Vector3(off.X * along, off.Y * _up[frame], off.Z * along),
                plain.Yaw + MathF.IEEERemainder(next.Pose.Yaw - missed.Yaw, 2f * MathF.PI) * along);
        }
    }
}
