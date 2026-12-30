using System.Numerics;
using NUnit.Framework;

namespace Posefinder.Tests;

public class AirborneTests
{
    const ulong Airborne = 1, Heavy = 2, Crash = 4, Armed = 8;
    const float Rate = 30f;

    /// <summary>A clip that is on the ground outside of the given frames, with a constant speed and a parabola in the air.</summary>
    static (Clip clip, byte[] contacts) Clip(string name, float speed, int frames, int leaves, int lands, float up, bool heavy = false, ulong tags = 0)
    {
        Clip walk = Made.Walk(name, speed, frames: frames, tags: new[] { new TagRange(Airborne | (heavy ? Heavy : 0) | tags, 0, frames - 1) });
        var contacts = new byte[frames];
        for (int i = 0; i < frames; i++)
        {
            bool air = i >= leaves && i < lands;
            contacts[i] = (byte)(air ? 0 : 1);
            if (!air) continue;
            float t = (i - leaves) / Rate;
            RootPose at = walk.Root[i];
            walk.Root[i] = new RootPose(at.Position + new Vector3(0f, up * t - 4.9f * t * t, 0f), at.Yaw);
        }
        return (walk, contacts);
    }

    static AirbornePlanner Planner(out MotionData data, params (Clip clip, byte[] contacts)[] clips)
    {
        Database database = DatabaseBuilder.Build(Made.Schema(), clips.Select(each => each.clip).ToList());
        data = new MotionData(database, clips.SelectMany(each => each.clip.Root).ToArray(), clips.SelectMany(each => each.contacts).ToArray(), Array.Empty<MotionEvent>());
        return new AirbornePlanner(data, Airborne, Heavy);
    }

    static readonly (Clip, byte[])[] All =
    {
        Clip("jump walking", 1.5f, 60, 10, 60, 5f), Clip("jump running", 4f, 60, 10, 60, 5f), Clip("step off", 4f, 60, 10, 60, 0f), Clip("fall", 0f, 60, 0, 60, 0f),
        Clip("land running", 4f, 70, 0, 20, 0f), Clip("land standing", 0f, 70, 0, 20, 0f), Clip("land running heavy", 4f, 90, 0, 35, 0f, true),
    };

    string Name(AirbornePlanner planner, int index) => index < 0 ? "" : planner.Clips[index].Clip.Name;

    [TestCase(true, 1.2f, "jump walking"), TestCase(true, 5f, "jump running"), TestCase(false, 1f, "step off")]
    public void Takeoff_is_selected_by_velocity_and_type(bool rises, float speed, string expected)
        => Assert.That(Name(Planner(out _, All), Planner(out _, All).PickTakeoff(rises, new Vector2(0f, speed), -1, 1f)), Is.EqualTo(expected));

    [Test]
    public void Clip_without_contacts_is_selected_as_fall()
    {
        AirbornePlanner planner = Planner(out _, All);
        Assert.That(Name(planner, planner.PickFall()), Is.EqualTo("fall"));
    }

    [TestCase(false, 4f, "land running"), TestCase(false, 0f, "land standing"), TestCase(true, 4f, "land running heavy"), TestCase(true, 0f, "land running heavy")]
    public void Landing_is_selected_by_impact_and_velocity(bool heavy, float speed, string expected)
    {
        AirbornePlanner planner = Planner(out _, All);
        Assert.That(planner.PlanLanding(heavy ? 1 : 0, new Vector2(0f, speed), -1, 0f, 1f, out int index, out int frame), Is.True);
        Assert.That(Name(planner, index), Is.EqualTo(expected));
        Assert.That(frame, Is.EqualTo(planner.Clips[index].Landing));
    }

    [TestCase(0, "light"), TestCase(1, "heavy"), TestCase(2, "crash"), TestCase(3, "crash")]
    public void Any_number_of_impacts_is_possible(int impact, string expected)
    {
        Planner(out MotionData data, Clip("light", 4f, 70, 0, 20, 0f), Clip("heavy", 4f, 70, 0, 20, 0f, true), Clip("crash", 4f, 70, 0, 20, 0f, tags: Crash));
        var planner = new AirbornePlanner(data, Airborne, Heavy, Crash, 0);
        Assert.That(planner.PlanLanding(impact, new Vector2(0f, 4f), -1, 0f, 1f, out int index, out _), Is.True);
        Assert.That(Name(planner, index), Is.EqualTo(expected));
    }

    [Test]
    public void Filter_prefers_other_clips_where_they_exist()
    {
        AirbornePlanner planner = Planner(out _, All.Append(Clip("jump armed", 1.5f, 60, 10, 60, 5f, tags: Armed)).Append(Clip("fall armed", 0f, 60, 0, 60, 0f, tags: Armed)).ToArray());
        planner.Filter = new TagFilter { All = Armed };
        Assert.That(Name(planner, planner.PickTakeoff(true, new Vector2(0f, 4f), -1, 1f)), Is.EqualTo("jump armed"));
        Assert.That(Name(planner, planner.PickTakeoff(false, new Vector2(0f, 4f), -1, 1f)), Is.EqualTo("step off"), "there is no armed one");
        Assert.That(Name(planner, planner.PickFall()), Is.EqualTo("fall armed"));
        Assert.That(planner.PlanLanding(0, new Vector2(0f, 4f), -1, 0f, 1f, out int index, out _), Is.True);
        Assert.That(Name(planner, index), Is.EqualTo("land running"));
        planner.Filter = new TagFilter { None = Armed };
        Assert.That(Name(planner, planner.PickTakeoff(true, new Vector2(0f, 1f), -1, 1f)), Is.EqualTo("jump walking"));
    }

    [Test]
    public void First_contact_coincides_with_the_landing()
    {
        AirbornePlanner planner = Planner(out MotionData data, All);
        AirborneClip jump = planner.Clips[planner.PickTakeoff(true, new Vector2(0f, 4f), -1, 1f)];
        const float duration = 0.9f;
        for (int i = 0; i < (int)(duration * Rate); i++)
        {
            float remaining = duration - i / Rate;
            if (!planner.PlanLanding(0, new Vector2(0f, 4f), jump.Takeoff + i, remaining, 1f, out int index, out int frame)) continue;
            Assert.That((planner.Clips[index].Landing - frame) / Rate, Is.EqualTo(remaining).Within(0.5f / Rate + 1e-4f));
            Assert.That(remaining, Is.GreaterThanOrEqualTo(0.1f - 1f / Rate));
            return;
        }
        Assert.Fail("The landing clip was never started.");
    }

    [Test]
    public void Plan_fails_without_landing_clips()
        => Assert.That(Planner(out _, All[0]).PlanLanding(0, default, -1, 0f, 1f, out _, out _), Is.False);

    [TestCase(0f, 5f, 1f), TestCase(5f, 0f, 1f), TestCase(0f, 0f, 0f)]
    public void Time_to_landing_follows_free_fall(float height, float velocity, float expected)
        => Assert.That(Prediction.TimeToLanding(height, velocity, 10f), Is.EqualTo(expected).Within(1e-5f));
}
