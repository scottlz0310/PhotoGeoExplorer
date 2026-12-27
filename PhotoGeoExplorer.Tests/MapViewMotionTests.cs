using System;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.Services.PanZoom;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapViewMotionTests
{
    private const double Epsilon = 1e-6;
    private const int MaxLevel = 19;
    private const double Level10 = WebMercator.ZoomZeroResolution / 1024;
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(16);

    private sealed class Harness
    {
        internal Harness(double? resolution = null, bool sized = true)
        {
            Viewport = new MapViewport(MaxLevel, 1_000_000, 2_000_000, resolution ?? Level10);
            if (sized)
            {
                Viewport.SetSize(800, 600);
            }

            Motion = new MapViewMotion(Viewport, Time);
        }

        internal ManualTimestampProvider Time { get; } = new();

        internal MapViewport Viewport { get; }

        internal MapViewMotion Motion { get; }

        internal void Run(TimeSpan duration)
        {
            var elapsed = TimeSpan.Zero;
            while (elapsed < duration)
            {
                Time.Advance(Tick);
                elapsed += Tick;
                if (!Motion.Advance())
                {
                    break;
                }
            }
        }
    }

    [Theory]
    // 階層の番号が大きいほど細かい（拡大）。正の量で拡大、負の量で縮小
    [InlineData(120, 11)]
    [InlineData(-120, 9)]
    public void AWheelNotchZoomsOneLevelOverSixHundredMillisecondsKeepingTheAnchorInPlace(int delta, int expectedLevel)
    {
        var harness = new Harness();
        var anchor = new PanZoomPoint(600, 150);
        var before = harness.Viewport.ScreenToWorld(anchor.X, anchor.Y);

        Assert.True(harness.Motion.StartWheelZoom(delta, anchor));
        Assert.True(harness.Motion.IsRunning);
        Assert.Equal(Level10, harness.Viewport.View.Resolution);

        for (var i = 0; i < 20; i++)
        {
            harness.Time.Advance(TimeSpan.FromMilliseconds(30));
            _ = harness.Motion.Advance();
            var during = harness.Viewport.ScreenToWorld(anchor.X, anchor.Y);
            Assert.Equal(before.X, during.X, Epsilon);
            Assert.Equal(before.Y, during.Y, Epsilon);
        }

        Assert.False(harness.Motion.Advance());
        Assert.False(harness.Motion.IsRunning);
        Assert.Equal(harness.Viewport.Levels[expectedLevel], harness.Viewport.View.Resolution, Epsilon);
    }

    [Fact]
    public void TheWheelEasesOutSoMostOfTheZoomHappensEarly()
    {
        var harness = new Harness();
        _ = harness.Motion.StartWheelZoom(120, new PanZoomPoint(400, 300));

        harness.Time.Advance(TimeSpan.FromMilliseconds(300));
        Assert.True(harness.Motion.Advance());

        // 半分の時間で、QuarticOut は 93.75% 進む。解像度は Level10 から Level11（半分）へ
        var expected = Level10 + ((Level10 / 2 - Level10) * 0.9375);
        Assert.Equal(expected, harness.Viewport.View.Resolution, Epsilon);
    }

    [Fact]
    public void ANotchDuringTheTransitionAddsAnotherLevelToThePreviousTarget()
    {
        var harness = new Harness();
        var anchor = new PanZoomPoint(250, 450);
        var before = harness.Viewport.ScreenToWorld(anchor.X, anchor.Y);
        _ = harness.Motion.StartWheelZoom(120, anchor);
        harness.Time.Advance(TimeSpan.FromMilliseconds(100));
        _ = harness.Motion.Advance();

        Assert.True(harness.Motion.StartWheelZoom(120, anchor));
        harness.Run(TimeSpan.FromSeconds(2));

        Assert.Equal(harness.Viewport.Levels[12], harness.Viewport.View.Resolution, Epsilon);
        var after = harness.Viewport.ScreenToWorld(anchor.X, anchor.Y);
        Assert.Equal(before.X, after.X, Epsilon);
        Assert.Equal(before.Y, after.Y, Epsilon);
    }

    [Fact]
    public void ANotchAfterTheTransitionIsOverStartsFromTheCurrentLevel()
    {
        var harness = new Harness();
        _ = harness.Motion.StartWheelZoom(120, new PanZoomPoint(400, 300));
        harness.Run(TimeSpan.FromSeconds(1));

        _ = harness.Motion.StartWheelZoom(120, new PanZoomPoint(400, 300));
        harness.Run(TimeSpan.FromSeconds(1));

        Assert.Equal(harness.Viewport.Levels[12], harness.Viewport.View.Resolution, Epsilon);
    }

    [Fact]
    public void AReverseNotchRightAfterTheStartCancelsOutAndStopsTheTransition()
    {
        var harness = new Harness();
        var anchor = new PanZoomPoint(400, 300);
        var before = harness.Viewport.View;
        Assert.True(harness.Motion.StartWheelZoom(120, anchor));

        // まだ 1 度も進めていない（解像度は開始のまま）うちに、逆向きに 1 ノッチ
        Assert.False(harness.Motion.StartWheelZoom(-120, anchor));

        Assert.False(harness.Motion.IsRunning);
        harness.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(harness.Motion.Advance());
        Assert.Equal(before, harness.Viewport.View);
    }

    [Fact]
    public void CancelStopsInPlaceAndTheNextNotchCountsFromTheCurrentResolution()
    {
        var harness = new Harness();
        _ = harness.Motion.StartWheelZoom(120, new PanZoomPoint(400, 300));
        harness.Time.Advance(TimeSpan.FromMilliseconds(100));
        _ = harness.Motion.Advance();
        var stopped = harness.Viewport.View;

        harness.Motion.Cancel();

        Assert.False(harness.Motion.IsRunning);
        Assert.False(harness.Motion.Advance());
        Assert.Equal(stopped, harness.Viewport.View);

        // 前の目標（階層 11）でなく、止まった解像度（階層 10 と 11 の間）の 1 段階先へ向かう。吸着で、階層 11 に近ければ階層 11 になる
        Assert.True(harness.Motion.StartWheelZoom(120, new PanZoomPoint(400, 300)));
        harness.Run(TimeSpan.FromSeconds(1));
        Assert.True(harness.Viewport.View.Resolution < stopped.Resolution / 1.5);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(120, false)]
    public void TheWheelDoesNothingForAZeroNotchOrBeforeTheSizeIsKnown(int delta, bool sized)
    {
        var harness = new Harness(sized: sized);
        var before = harness.Viewport.View;

        Assert.False(harness.Motion.StartWheelZoom(delta, new PanZoomPoint(10, 10)));

        Assert.False(harness.Motion.IsRunning);
        Assert.Equal(before, harness.Viewport.View);
    }

    [Fact]
    public void TheWheelDoesNothingAtTheMostZoomedOutLevel()
    {
        var harness = new Harness(resolution: WebMercator.ZoomZeroResolution);

        Assert.False(harness.Motion.StartWheelZoom(-120, new PanZoomPoint(10, 10)));
        Assert.False(harness.Motion.IsRunning);
    }

    [Fact]
    public void AFlingMovesTheViewAgainstTheFingerAndStopsAfterItsDuration()
    {
        var harness = new Harness();
        var start = harness.Viewport.View;

        // 指が右下へ。地図は指と同じ向きに動くので、中心は左上（X は減り、Y は増える）へ寄る
        Assert.True(harness.Motion.StartFling(3000, 2000));
        Assert.True(harness.Motion.IsRunning);
        harness.Run(TimeSpan.FromSeconds(2));

        Assert.False(harness.Motion.IsRunning);
        Assert.Equal(Level10, harness.Viewport.View.Resolution);
        Assert.True(FlingMotion.TryCreate(3000, 2000, MapViewMotion.FlingMaxDuration, out var expected));
        var (dx, dy) = expected.OffsetAt(expected.Duration);
        Assert.Equal(start.CenterX - (dx * Level10), harness.Viewport.View.CenterX, 1e-3);
        Assert.Equal(start.CenterY + (dy * Level10), harness.Viewport.View.CenterY, 1e-3);
    }

    [Fact]
    public void AFlingReachesTheSameEndRegardlessOfTheFrameInterval()
    {
        var fine = new Harness();
        var coarse = new Harness();
        _ = fine.Motion.StartFling(2500, -1500);
        _ = coarse.Motion.StartFling(2500, -1500);

        for (var i = 0; i < 400; i++)
        {
            fine.Time.Advance(TimeSpan.FromMilliseconds(5));
            _ = fine.Motion.Advance();
        }

        for (var i = 0; i < 20; i++)
        {
            coarse.Time.Advance(TimeSpan.FromMilliseconds(100));
            _ = coarse.Motion.Advance();
        }

        Assert.Equal(fine.Viewport.View.CenterX, coarse.Viewport.View.CenterX, 1e-3);
        Assert.Equal(fine.Viewport.View.CenterY, coarse.Viewport.View.CenterY, 1e-3);
    }

    [Fact]
    public void ASlowFlingDoesNotStartAndOnlyOneMotionRunsAtATime()
    {
        var harness = new Harness();

        Assert.False(harness.Motion.StartFling(50, 0));
        Assert.False(harness.Motion.IsRunning);

        Assert.True(harness.Motion.StartWheelZoom(120, new PanZoomPoint(400, 300)));
        Assert.True(harness.Motion.StartFling(3000, 0));
        harness.Run(TimeSpan.FromSeconds(2));

        // 慣性が補間を置き換えたので、解像度は変わらない
        Assert.Equal(Level10, harness.Viewport.View.Resolution);
    }

    [Fact]
    public void AWheelNotchReplacesARunningFling()
    {
        var harness = new Harness();
        _ = harness.Motion.StartFling(3000, 0);
        harness.Time.Advance(TimeSpan.FromMilliseconds(50));
        _ = harness.Motion.Advance();
        var centerAfterFling = harness.Viewport.View.CenterX;

        Assert.True(harness.Motion.StartWheelZoom(120, new PanZoomPoint(400, 300)));
        harness.Run(TimeSpan.FromSeconds(1));

        // 慣性の続きは動かない（補間は、画面の中心の基準で、中心を動かさない）
        Assert.Equal(centerAfterFling, harness.Viewport.View.CenterX, Epsilon);
        Assert.Equal(harness.Viewport.Levels[11], harness.Viewport.View.Resolution, Epsilon);
    }

    [Fact]
    public void AdvanceDoesNothingWhileIdle()
    {
        var harness = new Harness();
        var before = harness.Viewport.View;

        Assert.False(harness.Motion.Advance());

        Assert.Equal(before, harness.Viewport.View);
    }

    [Fact]
    public void RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new MapViewMotion(null!, TimeProvider.System));
        Assert.Throws<ArgumentNullException>(() => new MapViewMotion(new MapViewport(MaxLevel), null!));
    }

    [Fact]
    public void WheelZoomKeepsThePointUnderThePointerOnATurnedMap()
    {
        var viewport = new MapViewport(19, 1_000_000, 2_000_000, 100);
        viewport.SetSize(800, 600);
        viewport.SetBearing(50);
        var motion = new MapViewMotion(viewport, TimeProvider.System);
        var before = viewport.ScreenToWorld(100, 500);

        Assert.True(motion.StartWheelZoom(120, new PanZoomPoint(100, 500)));
        viewport.SetView(motion.TransitionTarget!.Value.CenterX, motion.TransitionTarget.Value.CenterY, motion.TransitionTarget.Value.Resolution);

        var after = viewport.ScreenToWorld(100, 500);
        Assert.Equal(before.X, after.X, 1e-6);
        Assert.Equal(before.Y, after.Y, 1e-6);
        Assert.Equal(50, viewport.View.Bearing);
    }

    [Theory]
    // 近い側へ回す。350 度から北へは 10 度だけ、時計回りに進む
    [InlineData(350, 0, 350, 360)]
    [InlineData(20, 0, 0, 20)]
    [InlineData(5, -10, 350, 360)]
    public void TurningTakesTheShorterWayAndKeepsTheCenter(double from, double to, double min, double max)
    {
        var harness = new Harness();
        harness.Viewport.SetBearing(from);
        var before = harness.Viewport.View;

        Assert.True(harness.Motion.StartTurn(to));
        harness.Run(MapViewMotion.TurnDuration / 2);
        Assert.InRange(harness.Viewport.View.Bearing, min, max);
        Assert.NotEqual(from, harness.Viewport.View.Bearing);

        harness.Run(TimeSpan.FromSeconds(1));
        var after = harness.Viewport.View;
        Assert.Equal(MapViewProjection.NormalizeBearing(to), after.Bearing, 1e-9);
        Assert.Equal((before.CenterX, before.CenterY, before.Resolution), (after.CenterX, after.CenterY, after.Resolution));
        Assert.False(harness.Motion.StartTurn(to));
    }

    // 回している途中のホイールは、向きの行き先を引き継ぐ。逆も同じ
    [Fact]
    public void TurningAndWheelZoomContinueEachOther()
    {
        var harness = new Harness();
        Assert.True(harness.Motion.StartTurn(90));
        harness.Run(Tick);
        Assert.True(harness.Motion.StartWheelZoom(120, new PanZoomPoint(100, 100)));
        var target = harness.Motion.TransitionTarget!.Value;
        Assert.Equal(90, target.Bearing);

        harness.Run(Tick);
        Assert.True(harness.Motion.StartTurn(0));
        Assert.Equal(target.Resolution, harness.Motion.TransitionTarget!.Value.Resolution);

        harness.Run(TimeSpan.FromSeconds(1));
        Assert.Equal(0, harness.Viewport.View.Bearing, 1e-9);
        Assert.Equal(target.Resolution, harness.Viewport.View.Resolution, 1e-9);
    }

    [Fact]
    public void TiltingKeepsTheCenterAndStopsAtTheLimit()
    {
        var harness = new Harness();
        var before = harness.Viewport.View;

        Assert.True(harness.Motion.StartTilt(80));
        harness.Run(MapViewMotion.TurnDuration / 2);
        Assert.InRange(harness.Viewport.View.Pitch, 1, MapViewProjection.MaxPitch - 0.001);

        harness.Run(TimeSpan.FromSeconds(1));
        Assert.Equal(before with { Pitch = MapViewProjection.MaxPitch }, harness.Viewport.View);
        Assert.False(harness.Motion.StartTilt(80));
        Assert.True(harness.Motion.StartTilt(-10));
        harness.Run(TimeSpan.FromSeconds(1));
        Assert.Equal(before, harness.Viewport.View);
    }

    [Fact]
    public void TiltingDoesNothingBeforeTheSizeIsKnown()
        => Assert.False(new Harness(sized: false).Motion.StartTilt(45));

    // 傾けている途中の回転・ホイールは、傾きの行き先を引き継ぐ。ホイールを逆へ回して相殺しても、半端な傾きで止まらない
    [Fact]
    public void TiltingContinuesThroughTurningAndWheelZoom()
    {
        var harness = new Harness();
        Assert.True(harness.Motion.StartTilt(45));
        harness.Run(Tick);
        Assert.True(harness.Motion.StartTurn(90));
        harness.Run(Tick);
        Assert.True(harness.Motion.StartWheelZoom(120, new PanZoomPoint(100, 100)));
        Assert.Equal((90, 45), (harness.Motion.TransitionTarget!.Value.Bearing, harness.Motion.TransitionTarget!.Value.Pitch));
        Assert.True(harness.Motion.StartWheelZoom(-120, new PanZoomPoint(100, 100)));

        harness.Run(TimeSpan.FromSeconds(1));
        Assert.Equal(90, harness.Viewport.View.Bearing, 1e-9);
        Assert.Equal(45, harness.Viewport.View.Pitch, 1e-9);
        Assert.Equal(Level10, harness.Viewport.View.Resolution, 1e-9);
    }

    [Fact]
    public void WheelZoomKeepsThePointUnderThePointerOnATiltedMap()
    {
        var harness = new Harness();
        harness.Viewport.SetBearing(30);
        harness.Viewport.SetPitch(45);
        var anchor = harness.Viewport.ScreenToWorld(200, 50);

        Assert.True(harness.Motion.StartWheelZoom(120, new PanZoomPoint(200, 50)));
        for (var i = 0; i < 40; i++)
        {
            harness.Run(Tick);
            var (x, y) = MapViewProjection.ToScreen(harness.Viewport.View, anchor);
            Assert.Equal(200, x, 1e-3);
            Assert.Equal(50, y, 1e-3);
        }

        Assert.Equal(Level10 / 2, harness.Viewport.View.Resolution, 1e-9);
    }
}
