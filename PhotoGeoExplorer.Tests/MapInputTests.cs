using System;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.Services.PanZoom;
using Xunit;

namespace PhotoGeoExplorer.Tests;

/// <summary>地図の入力の一本化（#362 段階 1）。視点の計算と、入力の中継。</summary>
public sealed class MapInputTests
{
    private const double Width = 843;
    private const double Height = 678;
    private const double Resolution = 2.388657;

    private static readonly MapViewState View = new(true, 15849000, 5429700, Resolution, Width, Height);

    [Theory]
    [InlineData(571.0, 339.0, 2.0, 0.0, 0.0)]
    [InlineData(100.0, 600.0, 0.5, -14.0, 9.0)]
    [InlineData(421.5, 339.0, 1.0, 30.0, -20.0)]
    public void GestureMovesThePointUnderThePivotByTheTranslation(double x, double y, double scale, double tx, double ty)
    {
        var next = MapViewGesture.Apply(View, new PanZoomPoint(x, y), scale, tx, ty);

        Assert.Equal(Resolution / scale, next.Resolution, 1e-12);
        Assert.Equal(WorldX(View, x), WorldX(next, x + tx), 1e-6);
        Assert.Equal(WorldY(View, y), WorldY(next, y + ty), 1e-6);
    }

    [Fact]
    public void GestureKeepsAViewWithoutSize()
    {
        var view = View with { HasSize = false };

        Assert.Equal(view, MapViewGesture.Apply(view, new PanZoomPoint(1, 1), 2, 3, 4));
    }

    [Theory]
    [InlineData(double.NaN, 1.0, 0.0)]
    [InlineData(1.0, 0.0, 0.0)]
    [InlineData(1.0, double.PositiveInfinity, 0.0)]
    [InlineData(1.0, 1.0, double.NaN)]
    public void GestureRejectsInvalidValues(double pivotX, double scale, double translationX)
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => MapViewGesture.Apply(View, new PanZoomPoint(pivotX, 0), scale, translationX, 0));

    [Fact]
    public void ControllerTargetAppliesGesturesAndProportionalWheelZoom()
    {
        var controller = new PanZoomController(1, 10);
        controller.SetLayout(new PanZoomSize(400, 300), new PanZoomSize(400, 300));
        var target = new PanZoomControllerTarget(controller, 1.1);

        Assert.True(target.ZoomByWheel(240, new PanZoomPoint(200, 150), isHorizontal: false));
        Assert.Equal(1.21, controller.Transform.Scale, 1e-9);

        // 横のホイールは受けない
        Assert.False(target.ZoomByWheel(240, new PanZoomPoint(200, 150), isHorizontal: true));
        Assert.Equal(1.21, controller.Transform.Scale, 1e-9);

        target.Manipulate(new PanZoomPoint(200, 150), 1, 10, 0, 45);
        target.CompleteManipulation();
        Assert.Equal((-42.0) + 10, controller.Transform.TranslateX, 1e-9);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(double.NaN)]
    public void ControllerTargetRejectsAnInvalidWheelFactor(double factor)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new PanZoomControllerTarget(new PanZoomController(1, 2), factor));

    [Fact]
    public void SurfaceTargetForwardsToTheSurfaceAndIgnoresInputWithoutOne()
    {
        using var fake = new FakeMapSurface();
        IMapSurface? surface = fake;
        var target = new MapSurfaceInputTarget(() => surface);

        target.Manipulate(new PanZoomPoint(1, 2), 1.5, 3, 4, 0);
        target.CompleteManipulation();
        Assert.True(target.ZoomByWheel(-120, new PanZoomPoint(5, 6), isHorizontal: false));
        Assert.True(target.ZoomByWheel(120, new PanZoomPoint(7, 8), isHorizontal: true));
        surface = null;
        target.Manipulate(new PanZoomPoint(1, 2), 1.5, 3, 4, 0);
        target.CompleteManipulation();
        target.ZoomByWheel(120, new PanZoomPoint(5, 6), isHorizontal: false);

        Assert.Equal((new PanZoomPoint(1, 2), 1.5, 3.0, 4.0, 0.0), Assert.Single(fake.Gestures));
        Assert.Equal(1, fake.CompleteGestureCount);
        // 地図は、横のホイールもズームにする
        Assert.Equal([(-120, new PanZoomPoint(5, 6)), (120, new PanZoomPoint(7, 8))], fake.Wheels);
    }

    private static double WorldX(MapViewState view, double screenX)
        => view.CenterX + ((screenX - (view.WidthDip / 2)) * view.Resolution);

    private static double WorldY(MapViewState view, double screenY)
        => view.CenterY - ((screenY - (view.HeightDip / 2)) * view.Resolution);

    // しきい値（10 度）までは回さず、超えた分から地図へ伝える。指を離すと数え直す
    [Fact]
    public void SurfaceTargetIgnoresSmallRotationsOfEachManipulation()
    {
        using var surface = new FakeMapSurface();
        var target = new MapSurfaceInputTarget(() => surface);

        foreach (var rotation in new double[] { -6, -3, -4, 2 })
        {
            target.Manipulate(new PanZoomPoint(1, 2), 1, 0, 0, rotation);
        }

        target.CompleteManipulation();
        target.Manipulate(new PanZoomPoint(1, 2), 1, 0, 0, 9);

        Assert.Equal([0, 0, -3, 2, 0], surface.Gestures.ConvertAll(gesture => gesture.Rotation));
    }

    [Fact]
    public void GestureTurnsTheMapAroundThePivot()
    {
        var pivot = new PanZoomPoint(100, 200);
        var world = MapViewProjection.ToWorld(View, pivot.X, pivot.Y);

        var next = MapViewGesture.Apply(View, pivot, 2, 30, -20, rotation: 25);

        var (x, y) = MapViewProjection.ToScreen(next, world);
        Assert.Equal(335, next.Bearing, 1e-9);
        Assert.Equal(130, x, 1e-6);
        Assert.Equal(180, y, 1e-6);
        Assert.Throws<ArgumentOutOfRangeException>(() => MapViewGesture.Apply(View, pivot, 1, 0, 0, double.NaN));
    }

    [Theory]
    // 上をつまんで右へ、右をつまんで下へ引くと時計回り。下をつまんで右へ引くと反時計回り
    [InlineData(0, -200, 10, 0, 1)]
    [InlineData(200, 0, 0, 10, 1)]
    [InlineData(0, 200, 10, 0, -1)]
    // 中心へ向かう動きでは回らない
    [InlineData(200, 0, -10, 0, 0)]
    public void DraggingTurnsTheMapWithThePointer(double x, double y, double dx, double dy, int sign)
    {
        var from = new PanZoomPoint((Width / 2) + x, (Height / 2) + y);

        var rotation = MapViewGesture.RotationFromDrag(View, from, new PanZoomPoint(from.X + dx, from.Y + dy));

        Assert.Equal(sign * 10.0 / 200 * 180 / Math.PI, rotation, 1e-9);
    }

    [Fact]
    public void DraggingNearTheCenterDoesNotSpinTheMap()
    {
        var from = new PanZoomPoint((Width / 2) + 1, Height / 2);

        var rotation = MapViewGesture.RotationFromDrag(View, from, new PanZoomPoint(from.X, from.Y + 10));

        Assert.InRange(rotation, 0, 1);
    }
}
