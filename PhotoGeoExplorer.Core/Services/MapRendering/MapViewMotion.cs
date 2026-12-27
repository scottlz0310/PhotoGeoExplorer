using PhotoGeoExplorer.Services.PanZoom;

namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// 視点（<see cref="MapViewport"/>）を、時間をかけて動かす（#389 順序 6）。ドラッグの終わりの慣性と、ホイールのズーム・向き・傾きの補間を 1 つずつ持ち、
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

    /// <summary>向きや傾きを変える補間の長さ。</summary>
    internal static readonly TimeSpan TurnDuration = TimeSpan.FromMilliseconds(250);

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

    /// <summary>慣性または補間が動いているか。</summary>
    internal bool IsRunning => _fling is not null || _transition is not null;

    /// <summary>ホイールのズームや、向き・傾きの補間の行き先。補間していなければ <see langword="null"/>（慣性は、拡大・縮小しない）。</summary>
    internal MapViewPose? TransitionTarget => _transition?.End;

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

        // 向きや傾きを変えている途中なら、その行き先を引き継ぐ
        var bearing = _transition?.End.Bearing ?? view.Bearing;
        var pitch = _transition?.End.Pitch ?? view.Pitch;
        var target = _wheel.NextResolution(wheelDelta, view.Resolution, _viewport.Levels, _viewport.MinResolution, _viewport.MaxResolution);
        if (target == view.Resolution)
        {
            // 補間の開始直後に逆向きへ回して、目標がいまの解像度に戻った。相殺したので、走っている拡大・縮小はここで止める。
            // 向きや傾きを変えている途中なら、半端なところで止まらないように、それだけ続ける
            _transition = null;
            return StartTurnTo(view, ToPose(view) with { Bearing = bearing, Pitch = pitch });
        }

        var zoomed = MapViewProjection.PlaceAt(
            view with { Resolution = target, Bearing = bearing, Pitch = pitch },
            _viewport.ScreenToWorld(anchor.X, anchor.Y),
            anchor.X,
            anchor.Y);
        StartTransition(view, ToPose(zoomed), TimeSpan.FromMilliseconds(WheelZoomPlanner.DefaultAnimationMilliseconds));
        return true;
    }

    /// <summary>
    /// 画面の上にする方位（度）まで、表示面の中心のまわりに補間つきで回す。ホイールの補間の途中なら、その行き先の中心と解像度を引き継ぐ。
    /// </summary>
    /// <returns>補間を始めたとき true。大きさが未確定か、行き先がいまの視点と同じときは false</returns>
    internal bool StartTurn(double bearing)
    {
        var view = _viewport.View;
        return StartTurnTo(view, (_transition?.End ?? ToPose(view)) with { Bearing = MapViewProjection.NormalizeBearing(bearing) });
    }

    /// <summary>
    /// 見下ろす傾き（度。真上が 0）まで、表示面の中心を保って補間つきで傾ける。上限は <see cref="MapViewProjection.MaxPitch"/>。動いている補間の行き先は引き継ぐ。
    /// </summary>
    /// <returns>補間を始めたとき true。大きさが未確定か、行き先がいまの視点と同じときは false</returns>
    internal bool StartTilt(double pitch)
    {
        var view = _viewport.View;
        return StartTurnTo(view, (_transition?.End ?? ToPose(view)) with { Pitch = Math.Clamp(pitch, 0, MapViewProjection.MaxPitch) });
    }

    /// <summary>北を上に、真上からの向きへ、補間つきで戻す。動いている補間の行き先は引き継ぐ。</summary>
    /// <returns>補間を始めたとき true。大きさが未確定か、すでに戻っているときは false</returns>
    internal bool StartReset()
    {
        var view = _viewport.View;
        return StartTurnTo(view, (_transition?.End ?? ToPose(view)) with { Bearing = 0, Pitch = 0 });
    }

    private bool StartTurnTo(MapViewState view, MapViewPose end)
    {
        if (!view.HasSize)
        {
            return false;
        }

        if (end == ToPose(view))
        {
            _transition = null;
            return false;
        }

        StartTransition(view, end, TurnDuration);
        return true;
    }

    private void StartTransition(MapViewState view, MapViewPose end, TimeSpan duration)
    {
        _fling = null;
        _transition = new ViewTransition(ToPose(view), end, duration);
        _startTimestamp = _timeProvider.GetTimestamp();
    }

    private static MapViewPose ToPose(MapViewState view) => new(view.CenterX, view.CenterY, view.Resolution, view.Bearing, view.Pitch);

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
            _viewport.SetOrientation(pose.Bearing, pose.Pitch);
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
