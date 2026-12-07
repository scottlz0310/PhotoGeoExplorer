using System;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class FlingVelocityTrackerTests
{
    private static readonly TimeSpan Ten = TimeSpan.FromMilliseconds(10);

    // 10 ms ごとに stepX・stepY ずつ動かした 6 回の記録から、速さ（論理ピクセル／秒）を求める
    [Theory]
    [InlineData(30.0, 0.0, true, 3000.0, 0.0)]
    [InlineData(-30.0, 0.0, true, -3000.0, 0.0)]
    [InlineData(0.0, 20.0, true, 0.0, 2000.0)]
    [InlineData(10.0, 0.0, false, 0.0, 0.0)]
    [InlineData(2.0, 0.0, false, 0.0, 0.0)]
    public void ReturnsTheSpeedOnlyWhenItExceedsTheMinimum(double stepX, double stepY, bool expectedFling, double expectedX, double expectedY)
    {
        var (tracker, _) = Drag(stepX, stepY);

        Assert.Equal(expectedFling, tracker.TryGetVelocity(out var vx, out var vy));
        Assert.Equal(expectedX, vx, 1e-6);
        Assert.Equal(expectedY, vy, 1e-6);
    }

    // 閾値ちょうどは滑らせない（超えたときだけ）
    [Fact]
    public void DoesNotSlideAtExactlyTheMinimumSpeed()
    {
        var (tracker, _) = Drag(FlingVelocityTracker.MinVelocity / 100, 0);

        Assert.False(tracker.TryGetVelocity(out _, out _));
    }

    [Fact]
    public void ClampsTheSpeedToTheMaximumKeepingTheDirection()
    {
        // 3,000 と 4,000 の合成で 5,000。上限 4,000 へ丸めると、向きを保って 2,400 と 3,200
        var (tracker, _) = Drag(30, 40);

        Assert.True(tracker.TryGetVelocity(out var vx, out var vy));
        Assert.Equal(2400.0, vx, 1e-6);
        Assert.Equal(3200.0, vy, 1e-6);
        Assert.Equal(FlingVelocityTracker.MaxVelocity, Math.Sqrt((vx * vx) + (vy * vy)), 1e-6);
    }

    [Fact]
    public void ForgetsMotionThatEndedLongBeforeTheRelease()
    {
        var (tracker, clock) = Drag(30, 0);

        // 止まったまま窓（0.2 秒）より長く待ってから離すと、滑らない
        clock.Advance(TimeSpan.FromMilliseconds(300));

        Assert.False(tracker.TryGetVelocity(out _, out _));
    }

    [Fact]
    public void NeedsAtLeastTwoEventsAndSomeElapsedTime()
    {
        var clock = new ManualTimestampProvider();
        var tracker = new FlingVelocityTracker(clock);
        Assert.False(tracker.TryGetVelocity(out _, out _));

        tracker.AddEvent(0, 0);
        Assert.False(tracker.TryGetVelocity(out _, out _));

        // 同じ時刻の 2 回は、経過時間が 0 で速さを求められない（0 での割り算で非数にならない）
        tracker.AddEvent(500, 0);
        Assert.False(tracker.TryGetVelocity(out var vx, out var vy));
        Assert.Equal(0, vx);
        Assert.Equal(0, vy);
    }

    [Fact]
    public void RestartForgetsTheFormerGesture()
    {
        var (tracker, _) = Drag(30, 0);
        Assert.True(tracker.TryGetVelocity(out _, out _));

        tracker.Restart();

        Assert.False(tracker.TryGetVelocity(out _, out _));
    }

    [Fact]
    public void RejectsANullTimeProvider()
        => Assert.Throws<ArgumentNullException>(() => new FlingVelocityTracker(null!));

    // 長い操作では古い記録を捨て、離す直前の速さを使う
    [Fact]
    public void UsesOnlyTheRecentMotionOfALongGesture()
    {
        var clock = new ManualTimestampProvider();
        var tracker = new FlingVelocityTracker(clock);
        var x = 0.0;
        for (var step = 0; step < 100; step++)
        {
            x += step < 70 ? -30 : 20;
            tracker.AddEvent(x, 0);
            clock.Advance(Ten);
        }

        // 窓（0.2 秒）の端の区間は数えないので、右へ 20 ずつの 19 区間を 0.2 秒で割る。左へ動いた分は混ざらない
        Assert.True(tracker.TryGetVelocity(out var velocityX, out _));
        Assert.Equal(19 * 20 / 0.2, velocityX, 1e-6);
    }

    private static (FlingVelocityTracker Tracker, ManualTimestampProvider Clock) Drag(double stepX, double stepY)
    {
        var clock = new ManualTimestampProvider();
        var tracker = new FlingVelocityTracker(clock);
        for (var step = 0; step < 6; step++)
        {
            tracker.AddEvent(100 + (step * stepX), 100 + (step * stepY));
            clock.Advance(Ten);
        }

        // 最後の記録の直後（10 ms 後）に離したことにする
        return (tracker, clock);
    }
}
