using System;

namespace PhotoGeoExplorer.Tests;

/// <summary>
/// 単調な時計（<see cref="TimeProvider.GetTimestamp"/>）を手動で進める <see cref="TimeProvider"/>。
/// タイマーは持たない（タイマーが要るときは <see cref="ManualTimeProvider"/>）。
/// </summary>
internal sealed class ManualTimestampProvider : TimeProvider
{
    private long _ticks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _ticks;

    public void Advance(TimeSpan delta) => _ticks += delta.Ticks;
}
