using PhotoGeoExplorer.Models;

namespace PhotoGeoExplorer.Panes.Map.MapsuiAdapter;

/// <summary>
/// Mapsui の描画エンジン。表示面・背景の生成は <see cref="MapsuiMapFactory"/> へ委譲する。
/// </summary>
internal sealed class MapsuiMapEngine : IMapEngine
{
    public IMapSurface CreateSurface() => MapsuiMapFactory.CreateSurface();

    public IMapBackground CreateBackground(MapBackgroundRequest background, string tileCacheRootDirectory)
        => MapsuiMapFactory.CreateBackground(background, tileCacheRootDirectory);

    public IMapImageExporter CreateImageExporter(string tileCacheRootDirectory)
        => new MapsuiMapImageExporter(tileCacheRootDirectory);

    public IMapView CreateView() => new MapsuiMapView();
}
