using System.Numerics;
using NUnit.Framework;

namespace Posefinder.Tests;

public class TraversalTests
{
    /// <summary>A run that rises over an obstacle of 1 m at 3 m.</summary>
    static Clip Vault(string name)
    {
        Clip run = Made.Walk(name, 4f, frames: 61);
        for (int i = 0; i < 61; i++)
        {
            float up = MathF.Max(0f, 1f - MathF.Abs(i - 24) / 6f);
            run.Root[i] = new RootPose(run.Root[i].Position + new Vector3(0f, up, 0f), 0f);
        }
        return run;
    }

    static TraversalClip Of(string name, Hands hands) => new() { clip = name, distance = 3f, top = 1f, takeoff = 0.55f, contact = 0.75f, release = 0.9f, landing = 1.05f, hands = hands };

    static TraversalPlanner Planner(out MotionData data)
    {
        var clips = new List<Clip> { Vault("left"), Vault("right"), Vault("both") };
        Database database = DatabaseBuilder.Build(Made.Schema(), clips);
        data = new MotionData(database, clips.SelectMany(each => each.Root).ToArray(), new byte[database.FrameCount], Array.Empty<MotionEvent>());
        return new TraversalPlanner(data, new[]
        {
            new TraversalMove { name = "one hand", minHeight = 0.3f, maxHeight = 1.5f, minDepth = 0f, maxDepth = 0.6f, speed = 4f, clips = { Of("left", Hands.Left), Of("right", Hands.Right) } },
            new TraversalMove { name = "high", kind = TraversalKind.Onto, minHeight = 1.5f, maxHeight = 2.8f, minDepth = 0f, maxDepth = 1000f, speed = 4f, clips = { Of("both", Hands.Both) } },
        });
    }

    [TestCase(1f, Hands.Both, "one hand"), TestCase(1f, Hands.Left, "one hand"), TestCase(1f, Hands.None, ""), TestCase(2f, Hands.Both, "high"), TestCase(2f, Hands.Right, "")]
    public void Moves_are_filtered_by_free_hands(float height, Hands free, string expected)
        => Assert.That(Planner(out _).Pick(height, 0.3f, 4f, free)?.name ?? "", Is.EqualTo(expected));

    [TestCase(Hands.Left, "left"), TestCase(Hands.Right, "right")]
    public void Clip_is_selected_by_free_hand(Hands free, string expected)
    {
        TraversalPlanner planner = Planner(out _);
        TraversalMove move = planner.Pick(1f, 0.3f, 4f, free)!;
        TraversalPlan plan = planner.Fit(move, default, new Obstacle(new Vector3(0f, 0f, 1.6f), 0f, 1f, 0.3f), 4f, 4f, 0, 1f, free);
        Assert.That(plan.Clip, Is.EqualTo(expected));
        Assert.That(plan.Hands, Is.EqualTo(free));
    }

    [TestCase(0.7f, 0.3f), TestCase(1f, 0.1f), TestCase(1.4f, 0.6f)]
    public void Path_clears_the_obstacle(float height, float depth)
    {
        TraversalPlanner planner = Planner(out MotionData data);
        var wall = new Obstacle(new Vector3(0f, 0f, 1.6f), 0f, height, depth);
        TraversalPlan plan = planner.Fit(planner.Pick(height, depth, 4f)!, default, wall, 4f, 4f, 0, 1f);
        int start = data.Database.Clips[data.Database.ClipAt(plan.First)].Start;
        RootPose hold = plan.Path.At(MathF.Round(0.75f * 30f)), end = plan.Path.At(plan.Last - start);
        Assert.That(hold.Position.Y - data.Root[start + (int)MathF.Round(0.75f * 30f)].Position.Y, Is.EqualTo(height - 1f).Within(0.02f));
        Assert.That(end.Position.Z, Is.GreaterThan(1.6f + depth));
        Assert.That(end.Position.Y, Is.EqualTo(0f).Within(0.02f));
    }

    [Test]
    public void Motion_is_not_repeated_if_another_one_fits()
        => Assert.That(Played(Planner(out _), TraversalPlanner.Repetition), Is.EqualTo(new[] { "left", "right", "left", "right" }));

    [Test]
    public void Without_a_repetition_cost_the_best_clip_is_repeated()
        => Assert.That(Played(Planner(out _), 0f), Is.EqualTo(new[] { "left", "left", "left", "left" }));

    [Test]
    public void Clips_of_the_same_motion_do_not_alternate()
    {
        TraversalPlanner planner = Planner(out _);
        foreach (TraversalClip clip in planner.Pick(1f, 0.3f, 4f)!.clips) clip.motion = "vault";
        Assert.That(Played(planner, TraversalPlanner.Repetition), Is.EqualTo(new[] { "left", "left", "left", "left" }));
    }

    static string[] Played(TraversalPlanner planner, float repetition)
    {
        var wall = new Obstacle(new Vector3(0f, 0f, 1.6f), 0f, 1f, 0.3f);
        var history = new TraversalHistory();
        var names = new string[4];
        for (int i = 0; i < names.Length; i++)
        {
            names[i] = planner.Fit(planner.Pick(1f, 0.3f, 4f)!, default, wall, 4f, 4f, 0, 1f, history: history, repetition: repetition).Clip;
            history = history.Then(names[i]);
        }
        return names;
    }

    [Test]
    public void Clip_with_the_closer_movement_is_selected()
    {
        // Same poses, but one clip stops behind the obstacle and the other continues.
        Clip runs = Vault("runs"), stops = Vault("stops");
        for (int i = 32; i < 61; i++) stops.Root[i] = new RootPose(stops.Root[31].Position, 0f);
        var clips = new List<Clip> { runs, stops };
        Database database = DatabaseBuilder.Build(Made.Schema(), clips);
        var data = new MotionData(database, clips.SelectMany(each => each.Root).ToArray(), new byte[database.FrameCount], Array.Empty<MotionEvent>());
        int at = 30;
        Assert.That(database.PathDistance(at, 4f, 4f), Is.LessThan(database.PathDistance(database.Clips[1].Start + at, 4f, 4f)));
        Assert.That(database.PathDistance(at, 4f, 0f), Is.GreaterThan(database.PathDistance(at, 4f, 4f)));
        Assert.That(data.Database.Clips.Count, Is.EqualTo(2));
    }

    [TestCase(0.35f), TestCase(0.6f), TestCase(0.95f), TestCase(1.05f)]
    public void Edge_caught_in_the_air_does_not_move_the_character_down(float above)
    {
        TraversalPlanner planner = Planner(out MotionData data);
        // 2.4 m above the ground, which is too high for the first move and reached from another obstacle
        var body = new RootPose(new Vector3(0f, 2.4f - above, 0f), 0f);
        var wall = new Obstacle(new Vector3(0f, 0f, 0.5f), 0f, 2.4f, 2f);
        TraversalMove move = planner.PickInAir(above, 2.4f, 2f, 3f)!;
        Assert.That(move.kind, Is.EqualTo(TraversalKind.Onto));
        TraversalPlan plan = planner.Fit(move, body, wall, 3f, 3f, 0, 1f, airborne: true);
        ClipRange clip = data.Database.Clips[data.Database.ClipAt(plan.First)];
        Assert.That(plan.First - clip.Start, Is.InRange((int)(0.55f * clip.FrameRate), (int)MathF.Ceiling(0.9f * clip.FrameRate)));
        Assert.That(plan.Path.At(plan.First - clip.Start).Position.Y, Is.EqualTo(body.Position.Y).Within(0.001f));
        float highest = body.Position.Y;
        for (int frame = plan.First - clip.Start; frame <= 24; frame++)
        {
            float y = plan.Path.At(frame).Position.Y;
            Assert.That(y, Is.GreaterThan(highest - 0.04f));
            highest = MathF.Max(highest, y);
        }
    }

    [TestCase(1f, 1.2f, "one hand"), TestCase(1f, 2.4f, ""), TestCase(1.5f, 1.5f, "")]
    public void Moves_over_an_edge_in_the_air_need_a_supported_drop(float above, float height, string expected)
        => Assert.That(Planner(out _).PickInAir(above, height, 0.3f, 4f, Hands.Left)?.name ?? "", Is.EqualTo(expected));

    /// <summary>Moves of the same size at several speeds, each with one clip.</summary>
    static TraversalPlanner Speeds(params (string name, float speed, TraversalKind kind)[] moves)
    {
        var clips = moves.Select(each => Vault(each.name)).ToList();
        Database database = DatabaseBuilder.Build(Made.Schema(), clips);
        var data = new MotionData(database, clips.SelectMany(each => each.Root).ToArray(), new byte[database.FrameCount], Array.Empty<MotionEvent>());
        return new TraversalPlanner(data, moves.Select(each => new TraversalMove { name = each.name, kind = each.kind, speed = each.speed, clips = { Of(each.name, Hands.Both) } }).ToArray());
    }

    static string Planned(TraversalPlanner planner, float speed, TraversalHistory history = default)
    {
        Assert.That(planner.TryPlan(default, new Obstacle(new Vector3(0f, 0f, 1.6f), 0f, 1f, 0.3f), speed, speed, 0, 1f, out TraversalPlan plan, history: history), Is.True);
        Assert.That(plan.Move.clips[0].clip, Is.EqualTo(plan.Clip));
        return plan.Clip;
    }

    [TestCase(4f, "walk"), TestCase(4f, ""), TestCase(4.4f, "")]
    public void Moves_captured_near_the_same_speed_alternate(float speed, string last)
    {
        TraversalPlanner planner = Speeds(("walk", 1.5f, TraversalKind.Over), ("run", 4f, TraversalKind.Over), ("fast run", 4.5f, TraversalKind.Over));
        string first = Planned(planner, speed, new TraversalHistory().Then(last)), second = Planned(planner, speed, new TraversalHistory().Then(first));
        Assert.That(new[] { first, second }, Is.EquivalentTo(new[] { "run", "fast run" }));
    }

    [TestCase(0.2f, "stand"), TestCase(1.4f, "walk"), TestCase(2.6f, "run"), TestCase(8f, "run")]
    public void Move_with_the_nearest_speed_is_planned(float speed, string expected)
        => Assert.That(Planned(Speeds(("stand", 0f, TraversalKind.Over), ("walk", 1.5f, TraversalKind.Over), ("run", 4f, TraversalKind.Over)), speed), Is.EqualTo(expected));

    [Test]
    public void Fastest_move_is_accelerated_without_a_limit()
    {
        TraversalPlanner planner = Speeds(("walk", 1.5f, TraversalKind.Over), ("run", 4f, TraversalKind.Over));
        float Rate(float speed)
        {
            Assert.That(planner.TryPlan(default, new Obstacle(new Vector3(0f, 0f, 1.6f), 0f, 1f, 0.3f), speed, speed, 0, 1f, out TraversalPlan plan), Is.True);
            return plan.Path.Rate(plan.First);
        }
        Assert.That(Rate(24f), Is.GreaterThan(Rate(12f) * 1.5f));
    }

    [Test]
    public void Kind_of_the_picked_move_is_kept()
    {
        TraversalPlanner planner = Speeds(("over", 4f, TraversalKind.Over), ("onto", 4f, TraversalKind.Onto));
        Assert.That(Planned(planner, 4f, new TraversalHistory().Then("over")), Is.EqualTo("over"));
    }

    [TestCase(0.25f), TestCase(0.6f), TestCase(1.6f), TestCase(5f)]
    public void Character_on_the_ground_joins_the_clip_before_its_takeoff(float away)
    {
        TraversalPlanner planner = Planner(out MotionData data);
        Assert.That(planner.TryPlan(default, new Obstacle(new Vector3(0f, 0f, away), 0f, 1f, 0.3f), 4f, 4f, 0, 1f, out TraversalPlan plan), Is.True);
        ClipRange clip = data.Database.Clips[data.Database.ClipAt(plan.First)];
        Assert.That(plan.First - clip.Start, Is.InRange(0, (int)MathF.Round(0.55f * clip.FrameRate)));
        Assert.That(plan.Path.At(plan.First - clip.Start).Position.Length(), Is.LessThan(0.001f));
    }
}
