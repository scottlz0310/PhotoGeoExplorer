using System;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapPaneSelectionHelperTests
{
    private static readonly WorldPoint LowerLeft = World(0, 0);
    private static readonly WorldPoint UpperRight = World(20, 20);

    private static readonly MapViewState NorthUp = new(true, 0, 0, 10_000, 800, 600);

    // 45 度傾けると、画面の上で左右に並ぶ 2 点の間は南東から北西への帯になる。緯度・経度の範囲には入る北東の写真は、画面の枠の外
    [Fact]
    public void SelectPhotosInRectangleUsesTheRectangleSeenOnATurnedScreen()
    {
        var view = NorthUp with { Bearing = 45 };
        GeoPoint At(double x, double y)
        {
            var world = MapViewProjection.ToWorld(view, x, y);
            return new GeoPoint(WebMercator.ToLatitude(world.Y), WebMercator.ToLongitude(world.X));
        }

        var inside = At(480, 310);
        var outside = At(400, 250);
        var markers = new[]
        {
            CreateMarker(inside.Latitude, inside.Longitude, CreatePhotoItem(@"C:\Photos\inside.jpg")),
            CreateMarker(outside.Latitude, outside.Longitude, CreatePhotoItem(@"C:\Photos\outside.jpg"))
        };

        var result = MapPaneSelectionHelper.SelectPhotosInRectangle(markers, view, MapViewProjection.ToWorld(view, 300, 280), MapViewProjection.ToWorld(view, 500, 320));

        Assert.Equal(@"C:\Photos\inside.jpg", Assert.Single(result).FilePath);
    }

    // 角が Web メルカトルの緯度の上限（地図の北端）を越えても、角は画面で引いた位置のまま
    [Fact]
    public void SelectPhotosInRectangleKeepsCornersBeyondTheLatitudeLimit()
    {
        var north = MapViewProjection.ToWorld(new GeoPoint(90, 0)).Y;
        var view = new MapViewState(true, 0, north, 1_000, 800, 600, Bearing: 45);
        var world = MapViewProjection.ToWorld(view, 410, 300);
        Assert.True(world.Y < north);
        Assert.True(MapViewProjection.ToWorld(view, 400, 200).Y > north);
        var markers = new[]
        {
            CreateMarker(WebMercator.ToLatitude(world.Y), WebMercator.ToLongitude(world.X), CreatePhotoItem(@"C:\Photos\a.jpg"))
        };

        var result = MapPaneSelectionHelper.SelectPhotosInRectangle(
            markers,
            view,
            MapViewProjection.ToWorld(view, 400, 200),
            MapViewProjection.ToWorld(view, 600, 400));

        Assert.Single(result);
    }

    [Fact]
    public void SelectPhotosInRectangleReturnsEmptyWhenMarkersIsNull()
    {
        var result = MapPaneSelectionHelper.SelectPhotosInRectangle(null, NorthUp, LowerLeft, UpperRight);

        Assert.Empty(result);
    }

    [Fact]
    public void SelectPhotosInRectangleReturnsUniquePhotoItemsInBounds()
    {
        var first = CreatePhotoItem(@"C:\Photos\a.jpg");
        var duplicateWithDifferentCase = CreatePhotoItem(@"C:\Photos\A.JPG");
        var second = CreatePhotoItem(@"C:\Photos\b.jpg");
        var outOfBounds = CreatePhotoItem(@"C:\Photos\c.jpg");

        var markers = new[]
        {
            CreateMarker(10, 10, first),
            CreateMarker(15, 15, duplicateWithDifferentCase),
            CreateMarker(20, 20, second),
            CreateMarker(80, 80, outOfBounds)
        };

        var result = MapPaneSelectionHelper.SelectPhotosInRectangle(markers, NorthUp, LowerLeft, UpperRight);

        Assert.Collection(
            result,
            item => Assert.Equal(first.FilePath, item.FilePath),
            item => Assert.Equal(second.FilePath, item.FilePath));
    }

    [Fact]
    public void SelectPhotosInRectangleIncludesBoundaryPoints()
    {
        var markers = new[]
        {
            CreateMarker(0, 0, CreatePhotoItem(@"C:\Photos\min.jpg")),
            CreateMarker(20, 20, CreatePhotoItem(@"C:\Photos\max.jpg"))
        };

        var result = MapPaneSelectionHelper.SelectPhotosInRectangle(markers, NorthUp, LowerLeft, UpperRight);

        Assert.Equal(2, result.Count);
    }

    [Theory]
    [InlineData(0, 0, 20, 20)]
    [InlineData(20, 20, 0, 0)]
    [InlineData(0, 20, 20, 0)]
    [InlineData(20, 0, 0, 20)]
    public void SelectPhotosInRectangleAcceptsCornersInAnyOrder(
        double latitude1,
        double longitude1,
        double latitude2,
        double longitude2)
    {
        var markers = new[] { CreateMarker(10, 10, CreatePhotoItem(@"C:\Photos\a.jpg")) };

        var result = MapPaneSelectionHelper.SelectPhotosInRectangle(
            markers,
            NorthUp,
            World(latitude1, longitude1),
            World(latitude2, longitude2));

        Assert.Single(result);
    }

    [Theory]
    [InlineData(10, 25)]
    [InlineData(25, 10)]
    [InlineData(-1, 10)]
    [InlineData(10, -1)]
    public void SelectPhotosInRectangleExcludesMarkersOutsideOnEitherAxis(double latitude, double longitude)
    {
        var markers = new[] { CreateMarker(latitude, longitude, CreatePhotoItem(@"C:\Photos\a.jpg")) };

        var result = MapPaneSelectionHelper.SelectPhotosInRectangle(markers, NorthUp, LowerLeft, UpperRight);

        Assert.Empty(result);
    }

    [Fact]
    public void IsPointerMovementWithinThresholdReturnsTrueWhenWithinLimit()
    {
        var start = new Windows.Foundation.Point(100, 100);
        var current = new Windows.Foundation.Point(106, 94);

        var result = MapPaneSelectionHelper.IsPointerMovementWithinThreshold(start, current);

        Assert.True(result);
    }

    [Fact]
    public void IsPointerMovementWithinThresholdReturnsFalseWhenExceedingLimit()
    {
        var start = new Windows.Foundation.Point(100, 100);
        var current = new Windows.Foundation.Point(106.1, 100);

        var result = MapPaneSelectionHelper.IsPointerMovementWithinThreshold(start, current);

        Assert.False(result);
    }

    [Fact]
    public void IsPointerMovementWithinThresholdThrowsWhenThresholdIsNegative()
    {
        var start = new Windows.Foundation.Point(0, 0);
        var current = new Windows.Foundation.Point(0, 0);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            MapPaneSelectionHelper.IsPointerMovementWithinThreshold(start, current, -1));
    }

    private static WorldPoint World(double latitude, double longitude) => MapViewProjection.ToWorld(new GeoPoint(latitude, longitude));

    private static PhotoItem CreatePhotoItem(string filePath)
    {
        return new PhotoItem(
            filePath,
            sizeBytes: 1024,
            modifiedAt: DateTimeOffset.Now,
            isFolder: false,
            thumbnailPath: null,
            pixelWidth: 4000,
            pixelHeight: 3000);
    }

    private static MapMarker CreateMarker(double latitude, double longitude, PhotoItem photoItem)
    {
        var metadata = new PhotoMetadata(DateTimeOffset.UtcNow, null, null, latitude, longitude);
        return new MapMarker(latitude, longitude, photoItem, metadata, PinImagePath: null);
    }
}
