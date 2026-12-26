using System;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MarkerFlyoutContentTests
{
    [Fact]
    public void AllKnownDetailsAreShown()
    {
        var takenAt = new DateTimeOffset(2026, 12, 27, 9, 30, 0, TimeSpan.Zero);
        var metadata = new PhotoMetadata(takenAt, "Maker", "Model", 35.5, 139.25, shotDirection: new ShotDirection(89.6, ShotDirectionReference.TrueNorth, 60));

        var content = MarkerFlyoutContent.Create("a.jpg", "1600 x 1200", metadata);

        Assert.Equal(
            new MarkerFlyoutContent(metadata.TakenAtText!, metadata.CameraSummary, LocalizationService.Format("Flyout.ShotDirection.TrueNorth", 90), "a.jpg", "1600 x 1200"),
            content);
        Assert.NotNull(content.Camera);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void UnknownDetailsAreHidden(string? resolutionText)
    {
        var content = MarkerFlyoutContent.Create("a.jpg", resolutionText, new PhotoMetadata(null, " ", null, 35.5, 139.25));

        Assert.Equal(new MarkerFlyoutContent("-", null, null, "a.jpg", null), content);
    }
}
