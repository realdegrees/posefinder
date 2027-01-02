using NUnit.Framework;

namespace Posefinder.Tests;

public class HeadLookTests
{
    const float Dt = 1f / 60f;

    static HeadLook After(float seconds, float yaw, float pitch = 0f, float weight = 1f, HeadLook look = default)
    {
        for (float t = 0f; t < seconds; t += Dt) look.Step(yaw, pitch, weight, Dt, HeadLookSettings.Default);
        return look;
    }

    [TestCase(30f, 10f, 30f, 10f), TestCase(100f, 70f, 75f, 40f), TestCase(-100f, -70f, -75f, -40f)]
    public void Target_is_followed_up_to_the_limits(float yaw, float pitch, float toYaw, float toPitch)
    {
        HeadLook look = After(1.5f, yaw, pitch);
        Assert.That(look.Yaw, Is.EqualTo(toYaw).Within(0.5f));
        Assert.That(look.Pitch, Is.EqualTo(toPitch).Within(0.5f));
        Assert.That(look.Weight, Is.EqualTo(1f).Within(0.01f));
    }

    [Test]
    public void Target_behind_the_character_is_released()
    {
        HeadLook look = After(1f, 90f);
        look = After(1.5f, 170f, look: look);
        Assert.That(look.Weight, Is.LessThan(0.01f));
        Assert.That(After(1.5f, 110f, look: look).Weight, Is.LessThan(0.01f), "it has to come closer to be followed again");
        Assert.That(After(1.5f, 100f, look: look).Weight, Is.GreaterThan(0.95f));
    }

    [Test]
    public void Target_that_circles_the_character_causes_no_jump()
    {
        var look = new HeadLook();
        float last = 0f, most = 0f;
        for (int i = 0; i < 1200; i++)
        {
            look.Step(i * 1.5f, 0f, 1f, Dt, HeadLookSettings.Default);
            float shown = look.Yaw * look.Weight;
            most = MathF.Max(most, MathF.Abs(shown - last));
            last = shown;
        }
        Assert.That(most, Is.LessThan(12f));
    }
}
