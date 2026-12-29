#nullable enable
using UnityEngine;

namespace Posefinder.Unity
{
    /// <summary>
    /// Module for jumps and falls. The game moves the character and sets <see cref="IsAirborne"/>, and <see cref="TimeToLanding"/> if it is known. The module plays a
    /// takeoff clip that matches the velocity and the current pose, a loop for long falls, and a landing clip whose first contact coincides with the landing.
    /// The clips are identified by a tag of the database and classified by their foot contacts and root height.
    /// </summary>
    [AddComponentMenu("Posefinder/Motion Airborne")]
    public sealed class MotionAirborne : MotionModule
    {
        [Tooltip("Tag of the clips with jumps, falls and landings. These clips are excluded from the pose search.")]
        [SerializeField] string _airborneTag = "airborne";
        [Tooltip("Tag of landing clips for large heights. Optional.")]
        [SerializeField] string _heavyTag = "heavy";
        [Tooltip("Vertical speed at the landing in metres per second from which the heavy landing clips are used.")]
        [SerializeField, Min(0f)] float _heavySpeed = 9f;

        /// <summary>Time in seconds after a landing during which the landing clip is not interrupted by the pose search.</summary>
        const float Settle = 0.15f, SettleHeavy = 0.35f;
        /// <summary>Range of the playback rate that adapts a clip to the duration of the jump.</summary>
        const float SlowestRate = 0.6f, FastestRate = 1.8f;

        AirbornePlanner? _planner;
        MotionDatabase? _planned;
        /// <summary>Index of the played clip, or -1, and whether it was started for the landing.</summary>
        int _clip = -1;
        bool _landing, _active, _heavy;
        float _sinceLanding = float.PositiveInfinity, _climb, _gravity;
        Vector3 _before;
        bool _hasBefore;

        /// <summary>Whether the character is in the air. Has to be set by the game, in the same step in which the character leaves or reaches the ground.</summary>
        public bool IsAirborne { get; set; }
        /// <summary>Predicted time until the landing in seconds, updated by the game in every step. If it is infinite, the landing clip starts at the landing. See
        /// <see cref="Prediction.TimeToLanding"/>.</summary>
        public float TimeToLanding { get; set; } = float.PositiveInfinity;
        /// <summary>Vertical speed in metres per second from which the heavy landing clips are used.</summary>
        public float HeavySpeed { get => _heavySpeed; set => _heavySpeed = value; }
        /// <summary>The airborne clips of the database.</summary>
        public AirbornePlanner? Planner => Ready();

        /// <summary>Runs before the pose layer, which reads the airborne state.</summary>
        public override int Order => -10;

        AirbornePlanner? Ready()
        {
            MotionDatabase? database = Character != null ? Character.Database : null;
            if (database == null || database == _planned) return database == null ? null : _planner;
            _planned = database;
            ulong airborne = TagOf(database, _airborneTag);
            Character!.ReservedTags = airborne;
            _planner = airborne != 0 ? new AirbornePlanner(database.Data, airborne, TagOf(database, _heavyTag)) : null;
            return _planner;
        }

        static ulong TagOf(MotionDatabase database, string tag)
        {
            foreach (string each in database.TagNames) if (each == tag) return database.Tags(tag);
            return 0;
        }

        protected override void OnDisable()
        {
            if (Character != null)
            {
                End();
                Character.ReservedTags = 0;
            }
            _planned = null;
            base.OnDisable();
        }

        protected internal override void OnTeleported() => _hasBefore = false;

        protected internal override void BeforeSearch(float dt)
        {
            if (Ready() is not { } planner || Character.Matcher is not { } matcher || dt <= 0f) return;
            Vector3 at = transform.position, velocity = _hasBefore ? (at - _before) / dt : default;
            (_before, _hasBefore) = (at, true);
            if (IsAirborne) Fly(planner, matcher, velocity, dt);
            else if (_active) Settling(matcher, dt);
            Character.Airborne = IsAirborne && _clip >= 0;
            if (Character.PoseLayer != null) Character.PoseLayer.Airborne = IsAirborne;
        }

        void Fly(AirbornePlanner planner, Matcher matcher, Vector3 velocity, float dt)
        {
            // Another system may have played a clip or controlled the lower body meanwhile.
            if (_active && (!matcher.IsHeld || _clip >= 0 && !planner.Clips[_clip].Contains(matcher.NearestFrame)) && !Continue(planner, matcher)) _active = false;
            Vector3 local = Quaternion.Inverse(Quaternion.Euler(0f, Character.RenderedRoot.Yaw * Mathf.Rad2Deg, 0f)) * velocity;
            var speed = new System.Numerics.Vector2(local.x, local.z);
            float scale = matcher.Scale;
            if (!_active)
            {
                _active = true;
                (_landing, _gravity, _sinceLanding) = (false, 0f, float.PositiveInfinity);
                _clip = planner.PickTakeoff(velocity.y > 0.5f, speed, matcher.Clip >= 0 ? matcher.NearestFrame : -1, scale);
                if (_clip >= 0) Play(planner.Clips[_clip], planner.Clips[_clip].Takeoff);
                else Fall(planner);
            }
            else if (_climb > velocity.y) _gravity = Mathf.Lerp((_climb - velocity.y) / dt, _gravity, _gravity > 0f ? 0.8f : 0f);
            _climb = velocity.y;

            float remaining = TimeToLanding;
            bool known = !float.IsInfinity(remaining) && !float.IsNaN(remaining);
            if (!_landing && known)
            {
                _heavy = _gravity * remaining - velocity.y >= _heavySpeed;
                if (remaining < 1.5f && planner.PlanLanding(_heavy, After(remaining), matcher.Clip >= 0 ? matcher.NearestFrame : -1, Mathf.Max(remaining, 0f), scale, out int clip, out int frame))
                {
                    (_clip, _landing) = (clip, true);
                    Play(planner.Clips[clip], frame);
                }
            }

            Character.AirborneRate = 1f;
            if (_clip < 0) return;
            AirborneClip playing = planner.Clips[_clip];
            if (_landing && known)
            {
                float left = (playing.Landing - matcher.Frame) / playing.Clip.FrameRate;
                Character.AirborneRate = left <= 0f ? 0f : Mathf.Clamp(left / Mathf.Max(remaining, 1e-3f), SlowestRate, FastestRate);
            }
            else if (velocity.y > 0f && _gravity > 1f && playing.Rises && matcher.Frame < playing.Apex)
                Character.AirborneRate = Mathf.Clamp((playing.Apex - matcher.Frame) / playing.Clip.FrameRate / (velocity.y / _gravity), SlowestRate, FastestRate);
        }

        /// <summary>Plays the fall loop when the current clip has reached its end in the air.</summary>
        bool Continue(AirbornePlanner planner, Matcher matcher)
        {
            if (_clip < 0 || matcher.Clip < 0 || !planner.Clips[_clip].Contains(matcher.NearestFrame)) return false;
            if (_landing) return true;
            Fall(planner);
            return true;
        }

        void Fall(AirbornePlanner planner)
        {
            _clip = planner.PickFall();
            if (_clip >= 0) Play(planner.Clips[_clip], planner.Clips[_clip].Clip.Start);
        }

        void Play(in AirborneClip clip, int frame) => Character.Play(frame, clip.Clip.End - 1);

        /// <summary>Horizontal velocity in character space that the input requests after the landing.</summary>
        System.Numerics.Vector2 After(float remaining)
        {
            const float Later = 0.4f, Step = 0.1f;
            if (Character.Input is not { } input) return default;
            RootPose from = input.At(remaining + Later), to = input.At(remaining + Later + Step);
            System.Numerics.Vector3 local = from.ToLocalDirection(to.Position - from.Position) / Step;
            return new System.Numerics.Vector2(local.X, local.Z);
        }

        void Settling(Matcher matcher, float dt)
        {
            if (float.IsInfinity(_sinceLanding))
            {
                _sinceLanding = 0f;
                if (!_landing && _planner!.PlanLanding(_heavy = -_climb >= _heavySpeed, After(0f), -1, 0f, matcher.Scale, out int clip, out int frame))
                {
                    (_clip, _landing) = (clip, true);
                    Play(_planner.Clips[clip], frame);
                }
            }
            _sinceLanding += dt;
            if (!_landing || !matcher.IsHeld || _sinceLanding >= (_heavy ? SettleHeavy : Settle)) End();
        }

        void End()
        {
            if (_active && Character.Matcher is { } matcher && matcher.IsHeld && _clip >= 0 && _planner!.Clips[_clip].Contains(matcher.NearestFrame)) matcher.Release(continues: _landing);
            (_active, _landing, _clip, _sinceLanding) = (false, false, -1, float.PositiveInfinity);
            Character.Airborne = false;
            Character.AirborneRate = 1f;
        }
    }
}
