using System;
using System.Collections.Generic;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services.MapRendering;
using Windows.Foundation;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapRectangleSelectionTests : IDisposable
{
    private static readonly MapViewState Ready = new(true, 0, 0, 10_000, 800, 600);

    private readonly FakeMapSurface _surface = new() { View = Ready };
    private readonly List<IReadOnlyList<string>> _selections = [];
    private IMapSurface? _current;
    private readonly MapRectangleSelection _selection;

    public MapRectangleSelectionTests()
    {
        _current = _surface;
        _selection = new MapRectangleSelection(() => _current, _selections.Add);
    }

    public void Dispose() => _surface.Dispose();

    [Fact]
    public void DraggingSelectsThePhotosInTheRectangle()
    {
        _surface.ShowMarkers([CreateMarker("inside.jpg", 410, 310), CreateMarker("outside.jpg", 600, 310), CreateMarker("", 420, 320)]);

        Assert.True(_selection.Begin(new Point(400, 300)));
        Assert.Equal((1, 0), (_surface.LockPanCount, _surface.RestorePanCount));

        Assert.True(_selection.Move(new Point(450, 350)));
        Assert.Equal((At(400, 300), At(450, 350)), Assert.Single(_surface.SelectionRectangles));
        Assert.Empty(_selections);

        Assert.True(_selection.Complete(new Point(500, 400)));
        Assert.Equal(["inside.jpg"], Assert.Single(_selections));
        Assert.Equal((1, 1), (_surface.RestorePanCount, _surface.ClearSelectionRectangleCount));
        Assert.False(_selection.Move(new Point(510, 410)));
    }

    [Fact]
    public void AnEmptyRectangleClearsTheSelection()
    {
        _surface.ShowMarkers([CreateMarker("outside.jpg", 600, 310)]);

        _selection.Begin(new Point(400, 300));

        Assert.True(_selection.Complete(new Point(500, 400)));
        Assert.Empty(Assert.Single(_selections));
    }

    [Fact]
    public void ReleasingWithoutStartingSelectsNothing()
    {
        Assert.False(_selection.Move(new Point(450, 350)));
        Assert.False(_selection.Complete(new Point(450, 350)));

        Assert.Empty(_surface.SelectionRectangles);
        Assert.Empty(_selections);
    }

    [Fact]
    public void CancellingReleasesTheMapWithoutSelecting()
    {
        _selection.Begin(new Point(400, 300));

        _selection.Cancel();

        Assert.Equal((1, 1), (_surface.RestorePanCount, _surface.ClearSelectionRectangleCount));
        Assert.False(_selection.Complete(new Point(450, 350)));
        Assert.Empty(_selections);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMapThatIsNotReadyIsIgnored(bool hasSurface)
    {
        _surface.View = default;
        _current = hasSurface ? _surface : null;

        Assert.False(_selection.Begin(new Point(400, 300)));

        Assert.Equal(0, _surface.LockPanCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMapThatGoesAwayWhileDraggingSelectsNothing(bool hasSurface)
    {
        _selection.Begin(new Point(400, 300));
        _surface.View = default;
        _current = hasSurface ? _surface : null;

        Assert.False(_selection.Move(new Point(450, 350)));
        Assert.False(_selection.Complete(new Point(450, 350)));

        Assert.Empty(_surface.SelectionRectangles);
        Assert.Empty(_selections);
    }

    [Fact]
    public void TheDependenciesAreRequired()
    {
        Assert.Throws<ArgumentNullException>(() => new MapRectangleSelection(null!, _selections.Add));
        Assert.Throws<ArgumentNullException>(() => new MapRectangleSelection(() => _current, null!));
    }

    private static WorldPoint At(double x, double y) => MapViewProjection.ToWorld(Ready, x, y);

    private static MapMarker CreateMarker(string filePath, double x, double y)
    {
        var world = At(x, y);
        var item = new PhotoItem(filePath, sizeBytes: 1, DateTimeOffset.UnixEpoch, isFolder: false);
        return new MapMarker(WebMercator.ToLatitude(world.Y), WebMercator.ToLongitude(world.X), item, new PhotoMetadata(null, null, null, null, null), PinImagePath: null);
    }
}
