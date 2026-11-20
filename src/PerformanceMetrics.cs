using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace APIbridge
{
    // Bounded diagnostics: no object discovery, file IO or per-frame allocation.
    internal static class PerformanceMetrics
    {
        private sealed class Samples
        {
            internal readonly double[] Values = new double[4096];
            internal long Count;
            internal double Total, Max;
            internal JObject FrameRead(int over33, int over50, int over100)
            {
                var row = Read();
                row["over_33_ms"] = over33; row["over_50_ms"] = over50; row["over_100_ms"] = over100;
                return row;
            }
            internal void Add(double value) { Values[Count++ % Values.Length] = value; Total += value; Max = Math.Max(Max, value); }
            internal JObject Read()
            {
                var values = Values.Take((int)Math.Min(Count, Values.Length)).OrderBy(x => x).ToArray();
                return new JObject { ["count"] = Count, ["total_ms"] = Total, ["mean_ms"] = Count == 0 ? 0 : Total / Count,
                    ["max_ms"] = Max, ["recent_count"] = values.Length, ["recent_p50_ms"] = Percentile(values, .50),
                    ["recent_p95_ms"] = Percentile(values, .95), ["recent_p99_ms"] = Percentile(values, .99) };
            }
            private static double Percentile(double[] values, double p)
            { return values.Length == 0 ? 0 : values[(int)((values.Length - 1) * p)];
            }
        }
        private static readonly Dictionary<string, Samples> stages = new Dictionary<string, Samples>();
        private static Samples frames = new Samples();
        private static double started;
        internal static long Raycasts, SlotProbes, StateCharacters;
        private static int over33, over50, over100;
        internal static double Now { get { return Time.realtimeSinceStartupAsDouble; } }
        internal static void Frame()
        {
            double ms = Time.unscaledDeltaTime * 1000.0;
            frames.Add(ms);
            if (ms > 33) over33++;
            if (ms > 50) over50++;
            if (ms > 100) over100++;
        }
        internal static Scope Measure(string stage) { return new Scope(stage); }
        internal struct Scope : IDisposable
        {
            private readonly string stage;
            private readonly double begin;
            internal Scope(string name) { stage = name; begin = Now; }
            public void Dispose()
            {
                if (stage == null) return;
                Samples sample;
                if (!stages.TryGetValue(stage, out sample)) stages[stage] = sample = new Samples();
                sample.Add((Now - begin) * 1000);
            }
        }
        internal static void Reset()
        { stages.Clear(); frames = new Samples(); started = Now; Raycasts = SlotProbes = StateCharacters = 0; over33 = over50 = over100 = 0; }
        internal static JObject Read()
        {
            return new JObject { ["wall_seconds"] = Now - started, ["frames"] = frames.FrameRead(over33, over50, over100),
                ["stages"] = new JObject(stages.Select(p => new JProperty(p.Key, p.Value.Read()))),
                ["raycasts"] = Raycasts, ["slot_probes"] = SlotProbes, ["state_chars_written"] = StateCharacters, ["time_scale"] = Time.timeScale,
                ["focused"] = Application.isFocused, ["target_frame_rate"] = Application.targetFrameRate,
                ["vsync_count"] = QualitySettings.vSyncCount,
                ["scope"] = "Unity_frame_intervals_and_APIbridge_main_thread_elapsed_not_GPU_profiler" };
        }
    }
}
