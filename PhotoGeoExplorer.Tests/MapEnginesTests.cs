using System;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.MapsuiAdapter;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapEnginesTests
{
    // 未設定・skia 以外の値は Mapsui（既定）。skia（大小無視）だけが自前のエンジン
    [Theory]
    [InlineData(null, typeof(MapsuiMapEngine))]
    [InlineData("", typeof(MapsuiMapEngine))]
    [InlineData("mapsui", typeof(MapsuiMapEngine))]
    [InlineData("other", typeof(MapsuiMapEngine))]
    [InlineData("skia", typeof(SkiaMapEngine))]
    [InlineData("SKIA", typeof(SkiaMapEngine))]
    public void ResolvePicksTheEngineFromTheEnvironmentVariable(string? value, Type expected)
    {
        var engine = MapEngines.Resolve(name => name == MapEngines.EngineVariable ? value : null);

        Assert.IsType(expected, engine);
    }

    [Fact]
    public void EachEngineCreatesItsOwnSurfaceType()
    {
        using var mapsui = new MapsuiMapEngine().CreateSurface();
        using var skia = new SkiaMapEngine().CreateSurface();

        Assert.IsType<MapsuiMapSurface>(mapsui);
        Assert.IsType<SkiaMapSurface>(skia);
    }
}
