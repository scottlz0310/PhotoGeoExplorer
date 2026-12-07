using System;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.MapsuiAdapter;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapEnginesTests
{
    // 未設定・mapsui 以外の値は自前のエンジン（既定）。mapsui（大小無視）だけが撤去前の Mapsui
    [Theory]
    [InlineData(null, typeof(SkiaMapEngine))]
    [InlineData("", typeof(SkiaMapEngine))]
    [InlineData("skia", typeof(SkiaMapEngine))]
    [InlineData("other", typeof(SkiaMapEngine))]
    [InlineData("mapsui", typeof(MapsuiMapEngine))]
    [InlineData("MAPSUI", typeof(MapsuiMapEngine))]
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
