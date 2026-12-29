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
}
