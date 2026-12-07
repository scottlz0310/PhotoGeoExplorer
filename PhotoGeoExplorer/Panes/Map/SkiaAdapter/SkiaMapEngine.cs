using System;
using System.Linq;
using PhotoGeoExplorer.Models;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// 自前（Skia）の描画エンジン（#389）。開発用の環境変数で選んだときだけ使う（<see cref="MapEngines"/>）。
/// </summary>
/// <remarks>
/// 背景はまだ仮の描画（<see cref="SkiaPlaceholderBackground"/>）で、種類によらず同じものを返す。ラスタ・ベクター・合成の背景は後続の PR で足す。
/// </remarks>
internal sealed class SkiaMapEngine : IMapEngine
{
    public IMapSurface CreateSurface() => new SkiaMapSurface();

    public IMapBackground CreateBackground(MapBackgroundRequest background, string tileCacheRootDirectory)
    {
        ArgumentNullException.ThrowIfNull(background);

        var descriptor = MapBackgroundCatalog.Get(background.SourceType);
        return new SkiaPlaceholderBackground(
            background.SourceType,
            string.Join(' ', descriptor.AttributionLinks.Select(link => link.Text)));
    }

    public IMapView CreateView() => new SkiaMapView();
}
