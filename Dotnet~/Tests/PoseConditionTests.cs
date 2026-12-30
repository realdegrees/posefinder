using NUnit.Framework;

namespace Posefinder.Tests;

public class PoseConditionTests
{
    static readonly PoseCondition[] Three = { default, new() { MinSpeed = 0.6f }, new() { AnyTag = 0b110 } };

    [TestCase(0f, 0ul, 0)]
    [TestCase(1f, 0ul, 1)]
    [TestCase(0f, 0b010ul, 2)]
    [TestCase(1f, 0b100ul, 2)]
    [TestCase(1f, 0b001ul, 1)]
    public void Select_ReturnsLastConditionThatIsMet(float speed, ulong requested, int expected)
    {
        ulong moving = 0;
        Assert.That(PoseCondition.Select(Three, speed, new TagFilter { All = requested }, ref moving), Is.EqualTo(expected));
    }

    [Test]
    public void Select_AppliesHysteresisToSpeed()
    {
        ulong moving = 0;
        Assert.That(PoseCondition.Select(Three, 0.5f, default, ref moving), Is.EqualTo(0));
        Assert.That(PoseCondition.Select(Three, 0.7f, default, ref moving), Is.EqualTo(1));
        Assert.That(PoseCondition.Select(Three, 0.4f, default, ref moving), Is.EqualTo(1));
        Assert.That(PoseCondition.Select(Three, 0.2f, default, ref moving), Is.EqualTo(0));
        Assert.That(PoseCondition.Select(Three, 0.4f, default, ref moving), Is.EqualTo(0));
    }

    [Test]
    public void Select_KeepsHysteresisWhileAnotherConditionHasPriority()
    {
        ulong moving = 0;
        PoseCondition.Select(Three, 1f, default, ref moving);
        Assert.That(PoseCondition.Select(Three, 0.4f, new TagFilter { All = 0b010 }, ref moving), Is.EqualTo(2));
        Assert.That(PoseCondition.Select(Three, 0.4f, default, ref moving), Is.EqualTo(1));
    }

    [Test]
    public void Select_ReturnsMinusOne_WhenNoConditionIsMet()
    {
        ulong moving = 0;
        Assert.That(PoseCondition.Select(new PoseCondition[] { new() { Never = true }, new() { MinSpeed = 2f } }, 1f, new TagFilter { All = ulong.MaxValue }, ref moving), Is.EqualTo(-1));
        Assert.That(PoseCondition.Select(default, 1f, default, ref moving), Is.EqualTo(-1));
    }

    [TestCase(0b110ul, 2)]
    [TestCase(0b010ul, 2)]
    [TestCase(0b011ul, 0)]
    public void Select_RequiresTagOnAllAlternatives(ulong any, int expected)
    {
        ulong moving = 0;
        Assert.That(PoseCondition.Select(Three, 0f, new TagFilter { Any = any }, ref moving), Is.EqualTo(expected));
    }
}
