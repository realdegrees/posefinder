using NUnit.Framework;

namespace Posefinder.Tests;

public class TwistTests
{
    const float Dt = 1f / 60f, Degree = MathF.PI / 180f;
    static readonly TwistSettings Settings = new(70f, 35f, 0.1f);

    static float Off(float a, float b) => MathF.Abs(MathF.IEEERemainder(a - b, 2f * MathF.PI)) / Degree;

    static Twist After(float seconds, float aim, float pose, float speed, Twist twist = default, float seen = 0f, bool grounded = true, float hips = 0f, float chest = 0f)
    {
        int step = 0;
        for (float t = 0f; t < seconds; t += Dt)
        {
            twist.Step(aim * Degree, pose * Degree, chest * Degree, seen * Degree, 0f, speed, grounded, hips * Degree, Dt, Settings);
            // No clip turns in place.
            if (++step % 6 == 0) twist.Found(0f, 0f);
        }
        return twist;
    }

    [Test]
    public void Hip_twist_stays_within_the_limit()
    {
        var twist = new Twist();
        var random = new Random(5);
        float aim = 0f;
        for (int i = 0; i < 3000; i++)
        {
            aim += ((float)random.NextDouble() - 0.4f) * 1.2f;
            float seen = MathF.Sin(i * 0.2f) * 30f * Degree;
            twist.Step(aim, 46f * Degree, 80f * Degree, seen, 0f, i / 200 % 2 * 2f, i % 700 < 600, 0f, Dt, Settings);
            Assert.That(Off(twist.Hips + seen, aim + 80f * Degree), Is.LessThanOrEqualTo(70.01f));
        }
    }

    [Test]
    public void Feet_step_when_the_angle_is_exceeded()
    {
        Twist twist = After(1f, 0f, 40f, 0f);
        Assert.That(Off(twist.Hips, 40f * Degree), Is.LessThan(3.1f));
        float stood = twist.Hips;
        twist = After(1f, 25f, 40f, 0f, twist);
        Assert.That(Off(twist.Hips, stood), Is.LessThan(0.1f));
        twist = After(1f, 50f, 40f, 0f, twist);
        Assert.That(Off(twist.Hips, 90f * Degree), Is.LessThan(3.1f));
    }

    [TestCase(30f), TestCase(-30f), TestCase(-50f), TestCase(90f), TestCase(-120f)]
    public void Feet_do_not_remain_at_the_twist_limit(float turn)
    {
        Twist twist = After(1f, 0f, 46f, 0f);
        twist = After(2f, turn, 46f, 0f, twist);
        Assert.That(Off(twist.Hips, turn * Degree), Is.LessThan(61f));
    }

    [Test]
    public void Moving_pelvis_uses_the_yaw_of_the_pose()
        => Assert.That(Off(After(1f, 20f, 40f, 2f).Hips, 60f * Degree), Is.LessThan(0.5f));

    [Test]
    public void Airborne_pelvis_follows_at_the_limit_only()
    {
        Twist twist = After(1f, 0f, 40f, 0f, grounded: false, hips: 10f);
        Assert.That(Off(twist.Hips, 10f * Degree), Is.LessThan(0.1f));
        twist = After(1f, 100f, 40f, 0f, twist, grounded: false);
        Assert.That(Off(twist.Hips, 30f * Degree), Is.LessThan(0.1f));
    }

    [Test]
    public void Twist_starts_from_the_current_yaw()
    {
        var twist = new Twist();
        twist.Step(0f, 40f * Degree, 0f, 0f, 0f, 0f, true, 0f, 0f, Settings);
        Assert.That(twist.Hips, Is.EqualTo(0f).Within(1e-5f));
    }
}
