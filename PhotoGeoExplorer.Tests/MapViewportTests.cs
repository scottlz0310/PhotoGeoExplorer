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

    private static void AssertSameWorldPoint(WorldPoint expected, WorldPoint actual)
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

    [Theory]
    // 地図上の余白の方が大きい: (30000 + 2×6000) / 600
    [InlineData(800, 600, 6_000, 40, 70)]
    // 画面上の間隔の方が大きい: 30000 / (200 − 2×40)
    [InlineData(800, 200, 3_000, 40, 250)]
    // 表示面が狭いときは、間隔を各辺 4 分の 1 までに抑える: 30000 / (100 / 2)
    [InlineData(800, 100, 0, 80, 600)]
    public void FitBoundsKeepsTheLargerOfThePaddingAndTheScreenMargin(
        double width, double height, double padding, double minMargin, double expected)
    {
        var viewport = new MapViewport(MaxLevel, 0, 0, Level10);
        viewport.SetSize(width, height);

        viewport.FitBounds(100_000, 200_000, 130_000, 230_000, padding, minMargin);

        Assert.Equal(expected, viewport.View.Resolution, Epsilon);
        Assert.Equal(215_000, viewport.View.CenterY, Epsilon);
    }

    [Fact]
    public void FitBoundsBeforeTheSizeIsKnownKeepsTheScreenMargin()
    {
        var viewport = new MapViewport(MaxLevel, 0, 0, Level10);

        viewport.FitBounds(100_000, 200_000, 130_000, 230_000, 3_000, 40);
        viewport.SetSize(800, 200);

        Assert.Equal(250, viewport.View.Resolution, Epsilon);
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

    [Theory]
    // ほかに指定が無ければ初期の範囲、範囲合わせがあればそちら、位置の指定があればどちらも使わない
    [InlineData(false, false, 0)]
    [InlineData(true, false, 140_000)]
    [InlineData(false, true, 7)]
    public void InitialBoundsApplyOnlyWhenNothingElseWasRequested(bool fitBounds, bool setView, double expectedCenterX)
    {
        var viewport = new MapViewport(MaxLevel);
        viewport.SetInitialBounds(-1_000_000, 0, 1_000_000, 0);
        if (fitBounds)
        {
            viewport.FitBounds(100_000, 200_000, 180_000, 230_000);
        }

        if (setView)
        {
            viewport.SetView(7, 8, Level10);
        }

        viewport.SetSize(800, 600);

        Assert.Equal(expectedCenterX, viewport.View.CenterX, Epsilon);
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

        AssertSameWorldPoint(new WorldPoint(1_000_000, 2_000_000), viewport.ScreenToWorld(400, 300));
        // 右へ 100 DIP は東へ、下へ 100 DIP は南へ
        AssertSameWorldPoint(new WorldPoint(1_000_000 + (100 * Level10), 2_000_000 - (100 * Level10)), viewport.ScreenToWorld(500, 400));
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

    [Theory]
    [InlineData(0, 0)]
    [InlineData(370, 10)]
    [InlineData(-90, 270)]
    [InlineData(-360, 0)]
    [InlineData(-1e-20, 0)]
    public void SetBearingKeepsTheCenterAndWrapsTheAngle(double bearing, double expected)
    {
        var viewport = CreateSized();
        var before = viewport.View;

        viewport.SetBearing(bearing);

        Assert.Equal(before with { Bearing = expected }, viewport.View);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void SetBearingRejectsNonFiniteValues(double bearing)
        => Assert.Throws<ArgumentOutOfRangeException>(() => CreateSized().SetBearing(bearing));

    // 指の動きは画面の向きで受ける。東を上にした地図を右へ引くと、中心は北へ移る
    [Fact]
    public void DraggingATurnedMapMovesItInTheDirectionOfTheScreen()
    {
        var viewport = CreateSized();
        viewport.SetBearing(90);

        viewport.Apply(new PanZoomPoint(400, 300), 1, 100, 0);

        Assert.Equal(1_000_000, viewport.View.CenterX, Epsilon);
        Assert.Equal(2_000_000 + (100 * Level10), viewport.View.CenterY, Epsilon);
    }

    [Fact]
    public void ZoomingATurnedMapKeepsThePointUnderThePivot()
    {
        var viewport = CreateSized();
        viewport.SetBearing(35);
        var before = viewport.ScreenToWorld(250, 400);

        viewport.Apply(new PanZoomPoint(250, 400), 1.5, -40, 25);

        AssertSameWorldPoint(before, viewport.ScreenToWorld(210, 425));
        Assert.Equal(35, viewport.View.Bearing);
    }

    // 東西に長い範囲は、東を上にすると画面の縦に収める
    [Theory]
    [InlineData(0, 100)]
    [InlineData(90, 80_000d / 600)]
    public void FitBoundsUsesTheSpanAsSeenOnTheScreen(double bearing, double expectedResolution)
    {
        var viewport = CreateSized();
        viewport.SetBearing(bearing);

        viewport.FitBounds(0, 0, 80_000, 1_000);

        Assert.Equal(expectedResolution, viewport.View.Resolution, Epsilon);
        Assert.Equal(bearing, viewport.View.Bearing);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(135)]
    [InlineData(300)]
    public void EveryCornerOfTheFittedBoundsIsOnTheTurnedScreen(double bearing)
    {
        var viewport = CreateSized();
        viewport.SetBearing(bearing);

        viewport.FitBounds(0, 0, 80_000, 30_000);

        foreach (var corner in new WorldPoint[] { new(0, 0), new(80_000, 0), new(0, 30_000), new(80_000, 30_000) })
        {
            var (x, y) = MapViewProjection.ToScreen(viewport.View, corner);
            Assert.InRange(x, -Epsilon, 800 + Epsilon);
            Assert.InRange(y, -Epsilon, 600 + Epsilon);
        }
    }

    [Theory]
    [InlineData(30, 30)]
    [InlineData(-5, 0)]
    [InlineData(80, 45)]
    public void SetPitchKeepsTheCenterAndClampsTheAngle(double pitch, double expected)
    {
        var viewport = CreateSized();
        var before = viewport.View;

        viewport.SetPitch(pitch);

        Assert.Equal(before with { Pitch = expected }, viewport.View);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void SetPitchRejectsNonFiniteValues(double pitch)
        => Assert.Throws<ArgumentOutOfRangeException>(() => CreateSized().SetPitch(pitch));

    // 引いた地点は、傾いた地図でも指について動く
    [Fact]
    public void DraggingATiltedMapKeepsThePointUnderThePointer()
    {
        var viewport = CreateSized();
        viewport.SetBearing(60);
        viewport.SetPitch(45);
        var grabbed = viewport.ScreenToWorld(300, 100);

        viewport.Apply(new PanZoomPoint(300, 100), 1, 120, 250);

        AssertSameWorldPoint(grabbed, viewport.ScreenToWorld(420, 350));
    }

    // どの角も縁からの間隔を保って写り、無駄に広くもならない（どれか 1 つの角は、ちょうど間隔の位置に来る）
    [Theory]
    [InlineData(0, 100_000, 50_000)]
    [InlineData(35, 100_000, 50_000)]
    [InlineData(90, 10_000, 200_000)]
    [InlineData(200, 200_000, 10_000)]
    public void FittedBoundsFillATiltedScreenInsideTheMargin(double bearing, double width, double height)
    {
        const double margin = 40;
        var viewport = CreateSized();
        viewport.SetBearing(bearing);
        viewport.SetPitch(45);

        viewport.FitBounds(-width / 2, -height / 2, width / 2, height / 2, minMarginDip: margin);

        var view = viewport.View;
        var gaps = new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }
            .Select(corner => MapViewProjection.ToScreen(view, new WorldPoint(corner.Item1 * width / 2, corner.Item2 * height / 2)))
            .Select(p => Math.Min(Math.Min(p.X, view.WidthDip - p.X), Math.Min(p.Y, view.HeightDip - p.Y)))
            .ToList();
        Assert.Equal(margin, gaps.Min(), 1e-6);
    }
}
