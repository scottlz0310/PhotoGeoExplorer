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

    [Theory]
    [InlineData(1.0, 1200, 800, 1200, 800)]
    [InlineData(1.5, 1800, 1200, 1200, 800)]
    [InlineData(1.75, 1920, 1040, 1097, 594)]
    public void PhysicalSizeIsConvertedBackToTheLogicalSize(double scale, int width, int height, int logicalWidth, int logicalHeight)
        => Assert.Equal(new SizeInt32(logicalWidth, logicalHeight), WindowSizing.ToLogicalSize(width, height, scale));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public void ALogicalSizeNeedsAPositiveScale(double scale)
        => Assert.Throws<ArgumentOutOfRangeException>(() => WindowSizing.ToLogicalSize(800, 600, scale));

    [Theory]
    // タスクバーが下: ずれはない
    [InlineData(0, 0, 100, 200)]
    // タスクバーが上（高さ 48）と左（幅 60）
    [InlineData(0, 48, 100, 248)]
    [InlineData(60, 0, 160, 200)]
    public void WorkspaceCoordinatesAreConvertedToScreenCoordinates(int workAreaX, int workAreaY, int expectedX, int expectedY)
        => Assert.Equal(
            new PointInt32(expectedX, expectedY),
            WindowSizing.ToScreenPosition(
                100, 200, new RectInt32(0, 0, 1920, 1080), new RectInt32(workAreaX, workAreaY, 1860, 1032)));

    [Theory]
    // そのまま収まる。モニターの右端の小さい窓は、隣のモニターへ移さない
    [InlineData(1400, 120, 500, 600, 1.0, 1400, 120, 500, 600)]
    // 左へ大きくはみ出していても、200% の物理幅（1000）ならかかっている。論理幅（500）では見落とす
    [InlineData(-700, 100, 500, 300, 2.0, 0, 100, 1000, 600)]
    // 作業領域より大きい窓は縮めて収める
    [InlineData(100, 100, 1600, 900, 1.5, 0, 0, 1920, 1040)]
    public void ASavedPlacementIsFittedToTheTargetMonitor(
        int x, int y, int logicalWidth, int logicalHeight, double scale, int expectedX, int expectedY, int expectedWidth, int expectedHeight)
        => Assert.Equal(
            new RectInt32(expectedX, expectedY, expectedWidth, expectedHeight),
            WindowSizing.ToRestoreBounds(
                new WindowPlacement(x, y, logicalWidth, logicalHeight, false), scale, new RectInt32(0, 0, 1920, 1080), FullHdWorkArea));

    [Theory]
    [InlineData(1920, 100)]
    [InlineData(-500, 100)]
    [InlineData(100, 1080)]
    [InlineData(100, -300)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public void APlacementOutsideTheMonitorIsNotRestored(int x, int y)
        => Assert.Null(WindowSizing.ToRestoreBounds(
            new WindowPlacement(x, y, 500, 300, false), 1.0, new RectInt32(0, 0, 1920, 1080), FullHdWorkArea));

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

    [Theory]
    // 収まっている窓は動かさない
    [InlineData(100, 100, 1200, 800, 100, 100)]
    // 右端・下端がはみ出す窓は、作業領域の端まで寄せる（実機: 150% で (228,228) の 1800×1008）
    [InlineData(228, 228, 1800, 1008, 120, 32)]
    [InlineData(88, 88, 1920, 996, 0, 44)]
    // 作業領域と同じ大きさなら、原点に置く
    [InlineData(500, 500, 1920, 1040, 0, 0)]
    // 作業領域の外にある窓も、内側へ戻す
    [InlineData(-300, -50, 1200, 800, 0, 0)]
    public void AWindowOutsideTheWorkAreaIsMovedInsideWithoutResizing(int x, int y, int width, int height, int expectedX, int expectedY)
        => Assert.Equal(
            new RectInt32(expectedX, expectedY, width, height),
            WindowSizing.FitInside(new RectInt32(x, y, width, height), FullHdWorkArea));

    [Fact]
    public void TheWorkAreaOffsetIsKept()
        => Assert.Equal(
            new RectInt32(-1920, 40 + 40, 1500, 1000),
            WindowSizing.FitInside(new RectInt32(-2000, 500, 1500, 1000), new RectInt32(-1920, 40, 1920, 1040)));

    [Theory]
    [InlineData(1921, 800)]
    [InlineData(1200, 1041)]
    public void AWindowLargerThanTheWorkAreaIsRejected(int width, int height)
        => Assert.Throws<ArgumentException>(() => WindowSizing.FitInside(new RectInt32(0, 0, width, height), FullHdWorkArea));

    // 実機（2 台構成）の副モニター。WorkArea は画面座標で、窓の Position と同じ座標系
    [Theory]
    [InlineData(2000, 100, 1500, 1000, 2000, 35)]
    [InlineData(3000, 100, 1500, 1000, 2340, 35)]
    [InlineData(1900, 0, 1500, 1000, 1920, 3)]
    public void AWindowOnASecondaryMonitorStaysOnThatMonitor(int x, int y, int width, int height, int expectedX, int expectedY)
        => Assert.Equal(
            new RectInt32(expectedX, expectedY, width, height),
            WindowSizing.FitInside(new RectInt32(x, y, width, height), new RectInt32(1920, 3, 1920, 1032)));
}
