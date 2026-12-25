using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapViewProjectionTests
{
    private const double Epsilon = 1e-6;

    // 1 論理ピクセル = 2 m
    private static MapViewState View(double bearing) => new(true, 1000, 2000, 2, 800, 600, bearing);

    [Theory]
    // 東へ 100 m（50 ピクセル）の地点は、北が上なら右、東が上なら上、南が上なら左、西が上なら下に見える
    [InlineData(0, 450, 300)]
    [InlineData(90, 400, 250)]
    [InlineData(180, 350, 300)]
    [InlineData(270, 400, 350)]
    public void ThePointInTheBearingIsAtTheTop(double bearing, double expectedX, double expectedY)
    {
        var (x, y) = MapViewProjection.ToScreen(View(bearing), new WorldPoint(1100, 2000));

        Assert.Equal(expectedX, x, Epsilon);
        Assert.Equal(expectedY, y, Epsilon);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(33)]
    [InlineData(200)]
    public void ToWorldIsTheInverseOfToScreen(double bearing)
    {
        var world = MapViewProjection.ToWorld(View(bearing), 123, 456);
        var (x, y) = MapViewProjection.ToScreen(View(bearing), world);

        Assert.Equal(123, x, Epsilon);
        Assert.Equal(456, y, Epsilon);
    }

    [Fact]
    public void PlaceAtMovesTheCenterSoThatThePositionIsAtThePoint()
    {
        var view = MapViewProjection.PlaceAt(View(33), new WorldPoint(5000, 6000), 123, 456);
        var (x, y) = MapViewProjection.ToScreen(view, new WorldPoint(5000, 6000));

        Assert.Equal(123, x, Epsilon);
        Assert.Equal(456, y, Epsilon);
        Assert.Equal(33, view.Bearing);
        Assert.Equal(2, view.Resolution);
    }

    [Theory]
    // 45 度では、幅も高さも (800 + 600) / √2 になる
    [InlineData(0, 800, 600)]
    [InlineData(90, 600, 800)]
    [InlineData(45, 989.9494936611666, 989.9494936611666)]
    public void TheExtentEnclosesTheTurnedScreen(double bearing, double widthDip, double heightDip)
    {
        var extent = GeoExtent.FromView(View(bearing));

        Assert.Equal(1000 - widthDip, extent.MinX, Epsilon);
        Assert.Equal(1000 + widthDip, extent.MaxX, Epsilon);
        Assert.Equal(2000 - heightDip, extent.MinY, Epsilon);
        Assert.Equal(2000 + heightDip, extent.MaxY, Epsilon);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(37)]
    [InlineData(143)]
    public void ACoverForAnyBearingContainsTheTurnedScreen(double bearing)
    {
        var view = new MapViewState(true, 0, 0, 1, 1920, 1000);

        var cover = ViewExtentPlacement.CoverAnyBearing(view);
        var bounds = MapViewProjection.RotatedBounds(view.WidthDip, view.HeightDip, bearing);

        Assert.True(cover.WidthDip >= bounds.Width && cover.HeightDip >= bounds.Height);
        Assert.Equal((view.CenterX, view.CenterY, view.Resolution), (cover.CenterX, cover.CenterY, cover.Resolution));
    }
}
