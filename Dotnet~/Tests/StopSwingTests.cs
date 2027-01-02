using System.Numerics;
using NUnit.Framework;

namespace Posefinder.Tests;

public class StopSwingTests
{
    const float Dt = 1f / 60f;

    /// <summary>A run that stops at once. The body trails by 16 cm, passes the root by 8 cm and returns.</summary>
    static float Body(float t) => t < 0f ? -0.16f : t < 1f ? -0.16f + 0.24f * (0.5f - 0.5f * MathF.Cos(MathF.PI * t)) : 0.08f * MathF.Max(0f, 1f - (t - 1f) / 0.7f) - (t > 1.7f ? 0.01f : 0f);

    static List<float> Run(float share, Func<float, float>? body = null)
    {
        var swing = new StopSwing();
        var shown = new List<float>();
        for (float t = -0.5f; t < 2.5f; t += Dt)
        {
            float at = (body ?? Body)(t);
            shown.Add(at + swing.Step(new Vector2(0f, at), new Vector2(0f, t < 0f ? 5f : 0f), share, Dt).Y);
        }
        return shown;
    }

    [TestCase(0f, 0f), TestCase(0.5f, 0.04f), TestCase(1f, 0.08f)]
    public void Swing_past_the_root_is_scaled(float share, float past) => Assert.That(Run(share).Max(), Is.EqualTo(past).Within(0.003f));

    [Test]
    public void Trailing_body_is_not_changed()
    {
        List<float> shown = Run(0f), recorded = Run(1f);
        for (int i = 0; i < shown.Count; i++) if (recorded[i] < 0f) Assert.That(shown[i], Is.EqualTo(recorded[i]).Within(0.001f));
    }

    [Test]
    public void Later_movement_of_the_body_is_not_scaled()
        => Assert.That(Run(0f, t => Body(t) + (t > 2f ? 0.05f : 0f)).Last(), Is.EqualTo(0.04f).Within(0.001f));

    [Test]
    public void Body_does_not_jump_when_the_character_starts_again()
    {
        var swing = new StopSwing();
        float last = 0f, most = 0f;
        for (int i = 0; i < 120; i++)
        {
            float at = 0.08f + swing.Step(new Vector2(0f, 0.08f), new Vector2(0f, i < 30 || i > 80 ? 4f : 0f), 0f, Dt).Y;
            if (i > 0) most = MathF.Max(most, MathF.Abs(at - last));
            last = at;
        }
        Assert.That(most, Is.LessThan(0.016f));
        Assert.That(last, Is.EqualTo(0.08f).Within(0.002f));
    }
}
