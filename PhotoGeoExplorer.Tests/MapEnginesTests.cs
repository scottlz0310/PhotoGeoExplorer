using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.MapsuiAdapter;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapEnginesTests
{
    // 既定のエンジンは Mapsui。サービスが作る表示面は、View が受け付ける型（MapsuiMapSurface）になる
    [Fact]
    public void DefaultEngineCreatesMapsuiSurface()
    {
        Assert.IsType<MapsuiMapEngine>(MapEngines.Current);

        using var surface = MapEngines.Current.CreateSurface();

        Assert.IsType<MapsuiMapSurface>(surface);
    }
}
