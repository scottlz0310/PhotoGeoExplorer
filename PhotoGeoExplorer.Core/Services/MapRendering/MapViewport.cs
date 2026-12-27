using PhotoGeoExplorer.Services.PanZoom;

namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// 自前の表示面の視点（中心・解像度・大きさ・向き・傾き）と、その動かし方（#389 順序 3）。画面にも地図ライブラリにも依存しない。
/// ズームの上下限と世界の範囲を守って、ジェスチャー・ホイール・範囲への合わせ・段階への移動を視点へ反映する。
/// </summary>
/// <remarks>
/// 大きさが確定する前に指定された「範囲への合わせ」は覚えておき、大きさが決まった時点で適用する（画面の大きさは描画の後に分かるため）。
/// 慣性とホイールの補間は <see cref="MapViewMotion"/> が、時刻に応じた視点をここへ反映して行う。
/// 任意のスレッドから使わない（表示面と同じ UI スレッドから呼ぶ）。
/// </remarks>
internal sealed class MapViewport
{
    private readonly double[] _levels;
    private readonly double _minResolution;
    private readonly double _maxResolution;
    private MapViewState _view;
    private FitRequest? _pendingFit;
    private FitRequest? _initialFit;

    /// <param name="maxLevel">取得できる最大の階層。階層 0 から <paramref name="maxLevel"/> までの解像度が、段階ズームの段階になる</param>
    /// <param name="initialCenterX">最初の中心の X（Web メルカトル、メートル）</param>
    /// <param name="initialCenterY">最初の中心の Y</param>
    /// <param name="initialResolution">最初の解像度（メートル／論理ピクセル）。ズームの範囲へ丸める</param>
    internal MapViewport(int maxLevel, double initialCenterX = 0, double initialCenterY = 0, double? initialResolution = null)
    {
        _levels = WebMercator.ZoomLevelResolutions(maxLevel);
        _maxResolution = _levels[0];
        // 最も拡大した階層より 1 段階だけ先（そのタイルを拡大して描く）まで許す
        _minResolution = _levels[^1] / 2;
        _view = new MapViewState(false, 0, 0, _maxResolution, 0, 0);
        SetView(initialCenterX, initialCenterY, initialResolution ?? _maxResolution);
    }

    /// <summary>視点が変わったとき。</summary>
    internal event EventHandler? Changed;

    internal MapViewState View => _view;

    /// <summary>解像度の下限（最も拡大した状態）。</summary>
    internal double MinResolution => _minResolution;

    /// <summary>解像度の上限（最も縮小した状態）。</summary>
    internal double MaxResolution => _maxResolution;

    /// <summary>段階ズームの段階の解像度。大きい順（階層 0 が先頭）。</summary>
    internal IReadOnlyList<double> Levels => _levels;

    /// <summary>
    /// 表示面の大きさを決める。中心と解像度は変えない。大きさの確定前に指定された範囲への合わせがあれば、ここで適用する。
    /// </summary>
    internal void SetSize(double widthDip, double heightDip)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(widthDip);
        ArgumentOutOfRangeException.ThrowIfNegative(heightDip);
        if (!double.IsFinite(widthDip) || !double.IsFinite(heightDip))
        {
            throw new ArgumentOutOfRangeException(nameof(widthDip), "The size must be finite.");
        }

        var hasSize = widthDip > 0 && heightDip > 0;
        var next = _view with { HasSize = hasSize, WidthDip = widthDip, HeightDip = heightDip };
        if (hasSize && (_pendingFit ?? _initialFit) is { } fit)
        {
            // 大きさと保留中の範囲を合わせて確定し、最終の視点を 1 回だけ通知する（購読側の描画要求を重ねない）
            _pendingFit = null;
            _initialFit = null;
            next = FitTo(next, fit);
        }

        Update(next);
    }

    /// <summary>中心と解像度を即座に置き換える。解像度はズームの範囲へ、中心は世界の範囲へ丸める。向きと傾きは変えない。</summary>
    internal void SetView(double centerX, double centerY, double resolution)
    {
        RequireFinite(centerX, nameof(centerX));
        RequireFinite(centerY, nameof(centerY));
        RequireFinite(resolution, nameof(resolution));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(resolution);

        // 位置を指定された以上、大きさ確定前の範囲への合わせは古くなる
        _pendingFit = null;
        _initialFit = null;
        Update(ClampCenter(_view with { CenterX = centerX, CenterY = centerY, Resolution = Math.Clamp(resolution, _minResolution, _maxResolution) }));
    }

    /// <summary>
    /// 中心と解像度を保って、画面の上にする方位（度。北が 0、東が 90）を置き換える。0 以上 360 未満へ直して持つ。
    /// </summary>
    internal void SetBearing(double bearing) => SetOrientation(bearing, _view.Pitch);

    /// <summary>
    /// 中心と解像度を保って、見下ろす傾き（度。真上が 0）を置き換える。0 以上 <see cref="MapViewProjection.MaxPitch"/> 以下へ丸める。
    /// </summary>
    internal void SetPitch(double pitch) => SetOrientation(_view.Bearing, pitch);

    /// <summary>
    /// 中心と解像度を保って、向きと傾きを同時に置き換える（通知は 1 回）。範囲の扱いは <see cref="SetBearing"/> と <see cref="SetPitch"/> と同じ。
    /// </summary>
    internal void SetOrientation(double bearing, double pitch)
    {
        RequireFinite(bearing, nameof(bearing));
        RequireFinite(pitch, nameof(pitch));
        Update(_view with { Bearing = MapViewProjection.NormalizeBearing(bearing), Pitch = Math.Clamp(pitch, 0, MapViewProjection.MaxPitch) });
    }

    /// <summary>
    /// ドラッグ・ピンチ 1 回分を適用する。<paramref name="pivot"/> の下にある地点が、拡大のあと <c>pivot + 移動量</c> へ移る。
    /// ズームの上下限で丸められたときは、実際に反映された倍率で基準を保つ。大きさが未確定なら何もしない。
    /// <paramref name="rotation"/>（度。画面上で時計回りが正）は、<paramref name="pivot"/> のまわりに地図を回す。
    /// </summary>
    internal void Apply(PanZoomPoint pivot, double scaleFactor, double translationX, double translationY, double rotation = 0)
    {
        if (!_view.HasSize)
        {
            return;
        }

        var next = MapViewGesture.Apply(_view, pivot, scaleFactor, translationX, translationY, rotation);
        var clamped = Math.Clamp(next.Resolution, _minResolution, _maxResolution);
        if (clamped != next.Resolution)
        {
            next = MapViewGesture.Apply(_view, pivot, _view.Resolution / clamped, translationX, translationY, rotation);
            next = next with { Resolution = clamped };
        }

        Update(ClampCenter(next));
    }

    /// <summary>
    /// 中心を保って、指定の段階（階層 0 起点）の解像度へ移す。範囲外の段階は、最小・最大の段階へ丸める。
    /// </summary>
    internal void ZoomToLevel(int level)
        => SetView(_view.CenterX, _view.CenterY, _levels[Math.Clamp(level, 0, _levels.Length - 1)]);

    /// <summary>
    /// 指定の範囲（Web メルカトル、メートル）がすべて収まる視点へ移す。大きさの確定前なら、確定まで覚えておく。
    /// </summary>
    /// <param name="padding">範囲の各辺の外に足す余白（メートル）</param>
    /// <param name="minMarginDip">
    /// 範囲の各辺から表示面の縁まで、最低限あける間隔（論理ピクセル）。位置からはみ出して描くマーカーが、低い表示面で切れないようにする。
    /// 表示面が狭いときは、各辺を表示面の 4 分の 1 までに抑える
    /// </param>
    /// <remarks>
    /// ズームの上下限を優先する。範囲が階層 0 の解像度でも表示面に収まらない（狭い表示面に世界規模の範囲を指定した）ときは、
    /// 階層 0 で止めて中心だけを範囲の中心へ合わせるので、範囲の端は画面の外に残る（v1.x の Mapsui の <c>ZoomToBox</c> と同じ）。
    /// </remarks>
    internal void FitBounds(
        double minX, double minY, double maxX, double maxY, double padding = 0, double minMarginDip = 0)
    {
        RequireBounds(minX, minY, maxX, maxY);
        RequireFinite(padding, nameof(padding));
        RequireFinite(minMarginDip, nameof(minMarginDip));
        ArgumentOutOfRangeException.ThrowIfNegative(padding);
        ArgumentOutOfRangeException.ThrowIfNegative(minMarginDip);

        var fit = new FitRequest(minX, minY, maxX, maxY, padding, minMarginDip);
        if (!_view.HasSize)
        {
            _pendingFit = fit;
            return;
        }

        Update(FitTo(_view, fit));
    }

    /// <summary>
    /// ほかに指定が無いまま大きさが決まったときに合わせる範囲（Web メルカトル、メートル）を決める。大きさの確定前に呼ぶ。
    /// <see cref="CancelPendingFit"/> では取り消されず、<see cref="SetView"/> で位置を指定すると捨てる。
    /// </summary>
    internal void SetInitialBounds(double minX, double minY, double maxX, double maxY)
    {
        RequireBounds(minX, minY, maxX, maxY);
        _initialFit = new FitRequest(minX, minY, maxX, maxY, 0, 0);
    }

    /// <summary>
    /// 大きさの確定を待っている範囲への合わせを取り消す。待っていなければ何もしない。視点は動かさない。
    /// </summary>
    internal void CancelPendingFit() => _pendingFit = null;

    /// <summary>
    /// 表示面上の位置（左上が原点、論理ピクセル）の、Web メルカトルの座標。
    /// </summary>
    internal WorldPoint ScreenToWorld(double screenX, double screenY) => MapViewProjection.ToWorld(_view, screenX, screenY);

    private static void RequireBounds(double minX, double minY, double maxX, double maxY)
    {
        RequireFinite(minX, nameof(minX));
        RequireFinite(minY, nameof(minY));
        RequireFinite(maxX, nameof(maxX));
        RequireFinite(maxY, nameof(maxY));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(minX, maxX);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(minY, maxY);
    }

    private MapViewState FitTo(MapViewState view, FitRequest fit)
    {
        var halfWidth = (fit.MaxX - fit.MinX) / 2;
        var halfHeight = (fit.MaxY - fit.MinY) / 2;
        var resolution = new[] { (-halfWidth, -halfHeight), (halfWidth, -halfHeight), (halfWidth, halfHeight), (-halfWidth, halfHeight) }
            .Max(corner => ResolutionToContain(view, corner.Item1, corner.Item2, fit));
        // 範囲が 1 点のときは、現在の解像度のまま中心だけ移す
        var next = resolution > 0
            ? view with { Resolution = Math.Clamp(resolution, _minResolution, _maxResolution) }
            : view;
        return ClampCenter(next with { CenterX = (fit.MinX + fit.MaxX) / 2, CenterY = (fit.MinY + fit.MaxY) / 2 });
    }

    // 範囲の角に地図上の余白を足した位置が表示面に収まり、かつ角そのものが縁から最低限の間隔を保つ解像度
    private static double ResolutionToContain(MapViewState view, double east, double south, FitRequest fit)
        => Math.Max(
            MapViewProjection.ResolutionToContain(view, east, south, fit.Padding, view.WidthDip / 2, view.HeightDip / 2),
            MapViewProjection.ResolutionToContain(view, east, south, 0, HalfSizeInside(view.WidthDip, fit), HalfSizeInside(view.HeightDip, fit)));

    private static double HalfSizeInside(double sizeDip, FitRequest fit) => Math.Max((sizeDip / 2) - fit.MinMarginDip, sizeDip / 4);

    private static MapViewState ClampCenter(MapViewState view)
        => view with
        {
            CenterX = Math.Clamp(view.CenterX, -WebMercator.HalfWorldExtent, WebMercator.HalfWorldExtent),
            CenterY = Math.Clamp(view.CenterY, -WebMercator.HalfWorldExtent, WebMercator.HalfWorldExtent)
        };

    private void Update(MapViewState next)
    {
        if (next == _view)
        {
            return;
        }

        _view = next;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private readonly record struct FitRequest(
        double MinX, double MinY, double MaxX, double MaxY, double Padding, double MinMarginDip);

    private static void RequireFinite(double value, string paramName)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(paramName, "The value must be finite.");
        }
    }
}
