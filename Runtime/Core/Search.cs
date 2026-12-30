#nullable enable
using System;

namespace Posefinder
{
    /// <summary>Range of frames to search. The end is exclusive.</summary>
    public struct FrameRange
    {
        public int Start, End;

        public FrameRange(int start, int end)
        {
            Start = start;
            End = end;
        }
    }

    /// <summary>Condition on the tags of a frame.</summary>
    public struct TagFilter
    {
        /// <summary>The frame must have all of these tags.</summary>
        public ulong All;
        /// <summary>The frame must have at least one of these tags. 0 disables the condition.</summary>
        public ulong Any;
        /// <summary>The frame must have none of these tags.</summary>
        public ulong None;

        public readonly bool Allows(ulong tags) => (tags & All) == All && (tags & None) == 0 && (Any == 0 || (tags & Any) != 0);
        /// <summary>Whether every frame that meets the condition has one of the tags.</summary>
        public readonly bool Requires(ulong tags) => (All & tags) != 0 || Any != 0 && (Any & ~tags) == 0;
    }

    /// <summary>Unmanaged view of a <see cref="Database"/> for jobs. The creator is responsible for the lifetime of the memory.</summary>
    public unsafe struct DatabaseView
    {
        public float* Rows;
        public ulong* Tags;
        public float* SmallBoxes;
        public float* LargeBoxes;
        /// <summary>Per box the tags present on at least one frame, followed by the tags present on all frames.</summary>
        public ulong* SmallTags;
        public ulong* LargeTags;
        public int FrameCount;
        public int Stride;
    }

    public struct SearchRequest
    {
        public TagFilter Filter;
        /// <summary>The frame that is currently played, or -1. It is always a candidate, regardless of the filter and the ranges. Pass -1 if it must not be
        /// selected.</summary>
        public int Current;
        /// <summary>Cost by which another frame has to be lower than <see cref="Current"/> to be selected.</summary>
        public float ContinuingPoseBias;
        /// <summary>Start of a range of frames that are not selected. <see cref="SkipPast"/> is its exclusive end.</summary>
        public int SkipFrom, SkipPast;
    }

    public struct SearchResult
    {
        /// <summary>The selected frame, <see cref="SearchRequest.Current"/> to continue, or -1 if no frame passed the filter.</summary>
        public int Frame;
        public float Cost;
        /// <summary>Cost of continuing the current frame without the bias. Infinite if there is no current frame.</summary>
        public float CurrentCost;
        /// <summary>Number of compared frames. All others were rejected by their bounding box.</summary>
        public int Compared;
    }

    /// <summary>Nearest neighbor search over the feature vectors. Compatible with Burst.</summary>
    public static unsafe class Search
    {
        /// <summary>Finds the frame with the lowest cost. The first one is selected on a tie, so the result depends on the order of the ranges.</summary>
        public static SearchResult Find(in DatabaseView db, float* query, FrameRange* ranges, int rangeCount, in SearchRequest request)
        {
            var result = new SearchResult { Frame = -1, Cost = float.PositiveInfinity, CurrentCost = float.PositiveInfinity };
            float best = float.PositiveInfinity;
            if (request.Current >= 0)
            {
                result.CurrentCost = Distance(db.Rows + (long)request.Current * db.Stride, query, db.Stride);
                result.Frame = request.Current;
                result.Cost = result.CurrentCost;
                best = result.CurrentCost - request.ContinuingPoseBias;
                if (best <= 0f) return result;
            }

            TagFilter filter = request.Filter;
            filter.None |= Database.NoEntry;
            int stride = db.Stride;
            for (int r = 0; r < rangeCount; r++)
            {
                int frame = Math.Max(0, ranges[r].Start), end = Math.Min(db.FrameCount, ranges[r].End);
                while (frame < end)
                {
                    int large = frame / Database.LargeBox;
                    if (Without(db.LargeTags + large * 2, filter) || BoxDistance(db.LargeBoxes + (long)large * stride * 2, query, stride) >= best)
                    {
                        frame = (large + 1) * Database.LargeBox;
                        continue;
                    }
                    int largeEnd = Math.Min(end, (large + 1) * Database.LargeBox);
                    while (frame < largeEnd)
                    {
                        int small = frame / Database.SmallBox;
                        if (Without(db.SmallTags + small * 2, filter) || BoxDistance(db.SmallBoxes + (long)small * stride * 2, query, stride) >= best)
                        {
                            frame = (small + 1) * Database.SmallBox;
                            continue;
                        }
                        int smallEnd = Math.Min(largeEnd, (small + 1) * Database.SmallBox);
                        for (; frame < smallEnd; frame++)
                        {
                            if (!filter.Allows(db.Tags[frame])) continue;
                            if (frame >= request.SkipFrom && frame < request.SkipPast) continue;
                            result.Compared++;
                            float cost = Distance(db.Rows + (long)frame * stride, query, stride);
                            if (cost >= best) continue;
                            best = cost;
                            result.Frame = frame;
                            result.Cost = cost;
                        }
                    }
                }
            }
            return result;
        }

        /// <summary>Whether no frame of a box can pass the filter.</summary>
        static bool Without(ulong* box, in TagFilter filter)
            => (box[0] & filter.All) != filter.All || (box[1] & filter.None) != 0 || filter.Any != 0 && (box[0] & filter.Any) == 0;

        public static float Distance(float* a, float* b, int stride)
        {
            // Eight partial sums over advancing pointers. Burst vectorizes this form; other forms were measured to be two to four times slower.
            float s0 = 0f, s1 = 0f, s2 = 0f, s3 = 0f, s4 = 0f, s5 = 0f, s6 = 0f, s7 = 0f;
            for (float* end = a + stride; a < end; a += Schema.Lanes, b += Schema.Lanes)
            {
                float d0 = a[0] - b[0], d1 = a[1] - b[1], d2 = a[2] - b[2], d3 = a[3] - b[3];
                float d4 = a[4] - b[4], d5 = a[5] - b[5], d6 = a[6] - b[6], d7 = a[7] - b[7];
                s0 += d0 * d0;
                s1 += d1 * d1;
                s2 += d2 * d2;
                s3 += d3 * d3;
                s4 += d4 * d4;
                s5 += d5 * d5;
                s6 += d6 * d6;
                s7 += d7 * d7;
            }
            return s0 + s1 + s2 + s3 + s4 + s5 + s6 + s7;
        }

        /// <summary>Lower bound of the cost of all frames in a box.</summary>
        static float BoxDistance(float* box, float* query, int stride)
        {
            float* low = box, high = box + stride;
            float s0 = 0f, s1 = 0f, s2 = 0f, s3 = 0f, s4 = 0f, s5 = 0f, s6 = 0f, s7 = 0f;
            for (float* end = low + stride; low < end; low += Schema.Lanes, high += Schema.Lanes, query += Schema.Lanes)
            {
                float d0 = Outside(low[0], high[0], query[0]), d1 = Outside(low[1], high[1], query[1]);
                float d2 = Outside(low[2], high[2], query[2]), d3 = Outside(low[3], high[3], query[3]);
                float d4 = Outside(low[4], high[4], query[4]), d5 = Outside(low[5], high[5], query[5]);
                float d6 = Outside(low[6], high[6], query[6]), d7 = Outside(low[7], high[7], query[7]);
                s0 += d0 * d0;
                s1 += d1 * d1;
                s2 += d2 * d2;
                s3 += d3 * d3;
                s4 += d4 * d4;
                s5 += d5 * d5;
                s6 += d6 * d6;
                s7 += d7 * d7;
            }
            return s0 + s1 + s2 + s3 + s4 + s5 + s6 + s7;
        }

        // Distance of the query to the box per axis. Math.Min and Math.Max handle NaN and prevent vectorization.
        static float Outside(float low, float high, float query)
        {
            float below = low - query, above = query - high;
            return (below > 0f ? below : 0f) + (above > 0f ? above : 0f);
        }
    }

    public static class Explain
    {
        /// <summary>Cost of a frame per channel.</summary>
        public static void Costs(Database db, ReadOnlySpan<float> query, int frame, Span<float> perChannel)
        {
            for (int c = 0; c < db.Schema.Channels.Count; c++)
            {
                int offset = db.Schema.Offset(c);
                float sum = 0f;
                for (int i = offset; i < offset + db.Schema.Channels[c].Size; i++)
                {
                    float off = db.Rows[frame * db.Schema.Stride + i] - query[i];
                    sum += off * off;
                }
                perChannel[c] = sum;
            }
        }

        /// <summary>The best frame of each of the closest clips in ascending order of cost.</summary>
        /// <param name="frames">Receives the frames. Its length limits the number of results.</param>
        /// <returns>Number of frames written.</returns>
        public static int Candidates(Database db, ReadOnlySpan<float> query, in TagFilter filter, Span<int> frames, Span<float> costs)
        {
            int found = 0, stride = db.Schema.Stride;
            TagFilter allowed = filter;
            allowed.None |= Database.NoEntry;
            foreach (ClipRange clip in db.Clips)
            {
                int best = -1;
                float least = found < frames.Length ? float.PositiveInfinity : costs[found - 1];
                for (int frame = clip.Start; frame < clip.End; frame++)
                {
                    if (!allowed.Allows(db.Tags[frame])) continue;
                    float cost = 0f;
                    for (int i = 0; i < stride && cost < least; i++)
                    {
                        float off = db.Rows[frame * stride + i] - query[i];
                        cost += off * off;
                    }
                    if (cost >= least) continue;
                    least = cost;
                    best = frame;
                }
                if (best < 0) continue;
                int at = found;
                while (at > 0 && costs[at - 1] > least) at--;
                if (at >= frames.Length) continue;
                int last = Math.Min(found, frames.Length - 1);
                for (int i = last; i > at; i--)
                {
                    frames[i] = frames[i - 1];
                    costs[i] = costs[i - 1];
                }
                frames[at] = best;
                costs[at] = least;
                found = Math.Min(found + 1, frames.Length);
            }
            return found;
        }
    }
}
