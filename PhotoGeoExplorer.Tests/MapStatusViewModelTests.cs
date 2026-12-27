using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public class MapStatusViewModelTests
{
    [Fact]
    public void TheCardIsHiddenAndAvoidsTheDefaultBackgroundAttributionAtFirst()
    {
        var status = new MapStatusViewModel();

        Assert.Equal(Visibility.Collapsed, status.Visibility);
        Assert.Equal(string.Empty, status.Title);
        Assert.Equal(string.Empty, status.Detail);
        Assert.Equal(
            new Thickness(8, 8, 8, MapAttributionLayout.GetReservedHeight(MapBackgroundCatalog.Default)),
            status.PanelMargin);
    }

    public static TheoryData<string, string, string> Messages => new()
    {
        { nameof(MapStatusViewModel.ShowInitializationFailed), "MapStatus.InitFailedTitle", "MapStatus.SeeLogDetail" },
        { nameof(MapStatusViewModel.ShowPhotoNotSelected), "MapStatus.SelectPhotoTitle", "MapStatus.SelectPhotoDetail" },
        { nameof(MapStatusViewModel.ShowLocationMissing), "MapStatus.LocationMissingTitle", "MapStatus.LocationMissingSelectionDetail" }
    };

    [Theory]
    [MemberData(nameof(Messages))]
    public void EachMessageShowsItsTitleAndDetailUntilHidden(string message, string titleKey, string detailKey)
    {
        var status = new MapStatusViewModel();

        Show(status, message);

        Assert.Equal(Visibility.Visible, status.Visibility);
        Assert.Equal(LocalizationService.GetString(titleKey), status.Title);
        Assert.Equal(LocalizationService.GetString(detailKey), status.Detail);
        Assert.Equal(Symbol.Map, status.Icon);

        status.Hide();

        Assert.Equal(Visibility.Collapsed, status.Visibility);
    }

    [Fact]
    public void ChangesAreNotifiedOnlyWhenTheValueChanges()
    {
        var status = new MapStatusViewModel();
        var notified = new List<string?>();
        status.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        status.ShowPhotoNotSelected();
        status.ShowPhotoNotSelected();
        status.Hide();

        Assert.Equal(
            [
                nameof(MapStatusViewModel.Title),
                nameof(MapStatusViewModel.Detail),
                nameof(MapStatusViewModel.Visibility),
                nameof(MapStatusViewModel.Visibility)
            ],
            notified);
    }

    [Theory]
    [InlineData(MapTileSourceType.GsiPhoto, 89)]
    [InlineData(MapTileSourceType.GsiPale, 38)]
    [InlineData(MapTileSourceType.MapboxSatellite, 35)]
    internal void TheCardAvoidsTheAttributionOfTheDisplayedBackground(MapTileSourceType displayedSource, double expectedBottom)
    {
        var status = new MapStatusViewModel();

        status.AvoidAttribution(displayedSource, showsAreaBoundaries: false);
        Assert.Equal(new Thickness(8, 8, 8, expectedBottom), status.PanelMargin);

        status.AvoidAttribution(displayedSource, showsAreaBoundaries: true);
        Assert.True(status.PanelMargin.Bottom > expectedBottom);
    }

    private static void Show(MapStatusViewModel status, string message)
    {
        Action show = message switch
        {
            nameof(MapStatusViewModel.ShowInitializationFailed) => status.ShowInitializationFailed,
            nameof(MapStatusViewModel.ShowPhotoNotSelected) => status.ShowPhotoNotSelected,
            nameof(MapStatusViewModel.ShowLocationMissing) => status.ShowLocationMissing,
            _ => throw new ArgumentOutOfRangeException(nameof(message), message, null)
        };
        show();
    }
}
