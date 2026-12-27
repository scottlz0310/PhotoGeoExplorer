using System;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class ViewExtentPlacementTests
{
    [Fact]
    public void ImageDrawnForTheSameViewportFillsTheViewportExactly()
    {
        Assert.True(ViewExtentRequest.TryCreate(new MapViewState(true, 1000, 2000, 2, 800, 600), 1.5, "src", out var request));

        var rect = ViewExtentPlacement.ToScreenRect(request.View, request.View);

        Assert.Equal(0, rect.Left, 6);
        Assert.Equal(0, rect.Top, 6);
        Assert.Equal(800, rect.Right, 6);
        Assert.Equal(600, rect.Bottom, 6);
    }

    [Theory]
    // 右へ 100px パン（視点の中心が +100px 分東へ）→ 画像は左へ 100px ずれる
    [InlineData(1200, 2000, 2, -100, 0, 700, 600)]
    // 北へパン（中心 y が増える）→ 画像は下へずれる（画面 y は下向き）
    [InlineData(1000, 2200, 2, 0, 100, 800, 700)]
    // 解像度が半分（2 倍に拡大）→ 中心基準で 2 倍に広がる
    [InlineData(1000, 2000, 1, -400, -300, 1200, 900)]
    // 解像度が倍（縮小表示）→ 中心基準で半分に縮む
    [InlineData(1000, 2000, 4, 200, 150, 600, 450)]
    internal void StaleImageFollowsTheViewport(double viewX, double viewY, double viewResolution, double left, double top, double right, double bottom)
    {
        Assert.True(ViewExtentRequest.TryCreate(new MapViewState(true, 1000, 2000, 2, 800, 600), 1, "src", out var request));

        var rect = ViewExtentPlacement.ToScreenRect(request.View, new MapViewState(true, viewX, viewY, viewResolution, 800, 600));

        Assert.Equal(left, rect.Left, 6);
        Assert.Equal(top, rect.Top, 6);
        Assert.Equal(right, rect.Right, 6);
        Assert.Equal(bottom, rect.Bottom, 6);
    }

    [Theory]
    // 論理ピクセルで比べると 150% で 0.67 になり、等倍なのに縮小用の補間へ入る。デバイスピクセルでは 1
    [InlineData(800, 1.5, 1200, 1.0)]
    [InlineData(800, 2.0, 1600, 1.0)]
    [InlineData(800, 1.0, 800, 1.0)]
    [InlineData(400, 1.5, 1200, 0.5)]
    [InlineData(1600, 1.5, 1200, 2.0)]
    internal void ScaleIsMeasuredInDevicePixels(double destinationWidthDip, double deviceScale, int imageWidthPixels, double expected)
    {
        var scale = ViewExtentPlacement.ComputeScale(new ScreenRect(0, 0, destinationWidthDip, 10), deviceScale, imageWidthPixels);

        Assert.Equal(expected, scale, 6);
    }

    [Theory]
    [InlineData(0.1, true)]
    [InlineData(0.89, true)]
    [InlineData(0.9, false)]
    [InlineData(1.0, false)]
    [InlineData(3.0, false)]
    internal void MipmapsAreUsedOnlyWhenShrinking(double scale, bool expected)
    {
        Assert.Equal(expected, ViewExtentPlacement.ShouldUseMipmaps(scale));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    internal void ComputeScaleRejectsEmptyImages(int width)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ViewExtentPlacement.ComputeScale(new ScreenRect(0, 0, 10, 10), 1, width));
    }

    // 描いた後に地図を回して東へ動かすと、画像の中心は地図と一緒に動き、画像は方位の差だけ反時計回りに回る
    [Fact]
    public void StaleImageTurnsWithTheMap()
    {
        var drawn = new MapViewState(true, 1000, 2000, 2, 800, 600, 10);
        var current = drawn with { CenterX = 1200, Bearing = 90 };

        var rect = ViewExtentPlacement.ToScreenRect(drawn, current);

        Assert.Equal(-80, ViewExtentPlacement.RotationDegrees(drawn, current));
        Assert.Equal(0, rect.Left, 6);
        Assert.Equal(100, rect.Top, 6);
        Assert.Equal(800, rect.Right, 6);
        Assert.Equal(700, rect.Bottom, 6);
    }

    // 描いた画像の中の点は、いまの視点で同じ地点が写る位置へ移る
    [Theory]
    [InlineData(0, 45)]
    [InlineData(45, 45)]
    [InlineData(45, 0)]
    public void ATiltedImageIsPlacedWhereTheSameGroundIsSeen(double drawnPitch, double currentPitch)
    {
        var drawn = ViewExtentPlacement.CoverTilted(new MapViewState(true, 1000, 2000, 2, 800, 600, 10, drawnPitch));
        var current = new MapViewState(true, 1100, 2050, 1.5, 800, 600, 25, currentPitch);
        var point = new WorldPoint(1150, 1900);
        var (imageX, imageY) = MapViewProjection.ToScreen(drawn, point);
        var expected = MapViewProjection.ToScreen(current, point);

        var (x, y, depth) = ViewExtentPlacement.ToScreenTransform(drawn, current).Map(imageX, imageY);

        Assert.True(depth > 0);
        Assert.Equal(expected.X, x, 1e-6);
        Assert.Equal(expected.Y, y, 1e-6);
    }

    [Fact]
    public void ATiltedCoverIsLargerThanTheScreenAroundTheSameCenter()
    {
        var view = new MapViewState(true, 1000, 2000, 2, 800, 600, 10, 45);

        Assert.Equal(view with { WidthDip = 1040, HeightDip = 780 }, ViewExtentPlacement.CoverTilted(view));
    }
}
