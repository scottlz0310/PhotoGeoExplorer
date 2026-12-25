using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapShotDirectionViewModelTests
{
    private static ShotDirection Direction(double degrees) => new(degrees, ShotDirectionReference.MagneticNorth, 60);

    [Theory]
    [InlineData(0, null, 30, 30)]
    // 撮影方向が上（誤差 1 度以内）なら、北へ戻す
    [InlineData(30, null, 30, 0)]
    [InlineData(31, null, 30, 0)]
    [InlineData(359.5, null, 0.4, 0)]
    // 手で少し回したあとは、合わせ直す
    [InlineData(32, null, 30, 30)]
    // 回っている途中は、行き先で決める
    [InlineData(10, 30.0, 30, 0)]
    [InlineData(30, 0.0, 30, 30)]
    // ほぼ北を向いた写真では、北が上のまま
    [InlineData(0, null, 0.5, 0)]
    public void TogglingTurnsToTheDirectionOrBackToNorth(double bearing, double? turningTo, double degrees, double expected)
    {
        using var surface = new FakeMapSurface { View = new MapViewState(true, 0, 0, 1, 800, 600, bearing), TurningTo = turningTo };
        using var viewModel = new MapShotDirectionViewModel(new MapViewController(), new UiDispatcher(), () => surface) { Direction = Direction(degrees) };

        viewModel.ToggleCommand.Execute(null);

        Assert.Equal([expected], surface.Turns);
    }

    [Fact]
    public void ADoubleClickTurnsOnlyOnce()
    {
        var time = new ManualTimestampProvider();
        using var surface = new FakeMapSurface { View = new MapViewState(true, 0, 0, 1, 800, 600) };
        using var viewModel = new MapShotDirectionViewModel(new MapViewController(), new UiDispatcher(), () => surface, time) { Direction = Direction(30) };

        viewModel.ToggleCommand.Execute(null);
        surface.TurningTo = 30;
        time.Advance(MapShotDirectionViewModel.RepeatGuard - TimeSpan.FromMilliseconds(1));
        viewModel.ToggleCommand.Execute(null);
        Assert.Equal([30], surface.Turns);

        time.Advance(TimeSpan.FromMilliseconds(1));
        viewModel.ToggleCommand.Execute(null);
        Assert.Equal([30, 0], surface.Turns);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void NothingTurnsWithoutADirectionOrAMap(bool hasDirection, bool hasSurface)
    {
        using var surface = new FakeMapSurface { View = new MapViewState(true, 0, 0, 1, 800, 600) };
        using var viewModel = new MapShotDirectionViewModel(new MapViewController(), new UiDispatcher(), () => hasSurface ? surface : null)
        {
            Direction = hasDirection ? Direction(30) : null
        };

        viewModel.ToggleCommand.Execute(null);

        Assert.Empty(surface.Turns);
        Assert.Equal(hasDirection ? Visibility.Visible : Visibility.Collapsed, viewModel.Visibility);
    }

    [Fact]
    public void TheActionTextFollowsTheMap()
    {
        using var surface = new FakeMapSurface { View = new MapViewState(true, 0, 0, 1, 800, 600) };
        var controller = new MapViewController();
        controller.Attach(surface, MapTileSourceType.OpenStreetMap, MapTileSourceType.OpenStreetMap, string.Empty, 1.0, isBusy: false);
        using var viewModel = new MapShotDirectionViewModel(controller, new UiDispatcher(), () => surface) { Direction = Direction(30) };
        var changed = new List<string?>();
        viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.Equal(LocalizationService.GetString("MapShotDirection.DirectionUp"), viewModel.ActionText);

        surface.View = surface.View with { Bearing = 30 };
        surface.RaiseViewChanged();
        Assert.Equal(LocalizationService.GetString("MapShotDirection.NorthUp"), viewModel.ActionText);
        Assert.Equal([nameof(MapShotDirectionViewModel.ActionText)], changed);

        viewModel.Direction = Direction(200);
        Assert.Equal(LocalizationService.GetString("MapShotDirection.DirectionUp"), viewModel.ActionText);
    }
}
