namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// ホイールのズームと、地図の向き・傾きの補間（#389 順序 6）。始まりの視点から終わりの視点まで、中心・解像度・向き・傾きを同じ割合で動かす。時計を持たない。
/// </summary>
/// <remarks>
/// v1.x の地図ライブラリ（Mapsui）の補間と同じく、中心と解像度を、<c>QuarticOut</c> で緩めた割合で線形に補間する。
/// 終わりの中心を「基準の下の地点が動かない」ように決めておけば、補間の途中でも、その地点は画面の同じ位置に留まる（向きと傾きを変えないとき）。向きは、近い側へ回す。
/// </remarks>
internal sealed class ViewTransition
{
    private readonly MapViewPose _start;
    private readonly MapViewPose _end;
    private readonly double _turn;

    internal ViewTransition(MapViewPose start, MapViewPose end, TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        _start = start;
        _end = end;
        _turn = MapViewProjection.NormalizeBearing(end.Bearing - start.Bearing + 180) - 180;
        Duration = duration;
    }

    /// <summary>補間の長さ。</summary>
    internal TimeSpan Duration { get; }

    /// <summary>終わりの視点。</summary>
    internal MapViewPose End => _end;

    /// <summary>始まりから <paramref name="elapsed"/> 経った視点。<see cref="Duration"/> を過ぎたら終わりの視点。</summary>
    internal MapViewPose At(TimeSpan elapsed)
    {
        var progress = Math.Clamp(elapsed / Duration, 0, 1);
        if (progress >= 1)
        {
            return _end;
        }

        // QuarticOut: 1 - (1 - x)^4
        var eased = 1 - Math.Pow(1 - progress, 4);
        return new MapViewPose(
            _start.CenterX + ((_end.CenterX - _start.CenterX) * eased),
            _start.CenterY + ((_end.CenterY - _start.CenterY) * eased),
            _start.Resolution + ((_end.Resolution - _start.Resolution) * eased),
            _start.Bearing + (_turn * eased),
            _start.Pitch + ((_end.Pitch - _start.Pitch) * eased));
    }
}
