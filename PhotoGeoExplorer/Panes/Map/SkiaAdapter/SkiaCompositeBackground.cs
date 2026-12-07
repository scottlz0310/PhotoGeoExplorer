using System;
using System.Threading;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// 航空写真の背景の上へ、道路だけを描いた透過の背景を重ねた 1 つの背景。2 つの背景は、この背景が所有する。
/// </summary>
/// <remarks>
/// 描画完了は、今の視点の航空写真と道路の両方が画面へ出たときに通知する。下の背景が先に（地を）描き、上の背景は地を塗らずに重ねる。
/// </remarks>
internal sealed class SkiaCompositeBackground : ISkiaMapBackground
{
    private readonly Lock _gate = new();
    private readonly ISkiaMapBackground _imagery;
    private readonly ISkiaMapBackground _overlay;
    private MapViewState? _lastView;
    private double _lastPixelDensity;
    private bool _imageryShown;
    private bool _overlayShown;
    private bool _disposed;

    /// <param name="imagery">下に敷く航空写真</param>
    /// <param name="overlay">上に重ねる道路。地を塗らないこと</param>
    /// <param name="sourceType">この背景が表示する地図の種類</param>
    /// <param name="attributionText">表示中の帰属表示の文言</param>
    internal SkiaCompositeBackground(
        ISkiaMapBackground imagery,
        ISkiaMapBackground overlay,
        MapTileSourceType sourceType,
        string attributionText)
    {
        ArgumentNullException.ThrowIfNull(imagery);
        ArgumentNullException.ThrowIfNull(overlay);
        ArgumentNullException.ThrowIfNull(attributionText);

        _imagery = imagery;
        _overlay = overlay;
        SourceType = sourceType;
        AttributionText = attributionText;
        imagery.BusyChanged += OnChildBusyChanged;
        overlay.BusyChanged += OnChildBusyChanged;
        imagery.Invalidated += OnChildInvalidated;
        overlay.Invalidated += OnChildInvalidated;
        imagery.FrameRendered += OnImageryFrameRendered;
        overlay.FrameRendered += OnOverlayFrameRendered;
    }

    /// <summary>下に敷く航空写真</summary>
    internal ISkiaMapBackground Imagery => _imagery;

    /// <summary>上に重ねる道路</summary>
    internal ISkiaMapBackground Overlay => _overlay;

    public MapTileSourceType SourceType { get; }

    public string AttributionText { get; }

    public bool IsBusy => _imagery.IsBusy || _overlay.IsBusy;

    public event EventHandler? BusyChanged;

    public event EventHandler? Invalidated;

    public event EventHandler? FrameRendered;

    public void Draw(SKCanvas canvas, MapViewState view, double pixelDensity, MapZooming? zooming = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_gate)
        {
            if (_lastView != view)
            {
                // 視点が変わったら、前の視点の描画完了を忘れる
                _imageryShown = false;
                _overlayShown = false;
            }
            else if (_lastPixelDensity != pixelDensity)
            {
                // 画素密度で描き直すのは道路だけ。航空写真は、同じ視点では描画完了を通知し直さないため、描画済みの状態を引き継ぐ
                _overlayShown = false;
            }

            _lastView = view;
            _lastPixelDensity = pixelDensity;
        }

        _imagery.Draw(canvas, view, pixelDensity, zooming);
        _overlay.Draw(canvas, view, pixelDensity, zooming);
    }

    public void OnFramePainted()
    {
        _imagery.OnFramePainted();
        _overlay.OnFramePainted();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _imagery.BusyChanged -= OnChildBusyChanged;
        _overlay.BusyChanged -= OnChildBusyChanged;
        _imagery.Invalidated -= OnChildInvalidated;
        _overlay.Invalidated -= OnChildInvalidated;
        _imagery.FrameRendered -= OnImageryFrameRendered;
        _overlay.FrameRendered -= OnOverlayFrameRendered;
        _overlay.Dispose();
        _imagery.Dispose();
    }

    private void OnChildBusyChanged(object? sender, EventArgs e) => BusyChanged?.Invoke(this, EventArgs.Empty);

    private void OnChildInvalidated(object? sender, EventArgs e) => Invalidated?.Invoke(this, EventArgs.Empty);

    private void OnImageryFrameRendered(object? sender, EventArgs e) => OnChildFrameRendered(imagery: true);

    private void OnOverlayFrameRendered(object? sender, EventArgs e) => OnChildFrameRendered(imagery: false);

    private void OnChildFrameRendered(bool imagery)
    {
        lock (_gate)
        {
            _imageryShown |= imagery;
            _overlayShown |= !imagery;
            if (!_imageryShown || !_overlayShown)
            {
                return;
            }
        }

        FrameRendered?.Invoke(this, EventArgs.Empty);
    }
}
