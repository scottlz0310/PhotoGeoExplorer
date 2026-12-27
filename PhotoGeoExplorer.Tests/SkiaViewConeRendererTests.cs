using System;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class SkiaViewConeRendererTests
{
    // 中心 (0°, 0°)、1 論理ピクセル = 1 m の 300×300。位置 (0°, 0°) は (150, 150)
    private static readonly MapViewState View = new(true, 0, 0, 1, 300, 300);

    private static MapMarker CreateMarker(ShotDirection? direction, bool showsViewCone = true, double longitude = 0)
        => new(
            0,
            longitude,
            new PhotoItem(@"C:\Photos\a.jpg", 100, DateTimeOffset.UtcNow, isFolder: false),
            new PhotoMetadata(DateTimeOffset.UtcNow, null, null, 0, longitude, shotDirection: direction),
            PinImagePath: null,
            showsViewCone);

    private static SKBitmap Paint(MapMarker marker, MapViewState? view = null)
    {
        var bitmap = new SKBitmap(300, 300, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        SkiaViewConeRenderer.Draw(canvas, view ?? View, [marker]);
        return bitmap;
    }

    [Theory]
    // 北を向くと上、時計回りに東は右、南は下、西は左
    [InlineData(0, 150, 100)]
    [InlineData(90, 200, 150)]
    [InlineData(180, 150, 200)]
    [InlineData(270, 100, 150)]
    public void TheConeOpensTowardsTheShotDirection(double degrees, int x, int y)
    {
        using var bitmap = Paint(CreateMarker(new ShotDirection(degrees, ShotDirectionReference.TrueNorth, 60)));

        Assert.NotEqual(SKColors.White, bitmap.GetPixel(x, y));
        // 反対側は描かない
        Assert.Equal(SKColors.White, bitmap.GetPixel(300 - x, 300 - y));
    }

    [Theory]
    // 位置から右上 30 度の方向（北から時計回り）の点は、画角 90 度なら中、40 度なら外
    [InlineData(90, true)]
    [InlineData(40, false)]
    public void TheConeIsAsWideAsTheFieldOfView(double fieldOfView, bool painted)
    {
        using var bitmap = Paint(CreateMarker(new ShotDirection(0, ShotDirectionReference.TrueNorth, fieldOfView)));

        Assert.Equal(painted, bitmap.GetPixel(180, 98) != SKColors.White);
    }

    [Fact]
    public void TheConeEndsAtItsRadius()
    {
        using var bitmap = Paint(CreateMarker(new ShotDirection(0, ShotDirectionReference.TrueNorth, 60)));

        Assert.NotEqual(SKColors.White, bitmap.GetPixel(150, 150 - (int)ViewConeHitTester.Radius + 5));
        Assert.Equal(SKColors.White, bitmap.GetPixel(150, 150 - (int)ViewConeHitTester.Radius - 5));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void NothingIsDrawnWithoutADirectionOrWhenTheMarkerHidesTheCone(bool showsViewCone, bool hasDirection)
    {
        var direction = hasDirection ? new ShotDirection(0, ShotDirectionReference.TrueNorth, 60) : null;

        using var bitmap = Paint(CreateMarker(direction, showsViewCone));

        Assert.Equal(SKColors.White, bitmap.GetPixel(150, 100));
    }

    [Theory]
    // 画面の外の位置からでも、半径の内なら扇形が画面へ入る
    [InlineData(-200, true)]
    [InlineData(-300, false)]
    public void AConeStartingOutsideTheViewIsDrawnWhenItReachesTheView(double meters, bool painted)
    {
        var marker = CreateMarker(
            new ShotDirection(90, ShotDirectionReference.TrueNorth, 60),
            longitude: WebMercator.ToLongitude(meters));

        using var bitmap = Paint(marker);

        Assert.Equal(painted, bitmap.GetPixel(10, 150) != SKColors.White);
    }

    [Fact]
    public void NothingIsDrawnBeforeTheViewHasASize()
    {
        using var bitmap = Paint(
            CreateMarker(new ShotDirection(0, ShotDirectionReference.TrueNorth, 60)),
            View with { HasSize = false });

        Assert.Equal(SKColors.White, bitmap.GetPixel(150, 100));
    }

    // 東を上にした地図では、東を向いた扇形は上へ開く
    [Fact]
    public void TheConeTurnsWithTheMap()
    {
        using var bitmap = Paint(CreateMarker(new ShotDirection(90, ShotDirectionReference.TrueNorth, 60)), View with { Bearing = 90 });

        Assert.NotEqual(SKColors.White, bitmap.GetPixel(150, 100));
        Assert.Equal(SKColors.White, bitmap.GetPixel(200, 150));
    }

    // 描いた所と押せる所が、傾けて回した地図の中心から外れた位置でも一致する
    [Fact]
    public void TheConeOnATiltedMapIsDrawnWhereItIsHit()
    {
        var direction = new ShotDirection(70, ShotDirectionReference.TrueNorth, 60);
        var marker = CreateMarker(direction);
        var view = View with { CenterX = -60, CenterY = 70, Bearing = 25, Pitch = 45 };
        using var bitmap = Paint(marker, view);
        var hits = 0;
        var mismatches = 0;
        for (var y = 0; y < 300; y += 3)
        {
            for (var x = 0; x < 300; x += 3)
            {
                var hit = ViewConeHitTester.Contains(view, new GeoPoint(0, 0), direction, x + 0.5, y + 0.5);
                hits += hit ? 1 : 0;
                mismatches += hit != (bitmap.GetPixel(x, y) != SKColors.White) ? 1 : 0;
            }
        }

        // 縁取りの幅の分だけは食い違う
        Assert.InRange(hits, 100, 1000);
        Assert.InRange(mismatches, 0, hits / 5);
    }
}
