#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Posefinder
{
    /// <summary>The steady speeds of the clips per movement direction. A query is made at the closest of them, and the steps are adapted to the actual speed
    /// afterwards. Speeds that belong together, for example walking forward and walking sideways, form a group.</summary>
    public sealed class ClipSpeeds
    {
        /// <summary>Number of movement directions that are distinguished.</summary>
        public const int Directions = 24;
        /// <summary>Maximum number of groups.</summary>
        public const int Groups = 6;
        /// <summary>Position of the first group in the tags of a frame.</summary>
        internal const int FirstBit = 57;
        /// <summary>Reserved tags that hold the group of a frame.</summary>
        internal const ulong GroupTags = ((1UL << Groups) - 1UL) << FirstBit;

        /// <summary>Speed in metres per second below which a character counts as standing.</summary>
        internal const float Still = 0.2f;
        /// <summary>Minimum duration in seconds of a speed to be taken into account, and its minimum share of all movement in the same direction.</summary>
        const float Enough = 0.5f, Share = 0.05f;
        /// <summary>Speeds closer than this ratio belong together.</summary>
        const float Apart = 1.2f;
        /// <summary>Maximum ratio between the slowest and the fastest speed of a group in one direction.</summary>
        const float Widest = 1.45f;
        /// <summary>Maximum ratio between the speeds of a group in neighbouring directions.</summary>
        const float Linked = 2f;
        /// <summary>Number of neighbouring directions from which a missing speed is taken.</summary>
        const int Reach = 3;

        readonly struct Steady
        {
            public readonly int Frame, Direction;
            public readonly float Speed;

            public Steady(int frame, int direction, float speed)
            {
                Frame = frame;
                Direction = direction;
                Speed = speed;
            }
        }

        static readonly float[] Times = { -0.4f, -0.2f, 0f, 0.2f, 0.4f, 0.7f, 1f };

        readonly MotionData _data;
        readonly List<Steady> _steady = new List<Steady>();
        readonly Dictionary<(ulong, ulong, ulong), Vector2[]> _tables = new Dictionary<(ulong, ulong, ulong), Vector2[]>();

        internal ClipSpeeds(MotionData data)
        {
            _data = data;
            ulong[] tags = data.Database.Tags;
            var moves = new List<Steady>();
            foreach (ClipRange clip in data.Database.Clips)
                for (int frame = clip.Start; frame < clip.End; frame++)
                    if (IsEven(clip, frame, out Vector2 velocity, out bool turns))
                    {
                        var each = new Steady(frame, DirectionOf(velocity), velocity.Length());
                        moves.Add(each);
                        if (!turns) _steady.Add(each);
                    }
            List<(float speed, int group)>[] found = Link(Cluster());
            var groups = new sbyte[tags.Length];
            for (int i = 0; i < groups.Length; i++) groups[i] = -1;
            foreach (Steady each in moves)
            {
                float least = float.PositiveInfinity;
                for (int away = 0; away <= Reach && float.IsPositiveInfinity(least); away++)
                    for (int side = -1; side <= 1; side += 2)
                        foreach ((float speed, int group) in found[(each.Direction + side * away + Directions) % Directions])
                        {
                            float off = MathF.Abs(MathF.Log(each.Speed / speed));
                            if (off >= least) continue;
                            least = off;
                            groups[each.Frame] = (sbyte)group;
                        }
            }
            foreach (ClipRange clip in data.Database.Clips) Spread(clip, groups);
            for (int i = 0; i < tags.Length; i++) tags[i] = tags[i] & ~GroupTags | (groups[i] < 0 ? 0UL : 1UL << (FirstBit + groups[i]));
            data.Database.MarkTags();
        }

        /// <summary>The slowest and the fastest speed of the clips of a group in a direction in metres per second, or 0 if there are none.</summary>
        /// <param name="filter">Only frames that pass it are taken into account.</param>
        /// <param name="direction">Movement direction relative to the character, from 0 for forward clockwise to <see cref="Directions"/> - 1.</param>
        public (float slowest, float fastest) At(in TagFilter filter, int direction, int group)
        {
            Vector2 its = Table(filter)[direction * Groups + group];
            return (its.X, its.Y);
        }

        public static int DirectionOf(Vector2 velocity)
            => ((int)MathF.Round(MathF.Atan2(velocity.X, velocity.Y) / (2f * MathF.PI) * Directions) + Directions) % Directions;

        /// <summary>Finds the group whose speed is closest to a velocity, measured as a ratio, among those that are used at this speed.</summary>
        /// <param name="velocity">Horizontal velocity in character space at the size of the source model.</param>
        /// <param name="current">The group in use, or -1. It is kept until another one is clearly closer.</param>
        /// <param name="runsFrom">See <see cref="MatcherSettings.RunsFrom"/>.</param>
        /// <param name="sprintsFrom">See <see cref="MatcherSettings.RunsFrom"/>.</param>
        /// <param name="speed">Speed of its clips in the direction of the velocity.</param>
        /// <returns>The group, or -1 if no clip moves steadily in this direction.</returns>
        public int Nearest(Vector2 velocity, in TagFilter filter, int current, float runsFrom, float sprintsFrom, out float speed)
        {
            Vector2[] table = Table(filter);
            int row = DirectionOf(velocity) * Groups, nearest = -1;
            float wanted = velocity.Length(), least = float.PositiveInfinity;
            speed = 0f;
            bool any = false;
            for (int group = 0; group < Groups; group++) any |= Used(group);
            for (int group = 0; group < Groups; group++)
            {
                if (table[row + group].X <= 0f || any && !Used(group)) continue;
                float its = Math.Clamp(wanted, table[row + group].X, table[row + group].Y);
                float off = MathF.Abs(MathF.Log(wanted / its)) - (group == current ? Margin : 0f);
                if (off >= least) continue;
                (least, nearest, speed) = (off, group, its);
            }
            return nearest;

            // The group in use is kept a little beyond the speeds that are set for it.
            bool Used(int group)
            {
                if (table[row + group].X <= 0f) return false;
                float beyond = group == current ? 1f + Margin * 0.5f : 1f;
                float from = group == 1 ? runsFrom : group == 2 ? sprintsFrom : 0f, to = group == 0 && runsFrom > 0f ? runsFrom : group < 2 ? sprintsFrom : 0f;
                return wanted * beyond >= from && (to <= 0f || wanted < to * beyond);
            }
        }

        /// <summary>Advantage of the group in use as a logarithm of the speed ratio.</summary>
        const float Margin = 0.1f;

        /// <summary>The filter without the frames that belong to other groups.</summary>
        internal static TagFilter Only(TagFilter filter, int group)
        {
            filter.None |= GroupTags & ~(1UL << (FirstBit + group));
            return filter;
        }

        Vector2[] Table(in TagFilter filter)
        {
            var key = (filter.All, filter.Any, filter.None);
            if (_tables.TryGetValue(key, out Vector2[]? table)) return table;
            if (_tables.Count >= 64) _tables.Clear();
            ulong[] tags = _data.Database.Tags;
            TagFilter allowed = filter;
            allowed.None &= ~Database.NoEntry;
            // The range of the middle 80 % is found by counting, in steps of 2 %.
            const int Steps = 256;
            const float Finest = 0.02f, Slowest = 0.25f;
            var counts = new int[Directions * Groups * Steps];
            var sums = new float[counts.Length];
            foreach (Steady each in _steady)
            {
                ulong its = tags[each.Frame];
                if (!allowed.Allows(its)) continue;
                for (int group = 0; group < Groups; group++)
                {
                    if ((its & 1UL << (FirstBit + group)) == 0) continue;
                    int step = (each.Direction * Groups + group) * Steps + Math.Clamp((int)(MathF.Log(each.Speed / Slowest) / Finest), 0, Steps - 1);
                    counts[step]++;
                    sums[step] += each.Speed;
                }
            }
            var own = new Vector2[Directions * Groups];
            for (int i = 0; i < own.Length; i++)
            {
                int all = 0;
                for (int k = 0; k < Steps; k++) all += counts[i * Steps + k];
                if (all >= Enough * Rate) own[i] = new Vector2(Beyond(i * Steps, all / 10), Beyond(i * Steps, all - 1 - all / 10));
            }

            float Beyond(int step, int frames)
            {
                while ((frames -= counts[step]) >= 0) step++;
                return sums[step] / counts[step];
            }

            table = (Vector2[])own.Clone();
            for (int i = 0; i < table.Length; i++)
            {
                int first = i / Groups * Groups;
                bool empty = true;
                for (int group = 0; group < Groups; group++) empty &= own[first + group].X <= 0f;
                // The steps can be rotated toward a neighbouring direction. Far ones are only used if there is nothing else.
                for (int away = 1; away <= (empty ? Reach : 1) && table[i].X <= 0f; away++)
                {
                    Vector2 right = own[(i + away * Groups) % own.Length], left = own[(i - away * Groups + own.Length) % own.Length];
                    table[i] = right.X > 0f && left.X > 0f ? (right + left) * 0.5f : right + left;
                }
            }
            _tables.Add(key, table);
            return table;
        }

        float Rate => _data.Database.Clips[0].FrameRate;

        /// <summary>Whether a clip moves at a constant velocity in character space around a frame.</summary>
        bool IsEven(in ClipRange clip, int frame, out Vector2 velocity, out bool turns)
        {
            velocity = _data.Velocity(frame, clip);
            turns = false;
            float speed = velocity.Length();
            if (speed < 0.3f) return false;
            RootPose now = _data.Root[frame];
            float turned = 0f, most = 0.08f * speed + 0.05f;
            float s = MathF.Sin(now.Yaw), c = MathF.Cos(now.Yaw);
            var ahead = new Vector2(velocity.X * c + velocity.Y * s, velocity.Y * c - velocity.X * s);
            int measured = 0;
            for (int i = 1; i < Times.Length; i++)
            {
                // Only the part of the window within the clip is measured.
                int from = frame + (int)MathF.Round(Times[i - 1] * clip.FrameRate), to = frame + (int)MathF.Round(Times[i] * clip.FrameRate);
                if (from < clip.Start || to >= clip.End || to == from) continue;
                Vector3 moved = _data.Root[to].Position - _data.Root[from].Position;
                Vector2 step = new Vector2(moved.X, moved.Z) * (clip.FrameRate / (to - from));
                if (MathF.Abs(step.Length() - speed) > most) return false;
                turned = MathF.Max(turned, MathF.Abs(MathF.IEEERemainder(_data.Root[to].Yaw - now.Yaw, 2f * MathF.PI)));
                turns |= (step - ahead).Length() > most;
                measured++;
            }
            turns |= turned > 0.1f;
            return measured > 1;
        }

        /// <summary>The distinct speeds of each direction in ascending order.</summary>
        List<float>[] Cluster()
        {
            var all = new List<float>[Directions];
            for (int d = 0; d < Directions; d++) all[d] = new List<float>();
            foreach (Steady each in _steady) all[each.Direction].Add(each.Speed);
            var found = new List<float>[Directions];
            for (int d = 0; d < Directions; d++)
            {
                found[d] = new List<float>();
                List<float> speeds = all[d];
                speeds.Sort();
                for (int first = 0, i = 1; i <= speeds.Count; i++)
                {
                    if (i < speeds.Count && speeds[i] < speeds[i - 1] * Apart) continue;
                    // A wide range without a gap is divided evenly.
                    int parts = Math.Max(1, (int)MathF.Ceiling(MathF.Log(speeds[i - 1] / speeds[first]) / MathF.Log(Widest)));
                    float share = MathF.Pow(speeds[i - 1] / speeds[first], 1f / parts), low = speeds[first];
                    for (int part = 0, from = first; part < parts; part++)
                    {
                        int past = from;
                        while (past < i && (part == parts - 1 || speeds[past] <= low * share)) past++;
                        if (past - from >= MathF.Max(Enough * Rate, Share * speeds.Count)) found[d].Add(speeds[(from + past) / 2]);
                        (from, low) = (past, low * share);
                    }
                    first = i;
                }
            }
            return found;
        }

        /// <summary>Assigns a group to every speed. Neighbouring directions share groups where their speeds are similar.</summary>
        static List<(float speed, int group)>[] Link(List<float>[] speeds)
        {
            var linked = new List<(float, int)>[Directions];
            for (int d = 0; d < Directions; d++) linked[d] = new List<(float, int)>();
            int start = 0, groups = 0;
            for (int d = 1; d < Directions; d++) if (speeds[d].Count > speeds[start].Count) start = d;
            foreach (float speed in speeds[start])
            {
                linked[start].Add((speed, Math.Min(groups, Groups - 1)));
                groups = Math.Min(groups + 1, Groups);
            }
            for (int side = 1; side >= -1; side -= 2)
            {
                var last = new List<(float speed, int group)>(linked[start]);
                for (int i = 1; i <= Directions / 2; i++)
                {
                    int d = (start + side * i + Directions) % Directions;
                    if (speeds[d].Count == 0 || linked[d].Count > 0) continue;
                    var pairs = new List<(float off, int from, int to)>();
                    for (int a = 0; a < last.Count; a++)
                        for (int b = 0; b < speeds[d].Count; b++) pairs.Add((MathF.Abs(MathF.Log(last[a].speed / speeds[d][b])), a, b));
                    pairs.Sort();
                    var taken = new int[speeds[d].Count];
                    for (int b = 0; b < taken.Length; b++) taken[b] = -1;
                    foreach ((float off, int a, int b) in pairs)
                    {
                        if (off > MathF.Log(Linked) || taken[b] >= 0) continue;
                        bool fits = true;
                        for (int c = 0; c < taken.Length; c++) if (taken[c] >= 0 && (c < b ? taken[c] >= a : taken[c] <= a)) fits = false;
                        if (fits) taken[b] = a;
                    }
                    for (int b = 0; b < taken.Length; b++)
                    {
                        int group = taken[b] >= 0 ? last[taken[b]].group : Math.Min(groups, Groups - 1);
                        if (taken[b] < 0) groups = Math.Min(groups + 1, Groups);
                        linked[d].Add((speeds[d][b], group));
                    }
                    // A group that is missing in this direction is still compared with the next one.
                    foreach ((float speed, int group) in linked[d])
                    {
                        last.RemoveAll(each => each.group == group);
                        last.Add((speed, group));
                    }
                    last.Sort();
                }
            }
            return linked;
        }

        /// <summary>Frames without a steady speed belong to the one they lead to, or to the one they come from if the character stops in between.</summary>
        void Spread(in ClipRange clip, sbyte[] groups)
        {
            int length = clip.End - clip.Start;
            var next = new sbyte[length];
            sbyte ahead = -1;
            bool stands = true;
            var stops = new bool[length];
            for (int i = length - 1; i >= 0; i--)
            {
                int frame = clip.Start + i;
                if (groups[frame] >= 0) (ahead, stands) = (groups[frame], false);
                else if (_data.Velocity(frame, clip).LengthSquared() < Still * Still) stands = true;
                (next[i], stops[i]) = (ahead, stands);
            }
            sbyte behind = -1;
            bool stood = true;
            for (int i = 0; i < length; i++)
            {
                int frame = clip.Start + i;
                if (groups[frame] >= 0)
                {
                    (behind, stood) = (groups[frame], false);
                    continue;
                }
                if (_data.Velocity(frame, clip).LengthSquared() < Still * Still) stood = true;
                groups[frame] = next[i] >= 0 && (!stops[i] || stood || behind < 0) ? next[i] : behind;
            }
        }
    }
}
