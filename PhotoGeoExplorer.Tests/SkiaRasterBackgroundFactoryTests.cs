using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class SkiaRasterBackgroundFactoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pge-raster-factory-" + Guid.NewGuid().ToString("N"));

    private sealed class PngHandler(byte[] png) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(png) });
    }

    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
    }

    private sealed class UnauthorizedHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 125)]
    public void OnlyTheExportPacesItsRequests(bool forExport, int intervalMilliseconds)
    {
        var source = SkiaRasterBackgroundFactory.SelectSource(
            new MapBackgroundRequest(MapTileSourceType.OpenStreetMap, "test/1.0", ForExport: forExport));

        Assert.Equal(TimeSpan.FromMilliseconds(intervalMilliseconds), source.RateLimit.MinimumInterval);
        Assert.Equal(RasterTileSources.OpenStreetMap.RateLimit.MaxConcurrentRequests, source.RateLimit.MaxConcurrentRequests);
    }

    [Theory]
    [InlineData(MapTileSourceType.OpenStreetMap, true)]
    [InlineData(MapTileSourceType.EsriWorldImagery, true)]
    [InlineData(MapTileSourceType.GsiStandard, true)]
    [InlineData(MapTileSourceType.MapboxSatellite, false)]
    internal void KeepsTilesOnTheDeviceExceptForMapbox(MapTileSourceType type, bool expected)
        => Assert.Equal(expected, SkiaRasterBackgroundFactory.CachesTilesOnDevice(type));

    [Fact]
    public void KeepsTheCacheApartFromTheOtherEnginesCache()
    {
        var directory = SkiaRasterBackgroundFactory.GetCacheDirectory(_root, MapTileSourceType.GsiPale);

        Assert.Equal(Path.Combine(_root, "Raster", "GsiPale"), directory);
    }

    [Fact]
    public void CreatesABackgroundAndItsCacheDirectory()
    {
        using var background = SkiaRasterBackgroundFactory.Create(new MapBackgroundRequest(MapTileSourceType.OpenStreetMap, "UA/1.0"), _root);

        Assert.Equal(MapTileSourceType.OpenStreetMap, background.SourceType);
        Assert.Equal(MapAttribution.OpenStreetMapText, background.AttributionText);
        Assert.True(Directory.Exists(SkiaRasterBackgroundFactory.GetCacheDirectory(_root, MapTileSourceType.OpenStreetMap)));
    }

    [Fact]
    public void DoesNotCreateACacheDirectoryForMapbox()
    {
        using var background = SkiaRasterBackgroundFactory.Create(
            new MapBackgroundRequest(MapTileSourceType.MapboxSatellite, "UA/1.0", MapboxAccessToken: "pk.test"),
            _root);

        Assert.False(Directory.Exists(Path.Combine(_root, "Raster")));
    }

    [Fact]
    public void RejectsAMapboxBackgroundWithoutAToken()
        => Assert.ThrowsAny<ArgumentException>(
            () => SkiaRasterBackgroundFactory.Create(new MapBackgroundRequest(MapTileSourceType.MapboxSatellite, "UA/1.0"), _root));

    [Fact]
    public void RejectsABackgroundThatIsNotRaster()
        => Assert.Throws<ArgumentException>(
            () => SkiaRasterBackgroundFactory.Create(new MapBackgroundRequest(MapTileSourceType.OpenFreeMapVector, "UA/1.0"), _root));

    [Theory]
    [InlineData(MapTileSourceType.OpenStreetMap, typeof(SkiaRasterBackground))]
    [InlineData(MapTileSourceType.GsiPhoto, typeof(SkiaRasterBackground))]
    [InlineData(MapTileSourceType.OpenFreeMapVector, typeof(SkiaVectorBackground))]
    [InlineData(MapTileSourceType.EsriWorldImageryRoads, typeof(SkiaCompositeBackground))]
    internal void TheEngineChoosesTheBackgroundByItsKind(MapTileSourceType type, Type expected)
    {
        using var background = (IDisposable)new SkiaMapEngine().CreateBackground(new MapBackgroundRequest(type, "UA/1.0", TryPostToUi: static _ => false), _root);

        Assert.IsType(expected, background);
    }

    // キャッシュの置き場を作れなくても、キャッシュなしで背景を使える
    [Fact]
    public void ContinuesWithoutACacheWhenTheCacheDirectoryCannotBeCreated()
    {
        Directory.CreateDirectory(_root);
        var blocker = Path.Combine(_root, "not-a-directory");
        File.WriteAllText(blocker, "file");

        using var background = SkiaRasterBackgroundFactory.Create(new MapBackgroundRequest(MapTileSourceType.OpenStreetMap, "UA/1.0"), blocker);

        Assert.Equal(MapTileSourceType.OpenStreetMap, background.SourceType);
    }

    // 取得の失敗はログに記録して、背景は使い続ける（再試行は待ちを置いて行う）
    [Fact]
    public void KeepsWorkingWhenTheProviderFails()
    {
        using var handler = new FailingHandler();
        using var background = SkiaRasterBackgroundFactory.Create(
            new MapBackgroundRequest(MapTileSourceType.OpenStreetMap, "UA/1.0"),
            _root,
            handler);
        var view = new MapViewState(true, 0, 0, WebMercator.ZoomZeroResolution, 256, 256);
        using var bitmap = new SKBitmap(256, 256);
        using var canvas = new SKCanvas(bitmap);

        background.Draw(canvas, view, 1.0);

        // 失敗は取得の完了として扱われ、待機は終わる
        Assert.True(SpinWait.SpinUntil(() => !background.IsBusy, TimeSpan.FromSeconds(10)));
        background.Draw(canvas, view, 1.0);
        Assert.False(background.IsBusy);
    }

    // 認証エラーは、生成要求の通知先（ViewModel の注意書き）まで届く
    [Fact]
    public void ReportsAnAuthenticationFailureToTheRequest()
    {
        using var handler = new UnauthorizedHandler();
        var failures = 0;
        using var background = SkiaRasterBackgroundFactory.Create(
            new MapBackgroundRequest(
                MapTileSourceType.MapboxSatellite, "UA/1.0", MapboxAccessToken: "pk.test", AuthenticationFailed: () => Interlocked.Increment(ref failures)),
            _root,
            handler);
        using var bitmap = new SKBitmap(256, 256);
        using var canvas = new SKCanvas(bitmap);

        background.Draw(canvas, new MapViewState(true, 0, 0, WebMercator.ZoomZeroResolution, 256, 256), 1.0);

        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref failures) > 0, TimeSpan.FromSeconds(10)));
    }

    // 取得（通信・キャッシュ）から描画までを通す。通信は差し替え、最初のタイルは待たされないので、実時間の待ちは短い
    [Fact]
    public async Task FetchesAndDrawsATileEndToEnd()
    {
        var png = SkiaRasterBackgroundTests.SolidPng(SKColors.Red);
        using var handler = new PngHandler(png);
        using var background = SkiaRasterBackgroundFactory.Create(
            new MapBackgroundRequest(MapTileSourceType.OpenStreetMap, "UA/1.0"),
            _root,
            handler);
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        background.Invalidated += (_, _) => loaded.TrySetResult();
        var view = new MapViewState(true, 0, 0, WebMercator.ZoomZeroResolution, 256, 256);
        using var bitmap = new SKBitmap(256, 256);
        using var canvas = new SKCanvas(bitmap);

        background.Draw(canvas, view, 1.0);
        await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
        background.Draw(canvas, view, 1.0);

        Assert.Equal(SKColors.Red, bitmap.GetPixel(128, 128));
    }
}
