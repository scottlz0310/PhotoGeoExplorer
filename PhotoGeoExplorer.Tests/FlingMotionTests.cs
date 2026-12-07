using System;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class FlingMotionTests
{
    private static readonly TimeSpan MaxDuration = TimeSpan.FromMilliseconds(1000);

    private static FlingMotion Create(double velocityX, double velocityY, TimeSpan? maxDuration = null)
    {
        Assert.True(FlingMotion.TryCreate(velocityX, velocityY, maxDuration ?? MaxDuration, out var motion));
        return motion;
    }

    [Theory]
    // 滑る時間は 速さ／10 ミリ秒。上限で打ち切る
    [InlineData(2000, 0, 200)]
    [InlineData(1200, 1600, 200)]
    [InlineData(-4000, 0, 400)]
    [InlineData(20000, 0, 1000)]
    public void SlidesForASpeedProportionalTimeUpToTheLimit(double velocityX, double velocityY, double expectedMilliseconds)
        => Assert.Equal(expectedMilliseconds, Create(velocityX, velocityY).Duration.TotalMilliseconds, 1e-9);

    [Theory]
    // 速さが 100 未満
    [InlineData(99, 0, 1000)]
    [InlineData(0, 0, 1000)]
    // 滑る時間が 16 ミリ秒未満
    [InlineData(150, 0, 1000)]
    // 上限が 16 ミリ秒未満
    [InlineData(2000, 0, 15)]
    [InlineData(double.NaN, 0, 1000)]
    [InlineData(0, double.PositiveInfinity, 1000)]
    public void DoesNotSlideForASlowOrInvalidFlingOrATinyLimit(double velocityX, double velocityY, double maxMilliseconds)
        => Assert.False(FlingMotion.TryCreate(velocityX, velocityY, TimeSpan.FromMilliseconds(maxMilliseconds), out _));

    [Fact]
    public void SlidesTheWholeDistanceOfTheSpeedTimesTheDurationTimesTwoOverPi()
    {
        var motion = Create(3000, -1000);

        var (x, y) = motion.OffsetAt(motion.Duration);

        var factor = motion.Duration.TotalSeconds * 2 / Math.PI;
        Assert.Equal(3000 * factor, x, 1e-9);
        Assert.Equal(-1000 * factor, y, 1e-9);
    }

    [Fact]
    public void StartsAtZeroKeepsMovingForwardAndStaysAtTheEndAfterTheDuration()
    {
        var motion = Create(3000, 0);
        var previous = 0.0;

        Assert.Equal((0, 0), motion.OffsetAt(TimeSpan.Zero));
        for (var ms = 10; ms <= motion.Duration.TotalMilliseconds; ms += 10)
        {
            var (x, _) = motion.OffsetAt(TimeSpan.FromMilliseconds(ms));
            Assert.True(x > previous, $"{ms} ms");
            previous = x;
        }

        Assert.Equal(motion.OffsetAt(motion.Duration), motion.OffsetAt(motion.Duration + TimeSpan.FromSeconds(5)));
        Assert.Equal((0, 0), motion.OffsetAt(TimeSpan.FromSeconds(-1)));
    }

    // v1.x の地図ライブラリ（Mapsui）は、描画のたびに「速さ × (1 - SinIn(経過の割合)) × 16 ms」を足す。滑る時間が 16 ms の整数倍の速さ（大きさが 160 の倍数）なら、
    // 各ステップの真ん中の時刻で足した和が、閉じた式の移動量に一致する（刻みの端で足すと、半ステップ分の初速のぶんだけずれる）
    [Theory]
    [InlineData(960, 1280)]
    [InlineData(1920, -2560)]
    [InlineData(4000, 0)]
    public void MatchesTheSumOfTheSixteenMillisecondStepsOfTheMapLibrary(double velocityX, double velocityY)
    {
        var motion = Create(velocityX, velocityY);
        var steps = (int)Math.Round(motion.Duration.TotalMilliseconds / 16);
        var sumX = 0.0;
        var sumY = 0.0;
        for (var i = 0; i < steps; i++)
        {
            var progress = (i + 0.5) * 16 / motion.Duration.TotalMilliseconds;
            var remaining = Math.Cos(progress * Math.PI / 2);
            sumX += velocityX * remaining * 0.016;
            sumY += velocityY * remaining * 0.016;
        }

        var (x, y) = motion.OffsetAt(motion.Duration);

        Assert.Equal(sumX, x, (Math.Abs(sumX) * 0.005) + 1e-9);
        Assert.Equal(sumY, y, (Math.Abs(sumY) * 0.005) + 1e-9);
    }
}
