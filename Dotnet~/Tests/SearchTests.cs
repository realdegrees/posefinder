using NUnit.Framework;

namespace Posefinder.Tests;

public unsafe class SearchTests
{
    static SearchRequest Any => new() { Current = -1 };

    static (int frame, float cost) Slowly(Database db, float[] query, TagFilter filter, FrameRange[] ranges)
    {
        int best = -1;
        float cost = float.PositiveInfinity;
        fixed (float* rows = db.Rows, asked = query)
            foreach (FrameRange range in ranges)
                for (int f = range.Start; f < range.End; f++)
                {
                    ulong tags = db.Tags[f];
                    if ((tags & filter.All) != filter.All || (tags & (filter.None | Database.NoEntry)) != 0) continue;
                    if (filter.Any != 0 && (tags & filter.Any) == 0) continue;
                    float off = Search.Distance(rows + f * db.Schema.Stride, asked, db.Schema.Stride);
                    if (off < cost) (best, cost) = (f, off);
                }
        return (best, cost);
    }

    static float[] Between(Database db, Random random)
    {
        float[] a = Made.Row(db, random.Next(db.FrameCount)), b = Made.Row(db, random.Next(db.FrameCount));
        float t = random.NextSingle() * 1.4f - 0.2f;
        for (int i = 0; i < a.Length; i++) a[i] += (b[i] - a[i]) * t;
        return a;
    }

    [Test]
    public void Result_equals_exhaustive_search([Range(1, 6)] int seed)
    {
        Database db = Made.Mixed(Made.Schema(), seed, tags: new[] { new TagRange(1, 0, 20), new TagRange(2, 10, 30), new TagRange(4, 25, 39) });
        var random = new Random(seed);
        for (int i = 0; i < 300; i++)
        {
            float[] query = Between(db, random);
            var filter = new TagFilter { All = (ulong)random.Next(4), Any = (ulong)random.Next(8), None = random.Next(3) == 0 ? 4ul : 0ul };
            int middle = random.Next(db.FrameCount);
            var ranges = i % 2 == 0
                ? new[] { new FrameRange(0, db.FrameCount) }
                : new[] { new FrameRange(middle / 2, middle), new FrameRange(middle + 7, db.FrameCount) };
            SearchResult found = Made.Find(db, query, new SearchRequest { Current = -1, Filter = filter }, ranges);
            Assert.That((found.Frame, found.Cost), Is.EqualTo(Slowly(db, query, filter, ranges)));
        }
    }

    [Test]
    public void Bounding_boxes_reduce_the_evaluated_frames()
    {
        Database db = Made.Mixed(Made.Schema(), clips: 100);
        SearchResult found = Made.Find(db, Made.Row(db, 1234), Any);
        Assert.That(found.Frame, Is.EqualTo(1234));
        Assert.That(found.Compared, Is.LessThan(db.FrameCount / 2));
    }

    [Test]
    public void First_frame_is_selected_on_a_tie()
    {
        Clip same = Made.Walk("same", 2f, 0.3f);
        Database db = DatabaseBuilder.Build(Made.Schema(), new[] { same, Made.Walk("other", 4f), same });
        Assert.That(Made.Find(db, Made.Row(db, 122 + 30), Any).Frame, Is.EqualTo(30));
    }

    [Test]
    public void Continuing_pose_bias_is_applied()
    {
        Database db = Made.Mixed(Made.Schema());
        float[] query = Made.Row(db, 500);
        SearchResult free = Made.Find(db, query, new SearchRequest { Current = 20 });
        Assert.That(free.Frame, Is.EqualTo(500));
        SearchResult held = Made.Find(db, query, new SearchRequest { Current = 20, ContinuingPoseBias = free.CurrentCost + 1f });
        Assert.That(held.Frame, Is.EqualTo(20));
        Assert.That(held.Cost, Is.EqualTo(free.CurrentCost));
    }

    [Test]
    public void Neighbouring_frames_are_not_selected()
    {
        Database db = Made.Mixed(Made.Schema());
        SearchResult found = Made.Find(db, Made.Row(db, 500), new SearchRequest { Current = 503, SkipFrom = 498, SkipPast = 509 });
        Assert.That(found.Frame, Is.EqualTo(503).Or.LessThan(498).Or.GreaterThan(508));
    }

    [Test]
    public void Empty_filter_result_returns_no_frame()
    {
        Database db = Made.Mixed(Made.Schema());
        SearchResult found = Made.Find(db, Made.Row(db, 5), new SearchRequest { Current = -1, Filter = new TagFilter { All = 1ul << 40 } });
        Assert.That(found.Frame, Is.EqualTo(-1));
    }

    [Test]
    public void Channel_costs_sum_up_to_the_total()
    {
        Database db = Made.Mixed(Made.Schema());
        float[] query = Between(db, new Random(3));
        SearchResult found = Made.Find(db, query, Any);
        var parts = new float[db.Schema.Channels.Count];
        Explain.Costs(db, query, found.Frame, parts);
        Assert.That(parts.Sum(), Is.EqualTo(found.Cost).Within(1e-3f * (1f + found.Cost)));
    }

    [Test]
    public void Raw_query_finds_its_frame()
    {
        Database db = Made.Mixed(Made.Schema());
        var raw = new float[db.Schema.Size];
        for (int i = 0; i < raw.Length; i++) raw[i] = db.Rows[700 * db.Schema.Stride + i] / db.Scale[i] + db.Mean[i];
        var row = new float[db.Schema.Stride];
        db.Normalize(raw, row);
        Assert.That(Made.Find(db, row, Any).Frame, Is.EqualTo(700));
    }

    static Database Preferred(float preference)
    {
        Clip walk = Made.Walk("walk", 2f), like = Made.Walk("like", 2.05f), run = Made.Walk("run", 5f);
        return DatabaseBuilder.Build(Made.Schema(), new[] { walk, new Clip(like.Name, like.FrameRate, like.Root, like.Bones, preference: preference), run });
    }

    [Test]
    public void Preferred_clip_is_selected_when_it_fits_about_as_well()
    {
        int Picked(float preference, int from)
        {
            Database db = Preferred(preference), plain = Preferred(0f);
            float[] raw = new float[db.Schema.Size], query = new float[db.Schema.Stride];
            for (int i = 0; i < raw.Length; i++) raw[i] = plain.Scale[i] > 0f ? plain.Rows[from * plain.Schema.Stride + i] / plain.Scale[i] + plain.Mean[i] : plain.Mean[i];
            db.Normalize(raw, query);
            return db.ClipAt(Made.Find(db, query, Any).Frame);
        }
        Assert.That(Picked(0f, 10), Is.EqualTo(0));
        Assert.That(Picked(2f, 10), Is.EqualTo(1));
        Assert.That(Picked(2f, 140), Is.EqualTo(2), "a clip that fits much better is still selected");
        Assert.That(Preferred(0f).Schema.HasPreference, Is.False);
    }

    [Test]
    public void Preference_does_not_change_the_result_of_the_boxes()
    {
        Database db = Preferred(1f);
        var random = new Random(3);
        for (int i = 0; i < 200; i++)
        {
            float[] query = Between(db, random);
            query[db.Schema.Size] = 0f;
            var all = new[] { new FrameRange(0, db.FrameCount) };
            SearchResult found = Made.Find(db, query, Any, all);
            Assert.That((found.Frame, found.Cost), Is.EqualTo(Slowly(db, query, default, all)));
        }
    }
}
