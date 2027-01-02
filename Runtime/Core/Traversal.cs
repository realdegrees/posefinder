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
        /// <summary>Clips with the same entry show the same motion, for example with the other foot leading, and do not count as a change from each other.
        /// Empty: the clip is a motion of its own.</summary>
        public string motion = "";
    }

    /// <summary>The last two traversal clips of a character, so that a motion is not repeated if another one fits about as well.</summary>
    public readonly struct TraversalHistory
    {
        public readonly string? Last, BeforeLast;

        public TraversalHistory(string? last, string? beforeLast)
        {
            Last = last;
            BeforeLast = beforeLast;
        }

        public TraversalHistory Then(string clip) => new TraversalHistory(clip, Last);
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
        /// <summary>Default cost of repeating the last motion.</summary>
        public const float Repetition = 16f;
        /// <summary>Distance in metres by which a clip may hang lower below the edge than an airborne character, and higher.</summary>
        const float MostLower = 0.03f, MostHigher = 0.1f;
        /// <summary>Share by which a clip is played faster or slower at most while another one is closer to the speed of the character.</summary>
        const float SpeedRange = 0.25f;
        /// <summary>Factor between two speeds that count as the same.</summary>
        const float Similar = 1.1f;
        /// <summary>Speed in metres per second of clips that start from a stand.</summary>
        const float Stands = 0.6f;

        readonly MotionData _data;
        readonly List<TraversalMove> _moves = new List<TraversalMove>();
        readonly DeterministicSelector _choice, _catches;

        /// <exception cref="ArgumentException">A move refers to a clip that is not in the database, or its values are inconsistent.</exception>
        public TraversalPlanner(MotionData data, IReadOnlyList<TraversalMove> moves)
        {
            _data = data;
            var variants = new List<Variant>();
            var catches = new List<Variant>();
            foreach (TraversalMove move in moves)
            {
                if (!move.enabled || move.clips.Count == 0) continue;
                foreach (TraversalClip clip in move.clips)
                    if (Wrong(data.Database, move, clip) is { Length: > 0 } wrong) throw new ArgumentException($"{move.name}: {wrong}");
                _moves.Add(move);
                variants.Add(new Variant(move.name, new[] { Whole(move.minHeight), Whole(move.minDepth), 0 }, new[] { Whole(move.maxHeight), Whole(move.maxDepth), int.MaxValue },
                    new[] { Whole(move.clips[0].top), Whole(move.minDepth), Whole(move.speed) }));
                ClipRange first = Find(data.Database, move.clips[0].clip)!.Value;
                float most = 0f;
                foreach (TraversalClip clip in move.clips) most = MathF.Max(most, clip.top);
                catches.Add(new Variant(move.name, new[] { 0, Whole(move.minDepth), 0 }, new[] { Whole(most + MostHigher), Whole(move.maxDepth), int.MaxValue },
                    new[] { Whole(move.clips[0].top - Up(first, Frame(first, move.clips[0].contact))), Whole(move.minDepth), Whole(move.speed) }));
            }
            _catches = new DeterministicSelector(catches, new[] { 1, 0, 1 });
            _choice = new DeterministicSelector(variants, new[] { 1, 0, 1 });
        }

        static string MotionOf(TraversalClip clip) => clip.motion.Length > 0 ? clip.motion : clip.clip;

        /// <summary>Number of the motion of a clip. 0 for none.</summary>
        int Motion(string? name)
        {
            if (name == null) return 0;
            string? motion = null;
            foreach (TraversalMove move in _moves)
                foreach (TraversalClip clip in move.clips)
                    if (clip.clip == name) motion ??= MotionOf(clip);
            int at = 0;
            foreach (TraversalMove move in _moves)
                foreach (TraversalClip clip in move.clips)
                {
                    at++;
                    if (MotionOf(clip) == motion) return at;
                }
            return 0;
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

        /// <summary>Whether a move over an edge supports the height of the ground behind it.</summary>
        static bool Lands(TraversalMove move, float height) => move.kind == TraversalKind.Onto || Whole(height) <= Whole(move.maxHeight);

        /// <summary>Selects the move with which an airborne character catches an edge, or null if none supports it. The height of the edge above the feet replaces the
        /// height of the obstacle, so a wall that is too high from the ground can be reached from another obstacle. The result is identical on all machines.</summary>
        /// <param name="above">Height of the edge above the feet in metres.</param>
        /// <param name="height">Height above the ground behind the obstacle in metres. Moves over the obstacle are only selected if they support it.</param>
        public TraversalMove? PickInAir(float above, float height, float depth, float speed, Hands free = Hands.Both)
        {
            Span<int> measures = stackalloc int[] { Whole(above), Whole(depth), Whole(speed) };
            Span<bool> available = _moves.Count <= 256 ? stackalloc bool[_moves.Count] : new bool[_moves.Count];
            for (int i = 0; i < _moves.Count; i++) available[i] = _moves[i].Supports(free) && Lands(_moves[i], height);
            int at = _catches.Pick(measures, available);
            return at < 0 ? null : _moves[at];
        }

        /// <summary>Selects the clip for an obstacle among all moves that support it and fits it to the obstacle. Returns false if no move supports the obstacle. The clip may belong to
        /// another move than the one of <see cref="Pick"/>: among the moves captured near the speed of the character, the pose decides. In the air a clip at the height of the
        /// character precedes one of its speed, and for a catch that ends on top the speed is not compared.
        /// See <see cref="Fit"/> for the parameters.</summary>
        public bool TryPlan(RootPose body, Obstacle wall, float speed, float leave, int shown, float size, out TraversalPlan plan, Hands free = Hands.Both, bool airborne = false,
            in TraversalHistory history = default, float repetition = Repetition, PathPaceSettings? pace = null)
        {
            plan = default;
            float above = wall.Front.Y + wall.Height - body.Position.Y;
            TraversalMove? picked = airborne ? PickInAir(above, wall.Height, wall.Depth, speed, free) : Pick(wall.Height, wall.Depth, speed, free);
            if (picked == null) return false;
            bool Serves(int at)
            {
                TraversalMove move = _moves[at];
                Span<int> measures = stackalloc int[] { Whole(airborne ? above : wall.Height), Whole(wall.Depth), Whole(speed) };
                return move.kind == picked.kind && (airborne ? _catches : _choice).Supports(at, measures) && (!airborne || Lands(move, wall.Height)) && move.Supports(free);
            }
            float slowest = float.MaxValue, fastest = Stands;
            for (int i = 0; i < _moves.Count; i++)
            {
                if (!Serves(i)) continue;
                slowest = MathF.Min(slowest, MathF.Max(_moves[i].speed, Stands));
                fastest = MathF.Max(fastest, _moves[i].speed);
            }
            // A clip from a stand accelerates the character itself
            var speeds = SpeedFit.Of(MathF.Max(speed, slowest), SpeedRange, !airborne || picked.kind == TraversalKind.Over);
            for (int i = 0; i < _moves.Count; i++) if (Serves(i)) speeds.Add(MathF.Max(_moves[i].speed, Stands));
            var moves = new List<TraversalMove>();
            for (int i = 0; i < _moves.Count; i++) if (Serves(i) && (airborne || speeds.Allows(MathF.Max(_moves[i].speed, Stands), Similar))) moves.Add(_moves[i]);
            // No clip covers a character faster than all of them, so the fastest one is accelerated as far as necessary
            PathPaceSettings limits = pace ?? PathPaceSettings.Default;
            float beyond = MathF.Max(1f, speed / (fastest * (1f + SpeedRange)));
            limits.MaxRate *= beyond;
            limits.MaxRise *= beyond;
            plan = Fit(moves, speeds, body, wall, speed, leave, shown, size, free, airborne, history, repetition, limits);
            return true;
        }

        /// <summary>Fits a move to an obstacle. Selects the clip and the start frame that best match the current pose and the movement before and after the
        /// obstacle. The captured motion is unchanged during contacts and warped while the character is airborne.</summary>
        /// <param name="speed">Approach speed in metres per second.</param>
        /// <param name="leave">Exit speed in metres per second.</param>
        /// <param name="shown">Current frame in the database.</param>
        /// <param name="size">Size of the character relative to the source model.</param>
        /// <param name="free">The hands that can touch the obstacle.</param>
        /// <param name="airborne">Whether the character is airborne. The clip then starts where it hangs as far below the edge as the character, so that the character
        /// does not move down after it has caught the edge.</param>
        /// <param name="history">The last traversal clips of the character.</param>
        /// <param name="repetition">Cost added to a clip that repeats the last motion, and half of it for the one before. Another motion is selected if its cost is
        /// higher by less than that.</param>
        /// <param name="pace">Limits of the playback rate, by default <see cref="PathPaceSettings.Default"/>.</param>
        public TraversalPlan Fit(TraversalMove move, RootPose body, Obstacle wall, float speed, float leave, int shown, float size, Hands free = Hands.Both, bool airborne = false, in TraversalHistory history = default,
            float repetition = Repetition, PathPaceSettings? pace = null)
            => Fit(new[] { move }, SpeedFit.Of(1f, 0f, false), body, wall, speed, leave, shown, size, free, airborne, history, repetition, pace);

        TraversalPlan Fit(IReadOnlyList<TraversalMove> moves, SpeedFit speeds, RootPose body, Obstacle wall, float speed, float leave, int shown, float size, Hands free, bool airborne,
            in TraversalHistory history, float repetition, PathPaceSettings? pace)
        {
            Database database = _data.Database;
            var stands = new RootPose(body.Position, wall.Yaw);
            float away = stands.ToLocalPoint(wall.Front).Z, above = wall.Front.Y + wall.Height - body.Position.Y;
            int last1 = Motion(history.Last), last2 = Motion(history.BeforeLast), counted = 0;
            var best = BestFrame.None();
            TraversalMove move = moves[0];
            TraversalClip? climb = null;
            foreach (TraversalMove its in moves)
                foreach (TraversalClip each in its.clips)
                {
                    counted++;
                    if ((each.hands & ~free) != 0) continue;
                    ClipRange range = Find(database, each.clip)!.Value;
                    int takeoff = Frame(range, each.takeoff);
                    float made = 1f - Shorter(range, each, speed, size);
                    float Lower(int frame) => (each.top - Up(range, frame)) * size - above;
                    float Farther(int frame) => (Along(range, each, takeoff) * made - Along(range, each, frame)) * size - away;
                    JoinFrames joins = default;
                    if (airborne)
                        for (int frame = Math.Max(takeoff, Frame(range, each.release)); frame >= takeoff && joins.AddCatch(frame, Lower(frame), MostLower, MostHigher); frame--) { }
                    else
                        for (int frame = 0; frame <= takeoff; frame++) joins.AddApproach(frame, Farther(frame), Clear);
                    int rank = (joins.Fits || !airborne ? 0 : 2) + (speeds.Allows(MathF.Max(its.speed, Stands), Similar) ? 0 : 1);
                    var own = BestFrame.None();
                    for (int frame = joins.First; frame <= joins.Last; frame++)
                    {
                        float off = airborne ? joins.Fits ? 0f : Lower(frame) : Farther(frame);
                        own.Add(rank, counted, frame, database.PoseDistance(shown, range.Start + frame) + database.PathDistance(range.Start + frame, speed / size, MathF.Max(leave, 0f) / size)
                            + (airborne ? 100f : 20f) * off * off);
                    }
                    best.Add(own.Rank, counted, own.Frame, own.Cost + BestFrame.Repetition(Motion(each.clip), last1, last2, repetition));
                    if (best.Clip == counted) (move, climb) = (its, each);
                }
            if (climb == null) throw new ArgumentException($"{move.name} has no clip for the free hands.", nameof(free));
            int start = best.Frame;

            ClipRange clip = Find(database, climb.clip)!.Value;
            float share = Shorter(clip, climb, speed, size);
            int last = clip.End - clip.Start - 1, leaves = Frame(clip, climb.takeoff), lets = Frame(clip, climb.release), lands = climb.landing > 0f ? Frame(clip, climb.landing) : -1;
            int holds = Math.Min(last, Math.Max(Frame(clip, climb.contact), Math.Max(leaves, start) + Math.Max(1, (int)(Reaching * clip.FrameRate))));
            RootPose Place(float past, float up)
            {
                Vector3 at = stands.ToWorldPoint(new Vector3(0f, 0f, away + past));
                return new RootPose(new Vector3(at.X, wall.Front.Y + up, at.Z), wall.Yaw);
            }
            float OnTop(int frame) => wall.Height + (Up(clip, frame) - climb.top) * size;
            float Past(int frame) => (Along(clip, climb, lets) + (Along(clip, climb, frame) - Along(clip, climb, lets)) * share) * size;

            var marks = new List<WarpMark> { new WarpMark(start, body), new WarpMark(holds, Place(Along(clip, climb, holds) * size, OnTop(holds)), leaves) };
            int end;
            if (move.kind == TraversalKind.Over)
            {
                lands = Math.Clamp(lands, Math.Min(holds + 1, last), last);
                if (lands > holds) marks.Add(new WarpMark(lands, Place(MathF.Max(Past(lands), wall.Depth + Clear), Up(clip, lands) * size), Math.Max(lets, holds)));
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
            fitted.MeetSpeeds(clip.FrameRate, speed, leave, end, pace ?? PathPaceSettings.Default, move.kind == TraversalKind.Over);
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
