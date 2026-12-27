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

    private static SkiaMapSurface CreateSized(TimeProvider? time = null, double width = 800, double height = 600)
    {
        var surface = new SkiaMapSurface(time);
        surface.SetSize(width, height);
        return surface;
    }

    [Theory]
    [InlineData(470, 300)]
    [InlineData(683, 266)]
    [InlineData(1920, 900)]
    public void InitialViewFitsTheWorldToTheSurfaceWidth(double width, double height)
    {
        using var surface = CreateSized(width: width, height: height);

        Assert.Equal(2 * WebMercator.HalfWorldExtent, surface.View.Resolution * width, Epsilon);
        Assert.Equal(0, surface.View.CenterX, Epsilon);
        Assert.Equal(0, surface.View.CenterY, Epsilon);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ClearingMarkersBeforeTheSizeIsKnownKeepsTheInitialView(bool showMarkersFirst, bool showEmptyList)
    {
        using var surface = new SkiaMapSurface();
        if (showMarkersFirst)
        {
            surface.ShowMarkers([CreateMarker(35.681236, 139.767125), CreateMarker(34.702485, 135.495951)]);
        }

        if (showEmptyList)
        {
            surface.ShowMarkers(Array.Empty<MapMarker>());
        }
        else
        {
            surface.ClearMarkers();
        }

        surface.SetSize(800, 600);

        Assert.Equal(2 * WebMercator.HalfWorldExtent, surface.View.Resolution * 800, Epsilon);
        Assert.Equal(0, surface.View.CenterX, Epsilon);
        Assert.Equal(0, surface.View.CenterY, Epsilon);
    }

    [Fact]
    public void InitialViewStopsAtTheMostZoomedOutLevelForANarrowSurface()
    {
        using var surface = CreateSized(width: 200, height: 200);

        Assert.Equal(WebMercator.ZoomLevelResolutions(SkiaMapSurface.MaxLevel)[0], surface.View.Resolution, Epsilon);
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
        using var surface = CreateSized(width: 800, height: 600);
        var below = CreateMarker(35.681236, 139.767125, "a.png");
        var above = CreateMarker(35.681236, 139.767125, "b.png");
        surface.ShowMarkers([below, above]);
        surface.SetView(WebMercator.FromLongitude(139.767125), WebMercator.FromLatitude(35.681236), 1);

        // 位置は表示面の中央 (400, 300)。ピンはその上に描く
        Assert.Same(above, surface.FindMarkerAt(400, 290));
        Assert.Null(surface.FindMarkerAt(400, 340));
        Assert.Null(surface.FindMarkerAt(100, 100));
    }

    private static MapMarker CreateConeMarker(bool showsViewCone = true, bool hasDirection = true)
    {
        var direction = hasDirection ? new ShotDirection(0, ShotDirectionReference.TrueNorth, 60) : null;
        return CreateMarker(0, 0, "a.png") with
        {
            Metadata = new PhotoMetadata(DateTimeOffset.UtcNow, null, null, 0, 0, shotDirection: direction),
            ShowsViewCone = showsViewCone
        };
    }

    [Theory]
    [InlineData(true, true, true, 230, true)]
    // ピンと重なる部分は、ピンを優先する
    [InlineData(true, true, true, 290, false)]
    [InlineData(true, true, true, 340, false)]
    [InlineData(false, true, true, 230, false)]
    [InlineData(true, false, true, 230, false)]
    [InlineData(true, true, false, 230, false)]
    public void AViewConeIsHitWhereItIsDrawnOutsideThePin(
        bool surfaceShowsCones, bool markerShowsCone, bool hasDirection, double y, bool expected)
    {
        using var surface = CreateSized(width: 800, height: 600);
        surface.ShowMarkers([CreateConeMarker(markerShowsCone, hasDirection)]);
        surface.SetView(0, 0, 1);
        surface.ShowsViewCones = surfaceShowsCones;

        Assert.Equal(expected, surface.HitsViewCone(400, y));
    }

    [Fact]
    public void TheAttributionLinkOverAViewConeComesFirst()
    {
        using var surface = CreateSized(width: 800, height: 600);
        using var background = new RaisingBackground();
        surface.ShowMarkers([CreateConeMarker()]);
        surface.ReplaceBackground(background);
        var (left, top, right, bottom) = MapAttributionLayout.GetLinkRect(MapAttributionLayout.PlaceLinks(surface.Attribution!)[0], 800, 600);
        var (x, y) = ((left + right) / 2, (top + bottom) / 2);

        // 撮影位置を、リンクの 60 論理ピクセル下に置く
        surface.SetView(400 - x, y + 60 - 300, 1);

        Assert.False(surface.HitsViewCone(x, y));
        Assert.True(surface.HitsViewCone(x, top - 2));
    }

    [Fact]
    public void TheTargetBearingIsWhereTheMapStopsTurning()
    {
        using var surface = CreateSized(width: 800, height: 600);
        Assert.Equal(0, surface.TargetBearing);

        surface.TurnTo(30);

        Assert.Equal(0, surface.View.Bearing);
        Assert.Equal(30, surface.TargetBearing);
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

    // 低い表示面では範囲の 1 割の余白がピンの高さ（32）に足りないので、頭が上端で切れないことを確かめる
    [Theory]
    [InlineData(800, 200)]
    [InlineData(450, 270)]
    [InlineData(400, 600)]
    public void ShowMarkersKeepsEveryPinInsideTheView(double width, double height)
    {
        using var surface = new SkiaMapSurface();
        surface.SetSize(width, height);

        surface.ShowMarkers([CreateMarker(35.681236, 139.767125), CreateMarker(34.702485, 139.767125)]);

        foreach (var marker in surface.Markers)
        {
            var y = (height / 2) - ((WebMercator.FromLatitude(marker.Latitude) - surface.View.CenterY) / surface.View.Resolution);
            Assert.InRange(y, MarkerHitTester.PinSize, height);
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
        var time = new ManualTimestampProvider();
        using var surface = CreateSized(time);
        surface.SetView(1_000, 2_000, 100);
        surface.LockPan();

        surface.ApplyGesture(new PanZoomPoint(10, 10), 2, 50, 50);
        surface.ZoomByWheel(120, new PanZoomPoint(10, 10));
        while (surface.AdvanceAnimation())
        {
            time.Advance(TimeSpan.FromMilliseconds(50));
        }

        Assert.Equal(1_000, surface.View.CenterX, Epsilon);
        Assert.Equal(2_000, surface.View.CenterY, Epsilon);
        Assert.True(surface.View.Resolution < 50);

        surface.RestorePan();
        surface.ApplyGesture(new PanZoomPoint(10, 10), 1, 50, 0);
        Assert.NotEqual(1_000, surface.View.CenterX);
    }

    // 速いドラッグ: 10 ミリ秒ごとに 20 論理ピクセル（2,000／秒）動かして離す
    private static void DragFast(SkiaMapSurface surface, ManualTimestampProvider time, double startX = 100)
    {
        for (var i = 0; i < 8; i++)
        {
            surface.ApplyGesture(new PanZoomPoint(startX + (i * 20), 300), 1, 0, 0);
            time.Advance(TimeSpan.FromMilliseconds(10));
        }
    }

    [Fact]
    public void ReleasingAFastDragSlidesTheMapAndRaisesAnimationStarted()
    {
        var time = new ManualTimestampProvider();
        using var surface = CreateSized(time);
        surface.SetView(1_000, 2_000, 10);
        var started = 0;
        surface.AnimationStarted += (_, _) => started++;
        DragFast(surface, time);
        var afterDrag = surface.View;

        surface.CompleteGesture();

        Assert.Equal(1, started);
        time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.True(surface.AdvanceAnimation());
        Assert.NotEqual(afterDrag.CenterX, surface.View.CenterX);
        time.Advance(TimeSpan.FromSeconds(2));
        Assert.False(surface.AdvanceAnimation());
    }

    [Fact]
    public void ReleasingASlowDragDoesNotSlide()
    {
        var time = new ManualTimestampProvider();
        using var surface = CreateSized(time);
        var started = 0;
        surface.AnimationStarted += (_, _) => started++;
        for (var i = 0; i < 8; i++)
        {
            surface.ApplyGesture(new PanZoomPoint(100 + (i * 2), 300), 1, 0, 0);
            time.Advance(TimeSpan.FromMilliseconds(10));
        }

        surface.CompleteGesture();

        Assert.Equal(0, started);
        Assert.False(surface.AdvanceAnimation());
    }

    [Fact]
    public void ADragWhilePanIsLockedDoesNotSlideEvenAfterThePanIsRestored()
    {
        var time = new ManualTimestampProvider();
        using var surface = CreateSized(time);
        var started = 0;
        surface.AnimationStarted += (_, _) => started++;
        surface.LockPan();
        DragFast(surface, time);

        // 矩形選択は、ボタンを離すとパンの停止を解いてから操作の終了が届く
        surface.RestorePan();
        surface.CompleteGesture();

        Assert.Equal(0, started);
    }

    [Fact]
    public void AFastDragAfterALockedOneSlidesAgain()
    {
        var time = new ManualTimestampProvider();
        using var surface = CreateSized(time);
        var started = 0;
        surface.AnimationStarted += (_, _) => started++;
        surface.LockPan();
        DragFast(surface, time);
        surface.RestorePan();
        surface.CompleteGesture();

        DragFast(surface, time);
        surface.CompleteGesture();

        Assert.Equal(1, started);
    }

    [Fact]
    public void ATouchDuringASlideStopsItInPlace()
    {
        var time = new ManualTimestampProvider();
        using var surface = CreateSized(time);
        surface.SetView(1_000, 2_000, 10);
        DragFast(surface, time);
        surface.CompleteGesture();
        time.Advance(TimeSpan.FromMilliseconds(50));
        _ = surface.AdvanceAnimation();

        surface.ApplyGesture(new PanZoomPoint(300, 300), 1, 0, 0);
        var stopped = surface.View;
        time.Advance(TimeSpan.FromSeconds(1));

        Assert.False(surface.AdvanceAnimation());
        Assert.Equal(stopped, surface.View);
    }

    [Fact]
    public void SettingTheViewStopsARunningMotion()
    {
        var time = new ManualTimestampProvider();
        using var surface = CreateSized(time);
        surface.SetView(1_000, 2_000, 10);
        surface.ZoomByWheel(120, new PanZoomPoint(400, 300));

        surface.SetView(5_000, 6_000, 20);
        time.Advance(TimeSpan.FromSeconds(1));

        Assert.False(surface.AdvanceAnimation());
        Assert.Equal(5_000, surface.View.CenterX, Epsilon);
        Assert.Equal(20, surface.View.Resolution, Epsilon);
    }

    [Fact]
    public void TheWheelZoomsOverTimeAndRaisesAnimationStarted()
    {
        var time = new ManualTimestampProvider();
        using var surface = CreateSized(time);
        surface.SetView(1_000, 2_000, WebMercator.ZoomZeroResolution / 1024);
        var started = 0;
        surface.AnimationStarted += (_, _) => started++;
        var viewChanged = 0;
        surface.ViewChanged += (_, _) => viewChanged++;
        var before = surface.View.Resolution;

        surface.ZoomByWheel(120, new PanZoomPoint(100, 100));

        Assert.Equal(1, started);
        Assert.Equal(before, surface.View.Resolution);
        time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.True(surface.AdvanceAnimation());
        Assert.InRange(surface.View.Resolution, before / 2, before);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(surface.AdvanceAnimation());
        Assert.Equal(before / 2, surface.View.Resolution, Epsilon);
        Assert.True(viewChanged >= 2);
    }

    [Fact]
    public void DisposingStopsARunningMotion()
    {
        var time = new ManualTimestampProvider();
        var surface = CreateSized(time);
        surface.ZoomByWheel(120, new PanZoomPoint(100, 100));

        surface.Dispose();

        Assert.False(surface.AdvanceAnimation());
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

        surface.ShowSelectionRectangle(new WorldPoint(1, 2), new WorldPoint(3, 4));
        Assert.Equal((new WorldPoint(1, 2), new WorldPoint(3, 4)), surface.SelectionRectangle);

        surface.ClearSelectionRectangle();
        surface.ClearSelectionRectangle();

        Assert.Null(surface.SelectionRectangle);
        Assert.Equal(2, invalidated);
    }

    [Fact]
    public void ReplaceBackgroundAcceptsOnlySkiaBackgrounds()
    {
        using var surface = CreateSized();
        using var background = new RaisingBackground();

        surface.ReplaceBackground(background);

        Assert.Same(background, surface.Background);
        Assert.Throws<ArgumentException>(() => surface.ReplaceBackground(new ForeignBackground()));
    }

    [Fact]
    public void RepaintsOnlyWhenTheViewConeVisibilityChanges()
    {
        using var surface = new SkiaMapSurface();
        var invalidated = 0;
        surface.Invalidated += (_, _) => invalidated++;

        Assert.True(surface.ShowsViewCones);
        surface.ShowsViewCones = true;
        Assert.Equal(0, invalidated);

        surface.ShowsViewCones = false;
        Assert.False(surface.ShowsViewCones);
        Assert.Equal(1, invalidated);
    }

    [Fact]
    public void TheAttributionFollowsWhetherAreaBoundariesAreShown()
    {
        using var surface = CreateSized();
        using var background = new RaisingBackground();
        Assert.Null(surface.Attribution);
        surface.ReplaceBackground(background);
        var invalidated = 0;
        surface.Invalidated += (_, _) => invalidated++;
        var layer = new AreaBoundaryLayer([new PhotoGeoExplorer.Services.AreaBoundary("01", [])], null);

        Assert.False(surface.Attribution!.ShowsAreaBoundaries);
        surface.AreaBoundaries = layer;
        surface.AreaBoundaries = layer;

        Assert.True(surface.Attribution!.ShowsAreaBoundaries);
        Assert.Equal(1, invalidated);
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

    // 操作: W=拡大のノッチ、w=縮小のノッチ、F=補間を終わりまで進める、H=補間を途中まで進める、P=ピンチ、D=ドラッグ、C=指を離す、V=視点を直接指定。
    // 通知の回数は、拡大・縮小が終わった回数と一致する
    [Theory]
    [InlineData("D", false, 0)]
    [InlineData("DC", false, 0)]
    [InlineData("W", true, 0)]
    [InlineData("WH", true, 0)]
    [InlineData("WF", false, 1)]
    [InlineData("WWF", false, 1)]
    [InlineData("Ww", false, 1)]
    [InlineData("WD", false, 1)]
    [InlineData("WV", false, 1)]
    [InlineData("P", true, 0)]
    [InlineData("PD", true, 0)]
    [InlineData("PC", false, 1)]
    [InlineData("PPC", false, 1)]
    [InlineData("PCDC", false, 1)]
    [InlineData("PV", false, 1)]
    [InlineData("PVP", true, 1)]
    [InlineData("PW", true, 0)]
    [InlineData("PWF", false, 1)]
    public void IsZoomingUntilTheZoomEndsAndThenAsksForARepaint(string operations, bool zooming, int ended)
    {
        ArgumentNullException.ThrowIfNull(operations);
        var time = new ManualTimestampProvider();
        using var surface = CreateSized(time);
        // ズーム段階ちょうどから始める。逆向きのノッチで、目標がいまの解像度へ戻る
        surface.SetView(0, 0, WebMercator.ZoomZeroResolution / 1024);
        var notified = 0;
        surface.Invalidated += (_, _) => notified++;
        var center = new PanZoomPoint(400, 300);

        foreach (var operation in operations)
        {
            switch (operation)
            {
                case 'W':
                    surface.ZoomByWheel(120, center);
                    break;
                case 'w':
                    surface.ZoomByWheel(-120, center);
                    break;
                case 'F':
                    time.Advance(TimeSpan.FromSeconds(2));
                    surface.AdvanceAnimation();
                    break;
                case 'H':
                    time.Advance(TimeSpan.FromMilliseconds(100));
                    surface.AdvanceAnimation();
                    break;
                case 'P':
                    surface.ApplyGesture(center, 1.1, 0, 0);
                    break;
                case 'D':
                    surface.ApplyGesture(center, 1, 10, 0);
                    break;
                case 'C':
                    surface.CompleteGesture();
                    break;
                default:
                    surface.SetView(1_000, 1_000, 50);
                    break;
            }
        }

        Assert.Equal(zooming, surface.Zooming is not null);
        Assert.Equal(ended, notified);
    }

    [Theory]
    [InlineData(120)]
    [InlineData(-120)]
    public void TheWheelDestinationIsTheViewTheAnimationEndsAt(int wheelDelta)
    {
        var time = new ManualTimestampProvider();
        using var surface = CreateSized(time);
        surface.SetView(0, 0, WebMercator.ZoomZeroResolution / 1024);

        surface.ZoomByWheel(wheelDelta, new PanZoomPoint(100, 100));
        var destination = surface.Zooming?.Destination;
        time.Advance(TimeSpan.FromSeconds(2));
        surface.AdvanceAnimation();

        Assert.Equal(surface.View, destination);
    }

    // 指を離した通知が届かなくても、取得が止まったままにならない
    [Theory]
    [InlineData("SetView")]
    [InlineData("ShowMarker")]
    [InlineData("ShowMarkers")]
    [InlineData("AbandonPinch")]
    public void ThePinchIsForgottenWithoutCompleteGesture(string operation)
    {
        using var surface = CreateSized();
        surface.ApplyGesture(new PanZoomPoint(400, 300), 1.1, 0, 0);

        switch (operation)
        {
            case "SetView":
                surface.SetView(1_000, 1_000, 50);
                break;
            case "ShowMarker":
                surface.ShowMarker(CreateMarker(35, 139), 10);
                break;
            case "ShowMarkers":
                surface.ShowMarkers([CreateMarker(35, 139)]);
                break;
            default:
                surface.AbandonPinch();
                break;
        }

        Assert.Null(surface.Zooming);
    }

    [Fact]
    public void TheWheelAfterAPinchHasADestination()
    {
        using var surface = CreateSized(new ManualTimestampProvider());
        surface.SetView(0, 0, WebMercator.ZoomZeroResolution / 1024);
        surface.ApplyGesture(new PanZoomPoint(400, 300), 1.1, 0, 0);

        surface.ZoomByWheel(120, new PanZoomPoint(400, 300));

        Assert.NotNull(surface.Zooming?.Destination);
    }

    [Fact]
    public void APinchHasNoDestinationEvenWhenItInterruptsTheWheel()
    {
        using var surface = CreateSized(new ManualTimestampProvider());
        surface.SetView(0, 0, WebMercator.ZoomZeroResolution / 1024);
        surface.ZoomByWheel(120, new PanZoomPoint(400, 300));

        surface.ApplyGesture(new PanZoomPoint(400, 300), 1.1, 0, 0);

        Assert.Equal(new MapZooming(Destination: null), surface.Zooming);
    }

    // 回すだけのジェスチャーは、終えるまで操作の途中として扱う。階層は変わらないので、行き先はいまの視点
    [Fact]
    public void ATurningGestureIsInProgressAtTheCurrentViewUntilItCompletes()
    {
        using var surface = CreateSized(new ManualTimestampProvider());
        surface.SetView(0, 0, WebMercator.ZoomZeroResolution / 1024);
        var invalidatedCount = 0;
        surface.Invalidated += (_, _) => invalidatedCount++;

        surface.ApplyGesture(new PanZoomPoint(400, 300), 1, 0, 0, rotation: 30);

        Assert.Equal(new MapZooming(surface.View), surface.Zooming);
        Assert.Equal(0, invalidatedCount);

        surface.CompleteGesture();

        Assert.Null(surface.Zooming);
        Assert.Equal(1, invalidatedCount);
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

        public void Draw(SkiaSharp.SKCanvas canvas, MapViewState view, double pixelDensity, MapZooming? zooming = null)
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

    [Fact]
    public void GesturesAndTurnsChangeTheBearingUnlessPanningIsLocked()
    {
        using var surface = CreateSized();

        surface.ApplyGesture(new PanZoomPoint(400, 300), 1, 0, 0, rotation: 30);
        Assert.Equal(330, surface.View.Bearing, 1e-9);

        var started = 0;
        surface.AnimationStarted += (_, _) => started++;
        surface.LockPan();
        surface.ApplyGesture(new PanZoomPoint(400, 300), 1, 0, 0, rotation: 30);
        surface.TurnTo(0);
        Assert.Equal(330, surface.View.Bearing, 1e-9);
        Assert.Equal(0, started);

        surface.RestorePan();
        surface.TurnBy(15);
        Assert.Equal(1, started);
    }

    [Fact]
    public void TiltingAddsToTheTargetAndResetReturnsBothTurnAndTilt()
    {
        var time = new ManualTimestampProvider();
        using var surface = CreateSized(time, width: 800, height: 600);
        surface.ApplyOrbit(30, 10);
        surface.CompleteGesture();
        Assert.Equal((30, 10), (surface.View.Bearing, surface.View.Pitch));

        surface.TiltBy(15);
        surface.TiltBy(15);
        Assert.Equal(40, surface.Zooming!.Value.Destination!.Value.Pitch);
        surface.TiltBy(15);
        Assert.Equal(MapViewProjection.MaxPitch, surface.Zooming!.Value.Destination!.Value.Pitch);

        surface.ResetOrientation();
        var destination = surface.Zooming!.Value.Destination!.Value;
        Assert.Equal((0, 0), (destination.Bearing, destination.Pitch));
    }

    [Fact]
    public void AnOrbitDragIsInProgressUntilItCompletesAndStaysWithinTheTiltRange()
    {
        using var surface = CreateSized(width: 800, height: 600);

        surface.ApplyOrbit(-10, 80);
        Assert.Equal((350, MapViewProjection.MaxPitch), (surface.View.Bearing, surface.View.Pitch));
        Assert.Equal(new MapZooming(surface.View), surface.Zooming);

        surface.CompleteGesture();
        Assert.Null(surface.Zooming);
        surface.ApplyOrbit(0, -80);
        Assert.Equal(0, surface.View.Pitch);
    }

    [Fact]
    public void TheOrientationDoesNotChangeWhilePanningIsLockedOrBeforeTheSizeIsKnown()
    {
        using var surface = CreateSized(width: 800, height: 600);
        surface.LockPan();
        surface.ApplyOrbit(10, 10);
        surface.TiltBy(15);
        surface.ResetOrientation();
        Assert.Equal((0, 0), (surface.View.Bearing, surface.View.Pitch));
        Assert.Null(surface.Zooming);

        using var unsized = new SkiaMapSurface();
        unsized.ApplyOrbit(10, 10);
        Assert.Equal(0, unsized.View.Pitch);
    }
}
