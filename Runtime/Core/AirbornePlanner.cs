#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Posefinder
{
    /// <summary>A clip with an airborne section. Frames refer to the database.</summary>
    public readonly struct AirborneClip
    {
        public readonly ClipRange Clip;
        /// <summary>First frame without a contact, or -1 if the clip starts in the air.</summary>
        public readonly int Takeoff;
        /// <summary>First frame with a contact after the airborne section, or -1 if the clip ends in the air.</summary>
        public readonly int Landing;
        /// <summary>Highest frame of the airborne section.</summary>
        public readonly int Apex;
        /// <summary>Whether the character jumps up, in contrast to stepping off a ledge.</summary>
        public readonly bool Rises;
        /// <summary>Whether the clip is tagged as a landing from a large height.</summary>
        public readonly bool IsHeavy;
        /// <summary>Horizontal velocity in character space at the takeoff and after the landing, in metres per second.</summary>
        public readonly Vector2 TakeoffVelocity, LandingVelocity;

        public AirborneClip(ClipRange clip, int takeoff, int landing, int apex, bool rises, bool isHeavy, Vector2 takeoffVelocity, Vector2 landingVelocity)
            => (Clip, Takeoff, Landing, Apex, Rises, IsHeavy, TakeoffVelocity, LandingVelocity) = (clip, takeoff, landing, apex, rises, isHeavy, takeoffVelocity, landingVelocity);

        public bool Contains(int frame) => frame >= Clip.Start && frame < Clip.End;
    }

    /// <summary>Selects the clips of jumps and falls: one for the takeoff, a loop for long falls, and one for the landing. The clips are classified by their foot
    /// contacts and the height of their root. The landing clip is started so that its first contact coincides with the landing of the character.</summary>
    public sealed class AirbornePlanner
    {
        /// <summary>Minimum time in seconds between the start of the landing clip and the landing.</summary>
        const float ShortestLead = 0.1f;
        /// <summary>Weight of a velocity difference relative to the difference of the poses.</summary>
        const float VelocityWeight = 10f;

        readonly MotionData _data;
        readonly List<AirborneClip> _clips = new List<AirborneClip>();

        public IReadOnlyList<AirborneClip> Clips => _clips;

        /// <param name="airborne">Tag of the clips with jumps, falls and landings.</param>
        /// <param name="heavy">Tag of the landings from a large height. 0 if there are none.</param>
        public AirbornePlanner(MotionData data, ulong airborne, ulong heavy)
        {
            _data = data;
            Database database = data.Database;
            for (int c = 0; c < database.Clips.Count; c++)
            {
                ClipRange clip = database.Clips[c];
                ulong tags = 0;
                for (int i = clip.Start; i < clip.End; i++) tags |= database.Tags[i];
                if ((tags & airborne) != 0 && Read(clip, (tags & heavy) != 0) is { } found) _clips.Add(found);
            }
        }

        AirborneClip? Read(ClipRange clip, bool heavy)
        {
            int first = -1, past = -1;
            for (int i = clip.Start, from = -1; i <= clip.End; i++)
            {
                bool air = i < clip.End && _data.Contacts[i] == 0;
                if (air && from < 0) from = i;
                if (air || from < 0) continue;
                if (i - from > past - first) (first, past) = (from, i);
                from = -1;
            }
            if (first < 0) return null;
            int apex = first;
            for (int i = first; i < past; i++) if (_data.Root[i].Position.Y > _data.Root[apex].Position.Y) apex = i;
            int takeoff = first > clip.Start ? first : -1, landing = past < clip.End ? past : -1;
            Vector2 before = takeoff >= 0 ? _data.Velocity(takeoff) : default;
            Vector2 after = landing >= 0 ? _data.Velocity(Math.Min(clip.End - 1, landing + (int)(0.5f * clip.FrameRate))) : default;
            return new AirborneClip(clip, takeoff, landing, apex, _data.Root[apex].Position.Y - _data.Root[first].Position.Y > 0.15f, heavy, before, after);
        }

        /// <summary>Selects the clip for leaving the ground. Returns the index in <see cref="Clips"/>, or -1 if there is none.</summary>
        /// <param name="rises">True for a jump, false for a fall.</param>
        /// <param name="velocity">Horizontal velocity in character space in metres per second.</param>
        /// <param name="shown">The current frame in the database, or -1.</param>
        /// <param name="scale">Size of the character relative to the source model.</param>
        public int PickTakeoff(bool rises, Vector2 velocity, int shown, float scale)
        {
            int best = -1;
            float least = float.PositiveInfinity;
            for (int i = 0; i < _clips.Count; i++)
            {
                AirborneClip clip = _clips[i];
                if (clip.Takeoff < 0 || clip.Rises != rises) continue;
                float cost = Vector2.DistanceSquared(clip.TakeoffVelocity * scale, velocity) * VelocityWeight + (shown >= 0 ? _data.Database.PoseDistance(shown, clip.Takeoff) : 0f);
                if (cost < least) (best, least) = (i, cost);
            }
            return best;
        }

        /// <summary>Selects a clip that stays in the air, for falls that are longer than the takeoff clip. -1 if there is none.</summary>
        public int PickFall()
        {
            for (int i = 0; i < _clips.Count; i++) if (_clips[i].Takeoff < 0 && _clips[i].Landing < 0) return i;
            return -1;
        }

        /// <summary>Determines whether a landing clip has to be started now. While a better matching pose follows before the landing, it returns false.</summary>
        /// <param name="heavy">Whether the character lands from a large height.</param>
        /// <param name="velocity">Horizontal velocity in character space after the landing in metres per second.</param>
        /// <param name="shown">The current frame in the database, or -1.</param>
        /// <param name="remaining">Time until the landing in seconds.</param>
        /// <param name="index">Index of the landing clip in <see cref="Clips"/>.</param>
        /// <param name="frame">Frame to start it at.</param>
        public bool PlanLanding(bool heavy, Vector2 velocity, int shown, float remaining, float scale, out int index, out int frame)
        {
            (index, frame) = (-1, -1);
            float nearest = Nearest(heavy, velocity, scale);
            if (float.IsInfinity(nearest)) nearest = Nearest(heavy = !heavy, velocity, scale);
            if (float.IsInfinity(nearest)) return false;

            AirborneClip playing = default;
            foreach (AirborneClip clip in _clips) if (shown >= 0 && clip.Contains(shown)) playing = clip;
            float least = float.PositiveInfinity, wait = 0f;
            for (int i = 0; i < _clips.Count; i++)
            {
                AirborneClip clip = _clips[i];
                if (clip.Landing < 0 || clip.IsHeavy != heavy || Vector2.Distance(clip.LandingVelocity * scale, velocity) > nearest + 0.5f) continue;
                float rate = clip.Clip.FrameRate;
                for (float after = 0f; after == 0f || after <= remaining - ShortestLead; after += 1f / rate)
                {
                    int at = clip.Landing - (int)MathF.Round((remaining - after) * rate);
                    if (at < clip.Clip.Start) continue;
                    int then = shown < 0 || playing.Clip.FrameRate <= 0f ? shown : Math.Min(playing.Clip.End - 1, shown + (int)MathF.Round(after * playing.Clip.FrameRate));
                    float cost = then >= 0 ? _data.Database.PoseDistance(then, at) : 0f;
                    if (cost >= least) continue;
                    (least, wait, index, frame) = (cost, after, i, at);
                }
            }
            return index >= 0 && wait == 0f;
        }

        float Nearest(bool heavy, Vector2 velocity, float scale)
        {
            float nearest = float.PositiveInfinity;
            foreach (AirborneClip clip in _clips)
                if (clip.Landing >= 0 && clip.IsHeavy == heavy) nearest = MathF.Min(nearest, Vector2.Distance(clip.LandingVelocity * scale, velocity));
            return nearest;
        }
    }
}
