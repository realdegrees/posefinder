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
        trail.Step(At(0f, 0f), default, Dt, settings);
        RootPose root = At(0f, 0.8f, 1f), drawn = default;
        for (int i = 0; i < 6; i++) drawn = trail.Step(root, default, Dt, settings);
        Assert.That(root.Position.Z - drawn.Position.Z, Is.EqualTo(0.4f).Within(1e-3f));
        Assert.That(root.Yaw - drawn.Yaw, Is.EqualTo(0.5f).Within(1e-3f));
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
}
