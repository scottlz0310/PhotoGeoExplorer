using System;
using System.Threading;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoMapStudio.Rendering;
using SkiaSharp;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// ベクタータイルを表示範囲全体の 1 枚の画像として描く背景（OpenFreeMap）を、自前の表示面（<see cref="SkiaMapSurface"/>）へ描く。
/// 視点が変わるたびに描画を要求し、描けた画像へ入れ替える。描けるまでは直前の画像を、視点に合わせて拡大・移動・回転して描く。
/// </summary>
/// <remarks>
/// 描画は UI スレッドの <see cref="Draw"/> だけで行う。画像の描画（背景スレッド）は <see cref="VectorFrameSource"/> が受け持つ。
/// </remarks>
internal sealed class SkiaVectorBackground : ISkiaMapBackground
{
    private static readonly SKColor OpaqueBaseColor = SKColors.White;

    private readonly VectorFrameSource _source;
    private readonly bool _opaque;
    private readonly SKPaint _paint = new();
    private readonly Lock _gate = new();
    private SharedResource<SKImage>? _current;
    private ViewExtentRequest? _currentRequest;
    private long _currentGeneration = -1;
    private ViewExtentRequest? _latestSubmitted;
    private ViewExtentRequest? _shownLatestRequest;
    private long _shownLatestGeneration;
    private long _notifiedGeneration;
    private ViewExtentRequest? _drawnRequest;
    private long _drawnGeneration = -1;
    private readonly SkiaPlane _plane = new();
    private (double Bearing, double Pitch)? _lastOrientation;
    private bool _isTurning;
    private bool _disposed;

    /// <param name="renderer">描画器。この背景が所有し、破棄のときに（<see cref="IDisposable"/> なら）破棄する。</param>
    /// <param name="tryPostToUi">処理を UI スレッドへ渡す。渡せなかったら false。</param>
    /// <param name="sourceType">この背景が表示する地図の種類</param>
    /// <param name="attributionText">表示中の帰属表示の文言</param>
    /// <param name="opaque">
    /// 描画の前に白地で塗るか。道路だけを描いた透明の画像を、ほかの背景（航空写真）の上へ重ねる場合は <see langword="false"/>。
    /// </param>
    /// <param name="prefetcher">事前デコード。<see cref="VectorFrameSource"/> を参照</param>
    /// <param name="timeProvider">事前デコードの待ち時間の計測に使う時計。テストで差し替える</param>
    internal SkiaVectorBackground(
        IVectorMapRenderer renderer,
        Func<Action, bool> tryPostToUi,
        MapTileSourceType sourceType,
        string attributionText,
        bool opaque = true,
        IVectorMapPrefetcher? prefetcher = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(attributionText);

        SourceType = sourceType;
        AttributionText = attributionText;
        _opaque = opaque;
        _source = new VectorFrameSource(renderer, tryPostToUi, Show, prefetcher, timeProvider);
        _source.BusyChanged += OnSourceBusyChanged;
        _source.LatestFrameShown += OnSourceLatestFrameShown;
    }

    public MapTileSourceType SourceType { get; }

    public string AttributionText { get; }

    public bool IsBusy => _source.IsBusy;

    public event EventHandler? BusyChanged;

    public event EventHandler? Invalidated;

    public event EventHandler? FrameRendered;

    // 拡大・縮小の途中も描き直す。ベクターは粗い階層のタイルを拡大して描くので、途中で増える取得が少ない
    public void Draw(SKCanvas canvas, MapViewState view, double pixelDensity, MapZooming? zooming = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_opaque)
        {
            canvas.Clear(OpaqueBaseColor);
        }

        // 回している間や傾けている間は、描けた頃には向きが変わっている。画面の大きさで描くと隅が欠けるので、広めに描く。
        // 描けた画像の反映などで同じ向きのまま描き直しになっても、操作が続いている間は大きさを保つ。
        // 操作を終えた後の描き直しで、画面の大きさの確定した画像へ入れ替わる
        var orientation = (view.Bearing, view.Pitch);
        _isTurning = (_lastOrientation is { } last && last != orientation) || (_isTurning && zooming is not null);
        _lastOrientation = orientation;
        var requestView = _isTurning ? CoverWhileTurning(view, zooming) : view;
        if (!ViewExtentRequest.TryCreate(requestView, pixelDensity, VectorFrameSource.SourceKey, out var request))
        {
            return;
        }

        bool changed;
        lock (_gate)
        {
            changed = _latestSubmitted is null || !_latestSubmitted.HasSameView(request);
            if (changed)
            {
                _latestSubmitted = request;
            }
        }

        if (changed)
        {
            _source.Submit(request);
        }

        DrawCurrent(canvas, view, pixelDensity, request);
    }

    /// <summary>
    /// 保存用に、指定の視点を確定描画する。表示中の描画には触らない。保存では欠けた地図を黙って書き出さないので、
    /// 欠落タイルがあれば描画側が例外にする。返した画像は呼び出し側が破棄する。
    /// </summary>
    /// <param name="view">描く視点</param>
    /// <param name="pixelDensity">画素密度（物理ピクセル／論理ピクセル）。画像は論理の大きさ × 密度の物理ピクセル</param>
    /// <param name="cancellationToken">取り消し</param>
    /// <exception cref="ArgumentException">視点が描けないとき（大きさが未確定など）</exception>
    internal Task<SKImage> RenderCompleteAsync(MapViewState view, double pixelDensity, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!ViewExtentRequest.TryCreate(view, pixelDensity, VectorFrameSource.SourceKey, out var request))
        {
            throw new ArgumentException("The view cannot be rendered.", nameof(view));
        }

        return _source.RenderCompleteAsync(request, cancellationToken);
    }

    public void OnFramePainted()
    {
        long generation;
        lock (_gate)
        {
            if (_drawnRequest is not { } drawn
                || _shownLatestRequest is not { } shown
                || _latestSubmitted is not { } latest
                || _shownLatestGeneration <= _notifiedGeneration
                || _drawnGeneration != _shownLatestGeneration
                || !latest.HasSameView(drawn)
                || !shown.HasSameView(drawn))
            {
                return;
            }

            generation = _shownLatestGeneration;
            _notifiedGeneration = generation;
        }

        FrameRendered?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _source.BusyChanged -= OnSourceBusyChanged;
        _source.LatestFrameShown -= OnSourceLatestFrameShown;
        _source.Dispose();

        SharedResource<SKImage>? previous;
        lock (_gate)
        {
            previous = _current;
            _current = null;
            _currentRequest = null;
        }

        previous?.Release();
        _paint.Dispose();
        _plane.Dispose();
    }

    // 傾いた地図は描き直しが重い。縮尺が変わらず行き先が分かっていれば、途中の向きでなく行き先だけを描く
    private static MapViewState CoverWhileTurning(MapViewState view, MapZooming? zooming)
    {
        var target = zooming?.Destination is { } destination && destination.Resolution == view.Resolution ? destination : view;
        return view.Pitch == 0 && target.Pitch == 0
            ? ViewExtentPlacement.CoverAnyBearing(view)
            : ViewExtentPlacement.CoverTilted(target);
    }

    // 描いた画像の置き換え。UI スレッドで呼ばれ、受け取った参照はこの背景が引き継ぐ。破棄の後に届いた画像は、そのまま解放する
    private void Show(ViewExtentFrame<SKImage> frame)
    {
        SharedResource<SKImage>? previous;
        lock (_gate)
        {
            if (_disposed)
            {
                previous = frame.Image;
            }
            else
            {
                previous = _current;
                _current = frame.Image;
                _currentRequest = frame.Request;
                _currentGeneration = frame.Generation;
            }
        }

        previous?.Release();
        if (!_disposed)
        {
            Invalidated?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnSourceLatestFrameShown(object? sender, ViewExtentFrame<SKImage> frame)
    {
        lock (_gate)
        {
            _shownLatestRequest = frame.Request;
            _shownLatestGeneration = frame.Generation;
        }
    }

    private void OnSourceBusyChanged(object? sender, EventArgs e) => BusyChanged?.Invoke(this, EventArgs.Empty);

    private void DrawCurrent(SKCanvas canvas, MapViewState view, double pixelDensity, ViewExtentRequest drawnFor)
    {
        SharedResource<SKImage>? image;
        ViewExtentRequest? imageRequest;
        long generation;
        lock (_gate)
        {
            image = _current;
            imageRequest = _currentRequest;
            generation = _currentGeneration;
        }

        if (image is null
            || imageRequest is null
            || !image.TryAcquire(out var lease))
        {
            return;
        }

        using (lease)
        {
            DrawImage(canvas, view, pixelDensity, imageRequest, lease.Value);
        }

        lock (_gate)
        {
            _drawnRequest = drawnFor;
            _drawnGeneration = generation;
        }
    }

    private void DrawImage(SKCanvas canvas, MapViewState view, double pixelDensity, ViewExtentRequest imageRequest, SKImage image)
    {
        // 傾いた地図でも、描いた視点のままなら変形は要らない
        if (imageRequest.View != view && (imageRequest.View.Pitch != 0 || view.Pitch != 0))
        {
            var matrix = SkiaPlane.ToMatrix(ViewExtentPlacement.ToScreenTransform(imageRequest.View, view));
            _plane.Draw(canvas, view, pixelDensity, target =>
            {
                target.Concat(matrix);
                target.DrawImage(
                    image,
                    SKRect.Create((float)imageRequest.View.WidthDip, (float)imageRequest.View.HeightDip),
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None),
                    _paint);
            });
            return;
        }

        if (view.Pitch == 0)
        {
            _plane.Release();
        }

        var destination = ViewExtentPlacement.ToScreenRect(imageRequest.View, view);
        var scale = ViewExtentPlacement.ComputeScale(destination, pixelDensity, image.Width);
        var sampling = ViewExtentPlacement.ShouldUseMipmaps(scale)
            ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)
            : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
        canvas.Save();
        canvas.RotateDegrees(
            (float)ViewExtentPlacement.RotationDegrees(imageRequest.View, view),
            (float)((destination.Left + destination.Right) / 2),
            (float)((destination.Top + destination.Bottom) / 2));
        canvas.DrawImage(
            image,
            new SKRect((float)destination.Left, (float)destination.Top, (float)destination.Right, (float)destination.Bottom),
            sampling,
            _paint);
        canvas.Restore();
    }
}
