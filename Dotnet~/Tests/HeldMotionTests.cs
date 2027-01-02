using System.Numerics;
using NUnit.Framework;

namespace Posefinder.Tests;

public class HeldMotionTests
{
    const float Dt = 1f / 60f;
    static readonly Vector3 Chest = new(0f, 1.3f, 0f), Balance = new(0f, 0f, 0.5f);
    static readonly HoldStyle Loose = new(HoldAnchor.Pose, 0f, 0f);

    sealed class Man
    {
        public HeldMotion Motion;
        public Vector3 At, Hand = new(0.15f, 1.1f, 0.4f);
        public float Yaw;
        public Placement Shown, Pose;

        public void Step(Vector3 velocity, float weight, HoldStyle style, float swing = 0.3f, float dt = Dt)
        {
            At += velocity * dt;
            Quaternion facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, Yaw);
            var root = new Placement(At, facing);
            Pose = root.Then(new Placement(Hand, Quaternion.Identity));
            Shown = Motion.Step(Pose, style.Anchor == HoldAnchor.Pose ? Pose : root, root.ToWorld(Chest), Balance, At, velocity, weight, swing, style, 1f, dt);
        }

        public float Off => Vector3.Distance(Shown.ToWorld(Balance), Pose.ToWorld(Balance));
        public float Ahead => Shown.ToWorld(Balance).Z - Pose.ToWorld(Balance).Z;
    }

    [Test]
    public void Object_without_weight_follows_the_pose_exactly()
    {
        var man = new Man();
        for (int i = 0; i < 120; i++)
        {
            man.Yaw += i > 60 ? 0.1f : 0f;
            man.Step(new Vector3(0f, 0f, i > 30 && i < 90 ? 5f : 0f), 0f, Loose);
            Assert.That(man.Off, Is.LessThan(1e-5f));
        }
    }

    [Test]
    public void Object_trails_on_a_start_and_swings_past_on_a_stop()
    {
        var man = new Man();
        for (int i = 0; i < 60; i++) man.Step(default, 1f, Loose);
        Assert.That(man.Off, Is.LessThan(1e-3f));
        float back = 0f, front = 0f;
        for (int i = 0; i < 20; i++)
        {
            man.Step(new Vector3(0f, 0f, 5f), 1f, Loose);
            back = MathF.Min(back, man.Ahead);
        }
        for (int i = 0; i < 180; i++) man.Step(new Vector3(0f, 0f, 5f), 1f, Loose);
        Assert.That(man.Off, Is.LessThan(5e-3f), "a constant velocity does not displace the object");
        for (int i = 0; i < 20; i++)
        {
            man.Step(default, 1f, Loose);
            front = MathF.Max(front, man.Ahead);
        }
        Assert.That(back, Is.LessThan(-0.05f));
        Assert.That(front, Is.GreaterThan(0.05f));
    }

    [Test]
    public void Heavier_object_trails_further_in_a_turn()
    {
        float Trail(float weight)
        {
            var man = new Man();
            for (int i = 0; i < 40; i++)
            {
                man.Yaw += 0.05f;
                man.Step(default, weight, Loose);
            }
            return man.Off;
        }
        Assert.That(Trail(0.5f), Is.GreaterThan(Trail(0.1f) * 1.5f));
        Assert.That(Trail(1f), Is.GreaterThan(Trail(0.5f) * 1.2f));
    }

    [Test]
    public void Firm_hold_suppresses_the_weight()
    {
        var man = new Man();
        for (int i = 0; i < 90; i++)
        {
            man.Yaw += 0.08f;
            man.Step(new Vector3(0f, 0f, i % 30 < 15 ? 6f : 0f), 1f, HoldStyle.Aim);
            Assert.That(man.Off, Is.LessThan(1e-4f));
        }
    }

    [TestCase(1f, 0.004f), TestCase(0.5f, 0.018f), TestCase(0f, 0.031f)]
    public void Steady_hold_removes_the_steps(float steadiness, float most)
    {
        var man = new Man();
        Vector3 hand = man.Hand;
        float low = 9f, high = 0f;
        for (int i = 0; i < 300; i++)
        {
            man.Hand = hand + new Vector3(0f, 0.03f * MathF.Sin(i * Dt * 2f * MathF.PI * 2.8f), 0f);
            man.Step(new Vector3(0f, 0f, 3f), 0f, new HoldStyle(HoldAnchor.Body, steadiness, 0f));
            if (i < 120) continue;
            low = MathF.Min(low, man.Shown.Position.Y);
            high = MathF.Max(high, man.Shown.Position.Y);
        }
        Assert.That((high - low) / 2f, Is.LessThan(most).And.GreaterThan(most * 0.4f - 0.002f));
    }

    [Test]
    public void Change_of_the_anchor_does_not_cause_a_jump()
    {
        var man = new Man();
        Vector3 hand = man.Hand, last = default;
        float most = 0f;
        for (int i = 0; i < 400; i++)
        {
            man.Hand = hand + new Vector3(0f, 0.03f * MathF.Sin(i * Dt * 2f * MathF.PI * 2.8f), 0f);
            man.Yaw += 0.02f;
            HoldAnchor anchor = (i / 37 % 3) switch { 0 => HoldAnchor.Pose, 1 => HoldAnchor.Body, _ => HoldAnchor.Aim };
            man.Step(new Vector3(0f, 0f, 3f), 0.6f, new HoldStyle(anchor, 1f, 0f));
            Vector3 at = man.Shown.Position - man.At;
            if (i > 0) most = MathF.Max(most, Vector3.Distance(at, last));
            last = at;
        }
        Assert.That(most, Is.LessThan(0.025f));
    }

    [Test]
    public void Result_hardly_depends_on_the_frame_rate()
    {
        float Trail(int rate)
        {
            var man = new Man();
            for (int i = 0; i < rate; i++) man.Step(default, 0.8f, Loose, dt: 1f / rate);
            for (int i = 0; i < rate / 5; i++) man.Step(new Vector3(0f, 0f, 5f), 0.8f, Loose, dt: 1f / rate);
            return man.Ahead;
        }
        Assert.That(Trail(30), Is.EqualTo(Trail(240)).Within(0.02f));
    }
}
