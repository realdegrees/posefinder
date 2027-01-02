#nullable enable
using System;
using System.Collections.Generic;

namespace Posefinder
{
    public enum ChannelKind
    {
        /// <summary>Position of a bone in character space. 3 values.</summary>
        BonePosition,
        /// <summary>Velocity of a bone in character space. 3 values.</summary>
        BoneVelocity,
        /// <summary>Position of the root on the ground at a time offset. 2 values.</summary>
        TrajectoryPosition,
        /// <summary>Facing direction at a time offset. 2 values.</summary>
        TrajectoryFacing,
        /// <summary>Current velocity of the root on the ground. 2 values.</summary>
        RootVelocity,
    }

    /// <summary>A feature poses are compared by.</summary>
    public readonly struct Channel
    {
        public readonly ChannelKind Kind;
        /// <summary>Index into <see cref="Schema.Bones"/> for bone channels.</summary>
        public readonly int Bone;
        /// <summary>Time offset in seconds for trajectory channels.</summary>
        public readonly float Time;
        /// <summary>Weight of the channel. Channels are normalized by their standard deviation, so equal weights have equal influence. 0 disables the
        /// channel.</summary>
        public readonly float Weight;

        Channel(ChannelKind kind, int bone, float time, float weight)
        {
            if (!(weight >= 0f)) throw new ArgumentOutOfRangeException(nameof(weight));
            Kind = kind;
            Bone = bone;
            Time = time;
            Weight = weight;
        }

        public static Channel BonePosition(int bone, float weight) => new Channel(ChannelKind.BonePosition, bone, 0f, weight);
        public static Channel BoneVelocity(int bone, float weight) => new Channel(ChannelKind.BoneVelocity, bone, 0f, weight);
        public static Channel TrajectoryPosition(float time, float weight) => new Channel(ChannelKind.TrajectoryPosition, -1, time, weight);
        public static Channel TrajectoryFacing(float time, float weight) => new Channel(ChannelKind.TrajectoryFacing, -1, time, weight);
        public static Channel RootVelocity(float weight) => new Channel(ChannelKind.RootVelocity, -1, 0f, weight);

        public int Size => Kind == ChannelKind.BonePosition || Kind == ChannelKind.BoneVelocity ? 3 : 2;
    }

    /// <summary>The channels poses are compared by and their layout in the feature vector.</summary>
    public sealed class Schema
    {
        /// <summary>Feature vectors are padded to a multiple of this number for SIMD comparison.</summary>
        public const int Lanes = 8;

        readonly int[] _offsets;

        public IReadOnlyList<string> Bones { get; }
        public IReadOnlyList<Channel> Channels { get; }
        /// <summary>Number of features.</summary>
        public int Size { get; }
        /// <summary>Number of stored values per pose including padding.</summary>
        public int Stride { get; }
        /// <summary>Whether the first value of the padding holds the cost of the clip that is added to its distance, see <see cref="Clip.Preference"/>. It is 0 in every
        /// query, so the search needs no additional comparison.</summary>
        public bool HasPreference { get; }
        /// <summary>Largest time offset of the trajectory channels in seconds.</summary>
        public float Furthest { get; }

        public Schema(IReadOnlyList<string> bones, IReadOnlyList<Channel> channels, bool hasPreference = false)
        {
            if (channels.Count == 0) throw new ArgumentException("A schema needs at least one channel.", nameof(channels));
            Bones = bones;
            Channels = channels;
            _offsets = new int[channels.Count];
            int size = 0;
            for (int i = 0; i < channels.Count; i++)
            {
                Channel channel = channels[i];
                if (channel.Size == 3 && (uint)channel.Bone >= (uint)bones.Count)
                    throw new ArgumentException($"Channel {i} refers to bone {channel.Bone}, but the schema has {bones.Count} bones.", nameof(channels));
                _offsets[i] = size;
                size += channel.Size;
                Furthest = Math.Max(Furthest, channel.Time);
            }
            Size = size;
            HasPreference = hasPreference;
            Stride = (size + (hasPreference ? 1 : 0) + Lanes - 1) / Lanes * Lanes;
        }

        public int Offset(int channel) => _offsets[channel];
    }
}
