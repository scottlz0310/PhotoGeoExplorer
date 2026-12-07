using System.Diagnostics.CodeAnalysis;

namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// ドラッグの終わりの慣性で、地図が滑る距離を時刻から求める計算（#389 順序 6）。時計も視点も持たない。
/// </summary>
/// <remarks>
/// v1.x の地図ライブラリ（Mapsui）の慣性と同じ動きを、描画の間隔に左右されない形へ移したもの。Mapsui は、減速の割合 <c>1 - SinIn(経過の割合)</c> に
/// 速さと 16 ms を掛けた量を、描画のたびに足す。描画が 16 ms ごとなら、その総和は速さ × 時間の積分に一致するので、ここでは積分を閉じた式で求める。
/// 滑る時間は速さに比例する（速さ／10 ミリ秒）が、上限で打ち切る。
/// </remarks>
internal sealed class FlingMotion
{
    /// <summary>これに満たない速さ（論理ピクセル／秒）、または時間（ミリ秒）では滑らせない。</summary>
    private const double MinVelocity = 100;

    private const double MinDurationMilliseconds = 16;

    private readonly double _velocityX;
    private readonly double _velocityY;

    private FlingMotion(double velocityX, double velocityY, TimeSpan duration)
    {
        _velocityX = velocityX;
        _velocityY = velocityY;
        Duration = duration;
    }

    /// <summary>滑る時間の長さ。</summary>
    internal TimeSpan Duration { get; }

    /// <summary>
    /// 滑らせる慣性を作る。
    /// </summary>
    /// <param name="velocityX">指の向きの X の速さ（論理ピクセル／秒）</param>
    /// <param name="velocityY">指の向きの Y の速さ（論理ピクセル／秒）</param>
    /// <param name="maxDuration">滑る時間の上限</param>
    /// <param name="motion">作った慣性</param>
    /// <returns>滑らせるとき true。速さが小さい、または時間が短いときは false</returns>
    internal static bool TryCreate(double velocityX, double velocityY, TimeSpan maxDuration, [NotNullWhen(true)] out FlingMotion? motion)
    {
        motion = null;
        if (!double.IsFinite(velocityX) || !double.IsFinite(velocityY) || maxDuration.TotalMilliseconds < MinDurationMilliseconds)
        {
            return false;
        }

        var magnitude = Math.Sqrt((velocityX * velocityX) + (velocityY * velocityY));
        var durationMilliseconds = magnitude / 10;
        if (magnitude < MinVelocity || durationMilliseconds < MinDurationMilliseconds)
        {
            return false;
        }

        durationMilliseconds = Math.Min(durationMilliseconds, maxDuration.TotalMilliseconds);
        motion = new FlingMotion(velocityX, velocityY, TimeSpan.FromMilliseconds(durationMilliseconds));
        return true;
    }

    /// <summary>
    /// 滑り始めからの累計の移動量（論理ピクセル。指の向きと同じ向き）。<see cref="Duration"/> を過ぎたら、最後の位置に止まる。
    /// </summary>
    internal (double X, double Y) OffsetAt(TimeSpan elapsed)
    {
        var seconds = Math.Clamp(elapsed.TotalSeconds, 0, Duration.TotalSeconds);

        // 速さは、滑り始めを 1、終わりを 0 として、cos(π/2 × 経過の割合) で落ちる。その時間積分
        var duration = Duration.TotalSeconds;
        var distanceFactor = duration * (2 / Math.PI) * Math.Sin(Math.PI / 2 * (seconds / duration));
        return (_velocityX * distanceFactor, _velocityY * distanceFactor);
    }
}
