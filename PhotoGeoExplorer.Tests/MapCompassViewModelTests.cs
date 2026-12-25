using System.Collections.Generic;
using Microsoft.UI.Xaml;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapCompassViewModelTests
{
    [Fact]
    public void TheCompassIsShownOnlyWhileTheMapIsTurnedAndPointsNorth()
    {
        using var surface = new FakeMapSurface { View = new MapViewState(true, 0, 0, 1, 800, 600) };
        var controller = new MapViewController();
        controller.Attach(surface, MapTileSourceType.OpenStreetMap, MapTileSourceType.OpenStreetMap, string.Empty, 1.0, isBusy: false);
        using var compass = new MapCompassViewModel(controller, new UiDispatcher(), () => surface.TurnTo(0));
        var changed = new List<string?>();
        compass.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.Equal(Visibility.Collapsed, compass.Visibility);

        // 東が上なら、北は画面の左
        surface.View = surface.View with { Bearing = 90 };
        surface.RaiseViewChanged();

        Assert.Equal(Visibility.Visible, compass.Visibility);
        Assert.Equal(-90, compass.NeedleAngle);
        Assert.Equal([nameof(MapCompassViewModel.NeedleAngle), nameof(MapCompassViewModel.Visibility)], changed);

        compass.TurnToNorthCommand.Execute(null);
        Assert.Equal([0], surface.Turns);

        surface.View = surface.View with { Bearing = 0 };
        surface.RaiseViewChanged();
        Assert.Equal(Visibility.Collapsed, compass.Visibility);
    }
}
