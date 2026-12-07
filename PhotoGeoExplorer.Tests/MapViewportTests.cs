using System;
using System.Linq;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.Services.PanZoom;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapViewportTests
{
    private const double Epsilon = 1e-6;
    private const int MaxLevel = 19;
    private const double Level10 = WebMercator.ZoomZeroResolution / 1024;

    private static MapViewport CreateSized(double centerX = 1_000_000, double centerY = 2_000_000, double? resolution = null)
    {
        var viewport = new MapViewport(MaxLevel, centerX, centerY, resolution ?? Level10);
        viewport.SetSize(800, 600);
        return viewport;
    }

    private static void AssertSameWorldPoint((double X, double Y) expected, (double X, double Y) actual)
    {
        Assert.Equal(expected.X, actual.X, Epsilon);
        Assert.Equal(expected.Y, actual.Y, Epsilon);
    }

    [Fact]
    public void StartsWithoutASizeAtTheWholeWorld()
    {
        var viewport = new MapViewport(MaxLevel);

        Assert.False(viewport.View.HasSize);
        Assert.Equal(WebMercator.ZoomZeroResolution, viewport.View.Resolution);
        Assert.Equal(MaxLevel + 1, viewport.Levels.Count);
    }

    [Theory]
    [InlineData(800, 600, true)]
    [InlineData(0, 600, false)]
    [InlineData(800, 0, false)]
    public void HasASizeOnlyWhenBothExtentsArePositive(double width, double height, bool expected)
    {
        var viewport = new MapViewport(MaxLevel);

        viewport.SetSize(width, height);

        Assert.Equal(expected, viewport.View.HasSize);
        Assert.Equal(width, viewport.View.WidthDip);
        Assert.Equal(height, viewport.View.HeightDip);
    }

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(10, -1)]
    [InlineData(double.NaN, 10)]
    [InlineData(10, double.PositiveInfinity)]
    public void RejectsAnInvalidSize(double width, double height)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new MapViewport(MaxLevel).SetSize(width, height));

    [Theory]
    // 解像度は、最も拡大した階層の半分（1 段階の拡大描画）から、階層 0 までへ丸める
    [InlineData(1e-9, WebMercator.ZoomZeroResolution / (1 << 19) / 2)]
    [InlineData(1e12, WebMercator.ZoomZeroResolution)]
    [InlineData(100.0, 100.0)]
    public void SetViewClampsTheResolution(double requested, double expected)
    {
        var viewport = CreateSized();

        viewport.SetView(0, 0, requested);

        Assert.Equal(expected, viewport.View.Resolution, Epsilon);
    }

    [Fact]
    public void SetViewClampsTheCenterToTheWorld()
    {
        var viewport = CreateSized();

        viewport.SetView(1e9, -1e9, Level10);

        Assert.Equal(WebMercator.HalfWorldExtent, viewport.View.CenterX);
        Assert.Equal(-WebMercator.HalfWorldExtent, viewport.View.CenterY);
    }

    [Theory]
    [InlineData(double.NaN, 0, 1)]
    [InlineData(0, double.PositiveInfinity, 1)]
    [InlineData(0, 0, 0)]
    [InlineData(0, 0, -1)]
    [InlineData(0, 0, double.NaN)]
    public void SetViewRejectsInvalidValues(double centerX, double centerY, double resolution)
        => Assert.Throws<ArgumentOutOfRangeException>(() => CreateSized().SetView(centerX, centerY, resolution));

    [Theory]
    [InlineData(1.0, 30, -20)]
    [InlineData(2.0, 0, 0)]
    [InlineData(0.5, 0, 0)]
    [InlineData(1.5, -40, 25)]
    public void AppliedGestureKeepsThePointUnderThePivotAtPivotPlusTranslation(double scale, double translationX, double translationY)
    {
        var viewport = CreateSized();
        var pivot = new PanZoomPoint(250, 400);
        var before = viewport.ScreenToWorld(pivot.X, pivot.Y);

        viewport.Apply(pivot, scale, translationX, translationY);

        Assert.Equal(Level10 / scale, viewport.View.Resolution, Epsilon);
        AssertSameWorldPoint(before, viewport.ScreenToWorld(pivot.X + translationX, pivot.Y + translationY));
    }

    [Fact]
    public void AppliedGestureStopsAtTheZoomLimitsAndKeepsThePivotWithTheActualScale()
    {
        var viewport = CreateSized();
        var pivot = new PanZoomPoint(250, 400);
        var before = viewport.ScreenToWorld(pivot.X, pivot.Y);

        viewport.Apply(pivot, 1e9, 10, 10);

        Assert.Equal(WebMercator.ZoomZeroResolution / (1 << 19) / 2, viewport.View.Resolution, Epsilon);
        AssertSameWorldPoint(before, viewport.ScreenToWorld(pivot.X + 10, pivot.Y + 10));
    }

    [Fact]
    public void AppliedGestureDoesNothingBeforeTheSizeIsKnown()
    {
        var viewport = new MapViewport(MaxLevel, 5, 6, Level10);

        viewport.Apply(new PanZoomPoint(10, 10), 2, 5, 5);

        Assert.Equal(5, viewport.View.CenterX);
        Assert.Equal(Level10, viewport.View.Resolution);
    }

    [Theory]
    [InlineData(double.NaN, 1, 0, 0)]
    [InlineData(10, 0, 0, 0)]
    [InlineData(10, -1, 0, 0)]
    [InlineData(10, double.NaN, 0, 0)]
    [InlineData(10, 1, double.PositiveInfinity, 0)]
    public void AppliedGestureRejectsInvalidValues(double pivotX, double scale, double translationX, double translationY)
        => Assert.Throws<ArgumentOutOfRangeException>(() => CreateSized().Apply(new PanZoomPoint(pivotX, 10), scale, translationX, translationY));

    [Theory]
    // 階層の番号が大きいほど細かい（拡大）。正の量で拡大、負の量で縮小
    [InlineData(120, 11)]
    [InlineData(-120, 9)]
    public void WheelMovesOneLevelAndKeepsThePointUnderTheAnchor(int delta, int expectedLevel)
    {
        var viewport = CreateSized();
        var anchor = new PanZoomPoint(600, 150);
        var before = viewport.ScreenToWorld(anchor.X, anchor.Y);

        var changed = viewport.ZoomByWheel(delta, anchor);

        Assert.True(changed);
        Assert.Equal(viewport.Levels[expectedLevel], viewport.View.Resolution, Epsilon);
        AssertSameWorldPoint(before, viewport.ScreenToWorld(anchor.X, anchor.Y));
    }

    [Fact]
    public void WheelDoesNothingForAZeroDeltaOrBeforeTheSizeIsKnown()
    {
        var sized = CreateSized();
        var unsized = new MapViewport(MaxLevel, 0, 0, Level10);

        Assert.False(sized.ZoomByWheel(0, new PanZoomPoint(10, 10)));
        Assert.False(unsized.ZoomByWheel(120, new PanZoomPoint(10, 10)));
        Assert.Equal(Level10, sized.View.Resolution);
    }

    [Fact]
    public void WheelStopsAtTheMostZoomedOutLevel()
    {
        var viewport = CreateSized(resolution: WebMercator.ZoomZeroResolution);

        var changed = viewport.ZoomByWheel(-120, new PanZoomPoint(10, 10));

        Assert.False(changed);
        Assert.Equal(WebMercator.ZoomZeroResolution, viewport.View.Resolution);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(7, 7)]
    [InlineData(19, 19)]
    [InlineData(-5, 0)]
    [InlineData(99, 19)]
    public void ZoomToLevelKeepsTheCenterAndClampsTheLevel(int level, int expectedLevel)
    {
        var viewport = CreateSized();

        viewport.ZoomToLevel(level);

        Assert.Equal(viewport.Levels[expectedLevel], viewport.View.Resolution, Epsilon);
        Assert.Equal(1_000_000, viewport.View.CenterX, Epsilon);
        Assert.Equal(2_000_000, viewport.View.CenterY, Epsilon);
    }

    [Fact]
    public void FitBoundsCentersTheBoxAndMakesItFitTheLongerSide()
    {
        var viewport = CreateSized();

        // 幅 80000 m・高さ 30000 m。800×600 に収めるので、幅が決め手（100 m/DIP）
        viewport.FitBounds(100_000, 200_000, 180_000, 230_000);

        Assert.Equal(140_000, viewport.View.CenterX, Epsilon);
        Assert.Equal(215_000, viewport.View.CenterY, Epsilon);
        Assert.Equal(100, viewport.View.Resolution, Epsilon);
    }

    [Fact]
    public void FitBoundsOfASinglePointKeepsTheResolution()
    {
        var viewport = CreateSized();

        viewport.FitBounds(500, 700, 500, 700);

        Assert.Equal(500, viewport.View.CenterX, Epsilon);
        Assert.Equal(700, viewport.View.CenterY, Epsilon);
        Assert.Equal(Level10, viewport.View.Resolution, Epsilon);
    }

    [Fact]
    public void FitBoundsBeforeTheSizeIsKnownIsAppliedWhenTheSizeIsSet()
    {
        var viewport = new MapViewport(MaxLevel, 0, 0, Level10);

        viewport.FitBounds(100_000, 200_000, 180_000, 230_000);
        Assert.Equal(0, viewport.View.CenterX);
        viewport.SetSize(800, 600);

        Assert.Equal(140_000, viewport.View.CenterX, Epsilon);
        Assert.Equal(100, viewport.View.Resolution, Epsilon);
    }

    [Fact]
    public void FitBoundsThatWaitedForTheSizeNotifiesTheFinalViewOnce()
    {
        var viewport = new MapViewport(MaxLevel, 0, 0, Level10);
        var notified = new System.Collections.Generic.List<MapViewState>();
        viewport.Changed += (_, _) => notified.Add(viewport.View);
        viewport.FitBounds(100_000, 200_000, 180_000, 230_000);

        viewport.SetSize(800, 600);

        var only = Assert.Single(notified);
        Assert.True(only.HasSize);
        Assert.Equal(100, only.Resolution, Epsilon);
        Assert.Equal(140_000, only.CenterX, Epsilon);
    }

    // 範囲が階層 0 でも収まらないときは、ズームの上限（階層 0）を優先し、中心だけを範囲の中心へ合わせる
    [Fact]
    public void FitBoundsLargerThanTheWorldViewStopsAtLevelZero()
    {
        var viewport = new MapViewport(MaxLevel, 0, 0, Level10);
        viewport.SetSize(800, 200);

        viewport.FitBounds(0, -19_000_000, 0, 19_000_000);

        Assert.Equal(WebMercator.ZoomZeroResolution, viewport.View.Resolution, Epsilon);
        Assert.Equal(0, viewport.View.CenterY, Epsilon);
        // 階層 0 の高さ 200 DIP が映す Y は、約 ±15,654,303 m まで
        Assert.True(viewport.View.HeightDip * viewport.View.Resolution / 2 < 19_000_000);
    }

    [Fact]
    public void CancelPendingFitKeepsTheViewWhenTheSizeIsSet()
    {
        var viewport = new MapViewport(MaxLevel, 7, 8, Level10);
        viewport.FitBounds(100_000, 200_000, 180_000, 230_000);

        viewport.CancelPendingFit();
        viewport.CancelPendingFit();
        viewport.SetSize(800, 600);

        Assert.Equal(7, viewport.View.CenterX);
        Assert.Equal(Level10, viewport.View.Resolution);
    }

    [Fact]
    public void SetViewDiscardsAFitThatWasWaitingForTheSize()
    {
        var viewport = new MapViewport(MaxLevel, 0, 0, Level10);
        viewport.FitBounds(100_000, 200_000, 180_000, 230_000);

        viewport.SetView(7, 8, Level10);
        viewport.SetSize(800, 600);

        Assert.Equal(7, viewport.View.CenterX);
        Assert.Equal(Level10, viewport.View.Resolution);
    }

    [Theory]
    [InlineData(double.NaN, 0, 1, 1)]
    [InlineData(0, 0, double.PositiveInfinity, 1)]
    [InlineData(5, 0, 1, 1)]
    [InlineData(0, 5, 1, 1)]
    public void FitBoundsRejectsInvalidBounds(double minX, double minY, double maxX, double maxY)
        => Assert.Throws<ArgumentOutOfRangeException>(() => CreateSized().FitBounds(minX, minY, maxX, maxY));

    [Fact]
    public void ScreenToWorldMapsTheCenterAndTheAxes()
    {
        var viewport = CreateSized();

        AssertSameWorldPoint((1_000_000, 2_000_000), viewport.ScreenToWorld(400, 300));
        // 右へ 100 DIP は東へ、下へ 100 DIP は南へ
        AssertSameWorldPoint((1_000_000 + (100 * Level10), 2_000_000 - (100 * Level10)), viewport.ScreenToWorld(500, 400));
    }

    [Fact]
    public void RaisesChangedOnlyWhenTheViewActuallyChanges()
    {
        var viewport = CreateSized();
        var count = 0;
        viewport.Changed += (_, _) => count++;

        viewport.SetView(1_000_000, 2_000_000, Level10);
        viewport.SetSize(800, 600);
        Assert.Equal(0, count);

        viewport.SetView(1, 2, Level10);
        viewport.Apply(new PanZoomPoint(10, 10), 2, 0, 0);
        viewport.SetSize(900, 600);
        Assert.Equal(3, count);
    }

    [Fact]
    public void LevelsAreDescendingFromTheWholeWorld()
    {
        var levels = new MapViewport(MaxLevel).Levels;

        Assert.Equal(WebMercator.ZoomZeroResolution, levels[0]);
        Assert.True(levels.Zip(levels.Skip(1), (coarse, fine) => coarse > fine).All(ok => ok));
    }
}
