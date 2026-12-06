using System;
using PhotoGeoExplorer.Services;
using Windows.Graphics;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class WindowSizingTests
{
    private static readonly RectInt32 FullHdWorkArea = new(0, 0, 1920, 1040);

    [Theory]
    [InlineData(1.0, 1200, 800)]
    [InlineData(1.25, 1500, 1000)]
    // 作業領域の高さ（1040）に収まらない分は縮める
    [InlineData(1.5, 1800, 1040)]
    // 幅も収まらない
    [InlineData(1.75, 1920, 1040)]
    [InlineData(2.5, 1920, 1040)]
    public void LogicalSizeIsScaledAndKeptInsideTheWorkArea(double scale, int width, int height)
        => Assert.Equal(new SizeInt32(width, height), WindowSizing.ToPhysicalSize(1200, 800, scale, FullHdWorkArea));

    [Fact]
    public void ALargeWorkAreaDoesNotEnlargeTheWindow()
        => Assert.Equal(
            new SizeInt32(1800, 1200),
            WindowSizing.ToPhysicalSize(1200, 800, 1.5, new RectInt32(0, 0, 3840, 2120)));

    [Fact]
    public void ThePositionOfTheWorkAreaDoesNotAffectTheSize()
        => Assert.Equal(
            new SizeInt32(1500, 1000),
            WindowSizing.ToPhysicalSize(1200, 800, 1.25, new RectInt32(-1920, 40, 1920, 1040)));

    [Fact]
    public void AFractionalPixelIsRounded()
        => Assert.Equal(new SizeInt32(1226, 816), WindowSizing.ToPhysicalSize(981, 653, 1.25, FullHdWorkArea));

    [Theory]
    [InlineData(0, 800, 1.0, 1920, 1040)]
    [InlineData(1200, -1, 1.0, 1920, 1040)]
    [InlineData(1200, 800, 0.0, 1920, 1040)]
    [InlineData(1200, 800, -1.0, 1920, 1040)]
    [InlineData(1200, 800, double.NaN, 1920, 1040)]
    [InlineData(1200, 800, double.PositiveInfinity, 1920, 1040)]
    [InlineData(1200, 800, 1.0, 0, 1040)]
    [InlineData(1200, 800, 1.0, 1920, 0)]
    public void AnInvalidInputIsRejectedInsteadOfProducingAWindowSize(
        int logicalWidth, int logicalHeight, double scale, int workWidth, int workHeight)
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => WindowSizing.ToPhysicalSize(logicalWidth, logicalHeight, scale, new RectInt32(0, 0, workWidth, workHeight)));
}
