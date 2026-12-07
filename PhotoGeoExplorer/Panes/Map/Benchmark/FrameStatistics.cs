using System;
using System.Collections.Generic;
using System.Linq;

namespace PhotoGeoExplorer.Panes.Map.Benchmark;

/// <summary>描画間隔（ミリ秒）の要約。百分位は、順位の切り上げ（nearest-rank）。</summary>
/// <param name="Count">標本の数</param>
/// <param name="P50">中央値</param>
/// <param name="P95">95 パーセンタイル</param>
/// <param name="Max">最大値</param>
/// <param name="Over50">50 ミリ秒を超えた回数（停止として数える）</param>
internal readonly record struct FrameStatistics(int Count, double P50, double P95, double Max, int Over50)
{
    internal static FrameStatistics From(IReadOnlyList<double> intervals)
    {
        ArgumentNullException.ThrowIfNull(intervals);
        if (intervals.Count == 0)
        {
            return default;
        }

        var sorted = intervals.Order().ToArray();
        double Percentile(int percent) => Math.Round(sorted[(((percent * sorted.Length) + 99) / 100) - 1], 2);
        return new FrameStatistics(
            sorted.Length,
            Percentile(50),
            Percentile(95),
            Math.Round(sorted[^1], 2),
            sorted.Count(value => value > 50));
    }
}
