using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoMapStudio.Tiles;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// ラスタの背景（<see cref="SkiaRasterBackground"/>）を、背景の生成要求から作る。配信元・取得・端末へのキャッシュの置き場を決める。
/// </summary>
internal static class SkiaRasterBackgroundFactory
{
    /// <summary>Mapbox は、利用条件が端末への保存を明確に許していないので、タイルを残さない。</summary>
    internal static bool CachesTilesOnDevice(MapTileSourceType sourceType)
        => sourceType != MapTileSourceType.MapboxSatellite;

    /// <summary>
    /// キャッシュの置き場。ルートの直下は v1.x が別の形式で使っていた（<see cref="LegacyRasterTileCache"/> が消す）ので、<c>Raster</c> の下に分ける。
    /// </summary>
    internal static string GetCacheDirectory(string tileCacheRootDirectory, MapTileSourceType sourceType)
        => Path.Combine(tileCacheRootDirectory, "Raster", sourceType.ToString());

    /// <param name="request">背景の生成要求。ラスタの背景であること</param>
    /// <param name="tileCacheRootDirectory">タイルのキャッシュのルート</param>
    /// <param name="handler">通信の中身。テストで差し替える（<see langword="null"/> なら既定）</param>
    /// <exception cref="ArgumentException">ラスタの背景ではないとき、または Mapbox のトークンが無いとき</exception>
    internal static SkiaRasterBackground Create(MapBackgroundRequest request, string tileCacheRootDirectory, HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(tileCacheRootDirectory);

        var source = SelectSource(request);
        var fetcher = new RasterTileFetcher(
            source,
            request.UserAgent,
            CachesTilesOnDevice(request.SourceType) ? PrepareCacheDirectory(GetCacheDirectory(tileCacheRootDirectory, request.SourceType)) : null,
            request.AuthenticationFailed,
            exception => AppLog.Error("The map tile cache failed.", exception),
            handler);
        try
        {
            var descriptor = MapBackgroundCatalog.Get(request.SourceType);
            return new SkiaRasterBackground(
                request.SourceType,
                string.Join(' ', descriptor.AttributionLinks.Select(link => link.Text)),
                source.MinZoom,
                source.MaxZoom,
                fetcher.MaxConcurrent,
                fetcher.FetchAsync,
                ReportFailure,
                owned: fetcher);
        }
        catch
        {
            fetcher.Dispose();
            throw;
        }
    }

    /// <summary>画面の表示は要求の間隔を空けず、保存は配信元ごとの間隔を空ける。</summary>
    internal static TileSource SelectSource(MapBackgroundRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var source = RasterTileSources.Get(request.SourceType, request.MapboxAccessToken);
        return request.ForExport ? source : RasterTileSources.WithoutRequestInterval(source);
    }

    // 配信元の URL にはトークンが入りうるので、例外そのものではなく、種類とステータスだけを記録する
    private static void ReportFailure(TileKey key, Exception exception)
    {
        var status = exception is TileFetchException { StatusCode: { } code } ? $" HTTP {(int)code}" : string.Empty;
        AppLog.Error($"Failed to load the map tile z{key.Z}/{key.X}/{key.Y}: {exception.GetType().Name}{status}.");
    }

    private static string? PrepareCacheDirectory(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            return directory;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            AppLog.Error($"Failed to initialize tile cache directory '{directory}'. Continuing without persistent cache.", ex);
            return null;
        }
    }
}
