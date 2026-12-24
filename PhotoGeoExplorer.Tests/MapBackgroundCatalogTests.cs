using System;
using System.Linq;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapBackgroundCatalogTests
{
    [Fact]
    public void EveryMapTileSourceTypeIsDefinedOnceInSettingsOrder()
    {
        var expected = Enum.GetValues<MapTileSourceType>().OrderBy(type => (int)type).ToArray();

        Assert.Equal(expected, MapBackgroundCatalog.All.Select(descriptor => descriptor.Type));
    }

    [Fact]
    public void ListOrderMatchesTheSavedSettingValues()
    {
        for (var index = 0; index < MapBackgroundCatalog.All.Count; index++)
        {
            Assert.Equal(index, (int)MapBackgroundCatalog.All[index].Type);
        }
    }

    [Theory]
    [InlineData(MapTileSourceType.OpenStreetMap, MapBackgroundKind.Raster, false, false)]
    [InlineData(MapTileSourceType.EsriWorldImagery, MapBackgroundKind.Raster, false, false)]
    [InlineData(MapTileSourceType.MapboxSatellite, MapBackgroundKind.Raster, true, true)]
    [InlineData(MapTileSourceType.OpenFreeMapVector, MapBackgroundKind.Vector, false, false)]
    [InlineData(MapTileSourceType.OpenFreeMapRoadNames, MapBackgroundKind.Vector, false, false)]
    [InlineData(MapTileSourceType.EsriWorldImageryRoads, MapBackgroundKind.Composite, false, false)]
    [InlineData(MapTileSourceType.MapboxSatelliteRoads, MapBackgroundKind.Composite, true, true)]
    internal void DescriptorHoldsKindAndMapboxRequirements(
        MapTileSourceType type,
        MapBackgroundKind kind,
        bool requiresToken,
        bool showsLogo)
    {
        var descriptor = MapBackgroundCatalog.Get(type);

        Assert.Equal(kind, descriptor.Kind);
        Assert.Equal(requiresToken, descriptor.RequiresMapboxAccessToken);
        Assert.Equal(showsLogo, descriptor.ShowsMapboxLogo);
    }

    [Theory]
    [InlineData(MapTileSourceType.OpenStreetMap, "© OpenStreetMap contributors")]
    [InlineData(MapTileSourceType.EsriWorldImagery, "Source: Esri, Vantor, Earthstar Geographics, and the GIS User Community")]
    [InlineData(MapTileSourceType.MapboxSatellite, "© Mapbox|© OpenStreetMap|Improve this map")]
    [InlineData(MapTileSourceType.OpenFreeMapVector, "OpenFreeMap|© OpenMapTiles|Data from OpenStreetMap")]
    [InlineData(MapTileSourceType.OpenFreeMapRoadNames, "OpenFreeMap|© OpenMapTiles|Data from OpenStreetMap")]
    [InlineData(MapTileSourceType.EsriWorldImageryRoads, "Source: Esri, Vantor, Earthstar Geographics, and the GIS User Community|OpenFreeMap|© OpenMapTiles|Data from OpenStreetMap")]
    [InlineData(MapTileSourceType.MapboxSatelliteRoads, "© Mapbox|© OpenStreetMap|Improve this map|OpenFreeMap|© OpenMapTiles|Data from OpenStreetMap")]
    internal void AttributionLinksKeepTheRequiredWording(MapTileSourceType type, string expectedTexts)
    {
        ArgumentNullException.ThrowIfNull(expectedTexts);
        var texts = MapBackgroundCatalog.Get(type).AttributionLinks.Select(link => link.Text);

        Assert.Equal(expectedTexts.Split('|'), texts);
    }

    [Fact]
    public void OnlyTheMapboxFeedbackLinkTracksTheViewport()
    {
        var tracking = MapBackgroundCatalog.All
            .SelectMany(descriptor => descriptor.AttributionLinks.Select(link => (descriptor.Type, link)))
            .Where(entry => entry.link.TracksViewport)
            .ToArray();

        Assert.Equal(
            [MapTileSourceType.MapboxSatellite, MapTileSourceType.MapboxSatelliteRoads],
            tracking.Select(entry => entry.Type));
        Assert.All(tracking, entry => Assert.Equal(MapAttribution.MapboxFeedbackUrl, entry.link.Url));
    }

    [Theory]
    [InlineData(MapTileSourceType.OpenStreetMap, new[] { 1 })]
    [InlineData(MapTileSourceType.MapboxSatellite, new[] { 3 })]
    [InlineData(MapTileSourceType.GsiPale, new[] { 1, 1 })]
    [InlineData(MapTileSourceType.GsiPhoto, new[] { 1, 1, 1, 1, 1 })]
    [InlineData(MapTileSourceType.EsriWorldImageryRoads, new[] { 1, 3 })]
    [InlineData(MapTileSourceType.MapboxSatelliteRoads, new[] { 3, 3 })]
    internal void AttributionRowsSeparateTheImageryAndRoadCredits(MapTileSourceType type, int[] expected)
    {
        var descriptor = MapBackgroundCatalog.Get(type);

        Assert.Equal(expected, descriptor.AttributionRows);
        Assert.Equal(descriptor.AttributionLinks.Count, descriptor.AttributionRows.Sum());
        var links = MapAttributionLayout.OuterMargin + (expected.Length * MapAttributionLayout.StackedLineHeight);
        var logo = descriptor.ShowsMapboxLogo
            ? MapAttributionLayout.LogoHeight + (2 * MapAttributionLayout.LogoMargin)
            : 0;
        Assert.Equal(Math.Max(links, logo), MapAttributionLayout.GetReservedHeight(descriptor));
    }

    [Theory]
    [InlineData(MapTileSourceType.OpenStreetMap, new[] { 1, 1, 1 })]
    [InlineData(MapTileSourceType.GsiPale, new[] { 1, 1, 1, 1 })]
    [InlineData(MapTileSourceType.MapboxSatelliteRoads, new[] { 1, 1, 3, 3 })]
    internal void AreaBoundariesAddTheirCreditsAboveTheBackgroundCredits(MapTileSourceType type, int[] expectedRows)
    {
        var background = MapBackgroundCatalog.Get(type);

        var descriptor = background.WithAreaBoundaries();

        Assert.Equal(expectedRows, descriptor.AttributionRows);
        Assert.Equal([.. MapAttribution.AreaBoundaryLinks, .. background.AttributionLinks], descriptor.AttributionLinks);
        Assert.Contains("e-Stat", descriptor.AttributionLinks[0].Text, StringComparison.Ordinal);
        // 重ねて呼んでも、出典は増えない
        Assert.Same(descriptor, descriptor.WithAreaBoundaries());
    }

    [Theory]
    [InlineData(MapTileSourceType.EsriWorldImageryRoads, MapTileSourceType.EsriWorldImagery)]
    [InlineData(MapTileSourceType.MapboxSatelliteRoads, MapTileSourceType.MapboxSatellite)]
    internal void CompositeBackgroundsShareTheRequirementsOfTheirImagery(MapTileSourceType type, MapTileSourceType imagery)
    {
        var descriptor = MapBackgroundCatalog.Get(type);
        var raster = MapBackgroundCatalog.Get(imagery);

        Assert.Equal(imagery, descriptor.ImagerySource);
        Assert.Equal(MapBackgroundKind.Raster, raster.Kind);
        Assert.Equal(raster.RequiresMapboxAccessToken, descriptor.RequiresMapboxAccessToken);
        Assert.Equal(raster.ShowsMapboxLogo, descriptor.ShowsMapboxLogo);
        Assert.All(MapBackgroundCatalog.All.Where(item => item.Kind != MapBackgroundKind.Composite), item => Assert.Null(item.ImagerySource));
    }

    [Fact]
    public void OnlyTheRoadNamePriorityBackgroundChangesTheOpenFreeMapStyle()
    {
        var priority = MapBackgroundCatalog.All.Where(descriptor => descriptor.RoadNamePriority).ToArray();

        var only = Assert.Single(priority);
        Assert.Equal(MapTileSourceType.OpenFreeMapRoadNames, only.Type);
        Assert.Equal(MapBackgroundKind.Vector, only.Kind);
    }

    [Fact]
    public void AttributionLinkCountsFitTheAttributionWidgets()
    {
        Assert.All(
            MapBackgroundCatalog.All,
            descriptor => Assert.InRange(descriptor.AttributionLinks.Count, 1, MapAttribution.MaxLinkCount));
    }

    [Fact]
    public void DefaultIsTheRoadNamePriorityVectorAndNeedsNoToken()
    {
        Assert.Equal(AppSettings.DefaultMapTileSource, MapBackgroundCatalog.Default.Type);
        Assert.Equal(MapTileSourceType.OpenFreeMapRoadNames, MapBackgroundCatalog.Default.Type);
        Assert.False(MapBackgroundCatalog.Default.RequiresMapboxAccessToken);
    }

    [Theory]
    [InlineData(MapTileSourceType.GsiStandard, false, MapTileSourceType.OpenFreeMapRoadNames)]
    [InlineData(MapTileSourceType.GsiPale, false, MapTileSourceType.OpenFreeMapRoadNames)]
    [InlineData(MapTileSourceType.GsiPhoto, false, MapTileSourceType.OpenFreeMapRoadNames)]
    [InlineData(MapTileSourceType.GsiVector, false, MapTileSourceType.OpenFreeMapRoadNames)]
    [InlineData(MapTileSourceType.GsiVector, true, MapTileSourceType.GsiVector)]
    [InlineData(MapTileSourceType.OpenFreeMapVector, false, MapTileSourceType.OpenFreeMapVector)]
    [InlineData(MapTileSourceType.OpenFreeMapRoadNames, false, MapTileSourceType.OpenFreeMapRoadNames)]
    internal void ResolveSourceHonorsTheJapanMapSetting(
        MapTileSourceType source,
        bool enabled,
        MapTileSourceType expected)
    {
        Assert.Equal(expected, MapBackgroundCatalog.ResolveSource(source, enabled));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(99)]
    internal void GetRejectsUndefinedValues(int value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MapBackgroundCatalog.Get((MapTileSourceType)value));
    }

    [Theory]
    [InlineData(MapTileSourceType.OpenStreetMap, false, false, true, true)]
    [InlineData(MapTileSourceType.MapboxSatellite, false, false, true, false)]
    [InlineData(MapTileSourceType.MapboxSatellite, false, true, true, true)]
    [InlineData(MapTileSourceType.GsiStandard, false, false, false, true)]
    [InlineData(MapTileSourceType.GsiVector, true, false, true, true)]
    internal void ListedAndUsableBackgroundsFollowTheSettings(
        MapTileSourceType type, bool japanMapSourcesEnabled, bool hasToken, bool listed, bool usable)
    {
        var descriptor = MapBackgroundCatalog.Get(type);

        Assert.Equal(listed, MapBackgroundCatalog.IsListed(descriptor, japanMapSourcesEnabled));
        Assert.Equal(usable, MapBackgroundCatalog.IsUsable(descriptor, hasToken));
    }
}
