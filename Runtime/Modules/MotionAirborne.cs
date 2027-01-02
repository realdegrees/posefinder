#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Posefinder.Unity
{
    /// <summary>Landings from a height that need their own clips.</summary>
    [Serializable]
    public struct LandingImpact
    {
        [Tooltip("Tag of the landing clips.")]
        public string Tag;
        [Tooltip("Vertical speed at the landing in metres per second from which the clips are used.")]
        [Min(0f)] public float MinSpeed;
        [Tooltip("Time in seconds after the landing during which the clip is not interrupted by the pose search.")]
        [Min(0f)] public float Recovery;
    }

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
        [Tooltip("Landings with their own clips, from the lowest to the highest speed. All other landings use the clips without one of these tags.")]
        [SerializeField] List<LandingImpact> _impacts = new() { new LandingImpact { Tag = "heavy", MinSpeed = 9f, Recovery = 0.35f } };

        /// <summary>Time in seconds after a light landing during which the landing clip is not interrupted by the pose search.</summary>
        const float Settle = 0.15f;
        /// <summary>Range of the playback rate that adapts a clip to the duration of the jump.</summary>
        const float SlowestRate = 0.6f, FastestRate = 1.8f;

        AirbornePlanner? _planner;
        MotionDatabase? _planned;
        /// <summary>Index of the played clip, or -1, and whether it was started for the landing.</summary>
        int _clip = -1;
        bool _landing, _active;
        /// <summary>0 for a light landing, otherwise one more than the index in <see cref="Impacts"/>.</summary>
        int _impact;
        float _sinceLanding = float.PositiveInfinity, _climb, _gravity, _step;
        /// <summary>Gravity of the previous flight.</summary>
        float _usual;
        /// <summary>Playback rate of the clip in the air.</summary>
        float _rate = 1f;
        Vector3 _before;
        bool _hasBefore;

        /// <summary>Whether the character is in the air. Has to be set by the game, in the same step in which the character leaves or reaches the ground.</summary>
        public bool IsAirborne { get; set; }
        /// <summary>Predicted time until the landing in seconds, updated by the game in every step. If it is infinite, the landing clip starts at the landing. See
        /// <see cref="Prediction.TimeToLanding"/>.</summary>
        public float TimeToLanding { get; set; } = float.PositiveInfinity;
        /// <summary>Tag of the clips with jumps, falls and landings.</summary>
        public string AirborneTag { get => _airborneTag; set => (_airborneTag, _planned) = (value, null); }
        /// <summary>Landings with their own clips, from the lowest to the highest speed.</summary>
        public IReadOnlyList<LandingImpact> Impacts => _impacts;
        /// <summary>Replaces the landings with their own clips.</summary>
        public void SetImpacts(IReadOnlyList<LandingImpact> impacts) => (_impacts, _planned) = (new List<LandingImpact>(impacts), null);
        /// <summary>Condition on the tags of the airborne clips, for example to use other jumps while an object is carried. Where no clip meets it, it is ignored.</summary>
        public TagFilter Filter { get; set; }
        /// <summary>Predicted change of the height of the character after a time in seconds, up to the landing. 0 on the ground. It can be added to the prediction of an
        /// <see cref="IMotionInput"/>.</summary>
        public override float HeightAfter(float time)
        {
            if (!IsAirborne || !_hasBefore) return 0f;
            float gravity = _gravity > 0f ? _gravity : _usual > 0f ? _usual : -Physics.gravity.y;
            // The velocity is the average of the last step, at whose end the character is half a step further into its fall.
            return Prediction.Falling(_climb - 0.5f * gravity * _step, gravity, TimeToLanding, time);
        }

        /// <summary>Whether the gravity of the current flight is known. It is measured from the second step in the air on.</summary>
        bool HasGravity => IsAirborne && _gravity > 0f;
        protected override float? FlightTime => HasGravity ? TimeToLanding : null;

        /// <summary>The airborne clips of the database.</summary>
        public AirbornePlanner? Planner => Ready();

        /// <summary>Runs before the pose layer, which reads the airborne state.</summary>
        public override int Order => -10;

        AirbornePlanner? Ready()
        {
            MotionDatabase? database = Character != null ? Character.Database : null;
            if (database == null) return null;
            if (database == _planned)
            {
                if (_planner != null) _planner.Filter = Filter;
                return _planner;
            }
            _planned = database;
            ulong airborne = database.AnyTag(_airborneTag);
            ReservedTags = airborne;
            _planner = airborne != 0 ? new AirbornePlanner(database.Data, airborne, _impacts.ConvertAll(each => database.AnyTag(each.Tag)).ToArray()) { Filter = Filter } : null;
            return _planner;
        }

        /// <summary>The impact of a landing with a vertical speed in metres per second.</summary>
        int ImpactOf(float speed)
        {
            int impact = _impacts.Count;
            while (impact > 0 && speed < _impacts[impact - 1].MinSpeed) impact--;
            return impact;
        }

        protected override void OnDisable()
        {
            if (Character != null) End();
            ReservedTags = 0;
            _planned = null;
            base.OnDisable();
        }

        protected override void OnTeleported() => _hasBefore = false;

        protected override void BeforeSearch(float dt)
        {
            if (Ready() is not { } planner || Character.Matcher is not { } matcher || dt <= 0f) return;
            Vector3 at = transform.position, velocity = _hasBefore ? (at - _before) / dt : default;
            (_before, _hasBefore) = (at, true);
            // A clip along a path, as when an edge is caught in the air, ends the flight without a landing.
            bool flies = IsAirborne && !Character.IsPlaying;
            if (flies) Fly(planner, matcher, velocity, dt);
            else if (_active && Character.IsPlaying) End();
            else if (_active) Settling(matcher, dt);
            ClipRate = flies && _clip >= 0 ? _rate : null;
            if (Character.Module<MotionPoseLayer>() is { } layer) layer.Airborne = flies;
        }

        protected override void AfterSearch()
        {
            // The speed in the air is that of the game. A clip that moves the root has moved it in this step.
            if (Character.IsPlaying) _before = transform.position;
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
            (_climb, _step) = (velocity.y, dt);
            if (_gravity > 0f) _usual = _gravity;

            float remaining = TimeToLanding;
            bool known = !float.IsInfinity(remaining) && !float.IsNaN(remaining);
            if (!_landing && known)
            {
                _impact = ImpactOf(_gravity * remaining - velocity.y);
                if (remaining < 1.5f && planner.PlanLanding(_impact, After(remaining), matcher.Clip >= 0 ? matcher.NearestFrame : -1, Mathf.Max(remaining, 0f), scale, out int clip, out int frame))
                {
                    (_clip, _landing) = (clip, true);
                    Play(planner.Clips[clip], frame);
                }
            }

            _rate = 1f;
            if (_clip < 0) return;
            AirborneClip playing = planner.Clips[_clip];
            if (_landing && known)
            {
                float left = (playing.Landing - matcher.Frame) / playing.Clip.FrameRate;
                _rate = left <= 0f ? 0f : Mathf.Clamp(left / Mathf.Max(remaining, 1e-3f), SlowestRate, FastestRate);
            }
            else if (velocity.y > 0f && _gravity > 1f && playing.Rises && matcher.Frame < playing.Apex)
                _rate = Mathf.Clamp((playing.Apex - matcher.Frame) / playing.Clip.FrameRate / (velocity.y / _gravity), SlowestRate, FastestRate);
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
                if (!_landing && _planner!.PlanLanding(_impact = ImpactOf(-_climb), After(0f), -1, 0f, matcher.Scale, out int clip, out int frame))
                {
                    (_clip, _landing) = (clip, true);
                    Play(_planner.Clips[clip], frame);
                }
            }
            _sinceLanding += dt;
            if (!_landing || !matcher.IsHeld || _sinceLanding >= (_impact > 0 && _impact <= _impacts.Count ? _impacts[_impact - 1].Recovery : Settle)) End();
        }

        void End()
        {
            if (_active && Character.Matcher is { } matcher && matcher.IsHeld && _clip >= 0 && _planner!.Clips[_clip].Contains(matcher.NearestFrame)) matcher.Release(continues: _landing);
            (_active, _landing, _clip, _sinceLanding) = (false, false, -1, float.PositiveInfinity);
            ClipRate = null;
        }
    }
}
