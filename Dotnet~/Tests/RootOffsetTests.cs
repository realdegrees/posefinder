using System.Numerics;
using NUnit.Framework;

namespace Posefinder.Tests;

public class RootOffsetTests
{
    const float Dt = 1f / 60f;
    static RootPose At(float x, float z, float yaw = 0f) => new(new Vector3(x, 0f, z), yaw);

    [Test]
    public void Zero_limit_disables_the_offset()
    {
        var trail = new RootOffset();
        var random = new Random(3);
        for (int i = 0; i < 200; i++)
        {
            RootPose root = At((float)random.NextDouble() * 5f, (float)random.NextDouble() * 5f, (float)random.NextDouble() * 6f);
            RootPose drawn = trail.Step(root, At(0f, 0.1f, 0.2f), Dt, RootOffsetSettings.None);
            Assert.That(drawn.Position, Is.EqualTo(root.Position));
            Assert.That(drawn.Yaw, Is.EqualTo(root.Yaw).Within(1e-4f));
        }
    }

    [TestCase(false), TestCase(true)]
    public void Correction_is_only_as_fast_as_the_clip_unless_it_is_unlimited(bool unlimited)
    {
        var trail = new RootOffset();
        var settings = new RootOffsetSettings(0.1f, 1f, 0f) { UnlimitedCorrection = unlimited };
        trail.Step(At(0f, 0f), default, Dt, settings);
        trail.Step(At(0f, 0.5f), default, Dt, settings);
        RootPose drawn = default;
        for (int i = 0; i < 6; i++) drawn = trail.Step(At(0f, 0.5f), default, Dt, settings);
        // Without a limit it goes on until it is there. With it, nothing moves after the first step, in which the simulated root moved.
        if (unlimited) Assert.That(0.5f - drawn.Position.Z, Is.EqualTo(0.5f * MathF.Pow(0.5f, 7f * Dt / 0.1f)).Within(1e-3f));
        else Assert.That(drawn.Position.Z, Is.EqualTo(0.5f * (1f - MathF.Pow(0.5f, Dt / 0.1f))).Within(1e-3f));
    }

    [Test]
    public void A_game_that_turns_the_body_gets_the_clip_in_that_direction()
    {
        var trail = new RootOffset();
        var settings = new RootOffsetSettings(0.14f, 0.5f, 0f);
        const float Quarter = MathF.PI / 2f;
        trail.Follow(At(0f, 0f), At(0f, 4f * Dt), Dt);
        trail.Turn(Quarter);
        RootPose drawn = trail.Step(At(4f * Dt, 0f, Quarter), At(0f, 4f * Dt), Dt, settings);
        Assert.That(Vector3.Distance(drawn.Position, new Vector3(4f * Dt, 0f, 0f)), Is.LessThan(1e-5f));
        Assert.That(drawn.Yaw, Is.EqualTo(Quarter).Within(1e-5f));
    }

    [TestCase(1f / 30f), TestCase(1f / 144f)]
    public void Offset_stays_within_the_limit(float dt)
    {
        var trail = new RootOffset();
        var settings = new RootOffsetSettings(0.5f, 0.2f, 30f);
        for (int i = 0; i < 400; i++)
        {
            float time = i * dt;
            RootPose root = At(0f, 6f * MathF.Abs(MathF.IEEERemainder(time, 1f)), time * 9f);
            RootPose drawn = trail.Step(root, default, dt, settings);
            Assert.That(Vector3.Distance(root.Position, drawn.Position), Is.InRange(0f, 0.2001f));
            Assert.That(MathF.Abs(MathF.IEEERemainder(root.Yaw - drawn.Yaw, 2f * MathF.PI)), Is.InRange(0f, 30.01f * MathF.PI / 180f));
        }
    }

    [Test]
    public void Offset_is_halved_within_the_half_life()
    {
        var trail = new RootOffset();
        var settings = new RootOffsetSettings(0.1f, 1f, 90f);
        trail.Follow(At(0f, 0f), At(0f, 20f * Dt), Dt);
        float z = 0.8f;
        RootPose drawn = default;
        for (int i = 0; i < 6; i++) drawn = trail.Step(At(0f, z += 20f * Dt, 1f), At(0f, 20f * Dt), Dt, settings);
        // The clip moves in the space of the rendered root, which is turned as well, so only the yaw is exact here
        Assert.That(1f - drawn.Yaw, Is.EqualTo(0.5f).Within(1e-3f));

        trail = new RootOffset();
        trail.Follow(At(0f, 0f), At(0f, 20f * Dt), Dt);
        z = 0.8f;
        for (int i = 0; i < 6; i++) drawn = trail.Step(At(0f, z += 20f * Dt), At(0f, 20f * Dt), Dt, settings);
        Assert.That(z - drawn.Position.Z, Is.EqualTo(0.4f).Within(1e-3f));
    }

    [Test]
    public void Standing_clip_keeps_the_offset()
    {
        var trail = new RootOffset();
        var settings = new RootOffsetSettings(0.14f, 0.45f, 60f);
        trail.Follow(At(0f, 0f), At(0f, 4f * Dt), Dt);
        RootPose root = At(0f, 0f), drawn = default;
        for (int i = 0; i < 12; i++) drawn = trail.Step(root, At(0f, 2f * Dt), Dt, settings);
        for (int i = 0; i < 20; i++) drawn = trail.Step(root, default, Dt, settings);
        float rests = drawn.Position.Z;
        Assert.That(rests, Is.GreaterThan(0.1f));
        for (int i = 0; i < 120; i++) drawn = trail.Step(root, default, Dt, settings);
        Assert.That(drawn.Position.Z, Is.EqualTo(rests).Within(1e-3f));
    }

    [Test]
    public void Correction_never_moves_the_body_against_its_clip()
    {
        var trail = new RootOffset();
        var settings = new RootOffsetSettings(0.1f, 2f, 60f);
        trail.Follow(At(0f, 0f), At(0f, 5f * Dt), Dt);
        float before = 0f;
        for (int i = 0; i < 90; i++)
        {
            float speed = MathF.Max(0f, 5f - 6f * i * Dt), z = trail.Step(At(0f, 0f), At(0f, speed * Dt), Dt, settings).Position.Z;
            Assert.That(z, Is.GreaterThanOrEqualTo(before - 1e-4f), $"step {i}");
            before = z;
        }
    }

    /// <summary>A root that stands at once and a clip that needs <paramref name="way"/> metres to do so.</summary>
    static (float Rests, float Back) Stopping(StopOffset after, float way, float goal, float most)
    {
        var trail = new RootOffset();
        var settings = new RootOffsetSettings(0.14f, most, 60f) { AfterStop = after };
        const int Steps = 48;
        trail.Follow(At(0f, 0f), At(0f, way * 2f / Steps), Dt);
        float gone = 0f, before = 0f, back = 0f;
        for (int i = 0; i < Steps + 60; i++)
        {
            float step = i < Steps ? way * 2f * (Steps - i - 0.5f) / (Steps * Steps) : 0f, rest = way - gone;
            var stop = new StopWay(new Vector3(0f, 0f, goal), new Vector3(0f, 0f, rest), rest);
            float z = trail.Step(At(0f, goal), At(0f, step), Dt, settings, rest > 1e-4f ? stop : default).Position.Z;
            gone += step;
            back = MathF.Max(back, before - z);
            before = z;
        }
        return (before, back);
    }

    [TestCase(1f, 0.7f), TestCase(1f, 1.3f), TestCase(0.5f, 0.35f)]
    public void Stop_settles_at_the_root(float way, float goal)
    {
        (float rests, float back) = Stopping(StopOffset.Settle, way, goal, 1.5f);
        Assert.That(rests, Is.EqualTo(goal).Within(0.03f));
        Assert.That(back, Is.LessThan(1e-4f));
    }

    [Test]
    public void Stop_that_cannot_be_fitted_keeps_the_rest_of_the_offset()
    {
        (float rests, float back) = Stopping(StopOffset.Settle, 1f, 0f, 1.5f);
        Assert.That(rests, Is.InRange(0.1f, 0.3f));
        Assert.That(back, Is.LessThan(1e-4f));
    }

    [Test]
    public void Stop_keeps_its_overshoot_on_request()
    {
        (float rests, float back) = Stopping(StopOffset.Keep, 1f, 0.5f, 0.45f);
        Assert.That(rests - 0.5f, Is.GreaterThan(0.1f));
        Assert.That(back, Is.LessThan(1e-4f));
    }

    [Test]
    public void Matching_root_motion_causes_no_offset()
    {
        var trail = new RootOffset();
        float z = 0f;
        RootPose drawn = default;
        for (int i = 0; i < 240; i++) drawn = trail.Step(At(0f, z += 4f * Dt), At(0f, 4f * Dt), Dt, RootOffsetSettings.Default);
        Assert.That(z - drawn.Position.Z, Is.InRange(-0.002f, 0.002f));
    }

    [Test]
    public void Reduced_limit_is_applied_continuously()
    {
        var trail = new RootOffset();
        var wide = new RootOffsetSettings(10f, 0.4f, 60f);
        trail.Step(At(0f, 0f), default, Dt, wide);
        RootPose root = At(0f, 2f), before = trail.Step(root, default, Dt, wide);
        Assert.That(root.Position.Z - before.Position.Z, Is.EqualTo(0.4f).Within(1e-3f));
        float most = 0f;
        for (int i = 0; i < 30; i++)
        {
            RootPose now = trail.Step(root, default, Dt, new RootOffsetSettings(10f, 0.05f, 5f));
            most = MathF.Max(most, now.Position.Z - before.Position.Z);
            before = now;
        }
        Assert.That(most, Is.InRange(0f, 0.09f));
        Assert.That(root.Position.Z - before.Position.Z, Is.InRange(0f, 0.052f));
    }

    [Test]
    public void Moving_root_causes_no_offset_when_a_clip_takes_over()
    {
        var trail = new RootOffset();
        float z = 0f;
        for (int i = 0; i < 30; i++) trail.Follow(At(0f, z += 6f * Dt), At(0f, 6f * Dt), Dt);
        for (int i = 0; i < 30; i++)
        {
            RootPose drawn = trail.Step(At(0f, z += 6f * Dt), At(0f, 6f * Dt), Dt, RootOffsetSettings.Default);
            Assert.That(z - drawn.Position.Z, Is.InRange(-0.002f, 0.002f), $"step {i}");
        }
    }
}
