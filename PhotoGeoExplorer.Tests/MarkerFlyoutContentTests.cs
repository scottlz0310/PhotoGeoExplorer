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
        var photo = CreatePhoto(1600, 1200);

        var content = MarkerFlyoutContent.Create(photo, metadata);

        Assert.Equal(
            new MarkerFlyoutContent(metadata.TakenAtText!, metadata.CameraSummary, LocalizationService.Format("Flyout.ShotDirection.TrueNorth", 90), "a.jpg", photo.ResolutionText),
            content);
        Assert.NotNull(content.Camera);
        Assert.NotNull(content.Resolution);
    }

    [Fact]
    public void UnknownDetailsAreHidden()
    {
        var content = MarkerFlyoutContent.Create(CreatePhoto(null, null), new PhotoMetadata(null, " ", null, 35.5, 139.25));

        Assert.Equal(new MarkerFlyoutContent("-", null, null, "a.jpg", null), content);
    }

    private static PhotoItem CreatePhoto(int? width, int? height)
        => new(@"C:\Photos\a.jpg", sizeBytes: 1, DateTimeOffset.UnixEpoch, isFolder: false, thumbnailPath: null, width, height);
}
