using System.Collections.Generic;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MarkerHitTesterTests
{
    // 中心が (0, 0)、1 論理ピクセル = 1 m の 200×200 の視点。位置 (0°, 0°) は表示面の中央 (100, 100)
    private static readonly MapViewState View = new(true, 0, 0, 1, 200, 200);

    private static readonly GeoPoint Center = new(0, 0);

    private static GeoPoint AtOffset(double dxMeters, double dyMetersNorth)
        => new(WebMercator.ToLatitude(dyMetersNorth), WebMercator.ToLongitude(dxMeters));

    [Theory]
    [InlineData(100, 100, true)]   // ピンの下辺の中央（位置そのもの）
    [InlineData(100, 70, true)]    // ピンの上寄り
    [InlineData(100, 66, true)]    // 上端（100-32）の余白の内側
    [InlineData(100, 60, false)]   // 上端の余白の外
    [InlineData(100, 105, false)]  // 位置より下は余白を超える
    [InlineData(100, 103, true)]   // 位置より下でも余白の内側
    [InlineData(119, 90, true)]    // 右端（16）の余白の内側
    [InlineData(125, 90, false)]   // 右へ外れる
    public void PinHitAreaIsTheImageAboveThePosition(double x, double y, bool expected)
    {
        var index = MarkerHitTester.FindTopmost(View, [new MarkerHitTarget(Center, IsPin: true)], x, y);

        Assert.Equal(expected ? 0 : -1, index);
    }

    [Theory]
    [InlineData(100, 100, true)]   // 中心
    [InlineData(100, 84, true)]    // 半径 12.8 + 余白 4 = 16.8 の内側（16 離れる）
    [InlineData(100, 82, false)]   // 18 離れる
    [InlineData(116, 108, false)]  // 斜めは円の外（距離 17.9）
    public void FallbackHitAreaIsACircleAroundThePosition(double x, double y, bool expected)
    {
        var index = MarkerHitTester.FindTopmost(View, [new MarkerHitTarget(Center, IsPin: false)], x, y);

        Assert.Equal(expected ? 0 : -1, index);
    }

    [Fact]
    public void TheLaterMarkerWinsWhereTheyOverlap()
    {
        var targets = new List<MarkerHitTarget>
        {
            new(Center, IsPin: true),
            new(Center, IsPin: true),
        };

        Assert.Equal(1, MarkerHitTester.FindTopmost(View, targets, 100, 90));
    }

    [Fact]
    public void ASeparateMarkerIsFoundByItsOwnPosition()
    {
        var targets = new List<MarkerHitTarget>
        {
            new(AtOffset(-50, 0), IsPin: true),
            new(AtOffset(50, 0), IsPin: true),
        };

        Assert.Equal(0, MarkerHitTester.FindTopmost(View, targets, 50, 90));
        Assert.Equal(1, MarkerHitTester.FindTopmost(View, targets, 150, 90));
        Assert.Equal(-1, MarkerHitTester.FindTopmost(View, targets, 100, 90));
    }

    [Fact]
    public void NothingIsHitBeforeTheSizeIsKnownOrForNonFiniteInput()
    {
        var targets = new[] { new MarkerHitTarget(Center, IsPin: true) };

        Assert.Equal(-1, MarkerHitTester.FindTopmost(View with { HasSize = false }, targets, 100, 90));
        Assert.Equal(-1, MarkerHitTester.FindTopmost(View, targets, double.NaN, 90));
        Assert.Equal(-1, MarkerHitTester.FindTopmost(View, targets, 100, double.PositiveInfinity));
        Assert.Equal(-1, MarkerHitTester.FindTopmost(View, [], 100, 90));
    }

    [Fact]
    public void ProjectionPutsTheCenterAtTheMiddleAndNorthUp()
    {
        var (cx, cy) = MapViewProjection.ToScreen(View, Center);
        var (nx, ny) = MapViewProjection.ToScreen(View, AtOffset(0, 10));

        Assert.Equal(100, cx, 1e-9);
        Assert.Equal(100, cy, 1e-9);
        Assert.Equal(100, nx, 1e-6);
        Assert.Equal(90, ny, 1e-6);
    }
}
