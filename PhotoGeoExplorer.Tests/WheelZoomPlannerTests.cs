using System;
using Mapsui.Utilities;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class WheelZoomPlannerTests
{
    private static readonly double[] Levels = [8, 4, 2, 1, 0.5];
    private static readonly TimeSpan Animation = TimeSpan.FromMilliseconds(600);

    [Theory]
    [InlineData(120, 2.0, 1.0)]
    [InlineData(-120, 2.0, 4.0)]
    // 目標（拡大 1.4）が段階 1 に半段階以内（log2 の差 0.485）で近いので、段階へ寄せる
    [InlineData(120, 2.8, 1.0)]
    // 目標（拡大 1.5）は半段階以上離れる（0.585）ので、そのまま
    [InlineData(120, 3.0, 1.5)]
    // 縮小の目標 5 は、最も近い大きい段階 8 から半段階以上離れる（0.678）ので、そのまま
    [InlineData(-120, 2.5, 5.0)]
    // 縮小の目標 6 は、段階 8 に半段階以内（0.415）なので、段階へ寄せる。Mapsui は式の誤りで、ここでは寄せない
    [InlineData(-120, 3.0, 8.0)]
    // 段階の外（最も拡大した段階より先）は、そのまま
    [InlineData(120, 0.5, 0.25)]
    [InlineData(-120, 8.0, 16.0)]
    public void SnapsTheTargetToANearbyZoomLevel(int delta, double current, double expected)
    {
        var planner = new WheelZoomPlanner(new ManualTimestampProvider(), Animation);

        Assert.Equal(expected, planner.NextResolution(delta, current, Levels, null, null), 1e-12);
    }

    [Fact]
    public void ResetMakesTheNextNotchCountFromTheCurrentResolutionEvenDuringTheAnimation()
    {
        var kept = new WheelZoomPlanner(new ManualTimestampProvider(), Animation);
        var reset = new WheelZoomPlanner(new ManualTimestampProvider(), Animation);
        _ = kept.NextResolution(120, 2.0, Levels, null, null);
        _ = reset.NextResolution(120, 2.0, Levels, null, null);
        reset.Reset();

        // 補間の途中（解像度 1.5）に次のノッチ。Reset しなければ前の目標（1.0）の次の段階（0.5）、Reset すれば 1.5 の半分（0.75）
        Assert.Equal(0.5, kept.NextResolution(120, 1.5, Levels, null, null), 1e-12);
        Assert.Equal(0.75, reset.NextResolution(120, 1.5, Levels, null, null), 1e-12);
    }

    [Theory]
    [InlineData(120, 0.5, 0.5)]
    [InlineData(-120, 8.0, 8.0)]
    public void ClampsTheTargetToTheZoomBounds(int delta, double current, double expected)
    {
        var planner = new WheelZoomPlanner(new ManualTimestampProvider(), Animation);

        Assert.Equal(expected, planner.NextResolution(delta, current, Levels, minResolution: 0.5, maxResolution: 8), 1e-12);
    }

    [Theory]
    [InlineData(120, 3.0, 1.5)]
    [InlineData(-120, 3.0, 6.0)]
    public void HalvesOrDoublesWithoutZoomLevels(int delta, double current, double expected)
    {
        var planner = new WheelZoomPlanner(new ManualTimestampProvider(), Animation);

        Assert.Equal(expected, planner.NextResolution(delta, current, [], null, null), 1e-12);
    }

    // 拡大は、Mapsui の ZoomHelper と同じ結果になる（縮小は Mapsui の式の誤りのため、ここでは比べない）
    [Fact]
    public void ZoomingInMatchesTheMapLibrarysSteps()
    {
        for (var current = 0.3; current < 20; current *= 1.07)
        {
            var planner = new WheelZoomPlanner(new ManualTimestampProvider(), Animation);

            Assert.Equal(
                ZoomHelper.GetResolutionToZoomIn(Levels, current),
                planner.NextResolution(120, current, Levels, null, null),
                1e-12);
        }
    }

    [Fact]
    public void NotchesWithinTheAnimationAddUpFromThePreviousTarget()
    {
        var clock = new ManualTimestampProvider();
        var planner = new WheelZoomPlanner(clock, Animation);

        // 補間の最中は、画面の解像度がまだ 8 のままでも、前の目標（4）から数える
        Assert.Equal(4.0, planner.NextResolution(120, 8.0, Levels, null, null), 1e-12);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(2.0, planner.NextResolution(120, 7.0, Levels, null, null), 1e-12);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(4.0, planner.NextResolution(-120, 6.0, Levels, null, null), 1e-12);
    }

    [Fact]
    public void StartsFromTheCurrentResolutionOnceTheAnimationEnded()
    {
        var clock = new ManualTimestampProvider();
        var planner = new WheelZoomPlanner(clock, Animation);
        Assert.Equal(4.0, planner.NextResolution(120, 8.0, Levels, null, null), 1e-12);

        clock.Advance(Animation);

        Assert.Equal(2.0, planner.NextResolution(-120, 1.0, Levels, null, null), 1e-12);
    }

    [Fact]
    public void ZeroLengthAnimationAlwaysStartsFromTheCurrentResolution()
    {
        var planner = new WheelZoomPlanner(new ManualTimestampProvider(), TimeSpan.Zero);

        Assert.Equal(4.0, planner.NextResolution(120, 8.0, Levels, null, null), 1e-12);
        Assert.Equal(4.0, planner.NextResolution(120, 8.0, Levels, null, null), 1e-12);
    }

    [Fact]
    public void ANotchOfZeroKeepsTheCurrentTarget()
    {
        var planner = new WheelZoomPlanner(new ManualTimestampProvider(), Animation);

        Assert.Equal(3.0, planner.NextResolution(0, 3.0, Levels, null, null), 1e-12);
        Assert.Equal(1.0, planner.NextResolution(120, 2.0, Levels, null, null), 1e-12);
        Assert.Equal(1.0, planner.NextResolution(0, 2.0, Levels, null, null), 1e-12);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void RejectsAnInvalidResolution(double current)
    {
        var planner = new WheelZoomPlanner(new ManualTimestampProvider(), Animation);

        Assert.Throws<ArgumentOutOfRangeException>(() => planner.NextResolution(120, current, Levels, null, null));
    }

    [Fact]
    public void RejectsInvalidArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new WheelZoomPlanner(null!, Animation));
        Assert.Throws<ArgumentOutOfRangeException>(() => new WheelZoomPlanner(new ManualTimestampProvider(), TimeSpan.FromMilliseconds(-1)));
        Assert.Throws<ArgumentNullException>(() => new WheelZoomPlanner(new ManualTimestampProvider(), Animation).NextResolution(120, 1, null!, null, null));
    }
}
