using NUnit.Framework;

namespace Posefinder.Tests;

public class DeterministicSelectorTests
{
    // Height of the wall in millimetres, speed toward it in millimetres per second.
    static readonly DeterministicSelector Walls = new(new[]
    {
        new Variant("low standing", new[] { 400, 0 }, new[] { 1200, 1500 }, new[] { 1000, 0 }),
        new Variant("low running", new[] { 400, 1000 }, new[] { 1200, 9000 }, new[] { 1000, 4000 }),
        new Variant("high", new[] { 1100, 0 }, new[] { 2700, 9000 }, new[] { 2500, 2000 }),
    }, new[] { 2, 1 });

    [TestCase(900, 200, 0), TestCase(900, 4000, 1), TestCase(900, 1400, 0), TestCase(1150, 1600, 1), TestCase(2600, 0, 2), TestCase(300, 0, -1)]
    public void Selects_the_closest_variant(int height, int speed, int expected)
        => Assert.That(Walls.Pick(new[] { height, speed }), Is.EqualTo(expected));

    [Test]
    public void First_variant_is_selected_on_a_tie()
    {
        var twice = new DeterministicSelector(new[]
        {
            new Variant("a", new[] { 0 }, new[] { 10 }, new[] { 2 }), new Variant("b", new[] { 0 }, new[] { 10 }, new[] { 8 }),
        }, new[] { 1 });
        Assert.That(twice.Pick(new[] { 5 }), Is.EqualTo(0));
    }

    [Test]
    public void Extreme_values_do_not_overflow()
    {
        var wide = new DeterministicSelector(new[] { new Variant("a", new[] { int.MinValue }, new[] { int.MaxValue }, new[] { int.MinValue }) }, new[] { 1000 });
        Assert.That(wide.Pick(new[] { int.MaxValue }), Is.EqualTo(0));
    }
}
