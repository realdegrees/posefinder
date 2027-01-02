using System.Numerics;
using NUnit.Framework;

namespace Posefinder.Tests;

public class FlinchTests
{
    const float Recovery = 0.4f, Spread = 0.35f;
    static readonly Vector3 Back = -Vector3.UnitZ;

    static FlinchPoint Struck(float away, Vector3 direction, float offset = 0.2f)
    {
        var point = new FlinchPoint();
        point.Hit(direction, offset * FlinchPoint.ShareAt(away, Spread), Recovery);
        return point;
    }

    static (Vector3 offset, FlinchPoint point) Peak(FlinchPoint point, float dt = 1f / 240f)
    {
        Vector3 most = default;
        for (float t = 0f; t < 1.5f; t += dt)
        {
            point.Step(dt, Recovery);
            if (point.Offset.Length() > most.Length()) most = point.Offset;
        }
        return (most, point);
    }

    [Test]
    public void The_point_of_impact_moves_by_the_whole_distance_in_the_direction_of_the_hit()
    {
        Vector3 most = Peak(Struck(0f, Back * 7f)).offset;
        Assert.That(most.Z, Is.EqualTo(-0.2f).Within(0.002f));
        Assert.That(MathF.Abs(most.X) + MathF.Abs(most.Y), Is.LessThan(1e-5f));
    }

    [Test]
    public void The_effect_halves_with_every_spread()
    {
        Assert.That(Peak(Struck(Spread, Back)).offset.Length(), Is.EqualTo(0.1f).Within(0.002f));
        Assert.That(Peak(Struck(Spread * 2f, Back)).offset.Length(), Is.EqualTo(0.05f).Within(0.002f));
    }

    [Test]
    public void It_is_over_after_the_recovery()
    {
        FlinchPoint point = Struck(0f, Back);
        for (float t = 0f; t < Recovery; t += 1f / 60f) point.Step(1f / 60f, Recovery);
        Assert.That(point.Offset.Length(), Is.LessThan(0.2f * 0.06f));
        Assert.That(Peak(point).point.Moves, Is.False);
    }

    [TestCase(20), TestCase(50), TestCase(145)]
    public void It_does_not_depend_on_the_frame_rate(int rate)
    {
        FlinchPoint point = Struck(0.1f, new Vector3(0.3f, 0f, -1f)), once = point;
        once.Step(0.2f, Recovery);
        int steps = rate / 5;
        for (int i = 0; i < steps; i++) point.Step(0.2f / steps, Recovery);
        Assert.That((point.Offset - once.Offset).Length(), Is.LessThan(1e-4f));
    }

    [Test]
    public void Opposite_hits_cancel_each_other_and_equal_ones_add_up()
    {
        FlinchPoint both = Struck(0f, Back);
        both.Hit(-Back, 0.2f, Recovery);
        Assert.That(Peak(both).offset.Length(), Is.LessThan(1e-4f));
        FlinchPoint twice = Struck(0f, Back);
        twice.Hit(Back, 0.2f, Recovery);
        Assert.That(Peak(twice).offset.Length(), Is.EqualTo(0.4f).Within(0.004f));
    }

    [Test]
    public void One_hit_grows_with_its_speed_up_to_the_limit()
    {
        FlinchSettings settings = FlinchSettings.Default;
        Assert.That(settings.OffsetOf(settings.FullSpeed), Is.EqualTo(settings.Strength).Within(1e-5f));
        Assert.That(settings.OffsetOf(settings.FullSpeed * 0.5f), Is.EqualTo(settings.Strength * 0.5f).Within(1e-5f));
        Assert.That(settings.OffsetOf(900f), Is.EqualTo(settings.MaxOffset));
    }

    [Test]
    public void Many_hits_approach_the_limit()
    {
        Assert.That(0.05f * FlinchPoint.Limit(0.05f, 0.3f), Is.EqualTo(0.05f).Within(0.001f));
        Assert.That(5f * FlinchPoint.Limit(5f, 0.3f), Is.LessThanOrEqualTo(0.3001f));
        Assert.That(0.4f * FlinchPoint.Limit(0.4f, 0.3f), Is.GreaterThan(0.2f * FlinchPoint.Limit(0.2f, 0.3f)));
        Assert.That(FlinchPoint.Limit(0f, 0.3f), Is.EqualTo(1f));
        Assert.That(FlinchPoint.Limit(0.1f, 0f), Is.EqualTo(0f));
    }

    [Test]
    public void A_hit_without_direction_does_nothing() => Assert.That(Struck(0f, default).Moves, Is.False);
}
