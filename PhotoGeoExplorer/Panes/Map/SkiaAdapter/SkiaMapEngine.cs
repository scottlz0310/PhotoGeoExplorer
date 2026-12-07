using System;
using PhotoGeoExplorer.Models;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// 自前（Skia）の描画エンジン（#389）。開発用の環境変数で選んだときだけ使う（<see cref="MapEngines"/>）。
/// </summary>
internal sealed class SkiaMapEngine : IMapEngine
{
    public IMapSurface CreateSurface() => new SkiaMapSurface();

    public IMapBackground CreateBackground(MapBackgroundRequest background, string tileCacheRootDirectory)
    {
        ArgumentNullException.ThrowIfNull(background);

        return MapBackgroundCatalog.Get(background.SourceType).Kind switch
        {
            MapBackgroundKind.Vector => SkiaVectorBackgroundFactory.CreateVector(background, tileCacheRootDirectory),
            MapBackgroundKind.Composite => SkiaVectorBackgroundFactory.CreateComposite(background, tileCacheRootDirectory),
            _ => SkiaRasterBackgroundFactory.Create(background, tileCacheRootDirectory)
        };
    }

    public IMapImageExporter CreateImageExporter(string tileCacheRootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tileCacheRootDirectory);

        return new SkiaMapImageExporter(request => CreateBackground(request with { ForExport = true }, tileCacheRootDirectory));
    }

    public IMapView CreateView() => new SkiaMapView();
}
