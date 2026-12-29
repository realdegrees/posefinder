#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Posefinder
{
    public enum TraversalKind
    {
        /// <summary>The character lands behind the obstacle.</summary>
        Over,
        /// <summary>The character stays on top of the obstacle.</summary>
        Onto,
    }

    /// <summary>The hands of a character.</summary>
    [Flags]
    public enum Hands
    {
        None = 0,
        Left = 1,
        Right = 2,
        Both = Left | Right,
    }

    /// <summary>A traversal clip with the position of the captured obstacle and the contact times. Times are in seconds.</summary>
    [Serializable]
    public sealed class TraversalClip
    {
        /// <summary>Name of the clip in the database.</summary>
        public string clip = "";
        /// <summary>Distance from the start of the clip to the front of the obstacle, and height of the obstacle, in metres.</summary>
        public float distance, top;
        /// <summary>Times at which the last foot leaves the ground, a hand reaches the edge, the last hand leaves it, and a foot reaches the ground.</summary>
        public float takeoff, contact, release, landing;
        /// <summary>The hands that touch the obstacle.</summary>
        public Hands hands = Hands.Both;
    }

    /// <summary>A traversal move and the obstacles it is used for. Its clips are variants of the same move, for example with a different leading foot.</summary>
    [Serializable]
    public sealed class TraversalMove
    {
        public string name = "New Move";
        public bool enabled = true;
        public TraversalKind kind;
        /// <summary>Supported obstacle sizes in metres.</summary>
        public float minHeight = 0.3f, maxHeight = 1.5f, minDepth, maxDepth = 0.6f;
        /// <summary>Approach speed of the clips in metres per second. The move with the closest speed is selected.</summary>
        public float speed;
        public List<TraversalClip> clips = new List<TraversalClip>();

        /// <summary>Whether one of the clips only uses the given hands.</summary>
        public bool Supports(Hands free)
        {
            foreach (TraversalClip each in clips) if ((each.hands & ~free) == 0) return true;
            return false;
        }
    }

    /// <summary>An obstacle in world space.</summary>
    public readonly struct Obstacle
    {
        /// <summary>A point on the front of the obstacle at the height of the ground in front of it.</summary>
        public readonly Vector3 Front;
        /// <summary>Yaw of the direction perpendicular to the front, pointing into the obstacle, in radians.</summary>
        public readonly float Yaw;
        /// <summary>Height above the ground in front of the obstacle, and depth, in metres.</summary>
        public readonly float Height, Depth;

        public Obstacle(Vector3 front, float yaw, float height, float depth)
        {
            Front = front;
            Yaw = yaw;
            Height = height;
            Depth = depth;
        }
    }

    /// <summary>A traversal move fitted to an obstacle: the frames to play and the warped root path.</summary>
    public readonly struct TraversalPlan
    {
        public readonly TraversalMove Move;
        public readonly string Clip;
        public readonly int First, Last;
        public readonly WarpedPath Path;
        /// <summary>The hands that touch the obstacle.</summary>
        public readonly Hands Hands;

        public TraversalPlan(TraversalMove move, string clip, int first, int last, WarpedPath path, Hands hands)
        {
            Move = move;
            Clip = clip;
            First = first;
            Last = last;
            Path = path;
            Hands = hands;
        }
    }

    /// <summary>Selects the traversal move for an obstacle and warps its clip to it.</summary>
    public sealed class TraversalPlanner
    {
        /// <summary>Time in seconds that is played after the landing before the pose search continues.</summary>
        const float After = 0.3f, AfterOnto = 0.435f;
        /// <summary>Minimum time in seconds between takeoff and hand contact.</summary>
        const float Reaching = 0.17f;
        /// <summary>Minimum distance in metres between the back of the obstacle and the landing position.</summary>
        const float Clear = 0.35f;

        readonly MotionData _data;
        readonly List<TraversalMove> _moves = new List<TraversalMove>();
        readonly DeterministicSelector _choice;

        /// <exception cref="ArgumentException">A move refers to a clip that is not in the database, or its values are inconsistent.</exception>
        public TraversalPlanner(MotionData data, IReadOnlyList<TraversalMove> moves)
        {
            _data = data;
            var variants = new List<Variant>();
            foreach (TraversalMove move in moves)
            {
                if (!move.enabled || move.clips.Count == 0) continue;
                foreach (TraversalClip clip in move.clips)
                    if (Wrong(data.Database, move, clip) is { Length: > 0 } wrong) throw new ArgumentException($"{move.name}: {wrong}");
                _moves.Add(move);
                variants.Add(new Variant(move.name, new[] { Whole(move.minHeight), Whole(move.minDepth), 0 }, new[] { Whole(move.maxHeight), Whole(move.maxDepth), int.MaxValue },
                    new[] { Whole(move.clips[0].top), Whole(move.minDepth), Whole(move.speed) }));
            }
            _choice = new DeterministicSelector(variants, new[] { 1, 0, 1 });
        }

        /// <summary>Converts metres to integer millimetres. Unlimited depths are clamped to the range of an integer.</summary>
        static int Whole(float metres) => (int)Math.Round(Math.Clamp(metres, -1e6f, 1e6f) * 1000.0);

        /// <summary>Describes an inconsistency in the values of a clip. Empty if there is none.</summary>
        public static string Wrong(Database database, TraversalMove move, TraversalClip clip)
        {
            if (Find(database, clip.clip) is not { } range) return $"the database does not contain the clip {clip.clip}.";
            if (move.minHeight > move.maxHeight || move.minDepth > move.maxDepth) return "the minimum obstacle size exceeds the maximum.";
            if (clip.top <= 0f) return $"{clip.clip} has no obstacle height.";
            float length = (range.End - range.Start - 1) / range.FrameRate;
            if (clip.takeoff < 0f || clip.contact < clip.takeoff || clip.release < clip.contact || clip.release > length) return $"the contact times of {clip.clip} are not in ascending order.";
            if (move.kind == TraversalKind.Over && (clip.landing <= clip.contact || clip.landing > length)) return $"{clip.clip} has no landing time.";
            return "";
        }

        /// <summary>Selects the move for an obstacle, or null if none supports it. The selection uses integer arithmetic, so it is identical on all machines of a
        /// networked game.</summary>
        /// <param name="height">Height above the ground in front of the obstacle in metres.</param>
        /// <param name="free">The hands that can touch the obstacle. Moves that need another hand are not selected.</param>
        public TraversalMove? Pick(float height, float depth, float speed, Hands free = Hands.Both)
        {
            Span<int> measures = stackalloc int[] { Whole(height), Whole(depth), Whole(speed) };
            Span<bool> available = _moves.Count <= 256 ? stackalloc bool[_moves.Count] : new bool[_moves.Count];
            for (int i = 0; i < _moves.Count; i++) available[i] = _moves[i].Supports(free);
            int at = _choice.Pick(measures, available);
            return at < 0 ? null : _moves[at];
        }

        /// <summary>Fits a move to an obstacle. Selects the clip and the start frame that best match the current pose. The captured motion is unchanged during
        /// contacts and warped while the character is airborne.</summary>
        /// <param name="speed">Approach speed in metres per second.</param>
        /// <param name="leave">Exit speed in metres per second.</param>
        /// <param name="shown">Current frame in the database.</param>
        /// <param name="size">Size of the character relative to the source model.</param>
        /// <param name="free">The hands that can touch the obstacle.</param>
        public TraversalPlan Fit(TraversalMove move, RootPose body, Obstacle wall, float speed, float leave, int shown, float size, Hands free = Hands.Both)
        {
            Database database = _data.Database;
            var stands = new RootPose(body.Position, wall.Yaw);
            float away = stands.ToLocalPoint(wall.Front).Z, best = float.PositiveInfinity;
            TraversalClip climb = move.clips.Find(each => (each.hands & ~free) == 0) ?? throw new ArgumentException($"{move.name} has no clip for the free hands.", nameof(free));
            int start = 0;
            foreach (TraversalClip each in move.clips)
            {
                if ((each.hands & ~free) != 0) continue;
                ClipRange its = Find(database, each.clip)!.Value;
                float made = 1f - Shorter(its, each, speed, size);
                int until = Math.Max(1, Frame(its, each.contact) - (int)(0.07f * its.FrameRate));
                for (int from = 0; from < until; from++)
                {
                    float off = away + (Along(its, each, from) - Along(its, each, Frame(its, each.takeoff)) * made) * size;
                    if (from > 0 && MathF.Abs(off) > Clear) continue;
                    float cost = database.PoseDistance(shown, its.Start + from) + 20f * off * off;
                    if (cost < best) (best, climb, start) = (cost, each, from);
                }
            }

            ClipRange clip = Find(database, climb.clip)!.Value;
            float share = Shorter(clip, climb, speed, size);
            int last = clip.End - clip.Start - 1, leaves = Frame(clip, climb.takeoff), lets = Frame(clip, climb.release), lands = climb.landing > 0f ? Frame(clip, climb.landing) : -1;
            int holds = Math.Min(last, Math.Max(Frame(clip, climb.contact), Math.Max(leaves, start) + Math.Max(1, (int)(Reaching * clip.FrameRate))));
            RootPose Place(float past, float up) => new RootPose(stands.ToWorldPoint(new Vector3(0f, up, away + past)), wall.Yaw);
            float OnTop(int frame) => wall.Height + (Up(clip, frame) - climb.top) * size;
            float Past(int frame) => (Along(clip, climb, lets) + (Along(clip, climb, frame) - Along(clip, climb, lets)) * share) * size;

            var marks = new List<WarpMark> { new WarpMark(start, body), new WarpMark(holds, Place(Along(clip, climb, holds) * size, OnTop(holds)), leaves) };
            int end;
            if (move.kind == TraversalKind.Over)
            {
                lands = Math.Clamp(lands, Math.Min(holds + 1, last), last);
                if (lands > holds) marks.Add(new WarpMark(lands, Place(MathF.Max(Past(lands), wall.Depth + Clear), Up(clip, lands) * size), lets));
                end = lands + (int)MathF.Round(After * clip.FrameRate);
            }
            else
            {
                int from = Math.Max(lets, holds);
                if (lands > from + 2) marks.Add(new WarpMark(lands, Place(Past(lands), OnTop(lands)), from));
                int up = holds;
                while (up < last && Up(clip, up) < climb.top - 0.01f) up++;
                end = up + (int)MathF.Round(AfterOnto * clip.FrameRate);
            }
            end = Math.Min(last, end);
            var path = new RootPose[last + 1];
            for (int i = 0; i <= last; i++) path[i] = new RootPose(_data.Root[clip.Start + i].Position * size, _data.Root[clip.Start + i].Yaw);
            var fitted = new WarpedPath(path, marks);
            fitted.MeetSpeeds(clip.FrameRate, speed, leave, end);
            return new TraversalPlan(move, climb.clip, clip.Start + start, clip.Start + end, fitted, climb.hands);
        }

        /// <summary>Recommended distance to the obstacle at the start of a move in metres. Other distances are supported.</summary>
        public static float Reach(float speed) => 0.6f + 1f * Math.Clamp(speed / 4f, 0f, 1f);

        /// <summary>Speed of the character relative to the approach speed of the clip. The jump is shortened by this factor, so that a traversal is not faster than
        /// running.</summary>
        float Shorter(ClipRange clip, TraversalClip climb, float speed, float size)
        {
            int leaves = Frame(clip, climb.takeoff), half = leaves / 2;
            if (leaves - half < 2) return 1f;
            float own = (Along(clip, climb, leaves) - Along(clip, climb, half)) * size * clip.FrameRate / (leaves - half);
            return own > 1f ? Math.Clamp(speed / own, 0.65f, 1f) : 1f;
        }

        static int Frame(ClipRange clip, float time) => Math.Clamp((int)MathF.Round(time * clip.FrameRate), 0, clip.End - clip.Start - 1);

        /// <summary>Distance of the captured root behind the front of the obstacle.</summary>
        float Along(ClipRange clip, TraversalClip climb, int frame) => _data.Root[clip.Start].ToLocalPoint(_data.Root[clip.Start + frame].Position).Z - climb.distance;

        float Up(ClipRange clip, int frame) => _data.Root[clip.Start + frame].Position.Y - _data.Root[clip.Start].Position.Y;

        static ClipRange? Find(Database database, string name)
        {
            foreach (ClipRange clip in database.Clips)
                if (clip.Name == name) return clip;
            return null;
        }
    }
}
