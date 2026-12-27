using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class ViewConeHitTesterTests
{
    // 中心 (0°, 0°)、1 論理ピクセル = 1 m の 300×300。位置 (0°, 0°) は (150, 150)
    private static readonly MapViewState View = new(true, 0, 0, 1, 300, 300);

    [Theory]
    // 北向き・画角 60 度。真上は中、30 度を超えると外
    [InlineData(0, 60, 0, 150, 100, true)]
    [InlineData(0, 60, 0, 174, 100, true)]
    [InlineData(0, 60, 0, 184, 100, false)]
    [InlineData(0, 60, 0, 116, 100, false)]
    [InlineData(0, 60, 0, 150, 200, false)]
    // 半径 96 の内と外
    [InlineData(0, 60, 0, 150, 55, true)]
    [InlineData(0, 60, 0, 150, 53, false)]
    // 向きが 0 度をまたぐ
    [InlineData(350, 60, 0, 155, 100, true)]
    [InlineData(10, 60, 0, 145, 100, true)]
    // 東を上にした地図では、東向きの扇形は上、北向きの扇形は左
    [InlineData(90, 60, 90, 150, 100, true)]
    [InlineData(90, 60, 90, 200, 150, false)]
    [InlineData(0, 60, 90, 100, 150, true)]
    // 画角が 180 度を超える
    [InlineData(0, 200, 0, 200, 155, true)]
    public void TheHitAreaIsTheDrawnSector(double degrees, double fieldOfView, double bearing, double x, double y, bool expected)
    {
        var direction = new ShotDirection(degrees, ShotDirectionReference.TrueNorth, fieldOfView);

        Assert.Equal(expected, ViewConeHitTester.Contains(View with { Bearing = bearing }, new GeoPoint(0, 0), direction, x, y));
    }

    [Theory]
    [InlineData(false, 150)]
    [InlineData(true, double.NaN)]
    public void NothingIsHitWithoutASizeOrAValidPosition(bool hasSize, double x)
    {
        var direction = new ShotDirection(0, ShotDirectionReference.TrueNorth, 60);

        Assert.False(ViewConeHitTester.Contains(View with { HasSize = hasSize }, new GeoPoint(0, 0), direction, x, 100));
    }

    [Theory]
    [InlineData(10, 350, 20)]
    [InlineData(350, 10, 20)]
    [InlineData(0, 180, 180)]
    [InlineData(-90, 270, 0)]
    public void TheBearingDistanceIsTheShorterWayAround(double first, double second, double expected)
        => Assert.Equal(expected, MapViewProjection.BearingDistance(first, second), 1e-9);

    // 真上から見る地図では半径 96 の内にある点も、45 度傾けると、奥へ寝た扇形（中心で縦 0.71 倍）の外になる
    [Theory]
    [InlineData(0, 70, true)]
    [InlineData(45, 70, false)]
    [InlineData(45, 100, true)]
    public void TheHitAreaLiesOnTheTiltedGround(double pitch, double y, bool expected)
    {
        var direction = new ShotDirection(0, ShotDirectionReference.TrueNorth, 60);

        Assert.Equal(expected, ViewConeHitTester.Contains(View with { Pitch = pitch }, new GeoPoint(0, 0), direction, 150, y));
    }
}
