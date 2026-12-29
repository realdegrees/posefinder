using System.Numerics;
using NUnit.Framework;

namespace Posefinder.Tests;

public class SwingTests
{
    const float Rate = 30f;

    /// <summary>Steps of 0.4 s: a stride is 0.8 s.</summary>
    static (float[] speed, byte[] contacts) Walk(int frames)
    {
        var speed = new float[frames];
        var contacts = new byte[frames];
        for (int f = 0; f < frames; f++)
        {
            speed[f] = 2f;
            contacts[f] = (byte)(f % 24 < 12 ? 1 : 2);
        }
        return (speed, contacts);
    }

    [Test]
    public void Stride_period_is_detected_from_contacts()
    {
        (float[] speed, byte[] contacts) = Walk(100);
        foreach (float stride in Swing.Strides(speed, contacts, Rate)) Assert.That(stride, Is.EqualTo(24f).Within(0.01f));
    }

    [TestCase(false), TestCase(true)]
    public void Constant_lean_is_removed_from_the_swing(bool loops)
    {
        int frames = 24 * 4 + 1;
        (float[] speed, byte[] contacts) = Walk(frames);
        float[] strides = Swing.Strides(speed, contacts, Rate);
        var curve = new float[frames];
        float Wave(int f) => 5f * MathF.Sin(f / 24f * 2f * MathF.PI) + 2f * MathF.Sin(f / 12f * 2f * MathF.PI);
        for (int f = 0; f < frames; f++) curve[f] = 12f + Wave(f);
        float[] swing = Swing.Of(curve, strides, loops);
        for (int f = loops ? 0 : 24; f < (loops ? frames : frames - 24); f++) Assert.That(swing[f], Is.EqualTo(Wave(f)).Within(0.15f), $"frame {f}");
    }

    [Test]
    public void Changing_lean_is_not_detected_as_swing()
    {
        (float[] speed, byte[] contacts) = Walk(120);
        var curve = new float[120];
        for (int f = 0; f < 120; f++) curve[f] = f * 0.3f;
        foreach (float swing in Swing.Of(curve, Swing.Strides(speed, contacts, Rate), false)) Assert.That(MathF.Abs(swing), Is.LessThan(0.05f));
    }

    [Test]
    public void Stationary_swing_is_relative_to_the_average()
    {
        var curve = new float[90];
        for (int f = 0; f < 90; f++) curve[f] = 3f + (f < 45 ? 1f : -1f);
        float[] swing = Swing.Of(curve, new float[90], false);
        Assert.That(swing[0], Is.EqualTo(1f).Within(1e-4f));
        Assert.That(swing[89], Is.EqualTo(-1f).Within(1e-4f));
    }

    [Test]
    public void Yaw_trend_ignores_periodic_motion()
    {
        var swung = new float[60];
        for (int f = 28; f < 33; f++) swung[f] = 1.5f;
        foreach (float turn in YawTrend.Of(swung, Rate)) Assert.That(MathF.Abs(turn), Is.LessThan(0.8f));
        var stance = new float[60];
        for (int f = 30; f < 60; f++) stance[f] = 0.8f;
        float[] lasting = YawTrend.Of(stance, Rate);
        Assert.That(lasting[0], Is.EqualTo(0f).Within(1e-4f));
        Assert.That(lasting[59], Is.EqualTo(0.8f).Within(1e-3f));
        for (int f = 1; f < 60; f++) Assert.That((lasting[f] - lasting[f - 1]) * Rate, Is.LessThanOrEqualTo(4.01f));
    }

    sealed class Still : ITrajectory
    {
        public RootPose At(float time) => new(new Vector3(0f, 0f, 2f * time), 0f);
    }

    [Test]
    public void Search_starts_from_an_external_pose()
    {
        Database made = Made.Mixed(Made.Schema());
        var data = new MotionData(made, new RootPose[made.FrameCount], new byte[made.FrameCount], Array.Empty<MotionEvent>());
        Schema schema = data.Database.Schema;
        var matcher = new Matcher(data);
        // The pose of a frame in the middle of a clip is passed as an external pose.
        int frame = data.Database.Clips[0].Start + 20;
        var places = new Vector3[schema.Bones.Count];
        var speeds = new Vector3[schema.Bones.Count];
        for (int c = 0; c < schema.Channels.Count; c++)
        {
            Channel channel = schema.Channels[c];
            if (channel.Size != 3) continue;
            int at = schema.Offset(c);
            float Raw(int i) => data.Database.Rows[frame * schema.Stride + at + i] / data.Database.Scale[at + i] + data.Database.Mean[at + i];
            (channel.Kind == ChannelKind.BonePosition ? places : speeds)[channel.Bone] = new Vector3(Raw(0), Raw(1), Raw(2));
        }
        matcher.StartFrom(places, speeds, default);
        var row = new float[schema.Stride];
        Assert.That(matcher.Prepare(default, new Still(), default, row, out _), Is.True);
        for (int c = 0; c < schema.Channels.Count; c++)
        {
            Channel channel = schema.Channels[c];
            if (channel.Size != 3) continue;
            for (int i = 0; i < 3; i++)
                Assert.That(row[schema.Offset(c) + i], Is.EqualTo(data.Database.Rows[frame * schema.Stride + schema.Offset(c) + i]).Within(1e-3f));
        }
    }
}
