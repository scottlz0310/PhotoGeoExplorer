using System;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.Services.PanZoom;
using Windows.Foundation;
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

        drag.Begin(new Point(400, 100));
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
        drag.Begin(new Point(400, 100));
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

        drag.Begin(new Point(0, 0));
        drag.Move(new Point(50, 0));
        drag.Move(new Point(60, 0));
        current = surface;
        drag.Move(new Point(70, 0));

        Assert.Empty(surface.Gestures);
        Assert.Throws<ArgumentNullException>(() => new MapRotationDrag(null!));
    }
}
