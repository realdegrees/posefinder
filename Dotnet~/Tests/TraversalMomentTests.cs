using NUnit.Framework;

namespace Posefinder.Tests;

public class TraversalMomentTests
{
    static JoinFrames Catch(params float[] lower)
    {
        // The frames are given in the order of the clip
        JoinFrames joins = default;
        for (int frame = lower.Length - 1; frame >= 0 && joins.AddCatch(frame, lower[frame], 0.03f, 0.1f); frame--) { }
        return joins;
    }

    static JoinFrames Approach(params float[] farther)
    {
        JoinFrames joins = default;
        for (int frame = 0; frame < farther.Length; frame++) joins.AddApproach(frame, farther[frame], 0.25f);
        return joins;
    }

    [Test]
    public void Catch_uses_the_frames_at_the_height_of_the_character()
    {
        JoinFrames joins = Catch(0.5f, 0.2f, 0.02f, -0.05f, -0.09f, -0.3f, -0.6f);
        Assert.That((joins.Fits, joins.First, joins.Last), Is.EqualTo((true, 2, 4)));
    }

    [Test]
    public void Catch_ignores_frames_after_which_the_clip_hangs_lower_again()
    {
        JoinFrames joins = Catch(0f, -0.05f, 0.2f, 0.1f, 0f, -0.3f);
        Assert.That((joins.Fits, joins.First, joins.Last), Is.EqualTo((true, 4, 4)));
    }

    [Test]
    public void Catch_between_two_frames_uses_the_later_one()
    {
        JoinFrames joins = Catch(0.6f, 0.3f, -0.2f, -0.5f);
        Assert.That((joins.Fits, joins.First, joins.Last), Is.EqualTo((true, 2, 2)));
    }

    [Test]
    public void Catch_outside_the_clip_names_the_nearest_frame()
    {
        JoinFrames low = Catch(0.9f, 0.6f, 0.3f), high = Catch(-0.3f, -0.6f, -0.9f);
        Assert.That((low.Fits, low.First, low.Last), Is.EqualTo((false, 2, 2)));
        Assert.That((high.Fits, high.First, high.Last), Is.EqualTo((false, 0, 0)));
    }

    [Test]
    public void Approach_uses_the_frames_at_the_distance_of_the_character()
    {
        JoinFrames joins = Approach(1f, 0.6f, 0.2f, -0.1f, -0.4f);
        Assert.That((joins.Fits, joins.First, joins.Last), Is.EqualTo((true, 2, 3)));
    }

    [Test]
    public void Approach_from_farther_away_starts_the_clip_and_from_nearer_joins_it_late()
    {
        JoinFrames far = Approach(-0.3f, -0.6f, -0.9f), near = Approach(0.9f, 0.6f, 0.3f);
        Assert.That((far.Fits, far.First, far.Last), Is.EqualTo((false, 0, 0)));
        Assert.That((near.Fits, near.First, near.Last), Is.EqualTo((false, 2, 2)));
    }

    [TestCase(5f, new[] { 1.5f, 4f, 5.5f, 6f }, new[] { false, true, true, true })]
    [TestCase(2.6f, new[] { 1.5f, 4f }, new[] { false, true })]
    [TestCase(2.3f, new[] { 1.5f, 4f }, new[] { true, false })]
    [TestCase(8f, new[] { 1.5f, 5.5f, 6f }, new[] { false, true, true })]
    public void Clips_near_the_speed_are_used_or_the_nearest_ones(float speed, float[] captured, bool[] expected)
    {
        var speeds = SpeedFit.Of(speed, 0.25f);
        foreach (float each in captured) speeds.Add(each);
        Assert.That(captured.Select(each => speeds.Allows(each, 1.1f)), Is.EqualTo(expected));
    }

    [Test]
    public void Every_speed_is_used_if_it_does_not_count()
    {
        var speeds = SpeedFit.Of(5f, 0.25f, counts: false);
        speeds.Add(1f);
        speeds.Add(5f);
        Assert.That(speeds.Allows(1f, 1.1f), Is.True);
    }

    [Test]
    public void Lower_rank_precedes_lower_cost_and_the_first_one_is_kept()
    {
        var best = BestFrame.None();
        Assert.That(best.Known, Is.False);
        best.Add(1, 4, 10, 3f);
        best.Add(0, 5, 11, 90f);
        best.Add(1, 6, 12, 1f);
        best.Add(0, 7, 13, 90f);
        Assert.That((best.Clip, best.Frame), Is.EqualTo((5, 11)));
        best.Add(0, 8, 14, 89f);
        Assert.That((best.Clip, best.Frame), Is.EqualTo((8, 14)));
    }

    [Test]
    public void Repetition_counts_whole_for_the_last_motion_and_half_for_the_one_before()
    {
        Assert.That(BestFrame.Repetition(3, 3, 3, 16f), Is.EqualTo(16f));
        Assert.That(BestFrame.Repetition(3, 2, 3, 16f), Is.EqualTo(8f));
        Assert.That(BestFrame.Repetition(3, 2, 1, 16f), Is.Zero);
        Assert.That(BestFrame.Repetition(0, 0, 0, 16f), Is.Zero);
    }
}
