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
        /// <summary>Impact the landing is made for: 0 for a light one, otherwise one more than the index of its tag.</summary>
        public readonly int Impact;
        /// <summary>All tags of the clip.</summary>
        public readonly ulong Tags;
        /// <summary>Horizontal velocity in character space at the takeoff and after the landing, in metres per second.</summary>
        public readonly Vector2 TakeoffVelocity, LandingVelocity;

        public AirborneClip(ClipRange clip, int takeoff, int landing, int apex, bool rises, int impact, ulong tags, Vector2 takeoffVelocity, Vector2 landingVelocity)
            => (Clip, Takeoff, Landing, Apex, Rises, Impact, Tags, TakeoffVelocity, LandingVelocity) = (clip, takeoff, landing, apex, rises, impact, tags, takeoffVelocity, landingVelocity);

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
        /// <param name="impacts">Tags of the landings with an impact, in ascending order. Landings without one of these tags are light.</param>
        public AirbornePlanner(MotionData data, ulong airborne, params ulong[] impacts)
        {
            _data = data;
            Database database = data.Database;
            for (int c = 0; c < database.Clips.Count; c++)
            {
                ClipRange clip = database.Clips[c];
                ulong tags = 0;
                for (int i = clip.Start; i < clip.End; i++) tags |= database.Tags[i];
                int impact = impacts.Length;
                while (impact > 0 && (tags & impacts[impact - 1]) == 0) impact--;
                if ((tags & airborne) != 0 && Read(clip, impact, tags) is { } found) _clips.Add(found);
            }
        }

        /// <summary>Condition on the tags of the clips, for example to use other clips while an object is carried. Where no clip meets it, it is ignored.</summary>
        public TagFilter Filter { get; set; }

        AirborneClip? Read(ClipRange clip, int impact, ulong tags)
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
            return new AirborneClip(clip, takeoff, landing, apex, _data.Root[apex].Position.Y - _data.Root[first].Position.Y > 0.15f, impact, tags, before, after);
        }

        /// <summary>Selects the clip for leaving the ground. Returns the index in <see cref="Clips"/>, or -1 if there is none.</summary>
        /// <param name="rises">True for a jump, false for a fall.</param>
        /// <param name="velocity">Horizontal velocity in character space in metres per second.</param>
        /// <param name="shown">The current frame in the database, or -1.</param>
        /// <param name="scale">Size of the character relative to the source model.</param>
        public int PickTakeoff(bool rises, Vector2 velocity, int shown, float scale)
        {
            int best = PickTakeoff(rises, velocity, shown, scale, Filter);
            return best >= 0 ? best : PickTakeoff(rises, velocity, shown, scale, default);
        }

        int PickTakeoff(bool rises, Vector2 velocity, int shown, float scale, TagFilter filter)
        {
            int best = -1;
            float least = float.PositiveInfinity;
            for (int i = 0; i < _clips.Count; i++)
            {
                AirborneClip clip = _clips[i];
                if (clip.Takeoff < 0 || clip.Rises != rises || !filter.Allows(clip.Tags)) continue;
                float cost = Vector2.DistanceSquared(clip.TakeoffVelocity * scale, velocity) * VelocityWeight + (shown >= 0 ? _data.Database.PoseDistance(shown, clip.Takeoff) : 0f);
                if (cost < least) (best, least) = (i, cost);
            }
            return best;
        }

        /// <summary>Selects a clip that stays in the air, for falls that are longer than the takeoff clip. -1 if there is none.</summary>
        public int PickFall()
        {
            int first = -1;
            for (int i = 0; i < _clips.Count; i++)
            {
                if (_clips[i].Takeoff >= 0 || _clips[i].Landing >= 0) continue;
                if (Filter.Allows(_clips[i].Tags)) return i;
                if (first < 0) first = i;
            }
            return first;
        }

        /// <summary>Determines whether a landing clip has to be started now. While a better matching pose follows before the landing, it returns false.</summary>
        /// <param name="impact">Impact of the landing, see <see cref="AirborneClip.Impact"/>. If there is no such clip, the next lighter one is used, then the next
        /// heavier one.</param>
        /// <param name="velocity">Horizontal velocity in character space after the landing in metres per second.</param>
        /// <param name="shown">The current frame in the database, or -1.</param>
        /// <param name="remaining">Time until the landing in seconds.</param>
        /// <param name="index">Index of the landing clip in <see cref="Clips"/>.</param>
        /// <param name="frame">Frame to start it at.</param>
        public bool PlanLanding(int impact, Vector2 velocity, int shown, float remaining, float scale, out int index, out int frame)
        {
            (index, frame) = (-1, -1);
            TagFilter filter = Filter;
            float nearest = Nearest(ref impact, velocity, scale, filter);
            if (float.IsInfinity(nearest)) nearest = Nearest(ref impact, velocity, scale, filter = default);
            if (float.IsInfinity(nearest)) return false;

            AirborneClip playing = default;
            foreach (AirborneClip clip in _clips) if (shown >= 0 && clip.Contains(shown)) playing = clip;
            float least = float.PositiveInfinity, wait = 0f;
            for (int i = 0; i < _clips.Count; i++)
            {
                AirborneClip clip = _clips[i];
                if (clip.Landing < 0 || clip.Impact != impact || !filter.Allows(clip.Tags) || Vector2.Distance(clip.LandingVelocity * scale, velocity) > nearest + 0.5f) continue;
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

        /// <summary>Difference between the velocity and the one of the closest landing clip. Without a clip for the impact it is changed to another one.</summary>
        float Nearest(ref int impact, Vector2 velocity, float scale, TagFilter filter)
        {
            float nearest = float.PositiveInfinity;
            int used = -1;
            foreach (AirborneClip clip in _clips)
            {
                if (clip.Landing < 0 || !filter.Allows(clip.Tags)) continue;
                bool closer = used < 0 || Rank(clip.Impact, impact) < Rank(used, impact);
                if (!closer && clip.Impact != used) continue;
                float away = Vector2.Distance(clip.LandingVelocity * scale, velocity);
                nearest = closer ? away : MathF.Min(nearest, away);
                used = clip.Impact;
            }
            if (used >= 0) impact = used;
            return nearest;

            // Lighter ones before heavier ones, each beginning with the closest.
            static int Rank(int of, int wanted) => of <= wanted ? wanted - of : of;
        }
    }
}
