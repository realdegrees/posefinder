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
        /// <summary>Number of frames within which the rate changes between two parts that follow each other without a gap.</summary>
        const float Ease = 3f;
        /// <summary>Playback rates and the frames at which they are reached. Between them the rate is eased.</summary>
        readonly List<(float frame, float rate)> _paces = new List<(float, float)>();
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

        /// <summary>Adjusts the playback rate to the speed of the character: at both ends the clip moves as fast as the character, and in between it is played as fast as
        /// the length of the warped path requires, see <see cref="PathPace"/>.</summary>
        /// <param name="frameRate">Frame rate of the clip.</param>
        /// <param name="enter">Speed before the clip in metres per second. The captured speed is used if it is 0 or less.</param>
        /// <param name="leave">Speed after the clip in metres per second.</param>
        /// <param name="last">Last frame that is played.</param>
        /// <param name="even">Plays all warped parts at one rate, which fits the whole path to the speeds at both ends.</param>
        public void MeetSpeeds(float frameRate, float enter, float leave, int last, in PathPaceSettings settings, bool even = false)
        {
            _last = Math.Clamp(last, _marks[^1].Frame, _path.Length - 1);
            _paces.Clear();
            int fits = _marks.Length > 1 ? FitsFrom(1) : _marks[0].Frame;
            _paces.Add((_marks[0].Frame, Share(enter, _marks[0].Frame, fits, in settings)));
            float one = even && _marks.Length > 2 ? RateBetween(0, _marks.Length - 1, frameRate, enter, leave, in settings) : 0f;
            for (int i = 1; i < _marks.Length; i++)
            {
                int from = FitsFrom(i), to = _marks[i].Frame;
                float rate = one > 0f ? one : RateBetween(i - 1, i, frameRate, enter, leave, in settings), ease = MathF.Min(Ease, (to - from) * 0.3f);
                // Where a part begins without a gap, its rate is reached within it.
                if (from + ease > _paces[^1].frame) _paces.Add((from > _paces[^1].frame + ease ? from : from + ease, rate));
                _paces.Add((_last > to + ease ? to : to - ease, rate));
            }
            if (_last > _paces[^1].frame) _paces.Add((_last, Share(leave, _marks[^1].Frame, _last, in settings)));

            float Share(float speed, int first, int end, in PathPaceSettings limits)
            {
                if (speed <= 0f || end <= first) return 1f;
                float own = Flat(AtFrame(end).Position - AtFrame(first).Position) * frameRate / (end - first);
                return own < 0.5f ? 1f : Math.Clamp(speed / own, limits.MinRate, limits.MaxRate);
            }
        }

        /// <summary>The rate that the warped path from one mark to another requires.</summary>
        float RateBetween(int first, int last, float frameRate, float enter, float leave, in PathPaceSettings settings)
        {
            int from = FitsFrom(first + 1), to = _marks[last].Frame;
            // The speeds at both ends are the captured ones, except where the character enters and leaves the clip.
            float before = first == 0 && enter > 0f ? enter : Captured(from, -1), after = last == _marks.Length - 1 && leave > 0f ? MathF.Min(Captured(to, 1), leave) : Captured(to, 1);
            float way = 0f, rise = 0f, fastest = 0f, character = MathF.Max(enter, leave);
            int moment = Math.Min((int)MathF.Max(1f, 0.1f * frameRate), to - from);
            for (int i = first + 1, at = from; i <= last; at = _marks[i++].Frame) way += Flat(AtFrame(_marks[i].Frame).Position - AtFrame(at).Position);
            for (int frame = from; frame < to; frame++) rise = MathF.Max(rise, (AtFrame(frame + 1).Position.Y - AtFrame(frame).Position.Y) * frameRate);
            for (int frame = from; frame + moment <= to; frame++) fastest = MathF.Max(fastest, Flat(AtFrame(frame + moment).Position - AtFrame(frame).Position) * frameRate / moment);
            return PathPace.Rate((to - from) / frameRate, way, before, after, rise, settings, character > 0f && fastest > 0f ? character / fastest : float.PositiveInfinity);

            float Captured(int frame, int way)
            {
                int other = Math.Clamp(frame + way * (int)MathF.Max(1f, 0.1f * frameRate), 0, _path.Length - 1);
                return other == frame ? 0f : Flat(_path[other].Position - _path[frame].Position) * frameRate / Math.Abs(other - frame);
            }
        }

        static float Flat(Vector3 way) => Real.Sqrt(way.X * way.X + way.Z * way.Z);

        /// <summary>Playback rate at a frame while the clip drives the root.</summary>
        public float Rate(float frame)
        {
            if (_paces.Count == 0) return 1f;
            if (frame <= _paces[0].frame) return _paces[0].rate;
            for (int i = 1; i < _paces.Count; i++)
            {
                (float to, float rate) = _paces[i];
                if (frame > to) continue;
                (float from, float before) = _paces[i - 1];
                float t = (frame - from) / (to - from);
                return before + (rate - before) * t * t * (3f - 2f * t);
            }
            return _paces[^1].rate;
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

        /// <summary>The pose <paramref name="frames"/> after a frame if the path continued at the speed it has there. It fills the rest of the step in which the clip ends.</summary>
        public RootPose Beyond(float frame, float frames)
        {
            RootPose end = At(frame);
            return new RootPose(end.Position + end.Position - At(frame - MathF.Max(0f, frames)).Position, end.Yaw);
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
