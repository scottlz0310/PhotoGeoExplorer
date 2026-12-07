using System;
using System.Globalization;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapAttributionHitTesterTests
{
    private static readonly MapViewState View = new(true, 0, 0, 10, 400, 300);

    private static (double X, double Y) CenterOf(MapBackgroundDescriptor descriptor, int linkIndex)
    {
        foreach (var placement in MapAttributionLayout.PlaceLinks(descriptor))
        {
            if (placement.LinkIndex == linkIndex)
            {
                var (left, top, right, bottom) = MapAttributionLayout.GetLinkRect(placement, View.WidthDip, View.HeightDip);
                return ((left + right) / 2, (top + bottom) / 2);
            }
        }

        throw new InvalidOperationException("The link is not placed.");
    }

    [Theory]
    [InlineData(MapTileSourceType.OpenStreetMap)]
    [InlineData(MapTileSourceType.OpenFreeMapVector)]
    [InlineData(MapTileSourceType.GsiPhoto)]
    internal void EveryItemOpensItsOwnUrl(MapTileSourceType sourceType)
    {
        var descriptor = MapBackgroundCatalog.Get(sourceType);

        for (var index = 0; index < descriptor.AttributionLinks.Count; index++)
        {
            var (x, y) = CenterOf(descriptor, index);

            Assert.Equal(descriptor.AttributionLinks[index].Url, MapAttributionHitTester.FindUrl(descriptor, View, x, y));
        }
    }

    [Fact]
    public void TheMapboxFeedbackLinkCarriesTheCenterAndTheScale()
    {
        var descriptor = MapBackgroundCatalog.Get(MapTileSourceType.MapboxSatellite);
        var index = Array.FindIndex([.. descriptor.AttributionLinks], link => link.TracksViewport);
        var view = View with { CenterX = WebMercator.FromLongitude(139.5), CenterY = WebMercator.FromLatitude(35.5), Resolution = 38.2185 };
        var placement = Array.Find([.. MapAttributionLayout.PlaceLinks(descriptor)], p => p.LinkIndex == index);
        var (left, top, right, bottom) = MapAttributionLayout.GetLinkRect(placement, view.WidthDip, view.HeightDip);

        var url = MapAttributionHitTester.FindUrl(descriptor, view, (left + right) / 2, (top + bottom) / 2);

        Assert.NotNull(url);
        Assert.StartsWith(MapAttribution.MapboxFeedbackUrl + "#/", url, StringComparison.Ordinal);
        Assert.Contains(139.5.ToString("0.#####", CultureInfo.InvariantCulture), url, StringComparison.Ordinal);
        Assert.Contains(35.5.ToString("0.#####", CultureInfo.InvariantCulture), url, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(5, 5)]       // 左上
    [InlineData(200, 150)]   // 中央
    [InlineData(5, 295)]     // 左下（ロゴの位置。ロゴは押せない）
    [InlineData(399, 1)]     // 右上
    public void ElsewhereOnTheMapOpensNothing(double x, double y)
    {
        var descriptor = MapBackgroundCatalog.Get(MapTileSourceType.MapboxSatellite);

        Assert.Null(MapAttributionHitTester.FindUrl(descriptor, View, x, y));
    }

    [Fact]
    public void NothingIsHitBeforeTheSizeIsKnown()
    {
        var descriptor = MapBackgroundCatalog.Get(MapTileSourceType.OpenStreetMap);
        var (x, y) = CenterOf(descriptor, 0);

        Assert.Null(MapAttributionHitTester.FindUrl(descriptor, View with { HasSize = false }, x, y));
    }
}
