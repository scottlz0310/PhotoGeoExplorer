using System;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class ViewTransitionTests
{
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(600);
    private static readonly MapViewPose Start = new(1_000, 2_000, 8);
    private static readonly MapViewPose End = new(1_400, 1_200, 4);

    [Fact]
    public void ReturnsTheStartAtTheBeginningAndTheEndFromTheDurationOn()
    {
        var transition = new ViewTransition(Start, End, Duration);

        Assert.Equal(Start, transition.At(TimeSpan.Zero));
        Assert.Equal(Start, transition.At(TimeSpan.FromMilliseconds(-5)));
        Assert.Equal(End, transition.At(Duration));
        Assert.Equal(End, transition.At(TimeSpan.FromSeconds(10)));
        Assert.Equal(End, transition.End);
    }

    [Theory]
    // QuarticOut: 1 - (1 - x)^4
    [InlineData(0.25, 1 - 0.31640625)]
    [InlineData(0.5, 0.9375)]
    [InlineData(0.75, 0.99609375)]
    public void MovesTheCenterAndTheResolutionByTheSameQuarticOutFraction(double progress, double eased)
    {
        var transition = new ViewTransition(Start, End, Duration);

        var pose = transition.At(Duration * progress);

        Assert.Equal(Start.CenterX + ((End.CenterX - Start.CenterX) * eased), pose.CenterX, 1e-9);
        Assert.Equal(Start.CenterY + ((End.CenterY - Start.CenterY) * eased), pose.CenterY, 1e-9);
        Assert.Equal(Start.Resolution + ((End.Resolution - Start.Resolution) * eased), pose.Resolution, 1e-9);
    }

    // 終わりの中心を「基準の下の地点が動かない」ように決めておけば、補間の途中でも、その地点は画面の同じ位置にある
    [Theory]
    [InlineData(0.1)]
    [InlineData(0.4)]
    [InlineData(0.9)]
    public void KeepsTheAnchorPointInPlaceDuringTheTransitionWhenTheEndIsChosenForIt(double progress)
    {
        const double anchorX = 1_300;
        const double anchorY = 1_700;
        var ratio = End.Resolution / Start.Resolution;
        var end = new MapViewPose(anchorX - ((anchorX - Start.CenterX) * ratio), anchorY - ((anchorY - Start.CenterY) * ratio), End.Resolution);
        var transition = new ViewTransition(Start, end, Duration);

        var pose = transition.At(Duration * progress);

        // 基準の画面上の位置（中心からの距離を解像度で割る）は、始まりと同じ
        Assert.Equal((anchorX - Start.CenterX) / Start.Resolution, (anchorX - pose.CenterX) / pose.Resolution, 1e-9);
        Assert.Equal((anchorY - Start.CenterY) / Start.Resolution, (anchorY - pose.CenterY) / pose.Resolution, 1e-9);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void RejectsADurationThatIsNotPositive(int milliseconds)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new ViewTransition(Start, End, TimeSpan.FromMilliseconds(milliseconds)));
}
