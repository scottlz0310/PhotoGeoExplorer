using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public class AreaBoundaryQueryTests
{
    private static MapViewState View(double zoom, double centerX = 0, double width = 800)
        => new(true, centerX, 0, WebMercator.ResolutionFromLogicalZoom(zoom), width, 600);

    [Theory]
    [InlineData(13.99, false)]
    [InlineData(14, true)]
    [InlineData(19, true)]
    public void BoundariesAreShownFromTheMinimumZoom(double zoom, bool expected)
        => Assert.Equal(expected, AreaBoundaryQuery.IsVisibleAt(View(zoom)));

    [Fact]
    public void NothingIsShownBeforeTheViewHasASize()
        => Assert.False(AreaBoundaryQuery.IsVisibleAt(View(15) with { HasSize = false }));

    [Theory]
    // 半画面（400 px）までの移動は、取得済みの範囲に収まる
    [InlineData(15, 0, 800, true)]
    [InlineData(15, 399, 800, true)]
    [InlineData(15, 401, 800, false)]
    // 同じ整数の段階の中の拡大は取り直さない。段階が変わると、線の細かさを変えるために取り直す
    [InlineData(15.9, 0, 800, true)]
    [InlineData(16, 0, 800, false)]
    [InlineData(14.9, 0, 800, false)]
    // 表示面が 2 倍より広くなった
    [InlineData(15, 0, 1700, false)]
    public void AQueryCoversNearbyViewsOfTheSameLevel(double zoom, double movedPixels, double width, bool expected)
    {
        var query = AreaBoundaryQuery.For(View(15));

        Assert.Equal(expected, query.Covers(View(zoom, movedPixels * WebMercator.ResolutionFromLogicalZoom(15), width)));
    }
}
