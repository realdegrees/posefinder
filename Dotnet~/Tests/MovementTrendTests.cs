using System;
using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;

namespace Posefinder.Tests;

public class MovementTrendTests
{
    /// <summary>Moves along +Z at the given speeds and returns the trend and the place after the last frame.</summary>
    static (MovementTrend trend, RootPose at) After(IEnumerable<float> speeds, float dt, float curve = 0f)
    {
        var trend = new MovementTrend();
        var at = new RootPose(Vector3.Zero, 0f);
        float way = 0f;
        trend.Look(at, dt);
        foreach (float speed in speeds)
        {
            way += curve * dt;
            at = new RootPose(at.Position + new Vector3(MathF.Sin(way), 0f, MathF.Cos(way)) * speed * dt, 0f);
            trend.Look(at, dt);
        }
        return (trend, at);
    }

    static IEnumerable<float> Run(float speed, float seconds, float braking, float brakes, float dt)
    {
        for (float t = 0f; t < seconds; t += dt) yield return speed;
        for (float t = dt; t <= brakes + 1e-4f; t += dt) yield return MathF.Max(0f, speed - braking * t);
    }

    [TestCase(1f / 30f), TestCase(1f / 60f), TestCase(1f / 144f)]
    public void Constant_speed_is_continued(float dt)
    {
        (MovementTrend trend, RootPose at) = After(Run(4f, 1f, 0f, 0f, dt), dt);
        Assert.That(trend.At(at, 1f).Position.Z - at.Position.Z, Is.EqualTo(4f).Within(0.02f));
    }

    [TestCase(1f / 30f), TestCase(1f / 60f), TestCase(1f / 144f)]
    public void A_braking_character_comes_to_rest(float dt)
    {
        // It brakes from 5 m/s at 10 m/s² and has 3.5 m/s left, which is enough for 0.61 m.
        (MovementTrend trend, RootPose at) = After(Run(5f, 1f, 10f, 0.15f, dt), dt);
        float stands = trend.At(at, 1f).Position.Z - at.Position.Z;
        Assert.That(stands, Is.EqualTo(0.61f).Within(0.2f));
        Assert.That(trend.At(at, 2f).Position.Z - at.Position.Z, Is.EqualTo(stands).Within(1e-3f));
    }

    [Test]
    public void Gentle_braking_shortens_the_trajectory_only_slightly()
    {
        (MovementTrend trend, RootPose at) = After(Run(4f, 1f, 1f, 0.3f, 1f / 60f), 1f / 60f);
        Assert.That(trend.At(at, 0.5f).Position.Z - at.Position.Z, Is.EqualTo(3.7f * 0.5f - 0.125f).Within(0.05f));
    }

    [TestCase(1f / 60f), TestCase(1f / 90f), TestCase(1f / 144f), TestCase(1f / 240f)]
    public void Frames_without_a_physics_step_are_no_braking(float dt)
    {
        const float step = 0.02f;
        var trend = new MovementTrend();
        float time = 0f;
        for (int f = 0; f < 600; f++)
        {
            time += dt;
            var at = new RootPose(new Vector3(0f, 0f, MathF.Floor(time / step) * step * 4f), 0f);
            trend.Look(at, dt);
            if (time > 0.5f) Assert.That(trend.At(at, 1f).Position.Z - at.Position.Z, Is.GreaterThan(2f), $"after {time:F3} s");
        }
    }

    [Test]
    public void Acceleration_is_not_extrapolated()
    {
        var speeds = new List<float>();
        for (float t = 0f; t < 0.2f; t += 1f / 60f) speeds.Add(20f * t);
        (MovementTrend trend, RootPose at) = After(speeds, 1f / 60f);
        Assert.That(trend.Braking, Is.Zero);
        Assert.That(trend.At(at, 1f).Position.Z - at.Position.Z, Is.LessThan(4f));
    }

    [Test]
    public void A_curve_is_continued_up_to_its_limit()
    {
        const float curve = 2f;
        (MovementTrend trend, RootPose at) = After(Run(4f, 1.5f, 0f, 0f, 1f / 60f), 1f / 60f, curve);
        Vector3 quarter = trend.At(at, 0.5f).Position - at.Position;
        Assert.That(quarter.Length(), Is.EqualTo(2f * 4f / curve * MathF.Sin(0.5f)).Within(0.1f));
    }
}
