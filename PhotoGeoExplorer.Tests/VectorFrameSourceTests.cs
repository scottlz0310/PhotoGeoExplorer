using System;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class VectorFrameSourceTests
{
    [Theory]
    // 100%・ズーム 0 の世界全体
    [InlineData(0, 0, WebMercator.ZoomZeroResolution, 256, 256, 1.0, 0, 0, 0, 256, 256)]
    // 150%: 画像は論理寸法 × 密度の物理ピクセル（1366 × 1.5 = 2049、1220 × 1.5 = 1830）。ズームは log2(1.5) だけ大きい
    [InlineData(0, 0, WebMercator.ZoomZeroResolution / 32768, 1366, 1220, 1.5, 0, 0, 15.584962500721156, 2049, 1830)]
    // 200%: 物理ピクセルあたりの解像度が 100% のズーム 15 と同じなら、ズームも同じ
    [InlineData(0, 0, WebMercator.ZoomZeroResolution * 2 / 32768, 1366, 1220, 2.0, 0, 0, 15.0, 2732, 2440)]
    public void ViewRequestIsConvertedToLatitudeLongitudeZoomAndPhysicalSize(
        double centerX,
        double centerY,
        double resolution,
        double widthDip,
        double heightDip,
        double density,
        double expectedLatitude,
        double expectedLongitude,
        double expectedZoom,
        int expectedWidth,
        int expectedHeight)
    {
        Assert.True(ViewExtentRequest.TryCreate(new MapViewState(true, centerX, centerY, resolution, widthDip, heightDip), density, "test", out var request));

        var view = VectorFrameSource.CreateViewRequest(request, allowIncompleteMaps: true);

        Assert.Equal(expectedLatitude, view.CenterLatitude, 9);
        Assert.Equal(expectedLongitude, view.CenterLongitude, 9);
        Assert.Equal(expectedZoom, view.Zoom, 9);
        Assert.Equal(expectedWidth, view.PixelWidth);
        Assert.Equal(expectedHeight, view.PixelHeight);

        // 画素密度も伝える（伝えないと、文字・線幅が物理ピクセルで固定のため、密度が高いほど画面上で小さくなる）
        Assert.Equal(density, view.PixelRatio);
    }

    [Fact]
    public void ViewRequestCarriesTheBearingAndThePitch()
    {
        Assert.True(ViewExtentRequest.TryCreate(new MapViewState(true, 0, 0, 1, 100, 80, 123.5, 40), 1.0, "test", out var request));

        var view = VectorFrameSource.CreateViewRequest(request, allowIncompleteMaps: true);
        Assert.Equal((123.5, 40), (view.Bearing, view.Pitch));
    }

    // 画面と保存する画像のどちらの描画要求でも、建物を立体にする（傾いていない地図では、描画側が平面のまま描く）
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ViewRequestAsksForExtrudedBuildings(bool allowIncompleteMaps)
    {
        Assert.True(ViewExtentRequest.TryCreate(new MapViewState(true, 0, 0, 1, 100, 80, 0, 45), 1.0, "test", out var request));

        Assert.True(VectorFrameSource.CreateViewRequest(request, allowIncompleteMaps).ExtrudeBuildings);
    }

    [Fact]
    public void ViewRequestKeepsTheCenterOfAnOffsetViewport()
    {
        const double longitude = 139.767;
        const double latitude = 35.681;
        var x = WebMercator.EarthRadius * longitude * Math.PI / 180;
        var y = WebMercator.EarthRadius * Math.Log(Math.Tan((Math.PI / 4) + (latitude * Math.PI / 360)));
        Assert.True(ViewExtentRequest.TryCreate(new MapViewState(true, x, y, 4.0, 800, 600), 1.0, "test", out var request));

        var view = VectorFrameSource.CreateViewRequest(request, allowIncompleteMaps: true);

        Assert.Equal(latitude, view.CenterLatitude, 9);
        Assert.Equal(longitude, view.CenterLongitude, 9);
    }

    [Theory]
    // 表示は欠けたタイルを許して描き、保存は許さない
    [InlineData(true)]
    [InlineData(false)]
    public void IncompleteMapsAreAllowedOnlyWhenRequested(bool allow)
    {
        Assert.True(ViewExtentRequest.TryCreate(new MapViewState(true, 0, 0, 1, 100, 80), 1.0, "test", out var request));

        var view = VectorFrameSource.CreateViewRequest(request, allowIncompleteMaps: allow);

        Assert.Equal(allow, view.AllowIncompleteMaps);
        Assert.True(view.ParallelLabels);
        Assert.InRange(view.BandCount, 1, 8);
    }

    [Theory]
    // 描画と同じ変換（緯度経度・連続ズーム）で中心を渡す。画素密度が高いほどズームは大きい
    [InlineData(0, 0, WebMercator.ZoomZeroResolution, 1.0, 0, 0, 0)]
    [InlineData(0, 0, WebMercator.ZoomZeroResolution / 32768, 1.5, 0, 0, 15.584962500721156)]
    [InlineData(0, 0, WebMercator.ZoomZeroResolution * 2 / 32768, 2.0, 0, 0, 15.0)]
    public void PrefetchRequestUsesTheCenterAndTheContinuousZoomOfTheView(
        double centerX,
        double centerY,
        double resolution,
        double density,
        double expectedLatitude,
        double expectedLongitude,
        double expectedZoom)
    {
        Assert.True(ViewExtentRequest.TryCreate(new MapViewState(true, centerX, centerY, resolution, 800, 600), density, "test", out var request));

        var prefetch = VectorFrameSource.CreatePrefetchRequest(request);

        Assert.Equal(expectedLatitude, prefetch.CenterLatitude, 9);
        Assert.Equal(expectedLongitude, prefetch.CenterLongitude, 9);
        Assert.Equal(expectedZoom, prefetch.Zoom, 9);
    }
}
