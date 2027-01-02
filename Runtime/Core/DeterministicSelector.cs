#nullable enable
using System;
using System.Collections.Generic;

namespace Posefinder
{
    /// <summary>An option of a <see cref="DeterministicSelector"/> with the range of values it supports. All values are integers, for example millimetres.</summary>
    public sealed class Variant
    {
        public string Name { get; }
        /// <summary>Per measure the minimum and maximum supported value and the value the option was captured at.</summary>
        public IReadOnlyList<int> Min { get; }
        public IReadOnlyList<int> Max { get; }
        public IReadOnlyList<int> Ideal { get; }

        public Variant(string name, IReadOnlyList<int> min, IReadOnlyList<int> max, IReadOnlyList<int> ideal)
        {
            if (min.Count != max.Count || min.Count != ideal.Count)
                throw new ArgumentException($"{name} must specify minimum, maximum and ideal value for every measure.");
            for (int i = 0; i < min.Count; i++)
                if (min[i] > max[i]) throw new ArgumentException($"{name} has an empty range for measure {i}: {min[i]} to {max[i]}.");
            Name = name;
            Min = min;
            Max = max;
            Ideal = ideal;
        }
    }

    /// <summary>Selects an option using integer arithmetic only. The same measures result in the same option on every machine and in every replay, which networked
    /// games require for choices that move a character.</summary>
    public sealed class DeterministicSelector
    {
        readonly Variant[] _variants;
        readonly int[] _weights;

        public IReadOnlyList<Variant> Variants => _variants;

        /// <param name="weights">Weight of the deviation from the captured value, per measure.</param>
        public DeterministicSelector(IReadOnlyList<Variant> variants, IReadOnlyList<int> weights)
        {
            _variants = new Variant[variants.Count];
            _weights = new int[weights.Count];
            for (int i = 0; i < _weights.Length; i++)
            {
                if (weights[i] < 0) throw new ArgumentOutOfRangeException(nameof(weights));
                _weights[i] = weights[i];
            }
            for (int i = 0; i < _variants.Length; i++)
            {
                _variants[i] = variants[i];
                if (variants[i].Min.Count != _weights.Length)
                    throw new ArgumentException($"{variants[i].Name} has {variants[i].Min.Count} measures, but {_weights.Length} weights were given.");
            }
        }

        /// <summary>Whether an option supports all measures.</summary>
        public bool Supports(int variant, ReadOnlySpan<int> measures)
        {
            if (measures.Length != _weights.Length) throw new ArgumentException("One value per measure is required.", nameof(measures));
            for (int i = 0; i < measures.Length; i++) if (measures[i] < _variants[variant].Min[i] || measures[i] > _variants[variant].Max[i]) return false;
            return true;
        }

        /// <summary>Index of the closest option that supports all measures, or -1. The first one is selected on a tie.</summary>
        /// <param name="measures">One value per measure.</param>
        /// <param name="available">Per option whether it can be selected. All of them if it is empty.</param>
        public int Pick(ReadOnlySpan<int> measures, ReadOnlySpan<bool> available = default)
        {
            if (measures.Length != _weights.Length) throw new ArgumentException("One value per measure is required.", nameof(measures));
            int best = -1;
            long bestOff = long.MaxValue;
            for (int v = 0; v < _variants.Length; v++)
            {
                if (available.Length > 0 && !available[v]) continue;
                Variant variant = _variants[v];
                long off = 0;
                bool serves = true;
                for (int i = 0; i < measures.Length && serves; i++)
                {
                    serves = measures[i] >= variant.Min[i] && measures[i] <= variant.Max[i];
                    off += Math.Abs((long)measures[i] - variant.Ideal[i]) * _weights[i];
                }
                if (!serves || off >= bestOff) continue;
                best = v;
                bestOff = off;
            }
            return best;
        }
    }
}
