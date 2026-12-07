namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// ホイールの 1 ノッチで、ズームの段階をどこまで進めるかを決める（#389）。
/// 補間の最中に続けて回したときは、補間の途中の値ではなく、前のノッチの目標から数える（速く回すと、段階が積み上がる）。
/// </summary>
/// <remarks>
/// v1.x の地図ライブラリ（Mapsui）の段階ズームと同じ考え方で、地図ライブラリに依存しない形へ移したもの。
/// 次の点だけ、Mapsui の挙動を改めている。縮小の吸着（目標に近い段階があればそこへ寄せる）は、Mapsui では式の括弧の誤りで
/// 解像度が大きい段階（引いた表示）で効かない。ここでは拡大と対称に、半段階以内の近さへ吸着する。
/// ノッチの量が 0 のときは何もしない（Mapsui は縮小として扱う）。
/// </remarks>
internal sealed class WheelZoomPlanner
{
    /// <summary>補間の長さの既定値（ミリ秒）。Mapsui のホイールの補間と同じ。</summary>
    internal const int DefaultAnimationMilliseconds = 600;

    // 吸着する近さ。段階の解像度は 2 倍ずつなので、2 を底とする対数で測る
    private const double SnapLog2Distance = 0.5;

    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _animationDuration;
    private long _lastTimestamp;
    private double _destination;
    private bool _hasDestination;

    internal WheelZoomPlanner(TimeProvider timeProvider, TimeSpan animationDuration)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfLessThan(animationDuration, TimeSpan.Zero);
        _timeProvider = timeProvider;
        _animationDuration = animationDuration;
    }

    /// <summary>
    /// 次の目標の解像度（m／論理ピクセル）を求める。
    /// </summary>
    /// <param name="wheelDelta">ノッチの量。正で拡大、負で縮小、0 は何もしない</param>
    /// <param name="currentResolution">いまの解像度。正の有限値</param>
    /// <param name="levels">ズームの段階の解像度。大きい順（段階 0 が先頭）。空なら吸着しない</param>
    /// <param name="minResolution">解像度の下限（最も拡大した状態）。なければ <see langword="null"/></param>
    /// <param name="maxResolution">解像度の上限（最も縮小した状態）。なければ <see langword="null"/></param>
    /// <returns>目標の解像度。<paramref name="wheelDelta"/> が 0 のときは、いまの目標（なければ <paramref name="currentResolution"/>）</returns>
    internal double NextResolution(
        int wheelDelta,
        double currentResolution,
        IReadOnlyList<double> levels,
        double? minResolution,
        double? maxResolution)
    {
        ArgumentNullException.ThrowIfNull(levels);
        if (!double.IsFinite(currentResolution) || currentResolution <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(currentResolution), "The resolution must be a positive finite number.");
        }

        var from = IsAnimating() ? _destination : currentResolution;
        if (wheelDelta == 0)
        {
            return from;
        }

        double destination;
        if (wheelDelta > 0)
        {
            destination = SnapToLevel(from / 2, levels, zoomIn: true);
            if (minResolution is { } min)
            {
                destination = Math.Max(destination, min);
            }
        }
        else
        {
            destination = SnapToLevel(from * 2, levels, zoomIn: false);
            if (maxResolution is { } max)
            {
                destination = Math.Min(destination, max);
            }
        }

        _destination = destination;
        _hasDestination = true;
        _lastTimestamp = _timeProvider.GetTimestamp();
        return destination;
    }

    /// <summary>
    /// 補間が途中で止められた（ドラッグなどで視点が動いた）ので、次のノッチは、前の目標でなく、いまの解像度から数える。
    /// </summary>
    internal void Reset() => _hasDestination = false;

    private bool IsAnimating()
        => _hasDestination && _timeProvider.GetElapsedTime(_lastTimestamp) < _animationDuration;

    // levels は大きい順。拡大は目標以下で最も大きい段階、縮小は目標以上で最も小さい段階のうち、半段階以内のものへ寄せる
    private static double SnapToLevel(double target, IReadOnlyList<double> levels, bool zoomIn)
    {
        if (zoomIn)
        {
            for (var i = 0; i < levels.Count; i++)
            {
                if (levels[i] > target)
                {
                    continue;
                }

                return Math.Log2(target) - Math.Log2(levels[i]) < SnapLog2Distance ? levels[i] : target;
            }

            return target;
        }

        for (var i = levels.Count - 1; i >= 0; i--)
        {
            if (levels[i] < target)
            {
                continue;
            }

            return Math.Log2(levels[i]) - Math.Log2(target) < SnapLog2Distance ? levels[i] : target;
        }

        return target;
    }
}
