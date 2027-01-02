using System.Numerics;
using NUnit.Framework;

namespace Posefinder.Tests;

public class MatcherTests
{
    const float Dt = 1f / 60f;
    const ulong Stand = 1, Move = 2, Crouched = 4;

    /// <summary>Input whose velocity changes immediately.</summary>
    sealed class Runner : ITrajectory
    {
        public RootPose Body;
        public Vector2 Velocity;
        public float Turning;

        public RootPose At(float time)
            => new(Body.Position + new Vector3(Velocity.X, 0f, Velocity.Y) * time, Body.Yaw + Turning * time);
    }

    static MotionData Data(params (string name, float speed, float turn, float drift, ulong tags)[] clips)
    {
        var list = clips.Select(c => Made.Walk(c.name, c.speed, c.turn, c.drift, 121, tags: new[] { new TagRange(c.tags, 0, 120) })).ToList();
        Database db = DatabaseBuilder.Build(Made.Schema(trajectory: 4f), list);
        return new MotionData(db, list.SelectMany(c => c.Root).ToArray(), new byte[db.FrameCount],
            new[] { new MotionEvent(10, 7), new MotionEvent(20, 8) });
    }

    static MotionData Plain() => Data(("stand", 0f, 0f, 0f, Stand), ("walk", 1.5f, 0f, 0f, Move), ("run", 4f, 0f, 0f, Move),
        ("run right", 4f, 0f, MathF.PI / 2f, Move), ("run back", 4f, 0f, MathF.PI, Move), ("sneak", 1.5f, 0f, 0f, Crouched));

    static void Run(Matcher matcher, Runner runner, float seconds, TagFilter filter = default, List<int>? events = null)
    {
        for (float t = 0f; t < seconds; t += Dt)
        {
            matcher.Advance(Dt, 1f, events);
            runner.Body = runner.At(Dt);
            var row = new float[matcher.Data.Database.Schema.Stride];
            if (matcher.Prepare(runner.Body, runner, filter, row, out SearchRequest request))
                matcher.Apply(Made.Find(matcher.Data.Database, row, request));
        }
    }

    [TestCase(0f, 0f, "stand"), TestCase(0f, 4f, "run"), TestCase(4f, 0f, "run right"), TestCase(0f, -4f, "run back"), TestCase(0f, 1.6f, "walk")]
    public void Selected_clip_matches_the_movement(float x, float z, string expected)
    {
        var matcher = new Matcher(Plain());
        var runner = new Runner { Velocity = new Vector2(0f, 1f) };
        Run(matcher, runner, 0.5f, new TagFilter { None = Crouched });
        runner.Velocity = new Vector2(x, z);
        Run(matcher, runner, 1f, new TagFilter { None = Crouched });
        Assert.That(matcher.ClipRange.Name, Is.EqualTo(expected));
    }

    [Test]
    public void Held_clip_continues_until_it_is_released()
    {
        var matcher = new Matcher(Plain());
        var runner = new Runner();
        Run(matcher, runner, 0.5f);
        matcher.HoldsClip = true;
        int searches = matcher.Searches;
        Run(matcher, runner, 0.5f);
        Assert.That(matcher.Searches, Is.EqualTo(searches));
        runner.Velocity = new Vector2(0f, 4f);
        Run(matcher, runner, 0.5f);
        Assert.That(matcher.Searches, Is.GreaterThan(searches));
        matcher.HoldsClip = false;
        Run(matcher, runner, 0.5f);
        Assert.That(matcher.ClipRange.Name, Is.EqualTo("run"));
    }

    [Test]
    public void Turn_in_place_selects_a_clip_that_does_not_move()
    {
        var matcher = new Matcher(Data(("stand", 0f, 0f, 0f, Stand), ("turn", 0f, 1f, 0f, Stand), ("curve", 1.5f, 1f, 0f, Stand)));
        var runner = new Runner { Velocity = new Vector2(0f, 1.5f), Turning = 1f };
        Run(matcher, runner, 1f);
        Assert.That(matcher.ClipRange.Name, Is.EqualTo("curve"));
        Assert.That(matcher.TurnLeft(out _), Is.EqualTo(0f));
        matcher.TurnsInPlace = true;
        runner.Velocity = default;
        Run(matcher, runner, 0.2f);
        Assert.That(matcher.ClipRange.Name, Is.EqualTo("turn"));
        float left = matcher.TurnLeft(out float time);
        Assert.That(time, Is.EqualTo((matcher.ClipRange.End - 1 - matcher.Frame) / 30f).Within(1e-3f));
        Assert.That(left, Is.EqualTo(time).Within(0.05f));
        Assert.That(matcher.TurnIn(0.1f, 1f), Is.EqualTo(0.1f).Within(1e-3f));
    }

    [Test]
    public void Without_a_standing_clip_the_pose_is_held()
    {
        var matcher = new Matcher(Data(("walk", 1.5f, 0f, 0f, Move), ("run", 4f, 0f, 0f, Move)));
        var runner = new Runner { Velocity = new Vector2(0f, 1.5f) };
        Run(matcher, runner, 1f);
        Assert.That(matcher.IsHalted, Is.False);
        runner.Velocity = default;
        Run(matcher, runner, 0.3f);
        (float frame, int cuts) = (matcher.Frame, matcher.Cuts);
        Run(matcher, runner, 1f);
        Assert.That(matcher.IsHalted, Is.True);
        Assert.That((matcher.Frame, matcher.Cuts), Is.EqualTo((frame, cuts)));
        runner.Velocity = new Vector2(0f, 4f);
        Run(matcher, runner, 0.5f);
        Assert.That(matcher.IsHalted, Is.False);
        Assert.That(matcher.ClipRange.Name, Is.EqualTo("run"));
    }

    [Test]
    public void Standing_clips_that_are_never_selected_do_not_count()
    {
        var matcher = new Matcher(Data(("walk", 1.5f, 0f, 0f, Move), ("climb", 0f, 0f, 0f, Stand)));
        var runner = new Runner { Velocity = new Vector2(0f, 1.5f) };
        Run(matcher, runner, 1f, new TagFilter { None = Stand });
        runner.Velocity = default;
        Run(matcher, runner, 0.3f, new TagFilter { None = Stand });
        Assert.That(matcher.IsHalted, Is.True);
    }

    [Test]
    public void With_a_standing_clip_nothing_halts()
    {
        var matcher = new Matcher(Plain());
        var runner = new Runner { Velocity = new Vector2(0f, 1.5f) };
        Run(matcher, runner, 1f);
        runner.Velocity = default;
        float before = matcher.Frame;
        Run(matcher, runner, 0.5f);
        Assert.That(matcher.IsHalted, Is.False);
        Assert.That(matcher.ClipRange.Name, Is.EqualTo("stand"));
        Assert.That(matcher.Frame, Is.Not.EqualTo(before));
    }

    [Test]
    public void Clip_played_by_the_game_does_not_halt()
    {
        var matcher = new Matcher(Data(("walk", 1.5f, 0f, 0f, Move), ("wave", 1f, 0f, 0f, Crouched)));
        var runner = new Runner();
        Run(matcher, runner, 0.5f, new TagFilter { None = Crouched });
        Assert.That(matcher.IsHalted, Is.True);
        matcher.Play(121, 181);
        matcher.Advance(Dt, 1f);
        Assert.That(matcher.Frame, Is.EqualTo(121.5f).Within(0.01f));
    }

    [Test]
    public void Reversal_triggers_an_immediate_search()
    {
        var matcher = new Matcher(Plain()) { Settings = MatcherSettings.Default with { SearchInterval = 10f } };
        var runner = new Runner { Velocity = new Vector2(0f, 4f) };
        Run(matcher, runner, 1f);
        int before = matcher.Cuts;
        runner.Velocity = new Vector2(0f, -4f);
        Run(matcher, runner, Dt * 0.5f);
        Assert.That(matcher.Cuts, Is.EqualTo(before + 1));
    }

    [Test]
    public void The_query_moves_in_the_direction_of_the_character()
    {
        MotionData data = Data(("run", 4f, 0f, 0f, Move), ("run right", 4f, 0f, MathF.PI / 2f, Move));
        Schema schema = data.Database.Schema;
        float[] Ask(Vector2 velocity)
        {
            var matcher = new Matcher(data);
            var runner = new Runner { Velocity = new Vector2(0f, 4f) };
            Run(matcher, runner, 0.5f);
            matcher.RootVelocity = velocity;
            runner.Velocity = new Vector2(4f, 0f);
            Assert.That(matcher.Prepare(runner.Body, runner, default, new float[schema.Stride], out _), Is.True);
            return matcher.LastQuery;
        }
        float[] straight = Ask(new Vector2(0f, 4f)), turned = Ask(new Vector2(4f, 0f));
        Database db = data.Database;
        float Of(float[] row, int i) => db.Scale[i] > 0f ? row[i] / db.Scale[i] + db.Mean[i] : db.Mean[i];
        for (int c = 0; c < schema.Channels.Count; c++)
        {
            Channel channel = schema.Channels[c];
            if (channel.Kind != ChannelKind.BoneVelocity && channel.Kind != ChannelKind.RootVelocity) continue;
            int right = schema.Offset(c), ahead = right + channel.Size - 1;
            if (db.Scale[right] <= 0f || db.Scale[ahead] <= 0f) continue;
            Assert.That(Of(turned, right), Is.EqualTo(Of(straight, ahead)).Within(0.01f));
            Assert.That(Of(turned, ahead), Is.EqualTo(-Of(straight, right)).Within(0.01f));
        }
    }

    [Test]
    public void Constant_movement_does_not_switch_clips()
    {
        var matcher = new Matcher(Plain());
        var runner = new Runner { Velocity = new Vector2(0f, 4f) };
        Run(matcher, runner, 1f);
        int before = matcher.Cuts;
        Run(matcher, runner, 10f);
        Assert.That(matcher.Cuts - before, Is.LessThan(6), "only the end of the clip asks for a new one");
    }

    [Test]
    public void Filtered_clip_is_replaced_immediately()
    {
        var matcher = new Matcher(Plain());
        var runner = new Runner { Velocity = new Vector2(0f, 1.5f) };
        Run(matcher, runner, 1f, new TagFilter { Any = Move | Stand });
        Run(matcher, runner, Dt * 0.5f, new TagFilter { All = Crouched });
        Assert.That(matcher.ClipRange.Name, Is.EqualTo("sneak"));
    }

    [Test]
    public void Excluded_range_is_played_but_not_selected()
    {
        var clips = new[] { Made.Walk("run", 4f, frames: 121, tags: new[] { new TagRange(Move, 0, 120), new TagRange(Database.NoEntry, 40, 80) }),
            Made.Walk("other", 3.6f, frames: 121, tags: new[] { new TagRange(Move, 0, 120) }) };
        Database db = DatabaseBuilder.Build(Made.Schema(trajectory: 4f), clips);
        var matcher = new Matcher(new MotionData(db, clips.SelectMany(c => c.Root).ToArray(), new byte[db.FrameCount], Array.Empty<MotionEvent>()));
        var runner = new Runner { Velocity = new Vector2(0f, 4f) };
        Run(matcher, runner, 1f);
        matcher.Play(38, 39);
        Run(matcher, runner, 0.1f);
        int cuts = matcher.Cuts;
        Run(matcher, runner, 1f);
        Assert.That(matcher.ClipRange.Name, Is.EqualTo("run"));
        Assert.That(matcher.Cuts, Is.EqualTo(cuts));
    }

    [TestCase(1f, false), TestCase(0f, true)]
    public void Recent_frames_are_not_reselected(float seen, bool jumps)
    {
        // The character runs at a constant speed while the clip decelerates, so the start of the clip always has the lower cost.
        var root = new RootPose[91];
        var bones = new Vector3[91 * 3];
        Vector3 at = default;
        for (int i = 0; i < 91; i++)
        {
            root[i] = new RootPose(at, 0f);
            for (int b = 0; b < 3; b++) bones[i * 3 + b] = at + new Vector3(0.1f * (b - 1), b == 0 ? 0.9f : 0f, 0f);
            at.Z += (4f - i / 45f) / 30f;
        }
        var clips = new[] { new Clip("slowing", 30f, root, bones), Made.Walk("other", 0f, frames: 121) };
        Database db = DatabaseBuilder.Build(Made.Schema(trajectory: 4f), clips);
        var matcher = new Matcher(new MotionData(db, clips.SelectMany(c => c.Root).ToArray(), new byte[db.FrameCount], Array.Empty<MotionEvent>()))
            { Settings = MatcherSettings.Default with { ContinuingPoseBias = 0f, ReselectHistory = seen, JumpThreshold = 3f } };
        var runner = new Runner { Velocity = new Vector2(0f, 4f) };
        Run(matcher, runner, 0.4f);
        int cuts = matcher.Cuts;
        Run(matcher, runner, 0.6f);
        Assert.That(matcher.Cuts - cuts > 3, Is.EqualTo(jumps));
    }

    [Test]
    public void Search_resumes_after_a_played_clip()
    {
        var matcher = new Matcher(Plain());
        var runner = new Runner { Velocity = new Vector2(0f, 4f) };
        Run(matcher, runner, 0.5f, new TagFilter { All = Move });
        matcher.Play(5 * 121, 5 * 121 + 30);
        Run(matcher, runner, 0.9f, new TagFilter { All = Move });
        Assert.That(matcher.IsHeld, Is.True);
        Assert.That(matcher.ClipRange.Name, Is.EqualTo("sneak"));
        Run(matcher, runner, 0.2f, new TagFilter { All = Move });
        Assert.That(matcher.ClipRange.Name, Is.EqualTo("run"));
    }

    [Test]
    public void Events_are_reported_once()
    {
        var matcher = new Matcher(Plain());
        matcher.Play(5, 40);
        var events = new List<int>();
        for (int i = 0; i < 40; i++) matcher.Advance(Dt, 1f, events);
        Assert.That(events, Is.EqualTo(new[] { 7, 8 }));
    }

    [Test]
    public void Clips_can_be_exchanged_at_runtime()
    {
        MotionData first = Plain(), second = Data(("sneak a", 1.5f, 0f, 0f, 0), ("sneak b", 1.6f, 0.2f, 0f, 0));
        var matcher = new Matcher(first);
        var runner = new Runner { Velocity = new Vector2(0f, 1.5f) };
        Run(matcher, runner, 1.25f);
        float phase = (matcher.Frame - matcher.ClipRange.Start) % 30f;
        matcher.Use(second);
        Run(matcher, runner, Dt * 0.5f);
        float now = (matcher.Frame - matcher.ClipRange.Start) % 30f;
        Assert.That(MathF.Abs(MathF.IEEERemainder(now - phase, 30f)), Is.LessThan(3f), "the same foot is in front");
    }

    [Test]
    public void Candidates_are_sorted_by_cost()
    {
        Database db = Made.Mixed(Made.Schema());
        float[] query = Made.Row(db, 400);
        query[0] += 0.3f;
        var frames = new int[5];
        var costs = new float[5];
        int found = Explain.Candidates(db, query, default, frames, costs);
        Assert.That(found, Is.EqualTo(5));
        Assert.That(costs, Is.Ordered);
        Assert.That(frames[0], Is.EqualTo(Made.Find(db, query, new SearchRequest { Current = -1 }).Frame));
        Assert.That(frames.Select(db.ClipAt), Is.Unique);
        float Cost(int frame) => Enumerable.Range(0, db.Schema.Stride).Sum(i => MathF.Pow(db.Rows[frame * db.Schema.Stride + i] - query[i], 2f));
        float[] best = db.Clips.Select(clip => Enumerable.Range(clip.Start, clip.End - clip.Start).Where(frame => (db.Tags[frame] & Database.NoEntry) == 0)
            .Select(Cost).DefaultIfEmpty(float.PositiveInfinity).Min()).OrderBy(cost => cost).Take(5).ToArray();
        Assert.That(costs, Is.EqualTo(best).Within(1e-3f));
    }

    [TestCase(40f, 10f), TestCase(50.5f, 25f), TestCase(50f, 200f), TestCase(10f, -30f), TestCase(5f, -170f)]
    public void Movement_continues_over_the_end_of_a_loop(float from, float frames)
    {
        Clip clip = Made.Walk("curve", 3f, 1f, 0.3f, loops: true);
        var data = new MotionData(DatabaseBuilder.Build(Made.Schema(), new List<Clip> { clip }), clip.Root, new byte[clip.FrameCount], Array.Empty<MotionEvent>());
        RootPose way = data.Movement(data.Database.Clips[0], from, frames), expected = clip.RootAt(from).To(clip.RootAt(from + frames));
        Assert.That(Vector3.Distance(way.Position, expected.Position), Is.LessThan(2e-3f));
        Assert.That(MathF.IEEERemainder(way.Yaw - expected.Yaw, 2f * MathF.PI), Is.EqualTo(0f).Within(1e-3f));
    }

    [Test]
    public void Movement_stops_at_the_end_of_a_clip()
    {
        Clip clip = Made.Walk("walk", 3f);
        var data = new MotionData(DatabaseBuilder.Build(Made.Schema(), new List<Clip> { clip }), clip.Root, new byte[clip.FrameCount], Array.Empty<MotionEvent>());
        Assert.That(data.Movement(data.Database.Clips[0], 50f, 100f).Position.Z, Is.EqualTo(1f).Within(1e-3f));
        Assert.That(data.Movement(data.Database.Clips[0], 10f, -100f).Position.Z, Is.EqualTo(-1f).Within(1e-3f));
    }
}
