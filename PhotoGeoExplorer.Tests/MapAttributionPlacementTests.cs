using System;
using System.Linq;
using Mapsui;
using Mapsui.Widgets.ButtonWidgets;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.MapsuiAdapter;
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

    // 自前の描画と、現行の Mapsui のウィジェットが、同じ位置に項目を置くことを、すべての背景で確かめる
    [Theory]
    [MemberData(nameof(AllBackgrounds))]
    public void PlacementMatchesTheMapsuiWidgets(int type)
    {
        var sourceType = (MapTileSourceType)type;
        var descriptor = MapBackgroundCatalog.Get(sourceType);
        var (width, height) = MapAttributionPresenter.GetRequiredSize(descriptor);
        width = Math.Max(width, 400);
        using var map = new Map();
        map.Navigator.SetSize(width, height);
        new MapAttributionPresenter().Attach(map, sourceType);
        using var stream = MapsuiMapImageRenderer.RenderPng(map, [.. map.Layers], map.Navigator.Viewport, 1f);

        var drawn = map.GetWidgetsOfMapAndLayers()
            .OfType<HyperlinkWidget>()
            .Where(widget => widget.Envelope is not null && !string.IsNullOrEmpty(widget.Text))
            .ToArray();

        foreach (var placement in MapAttributionLayout.PlaceLinks(descriptor))
        {
            var (left, top, right, bottom) = MapAttributionLayout.GetLinkRect(placement, width, height);
            var widget = drawn.Single(w => w.Text == descriptor.AttributionLinks[placement.LinkIndex].Text);
            var box = widget.Envelope!;
            Assert.Equal(left, box.MinX, 1.0);
            Assert.Equal(right, box.MaxX, 1.0);
            Assert.Equal(bottom, box.MaxY, 1.0);
            Assert.Equal(top, box.MinY, 1.0);
        }
    }
}
