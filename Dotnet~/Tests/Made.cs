using System.Numerics;

namespace Posefinder.Tests;

/// <summary>Generated clips: a character with a pelvis and two feet that swing while walking.</summary>
static class Made
{
    public static readonly string[] Bones = { "pelvis", "foot_l", "foot_r" };

    public static Schema Schema(float trajectory = 1f, float pose = 1f) => new(Bones, new[]
    {
        Channel.TrajectoryPosition(-0.3f, trajectory), Channel.TrajectoryPosition(0.3f, trajectory), Channel.TrajectoryPosition(0.6f, trajectory),
        Channel.TrajectoryFacing(0.3f, trajectory), Channel.TrajectoryFacing(0.6f, trajectory),
        Channel.BonePosition(1, pose), Channel.BonePosition(2, pose),
        Channel.BoneVelocity(0, pose), Channel.BoneVelocity(1, pose), Channel.BoneVelocity(2, pose),
        Channel.RootVelocity(pose),
    });

    /// <param name="turn">Radians per second.</param>
    /// <param name="drift">Yaw of the movement direction relative to the facing.</param>
    public static Clip Walk(string name, float speed, float turn = 0f, float drift = 0f, int frames = 61, bool loops = false,
        RootPose from = default, TagRange[]? tags = null)
    {
        const float rate = 30f;
        var root = new RootPose[frames];
        var bones = new Vector3[frames * Bones.Length];
        var at = from;
        for (int i = 0; i < frames; i++)
        {
            root[i] = at;
            float phase = 2f * MathF.PI * i / 30f;
            bones[i * 3] = at.ToWorldPoint(new Vector3(0f, 0.95f + 0.02f * MathF.Cos(2f * phase), 0f));
            bones[i * 3 + 1] = at.ToWorldPoint(new Vector3(-0.1f, 0.1f * MathF.Max(0f, MathF.Cos(phase)), 0.2f * speed * MathF.Sin(phase)));
            bones[i * 3 + 2] = at.ToWorldPoint(new Vector3(0.1f, 0.1f * MathF.Max(0f, -MathF.Cos(phase)), -0.2f * speed * MathF.Sin(phase)));
            var step = new Vector3(MathF.Sin(drift), 0f, MathF.Cos(drift)) * (speed / rate);
            at = at.Then(new RootPose(step, turn / rate));
        }
        return new Clip(name, rate, root, bones, loops, tags);
    }

    public static Database Mixed(Schema schema, int seed = 1, int clips = 24, TagRange[]? tags = null)
    {
        var random = new Random(seed);
        var list = new List<Clip>();
        for (int i = 0; i < clips; i++)
            list.Add(Walk($"clip{i}", 1f + 4f * random.NextSingle(), random.NextSingle() * 4f - 2f, random.NextSingle() * 6f - 3f,
                40 + random.Next(100), tags: tags));
        return DatabaseBuilder.Build(schema, list);
    }

    public static unsafe SearchResult Find(Database db, float[] query, SearchRequest request, params FrameRange[] ranges)
    {
        if (ranges.Length == 0) ranges = new[] { new FrameRange(0, db.FrameCount) };
        fixed (float* rows = db.Rows, small = db.SmallBoxes, large = db.LargeBoxes, asked = query)
        fixed (ulong* tags = db.Tags, smallTags = db.SmallTags, largeTags = db.LargeTags)
        fixed (FrameRange* where = ranges)
        {
            var view = new DatabaseView
            {
                Rows = rows, Tags = tags, SmallBoxes = small, LargeBoxes = large, SmallTags = smallTags, LargeTags = largeTags, FrameCount = db.FrameCount, Stride = db.Schema.Stride,
            };
            return Search.Find(view, asked, where, ranges.Length, request);
        }
    }

    public static float[] Row(Database db, int frame) => db.Rows.AsSpan(frame * db.Schema.Stride, db.Schema.Stride).ToArray();
}
