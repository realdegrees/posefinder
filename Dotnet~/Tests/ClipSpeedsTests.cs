using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using NUnit.Framework;

namespace Posefinder.Tests;

public class ClipSpeedsTests
{
    const float Dt = 1f / 60f;
    const ulong Move = 1, Crouched = 2;

    sealed class Runner : ITrajectory
    {
        public RootPose Body;
        public Vector2 Velocity;
        public RootPose At(float time) => new(Body.Position + new Vector3(Velocity.X, 0f, Velocity.Y) * time, Body.Yaw);
    }

    static MotionData Data(params (string name, float speed, float drift, ulong tags)[] clips)
    {
        List<Clip> list = clips.Select(c => Made.Walk(c.name, c.speed, 0f, c.drift, 121, tags: new[] { new TagRange(c.tags, 0, 120) })).ToList();
        Database db = DatabaseBuilder.Build(Made.Schema(trajectory: 4f), list);
        return new MotionData(db, list.SelectMany(c => c.Root).ToArray(), new byte[db.FrameCount], Array.Empty<MotionEvent>());
    }

    static MotionData Gaits() => Data(("walk", 2f, 0f, Move), ("run", 5f, 0f, Move), ("sprint", 7f, 0f, Move), ("side walk", 1.8f, MathF.PI / 2f, Move), ("side run", 3.5f, MathF.PI / 2f, Move),
        ("crouch", 2.25f, 0f, Move | Crouched));

    static readonly TagFilter Standing = new() { All = Move, None = Crouched };

    [TestCase(0.5f, 2f), TestCase(3f, 2f), TestCase(3.4f, 5f), TestCase(5.8f, 5f), TestCase(6.1f, 7f), TestCase(12f, 7f)]
    public void Speed_with_the_least_change_is_selected(float wanted, float expected)
    {
        Assert.That(Gaits().Speeds.Nearest(new Vector2(0f, wanted), Standing, -1, 0f, 0f, out float speed), Is.GreaterThanOrEqualTo(0));
        Assert.That(speed, Is.EqualTo(expected).Within(0.02f));
    }

    [TestCase(2.4f, 2f), TestCase(2.6f, 5f), TestCase(5.7f, 5f), TestCase(5.9f, 7f)]
    public void Set_speeds_decide_where_a_gait_begins(float wanted, float expected)
    {
        Gaits().Speeds.Nearest(new Vector2(0f, wanted), Standing, -1, 2.5f, 5.8f, out float speed);
        Assert.That(speed, Is.EqualTo(expected).Within(0.02f));
    }

    [Test]
    public void A_missing_gait_is_replaced_by_the_closest()
    {
        ClipSpeeds speeds = Gaits().Speeds;
        speeds.Nearest(new Vector2(6.5f, 0f), Standing, -1, 2.5f, 5.8f, out float side);
        speeds.Nearest(new Vector2(0f, 6f), new TagFilter { All = Crouched }, -1, 2.5f, 5.8f, out float crouched);
        Assert.That(side, Is.EqualTo(3.5f).Within(0.02f));
        Assert.That(crouched, Is.EqualTo(2.25f).Within(0.02f));
    }

    [Test]
    public void Gait_in_use_is_kept_near_a_set_speed()
    {
        ClipSpeeds speeds = Gaits().Speeds;
        int walk = speeds.Nearest(new Vector2(0f, 2f), Standing, -1, 2.5f, 5.8f, out _), run = speeds.Nearest(new Vector2(0f, 5f), Standing, -1, 2.5f, 5.8f, out _);
        Assert.That(speeds.Nearest(new Vector2(0f, 2.55f), Standing, walk, 2.5f, 5.8f, out _), Is.EqualTo(walk));
        Assert.That(speeds.Nearest(new Vector2(0f, 3f), Standing, walk, 2.5f, 5.8f, out _), Is.EqualTo(run));
        Assert.That(speeds.Nearest(new Vector2(0f, 2.45f), Standing, run, 2.5f, 5.8f, out _), Is.Not.EqualTo(-1));
    }

    [Test]
    public void Directions_of_a_gait_share_a_group()
    {
        ClipSpeeds speeds = Gaits().Speeds;
        int ahead = speeds.Nearest(new Vector2(0f, 5f), Standing, -1, 0f, 0f, out _), aside = speeds.Nearest(new Vector2(3.5f, 0f), Standing, -1, 0f, 0f, out float speed);
        Assert.That(speed, Is.EqualTo(3.5f).Within(0.02f));
        Assert.That(aside, Is.EqualTo(ahead));
        Assert.That(speeds.Nearest(new Vector2(1.8f, 0f), Standing, -1, 0f, 0f, out _), Is.Not.EqualTo(ahead));
    }

    [Test]
    public void Only_frames_that_pass_the_filter_count()
    {
        Gaits().Speeds.Nearest(new Vector2(0f, 6f), new TagFilter { All = Crouched }, -1, 0f, 0f, out float speed);
        Assert.That(speed, Is.EqualTo(2.25f).Within(0.02f));
    }

    [Test]
    public void Group_in_use_is_kept_near_the_limit()
    {
        ClipSpeeds speeds = Gaits().Speeds;
        var limit = new Vector2(0f, MathF.Sqrt(10f));
        int walk = speeds.Nearest(new Vector2(0f, 2f), Standing, -1, 0f, 0f, out _), run = speeds.Nearest(new Vector2(0f, 5f), Standing, -1, 0f, 0f, out _);
        Assert.That(speeds.Nearest(limit, Standing, walk, 0f, 0f, out _), Is.EqualTo(walk));
        Assert.That(speeds.Nearest(limit, Standing, run, 0f, 0f, out _), Is.EqualTo(run));
    }

    [Test]
    public void Frames_belong_to_the_speed_they_lead_to()
    {
        // Stands, speeds up to a run, and stops.
        var root = new RootPose[151];
        var bones = new Vector3[151 * 3];
        Vector3 at = default;
        for (int i = 0; i < 151; i++)
        {
            root[i] = new RootPose(at, 0f);
            for (int b = 0; b < 3; b++) bones[i * 3 + b] = at + new Vector3(0.1f * (b - 1), b == 0 ? 0.9f : 0f, 0f);
            at.Z += 5f * Math.Clamp(Math.Min((i - 10) / 20f, (130 - i) / 10f), 0f, 1f) / 30f;
        }
        var clips = new List<Clip> { new("run", 30f, root, bones), Made.Walk("walk", 2f, frames: 121) };
        Database db = DatabaseBuilder.Build(Made.Schema(trajectory: 4f), clips);
        _ = new MotionData(db, clips.SelectMany(c => c.Root).ToArray(), new byte[db.FrameCount], Array.Empty<MotionEvent>());
        ulong Group(int frame) => db.Tags[frame] & (((1UL << ClipSpeeds.Groups) - 1UL) << 57);
        Assert.That(Group(75), Is.Not.Zero);
        Assert.That(Group(75), Is.Not.EqualTo(Group(151 + 60)));
        foreach (int frame in new[] { 5, 18, 126, 145 }) Assert.That(Group(frame), Is.EqualTo(Group(75)), frame.ToString());
    }

    [TestCase(0.6f), TestCase(1.4f), TestCase(3f), TestCase(4f), TestCase(5.4f), TestCase(6.5f), TestCase(11f)]
    public void Steady_speed_plays_without_transitions_and_without_sliding(float speed)
    {
        var matcher = new Matcher(Gaits());
        var runner = new Runner { Velocity = new Vector2(0f, speed) };
        Stride stride = Stride.None;
        void Run(float seconds)
        {
            for (float t = 0f; t < seconds; t += Dt)
            {
                runner.Body = new RootPose(runner.Body.Position + new Vector3(0f, 0f, speed * Dt), 0f);
                matcher.Advance(Dt, stride.Playback);
                var row = new float[matcher.Data.Database.Schema.Stride];
                if (matcher.Prepare(runner.Body, runner, Standing, row, out SearchRequest request)) matcher.Apply(Made.Find(matcher.Data.Database, row, request));
                stride = Stride.Fit(matcher.Data.Velocity(matcher.NearestFrame), runner.Velocity, StrideWarpSettings.Default, matcher.Pace);
            }
        }
        Run(1f);
        int cuts = matcher.Cuts;
        Run(1f);
        Assert.That(matcher.Cuts - cuts, Is.LessThanOrEqualTo(1));
        Assert.That(matcher.Data.Velocity(matcher.NearestFrame).Length() * stride.Playback * stride.Length, Is.EqualTo(speed).Within(0.02f));
    }
}
