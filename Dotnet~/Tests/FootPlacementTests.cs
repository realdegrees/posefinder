using System;
using System.Numerics;
using NUnit.Framework;

namespace Posefinder.Tests
{
    public class FootPlacementTests
    {
        const float Sole = 0.09f, Dt = 1f / 60f;

        static FootPose Foot(float x, float z, float up = 0f) => new FootPose { Ankle = new Vector3(x, Sole + up, z), Toes = new Vector3(x, up + 0.002f, z + 0.2f) };

        /// <summary>A character that stands for a second on a ground.</summary>
        static FootPlacement Stand(Func<float, float> ground, Vector3 normal, float leftUp = 0f, float root = 0f, float seconds = 1f, FootPlacementSettings? settings = null)
        {
            var feet = new FootPlacement();
            FootPose left = Foot(-0.1f, 0.25f, leftUp), right = Foot(0.1f, -0.25f);
            left.Ankle.Y += root; left.Toes.Y += root; right.Ankle.Y += root; right.Toes.Y += root;
            FootGround Under(FootPose foot) => FootGround.Under(in foot, true, ground(foot.Ankle.Z), normal, true, ground(foot.Toes.Z), normal);
            for (float t = 0f; t < seconds; t += Dt)
                feet.Step(new FootPlacementInput
                {
                    DeltaTime = Dt, Active = true, Root = root, LeftPlane = root, RightPlane = root, Sole = Sole, Left = left, Right = right, LeftGround = Under(left),
                    RightGround = Under(right),
                }, settings ?? FootPlacementSettings.Default);
            return feet;
        }

        [Test]
        public void Flat_ground_changes_nothing()
        {
            FootPlacement feet = Stand(_ => 0f, Vector3.UnitY);
            Assert.That(feet.Drop, Is.EqualTo(0f));
            Assert.That(feet.Left.Offset, Is.EqualTo(Vector3.Zero));
            Assert.That(feet.Right.North, Is.EqualTo(0f));
        }

        [Test]
        public void On_a_slope_the_pelvis_is_lowered_to_the_lower_foot()
        {
            const float slope = 0.4f;
            FootPlacement feet = Stand(z => z * slope, Vector3.Normalize(new Vector3(0f, 1f, -slope)), seconds: 3f);
            Assert.That(feet.Drop, Is.EqualTo(0.25f * slope).Within(0.010f));
            Assert.That(feet.Left.Offset.Y, Is.EqualTo(0.25f * slope).Within(0.010f));
            Assert.That(feet.Right.Offset.Y, Is.EqualTo(-0.25f * slope).Within(0.010f));
            Assert.That(feet.Left.North, Is.EqualTo(MathF.Atan(slope) * 180f / MathF.PI).Within(0.100f));
        }

        [Test]
        public void The_effect_begins_within_its_time()
        {
            FootPlacementSettings slow = FootPlacementSettings.Default;
            (slow.BlendIn, slow.PelvisHalfLife) = (2f, 0f);
            Vector3 normal = Vector3.Normalize(new Vector3(0f, 1f, -0.4f));
            Assert.That(Stand(z => z * 0.4f, normal, seconds: 1f, settings: slow).Drop, Is.EqualTo(0.05f).Within(0.01f));
            Assert.That(Stand(z => z * 0.4f, normal, seconds: 3f, settings: slow).Drop, Is.EqualTo(0.1f).Within(0.01f));
        }

        [Test]
        public void On_stairs_the_pelvis_is_lowered_by_the_whole_step()
        {
            FootPlacement feet = Stand(z => z > 0f ? 0f : -0.2f, Vector3.UnitY, seconds: 3f);
            Assert.That(feet.Drop, Is.EqualTo(0.2f).Within(0.010f));
            Assert.That(feet.Left.Offset.Y, Is.EqualTo(0f).Within(0.010f));
            Assert.That(feet.Right.Offset.Y, Is.EqualTo(-0.2f).Within(0.010f));
        }

        [Test]
        public void A_foot_in_the_air_does_not_lower_the_pelvis()
            => Assert.That(Stand(z => z > 0f ? -0.2f : 0f, Vector3.UnitY, leftUp: 0.25f).Drop, Is.EqualTo(0f));

        [Test]
        public void Ground_out_of_reach_is_ignored()
        {
            FootPlacement feet = Stand(z => z > 0f ? -2f : 0f, Vector3.UnitY);
            Assert.That(feet.Drop, Is.EqualTo(0f));
            Assert.That(feet.Left.Offset.Y, Is.EqualTo(0f).Within(0.001f));
        }

        [Test]
        public void The_limit_of_the_pelvis_is_kept()
        {
            FootPlacementSettings settings = FootPlacementSettings.Default;
            settings.MaxDrop = 0.1f;
            Assert.That(Stand(z => z > 0f ? 0f : -0.15f, Vector3.UnitY, settings: settings).Drop, Is.InRange(0.03f, 0.1f));
        }

        [Test]
        public void The_sole_does_not_go_below_the_ground()
            => Assert.That(Stand(z => z > 0f ? 0.3f : 0f, Vector3.UnitY).Left.Offset.Y, Is.EqualTo(0.3f).Within(0.001f));

        /// <summary>A leg of 0.82 m whose foot is on the ground below a hip at this height, on ground that is higher by <paramref name="rise"/>.</summary>
        static (PlacedFoot foot, float length) Bent(float hip, float rise, float share, float ahead = 0f, float drop = 0f)
        {
            FootPlacementSettings settings = FootPlacementSettings.Default;
            (settings.MinLegLength, settings.BlendIn, settings.PelvisHalfLife) = (share, 0f, 0f);
            FootPose left = Foot(-0.1f, ahead), right = Foot(0.1f, 0f);
            (left.Hip, left.LegLength, right.Hip, right.LegLength) = (new Vector3(-0.1f, hip, 0f), 0.82f, new Vector3(0.1f, hip, 0f), 0.82f);
            var feet = new FootPlacement();
            FootGround Under(FootPose foot, float height) => FootGround.Under(in foot, true, height, Vector3.UnitY, true, height, Vector3.UnitY);
            var input = new FootPlacementInput { DeltaTime = Dt, Active = true, Sole = Sole, Left = left, Right = right, LeftGround = Under(left, rise), RightGround = Under(right, -drop) };
            for (int i = 0; i < 60; i++) feet.Step(in input, in settings);
            return (feet.Left, Vector3.Distance(left.Ankle + feet.Left.Offset, left.Hip - Vector3.UnitY * feet.Drop));
        }

        [Test]
        public void A_leg_is_not_bent_too_far()
        {
            Assert.That(Bent(0.65f, 0.45f, 0f).length, Is.EqualTo(0.11f).Within(0.001f));
            Assert.That(Bent(0.65f, 0.45f, 0.26f).length, Is.EqualTo(0.26f * 0.82f).Within(0.001f));
            Assert.That(Bent(0.65f, 0.45f, 0.26f, ahead: 0.1f).length, Is.EqualTo(0.26f * 0.82f).Within(0.001f));
            Assert.That(Bent(0.65f, 0.2f, 0.26f, drop: 0.25f).length, Is.EqualTo(0.26f * 0.82f).Within(0.002f));
        }

        [Test]
        public void A_leg_that_is_long_enough_is_not_limited()
        {
            Assert.That(Bent(0.85f, 0.3f, 0.26f).foot.Offset, Is.EqualTo(Bent(0.85f, 0.3f, 0f).foot.Offset));
            Assert.That(Bent(0.5f, 0.45f, 0.26f, ahead: 0.3f).foot.Offset, Is.EqualTo(Bent(0.5f, 0.45f, 0f, ahead: 0.3f).foot.Offset));
        }

        [Test]
        public void A_clip_that_bends_the_leg_farther_keeps_its_pose()
        {
            Assert.That(Bent(0.25f, 0f, 0.26f).foot.Offset, Is.EqualTo(Vector3.Zero));
            Assert.That(Bent(0.25f, 0.2f, 0.26f).length, Is.EqualTo(0.16f).Within(0.001f));
        }

        [Test]
        public void The_limit_begins_gradually()
        {
            float before = Bent(0.65f, 0.3f, 0.26f).foot.Offset.Y;
            for (float rise = 0.301f; rise < 0.45f; rise += 0.001f)
            {
                float now = Bent(0.65f, rise, 0.26f).foot.Offset.Y;
                Assert.That(now - before, Is.InRange(-0.0001f, 0.0015f));
                before = now;
            }
        }

        [Test]
        public void A_swinging_foot_rises_before_the_edge()
        {
            var feet = new FootPlacement();
            FootPose right = Foot(0.1f, 0f);
            float before = 0f;
            for (int i = 0; i <= 30; i++)
            {
                float through = i / 30f, z = -0.4f + 0.8f * through;
                FootPose left = Foot(-0.1f, z, 0.1f * MathF.Sin(through * MathF.PI));
                float under = z > 0f ? 0.2f : 0f;
                feet.Step(new FootPlacementInput
                {
                    DeltaTime = Dt, Active = true, Sole = Sole, Left = left, Right = right,
                    LeftGround = FootGround.Under(in left, true, under, Vector3.UnitY, true, z + 0.2f > 0f ? 0.2f : 0f, Vector3.UnitY),
                    RightGround = FootGround.Under(in right, true, 0f, Vector3.UnitY, true, 0f, Vector3.UnitY),
                    LeftStep = new FootStep { Known = true, Stands = i == 0, Lands = (30 - i) * Dt, LandHit = true, LandHeight = 0.2f },
                    RightStep = new FootStep { Known = true, Stands = true },
                }, FootPlacementSettings.Default);
                float height = left.Ankle.Y + feet.Left.Offset.Y - Sole;
                if (z is > -0.05f and < 0f) Assert.That(height > 0.1f, $"only {height} m up in front of the edge");
                if (i > 8) Assert.That(MathF.Abs(height - before) < 0.05f, $"jumps by {height - before} m");
                before = height;
            }
            Assert.That(before, Is.EqualTo(0.2f).Within(0.010f));
        }

        [Test]
        public void The_effect_is_blended_out()
        {
            FootPlacement feet = Stand(z => z > 0f ? 0f : -0.2f, Vector3.UnitY);
            var input = new FootPlacementInput { DeltaTime = Dt, Quick = true, Sole = Sole, Left = Foot(-0.1f, 0.25f), Right = Foot(0.1f, -0.25f) };
            Assert.That(feet.Shows, Is.True);
            for (int i = 0; i < 90; i++) feet.Step(in input, FootPlacementSettings.Default);
            Assert.That(feet.Shows, Is.False);
            Assert.That(feet.Left.Offset.Y, Is.EqualTo(0f));
        }

        [TestCase(0f, 0f), TestCase(2f, 0.2f)]
        public void The_pelvis_is_lowered_before_a_foot_lands_on_stairs(float descent, float expected)
        {
            FootPlacementSettings settings = FootPlacementSettings.Default;
            (settings.BlendIn, settings.PelvisHalfLife) = (0f, 0f);
            FootPose left = Foot(-0.1f, 0.25f, 0.3f), right = Foot(0.1f, -0.25f);
            var feet = new FootPlacement();
            feet.Step(new FootPlacementInput
            {
                DeltaTime = Dt, Active = true, Sole = Sole, Left = left, Right = right, Descent = descent,
                RightGround = FootGround.Under(in right, true, 0f, Vector3.UnitY, true, 0f, Vector3.UnitY),
                LeftStep = new FootStep { Known = true, Lands = 0.05f, LandHit = true, LandHeight = -0.3f }, RightStep = new FootStep { Known = true, Stands = true },
            }, settings);
            Assert.That(feet.Drop, Is.EqualTo(expected).Within(0.001f));
        }

        [TestCase(0f, 0.2f), TestCase(2f, 0.3f)]
        public void On_a_flight_the_height_above_it_lowers_the_pelvis_too(float descent, float expected)
        {
            FootPlacementSettings settings = FootPlacementSettings.Default;
            (settings.BlendIn, settings.PelvisHalfLife) = (0f, 0f);
            FootPose left = Foot(-0.1f, 0.25f, 0.1f), right = Foot(0.1f, -0.25f, 0.1f);
            FootGround Under(FootPose foot, float height) => FootGround.Under(in foot, true, height, Vector3.UnitY, true, height, Vector3.UnitY);
            var feet = new FootPlacement();
            feet.Step(new FootPlacementInput
            {
                DeltaTime = Dt, Active = true, Sole = Sole, Root = 0.1f, Lift = 0.1f, LeftPlane = 0.1f, RightPlane = 0.1f, Left = left, Right = right, Descent = descent,
                LeftGround = Under(left, -0.2f), RightGround = Under(right, 0f),
            }, settings);
            Assert.That(feet.Drop, Is.EqualTo(expected).Within(0.001f));
        }

        [TestCase(0f, 0f, 0.3f), TestCase(2f, 0f, 0.3f), TestCase(2f, 0.9f, 0.2f), TestCase(0f, 0.9f, 0.3f)]
        public void On_a_flight_the_lower_leg_is_stretched_before_the_pelvis_is_lowered(float descent, float longest, float expected)
        {
            FootPlacementSettings settings = FootPlacementSettings.Default;
            (settings.BlendIn, settings.PelvisHalfLife, settings.MaxLegLength) = (0f, 0f, longest);
            FootPose left = Foot(-0.1f, 0.25f), right = Foot(0.1f, -0.25f);
            // The leg is 0.1 m shorter than its limit
            (left.Hip, left.LegLength) = (left.Ankle + new Vector3(0f, 0.8f, 0f), 1f);
            FootGround Under(FootPose foot, float height) => FootGround.Under(in foot, true, height, Vector3.UnitY, true, height, Vector3.UnitY);
            var feet = new FootPlacement();
            feet.Step(new FootPlacementInput
            {
                DeltaTime = Dt, Active = true, Sole = Sole, Left = left, Right = right, Descent = descent, LeftGround = Under(left, -0.3f), RightGround = Under(right, 0f),
            }, settings);
            Assert.That(feet.Drop, Is.EqualTo(expected).Within(0.001f));
        }
    }

    public class StairFlightTests
    {
        const float Dt = 1f / 60f;

        /// <summary>Height of a body above its controller that goes over steps of a height and depth, and the largest change of its speed in one step.</summary>
        static (float mean, float most, float jerk) Walk(float speed, float riser, float tread, int steps, bool mends)
        {
            var body = new StepSmoothing();
            var stairs = new StairFlight();
            float gone = 0f, at = 0f, before = 0f, last = 0f, sum = 0f, most = 0f, jerk = 0f;
            int count = 0, taken = 0;
            while (gone < tread * steps)
            {
                gone += speed * Dt;
                float rise = 0f;
                if ((int)(gone / tread) > taken)
                {
                    taken++;
                    rise = riser;
                }
                at += rise;
                body.Step(rise, speed, 0.12f, 0.45f, Dt);
                stairs.Step(rise, speed * Dt, Dt, 0.45f);
                if (mends) body.Keep(stairs.Share(body.Offset, Dt, body.Offset > 0f ? 0.08f : 0.24f));
                float now = (at + body.Offset - before) / Dt;
                if (taken > steps / 2)
                {
                    (sum, count, most) = (sum + MathF.Abs(body.Offset), count + 1, MathF.Max(most, MathF.Abs(body.Offset)));
                    jerk = MathF.Max(jerk, MathF.Abs(now - last));
                }
                (before, last) = (at + body.Offset, now);
            }
            return (sum / count, most, jerk);
        }

        [TestCase(-0.17f, 1.5f, 0.5f), TestCase(-0.17f, 5f, 0.75f), TestCase(0.17f, 1.5f, 1f), TestCase(0f, 1.5f, 1f)]
        public void Steps_are_shorter_on_the_way_down(float riser, float speed, float expected)
        {
            var stairs = new StairFlight();
            float gone = 0f, sum = 0f;
            int count = 0;
            for (int taken = 0; gone < 0.28f * 30;)
            {
                gone += speed * Dt;
                bool steps = (int)(gone / 0.28f) > taken;
                if (steps) taken++;
                stairs.Step(steps ? riser : 0f, speed * Dt, Dt, 0.45f);
                if (gone > 0.28f * 15) (sum, count) = (sum + stairs.StepScale(0.5f, speed), count + 1);
            }
            Assert.That(sum / count, Is.EqualTo(expected).Within(0.03f));
            stairs.Reset();
            Assert.That(stairs.StepScale(0.5f, speed), Is.EqualTo(1f));
        }

        [TestCase(1.5f), TestCase(3f), TestCase(5f)]
        public void The_body_stays_close_to_the_stairs(float speed)
        {
            var (before, _, _) = Walk(speed, -0.25f, 0.28f, 30, false);
            var (after, most, jerk) = Walk(speed, -0.25f, 0.28f, 30, true);
            Assert.That(after, Is.InRange(0.02f, 0.1f));
            Assert.That(after, Is.LessThan(before * 0.6f));
            Assert.That(most, Is.LessThan(0.27f));
        }

        [TestCase(1.5f), TestCase(3f), TestCase(5f)]
        public void On_the_way_up_it_hangs_less_far_below_them(float speed)
        {
            var (before, _, _) = Walk(speed, 0.25f, 0.28f, 30, false);
            var (after, most, _) = Walk(speed, 0.25f, 0.28f, 30, true);
            Assert.That(after, Is.LessThan(before * 0.75f));
            Assert.That(most, Is.LessThan(0.45f));
        }

        [TestCase(0.45f), TestCase(0.2f), TestCase(-0.45f), TestCase(-0.2f)]
        public void A_single_step_is_not_a_flight(float drop)
        {
            var stairs = new StairFlight();
            for (int i = 0; i < 200; i++)
            {
                stairs.Step(i == 5 ? -drop : 0f, 0.05f, Dt, 0.45f);
                Assert.That((stairs.Down, stairs.Up), Is.EqualTo((0f, 0f)));
                Assert.That((stairs.Share(0.1f, Dt, 0.08f), stairs.Share(-0.1f, Dt, 0.08f)), Is.EqualTo((1f, 1f)));
            }
        }

        [Test]
        public void A_flight_is_recognized_right_after_a_way_up()
        {
            var stairs = new StairFlight();
            for (int i = 0; i < 100; i++) stairs.Step(0.05f, 0.05f, Dt, 0.45f);
            for (int i = 0; i < 12; i++) stairs.Step(-0.05f, 0.05f, Dt, 0.45f);
            Assert.That(stairs.Down, Is.GreaterThan(1f));
        }

        [Test]
        public void It_ends_after_the_last_step()
        {
            var stairs = new StairFlight();
            for (int i = 0; i < 200; i++) stairs.Step(-0.05f, 0.05f, Dt, 0.45f);
            Assert.That(stairs.Down, Is.EqualTo(3f).Within(0.3f));
            for (int i = 0; i < 60; i++) stairs.Step(0f, 0.05f, Dt, 0.45f);
            Assert.That(stairs.Down, Is.EqualTo(0f));
        }
    }

    public class StepSmoothingTests
    {
        [TestCase(0.08f), TestCase(0.2f), TestCase(-0.3f)]
        public void A_step_is_distributed_over_time(float rise)
        {
            var body = new StepSmoothing();
            float at = 0f, before = 0f, largest = 0f;
            for (int i = 0; i < 60; i++)
            {
                if (i == 5) at += rise;
                body.Step(i == 5 ? rise : 0f, 2f, 0.12f, 0.45f, 1f / 60f);
                largest = MathF.Max(largest, MathF.Abs(at + body.Offset - before));
                before = at + body.Offset;
            }
            Assert.That(before, Is.EqualTo(rise).Within(0.001f));
            Assert.That(largest < MathF.Abs(rise) * 0.3f, $"{largest} m in one step");
        }

        [Test]
        public void On_stairs_the_body_keeps_its_vertical_speed()
        {
            var body = new StepSmoothing();
            float at = 0f, before = 0f, speed = 0f, jerk = 0f;
            for (int i = 0; i < 90; i++)
            {
                bool steps = i % 4 == 0;
                if (steps) at += 0.17f;
                body.Step(steps ? 0.17f : 0f, 5f, 0.12f, 0.45f, 1f / 60f);
                float now = (at + body.Offset - before) * 60f;
                if (i > 20) jerk = MathF.Max(jerk, MathF.Abs(now - speed));
                (before, speed) = (at + body.Offset, now);
            }
            Assert.That(jerk, Is.LessThan(1f), $"{jerk} m/s in one step at a climb of 2.55 m/s");
            Assert.That(body.Offset, Is.InRange(-0.3f, 0f));
        }

        [Test]
        public void The_offset_keeps_its_limit()
        {
            var body = new StepSmoothing();
            for (int i = 0; i < 20; i++) body.Step(0.3f, 2f, 0.12f, 0.45f, 1f / 60f);
            Assert.That(body.Offset, Is.InRange(-0.45f, 0f));
        }
    }
}
