using System;
using System.Collections.Generic;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.Services.PanZoom;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class SkiaMapSurfaceTests
{
    private const double Epsilon = 1e-6;

    private static SkiaMapSurface CreateSized(double width = 800, double height = 600)
    {
        var surface = new SkiaMapSurface();
        surface.SetSize(width, height);
        return surface;
    }

    private static MapMarker CreateMarker(double latitude, double longitude, string? pinPath = null)
        => new(
            latitude,
            longitude,
            new PhotoItem(@"C:\Photos\a.jpg", 100, DateTimeOffset.UtcNow, isFolder: false),
            new PhotoMetadata(DateTimeOffset.UtcNow, null, null, latitude, longitude),
            pinPath);

    [Fact]
    public void FindMarkerAtReturnsTheMarkerUnderTheTapAndTheTopmostWhenTheyOverlap()
    {
        using var surface = CreateSized(800, 600);
        var below = CreateMarker(35.681236, 139.767125, "a.png");
        var above = CreateMarker(35.681236, 139.767125, "b.png");
        surface.ShowMarkers([below, above]);
        surface.SetView(WebMercator.FromLongitude(139.767125), WebMercator.FromLatitude(35.681236), 1);

        // 位置は表示面の中央 (400, 300)。ピンはその上に描く
        Assert.Same(above, surface.FindMarkerAt(400, 290));
        Assert.Null(surface.FindMarkerAt(400, 340));
        Assert.Null(surface.FindMarkerAt(100, 100));
    }

    [Fact]
    public void FindMarkerAtReturnsNullWithoutMarkers()
    {
        using var surface = CreateSized();

        Assert.Null(surface.FindMarkerAt(400, 300));
    }

    [Fact]
    public void ViewReflectsTheSizeAndRaisesViewChanged()
    {
        using var surface = new SkiaMapSurface();
        var raised = 0;
        surface.ViewChanged += (_, _) => raised++;

        surface.SetSize(800, 600);

        Assert.True(surface.View.HasSize);
        Assert.Equal(800, surface.View.WidthDip);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void SetViewMovesTheViewWithinTheZoomRange()
    {
        using var surface = CreateSized();

        surface.SetView(1_000_000, 2_000_000, 1e-9);

        Assert.Equal(1_000_000, surface.View.CenterX, Epsilon);
        Assert.Equal(WebMercator.ZoomZeroResolution / (1 << SkiaMapSurface.MaxLevel) / 2, surface.View.Resolution, Epsilon);
    }

    [Fact]
    public void ShowMarkerCentersOnItAtTheRequestedLevelAndClampsTheLevel()
    {
        using var surface = CreateSized();
        var marker = CreateMarker(35.681236, 139.767125);

        surface.ShowMarker(marker, 14);

        Assert.Same(marker, Assert.Single(surface.Markers));
        Assert.Equal(WebMercator.FromLongitude(139.767125), surface.View.CenterX, Epsilon);
        Assert.Equal(WebMercator.FromLatitude(35.681236), surface.View.CenterY, Epsilon);
        Assert.Equal(WebMercator.ZoomZeroResolution / (1 << 14), surface.View.Resolution, Epsilon);

        surface.ShowMarker(marker, 99);
        Assert.Equal(WebMercator.ZoomZeroResolution / (1 << SkiaMapSurface.MaxLevel), surface.View.Resolution, Epsilon);
    }

    [Fact]
    public void ShowMarkersFitsAllOfThemWithPadding()
    {
        using var surface = CreateSized();
        var tokyo = CreateMarker(35.681236, 139.767125);
        var osaka = CreateMarker(34.702485, 135.495951);

        surface.ShowMarkers([tokyo, osaka]);

        Assert.Equal(2, surface.Markers.Count);
        foreach (var marker in surface.Markers)
        {
            var x = ((WebMercator.FromLongitude(marker.Longitude) - surface.View.CenterX) / surface.View.Resolution) + (surface.View.WidthDip / 2);
            var y = (surface.View.HeightDip / 2) - ((WebMercator.FromLatitude(marker.Latitude) - surface.View.CenterY) / surface.View.Resolution);
            Assert.InRange(x, 0, surface.View.WidthDip);
            Assert.InRange(y, 0, surface.View.HeightDip);
        }
    }

    [Fact]
    public void ShowMarkersWithOnePointZoomsInAroundIt()
    {
        using var surface = CreateSized();

        surface.ShowMarkers([CreateMarker(35.0, 139.0)]);

        Assert.Equal(WebMercator.FromLongitude(139.0), surface.View.CenterX, Epsilon);
        // 余白 500 m の範囲（1000 m）が 600 DIP の高さに収まる解像度
        Assert.True(surface.View.Resolution < 5);
    }

    [Fact]
    public void ShowMarkersWithNoneKeepsTheViewAndClearMarkersEmptiesTheList()
    {
        using var surface = CreateSized();
        surface.SetView(5, 6, 100);

        surface.ShowMarkers(Array.Empty<MapMarker>());
        Assert.Equal(5, surface.View.CenterX, Epsilon);

        surface.ShowMarker(CreateMarker(1, 2), 3);
        surface.ClearMarkers();
        Assert.Empty(surface.Markers);
    }

    // 大きさの確定前に複数写真を選んで外したら、確定時に外した写真の位置へ動かない
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClearingMarkersBeforeTheSizeIsKnownCancelsThePendingFit(bool showEmptyList)
    {
        using var surface = new SkiaMapSurface();
        surface.SetView(5, 6, 100);
        surface.ShowMarkers([CreateMarker(35.681236, 139.767125), CreateMarker(34.702485, 135.495951)]);

        if (showEmptyList)
        {
            surface.ShowMarkers(Array.Empty<MapMarker>());
        }
        else
        {
            surface.ClearMarkers();
        }

        surface.SetSize(800, 600);

        Assert.Equal(5, surface.View.CenterX, Epsilon);
        Assert.Equal(100, surface.View.Resolution, Epsilon);
    }

    [Fact]
    public void TryGetGeoPositionConvertsTheScreenCenterBackToTheCenter()
    {
        using var surface = CreateSized();
        surface.SetView(WebMercator.FromLongitude(139.767125), WebMercator.FromLatitude(35.681236), 10);

        Assert.True(surface.TryGetGeoPosition(400, 300, out var position));

        Assert.Equal(35.681236, position.Latitude, 1e-6);
        Assert.Equal(139.767125, position.Longitude, 1e-6);
    }

    [Fact]
    public void GestureMovesTheViewAndKeepsThePointUnderThePivot()
    {
        using var surface = CreateSized();
        surface.SetView(0, 0, 100);
        surface.TryGetGeoPosition(300, 200, out var before);

        surface.ApplyGesture(new PanZoomPoint(300, 200), 2, 40, -30);

        surface.TryGetGeoPosition(340, 170, out var after);
        Assert.Equal(before.Latitude, after.Latitude, 1e-6);
        Assert.Equal(before.Longitude, after.Longitude, 1e-6);
        Assert.Equal(50, surface.View.Resolution, Epsilon);
    }

    [Fact]
    public void WhilePanIsLockedAGestureZoomsAroundTheCenterWithoutMoving()
    {
        using var surface = CreateSized();
        surface.SetView(1_000, 2_000, 100);
        surface.LockPan();

        surface.ApplyGesture(new PanZoomPoint(10, 10), 2, 50, 50);
        surface.ZoomByWheel(120, new PanZoomPoint(10, 10));

        Assert.Equal(1_000, surface.View.CenterX, Epsilon);
        Assert.Equal(2_000, surface.View.CenterY, Epsilon);
        Assert.True(surface.View.Resolution < 50);

        surface.RestorePan();
        surface.ApplyGesture(new PanZoomPoint(10, 10), 1, 50, 0);
        Assert.NotEqual(1_000, surface.View.CenterX);
    }

    [Fact]
    public void WheelAndGestureDoNothingBeforeTheSizeIsKnown()
    {
        using var surface = new SkiaMapSurface();
        var before = surface.View;

        surface.ApplyGesture(new PanZoomPoint(10, 10), 2, 5, 5);
        surface.ZoomByWheel(120, new PanZoomPoint(10, 10));

        Assert.Equal(before, surface.View);
    }

    [Fact]
    public void SelectionRectangleIsKeptUntilCleared()
    {
        using var surface = CreateSized();
        var invalidated = 0;
        surface.Invalidated += (_, _) => invalidated++;

        surface.ShowSelectionRectangle(new GeoPoint(1, 2), new GeoPoint(3, 4));
        Assert.Equal((new GeoPoint(1, 2), new GeoPoint(3, 4)), surface.SelectionRectangle);

        surface.ClearSelectionRectangle();
        surface.ClearSelectionRectangle();

        Assert.Null(surface.SelectionRectangle);
        Assert.Equal(2, invalidated);
    }

    [Fact]
    public void ReplaceBackgroundAcceptsOnlySkiaBackgrounds()
    {
        using var surface = CreateSized();
        using var background = new SkiaPlaceholderBackground(MapTileSourceType.OpenStreetMap, "OSM");

        surface.ReplaceBackground(background);

        Assert.Same(background, surface.Background);
        Assert.Throws<ArgumentException>(() => surface.ReplaceBackground(new ForeignBackground()));
    }

    [Fact]
    public void RelaysTheBackgroundsInvalidationUntilItIsReplacedOrTheSurfaceIsDisposed()
    {
        var surface = CreateSized();
        using var first = new RaisingBackground();
        using var second = new RaisingBackground();
        var invalidated = 0;
        surface.Invalidated += (_, _) => invalidated++;

        surface.ReplaceBackground(first);
        invalidated = 0;
        first.RaiseInvalidated();
        Assert.Equal(1, invalidated);

        surface.ReplaceBackground(second);
        invalidated = 0;
        first.RaiseInvalidated();
        Assert.Equal(0, invalidated);
        second.RaiseInvalidated();
        Assert.Equal(1, invalidated);

        surface.Dispose();
        second.RaiseInvalidated();
        Assert.Equal(1, invalidated);
    }

    [Fact]
    public void FromRejectsASurfaceOfAnotherEngine()
    {
        using var skia = new SkiaMapSurface();

        Assert.Null(SkiaMapSurface.From(null));
        Assert.Same(skia, SkiaMapSurface.From(skia));
        Assert.Throws<ArgumentException>(() => SkiaMapSurface.From(new FakeMapSurface()));
    }

    [Fact]
    public void PixelDensityIsStored()
    {
        using var surface = new SkiaMapSurface();

        surface.PixelDensity = 1.5;

        Assert.Equal(1.5, surface.PixelDensity);
    }

    private sealed class RaisingBackground : ISkiaMapBackground
    {
        public MapTileSourceType SourceType => MapTileSourceType.OpenStreetMap;

        public string AttributionText => string.Empty;

        public bool IsBusy => false;

        public event EventHandler? BusyChanged
        {
            add { }
            remove { }
        }

        public event EventHandler? Invalidated;

        public event EventHandler? FrameRendered
        {
            add { }
            remove { }
        }

        internal void RaiseInvalidated() => Invalidated?.Invoke(this, EventArgs.Empty);

        public void Draw(SkiaSharp.SKCanvas canvas, MapViewState view, double pixelDensity)
        {
        }

        public void OnFramePainted()
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class ForeignBackground : IMapBackground
    {
        public MapTileSourceType SourceType => MapTileSourceType.OpenStreetMap;

        public string AttributionText => string.Empty;

        public bool IsBusy => false;

        public event EventHandler? BusyChanged
        {
            add { }
            remove { }
        }

        public event EventHandler? FrameRendered
        {
            add { }
            remove { }
        }

        public void Dispose()
        {
        }
    }
}
