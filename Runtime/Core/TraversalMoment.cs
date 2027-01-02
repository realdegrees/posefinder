#nullable enable
using System;

namespace Posefinder
{
    /// <summary>
    /// The frames of a traversal clip at which a character can join it, and the nearest frame if there is none. The distances of the frames are added one by one, so that the values
    /// can come from any table. Plain values without memory allocation, for a game that plans its movement in a simulation of its own.
    /// </summary>
    public struct JoinFrames
    {
        public int First, Last;
        /// <summary>Whether the frames are within the limits. Otherwise <see cref="First"/> and <see cref="Last"/> are the nearest frame.</summary>
        public bool Fits;
        bool _any, _ends;

        /// <summary>Adds a frame for a character that catches an edge in the air, from the last frame of the pull back to the takeoff. The frames after which the clip hangs lower
        /// than the character again do not count, so that nothing moves the character down. If the clip passes its height between two frames, the later one is used.</summary>
        /// <param name="lower">Distance in metres by which the clip hangs lower below the edge than the character in this frame.</param>
        /// <param name="mostLower">Limit of that distance.</param>
        /// <param name="mostHigher">Distance in metres by which the clip may hang higher.</param>
        /// <returns>False if no earlier frame can count.</returns>
        public bool AddCatch(int frame, float lower, float mostLower, float mostHigher)
        {
            if (_ends) return false;
            if (lower > mostLower)
            {
                if (!Fits)
                {
                    Fits = _any;
                    First = Last = _any ? frame + 1 : frame;
                }
                _ends = true;
                return false;
            }
            _any = true;
            if (lower < -mostHigher)
            {
                if (!Fits) First = Last = frame;
                return true;
            }
            if (!Fits) Last = frame;
            Fits = true;
            First = frame;
            return true;
        }

        /// <summary>Adds a frame for a character on the ground, from the start of the clip to the last frame at which it can be joined.</summary>
        /// <param name="farther">Distance in metres by which the clip is farther from the obstacle than the character in this frame.</param>
        /// <param name="most">Limit of the difference in both directions.</param>
        public void AddApproach(int frame, float farther, float most)
        {
            bool first = !_any;
            _any = true;
            if (farther > most || farther < -most)
            {
                // A character farther away than the clip ever is joins it at its start, a nearer one as late as possible
                if (first) _ends = farther < 0f;
                if (!Fits && (first || !_ends)) First = Last = frame;
                return;
            }
            if (!Fits) First = frame;
            Fits = true;
            Last = frame;
        }
    }

    /// <summary>Which clips are used at a speed: those captured near it, and where there are none the nearest ones. Speeds are compared by their ratio, as that is how much faster or
    /// slower a clip has to be played.</summary>
    public struct SpeedFit
    {
        float _speed, _most, _nearest;
        bool _covered, _counts;

        /// <param name="speed">Speed of the character in metres per second, more than 0.</param>
        /// <param name="range">Share by which a clip is played faster or slower at most.</param>
        /// <param name="counts">Whether the speed is compared at all.</param>
        public static SpeedFit Of(float speed, float range, bool counts = true)
        {
            SpeedFit fit = default;
            fit._speed = speed;
            fit._most = 1f + range;
            fit._nearest = float.MaxValue;
            fit._counts = counts;
            return fit;
        }

        /// <summary>Adds the speed of a clip that can be used. All of them have to be added before <see cref="Allows"/> is asked.</summary>
        /// <param name="captured">Speed of the clip in metres per second, more than 0.</param>
        public void Add(float captured)
        {
            _covered |= Covers(captured);
            float off = Off(captured);
            if (off < _nearest) _nearest = off;
        }

        /// <summary>Whether a clip of this speed is used.</summary>
        /// <param name="similar">Factor by which the speed of a clip may be farther away than the nearest one if none covers the speed of the character.</param>
        public readonly bool Allows(float captured, float similar) => !_counts || (_covered ? Covers(captured) : Off(captured) <= _nearest * similar);

        /// <summary>Whether a clip of this speed can be played at the speed of the character.</summary>
        public readonly bool Covers(float captured)
        {
            float ratio = _speed / captured;
            return !_counts || ratio <= _most && ratio * _most >= 1f;
        }

        /// <summary>Ratio of the higher to the lower speed.</summary>
        public readonly float Off(float captured) => _speed > captured ? _speed / captured : captured / _speed;
    }

    /// <summary>The clip and the frame with the lowest cost. A lower rank takes precedence over every cost.</summary>
    public struct BestFrame
    {
        public int Rank, Clip, Frame;
        public float Cost;

        /// <summary>No clip yet.</summary>
        public static BestFrame None()
        {
            BestFrame best = default;
            best.Rank = int.MaxValue;
            best.Clip = best.Frame = -1;
            best.Cost = float.MaxValue;
            return best;
        }

        public readonly bool Known => Clip >= 0;

        /// <summary>Takes a frame if it is better than the best one so far. The first one is kept on a tie.</summary>
        public void Add(int rank, int clip, int frame, float cost)
        {
            if (rank > Rank || rank == Rank && cost >= Cost || cost >= float.MaxValue) return;
            Rank = rank;
            Clip = clip;
            Frame = frame;
            Cost = cost;
        }

        /// <summary>Cost added to a motion that was one of the last two: the whole for the last one and half of it for the one before. Another motion is then selected if it fits
        /// about as well. Motions are numbered from 1, 0 is none.</summary>
        public static float Repetition(int motion, int last, int beforeLast, float cost)
            => motion == last && last > 0 ? cost : motion == beforeLast && beforeLast > 0 ? cost * 0.5f : 0f;
    }
}
