#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Posefinder
{
    /// <summary>A range of frames with tags. Both ends are inclusive.</summary>
    public readonly struct TagRange
    {
        public readonly ulong Tags;
        public readonly int First, Last;

        public TagRange(ulong tags, int first, int last)
        {
            Tags = tags;
            First = first;
            Last = last;
        }
    }

    /// <summary>A clip sampled for baking: the root path and the positions of the schema bones per frame.</summary>
    public sealed class Clip
    {
        public string Name { get; }
        public float FrameRate { get; }
        public RootPose[] Root { get; }
        /// <summary>World positions of all bones, frame by frame, in the order of the schema.</summary>
        public Vector3[] Bones { get; }
        /// <summary>The first and the last frame show the same pose, and playback continues at the start.</summary>
        public bool Loops { get; }
        public IReadOnlyList<TagRange> Tags { get; }
        /// <summary>Cost by which this clip may be worse than a clip without a preference and is still selected. 0 or more.</summary>
        public float Preference { get; }

        public int FrameCount => Root.Length;

        public Clip(string name, float frameRate, RootPose[] root, Vector3[] bones, bool loops = false, IReadOnlyList<TagRange>? tags = null, float preference = 0f)
        {
            if (root.Length < 2) throw new ArgumentException($"{name} has fewer than two frames.", nameof(root));
            if (!(frameRate > 0f)) throw new ArgumentOutOfRangeException(nameof(frameRate));
            if (bones.Length % root.Length != 0) throw new ArgumentException($"{name} does not contain all bones for every frame.", nameof(bones));
            Name = name;
            FrameRate = frameRate;
            Root = root;
            Bones = bones;
            Loops = loops;
            Tags = tags ?? Array.Empty<TagRange>();
            if (!(preference >= 0f)) throw new ArgumentOutOfRangeException(nameof(preference));
            Preference = preference;
            foreach (TagRange range in Tags)
                if (range.First < 0 || range.Last >= root.Length || range.First > range.Last)
                    throw new ArgumentException($"{name} has {root.Length} frames, but a tag range from {range.First} to {range.Last}.", nameof(tags));
        }

        /// <summary>Root pose at a fractional frame. Outside of a non-looping clip it is extrapolated from the movement at the respective end.</summary>
        public RootPose RootAt(float frame)
        {
            int last = Root.Length - 1;
            if (frame >= 0f && frame <= last) return Within(frame);
            if (Loops)
            {
                int laps = (int)MathF.Floor(frame / last);
                RootPose lap = Root[0].To(Root[last]);
                RootPose at = Root[0].To(Within(frame - laps * last));
                RootPose start = Root[0];
                for (int i = 0; i < laps; i++) start = start.Then(lap);
                RootPose back = Root[last].To(Root[0]);
                for (int i = 0; i > laps; i--) start = start.Then(back);
                return start.Then(at);
            }
            bool after = frame > last;
            RootPose end = after ? Root[last] : Root[0];
            Vector3 step = after ? Root[last].Position - Root[last - 1].Position : Root[1].Position - Root[0].Position;
            return new RootPose(end.Position + step * (after ? frame - last : frame), end.Yaw);
        }

        RootPose Within(float frame)
        {
            int a = Math.Min((int)frame, Root.Length - 2);
            float t = frame - a;
            RootPose from = Root[a], to = Root[a + 1];
            float turn = MathF.IEEERemainder(to.Yaw - from.Yaw, 2f * MathF.PI);
            return new RootPose(Vector3.Lerp(from.Position, to.Position, t), from.Yaw + turn * t);
        }
    }
}
