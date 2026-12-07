using System;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;

namespace PhotoGeoExplorer.Tests;

/// <summary>
/// 呼び出しを記録する <see cref="ISkiaMapBackground"/>。
/// </summary>
internal sealed class FakeSkiaBackground : ISkiaMapBackground
{
    private bool _busy;

    public MapTileSourceType SourceType { get; set; } = MapTileSourceType.OpenStreetMap;

    public int DisposeCount { get; private set; }

    public int FramePaintedCount { get; private set; }

    public string AttributionText => string.Empty;

    public bool IsBusy => _busy;

    public event EventHandler? BusyChanged;

    public event EventHandler? FrameRendered;

    public event EventHandler? Invalidated
    {
        add { }
        remove { }
    }

    public void SetBusy(bool busy)
    {
        _busy = busy;
        BusyChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RaiseFrameRendered() => FrameRendered?.Invoke(this, EventArgs.Empty);

    public void Draw(SKCanvas canvas, MapViewState view, double pixelDensity, MapZooming? zooming = null)
    {
    }

    public void OnFramePainted()
    {
        FramePaintedCount++;
        RaiseFrameRendered();
    }

    public void Dispose() => DisposeCount++;
}
