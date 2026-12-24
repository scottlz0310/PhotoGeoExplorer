using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoMapStudio.Tiles.Vector;
using SkiaSharp;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// <see cref="IMapImageExporter"/> の自前（Skia）実装（#389 順序 5c）。条件ごとに表示しない背景を作り、画面と同じ描画
/// （<see cref="SkiaRasterBackground"/>・ベクターの確定描画・<see cref="SkiaMarkerRenderer"/>・<see cref="SkiaAttributionRenderer"/>）で
/// ビットマップへ描き、PNG にする。描き終えたら背景を破棄する。
/// </summary>
internal sealed class SkiaMapImageExporter : IMapImageExporter
{
    private static readonly SKColor VectorBaseColor = SKColors.White;

    private readonly Func<MapBackgroundRequest, IMapBackground> _createBackground;

    /// <param name="createBackground">背景の生成。テストで通信を差し替える</param>
    internal SkiaMapImageExporter(Func<MapBackgroundRequest, IMapBackground> createBackground)
    {
        ArgumentNullException.ThrowIfNull(createBackground);

        _createBackground = createBackground;
    }

    public MapImageExportPlan Plan(MapImageExportRequest request)
    {
        var problem = MapImageExportLimits.Validate(request);
        if (problem != MapImageExportProblem.None)
        {
            return new MapImageExportPlan(problem, 0);
        }

        // 出典の表示は利用条件で求められるため、切れる大きさの画像は作らない
        // 境界の有無は取得するまで分からないので、載せる条件なら出典の分も空ける
        var descriptor = MapBackgroundCatalog.Get(request.Background.SourceType);
        var (width, height) = MapAttributionLayout.GetRequiredSize(
            request.LoadAreaBoundaries is not null && AreaBoundaryQuery.IsVisibleAt(request.LogicalZoom)
                ? descriptor.WithAreaBoundaries()
                : descriptor);
        // 示す大きさは、画像の寸法の下限も満たす値にする
        var minimumWidth = Math.Max(MapImageExportLimits.MinPixelSize, (int)Math.Ceiling(width * request.PixelDensity));
        var minimumHeight = Math.Max(MapImageExportLimits.MinPixelSize, (int)Math.Ceiling(height * request.PixelDensity));
        if (request.PixelWidth < minimumWidth || request.PixelHeight < minimumHeight)
        {
            return new MapImageExportPlan(MapImageExportProblem.AttributionDoesNotFit, 0, minimumWidth, minimumHeight);
        }

        var tileCount = CountTiles(request);
        return new MapImageExportPlan(
            tileCount > MapImageExportLimits.MaxTileCount ? MapImageExportProblem.TooManyTiles : MapImageExportProblem.None,
            tileCount);
    }

    // 大きい画像の描画で UI スレッドを止めないよう、全体をスレッドプールで行う
    public Task<Stream> RenderPngAsync(MapImageExportRequest request, CancellationToken cancellationToken)
        => Task.Run(() => RenderCoreAsync(request, cancellationToken), cancellationToken);

    // 背景は条件ごとに作って破棄するので、この実装が持つ資源は無い
    public void Dispose()
    {
    }

    private async Task<Stream> RenderCoreAsync(MapImageExportRequest request, CancellationToken cancellationToken)
    {
        var plan = Plan(request);
        if (plan.Problem != MapImageExportProblem.None)
        {
            throw new InvalidOperationException($"The map image cannot be created: {plan.Problem}.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var view = CreateView(request);
        var descriptor = MapBackgroundCatalog.Get(request.Background.SourceType);

        using var bitmap = new SKBitmap(request.PixelWidth, request.PixelHeight);
        using var canvas = new SKCanvas(bitmap);
        using var background = CreateBackground(request.Background);
        await DrawBackgroundAsync(background, canvas, view, request.PixelDensity, cancellationToken).ConfigureAwait(false);

        canvas.Scale((float)request.PixelDensity);
        if (request.LoadAreaBoundaries is { } loadAreaBoundaries
            && await loadAreaBoundaries(view, cancellationToken).ConfigureAwait(false) is { } areaBoundaries)
        {
            using var renderer = new SkiaAreaBoundaryRenderer();
            renderer.Draw(canvas, view, areaBoundaries);
            descriptor = descriptor.WithAreaBoundaries();
        }

        if (request.ShowsViewCones)
        {
            SkiaViewConeRenderer.Draw(canvas, view, request.Markers);
        }

        DrawMarkers(canvas, view, request);
        DrawAttribution(canvas, view, descriptor);
        cancellationToken.ThrowIfCancellationRequested();
        return Encode(bitmap);
    }

    private static async Task DrawBackgroundAsync(
        IMapBackground background,
        SKCanvas canvas,
        MapViewState view,
        double pixelDensity,
        CancellationToken cancellationToken)
    {
        switch (background)
        {
            case SkiaRasterBackground raster:
                await DrawRasterAsync(raster, canvas, view, pixelDensity, cancellationToken).ConfigureAwait(false);
                break;
            case SkiaVectorBackground vector:
                canvas.Clear(VectorBaseColor);
                await DrawVectorAsync(vector, canvas, view, pixelDensity, cancellationToken).ConfigureAwait(false);
                break;

            // 合成の背景は、下の航空写真と上の道路を、それぞれ単独の背景と同じ方法で描いて重ねる
            case SkiaCompositeBackground { Imagery: SkiaRasterBackground imagery, Overlay: SkiaVectorBackground overlay }:
                await DrawRasterAsync(imagery, canvas, view, pixelDensity, cancellationToken).ConfigureAwait(false);
                await DrawVectorAsync(overlay, canvas, view, pixelDensity, cancellationToken).ConfigureAwait(false);
                break;
            default:
                throw new InvalidOperationException("The map background cannot be exported.");
        }
    }

    // 画面と同じ描画を、必要なタイルがすべて届くまで繰り返す。提供範囲外のタイルは空白のまま、取得・復号に失敗したタイルは、欠けた画像を作らずに失敗にする
    [SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "待機ハンドルを使わない SemaphoreSlim は解放するものがなく、破棄すると購読解除直後の通知の Release が ObjectDisposedException になるため、破棄しない。")]
    private static async Task DrawRasterAsync(
        SkiaRasterBackground raster,
        SKCanvas canvas,
        MapViewState view,
        double pixelDensity,
        CancellationToken cancellationToken)
    {
        // 破棄しない。取得は別スレッドで進み、購読を外した直後の通知がまだ届くことがある。待機ハンドルを使わない SemaphoreSlim には解放するものがなく、
        // 破棄すると、その通知の Release が ObjectDisposedException になって、誰にも観測されない例外へ漏れる
        var changed = new SemaphoreSlim(0);
        void OnChanged(object? sender, EventArgs e) => changed.Release();

        raster.Invalidated += OnChanged;
        raster.BusyChanged += OnChanged;
        try
        {
            canvas.Save();
            canvas.Scale((float)pixelDensity);
            raster.Draw(canvas, view, pixelDensity);
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ThrowIfTilesFailed(raster);

                // 描く前に取得が残っていなければ、この描画はすべてのタイルを使っている
                var pending = raster.IsBusy;
                if (pending)
                {
                    await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
                }

                raster.Draw(canvas, view, pixelDensity);
                if (!pending)
                {
                    ThrowIfTilesFailed(raster);
                    return;
                }
            }
        }
        finally
        {
            raster.Invalidated -= OnChanged;
            raster.BusyChanged -= OnChanged;
            canvas.Restore();
        }
    }

    private static void ThrowIfTilesFailed(SkiaRasterBackground raster)
    {
        if (raster.FailureCount > 0)
        {
            throw new InvalidOperationException($"Failed to load {raster.FailureCount} map tile(s).");
        }
    }

    // 確定描画の画像は、画像の画素が出力の画素と 1 対 1 になる。拡大を戻して、そのまま置く
    private static async Task DrawVectorAsync(
        SkiaVectorBackground vector,
        SKCanvas canvas,
        MapViewState view,
        double pixelDensity,
        CancellationToken cancellationToken)
    {
        using var image = await vector.RenderCompleteAsync(view, pixelDensity, cancellationToken).ConfigureAwait(false);
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
    }

    private static void DrawMarkers(SKCanvas canvas, MapViewState view, MapImageExportRequest request)
    {
        string? failedPath = null;
        Exception? failure = null;
        using var renderer = new SkiaMarkerRenderer(
            File.ReadAllBytes,
            (path, exception) =>
            {
                failedPath = path;
                failure = exception;
            });
        renderer.Draw(canvas, view, request.Markers);
        if (failure is not null)
        {
            throw new InvalidOperationException($"Failed to load the map pin image: {failedPath}", failure);
        }
    }

    private static void DrawAttribution(SKCanvas canvas, MapViewState view, MapBackgroundDescriptor descriptor)
    {
        Exception? failure = null;
        using var renderer = new SkiaAttributionRenderer(MapAttribution.MapboxLogoPath, (_, exception) => failure = exception);
        renderer.Draw(canvas, view, descriptor);
        if (failure is not null)
        {
            throw new InvalidOperationException($"Failed to load the map attribution logo: {MapAttribution.MapboxLogoPath}", failure);
        }
    }

    private static MemoryStream Encode(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        var stream = new MemoryStream();
        try
        {
            data.SaveTo(stream);
            stream.Position = 0;
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static MapViewState CreateView(MapImageExportRequest request)
        => new(
            HasSize: true,
            request.CenterX,
            request.CenterY,
            WebMercator.ResolutionFromLogicalZoom(request.LogicalZoom),
            request.PixelWidth / request.PixelDensity,
            request.PixelHeight / request.PixelDensity);

    private IMapBackground CreateBackground(MapBackgroundRequest request)
        // 保存用の背景は表示面へ載せないため、ベクター背景が画面の更新を UI スレッドへ渡すことはない
        => _createBackground(request with { TryPostToUi = _ => false });

    private static int CountTiles(MapImageExportRequest request)
    {
        var view = CreateView(request);
        var descriptor = MapBackgroundCatalog.Get(request.Background.SourceType);
        return descriptor.Kind switch
        {
            MapBackgroundKind.Raster => CountRasterTiles(view, request.Background.SourceType, request.Background.MapboxAccessToken),
            MapBackgroundKind.Vector => CountVectorTiles(view, request),
            // 合成の背景は、航空写真と道路の両方のタイルを取得する
            _ => CountRasterTiles(view, descriptor.ImagerySource!.Value, request.Background.MapboxAccessToken)
                + CountVectorTiles(view, request)
        };
    }

    private static int CountRasterTiles(MapViewState view, MapTileSourceType sourceType, string? mapboxAccessToken)
    {
        var source = RasterTileSources.Get(sourceType, mapboxAccessToken);
        var level = new RasterTilePlanner(source.MinZoom, source.MaxZoom).LevelFor(view.Resolution);
        return RasterTilePlanner.CountVisibleTiles(view, level);
    }

    // ベクターは、物理ピクセルのズームを切り捨てた段階のタイルを描く。配信元の最大ズームより先は拡大する
    private static int CountVectorTiles(MapViewState view, MapImageExportRequest request)
    {
        var maxZoom = request.Background.SourceType == MapTileSourceType.GsiVector
            ? GsiVectorTileSource.DefaultMaxZoom
            : OpenFreeMapTileSource.DefaultMaxZoom;
        var level = Math.Min((int)Math.Floor(request.LogicalZoom + Math.Log2(request.PixelDensity)), maxZoom);
        return RasterTilePlanner.CountVisibleTiles(view, level);
    }
}
