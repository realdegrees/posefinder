#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Posefinder
{
    public readonly struct ClipRange
    {
        public readonly string Name;
        public readonly float FrameRate;
        public readonly bool Loops;
        /// <summary>First frame of the clip in the database and the frame after its last.</summary>
        public readonly int Start, End;

        public ClipRange(string name, float frameRate, bool loops, int start, int end)
        {
            Name = name;
            FrameRate = frameRate;
            Loops = loops;
            Start = start;
            End = end;
        }
    }

    /// <summary>The features of all frames of all clips, normalized, with bounding boxes over consecutive frames that accelerate the search.</summary>
    public sealed class Database
    {
        /// <summary>Number of frames covered by a small and by a large bounding box.</summary>
        public const int SmallBox = 16, LargeBox = 64;

        /// <summary>Reserved tag of frames the search does not select. It is set by the bake and by annotations. The other 63 tags are available.</summary>
        public const ulong NoEntry = 1UL << 63;

        public Schema Schema { get; }
        public IReadOnlyList<ClipRange> Clips { get; }
        public int FrameCount { get; }

        /// <summary>Normalized features, <see cref="Schema.Stride"/> values per frame: (raw - Mean) * Scale.</summary>
        public float[] Rows { get; }
        public ulong[] Tags { get; }
        public float[] Mean { get; }
        public float[] Scale { get; }
        /// <summary>Per box the minimum of each feature, followed by the maximum of each feature.</summary>
        public float[] SmallBoxes { get; }
        public float[] LargeBoxes { get; }
        /// <summary>Per box the tags present on at least one of its frames, followed by the tags present on all of them.</summary>
        public ulong[] SmallTags { get; }
        public ulong[] LargeTags { get; }

        /// <summary>Restores a baked database. New databases are created by <see cref="DatabaseBuilder"/>.</summary>
        public Database(Schema schema, IReadOnlyList<ClipRange> clips, float[] rows, ulong[] tags, float[] mean, float[] scale)
        {
            Schema = schema;
            Clips = clips;
            Rows = rows;
            Tags = tags;
            Mean = mean;
            Scale = scale;
            FrameCount = tags.Length;
            SmallBoxes = Boxes(rows, schema.Stride, FrameCount, SmallBox);
            LargeBoxes = Boxes(rows, schema.Stride, FrameCount, LargeBox);
            SmallTags = TagsOf(tags, SmallBox);
            LargeTags = TagsOf(tags, LargeBox);
        }

        public int ClipAt(int frame)
        {
            int low = 0, high = Clips.Count - 1;
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                if (Clips[mid].Start <= frame) low = mid;
                else high = mid - 1;
            }
            return low;
        }

        /// <summary>Normalizes raw features given in the order of the schema.</summary>
        public void Normalize(ReadOnlySpan<float> raw, Span<float> row)
        {
            for (int i = 0; i < Schema.Size; i++) row[i] = (raw[i] - Mean[i]) * Scale[i];
            row.Slice(Schema.Size, Schema.Stride - Schema.Size).Clear();
        }

        /// <summary>Difference between two frames in the positions and velocities of the bones, as the sum of squared normalized features.</summary>
        public float PoseDistance(int a, int b)
        {
            float sum = 0f;
            for (int c = 0; c < Schema.Channels.Count; c++)
            {
                if (Schema.Channels[c].Kind is not (ChannelKind.BonePosition or ChannelKind.BoneVelocity)) continue;
                for (int i = Schema.Offset(c); i < Schema.Offset(c) + Schema.Channels[c].Size; i++)
                {
                    float off = Rows[a * Schema.Stride + i] - Rows[b * Schema.Stride + i];
                    sum += off * off;
                }
            }
            return sum;
        }

        static ulong[] TagsOf(ulong[] tags, int size)
        {
            var boxes = new ulong[(tags.Length + size - 1) / size * 2];
            for (int i = 1; i < boxes.Length; i += 2) boxes[i] = ulong.MaxValue;
            for (int frame = 0; frame < tags.Length; frame++)
            {
                boxes[frame / size * 2] |= tags[frame];
                boxes[frame / size * 2 + 1] &= tags[frame];
            }
            return boxes;
        }

        static float[] Boxes(float[] rows, int stride, int frames, int size)
        {
            int count = (frames + size - 1) / size;
            var boxes = new float[count * stride * 2];
            for (int box = 0; box < count; box++)
            {
                Span<float> low = boxes.AsSpan(box * stride * 2, stride), high = boxes.AsSpan(box * stride * 2 + stride, stride);
                low.Fill(float.PositiveInfinity);
                high.Fill(float.NegativeInfinity);
                int end = Math.Min(frames, (box + 1) * size);
                for (int frame = box * size; frame < end; frame++)
                {
                    for (int i = 0; i < stride; i++)
                    {
                        float value = rows[frame * stride + i];
                        if (value < low[i]) low[i] = value;
                        if (value > high[i]) high[i] = value;
                    }
                }
            }
            return boxes;
        }
    }

    public static class DatabaseBuilder
    {
        /// <param name="tail">Time in seconds at the end of non-looping clips that is excluded from the search.</param>
        public static Database Build(Schema schema, IReadOnlyList<Clip> clips, float tail = 0.2f)
        {
            if (clips.Count == 0) throw new ArgumentException("A database needs at least one clip.", nameof(clips));
            int frames = 0;
            var ranges = new ClipRange[clips.Count];
            for (int i = 0; i < clips.Count; i++)
            {
                Clip clip = clips[i];
                if (clip.Bones.Length != clip.FrameCount * schema.Bones.Count)
                    throw new ArgumentException($"{clip.Name} does not contain the {schema.Bones.Count} bones of the schema.", nameof(clips));
                ranges[i] = new ClipRange(clip.Name, clip.FrameRate, clip.Loops, frames, frames + clip.FrameCount);
                frames += clip.FrameCount;
            }

            int stride = schema.Stride;
            var rows = new float[frames * stride];
            var tags = new ulong[frames];
            for (int i = 0; i < clips.Count; i++)
            {
                Clip clip = clips[i];
                int start = ranges[i].Start;
                for (int frame = 0; frame < clip.FrameCount; frame++)
                    Measure(schema, clip, frame, rows.AsSpan((start + frame) * stride, stride));
                foreach (TagRange range in clip.Tags)
                    for (int frame = range.First; frame <= range.Last; frame++) tags[start + frame] |= range.Tags;
                int blocked = clip.Loops ? 1 : Math.Min(clip.FrameCount, 1 + (int)MathF.Ceiling(tail * clip.FrameRate));
                for (int frame = clip.FrameCount - blocked; frame < clip.FrameCount; frame++) tags[start + frame] |= Database.NoEntry;
            }

            var mean = new float[schema.Size];
            var scale = new float[schema.Size];
            for (int c = 0; c < schema.Channels.Count; c++)
            {
                Channel channel = schema.Channels[c];
                int offset = schema.Offset(c);
                double variance = 0;
                for (int i = offset; i < offset + channel.Size; i++)
                {
                    double sum = 0, squares = 0;
                    for (int frame = 0; frame < frames; frame++) sum += rows[frame * stride + i];
                    double average = sum / frames;
                    for (int frame = 0; frame < frames; frame++)
                    {
                        double off = rows[frame * stride + i] - average;
                        squares += off * off;
                    }
                    mean[i] = (float)average;
                    variance += squares / frames;
                }
                // All axes of a channel share one standard deviation, which preserves their proportions. Channels without variation are ignored.
                double spread = Math.Sqrt(variance / channel.Size);
                float factor = spread > 1e-5 ? (float)(Math.Sqrt(channel.Weight) / spread) : 0f;
                for (int i = offset; i < offset + channel.Size; i++) scale[i] = factor;
            }
            for (int frame = 0; frame < frames; frame++)
                for (int i = 0; i < schema.Size; i++)
                    rows[frame * stride + i] = (rows[frame * stride + i] - mean[i]) * scale[i];

            return new Database(schema, ranges, rows, tags, mean, scale);
        }

        static void Measure(Schema schema, Clip clip, int frame, Span<float> raw)
        {
            RootPose root = clip.RootAt(frame);
            for (int c = 0; c < schema.Channels.Count; c++)
            {
                Channel channel = schema.Channels[c];
                Span<float> at = raw.Slice(schema.Offset(c), channel.Size);
                switch (channel.Kind)
                {
                    case ChannelKind.BonePosition:
                        Write(at, root.ToLocalPoint(Bone(schema, clip, frame, channel.Bone)));
                        break;
                    case ChannelKind.BoneVelocity:
                        int before = Math.Max(0, frame - 1), after = Math.Min(clip.FrameCount - 1, frame + 1);
                        Vector3 moved = Bone(schema, clip, after, channel.Bone) - Bone(schema, clip, before, channel.Bone);
                        Write(at, root.ToLocalDirection(moved) * (clip.FrameRate / (after - before)));
                        break;
                    case ChannelKind.TrajectoryPosition:
                        Vector3 there = root.ToLocalPoint(clip.RootAt(frame + channel.Time * clip.FrameRate).Position);
                        at[0] = there.X;
                        at[1] = there.Z;
                        break;
                    case ChannelKind.TrajectoryFacing:
                        Vector2 facing = root.To(clip.RootAt(frame + channel.Time * clip.FrameRate)).Forward;
                        at[0] = facing.X;
                        at[1] = facing.Y;
                        break;
                    case ChannelKind.RootVelocity:
                        Vector3 travelled = clip.RootAt(frame + 1).Position - clip.RootAt(frame - 1).Position;
                        Vector3 velocity = root.ToLocalDirection(travelled) * (clip.FrameRate / 2f);
                        at[0] = velocity.X;
                        at[1] = velocity.Z;
                        break;
                }
            }
        }

        static Vector3 Bone(Schema schema, Clip clip, int frame, int bone) => clip.Bones[frame * schema.Bones.Count + bone];

        static void Write(Span<float> at, Vector3 value)
        {
            at[0] = value.X;
            at[1] = value.Y;
            at[2] = value.Z;
        }
    }
}
