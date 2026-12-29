using System.Numerics;
using NUnit.Framework;

namespace Posefinder.Tests;

public class BakeTests
{
    static float[] Raw(Database db, int frame, int channel)
    {
        int offset = db.Schema.Offset(channel);
        var raw = new float[db.Schema.Channels[channel].Size];
        for (int i = 0; i < raw.Length; i++)
            raw[i] = db.Rows[frame * db.Schema.Stride + offset + i] / db.Scale[offset + i] + db.Mean[offset + i];
        return raw;
    }

    static Database Two(params Channel[] channels) => DatabaseBuilder.Build(new Schema(Made.Bones, channels),
        new[] { Made.Walk("slow", 1f, 0.5f), Made.Walk("fast", 3f, -1f) });

    [Test]
    public void Yaw_difference_wraps_at_half_a_turn()
    {
        const float degree = MathF.PI / 180f;
        RootPose step = new RootPose(default, -178f * degree).To(new RootPose(default, 180f * degree));
        Assert.That(step.Yaw, Is.EqualTo(-2f * degree).Within(1e-4f));
    }

    [Test]
    public void Trajectory_is_relative_to_the_root()
    {
        Database db = DatabaseBuilder.Build(new Schema(Made.Bones, new[] { Channel.TrajectoryPosition(0.5f, 1f) }),
            new[] { Made.Walk("ahead", 2f), Made.Walk("right", 2f, drift: MathF.PI / 2f) });
        Assert.That(Raw(db, 10, 0), Is.EqualTo(new[] { 0f, 1f }).Within(1e-3f));
        Assert.That(Raw(db, 71, 0), Is.EqualTo(new[] { 1f, 0f }).Within(1e-3f));
    }

    [Test]
    public void Features_are_independent_of_the_capture_position_and_yaw()
    {
        Schema schema = Made.Schema();
        Clip Turned(float speed, float turn) => Made.Walk("t", speed, turn, 0.4f, from: new RootPose(new Vector3(30f, 0f, -12f), 2.1f));
        Database a = DatabaseBuilder.Build(schema, new[] { Made.Walk("a", 2f, 0.7f, 0.4f), Made.Walk("b", 4f, -1f, 0.4f) });
        Database b = DatabaseBuilder.Build(schema, new[] { Turned(2f, 0.7f), Turned(4f, -1f) });
        Assert.That(b.Rows, Is.EqualTo(a.Rows).Within(2e-3f));
    }

    [Test]
    public void Trajectory_of_a_loop_continues_beyond_its_ends()
    {
        Clip circle = Made.Walk("circle", 2f, 1f, loops: true);
        Clip longer = Made.Walk("longer", 2f, 1f, frames: 400);
        foreach (float frame in new[] { 75f, 119.5f, 200f })
        {
            Assert.That(Vector3.Distance(circle.RootAt(frame).Position, longer.RootAt(frame).Position), Is.LessThan(2e-3f), $"frame {frame}");
            Assert.That(circle.RootAt(frame).Yaw, Is.EqualTo(longer.RootAt(frame).Yaw).Within(1e-3f));
        }
        RootPose later = longer.RootAt(50f), before = circle.RootAt(-10f);
        RootPose expected = longer.RootAt(60f).To(later);
        RootPose found = circle.RootAt(0f).To(before);
        Assert.That(Vector3.Distance(found.Position, expected.Position), Is.LessThan(2e-3f));
    }

    [Test]
    public void Trajectory_of_a_clip_is_extrapolated_beyond_its_end()
    {
        Clip clip = Made.Walk("ends", 3f);
        Assert.That(clip.RootAt(75f).Position.Z, Is.EqualTo(7.5f).Within(1e-3f));
        Assert.That(clip.RootAt(-15f).Position.Z, Is.EqualTo(-1.5f).Within(1e-3f));
    }

    [Test]
    public void Channels_are_normalized_to_their_weight()
    {
        Database db = Two(Channel.BonePosition(1, 1f), Channel.TrajectoryPosition(0.5f, 4f));
        for (int c = 0; c < 2; c++)
        {
            int offset = db.Schema.Offset(c), size = db.Schema.Channels[c].Size;
            double sum = 0;
            for (int frame = 0; frame < db.FrameCount; frame++)
                for (int i = offset; i < offset + size; i++) sum += Math.Pow(db.Rows[frame * db.Schema.Stride + i], 2);
            Assert.That(sum / db.FrameCount / size, Is.EqualTo(db.Schema.Channels[c].Weight).Within(1e-2));
        }
    }

    [Test]
    public void Constant_channel_has_no_influence()
    {
        Database db = DatabaseBuilder.Build(new Schema(Made.Bones, new[] { Channel.TrajectoryFacing(0.5f, 1f), Channel.RootVelocity(1f) }),
            new[] { Made.Walk("a", 1f), Made.Walk("b", 2f) });
        Assert.That(db.Scale[0], Is.Zero);
        Assert.That(db.Rows, Has.None.NaN);
    }

    [Test]
    public void Tags_are_assigned_per_frame_and_the_tail_is_excluded()
    {
        Database db = DatabaseBuilder.Build(Made.Schema(), new[]
        {
            Made.Walk("first", 1f), Made.Walk("second", 2f, tags: new[] { new TagRange(2, 5, 9), new TagRange(4, 9, 12) }),
        });
        Assert.That(db.Tags[61 + 4], Is.Zero);
        Assert.That(db.Tags[61 + 5], Is.EqualTo(2));
        Assert.That(db.Tags[61 + 9], Is.EqualTo(6));
        Assert.That(db.Tags[61 + 12], Is.EqualTo(4));
        Assert.That(db.Tags[60] & Database.NoEntry, Is.Not.Zero);
        Assert.That(db.Tags[53] & Database.NoEntry, Is.Zero);
        Assert.That(db.ClipAt(60), Is.EqualTo(0));
        Assert.That(db.ClipAt(61), Is.EqualTo(1));
    }
}
