using System;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class SkiaPlaceholderBackgroundTests
{
    private static readonly SKColor Ocean = new(0xA3, 0xCC, 0xFF);

    private static SKBitmap Render(SkiaPlaceholderBackground background, MapViewState view, double density)
    {
        var bitmap = new SKBitmap((int)(view.WidthDip * density), (int)(view.HeightDip * density));
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale((float)density);
        background.Draw(canvas, view, density);
        return bitmap;
    }

    // 経度 0 度の経線は、中心が経度 0 度の視点で画面の中央（x = 幅 / 2）を通る。経線の間は海の色
    [Theory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    public void DrawsTheOceanAndTheMeridianThroughTheCenter(double density)
    {
        using var background = new SkiaPlaceholderBackground(MapTileSourceType.OpenStreetMap, "OSM");
        // 10 度 ≈ 1,113,195 m。解像度 5,000 m/DIP なら、経線の間隔は約 222 DIP
        var view = new MapViewState(true, 0, 0, 5_000, 400, 300);

        using var bitmap = Render(background, view, density);

        var centerX = (int)(200 * density);
        var line = bitmap.GetPixel(centerX, (int)(10 * density));
        Assert.NotEqual(Ocean, line);
        Assert.Equal(Ocean, bitmap.GetPixel((int)(100 * density), (int)(10 * density)));
    }

    [Fact]
    public void RaisesFrameRenderedWhenTheFrameIsPainted()
    {
        using var background = new SkiaPlaceholderBackground(MapTileSourceType.OpenStreetMap, "OSM");
        var raised = 0;
        background.FrameRendered += (_, _) => raised++;

        background.OnFramePainted();

        Assert.Equal(1, raised);
    }

    [Fact]
    public void IsNeverBusyAndExposesItsSourceAndAttribution()
    {
        using var background = new SkiaPlaceholderBackground(MapTileSourceType.GsiPale, "GSI");
        EventHandler handler = (_, _) => { };

        background.BusyChanged += handler;
        background.BusyChanged -= handler;

        Assert.False(background.IsBusy);
        Assert.Equal(MapTileSourceType.GsiPale, background.SourceType);
        Assert.Equal("GSI", background.AttributionText);
    }

    [Fact]
    public void DrawRejectsANullCanvas()
    {
        using var background = new SkiaPlaceholderBackground(MapTileSourceType.OpenStreetMap, "OSM");

        Assert.Throws<ArgumentNullException>(() => background.Draw(null!, default, 1));
    }

    // MapPaneService は、渡されたエンジンで表示面と背景を作る。背景の帰属文言は、カタログの項目をつないだもの。
    // ラスタの背景は取得用の背景、ベクターはまだ仮の背景（後続の PR で置き換える）
    [Theory]
    [InlineData(MapTileSourceType.OpenStreetMap, typeof(SkiaRasterBackground), "OpenStreetMap")]
    [InlineData(MapTileSourceType.OpenFreeMapVector, typeof(SkiaPlaceholderBackground), "OpenFreeMap")]
    internal void ServiceInitializesASkiaMapWithTheSkiaEngine(MapTileSourceType type, Type expectedBackground, string attribution)
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pge-skia-engine-" + Guid.NewGuid().ToString("N"));
        try
        {
            var service = new MapPaneService(root, new CrashReportService(), new SkiaMapEngine());
            var request = new MapBackgroundRequest(type, "test-agent");

            var (background, surface) = service.InitializeMap(request);
            using (background)
            using (surface)
            {
                Assert.IsType(expectedBackground, background);
                Assert.IsType<SkiaMapSurface>(surface);
                Assert.Equal(type, background.SourceType);
                Assert.Contains(attribution, background.AttributionText, StringComparison.Ordinal);
            }
        }
        finally
        {
            if (System.IO.Directory.Exists(root))
            {
                System.IO.Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void ServiceRejectsANullEngine()
        => Assert.Throws<ArgumentNullException>(() => new MapPaneService(System.IO.Path.GetTempPath(), new CrashReportService(), null!));

    [Fact]
    public void EngineRejectsANullBackgroundRequest()
        => Assert.Throws<ArgumentNullException>(() => new SkiaMapEngine().CreateBackground(null!, System.IO.Path.GetTempPath()));
}
