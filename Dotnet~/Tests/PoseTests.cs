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
    public void Body_does_not_flip_when_the_new_clip_turns_past_half_a_turn()
    {
        List<float[]> shown = Blended(t => Pose(0f, About(0f, 1f, 0f, 0f)), t => Pose(0f, About(0f, 1f, 0f, 2.6f + (t - 1f) * 6f)), 0.3f, 60);
        for (int i = 1; i < shown.Count; i++) Assert.That(Between(Rotation(shown[i]), Rotation(shown[i - 1])), Is.LessThan(0.5f), $"step {i}");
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
    public void Playback_rate_is_adapted_before_the_stride()
    {
        StrideWarpSettings settings = StrideWarpSettings.Default;
        Assert.That(Stride.Fit(new Vector2(0f, 4f), new Vector2(0f, 4.4f), settings).Playback, Is.EqualTo(1.1f).Within(1e-4f));
        Stride fast = Stride.Fit(new Vector2(0f, 4f), new Vector2(0f, 5.4f), settings);
        Assert.That(fast.Playback * fast.Length, Is.EqualTo(1.35f).Within(1e-4f));
        Assert.That(Stride.Fit(new Vector2(0f, 4f), default, settings).Playback, Is.EqualTo(1f));
        StrideWarpSettings late = settings;
        late.MinSpeed = 0.3f;
        Assert.That(Stride.Fit(new Vector2(0f, 2f), new Vector2(0f, 0.25f), settings).Length, Is.LessThan(1f));
        Assert.That(Stride.Fit(new Vector2(0f, 2f), new Vector2(0f, 0.25f), late).Length, Is.EqualTo(1f));
        // Slow for a moment in a turn: the clip keeps to its range. Three times as fast as all clips: it leaves it.
        Assert.That(Stride.Fit(new Vector2(0f, 0.5f), new Vector2(0f, 4f), settings).Playback, Is.EqualTo(1f + settings.Range).Within(1e-4f));
        Assert.That(Stride.Fit(new Vector2(0f, 4f), new Vector2(0f, 12f), settings, 1f / 3f).Playback, Is.EqualTo(3f / settings.MaxStrideScale).Within(1e-4f));
        Assert.That(Stride.Fit(new Vector2(0f, 2f), new Vector2(0f, 0.6f), settings, 1f / 0.3f).Playback, Is.EqualTo(0.3f / settings.MinStrideScale).Within(1e-4f));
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
    public void Path_continues_past_the_last_frame_at_its_speed()
    {
        var warped = new WarpedPath(Straight(40), new[] { new WarpMark(0, default), new WarpMark(20, new RootPose(new Vector3(0f, 0f, 3f), 0f), 12) });
        float step = warped.At(38f).Position.Z - warped.At(37f).Position.Z;
        Assert.That(warped.Beyond(38f, 0.6f).Position.Z - warped.At(38f).Position.Z, Is.EqualTo(step * 0.6f).Within(1e-4f));
        Assert.That(warped.Beyond(38f, 0f).Position, Is.EqualTo(warped.At(38f).Position));
    }

    [Test]
    public void Path_matches_the_entry_and_exit_speed()
    {
        var start = new RootPose(default, 0f);
        var warped = new WarpedPath(Straight(60), new[] { new WarpMark(0, start), new WarpMark(30, new RootPose(new Vector3(0f, 0f, 3f), 0f), 20) });
        Assert.That(warped.Rate(5f), Is.EqualTo(1f), "it keeps its own pace unless asked");
        // The clip runs at 3 metres a second.
        warped.MeetSpeeds(30f, 2.4f, 3.6f, 50, PathPaceSettings.Default);
        Assert.That(warped.Rate(0f), Is.EqualTo(0.8f).Within(1e-3f));
        Assert.That(warped.Rate(25f), Is.EqualTo(0.9f).Within(1e-3f), "between the speed of the character and that of the clip");
        Assert.That(warped.Rate(50f), Is.EqualTo(1.2f).Within(1e-3f));
        for (float f = 0.5f; f <= 60f; f += 0.5f) Assert.That(MathF.Abs(warped.Rate(f) - warped.Rate(f - 0.5f)), Is.LessThan(0.02f));
    }

    [TestCase(0.5f), TestCase(1f), TestCase(1.8f)]
    public void Pace_keeps_the_speed_on_a_shortened_or_extended_path(float stretched)
    {
        // The clip runs at 3 metres a second, and so does the character.
        var warped = new WarpedPath(Straight(60), new[] { new WarpMark(0, default), new WarpMark(30, new RootPose(new Vector3(0f, 0f, 1f + 2f * stretched), 0f), 10) });
        warped.MeetSpeeds(30f, 3f, 3f, 50, new PathPaceSettings(0.5f, 2.5f, 0f));
        float from = 3f * 20f / 30f, seconds = 0f;
        for (float f = 10f; f < 30f; f += warped.Rate(f) * 0.1f) seconds += 0.1f / 30f;
        Assert.That(2f * stretched / seconds, Is.EqualTo(3f).Within(0.25f));
        Assert.That(warped.Rate(20f), Is.EqualTo(from / (2f * stretched)).Within(0.02f));
        for (float f = 0.1f; f <= 60f; f += 0.1f) Assert.That(MathF.Abs(warped.Rate(f) - warped.Rate(f - 0.1f)), Is.LessThan(0.06f));
    }

    [Test]
    public void Parts_can_share_one_pace()
    {
        // The first part is shortened and the second one is extended.
        WarpedPath Warped() => new WarpedPath(Straight(60), new[] { new WarpMark(0, default), new WarpMark(20, new RootPose(new Vector3(0f, 0f, 1.5f), 0f), 5), new WarpMark(40, new RootPose(new Vector3(0f, 0f, 4.5f), 0f)) });
        WarpedPath own = Warped(), even = Warped();
        own.MeetSpeeds(30f, 3f, 3f, 50, PathPaceSettings.Default);
        even.MeetSpeeds(30f, 3f, 3f, 50, PathPaceSettings.Default, true);
        Assert.That(own.Rate(14f) - own.Rate(30f), Is.GreaterThan(0.5f));
        for (float f = 10f; f <= 39f; f += 0.5f) Assert.That(even.Rate(f), Is.EqualTo(even.Rate(20f)).Within(1e-4f), $"frame {f}");
        Assert.That(even.Rate(20f), Is.EqualTo(PathPace.Rate(35f / 30f, 4.1f, 3f, 3f, 0f, PathPaceSettings.Default)).Within(0.06f), "fitted to the speed at both ends");
    }

    [Test]
    public void Pace_stays_within_its_limits()
    {
        var settings = new PathPaceSettings(0.8f, 1.5f, 6f);
        Assert.That(PathPace.Rate(0.3f, 0.1f, 5f, 5f, 0f, settings), Is.EqualTo(1.5f));
        Assert.That(PathPace.Rate(0.3f, 0f, 5f, 5f, 0f, settings), Is.EqualTo(1.5f));
        Assert.That(PathPace.Rate(0.3f, 9f, 5f, 5f, 0f, settings), Is.EqualTo(0.8f));
        Assert.That(PathPace.Rate(0.3f, 0.1f, 5f, 5f, 5f, settings), Is.EqualTo(1.2f).Within(1e-4f), "it is not thrown up");
        Assert.That(PathPace.Rate(0.3f, 0.1f, 5f, 5f, 8f, settings), Is.EqualTo(1f), "a clip that is faster itself keeps its rate");
        Assert.That(PathPace.Rate(0.3f, 1f, 0f, 0f, 0f, settings), Is.EqualTo(1f));
    }

    [TestCase(3f, 1.25f), TestCase(4.8f, 1.5f), TestCase(2f, 1f)]
    public void Clip_is_not_accelerated_beyond_the_speed_of_the_character(float speed, float expected)
        => Assert.That(PathPace.Rate(1f, 1f, speed, speed * 0.5f, 0f, new PathPaceSettings(0.6f, 1.5f, 0f), speed / 2.4f), Is.EqualTo(expected).Within(1e-4f));

    [Test]
    public void Pause_of_a_clip_is_not_made_up_for()
    {
        // The clip hangs for half a second and moves on at 3 metres a second.
        var path = new RootPose[46];
        for (int i = 0; i <= 45; i++) path[i] = new RootPose(new Vector3(0f, 0f, 0.1f * Math.Max(0, i - 15)), 0f);
        var warped = new WarpedPath(path, new[] { new WarpMark(0, default), new WarpMark(20, path[20]), new WarpMark(40, path[40]) });
        warped.MeetSpeeds(30f, 3.6f, 3.6f, 45, PathPaceSettings.Default, true);
        for (float frame = 16f; frame <= 39f; frame++) Assert.That(3f * warped.Rate(frame), Is.LessThanOrEqualTo(3.6f + 0.05f), $"frame {frame}");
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
