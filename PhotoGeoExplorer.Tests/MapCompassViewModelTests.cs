using System.Collections.Generic;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapCompassViewModelTests
{
    [Fact]
    public void TheNeedlePointsNorth()
    {
        using var surface = new FakeMapSurface { View = new MapViewState(true, 0, 0, 1, 800, 600) };
        var controller = new MapViewController();
        controller.Attach(surface, MapTileSourceType.OpenStreetMap, MapTileSourceType.OpenStreetMap, string.Empty, 1.0, isBusy: false);
        using var compass = new MapCompassViewModel(controller, new UiDispatcher(), () => surface);
        var changed = new List<string?>();
        compass.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // 東が上なら、北は画面の左
        surface.View = surface.View with { Bearing = 90 };
        surface.RaiseViewChanged();

        Assert.Equal(-90, compass.NeedleAngle);
        Assert.Equal([nameof(MapCompassViewModel.NeedleAngle)], changed);
    }

    [Fact]
    public void TheButtonsTurnTiltAndResetTheMap()
    {
        using var surface = new FakeMapSurface { View = new MapViewState(true, 0, 0, 1, 800, 600) };
        IMapSurface? current = null;
        using var compass = new MapCompassViewModel(new MapViewController(), new UiDispatcher(), () => current);

        // 地図がない間に押しても何もしない
        compass.ResetCommand.Execute(null);
        current = surface;

        compass.TurnLeftCommand.Execute(null);
        compass.TurnRightCommand.Execute(null);
        compass.TiltUpCommand.Execute(null);
        compass.TiltDownCommand.Execute(null);
        Assert.Equal([-15, 15], surface.Turns);
        Assert.Equal([15, -15], surface.Tilts);
        Assert.Equal(0, surface.ResetOrientationCount);

        compass.ResetCommand.Execute(null);
        Assert.Equal(1, surface.ResetOrientationCount);
    }
}
