using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace PhotoGeoExplorer.Panes.FileBrowser;

/// <summary>
/// 子要素を横に並べ、幅が足りないときは次の行へ折り返すパネル。先頭の子要素は幅が伸縮する。
/// 配置は <see cref="WrapRowLayout"/> が決める
/// </summary>
internal sealed partial class WrapRowPanel : Panel
{
    private double?[] _desiredWidths = Array.Empty<double?>();

    public double Spacing { get; set; }

    public double FlexMinWidth { get; set; }

    public double FlexMaxWidth { get; set; } = double.PositiveInfinity;

    protected override Size MeasureOverride(Size availableSize)
    {
        var unconstrained = new Size(double.PositiveInfinity, availableSize.Height);
        _desiredWidths = new double?[Children.Count];
        for (var i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            child.Measure(unconstrained);
            _desiredWidths[i] = child.Visibility == Visibility.Visible ? child.DesiredSize.Width : null;
        }

        var slots = Compute(availableSize.Width);
        for (var i = 0; i < slots.Length; i++)
        {
            if (slots[i] is { } slot && slot.Width != _desiredWidths[i])
            {
                Children[i].Measure(new Size(slot.Width, availableSize.Height));
            }
        }

        var heights = RowHeights(slots);
        var width = slots.Select(slot => slot is { } shown ? shown.X + shown.Width : 0).DefaultIfEmpty().Max();
        var height = heights.Sum() + (Spacing * Math.Max(0, heights.Length - 1));
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var slots = Compute(finalSize.Width);
        var heights = RowHeights(slots);
        var tops = new double[heights.Length];
        for (var row = 1; row < heights.Length; row++)
        {
            tops[row] = tops[row - 1] + heights[row - 1] + Spacing;
        }

        for (var i = 0; i < Children.Count; i++)
        {
            var rect = i < slots.Length && slots[i] is { } slot
                ? new Rect(slot.X, tops[slot.Row], slot.Width, heights[slot.Row])
                : new Rect(0, 0, 0, 0);
            Children[i].Arrange(rect);
        }

        return finalSize;
    }

    private WrapRowSlot?[] Compute(double availableWidth)
        => WrapRowLayout.Compute(_desiredWidths, availableWidth, Spacing, FlexMinWidth, FlexMaxWidth);

    private double[] RowHeights(WrapRowSlot?[] slots)
    {
        var heights = new double[slots.Select(slot => slot is { } shown ? shown.Row + 1 : 0).DefaultIfEmpty().Max()];
        for (var i = 0; i < slots.Length; i++)
        {
            if (slots[i] is { } slot)
            {
                heights[slot.Row] = Math.Max(heights[slot.Row], Children[i].DesiredSize.Height);
            }
        }

        return heights;
    }
}
