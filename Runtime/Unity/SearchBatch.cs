#nullable enable
using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Posefinder.Unity
{
    /// <summary>Executes the pose searches of several characters in one parallel job.</summary>
    public sealed unsafe class SearchBatch : IDisposable
    {
        struct Query
        {
            public DatabaseView Database;
            public SearchRequest Request;
            public int Row;
        }

        [BurstCompile(FloatMode = FloatMode.Fast, FloatPrecision = FloatPrecision.Standard)]
        struct Job : IJobParallelFor
        {
            [ReadOnly] public NativeArray<Query> Queries;
            [ReadOnly] public NativeArray<float> Rows;
            [WriteOnly] public NativeArray<SearchResult> Results;

            public void Execute(int index)
            {
                Query query = Queries[index];
                var everything = new FrameRange(0, query.Database.FrameCount);
                float* row = (float*)Rows.GetUnsafeReadOnlyPtr() + query.Row;
                Results[index] = Search.Find(query.Database, row, &everything, 1, query.Request);
            }
        }

        readonly List<Matcher> _asking = new List<Matcher>();
        NativeArray<Query> _queries;
        NativeArray<float> _rows;
        NativeArray<SearchResult> _results;
        int _used;

        /// <summary>Number of queued searches.</summary>
        public int Count => _asking.Count;

        /// <summary>Queues a search for a character if one is due.</summary>
        public void Ask(Matcher matcher, MotionDatabase database, RootPose body, ITrajectory ahead, in TagFilter filter)
        {
            int stride = matcher.Data.Database.Schema.Stride;
            Grow(ref _rows, _used + stride);
            if (!matcher.Prepare(body, ahead, filter, _rows.AsSpan().Slice(_used, stride), out SearchRequest request)) return;
            Grow(ref _queries, _asking.Count + 1);
            _queries[_asking.Count] = new Query { Database = database.View, Request = request, Row = _used };
            _asking.Add(matcher);
            _used += stride;
        }

        /// <summary>Executes the queued searches and applies the results.</summary>
        public void Run()
        {
            if (_asking.Count == 0) return;
            Grow(ref _results, _asking.Count);
            var job = new Job { Queries = _queries, Rows = _rows, Results = _results };
            if (_asking.Count == 1) job.Run(1);
            else job.Schedule(_asking.Count, 1).Complete();
            for (int i = 0; i < _asking.Count; i++) _asking[i].Apply(_results[i]);
            _asking.Clear();
            _used = 0;
        }

        static void Grow<T>(ref NativeArray<T> array, int size) where T : struct
        {
            if (array.IsCreated && array.Length >= size) return;
            var larger = new NativeArray<T>(Math.Max(size, array.IsCreated ? array.Length * 2 : 16), Allocator.Persistent);
            if (array.IsCreated)
            {
                NativeArray<T>.Copy(array, larger, array.Length);
                array.Dispose();
            }
            array = larger;
        }

        public void Dispose()
        {
            if (_queries.IsCreated) _queries.Dispose();
            if (_rows.IsCreated) _rows.Dispose();
            if (_results.IsCreated) _results.Dispose();
        }
    }
}
