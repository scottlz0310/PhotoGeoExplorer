using System;
using System.Collections.Generic;
using System.IO;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class SkiaMarkerRendererTests
{
    // 中心 (0°, 0°)、1 論理ピクセル = 1 m の 100×100。位置 (0°, 0°) は (50, 50)
    private static readonly MapViewState View = new(true, 0, 0, 1, 100, 100);

    private static MapMarker CreateMarker(double latitude, double longitude, string? pinPath)
        => new(
            latitude,
            longitude,
            new PhotoItem(@"C:\Photos\a.jpg", 100, DateTimeOffset.UtcNow, isFolder: false),
            new PhotoMetadata(DateTimeOffset.UtcNow, null, null, latitude, longitude),
            pinPath);

    private static SKBitmap Paint(SkiaMarkerRenderer renderer, IReadOnlyList<MapMarker> markers, MapViewState? view = null)
    {
        var bitmap = new SKBitmap(100, 100, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        renderer.Draw(canvas, view ?? View, markers);
        return bitmap;
    }

    private static byte[] Png(SKColor color)
    {
        using var surface = SKSurface.Create(new SKImageInfo(32, 32, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(color);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static SkiaMarkerRenderer CreateRenderer(Func<string, byte[]> read, List<string>? failures = null)
        => new(read, (path, _) => failures?.Add(path));

    [Fact]
    public void ThePinImageIsDrawnAboveThePositionWithItsBottomCenterOnIt()
    {
        using var renderer = CreateRenderer(_ => Png(SKColors.Red));
        using var bitmap = Paint(renderer, [CreateMarker(0, 0, "pin.png")]);

        Assert.Equal(SKColors.Red, bitmap.GetPixel(50, 40));   // ピンの中
        Assert.Equal(SKColors.Red, bitmap.GetPixel(50, 19));   // 上端のすぐ内側（50-32=18 から）
        Assert.Equal(SKColors.White, bitmap.GetPixel(50, 55)); // 位置より下は描かない
        Assert.Equal(SKColors.White, bitmap.GetPixel(70, 40)); // 右へ外れる
    }

    [Fact]
    public void WithoutAPinImageADefaultCircleIsDrawnAroundThePosition()
    {
        using var renderer = CreateRenderer(_ => throw new InvalidOperationException("must not read"));
        using var bitmap = Paint(renderer, [CreateMarker(0, 0, pinPath: null)]);

        var center = bitmap.GetPixel(50, 50);
        Assert.Equal(32, center.Red);
        Assert.Equal(128, center.Green);
        Assert.Equal(255, center.Blue);
        Assert.Equal(SKColors.White, bitmap.GetPixel(50, 30)); // 半径 12.8 の外
    }

    [Fact]
    public void ALaterMarkerIsDrawnOverAnEarlierOne()
    {
        using var renderer = CreateRenderer(path => path == "red" ? Png(SKColors.Red) : Png(SKColors.Lime));
        using var bitmap = Paint(renderer, [CreateMarker(0, 0, "red"), CreateMarker(0, 0, "green")]);

        Assert.Equal(SKColors.Lime, bitmap.GetPixel(50, 40));
    }

    [Fact]
    public void AMarkerOutsideTheViewIsNotDrawn()
    {
        var reads = 0;
        using var renderer = CreateRenderer(_ =>
        {
            reads++;
            return Png(SKColors.Red);
        });
        using var bitmap = Paint(renderer, [CreateMarker(0, WebMercator.ToLongitude(10_000), "pin.png")]);

        Assert.Equal(0, reads);
        Assert.Equal(SKColors.White, bitmap.GetPixel(99, 40));
    }

    [Fact]
    public void ADefaultCircleStraddlingTheTopEdgeIsStillDrawn()
    {
        using var renderer = CreateRenderer(_ => throw new InvalidOperationException("must not read"));
        // 位置は表示面の上端の 5 px 上。円（半径 12.8）の下側は画面内に残る
        using var bitmap = Paint(renderer, [CreateMarker(WebMercator.ToLatitude(55), 0, pinPath: null)]);

        Assert.Equal(255, bitmap.GetPixel(50, 3).Blue);
        Assert.Equal(SKColors.White, bitmap.GetPixel(50, 12));
    }

    [Fact]
    public void NothingIsDrawnBeforeTheSizeIsKnown()
    {
        var reads = 0;
        using var renderer = CreateRenderer(_ =>
        {
            reads++;
            return Png(SKColors.Red);
        });
        using var bitmap = Paint(renderer, [CreateMarker(0, 0, "pin.png")], View with { HasSize = false });

        Assert.Equal(0, reads);
        Assert.Equal(SKColors.White, bitmap.GetPixel(50, 40));
    }

    [Fact]
    public void APinImageIsReadOnceAndReused()
    {
        var reads = 0;
        using var renderer = CreateRenderer(_ =>
        {
            reads++;
            return Png(SKColors.Red);
        });

        using var first = Paint(renderer, [CreateMarker(0, 0, "pin.png")]);
        using var second = Paint(renderer, [CreateMarker(0, 0, "PIN.png")]);

        Assert.Equal(1, reads);
    }

    [Theory]
    [InlineData(typeof(FileNotFoundException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public void AnUnreadablePinImageFallsBackToTheCircleAndIsReportedOnce(Type exceptionType)
    {
        var failures = new List<string>();
        using var renderer = CreateRenderer(_ => throw (Exception)Activator.CreateInstance(exceptionType)!, failures);

        using var first = Paint(renderer, [CreateMarker(0, 0, "missing.png")]);
        using var second = Paint(renderer, [CreateMarker(0, 0, "missing.png")]);

        Assert.Equal(["missing.png"], failures);
        Assert.Equal(255, first.GetPixel(50, 50).Blue);
    }

    [Fact]
    public void AnUndecodablePinImageFallsBackToTheCircleAndIsReported()
    {
        var failures = new List<string>();
        using var renderer = CreateRenderer(_ => [1, 2, 3], failures);

        using var bitmap = Paint(renderer, [CreateMarker(0, 0, "broken.png")]);

        Assert.Equal(["broken.png"], failures);
        Assert.Equal(255, bitmap.GetPixel(50, 50).Blue);
    }

    [Fact]
    public void HitTargetsFollowTheMarkersInOrderAndMarkPinsByTheirImagePath()
    {
        var targets = SkiaMarkerRenderer.ToHitTargets(
            [CreateMarker(10, 20, "pin.png"), CreateMarker(30, 40, null), CreateMarker(50, 60, "  ")]);

        Assert.Equal(
            [
                new MarkerHitTarget(new GeoPoint(10, 20), IsPin: true),
                new MarkerHitTarget(new GeoPoint(30, 40), IsPin: false),
                new MarkerHitTarget(new GeoPoint(50, 60), IsPin: false),
            ],
            targets);
    }

    [Fact]
    public void DrawingAfterDisposeThrows()
    {
        var renderer = CreateRenderer(_ => Png(SKColors.Red));
        renderer.Dispose();
        renderer.Dispose();
        using var bitmap = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(bitmap);

        Assert.Throws<ObjectDisposedException>(() => renderer.Draw(canvas, View, []));
    }
}
