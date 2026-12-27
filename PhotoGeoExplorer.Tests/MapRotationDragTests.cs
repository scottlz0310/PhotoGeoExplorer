using System;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.Services.PanZoom;
using Windows.Foundation;
using Windows.System;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapRotationDragTests
{
    private static FakeMapSurface CreateSurface() => new() { View = new MapViewState(true, 0, 0, 1, 800, 600) };

    [Fact]
    public void DragTurnsAroundTheCenterAfterTheThreshold()
    {
        using var surface = CreateSurface();
        var drag = new MapRotationDrag(() => surface);

        Assert.True(drag.TryBegin(new Point(400, 100), isLeftButton: false, isRightButton: true, VirtualKeyModifiers.None));
        drag.Move(new Point(404, 100));
        drag.Move(new Point(410, 100));
        Assert.Empty(surface.Gestures);

        drag.Move(new Point(430, 100));
        drag.End();

        var gesture = Assert.Single(surface.Gestures);
        Assert.Equal(new PanZoomPoint(400, 300), gesture.Pivot);
        Assert.Equal((1.0, 0.0, 0.0), (gesture.Scale, gesture.TranslationX, gesture.TranslationY));
        Assert.True(gesture.Rotation > 0);
        Assert.Equal(1, surface.CompleteGestureCount);
        Assert.False(drag.IsActive);
    }

    [Fact]
    public void AClickOrAMoveWithoutPressingDoesNothing()
    {
        using var surface = CreateSurface();
        var drag = new MapRotationDrag(() => surface);

        drag.Move(new Point(500, 500));
        drag.End();
        Assert.True(drag.TryBegin(new Point(400, 100), isLeftButton: false, isRightButton: true, VirtualKeyModifiers.None));
        Assert.True(drag.IsActive);
        drag.Move(new Point(402, 101));
        drag.End();

        Assert.Empty(surface.Gestures);
        Assert.Equal(0, surface.CompleteGestureCount);
    }

    [Fact]
    public void ADragWithoutAReadySurfaceIsIgnored()
    {
        using var surface = new FakeMapSurface();
        IMapSurface? current = null;
        var drag = new MapRotationDrag(() => current);

        Assert.True(drag.TryBegin(new Point(0, 0), isLeftButton: false, isRightButton: true, VirtualKeyModifiers.None));
        drag.Move(new Point(50, 0));
        drag.Move(new Point(60, 0));
        current = surface;
        drag.Move(new Point(70, 0));

        Assert.Empty(surface.Gestures);
        Assert.Throws<ArgumentNullException>(() => new MapRotationDrag(null!));
    }

    // 右へ引くと時計回りの方位へ、上へ引くと遠くまで見える側へ変わる
    [Fact]
    public void ShiftAndTheLeftButtonTurnAndTilt()
    {
        using var surface = CreateSurface();
        var drag = new MapRotationDrag(() => surface);

        Assert.True(drag.TryBegin(new Point(100, 100), isLeftButton: true, isRightButton: false, VirtualKeyModifiers.Shift));
        drag.Move(new Point(110, 100));
        drag.Move(new Point(150, 80));
        drag.End();

        Assert.Equal([(10.0, 5.0)], surface.Orbits);
        Assert.Empty(surface.Gestures);
        Assert.Equal(1, surface.CompleteGestureCount);
    }

    [Theory]
    [InlineData(true, false, VirtualKeyModifiers.None, false)]
    [InlineData(true, false, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, false)]
    [InlineData(false, false, VirtualKeyModifiers.Shift, false)]
    [InlineData(false, true, VirtualKeyModifiers.Control, true)]
    public void OnlyTheRightButtonOrShiftAndTheLeftButtonStartTheDrag(bool isLeftButton, bool isRightButton, VirtualKeyModifiers modifiers, bool expected)
    {
        var drag = new MapRotationDrag(() => null);

        Assert.Equal(expected, drag.TryBegin(new Point(0, 0), isLeftButton, isRightButton, modifiers));
        Assert.Equal(expected, drag.IsActive);
    }
}
