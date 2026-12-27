// 生成した背景・画像の所有権は、エクスポーターが引き受けて描画後に破棄する
#pragma warning disable CA2000
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoMapStudio.Rendering;
using SkiaSharp;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class SkiaMapImageExporterTests : IAsyncLifetime
{
    private static readonly SKColor TileColor = new(30, 140, 70);

    private readonly DirectoryInfo _cache = Directory.CreateTempSubdirectory("pge-skia-export-");

    private readonly ConcurrentQueue<SkiaRasterBackground> _rasters = new();

    public Task InitializeAsync() => Task.CompletedTask;

    // 保存が失敗すると、エクスポーターは取得を取り消すだけで、終わりを待たずに背景を破棄する。
    // キャッシュへの書き込みが残っている間はフォルダーを消せないので、取得がすべて終わるのを待つ
    public async Task DisposeAsync()
    {
        var deadline = Environment.TickCount64 + 10_000;
        while (_rasters.Any(raster => raster.IsBusy))
        {
            Assert.True(Environment.TickCount64 < deadline, "Timed out waiting for the tile fetches to finish.");
            await Task.Delay(5).ConfigureAwait(true);
        }

        _cache.Delete(recursive: true);
    }

    [Theory]
    [InlineData(800, 600, 1.0)]
    [InlineData(1280, 720, 1.25)]
    [InlineData(1000, 700, 1.5)]
    [InlineData(1100, 520, 1.75)]
    [InlineData(2400, 900, 5.0)]
    public async Task RenderPngAsyncCreatesTheRequestedPixelSizeFilledWithTiles(int width, int height, double density)
    {
        // 中央と上端の画素は、右下の帰属表示にかからない大きさで確かめる
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        using var exporter = CreateExporter(handler);

        using var bitmap = await RenderAsync(exporter, Request(width: width, height: height, density: density)).ConfigureAwait(true);

        Assert.Equal(width, bitmap.Width);
        Assert.Equal(height, bitmap.Height);
        Assert.Equal(TileColor, bitmap.GetPixel(1, 1));
        Assert.Equal(TileColor, bitmap.GetPixel(width / 2, height / 2));
        Assert.Equal(TileColor, bitmap.GetPixel(width - 2, 1));
    }

    // 傾けた地図の保存でも、タイルの継ぎ目に下地が見えない。道路を重ねる背景では、下の航空写真を確かめる
    [Theory]
    [InlineData(MapTileSourceType.EsriWorldImagery)]
    [InlineData(MapTileSourceType.EsriWorldImageryRoads)]
    internal async Task RenderPngAsyncLeavesNoGapsInATiltedMap(MapTileSourceType sourceType)
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        using var exporter = CreateExporter(handler, new SolidVectorRenderer(SKColors.Transparent));
        for (var i = 0; i < 40; i++)
        {
            var request = Request(sourceType, zoom: 13 + (i / 40.0), density: i % 2 == 0 ? 1.0 : 1.5) with { Bearing = i % 2 == 0 ? 0 : i * 37 % 360, Pitch = 45 };

            using var bitmap = await RenderAsync(exporter, request).ConfigureAwait(true);

            // 下端の帰属表示にかかる行を除く
            var gaps = bitmap.Pixels.Take(bitmap.Width * (bitmap.Height - 80)).Count(static pixel => pixel != TileColor);
            Assert.True(gaps == 0, $"{gaps} px: {i}, {request}");
        }
    }

    // 出典が切れる大きさは作らない。示した最小の大きさなら作れる
    [Theory]
    [InlineData(MapTileSourceType.OpenStreetMap, 1.0)]
    [InlineData(MapTileSourceType.OpenStreetMap, 5.0)]
    [InlineData(MapTileSourceType.EsriWorldImagery, 2.0)]
    [InlineData(MapTileSourceType.MapboxSatellite, 2.0)]
    [InlineData(MapTileSourceType.GsiPhoto, 1.5)]
    [InlineData(MapTileSourceType.EsriWorldImageryRoads, 2.0)]
    [InlineData(MapTileSourceType.MapboxSatelliteRoads, 2.0)]
    internal void PlanRefusesImagesTooSmallForTheAttribution(MapTileSourceType sourceType, double density)
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        using var exporter = CreateExporter(handler);
        var request = Request(sourceType, density: density, mapboxToken: "pk.test");

        var small = exporter.Plan(request with { PixelWidth = 64, PixelHeight = 64 });
        var fits = exporter.Plan(request with { PixelWidth = small.MinimumPixelWidth, PixelHeight = small.MinimumPixelHeight });

        Assert.Equal(MapImageExportProblem.AttributionDoesNotFit, small.Problem);
        Assert.True(small.MinimumPixelWidth >= 64);
        Assert.True(small.MinimumPixelHeight >= 64);
        Assert.Equal(MapImageExportProblem.None, fits.Problem);
    }

    // 数えた枚数が、実際に取得するタイルの枚数と一致する
    [Theory]
    [InlineData(MapTileSourceType.EsriWorldImagery, 13.4, 1.0)]
    [InlineData(MapTileSourceType.EsriWorldImagery, 15.0, 1.5)]
    [InlineData(MapTileSourceType.GsiPhoto, 12.0, 2.0)]
    internal async Task PlanCountsTheTilesThatRenderingRequests(MapTileSourceType sourceType, double zoom, double density)
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        using var exporter = CreateExporter(handler);
        var request = Request(sourceType, zoom, 900, 600, density);

        var plan = exporter.Plan(request);
        using var bitmap = await RenderAsync(exporter, request).ConfigureAwait(true);

        Assert.Equal(MapImageExportProblem.None, plan.Problem);
        Assert.True(plan.TileCount > 0);
        Assert.Equal(plan.TileCount, handler.Requests.Select(uri => uri!.AbsoluteUri).Distinct().Count());
    }

    [Theory]
    [InlineData(MapTileSourceType.EsriWorldImagery)]
    [InlineData(MapTileSourceType.OpenFreeMapVector)]
    [InlineData(MapTileSourceType.EsriWorldImageryRoads)]
    internal async Task ConditionsThatNeedTooManyTilesAreRefusedWithoutFetching(MapTileSourceType sourceType)
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        var renderer = new SolidVectorRenderer(TileColor);
        using var exporter = CreateExporter(handler, renderer);
        var request = Request(sourceType, 12, 4096, 4096, 1.0);

        var plan = exporter.Plan(request);
        await Assert.ThrowsAsync<InvalidOperationException>(() => exporter.RenderPngAsync(request, CancellationToken.None)).ConfigureAwait(true);

        Assert.Equal(MapImageExportProblem.TooManyTiles, plan.Problem);
        Assert.True(plan.TileCount > MapImageExportLimits.MaxTileCount);
        Assert.Empty(handler.Requests);
        Assert.Empty(renderer.Requests);
    }

    [Theory]
    [InlineData(MapTileSourceType.OpenFreeMapVector, 13.4, 1.0, 900, 600)]
    [InlineData(MapTileSourceType.GsiVector, 15.0, 1.5, 900, 600)]
    [InlineData(MapTileSourceType.EsriWorldImageryRoads, 13.4, 1.0, 900, 600)]
    internal void PlanCountsVectorTilesWithinTheLimit(MapTileSourceType sourceType, double zoom, double density, int width, int height)
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        using var exporter = CreateExporter(handler);

        var plan = exporter.Plan(Request(sourceType, zoom, width, height, density));

        Assert.Equal(MapImageExportProblem.None, plan.Problem);
        Assert.InRange(plan.TileCount, 1, MapImageExportLimits.MaxTileCount);
    }

    // 合成の背景は、航空写真と道路の両方のタイルの枚数を合わせる
    [Fact]
    public void PlanCountsBothTheImageryAndRoadTiles()
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        using var exporter = CreateExporter(handler);

        var imagery = exporter.Plan(Request(MapTileSourceType.EsriWorldImagery, 13.4, 900, 600, 1.0));
        var roads = exporter.Plan(Request(MapTileSourceType.OpenFreeMapVector, 13.4, 900, 600, 1.0));
        var composite = exporter.Plan(Request(MapTileSourceType.EsriWorldImageryRoads, 13.4, 900, 600, 1.0));

        Assert.Equal(imagery.TileCount + roads.TileCount, composite.TileCount);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task RenderPngAsyncFailsInsteadOfLeavingHolesWhenATileCannotBeFetched(HttpStatusCode status)
    {
        using var handler = new TileHandler(index => index == 2 ? status : HttpStatusCode.OK);
        using var exporter = CreateExporter(handler);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => exporter.RenderPngAsync(Request(), CancellationToken.None)).ConfigureAwait(true);

        Assert.Contains("map tile", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new byte[] { 1, 2, 3, 4 })]
    [InlineData(new byte[0])]
    public async Task RenderPngAsyncFailsInsteadOfLeavingHolesWhenATileImageIsBroken(byte[] body)
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK, index => index == 2 ? body : null);
        using var exporter = CreateExporter(handler);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => exporter.RenderPngAsync(Request(), CancellationToken.None)).ConfigureAwait(true);
    }

    // 配信元が提供しないタイル（404）は、失敗にせず空白のまま描く
    [Fact]
    public async Task RenderPngAsyncLeavesTilesTheSourceDoesNotProvideBlank()
    {
        using var handler = new TileHandler(_ => HttpStatusCode.NotFound);
        using var exporter = CreateExporter(handler);

        using var bitmap = await RenderAsync(exporter, Request()).ConfigureAwait(true);

        Assert.Equal(new SKColor(0xE8, 0xE8, 0xE8), bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2));
    }

    [Fact]
    public async Task RenderPngAsyncDrawsTheAttributionOfTheRequestedBackground()
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        using var exporter = CreateExporter(handler);

        using var bitmap = await RenderAsync(exporter, Request(width: 900, height: 600)).ConfigureAwait(true);

        // 右下の出典は、半透明の白地の上に文字が載る。タイルの色のままではない
        Assert.NotEqual(TileColor, bitmap.GetPixel(bitmap.Width - 8, bitmap.Height - 10));
        Assert.Equal(TileColor, bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2));
    }

    [Fact]
    public async Task RenderPngAsyncDrawsThePhotoPinAtItsPosition()
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        using var exporter = CreateExporter(handler);
        var marker = CreateMarker(PinPath());

        using var bitmap = await RenderAsync(exporter, Request() with { Markers = [marker] }).ConfigureAwait(true);

        // ピンは、下端の中央が撮影位置になる
        Assert.NotEqual(TileColor, bitmap.GetPixel(bitmap.Width / 2, (bitmap.Height / 2) - 12));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RenderPngAsyncDrawsTheViewConeOnlyWhenRequested(bool showsViewCones)
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        using var exporter = CreateExporter(handler);
        var marker = CreateMarker(PinPath()) with
        {
            ShowsViewCone = true,
            Metadata = new PhotoMetadata(
                null, null, null, 35.681236, 139.767125,
                shotDirection: new ShotDirection(90, ShotDirectionReference.TrueNorth, 60))
        };

        var request = Request() with { Markers = [marker], ShowsViewCones = showsViewCones };
        using var bitmap = await RenderAsync(exporter, request).ConfigureAwait(true);

        // 東向きの扇形は、ピンの右側に出る
        Assert.Equal(showsViewCones, bitmap.GetPixel((bitmap.Width / 2) + 60, bitmap.Height / 2) != TileColor);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RenderPngAsyncDrawsTheAreaBoundariesOfTheImageWithTheirCredits(bool hasBoundaries)
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        using var exporter = CreateExporter(handler);
        var request = Request(zoom: 15);
        var layer = new AreaBoundaryLayer([BoundaryAround(request, halfSize: 200)], null);

        using var bitmap = await RenderAsync(exporter, request with { AreaBoundaries = hasBoundaries ? layer : null }).ConfigureAwait(true);

        // 中心から左へ 200 論理ピクセルに、縦の線がある
        var line = Enumerable.Range(198, 5).Any(x => bitmap.GetPixel(x, bitmap.Height / 2) != TileColor);
        Assert.Equal(hasBoundaries, line);

        // 出典は、背景の出典（1 行）の上に足す
        var creditY = bitmap.Height - (int)(MapAttributionLayout.OuterMargin + (2.5 * MapAttributionLayout.StackedLineHeight));
        Assert.Equal(hasBoundaries, bitmap.GetPixel(bitmap.Width - 6, creditY) != TileColor);
    }

    [Fact]
    public void PlanReservesRoomForTheCreditsOnlyWhenThereAreAreaBoundaries()
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        using var exporter = CreateExporter(handler);
        var request = Request(MapTileSourceType.OpenStreetMap, zoom: 15, width: 800, height: 64, density: 2);
        var layer = new AreaBoundaryLayer([BoundaryAround(request, halfSize: 10)], null);

        var without = exporter.Plan(request);
        var with = exporter.Plan(request with { AreaBoundaries = layer });

        Assert.Equal(MapImageExportProblem.None, without.Problem);
        Assert.Equal(MapImageExportProblem.AttributionDoesNotFit, with.Problem);
        var fits = request with { AreaBoundaries = layer, PixelWidth = with.MinimumPixelWidth, PixelHeight = with.MinimumPixelHeight };
        Assert.Equal(MapImageExportProblem.None, exporter.Plan(fits).Problem);
    }

    // 画像の中心を囲む正方形の境界
    private static AreaBoundary BoundaryAround(MapImageExportRequest request, double halfSize)
    {
        var half = halfSize * WebMercator.ResolutionFromLogicalZoom(request.LogicalZoom);
        var (x, y) = (request.CenterX, request.CenterY);
        return new AreaBoundary("13000", [[new(x - half, y - half), new(x + half, y - half), new(x + half, y + half), new(x - half, y + half), new(x - half, y - half)]]);
    }

    [Fact]
    public async Task RenderPngAsyncFailsWhenThePinImageCannotBeLoaded()
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        using var exporter = CreateExporter(handler);
        var marker = CreateMarker(Path.Combine(_cache.FullName, "missing-pin.png"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => exporter.RenderPngAsync(Request() with { Markers = [marker] }, CancellationToken.None)).ConfigureAwait(true);

        Assert.Contains("pin image", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderPngAsyncStopsWhenCanceled()
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        using var exporter = CreateExporter(handler);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync().ConfigureAwait(true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => exporter.RenderPngAsync(Request(), canceled.Token)).ConfigureAwait(true);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(13.4, 1.0)]
    [InlineData(15.0, 1.5)]
    public async Task RenderPngAsyncAsksTheVectorRendererForTheRequestedViewAndPlacesItPixelForPixel(double zoom, double density)
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        var renderer = new SolidVectorRenderer(TileColor);
        using var exporter = CreateExporter(handler, renderer);

        using var bitmap = await RenderAsync(exporter, Request(MapTileSourceType.GsiVector, zoom, 900, 600, density)).ConfigureAwait(true);

        var view = Assert.Single(renderer.Requests);
        Assert.Equal(900, view.PixelWidth);
        Assert.Equal(600, view.PixelHeight);
        Assert.Equal(density, view.PixelRatio, 1e-6);
        Assert.Equal(zoom + Math.Log2(density), view.Zoom, 1e-6);
        Assert.Equal(35.681236, view.CenterLatitude, 1e-6);
        Assert.Equal(139.767125, view.CenterLongitude, 1e-6);
        Assert.False(view.AllowIncompleteMaps);
        Assert.Equal(900, bitmap.Width);
        Assert.Equal(TileColor, bitmap.GetPixel(0, 0));
        Assert.Equal(TileColor, bitmap.GetPixel(450, 300));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task RenderPngAsyncFailsWhenTheVectorMapCannotBeDrawn()
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        var renderer = new SolidVectorRenderer(TileColor) { Failure = new InvalidOperationException("vector") };
        using var exporter = CreateExporter(handler, renderer);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => exporter.RenderPngAsync(Request(MapTileSourceType.OpenFreeMapVector), CancellationToken.None)).ConfigureAwait(true);

        Assert.Same(renderer.Failure, error);
    }

    [Theory]
    [InlineData(13.4, 1.0)]
    [InlineData(15.0, 1.5)]
    public async Task RenderPngAsyncLaysTheRoadsOverTheImagery(double zoom, double density)
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        var renderer = new SolidVectorRenderer(SKColors.Transparent) { StripeColor = RoadColor };
        using var exporter = CreateExporter(handler, renderer);
        var request = Request(MapTileSourceType.EsriWorldImageryRoads, zoom, 900, 600, density);

        using var bitmap = await RenderAsync(exporter, request).ConfigureAwait(true);

        // 道路の帯は上端の行だけに描く。帯の外は航空写真が見える
        Assert.Equal(RoadColor, bitmap.GetPixel(450, 5));
        Assert.Equal(TileColor, bitmap.GetPixel(450, 300));
        Assert.All(handler.Requests, uri => Assert.Contains("World_Imagery", uri!.AbsoluteUri, StringComparison.Ordinal));
        var view = Assert.Single(renderer.Requests);
        Assert.Equal(900, view.PixelWidth);
        Assert.Equal(zoom + Math.Log2(density), view.Zoom, 1e-6);
        Assert.False(view.AllowIncompleteMaps);
    }

    [Fact]
    public async Task RenderPngAsyncFailsWhenTheRoadsOfACompositeBackgroundCannotBeDrawn()
    {
        using var handler = new TileHandler(_ => HttpStatusCode.OK);
        var renderer = new SolidVectorRenderer(SKColors.Transparent) { Failure = new InvalidOperationException("roads") };
        using var exporter = CreateExporter(handler, renderer);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => exporter.RenderPngAsync(Request(MapTileSourceType.EsriWorldImageryRoads), CancellationToken.None)).ConfigureAwait(true);

        Assert.Same(renderer.Failure, error);
    }

    [Fact]
    public async Task RenderPngAsyncRefusesABackgroundItCannotExport()
    {
        using var exporter = new SkiaMapImageExporter(_ => new ForeignBackground());

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => exporter.RenderPngAsync(Request(), CancellationToken.None)).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(2.1e7, 0)]
    [InlineData(0, -2.1e7)]
    [InlineData(double.NaN, 0)]
    public void ACenterOutsideTheWorldCannotBeExported(double centerX, double centerY)
        => Assert.Equal(
            MapImageExportProblem.CenterOutOfRange,
            MapImageExportLimits.Validate(Request() with { CenterX = centerX, CenterY = centerY }));

    [Fact]
    public void ExporterRejectsANullBackgroundFactory()
        => Assert.Throws<ArgumentNullException>(() => new SkiaMapImageExporter(null!));

    [Fact]
    public async Task TheEngineCreatesAnExporterThatDrawsWithItsOwnBackgrounds()
    {
        var engine = new SkiaMapEngine();

        using var exporter = engine.CreateImageExporter(_cache.FullName);

        Assert.IsType<SkiaMapImageExporter>(exporter);
        Assert.Equal(MapImageExportProblem.SizeOutOfRange, exporter.Plan(Request(width: 10)).Problem);
        await Task.CompletedTask.ConfigureAwait(true);
        Assert.Throws<ArgumentException>(() => engine.CreateImageExporter(" "));
    }

    private static readonly SKColor RoadColor = new(250, 200, 40);

    private static MapImageExportRequest Request(
        MapTileSourceType sourceType = MapTileSourceType.EsriWorldImagery,
        double zoom = 13.4,
        int width = 800,
        int height = 600,
        double density = 1.0,
        string? mapboxToken = null)
        => new(
            new MapBackgroundRequest(sourceType, "PhotoGeoExplorer.Tests", mapboxToken),
            WebMercator.FromLongitude(139.767125),
            WebMercator.FromLatitude(35.681236),
            zoom,
            width,
            height,
            density,
            []);

    private SkiaMapImageExporter CreateExporter(TileHandler handler, IVectorMapRenderer? renderer = null)
    {
        // キャッシュを使うと取得の回数が変わるため、テストごとに別の場所にする
        var root = Path.Combine(_cache.FullName, Guid.NewGuid().ToString("N"));
        return new SkiaMapImageExporter(request => CreateBackground(request, root, handler, renderer));
    }

    // ラスタは本物の背景を使い（通信だけを差し替える）、ベクターは描画器を差し替える（OpenFreeMap へ通信しない）
    private IMapBackground CreateBackground(
        MapBackgroundRequest request,
        string root,
        TileHandler handler,
        IVectorMapRenderer? renderer)
    {
        var descriptor = MapBackgroundCatalog.Get(request.SourceType);
        return descriptor.Kind switch
        {
            MapBackgroundKind.Raster => CreateRaster(request, root, handler),
            MapBackgroundKind.Vector => new SkiaVectorBackground(
                renderer ?? throw new InvalidOperationException("A vector renderer is required."),
                request.TryPostToUi!,
                request.SourceType,
                string.Empty),
            _ => new SkiaCompositeBackground(
                CreateRaster(request with { SourceType = descriptor.ImagerySource!.Value }, root, handler),
                new SkiaVectorBackground(
                    renderer ?? throw new InvalidOperationException("A vector renderer is required."),
                    request.TryPostToUi!,
                    request.SourceType,
                    string.Empty,
                    opaque: false),
                request.SourceType,
                string.Empty)
        };
    }

    private SkiaRasterBackground CreateRaster(MapBackgroundRequest request, string root, TileHandler handler)
    {
        var raster = SkiaRasterBackgroundFactory.Create(request, root, handler);
        _rasters.Enqueue(raster);
        return raster;
    }

    private string PinPath()
    {
        var metadata = new PhotoMetadata(null, null, null, 35.681236, 139.767125);
        return new MapPaneService(_cache.FullName).GetPinImagePath(metadata);
    }

    private static MapMarker CreateMarker(string pinImagePath)
        => new(
            35.681236,
            139.767125,
            new PhotoItem(@"C:\Photos\pin.jpg", 0, DateTimeOffset.UnixEpoch, isFolder: false),
            new PhotoMetadata(null, null, null, 35.681236, 139.767125),
            pinImagePath);

    private static async Task<SKBitmap> RenderAsync(SkiaMapImageExporter exporter, MapImageExportRequest request)
    {
        using var stream = await exporter.RenderPngAsync(request, CancellationToken.None).ConfigureAwait(true);
        return SKBitmap.Decode(stream);
    }

    private sealed class TileHandler(Func<int, HttpStatusCode> status, Func<int, byte[]?>? body = null) : HttpMessageHandler
    {
        private static readonly byte[] Tile = CreateTile();
        private int _count;

        public ConcurrentQueue<Uri?> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests.Enqueue(request.RequestUri);
            var index = Interlocked.Increment(ref _count);
            return Task.FromResult(new HttpResponseMessage(status(index))
            {
                Content = new ByteArrayContent(body?.Invoke(index) ?? Tile)
            });
        }

        private static byte[] CreateTile()
        {
            using var bitmap = new SKBitmap(256, 256);
            bitmap.Erase(TileColor);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }
    }

    // 全面を 1 色で塗った画像を返す。帯の色があれば、上端の 20 画素だけをその色にする（道路の帯の代わり）
    private sealed class SolidVectorRenderer(SKColor color) : IVectorMapRenderer
    {
        public SKColor? StripeColor { get; init; }

        public Exception? Failure { get; init; }

        public ConcurrentQueue<VectorViewRequest> Requests { get; } = new();

        public Task<VectorViewResult> RenderViewAsync(VectorViewRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Enqueue(request);
            if (Failure is { } failure)
            {
                return Task.FromException<VectorViewResult>(failure);
            }

            using var bitmap = new SKBitmap(request.PixelWidth, request.PixelHeight);
            bitmap.Erase(color);
            if (StripeColor is { } stripe)
            {
                using var canvas = new SKCanvas(bitmap);
                using var paint = new SKPaint { Color = stripe };
                canvas.DrawRect(0, 0, request.PixelWidth, 20, paint);
            }

            return Task.FromResult(new VectorViewResult(SKImage.FromBitmap(bitmap)));
        }
    }

    private sealed class ForeignBackground : IMapBackground
    {
        public MapTileSourceType SourceType => MapTileSourceType.EsriWorldImagery;

        public string AttributionText => string.Empty;

        public bool IsBusy => false;

        public event EventHandler? BusyChanged
        {
            add { }
            remove { }
        }

        public event EventHandler? FrameRendered
        {
            add { }
            remove { }
        }

        public void Dispose()
        {
        }
    }
}
