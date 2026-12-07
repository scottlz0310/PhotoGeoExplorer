using System;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class SkiaMapEngineTests
{
    // MapPaneService は、渡されたエンジンで表示面と背景を作る。背景の帰属文言は、カタログの項目をつないだもの。
    // ラスタは取得用の背景、ベクターは表示範囲の画像の背景、合成は航空写真の上へ道路を重ねる背景
    [Theory]
    [InlineData(MapTileSourceType.OpenStreetMap, typeof(SkiaRasterBackground), "OpenStreetMap")]
    [InlineData(MapTileSourceType.OpenFreeMapVector, typeof(SkiaVectorBackground), "OpenFreeMap")]
    [InlineData(MapTileSourceType.EsriWorldImageryRoads, typeof(SkiaCompositeBackground), "OpenFreeMap")]
    internal void ServiceInitializesASkiaMapWithTheSkiaEngine(MapTileSourceType type, Type expectedBackground, string attribution)
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pge-skia-engine-" + Guid.NewGuid().ToString("N"));
        try
        {
            var service = new MapPaneService(root, new CrashReportService(), new SkiaMapEngine());
            var request = new MapBackgroundRequest(type, "test-agent", TryPostToUi: static _ => false);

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
