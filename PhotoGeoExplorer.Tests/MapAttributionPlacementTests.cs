using System.Linq;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapAttributionPlacementTests
{
    public static TheoryData<int> AllBackgrounds => [.. MapBackgroundCatalog.All.Select(descriptor => (int)descriptor.Type)];

    // 文言の長さに比例する幅（余白込み）。実際のフォントに依存しない
    private static double FixedWidth(string text) => (text.Length * 6) + (2 * MapAttributionLayout.HorizontalPadding);

    [Fact]
    public void ASingleRowIsPlacedFromTheRightWithTheLastLinkNearestTheCorner()
    {
        var descriptor = MapBackgroundCatalog.Get(MapTileSourceType.OpenFreeMapVector);

        var placements = MapAttributionLayout.PlaceLinks(descriptor, FixedWidth);

        Assert.Equal(descriptor.AttributionLinks.Count, placements.Count);
        Assert.Equal(descriptor.AttributionLinks.Count - 1, placements[0].LinkIndex);
        Assert.Equal(MapAttributionLayout.OuterMargin, placements[0].RightOffset);
        for (var i = 1; i < placements.Count; i++)
        {
            Assert.Equal(placements[i - 1].RightOffset + placements[i - 1].Width, placements[i].RightOffset, 1e-9);
            Assert.Equal(MapAttributionLayout.OuterMargin, placements[i].BottomOffset);
            Assert.Equal(placements[i - 1].LinkIndex - 1, placements[i].LinkIndex);
        }
    }

    [Fact]
    public void RowsAreStackedUpwardFromTheBottomAndEachRowRestartsAtTheRightEdge()
    {
        var descriptor = MapBackgroundCatalog.Get(MapTileSourceType.GsiPhoto);

        var placements = MapAttributionLayout.PlaceLinks(descriptor, FixedWidth);

        Assert.True(descriptor.AttributionLinks.Count > 1);
        Assert.All(placements, placement => Assert.Equal(MapAttributionLayout.OuterMargin, placement.RightOffset));
        Assert.Equal(
            Enumerable.Range(0, placements.Count).Select(row => MapAttributionLayout.OuterMargin + (row * MapAttributionLayout.StackedLineHeight)),
            placements.Select(placement => placement.BottomOffset));
    }

    [Fact]
    public void LinkRectIsMeasuredFromTheBottomRightCorner()
    {
        var placement = new MapAttributionPlacement(0, Width: 50, RightOffset: 4, BottomOffset: 21);

        var (left, top, right, bottom) = MapAttributionLayout.GetLinkRect(placement, 300, 200);

        Assert.Equal(296, right);
        Assert.Equal(246, left);
        Assert.Equal(179, bottom);
        Assert.Equal(179 - MapAttributionLayout.LinkHeight, top, 1e-9);
    }

    [Fact]
    public void LogoRectIsTheOfficialSizeInTheBottomLeftCorner()
    {
        var (left, top, right, bottom) = MapAttributionLayout.GetLogoRect(200);

        Assert.Equal(MapAttributionLayout.LogoMargin, left);
        Assert.Equal(MapAttributionLayout.LogoMargin + MapAttributionLayout.LogoWidth, right);
        Assert.Equal(200 - MapAttributionLayout.LogoMargin, bottom);
        Assert.Equal(MapAttributionLayout.LogoHeight, bottom - top, 1e-9);
    }

    // 示した最小の大きさで、文言とロゴが画像の中に収まり、互いに重ならないことを、すべての背景で確かめる
    [Theory]
    [MemberData(nameof(AllBackgrounds))]
    public void AttributionFitsTheRequiredSizeWithoutOverlap(int type)
        => AssertFitsWithoutOverlap(MapBackgroundCatalog.Get((MapTileSourceType)type));

    [Theory]
    [MemberData(nameof(AllBackgrounds))]
    public void AttributionWithAreaBoundariesFitsTheRequiredSizeWithoutOverlap(int type)
        => AssertFitsWithoutOverlap(MapBackgroundCatalog.Get((MapTileSourceType)type).WithAreaBoundaries());

    private static void AssertFitsWithoutOverlap(MapBackgroundDescriptor descriptor)
    {
        var (width, height) = MapAttributionLayout.GetRequiredSize(descriptor);

        var boxes = MapAttributionLayout.PlaceLinks(descriptor)
            .Select(placement => MapAttributionLayout.GetLinkRect(placement, width, height))
            .ToList();

        Assert.Equal(descriptor.AttributionLinks.Count, boxes.Count);
        if (descriptor.ShowsMapboxLogo)
        {
            boxes.Add(MapAttributionLayout.GetLogoRect(height));
        }

        Assert.All(boxes, box =>
        {
            Assert.True(box.Left >= 0 && box.Right <= width, $"x: {box.Left}-{box.Right} / {width}");
            Assert.True(box.Top >= 0 && box.Bottom <= height, $"y: {box.Top}-{box.Bottom} / {height}");
        });
        for (var first = 0; first < boxes.Count; first++)
        {
            for (var second = first + 1; second < boxes.Count; second++)
            {
                var a = boxes[first];
                var b = boxes[second];
                Assert.False(
                    a.Left < b.Right - 1e-6 && b.Left < a.Right - 1e-6 && a.Top < b.Bottom - 1e-6 && b.Top < a.Bottom - 1e-6,
                    $"{a} / {b}");
            }
        }
    }

    // 合成の背景は、航空写真の出典の行の下に、道路データの出典の行を置く
    [Theory]
    [InlineData(MapTileSourceType.EsriWorldImageryRoads)]
    [InlineData(MapTileSourceType.MapboxSatelliteRoads)]
    internal void CompositeBackgroundShowsImageryAndRoadCreditsOnSeparateRows(MapTileSourceType sourceType)
    {
        var descriptor = MapBackgroundCatalog.Get(sourceType);

        var bottoms = MapAttributionLayout.PlaceLinks(descriptor)
            .OrderBy(placement => placement.LinkIndex)
            .Select(placement => placement.BottomOffset)
            .ToArray();

        var imageryCount = descriptor.AttributionRows[0];
        var imagery = Assert.Single(bottoms.Take(imageryCount).Distinct());
        var roads = Assert.Single(bottoms.Skip(imageryCount).Distinct());
        Assert.True(imagery > roads);
    }
}
