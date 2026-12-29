using System.Numerics;
using NUnit.Framework;

namespace Posefinder.Tests;

public unsafe class PoseTests
{
    const int Width = PoseLayout.Joints + 2;

    static float[] Pose(float value, Quaternion rotation)
    {
        var pose = new float[Width];
        Array.Fill(pose, value);
        (pose[3], pose[4], pose[5], pose[6]) = (rotation.X, rotation.Y, rotation.Z, rotation.W);
        return pose;
    }

    static Quaternion Rotation(float[] pose) => new(pose[3], pose[4], pose[5], pose[6]);
    static float Between(Quaternion a, Quaternion b) => 2f * MathF.Acos(MathF.Min(1f, MathF.Abs(Quaternion.Dot(a, b))));
    static Quaternion About(float x, float y, float z, float angle) => Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(x, y, z)), angle);

    [Test]
    public void Packed_pose_is_restored()
    {
        var random = new Random(1);
        var clips = new[] { new float[Width * 30], new float[Width * 20] };
        foreach (float[] clip in clips)
            for (int row = 0; row < clip.Length; row += Width)
            {
                Quaternion q = About(1f, 2f, 0.5f, row * 0.01f) * (random.Next(2) == 0 ? 1f : -1f);
                float[] pose = Pose(random.NextSingle() * 2f - 1f, q);
                pose.CopyTo(clip, row);
            }
        float[] before = (float[])clips[1].Clone();
        PoseTable table = PoseTable.Pack(Width, clips);
        Assert.That(table.FrameCount, Is.EqualTo(50));
        var found = new float[Width];
        fixed (ushort* values = table.Values)
        fixed (float* min = table.Min, step = table.Step, at = found)
            new PoseView { Values = values, Min = min, Step = step, Width = Width }.Sample(37, 38, 0f, at);
        float[] expected = before.AsSpan(7 * Width, Width).ToArray();
        Assert.That(Between(Rotation(found), Rotation(expected)), Is.LessThan(1e-3f));
        Assert.That(found[Width - 1], Is.EqualTo(expected[Width - 1]).Within(1e-4f));
    }

    [Test]
    public void Rotation_difference_restores_the_target()
    {
        Quaternion a = About(1f, 0f, 2f, 0.7f), b = About(0f, 1f, 1f, -1.9f);
        float* from = stackalloc float[] { a.X, a.Y, a.Z, a.W };
        float* to = stackalloc float[] { b.X, b.Y, b.Z, b.W };
        float* turn = stackalloc float[3];
        PoseMath.Turn(from, to, turn);
        Quaternion expected = b * Quaternion.Conjugate(a);
        Assert.That(new Vector3(turn[0], turn[1], turn[2]).Length(), Is.EqualTo(Between(expected, Quaternion.Identity)).Within(1e-4f));
        PoseMath.Rotate(from, turn, 1f);
        Assert.That(Between(new Quaternion(from[0], from[1], from[2], from[3]), b), Is.LessThan(2e-3f));
    }

    static List<float[]> Blended(Func<float, float[]> before, Func<float, float[]> after, float duration, int steps)
    {
        const float dt = 1f / 60f;
        var shown = new List<float[]>();
        var memory = new float[PoseBlend.Memory(Width)];
        fixed (float* at = memory)
        {
            var blend = new PoseBlend(at, Width);
            for (int i = 0; i < steps * 2; i++)
            {
                float[] pose = i < steps ? before(i * dt) : after(i * dt);
                if (i == steps) blend.Cut(duration);
                fixed (float* p = pose) blend.Step(p, dt);
                shown.Add(pose);
            }
        }
        return shown;
    }

    [Test]
    public void Transition_is_continuous_and_converges()
    {
        List<float[]> shown = Blended(t => Pose(t * 2f, About(0f, 1f, 0f, t)), t => Pose(-1f, About(1f, 0f, 0f, 1f)), 0.3f, 60);
        for (int i = 1; i < shown.Count; i++)
        {
            Assert.That(MathF.Abs(shown[i][0] - shown[i - 1][0]), Is.LessThan(0.3f), $"step {i}");
            Assert.That(Between(Rotation(shown[i]), Rotation(shown[i - 1])), Is.LessThan(0.2f), $"step {i}");
        }
        Assert.That(shown[^1][0], Is.EqualTo(-1f));
        Assert.That(MathF.Abs(shown[60][0] - shown[59][0] - 2f / 60f), Is.LessThan(0.05f), "the old motion goes on right after the cut");
    }

    [Test]
    public void Locked_foot_keeps_its_position()
    {
        var settings = FootLockSettings.Default;
        var foot = new FootLock();
        Vector3 first = default;
        for (int i = 0; i < 20; i++)
        {
            Vector3 drawn = foot.Step(new Vector3(i * 0.005f, 0.02f, 0f), true, 0f, 1f / 60f, settings);
            if (i == 0) first = drawn;
            Assert.That(drawn, Is.EqualTo(first));
        }
    }

    [Test]
    public void Released_foot_returns_continuously()
    {
        var settings = FootLockSettings.Default;
        var foot = new FootLock();
        Vector3 last = default;
        for (int i = 0; i < 120; i++)
        {
            bool contact = i < 60;
            var clip = new Vector3(MathF.Min(i, 60) * 0.02f, contact ? 0f : 0.1f, 0f);
            Vector3 drawn = foot.Step(clip, contact, 0f, 1f / 60f, settings);
            if (i > 0) Assert.That(new Vector2(drawn.X - last.X, drawn.Z - last.Z).Length(), Is.LessThan(0.06f), $"step {i}");
            last = drawn;
        }
        Assert.That(Vector3.Distance(last, new Vector3(1.2f, 0.1f, 0f)), Is.LessThan(1e-5f));
    }

    [Test]
    public void Locked_foot_keeps_its_rotation()
    {
        var foot = new FootLock();
        for (int i = 0; i < 30; i++) foot.Step(default, true, 0.01f, 1f / 60f, FootLockSettings.Default);
        Assert.That(foot.Twist, Is.EqualTo(-0.29f).Within(1e-4f));
        for (int i = 0; i < 90; i++) foot.Step(default, true, 0.01f, 1f / 60f, FootLockSettings.Default);
        Assert.That(foot.Twist, Is.EqualTo(-40f * MathF.PI / 180f).Within(1e-4f));
        for (int i = 0; i < 10; i++) foot.Step(default, false, 0.01f, 1f / 60f, FootLockSettings.Default);
        Assert.That(foot.Twist, Is.EqualTo(0f).Within(1e-4f));
    }

    [Test]
    public void Moving_foot_is_not_locked()
    {
        var foot = new FootLock();
        foot.Step(default, false, 0f, 1f / 60f, FootLockSettings.Default);
        foot.Step(new Vector3(0f, 0f, 0.05f), true, 0f, 1f / 60f, FootLockSettings.Default);
        Assert.That(foot.Planted, Is.False);
        foot.Step(new Vector3(0f, 0f, 0.055f), true, 0f, 1f / 60f, FootLockSettings.Default);
        Assert.That(foot.Planted, Is.True);
    }

    [Test]
    public void Playback_rate_is_adapted_before_the_stride()
    {
        StrideWarpSettings settings = StrideWarpSettings.Default;
        Assert.That(Stride.Fit(new Vector2(0f, 4f), new Vector2(0f, 4.4f), settings).Playback, Is.EqualTo(1.1f).Within(1e-4f));
        Stride fast = Stride.Fit(new Vector2(0f, 4f), new Vector2(0f, 5.4f), settings);
        Assert.That(fast.Playback * fast.Length, Is.EqualTo(1.35f).Within(1e-4f));
        Assert.That(Stride.Fit(new Vector2(0f, 4f), default, settings).Playback, Is.EqualTo(1f));
    }

    [Test]
    public void Stride_is_rotated_by_the_smaller_angle()
    {
        Stride right = Stride.Fit(new Vector2(0f, 4f), new Vector2(2f, 3.4f), StrideWarpSettings.Default);
        Assert.That(right.Turn, Is.GreaterThan(0.4f));
        Vector3 foot = right.Apply(new Vector3(0f, 0f, 0.5f), default, new Vector2(0f, 4f));
        Assert.That(foot.X, Is.GreaterThan(0f));
        Stride back = Stride.Fit(new Vector2(0.1f, -4f), new Vector2(-0.1f, -4f), StrideWarpSettings.Default);
        Assert.That(MathF.Abs(back.Turn), Is.LessThan(0.1f));
    }

    [Test]
    public void Contacts_are_detected()
    {
        var foot = new Vector3[40];
        for (int i = 0; i < 40; i++) foot[i] = i < 15 ? new Vector3(0f, 0.1f, 0f) : new Vector3(0f, 0.1f + 0.2f * MathF.Sin((i - 15) * 0.12f), (i - 15) * 0.1f);
        bool[] stands = Contacts.Measure(foot, 30f);
        Assert.That(stands[..13], Is.All.True);
        Assert.That(stands[17..], Is.All.False);
    }

    [TestCase(0.6f), TestCase(1f), TestCase(1.4f)]
    public void Warped_path_passes_through_the_marks(float height)
    {
        var path = new RootPose[41];
        for (int i = 0; i <= 40; i++)
        {
            float up = i < 10 ? 0f : i < 20 ? (i - 10) * 0.1f : i < 28 ? 1f : MathF.Max(0f, 1f - (i - 28) * 0.1f);
            path[i] = new RootPose(new Vector3(0f, up, i * 0.1f), 0f);
        }
        var start = new RootPose(new Vector3(5f, 0f, 2f), 1.2f);
        RootPose edge = start.Then(new RootPose(new Vector3(0.1f, height, 2.3f), 0.1f)), floor = start.Then(new RootPose(new Vector3(0.2f, 0f, 4.4f), 0.1f));
        var warped = new WarpedPath(path, new[] { new WarpMark(0, start), new WarpMark(20, edge), new WarpMark(38, floor) });
        Assert.That(Vector3.Distance(warped.At(20).Position, edge.Position), Is.LessThan(1e-4f));
        Assert.That(Vector3.Distance(warped.At(38).Position, floor.Position), Is.LessThan(1e-4f));
        Assert.That(warped.At(38).Yaw, Is.EqualTo(floor.Yaw).Within(1e-4f));
        Assert.That(warped.At(9).Position.Y, Is.EqualTo(0f).Within(1e-4f), "it does not float before it jumps");
        for (float f = 0.5f; f <= 40f; f += 0.5f)
            Assert.That(Vector3.Distance(warped.At(f).Position, warped.At(f - 0.5f).Position), Is.LessThan(0.15f), $"frame {f}");
    }

    static RootPose[] Straight(int frames)
    {
        var path = new RootPose[frames + 1];
        for (int i = 0; i <= frames; i++) path[i] = new RootPose(new Vector3(0f, 0f, i * 0.1f), 0f);
        return path;
    }

    [Test]
    public void Path_is_unchanged_outside_of_the_warp_range()
    {
        var start = new RootPose(new Vector3(1f, 0f, 1f), 0f);
        var warped = new WarpedPath(Straight(40), new[] { new WarpMark(0, start), new WarpMark(20, new RootPose(new Vector3(1f, 0.5f, 3.4f), 0f), 12) });
        for (int i = 0; i <= 12; i++) Assert.That(Vector3.Distance(warped.At(i).Position, new Vector3(1f, 0f, 1f + i * 0.1f)), Is.LessThan(1e-4f), $"frame {i}");
        Assert.That(warped.At(16).Position.Z, Is.GreaterThan(2.61f).And.LessThan(3.4f));
        Assert.That(Vector3.Distance(warped.At(20).Position, new Vector3(1f, 0.5f, 3.4f)), Is.LessThan(1e-4f));
        Assert.That(warped.At(30).Position.Z, Is.EqualTo(4.4f).Within(1e-4f), "after the mark it goes on as captured");
    }

    [Test]
    public void Path_matches_the_entry_and_exit_speed()
    {
        var start = new RootPose(default, 0f);
        var warped = new WarpedPath(Straight(60), new[] { new WarpMark(0, start), new WarpMark(30, new RootPose(new Vector3(0f, 0f, 3f), 0f), 20) });
        Assert.That(warped.Rate(5f), Is.EqualTo(1f), "it keeps its own pace unless asked");
        // The clip runs at 3 metres a second.
        warped.MeetSpeeds(30f, 2.4f, 3.6f, 50);
        Assert.That(warped.Rate(0f), Is.EqualTo(0.8f).Within(1e-3f));
        Assert.That(warped.Rate(25f), Is.EqualTo(1f));
        Assert.That(warped.Rate(50f), Is.EqualTo(1.2f).Within(1e-3f));
        for (float f = 0.5f; f <= 60f; f += 0.5f) Assert.That(MathF.Abs(warped.Rate(f) - warped.Rate(f - 0.5f)), Is.LessThan(0.02f));
    }

    /// <summary>Runs at 0.1 m per frame with a pause of ten frames.</summary>
    static WarpedPath RunStandRun()
    {
        var path = new RootPose[51];
        for (int i = 0; i <= 50; i++) path[i] = new RootPose(new Vector3(0f, 0f, 0.1f * (i <= 20 ? i : i <= 30 ? 20 : i - 10)), 0f);
        return new WarpedPath(path, new[] { new WarpMark(0, new RootPose(new Vector3(3f, 0f, 7f), 0.6f)) });
    }

    [TestCase(0.35f), TestCase(0.7f), TestCase(1f), TestCase(1.6f)]
    public void Playback_follows_the_simulated_position(float pace)
    {
        WarpedPath path = RunStandRun();
        float frame = 0f;
        for (int i = 1; i * pace <= 20f; i++)
        {
            frame = path.Follow(path.At(i * pace).Position, frame, 1f);
            Assert.That(frame, Is.EqualTo(i * pace).Within(0.01f));
        }
    }

    [Test]
    public void Stationary_path_is_played_at_the_captured_rate()
    {
        WarpedPath path = RunStandRun();
        float frame = 20f;
        for (int i = 1; i <= 9; i++)
        {
            frame = path.Follow(path.At(20f).Position, frame, 1f);
            Assert.That(frame, Is.EqualTo(20f + i).Within(0.01f));
        }
    }

    [Test]
    public void Playback_rate_is_limited()
    {
        WarpedPath path = RunStandRun();
        Assert.That(path.Follow(path.At(2f).Position, 10f, 1f), Is.EqualTo(10.2f).Within(1e-4f), "the body fell back");
        Assert.That(path.Follow(path.At(18f).Position, 10f, 1f), Is.EqualTo(12f).Within(1e-4f), "the body was moved ahead");
        Assert.That(path.Follow(path.At(50f).Position + Vector3.UnitZ, 49.5f, 1f), Is.EqualTo(50f).Within(1e-4f), "the clip ends");
    }
}
