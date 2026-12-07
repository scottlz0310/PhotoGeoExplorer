using PhotoGeoExplorer.Services.PanZoom;

namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// 視点（<see cref="MapViewport"/>）を、時間をかけて動かす（#389 順序 6）。ドラッグの終わりの慣性と、ホイールのズームの補間を 1 つずつ持ち、
/// 描画の周期のたびに <see cref="Advance"/> を呼ぶと、その時刻の視点を反映する。
/// </summary>
/// <remarks>
/// v1.x の地図ライブラリ（Mapsui）と同じく、同時に動くのは 1 つだけ。新しい慣性やホイールの補間は、動いているものを置き換える（補間は、途中の視点から始める）。
/// ドラッグなどで視点を直接動かすときは、先に <see cref="Cancel"/> で止める。UI スレッドから使う。
/// </remarks>
internal sealed class MapViewMotion
{
    /// <summary>慣性で滑る時間の上限。</summary>
    internal static readonly TimeSpan FlingMaxDuration = TimeSpan.FromMilliseconds(1000);

    private readonly MapViewport _viewport;
    private readonly TimeProvider _timeProvider;
    private readonly WheelZoomPlanner _wheel;
    private FlingMotion? _fling;
    private ViewTransition? _transition;
    private long _startTimestamp;
    private (double X, double Y) _flingApplied;

    internal MapViewMotion(MapViewport viewport, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(viewport);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _viewport = viewport;
        _timeProvider = timeProvider;
        _wheel = new WheelZoomPlanner(timeProvider, TimeSpan.FromMilliseconds(WheelZoomPlanner.DefaultAnimationMilliseconds));
    }

    /// <summary>慣性またはホイールの補間が動いているか。</summary>
    internal bool IsRunning => _fling is not null || _transition is not null;

    /// <summary>ホイールのズームの補間の行き先。補間していなければ <see langword="null"/>（慣性は、拡大・縮小しない）。</summary>
    internal MapViewPose? ZoomTarget => _transition?.End;

    /// <summary>
    /// 慣性で滑らせる。速さが小さければ何もしない。動いていたものは止める。
    /// </summary>
    /// <param name="velocityX">指の向きの X の速さ（論理ピクセル／秒）</param>
    /// <param name="velocityY">指の向きの Y の速さ（論理ピクセル／秒）</param>
    /// <returns>滑らせ始めたとき true</returns>
    internal bool StartFling(double velocityX, double velocityY)
    {
        Cancel();
        if (!FlingMotion.TryCreate(velocityX, velocityY, FlingMaxDuration, out var fling))
        {
            return false;
        }

        _fling = fling;
        _flingApplied = (0, 0);
        _startTimestamp = _timeProvider.GetTimestamp();
        return true;
    }

    /// <summary>
    /// ホイールの 1 ノッチ分のズームを、補間つきで始める。<paramref name="anchor"/> の下の地点は、補間の間も動かない。
    /// 補間の途中で続けて回したときは、途中の視点から、前の目標の 1 段階先へ向かう。
    /// </summary>
    /// <param name="wheelDelta">回転量。正で拡大、負で縮小。0 は何もしない</param>
    /// <param name="anchor">拡大の基準（表示面の左上が原点、論理ピクセル）</param>
    /// <returns>補間を始めたとき true。大きさが未確定、量が 0、目標がいまの解像度と同じ（上下限、または逆向きのノッチで相殺された）ときは false。最後の場合、走っていた補間は止める</returns>
    internal bool StartWheelZoom(int wheelDelta, PanZoomPoint anchor)
    {
        var view = _viewport.View;
        if (!view.HasSize || wheelDelta == 0)
        {
            return false;
        }

        var target = _wheel.NextResolution(wheelDelta, view.Resolution, _viewport.Levels, _viewport.MinResolution, _viewport.MaxResolution);
        if (target == view.Resolution)
        {
            // 補間の開始直後に逆向きへ回して、目標がいまの解像度に戻った。相殺したので、走っている補間はここで止める
            _transition = null;
            return false;
        }

        var (anchorX, anchorY) = _viewport.ScreenToWorld(anchor.X, anchor.Y);
        var ratio = target / view.Resolution;
        _fling = null;
        _transition = new ViewTransition(
            new MapViewPose(view.CenterX, view.CenterY, view.Resolution),
            new MapViewPose(
                anchorX - ((anchorX - view.CenterX) * ratio),
                anchorY - ((anchorY - view.CenterY) * ratio),
                target),
            TimeSpan.FromMilliseconds(WheelZoomPlanner.DefaultAnimationMilliseconds));
        _startTimestamp = _timeProvider.GetTimestamp();
        return true;
    }

    /// <summary>
    /// 動いているものを、その場で止める。視点は動かさない。ホイールの次のノッチは、前の目標でなく、いまの解像度から数える。
    /// </summary>
    internal void Cancel()
    {
        _fling = null;
        _transition = null;
        _wheel.Reset();
    }

    /// <summary>
    /// いまの時刻の視点を反映する。
    /// </summary>
    /// <returns>まだ動いていて、次の周期でも呼ぶべきとき true。終わった（または動いていない）ときは false</returns>
    internal bool Advance()
    {
        if (_transition is { } transition)
        {
            var elapsed = _timeProvider.GetElapsedTime(_startTimestamp);
            var pose = transition.At(elapsed);
            _viewport.SetView(pose.CenterX, pose.CenterY, pose.Resolution);
            if (elapsed < transition.Duration)
            {
                return true;
            }

            _transition = null;
            return false;
        }

        if (_fling is { } fling)
        {
            var elapsed = _timeProvider.GetElapsedTime(_startTimestamp);
            var offset = fling.OffsetAt(elapsed);
            var view = _viewport.View;
            _viewport.Apply(
                new PanZoomPoint(view.WidthDip / 2, view.HeightDip / 2),
                1,
                offset.X - _flingApplied.X,
                offset.Y - _flingApplied.Y);
            _flingApplied = offset;
            if (elapsed < fling.Duration)
            {
                return true;
            }

            _fling = null;
        }

        return false;
    }
}
