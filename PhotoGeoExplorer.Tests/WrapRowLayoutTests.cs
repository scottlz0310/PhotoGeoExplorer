using PhotoGeoExplorer.Panes.FileBrowser;

namespace PhotoGeoExplorer.Tests;

public sealed class WrapRowLayoutTests
{
    // 検索欄（伸縮）・フィルター・開く・表示切替・列ボタンの、実際に近い幅
    private static readonly double?[] FileBrowserRow = [64, 73, 47, 120, 40];

    private const double Spacing = 8;
    private const double FlexMin = 100;
    private const double FlexMax = 240;

    private static WrapRowSlot?[] Compute(double?[] widths, double availableWidth)
        => WrapRowLayout.Compute(widths, availableWidth, Spacing, FlexMin, FlexMax);

    [Theory]
    [InlineData(454, 142)]
    [InlineData(900, 240)]
    [InlineData(double.PositiveInfinity, 240)]
    public void EverythingStaysOnOneRowAndTheFirstItemTakesTheRest(double availableWidth, double flexWidth)
    {
        var slots = Compute(FileBrowserRow, availableWidth);

        Assert.All(slots, slot => Assert.Equal(0, slot!.Value.Row));
        Assert.Equal(flexWidth, slots[0]!.Value.Width);
        Assert.Equal(flexWidth + Spacing, slots[1]!.Value.X);
    }

    [Fact]
    public void ItemsThatDoNotFitMoveToTheNextRowsAtTheNarrowestPaneWidth()
    {
        // ペインの最小幅 220 から左右の余白 24 を引いた幅
        var slots = Compute(FileBrowserRow, 196);

        Assert.Equal(
            [
                new WrapRowSlot(0, 0, 115),
                new WrapRowSlot(0, 123, 73),
                new WrapRowSlot(1, 0, 47),
                new WrapRowSlot(1, 55, 120),
                new WrapRowSlot(2, 0, 40)
            ],
            slots.Select(slot => slot!.Value));
    }

    [Theory]
    [InlineData(120)]
    [InlineData(196)]
    [InlineData(300)]
    [InlineData(454)]
    public void NoItemSticksOutOfTheAvailableWidth(double availableWidth)
    {
        var slots = Compute(FileBrowserRow, availableWidth);

        Assert.All(slots, slot => Assert.True(slot!.Value.X + slot.Value.Width <= availableWidth));
    }

    [Fact]
    public void HiddenItemsTakeNoSpace()
    {
        var slots = Compute([64, null, 47], 454);

        Assert.Null(slots[1]);
        Assert.Equal(slots[0]!.Value.Width + Spacing, slots[2]!.Value.X);
    }

    [Fact]
    public void NoItemsProduceNoSlots()
        => Assert.Empty(Compute([], 454));
}
