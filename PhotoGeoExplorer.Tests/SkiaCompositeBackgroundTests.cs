using System;
using System.Collections.Generic;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class SkiaCompositeBackgroundTests
{
    private static readonly MapViewState ViewA = new(true, 0, 0, 10, 100, 100);
    private static readonly MapViewState ViewB = new(true, 50, 0, 10, 100, 100);

    private static (SkiaCompositeBackground Composite, RecordingBackground Imagery, RecordingBackground Overlay, List<string> Log) Create()
    {
        var log = new List<string>();
        var imagery = new RecordingBackground("imagery", log);
        var overlay = new RecordingBackground("overlay", log);
        var composite = new SkiaCompositeBackground(imagery, overlay, MapTileSourceType.EsriWorldImageryRoads, "Esri OpenFreeMap");
        return (composite, imagery, overlay, log);
    }

    private static void Draw(SkiaCompositeBackground background, MapViewState view, double density = 1)
    {
        using var bitmap = new SKBitmap(100, 100);
        using var canvas = new SKCanvas(bitmap);
        background.Draw(canvas, view, density);
    }

    [Fact]
    public void TheZoomingStateReachesBothBackgrounds()
    {
        var (composite, imagery, overlay, _) = Create();
        using (composite)
        {
            using var bitmap = new SKBitmap(100, 100);
            using var canvas = new SKCanvas(bitmap);

            var zooming = new MapZooming(Destination: null);

            composite.Draw(canvas, ViewA, 1, zooming);

            Assert.Equal(zooming, imagery.LastZooming);
            Assert.Equal(zooming, overlay.LastZooming);
        }
    }

    [Fact]
    public void TheImageryIsDrawnBeforeTheOverlayAndBothAreNotifiedWhenPainted()
    {
        var (composite, _, _, log) = Create();
        using (composite)
        {
            Draw(composite, ViewA);
            composite.OnFramePainted();
        }

        Assert.Equal(["draw:imagery", "draw:overlay", "painted:imagery", "painted:overlay", "dispose:overlay", "dispose:imagery"], log);
    }

    [Fact]
    public void ExposesTheTypeAndAttributionOfTheComposite()
    {
        var (composite, _, _, _) = Create();
        using (composite)
        {
            Assert.Equal(MapTileSourceType.EsriWorldImageryRoads, composite.SourceType);
            Assert.Equal("Esri OpenFreeMap", composite.AttributionText);
        }
    }

    [Fact]
    public void ExposesTheImageryAndTheOverlay()
    {
        var (composite, imagery, overlay, _) = Create();
        using (composite)
        {
            Assert.Same(imagery, composite.Imagery);
            Assert.Same(overlay, composite.Overlay);
        }
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void IsBusyWhileEitherBackgroundIsBusy(bool imageryBusy, bool overlayBusy, bool expected)
    {
        var (composite, imagery, overlay, _) = Create();
        using (composite)
        {
            imagery.IsBusy = imageryBusy;
            overlay.IsBusy = overlayBusy;

            Assert.Equal(expected, composite.IsBusy);
        }
    }

    [Fact]
    public void RelaysBusyChangesAndInvalidationOfBothBackgrounds()
    {
        var (composite, imagery, overlay, _) = Create();
        using (composite)
        {
            var busy = 0;
            var invalidated = 0;
            composite.BusyChanged += (_, _) => busy++;
            composite.Invalidated += (_, _) => invalidated++;

            imagery.RaiseBusyChanged();
            overlay.RaiseBusyChanged();
            imagery.RaiseInvalidated();
            overlay.RaiseInvalidated();

            Assert.Equal(2, busy);
            Assert.Equal(2, invalidated);
        }
    }

    [Fact]
    public void FrameRenderedNeedsBothBackgroundsToHaveRenderedTheCurrentView()
    {
        var (composite, imagery, overlay, _) = Create();
        using (composite)
        {
            var rendered = 0;
            composite.FrameRendered += (_, _) => rendered++;
            Draw(composite, ViewA);

            imagery.RaiseFrameRendered();
            Assert.Equal(0, rendered);

            overlay.RaiseFrameRendered();
            Assert.Equal(1, rendered);
        }
    }

    // 視点が変わったら、前の視点の描画完了は無効になる
    [Fact]
    public void AViewChangeForgetsTheRenderedStateOfBothBackgrounds()
    {
        var (composite, imagery, overlay, _) = Create();
        using (composite)
        {
            var rendered = 0;
            composite.FrameRendered += (_, _) => rendered++;
            Draw(composite, ViewA);
            imagery.RaiseFrameRendered();
            overlay.RaiseFrameRendered();
            Draw(composite, ViewB);

            overlay.RaiseFrameRendered();
            Assert.Equal(1, rendered);

            imagery.RaiseFrameRendered();
            Assert.Equal(2, rendered);
        }
    }

    // 画素密度で描き直すのは道路だけ。航空写真は、同じ視点では描画完了を通知し直さない
    [Fact]
    public void AChangeOfPixelDensityForgetsOnlyTheOverlay()
    {
        var (composite, imagery, overlay, _) = Create();
        using (composite)
        {
            var rendered = 0;
            composite.FrameRendered += (_, _) => rendered++;
            Draw(composite, ViewA);
            imagery.RaiseFrameRendered();
            overlay.RaiseFrameRendered();
            Assert.Equal(1, rendered);

            Draw(composite, ViewA, density: 1.5);
            overlay.RaiseFrameRendered();

            Assert.Equal(2, rendered);
        }
    }

    [Fact]
    public void DisposingUnsubscribesFromTheBackgroundsAndRejectsFurtherDrawing()
    {
        var (composite, imagery, overlay, _) = Create();
        var raised = 0;
        composite.BusyChanged += (_, _) => raised++;
        composite.Invalidated += (_, _) => raised++;
        composite.FrameRendered += (_, _) => raised++;

        composite.Dispose();
        composite.Dispose();
        imagery.RaiseBusyChanged();
        overlay.RaiseInvalidated();
        imagery.RaiseFrameRendered();
        overlay.RaiseFrameRendered();

        Assert.Equal(0, raised);
        Assert.Equal(1, imagery.DisposeCount);
        Assert.Equal(1, overlay.DisposeCount);
        using var bitmap = new SKBitmap(100, 100);
        using var canvas = new SKCanvas(bitmap);
        Assert.Throws<ObjectDisposedException>(() => composite.Draw(canvas, ViewA, 1));
    }

    private sealed class RecordingBackground(string name, List<string> log) : ISkiaMapBackground
    {
        public MapTileSourceType SourceType => MapTileSourceType.OpenStreetMap;

        public string AttributionText => string.Empty;

        public bool IsBusy { get; set; }

        public int DisposeCount { get; private set; }

        public event EventHandler? BusyChanged;

        public event EventHandler? Invalidated;

        public event EventHandler? FrameRendered;

        public void RaiseBusyChanged() => BusyChanged?.Invoke(this, EventArgs.Empty);

        public void RaiseInvalidated() => Invalidated?.Invoke(this, EventArgs.Empty);

        public void RaiseFrameRendered() => FrameRendered?.Invoke(this, EventArgs.Empty);

        public MapZooming? LastZooming { get; private set; }

        public void Draw(SKCanvas canvas, MapViewState view, double pixelDensity, MapZooming? zooming = null)
        {
            LastZooming = zooming;
            log.Add($"draw:{name}");
        }

        public void OnFramePainted() => log.Add($"painted:{name}");

        public void Dispose()
        {
            DisposeCount++;
            log.Add($"dispose:{name}");
        }
    }
}
