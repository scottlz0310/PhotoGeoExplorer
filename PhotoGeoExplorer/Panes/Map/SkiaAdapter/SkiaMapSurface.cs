using System;
using System.Collections.Generic;
using System.Threading;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.Services.PanZoom;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// <see cref="IMapSurface"/> の自前の実装（#389）。視点は Core の <see cref="MapViewport"/> が持ち、この表示面は契約への変換だけを行う。
/// WinUI の型を持たないので、単体テストできる。描画は <see cref="SkiaMapView"/> が行う。
/// </summary>
/// <remarks>
/// 慣性（<see cref="CompleteGesture"/>）とホイールの補間は <see cref="MapViewMotion"/> が持つ。始まると <see cref="AnimationStarted"/> を通知するので、
/// 表示コントロールは、描画の周期ごとに <see cref="AdvanceAnimation"/> を、<see langword="false"/> を返すまで呼ぶ。
/// マーカーの描画は <see cref="SkiaMarkerRenderer"/>、ヒット判定は <see cref="FindMarkerAt"/>（Core の <see cref="MarkerHitTester"/>）が行う。
/// すべて UI スレッドから使う。<see cref="View"/> の読み取りだけは任意のスレッドから呼べる。
/// </remarks>
internal sealed class SkiaMapSurface : IMapSurface
{
    // Web メルカトルの一般的な配信の階層（0〜19）に合わせる
    internal const int MaxLevel = 19;

    // 複数の写真へ合わせるときに、位置から表示面の縁まで最低限あける間隔。ピンは位置の上へ伸びるので、その高さに少し足す
    private const double FitMarginDip = MarkerHitTester.PinSize + 8;

    private readonly MapViewport _viewport = new(MaxLevel);
    private readonly MapViewMotion _motion;
    private readonly FlingVelocityTracker _fling;
    private readonly object _viewGate = new();
    private MapViewState _publishedView;
    private IReadOnlyList<MapMarker> _markers = [];
    private ISkiaMapBackground? _background;
    private (WorldPoint Corner1, WorldPoint Corner2)? _selection;
    private double _pixelDensity = 1.0;
    private bool _showsViewCones = true;
    private AreaBoundaryLayer? _areaBoundaries;
    private bool _panSuspended;
    private bool _flingBlocked;
    private bool _pinching;
    private bool _turning;

    /// <param name="timeProvider">慣性・補間の時刻を測る時計。<see langword="null"/> なら実際の時計</param>
    internal SkiaMapSurface(TimeProvider? timeProvider = null)
    {
        var clock = timeProvider ?? TimeProvider.System;
        _motion = new MapViewMotion(_viewport, clock);
        _fling = new FlingVelocityTracker(clock);
        _publishedView = _viewport.View;
        _viewport.Changed += OnViewportChanged;
        // 最初は世界全体を表示面の幅に合わせる（階層 0 のままだと、広い表示面では世界が左右に繰り返す）。
        // 大きさが決まった時点で適用される。先に写真の位置へ移した場合は使わず、マーカーを消しても残る
        _viewport.SetInitialBounds(-WebMercator.HalfWorldExtent, 0, WebMercator.HalfWorldExtent, 0);
    }

    public MapViewState View
    {
        get
        {
            lock (_viewGate)
            {
                return _publishedView;
            }
        }
    }

    public event EventHandler? ViewChanged;

    /// <summary>慣性またはホイールの補間が始まったとき。UI スレッドから呼ばれる。</summary>
    internal event EventHandler? AnimationStarted;

    /// <summary>描き直しが要るとき（視点以外の、背景・選択枠の変化と、拡大・縮小の終わり）。</summary>
    internal event EventHandler? Invalidated;

    public IReadOnlyList<MapMarker> Markers => _markers;

    /// <summary>
    /// 拡大・縮小や回転の操作の途中なら、その状態。ホイールや向きの補間中と、拡大・回転を含むジェスチャーを終えるまで。途中でなければ <see langword="null"/>。
    /// </summary>
    internal MapZooming? Zooming
    {
        get
        {
            if (_pinching)
            {
                return new MapZooming(Destination: null);
            }

            if (_motion.TransitionTarget is { } target)
            {
                return new MapZooming(View with { CenterX = target.CenterX, CenterY = target.CenterY, Resolution = target.Resolution, Bearing = target.Bearing, Pitch = target.Pitch });
            }

            // 回すだけなら階層は変わらないので、いまの視点を行き先として、見えてきたタイルの取得を続ける
            return _turning ? new MapZooming(View) : null;
        }
    }

    /// <summary>表示中の背景。まだ無いときは <see langword="null"/>。</summary>
    internal ISkiaMapBackground? Background => Volatile.Read(ref _background);

    /// <summary>表示中の選択枠の対角の 2 点。無いときは <see langword="null"/>。</summary>
    internal (WorldPoint Corner1, WorldPoint Corner2)? SelectionRectangle => _selection;

    public double PixelDensity
    {
        get => Volatile.Read(ref _pixelDensity);
        set => Volatile.Write(ref _pixelDensity, value);
    }

    public bool ShowsViewCones
    {
        get => _showsViewCones;
        set
        {
            if (_showsViewCones == value)
            {
                return;
            }

            _showsViewCones = value;
            Invalidated?.Invoke(this, EventArgs.Empty);
        }
    }

    public AreaBoundaryLayer? AreaBoundaries
    {
        get => _areaBoundaries;
        set
        {
            if (ReferenceEquals(_areaBoundaries, value))
            {
                return;
            }

            _areaBoundaries = value;
            Invalidated?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>いま地図に出す帰属表示。背景がまだ無いときは <see langword="null"/>。</summary>
    internal MapBackgroundDescriptor? Attribution
    {
        get
        {
            if (Background is not { } background)
            {
                return null;
            }

            var descriptor = MapBackgroundCatalog.Get(background.SourceType);
            return _areaBoundaries is null ? descriptor : descriptor.WithAreaBoundaries();
        }
    }

    /// <summary>表示面の大きさ（論理ピクセル）を伝える。</summary>
    internal void SetSize(double widthDip, double heightDip) => _viewport.SetSize(widthDip, heightDip);

    /// <summary>
    /// 描画の周期ごとに呼ぶ。いまの時刻の視点を反映する。
    /// </summary>
    /// <returns>まだ動いていて、次の周期でも呼ぶべきとき true</returns>
    internal bool AdvanceAnimation()
    {
        var wasZooming = Zooming is not null;
        var running = _motion.Advance();
        NotifyIfZoomEnded(wasZooming);
        return running;
    }

    public void SetView(double centerX, double centerY, double resolution)
    {
        StopMotionAndPinch();
        _viewport.SetView(centerX, centerY, resolution);
    }

    public void ShowMarker(MapMarker marker, int zoomLevel)
    {
        ArgumentNullException.ThrowIfNull(marker);

        _markers = [marker];
        StopMotionAndPinch();
        _viewport.SetView(
            WebMercator.FromLongitude(marker.Longitude),
            WebMercator.FromLatitude(marker.Latitude),
            _viewport.Levels[Math.Clamp(zoomLevel, 0, _viewport.Levels.Count - 1)]);
        Invalidated?.Invoke(this, EventArgs.Empty);
    }

    public void ShowMarkers(IReadOnlyList<MapMarker> markers)
    {
        ArgumentNullException.ThrowIfNull(markers);

        _markers = markers;
        Invalidated?.Invoke(this, EventArgs.Empty);
        if (markers.Count == 0)
        {
            // 空にした以上、大きさの確定を待っている前の範囲合わせは古い。確定時に、外した写真の位置へ動かさない
            _viewport.CancelPendingFit();
            return;
        }

        var minX = double.MaxValue;
        var minY = double.MaxValue;
        var maxX = double.MinValue;
        var maxY = double.MinValue;
        foreach (var marker in markers)
        {
            var x = WebMercator.FromLongitude(marker.Longitude);
            var y = WebMercator.FromLatitude(marker.Latitude);
            minX = Math.Min(minX, x);
            maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y);
            maxY = Math.Max(maxY, y);
        }

        // 端のマーカーが縁に張り付かないよう、範囲の 1 割の余白を足す。1 点だけなら、一定の余白で寄る。
        // 1 割は低い表示面ではピンの高さに足りないので、画面上の最小の間隔も指定する
        var padding = Math.Max(maxX - minX, maxY - minY) * 0.1;
        if (padding <= 0)
        {
            padding = 500;
        }

        StopMotionAndPinch();
        _viewport.FitBounds(minX, minY, maxX, maxY, padding, FitMarginDip);
    }

    public void ClearMarkers()
    {
        _markers = [];
        _viewport.CancelPendingFit();
        Invalidated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 表示面上の位置（論理ピクセル）に当たる写真マーカーを返す。重なるときは最も手前（後に描く）もの。
    /// </summary>
    internal MapMarker? FindMarkerAt(double screenX, double screenY)
    {
        var markers = _markers;
        var index = MarkerHitTester.FindTopmost(View, SkiaMarkerRenderer.ToHitTargets(markers), screenX, screenY);
        return index < 0 ? null : markers[index];
    }

    public bool HitsViewCone(double screenX, double screenY)
    {
        var view = View;
        if (!_showsViewCones
            || FindMarkerAt(screenX, screenY) is not null
            || (Attribution is { } attribution && MapAttributionHitTester.FindUrl(attribution, view, screenX, screenY) is not null))
        {
            return false;
        }

        foreach (var marker in _markers)
        {
            if (marker is { ShowsViewCone: true, Metadata.ShotDirection: { } direction }
                && ViewConeHitTester.Contains(view, new GeoPoint(marker.Latitude, marker.Longitude), direction, screenX, screenY))
            {
                return true;
            }
        }

        return false;
    }

    public bool TryGetGeoPosition(double screenX, double screenY, out GeoPoint position)
    {
        var (x, y) = _viewport.ScreenToWorld(screenX, screenY);
        position = new GeoPoint(WebMercator.ToLatitude(y), WebMercator.ToLongitude(x));
        return double.IsFinite(position.Latitude) && double.IsFinite(position.Longitude);
    }

    public void LockPan() => _panSuspended = true;

    public void RestorePan() => _panSuspended = false;

    public void ApplyGesture(PanZoomPoint pivot, double scaleFactor, double translationX, double translationY, double rotation = 0)
    {
        var view = _viewport.View;
        if (!view.HasSize)
        {
            return;
        }

        // 手で動かし始めたら、滑っている途中の慣性や補間は止める
        StopMotion();
        _pinching |= scaleFactor != 1;

        // パンを止めている間は、中心を基準に拡大し、動かさない。その間の動きは、慣性の速さに数えない
        if (_panSuspended)
        {
            _flingBlocked = true;
            pivot = new PanZoomPoint(view.WidthDip / 2, view.HeightDip / 2);
            translationX = 0;
            translationY = 0;
            rotation = 0;
        }
        else
        {
            _fling.AddEvent(pivot.X + translationX, pivot.Y + translationY);
        }

        _turning |= rotation != 0;
        _viewport.Apply(pivot, scaleFactor, translationX, translationY, rotation);
    }

    public void CompleteGesture()
    {
        var wasZooming = Zooming is not null;
        _pinching = false;
        _turning = false;

        // 矩形選択は、ボタンを離すとパンの停止を解いてからここへ来るため、操作の途中で止めたことを覚えておく
        if (!_flingBlocked && !_panSuspended && _fling.TryGetVelocity(out var velocityX, out var velocityY)
            && _motion.StartFling(velocityX, velocityY))
        {
            AnimationStarted?.Invoke(this, EventArgs.Empty);
        }

        _fling.Restart();
        _flingBlocked = false;
        NotifyIfZoomEnded(wasZooming);
    }

    public void ZoomByWheel(int wheelDelta, PanZoomPoint anchor)
    {
        var view = _viewport.View;
        if (!view.HasSize)
        {
            return;
        }

        var wasZooming = Zooming is not null;
        _pinching = false;
        if (_motion.StartWheelZoom(
            wheelDelta,
            _panSuspended ? new PanZoomPoint(view.WidthDip / 2, view.HeightDip / 2) : anchor))
        {
            AnimationStarted?.Invoke(this, EventArgs.Empty);
        }

        // 逆向きのノッチで相殺すると、補間はここで終わり、視点は動かない
        NotifyIfZoomEnded(wasZooming);
    }

    public void TurnTo(double bearing) => Animate(() => _motion.StartTurn(bearing));

    public void TiltBy(double degrees) => Animate(() => _motion.StartTilt((_motion.TransitionTarget?.Pitch ?? View.Pitch) + degrees));

    public void ResetOrientation() => Animate(_motion.StartReset);

    public void ApplyOrbit(double turnDegrees, double tiltDegrees)
    {
        if (_panSuspended || !_viewport.View.HasSize)
        {
            return;
        }

        StopMotion();
        _turning = true;
        var view = _viewport.View;
        _viewport.SetOrientation(view.Bearing + turnDegrees, view.Pitch + tiltDegrees);
    }

    private void Animate(Func<bool> start)
    {
        if (_panSuspended)
        {
            return;
        }

        var wasZooming = Zooming is not null;
        if (start())
        {
            AnimationStarted?.Invoke(this, EventArgs.Empty);
        }

        NotifyIfZoomEnded(wasZooming);
    }

    public void TurnBy(double degrees) => TurnTo(TargetBearing + degrees);

    public double TargetBearing => _motion.TransitionTarget?.Bearing ?? View.Bearing;

    public void ShowSelectionRectangle(WorldPoint corner1, WorldPoint corner2)
    {
        _selection = (corner1, corner2);
        Invalidated?.Invoke(this, EventArgs.Empty);
    }

    public void ClearSelectionRectangle()
    {
        if (_selection is null)
        {
            return;
        }

        _selection = null;
        Invalidated?.Invoke(this, EventArgs.Empty);
    }

    public void ReplaceBackground(IMapBackground background)
    {
        ArgumentNullException.ThrowIfNull(background);
        var skiaBackground = background as ISkiaMapBackground
            ?? throw new ArgumentException("The background is not a Skia background.", nameof(background));

        var previous = Interlocked.Exchange(ref _background, skiaBackground);
        if (previous is not null)
        {
            previous.Invalidated -= OnBackgroundInvalidated;
        }

        skiaBackground.Invalidated += OnBackgroundInvalidated;
        Invalidated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 汎用の表示面を、この実装の型へ変換する。<see langword="null"/> はそのまま返す。
    /// </summary>
    /// <exception cref="ArgumentException">この実装が作った表示面ではないとき</exception>
    internal static SkiaMapSurface? From(IMapSurface? surface)
    {
        return surface switch
        {
            null => null,
            SkiaMapSurface skiaSurface => skiaSurface,
            _ => throw new ArgumentException("The surface is not a Skia surface.", nameof(surface))
        };
    }

    // 背景は呼び出し側が破棄する（IMapSurface.ReplaceBackground の契約）
    public void Dispose()
    {
        _motion.Cancel();
        _viewport.Changed -= OnViewportChanged;
        Interlocked.Exchange(ref _background, null)?.Invalidated -= OnBackgroundInvalidated;
    }

    private void OnBackgroundInvalidated(object? sender, EventArgs e) => Invalidated?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// 続いているピンチと回転を忘れる。表示を取り外すと指を離した通知が届かないので、タイルの取得が止まったままにならないようにする。
    /// </summary>
    internal void AbandonPinch()
    {
        _pinching = false;
        _turning = false;
    }

    // アプリが視点を指定するときは、ピンチの途中の扱いもやめる（指がまだ触れていれば、次の拡大で戻る）
    private void StopMotionAndPinch()
    {
        var wasZooming = Zooming is not null;
        _pinching = false;
        _turning = false;
        _motion.Cancel();
        NotifyIfZoomEnded(wasZooming);
    }

    private void StopMotion()
    {
        var wasZooming = Zooming is not null;
        _motion.Cancel();
        NotifyIfZoomEnded(wasZooming);
    }

    // 控えていたタイルを要求するために描き直す。視点が変わらずに終わる場合があるので、視点の通知には頼らない
    private void NotifyIfZoomEnded(bool wasZooming)
    {
        if (wasZooming && Zooming is null)
        {
            Invalidated?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnViewportChanged(object? sender, EventArgs e)
    {
        lock (_viewGate)
        {
            _publishedView = _viewport.View;
        }

        ViewChanged?.Invoke(this, EventArgs.Empty);
    }
}
