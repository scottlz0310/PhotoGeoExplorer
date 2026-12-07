namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// ドラッグの終わりに、指（ポインター）の速さから慣性で滑らせるかを決める追跡（#389）。
/// 直近 <see cref="WindowSeconds"/> 秒の位置の履歴から速さ（論理ピクセル／秒）を求める。
/// </summary>
/// <remarks>
/// v1.x の地図ライブラリの追跡（Mapsui の <c>FlingTracker</c>）と同じ閾値・窓で、地図ライブラリに依存しない形へ移したもの。
/// 時刻は <see cref="TimeProvider"/> の単調な時計から取るため、時計の調整や夏時間の影響を受けない。
/// </remarks>
internal sealed class FlingVelocityTracker
{
    /// <summary>これ以下の速さでは滑らせない（論理ピクセル／秒）。</summary>
    internal const double MinVelocity = 1000.0;

    /// <summary>これを超える速さは、向きを保ったまま丸める（論理ピクセル／秒）。負荷で時刻が乱れたときの極端な速さを避ける。</summary>
    internal const double MaxVelocity = 4000.0;

    /// <summary>速さを求めるのに使う履歴の長さ（秒）。</summary>
    internal const double WindowSeconds = 0.2;

    private const int MaxEvents = 50;

    private readonly TimeProvider _timeProvider;
    private readonly Queue<(double X, double Y, double Seconds)> _events = new();

    internal FlingVelocityTracker(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
    }

    /// <summary>ポインターの位置（表示面の左上が原点、論理ピクセル）を、いまの時刻で記録する。</summary>
    internal void AddEvent(double x, double y)
    {
        var now = NowSeconds();
        _events.Enqueue((x, y, now));
        while (_events.Count > 2 && (_events.Count > MaxEvents || _events.Peek().Seconds < now - WindowSeconds))
        {
            _ = _events.Dequeue();
        }
    }

    /// <summary>記録を捨てる。次の操作は、前の操作の速さを引き継がない。</summary>
    internal void Restart() => _events.Clear();

    /// <summary>
    /// 滑らせる速さを求める。
    /// </summary>
    /// <param name="velocityX">指の向きの X の速さ（論理ピクセル／秒）。<see cref="MaxVelocity"/> を超える分は丸める</param>
    /// <param name="velocityY">指の向きの Y の速さ（論理ピクセル／秒）</param>
    /// <returns>速さが <see cref="MinVelocity"/> を超え、滑らせるとき true</returns>
    internal bool TryGetVelocity(out double velocityX, out double velocityY)
    {
        velocityX = 0;
        velocityY = 0;
        if (_events.Count < 2)
        {
            return false;
        }

        var now = NowSeconds();
        var events = _events.ToArray();
        var distanceX = 0.0;
        var distanceY = 0.0;
        for (var i = 1; i < events.Length; i++)
        {
            // 窓の外から始まる区間は数えない（記録の追加時に古いものは捨てるが、操作が止まっていた間は残る）
            if (now - events[i - 1].Seconds < WindowSeconds)
            {
                distanceX += events[i].X - events[i - 1].X;
                distanceY += events[i].Y - events[i - 1].Y;
            }
        }

        var elapsed = events[^1].Seconds - events[0].Seconds;
        if (elapsed <= 0)
        {
            return false;
        }

        var vx = distanceX / elapsed;
        var vy = distanceY / elapsed;
        var velocity = Math.Sqrt((vx * vx) + (vy * vy));
        if (!(velocity > MinVelocity))
        {
            return false;
        }

        if (velocity > MaxVelocity)
        {
            var scale = MaxVelocity / velocity;
            vx *= scale;
            vy *= scale;
        }

        velocityX = vx;
        velocityY = vy;
        return true;
    }

    private double NowSeconds() => _timeProvider.GetTimestamp() / (double)_timeProvider.TimestampFrequency;
}
