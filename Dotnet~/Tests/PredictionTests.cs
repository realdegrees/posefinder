using System;
using System.Numerics;
using NUnit.Framework;

namespace Posefinder.Tests;

public class PredictionTests
{
    const float Step = 1e-4f;

    [TestCase(0.05f), TestCase(0.3f), TestCase(1f)]
    public void Constant_acceleration_matches_the_simulation(float time)
    {
        Vector2 velocity = new(4f, 0f), wanted = new(-1f, 3f), at = default, now = velocity;
        for (float t = 0; t < time; t += Step)
        {
            Vector2 left = wanted - now;
            now = left.Length() <= 20f * Step ? wanted : now + Vector2.Normalize(left) * (20f * Step);
            at += now * Step;
        }
        Assert.That(Vector2.Distance(Prediction.Constant(velocity, wanted, 20f, time), at), Is.LessThan(5e-3f));
    }

    [TestCase(0.05f), TestCase(0.3f), TestCase(1f)]
    public void Eased_velocity_matches_the_simulation(float time)
    {
        const float rate = 3.8897202f / 0.25f;
        Vector2 velocity = new(4f, 0f), acceleration = new(2f, -5f), wanted = new(-1f, 3f), at = default, now = velocity, push = acceleration;
        for (float t = 0; t < time; t += Step)
        {
            push += (-2f * rate * push - rate * rate * (now - wanted)) * Step;
            now += push * Step;
            at += now * Step;
        }
        Assert.That(Vector2.Distance(Prediction.Eased(velocity, acceleration, wanted, 0.25f, time), at), Is.LessThan(5e-3f));
    }

    [Test]
    public void Movement_along_a_curve_matches_the_simulation([Values(0.05f, 0.3f, 1f)] float time, [Values(-1.5f, 0.4f, 3f)] float turning)
    {
        Vector2 velocity = new(1f, 2f), wanted = new(0f, 4f), at = default, now = velocity;
        for (float t = Step * 0.5f; t < time; t += Step)
        {
            Vector2 left = wanted - now;
            now = left.Length() <= 5f * Step ? wanted : now + Vector2.Normalize(left) * (5f * Step);
            float s = MathF.Sin(turning * t), c = MathF.Cos(turning * t);
            at += new Vector2(now.X * c + now.Y * s, now.Y * c - now.X * s) * Step;
        }
        Assert.That(Vector2.Distance(Prediction.Turning(velocity, wanted, 5f, turning, time), at), Is.LessThan(5e-3f));
    }

    [Test]
    public void Yaw_reaches_90_percent_within_the_response_time()
        => Assert.That(Prediction.EasedYaw(0f, 0f, 1f, 0.3f, 0.3f), Is.EqualTo(0.9f).Within(1e-3f));

    [Test]
    public void Yaw_uses_the_smaller_angle()
        => Assert.That(Prediction.EasedYaw(3f, 0f, -3f, 0.3f, 0.1f), Is.LessThan(-3f).And.GreaterThan(3f - 2f * MathF.PI));

    [TestCase(4f, 0f), TestCase(0f, 3f), TestCase(-2f, 1.2f)]
    public void Falling_ends_on_the_ground(float velocity, float height)
    {
        float landing = Prediction.TimeToLanding(height, velocity, 20f);
        Assert.That(Prediction.Falling(velocity, 20f, landing, landing), Is.EqualTo(-height).Within(1e-4f));
        Assert.That(Prediction.Falling(velocity, 20f, landing, landing + 1f), Is.EqualTo(-height).Within(1e-4f), "after the landing");
        Assert.That(Prediction.Falling(velocity, 20f, float.PositiveInfinity, 0.1f), Is.EqualTo(velocity * 0.1f - 0.1f).Within(1e-5f));
    }
}
