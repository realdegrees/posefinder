using NUnit.Framework;

namespace Posefinder.Tests;

public class TurnInPlaceTests
{
    const float Dt = 1f / 50f, Degree = MathF.PI / 180f, Turns = 0.35f, Steps = 0.8f;
    static readonly TurnInPlaceSettings Settings = TurnInPlaceSettings.Default;

    /// <summary>A standing character with clips that turn by 45, 90, 135 and 180 degrees in <see cref="Turns"/> seconds and put the feet down after <see cref="Steps"/>.</summary>
    sealed class Body
    {
        public TurnInPlace Turn;
        public float Hips, Aim, Furthest, Slid;
        public readonly List<float> Played = new();
        float _clip, _at = Steps, _since;

        public void Run(Func<float, float> aim, float seconds, bool clips = true)
        {
            for (int i = 1; i * Dt < seconds + 1e-3f; i++)
            {
                Aim = aim(i * Dt) * Degree;
                float turned = _clip * (Share(_at + Dt) - Share(_at)), before = Hips;
                _at += Dt;
                Hips = Turn.Step(Aim, Hips, turned, 0.12f, Dt, Settings);
                Slid += MathF.Max(0f, MathF.Abs(Hips - before) - MathF.Abs(turned) * Settings.MaxScale);
                Furthest = MathF.Max(Furthest, MathF.Abs(Aim - Hips));
                _since += Dt;
                if (Turn.Holds || _since < 0.099f) continue;
                _since = 0f;
                float asked = Turn.Ahead(1f, Settings) / Degree;
                if (clips && MathF.Abs(asked) > 22f)
                {
                    _clip = Math.Clamp(MathF.Round(asked / 45f), -4f, 4f) * 45f * Degree;
                    _at = 0f;
                    Played.Add(_clip / Degree);
                }
                Turn.Found(_clip * (1f - Share(_at)), MathF.Max(0f, Steps - _at));
            }
        }

        static float Share(float time) => Math.Clamp(time / Turns, 0f, 1f);
    }

    static Func<float, float> Flick(float angle) => t => angle * Math.Clamp(t / 0.15f, 0f, 1f);

    [TestCase(20f), TestCase(-34f)]
    public void Feet_stay_planted_below_the_angle(float angle)
    {
        var body = new Body();
        body.Run(t => angle * MathF.Sin(t * 6f), 4f);
        Assert.That(body.Hips, Is.EqualTo(0f));
        Assert.That(body.Played, Is.Empty);
    }

    [TestCase(60f), TestCase(90f), TestCase(-90f), TestCase(135f), TestCase(-170f)]
    public void Clip_turns_the_pelvis_to_the_aim_direction(float angle)
    {
        var body = new Body();
        body.Run(Flick(angle), 3f);
        Assert.That(MathF.Abs(body.Aim - body.Hips), Is.LessThan(20f * Degree));
        Assert.That(body.Slid, Is.LessThan(1e-4f));
        Assert.That(body.Played, Has.All.Matches<float>(x => x * angle > 0f));
        Assert.That(body.Played.Count, Is.LessThanOrEqualTo(2));
    }

    [TestCase(20f), TestCase(60f), TestCase(90f)]
    public void Steady_rotation_is_followed_by_whole_clips(float speed)
    {
        var body = new Body();
        body.Run(t => speed * t, 6f);
        Assert.That(body.Furthest, Is.LessThan(75f * Degree));
        Assert.That(body.Slid, Is.LessThan(1e-4f));
        Assert.That(body.Played.Count, Is.InRange(2, 12));
    }

    [Test]
    public void Small_movement_back_and_forth_does_not_cause_steps()
    {
        var body = new Body { Hips = 30f * Degree };
        body.Run(t => 15f * MathF.Sin(t * 2f * MathF.PI), 2f);
        int played = body.Played.Count;
        body.Run(t => 15f * MathF.Sin(t * 2f * MathF.PI), 6f);
        Assert.That(body.Played.Count, Is.EqualTo(played));
    }

    [Test]
    public void Clip_is_left_when_the_aim_direction_returns()
    {
        var body = new Body();
        body.Run(Flick(90f), 0.3f);
        Assert.That(body.Turn.Holds);
        body.Run(t => 90f - 180f * Math.Clamp(t / 0.2f, 0f, 1f), 0.4f);
        Assert.That(body.Played[^1], Is.Negative);
    }

    [Test]
    public void Pelvis_turns_without_a_clip_if_there_is_none()
    {
        var body = new Body();
        body.Run(Flick(90f), 2f, clips: false);
        Assert.That(MathF.Abs(body.Aim - body.Hips), Is.LessThan(3f * Degree));
        Assert.That(body.Turn.Wants, Is.False);
    }
}
