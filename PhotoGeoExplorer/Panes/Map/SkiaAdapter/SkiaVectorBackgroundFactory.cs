using System;
using System.Linq;
using PhotoGeoExplorer.Models;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// ベクターの背景（<see cref="SkiaVectorBackground"/>）と、航空写真へ道路を重ねる合成の背景（<see cref="SkiaCompositeBackground"/>）を、
/// 背景の生成要求から作る。描画器とタイルのキャッシュは、もう一方の描画エンジンと同じもの（<see cref="VectorTileRendererFactory"/>）を使う。
/// </summary>
internal static class SkiaVectorBackgroundFactory
{
    /// <param name="request">背景の生成要求。ベクターの背景であること</param>
    /// <param name="tileCacheRootDirectory">タイルのキャッシュのルート</param>
    /// <exception cref="ArgumentException">UI スレッドへ渡す関数が無いとき</exception>
    internal static SkiaVectorBackground CreateVector(MapBackgroundRequest request, string tileCacheRootDirectory)
    {
        ArgumentNullException.ThrowIfNull(request);

        var tryPostToUi = request.TryPostToUi
            ?? throw new ArgumentException("TryPostToUi is required for the vector background.", nameof(request));
        var renderer = VectorTileRendererFactory.Create(request, tileCacheRootDirectory);
        var descriptor = MapBackgroundCatalog.Get(request.SourceType);
        return new SkiaVectorBackground(
            renderer,
            tryPostToUi,
            request.SourceType,
            AttributionTextOf(descriptor),
            opaque: descriptor.Kind != MapBackgroundKind.Composite,
            prefetcher: renderer);
    }

    /// <param name="request">背景の生成要求。合成の背景であること</param>
    /// <param name="tileCacheRootDirectory">タイルのキャッシュのルート</param>
    /// <exception cref="InvalidOperationException">合成の下に敷く航空写真が決まっていないとき</exception>
    internal static SkiaCompositeBackground CreateComposite(MapBackgroundRequest request, string tileCacheRootDirectory)
    {
        ArgumentNullException.ThrowIfNull(request);

        var descriptor = MapBackgroundCatalog.Get(request.SourceType);
        var imagerySource = descriptor.ImagerySource
            ?? throw new InvalidOperationException($"The composite background has no imagery source: {descriptor.Type}.");
        var overlay = CreateVector(request, tileCacheRootDirectory);
        try
        {
            var imagery = SkiaRasterBackgroundFactory.Create(request with { SourceType = imagerySource }, tileCacheRootDirectory);
            return new SkiaCompositeBackground(imagery, overlay, request.SourceType, AttributionTextOf(descriptor));
        }
        catch
        {
            overlay.Dispose();
            throw;
        }
    }

    private static string AttributionTextOf(MapBackgroundDescriptor descriptor)
        => string.Join(' ', descriptor.AttributionLinks.Select(link => link.Text));
}
