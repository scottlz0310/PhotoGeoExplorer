using System;
using System.Linq;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class RasterTileSourcesTests
{
    public static TheoryData<int> RasterTypes
        => [.. MapBackgroundCatalog.All.Where(d => d.Kind == MapBackgroundKind.Raster).Select(d => (int)d.Type)];

    public static TheoryData<int> NonRasterTypes
        => [.. MapBackgroundCatalog.All.Where(d => d.Kind != MapBackgroundKind.Raster).Select(d => (int)d.Type)];

    // 背景の一覧（単一情報源）にあるラスタの背景は、すべて配信元を持つ
    [Theory]
    [MemberData(nameof(RasterTypes))]
    public void EveryRasterBackgroundHasASource(int type)
    {
        var source = RasterTileSources.Get((MapTileSourceType)type, "token");

        Assert.Contains("{z}", source.UrlTemplate, StringComparison.Ordinal);
        Assert.StartsWith("https://", source.UrlTemplate, StringComparison.Ordinal);
        Assert.InRange(source.MaxZoom, source.MinZoom, 19);
        Assert.True(source.RateLimit.MaxConcurrentRequests >= 1);
    }

    [Theory]
    [MemberData(nameof(NonRasterTypes))]
    public void RejectsABackgroundThatIsNotRaster(int type)
        => Assert.Throws<ArgumentException>(() => RasterTileSources.Get((MapTileSourceType)type, "token"));

    [Theory]
    [InlineData(MapTileSourceType.OpenStreetMap, 1)]
    [InlineData(MapTileSourceType.EsriWorldImagery, 2)]
    [InlineData(MapTileSourceType.GsiStandard, 4)]
    [InlineData(MapTileSourceType.GsiPhoto, 4)]
    internal void KeepsTheConcurrencyWithinTheProvidersLimit(MapTileSourceType type, int expected)
        => Assert.Equal(expected, RasterTileSources.Get(type, null).RateLimit.MaxConcurrentRequests);

    [Fact]
    public void BuildsTheMapboxUrlFromTheTokenWithoutKeepingItInTheTemplateConstant()
    {
        var source = RasterTileSources.Get(MapTileSourceType.MapboxSatellite, "pk.a b/c");

        Assert.DoesNotContain("pk.", RasterTileSources.MapboxSatelliteUrlTemplate, StringComparison.Ordinal);
        Assert.Equal(
            "https://api.mapbox.com/v4/mapbox.satellite/3/4/5.jpg90?access_token=pk.a%20b%2Fc",
            source.BuildTileUri(3, 4, 5).AbsoluteUri);
        Assert.DoesNotContain("pk.", source.Name, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void RequiresATokenForMapbox(string? token)
        => Assert.ThrowsAny<ArgumentException>(() => RasterTileSources.Get(MapTileSourceType.MapboxSatellite, token));

    [Fact]
    public void ProvidesTheGsiPhotoOnlyFromZoomTwo()
    {
        var source = RasterTileSources.Get(MapTileSourceType.GsiPhoto, null);

        Assert.False(source.SupportsZoom(1));
        Assert.True(source.SupportsZoom(2));
        Assert.True(source.SupportsZoom(18));
        Assert.False(source.SupportsZoom(19));
    }
}
