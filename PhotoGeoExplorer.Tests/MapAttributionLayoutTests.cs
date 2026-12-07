using System.Linq;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using Xunit;

namespace PhotoGeoExplorer.Tests;

/// <summary>
/// 地図に重ねる案内カードが避ける高さが、実際に描かれる帰属表示を覆うことを保つ（#395）
/// </summary>
public sealed class MapAttributionLayoutTests
{
    [Theory]
    [InlineData(MapTileSourceType.OpenStreetMap, 21)]
    [InlineData(MapTileSourceType.MapboxSatellite, 35)]
    [InlineData(MapTileSourceType.OpenFreeMapVector, 21)]
    [InlineData(MapTileSourceType.GsiStandard, 21)]
    [InlineData(MapTileSourceType.GsiPale, 38)]
    [InlineData(MapTileSourceType.GsiPhoto, 89)]
    internal void ReservedHeightFollowsTheNumberOfStackedLines(MapTileSourceType sourceType, double expected)
    {
        Assert.Equal(expected, MapAttributionLayout.GetReservedHeight(MapBackgroundCatalog.Get(sourceType)));
    }

    [Theory]
    [MemberData(nameof(AllBackgrounds))]
    public void PlacedAttributionStaysWithinTheReservedHeight(int type)
    {
        const int height = 600;
        var descriptor = MapBackgroundCatalog.Get((MapTileSourceType)type);

        var top = MapAttributionLayout.PlaceLinks(descriptor)
            .Min(placement => MapAttributionLayout.GetLinkRect(placement, 800, height).Top);

        Assert.InRange(height - top, 0, MapAttributionLayout.GetReservedHeight(descriptor));
    }

    public static TheoryData<int> AllBackgrounds => [.. MapBackgroundCatalog.All.Select(descriptor => (int)descriptor.Type)];
}
