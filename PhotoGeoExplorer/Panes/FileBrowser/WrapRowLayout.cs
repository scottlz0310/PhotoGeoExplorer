using System;
using System.Collections.Generic;

namespace PhotoGeoExplorer.Panes.FileBrowser;

/// <summary>
/// <see cref="WrapRowLayout"/> が決めた、1 要素の行番号・左端・幅
/// </summary>
internal readonly record struct WrapRowSlot(int Row, double X, double Width);

/// <summary>
/// 要素を左から詰め、入りきらない要素を次の行へ送る配置の計算。
/// 先頭の要素は伸縮し、その行に残った幅を指定の範囲で使う
/// </summary>
internal static class WrapRowLayout
{
    /// <summary>
    /// 各要素の配置を返す。<paramref name="desiredWidths"/> の <see langword="null"/> は非表示の要素で、
    /// 場所も間隔も取らない（結果も <see langword="null"/>）。先頭の要素の希望幅は使わない
    /// </summary>
    public static WrapRowSlot?[] Compute(
        IReadOnlyList<double?> desiredWidths,
        double availableWidth,
        double spacing,
        double flexMinWidth,
        double flexMaxWidth)
    {
        ArgumentNullException.ThrowIfNull(desiredWidths);

        var slots = new WrapRowSlot?[desiredWidths.Count];
        var row = 0;
        var x = 0.0;
        for (var i = 0; i < desiredWidths.Count; i++)
        {
            if (desiredWidths[i] is not { } desired)
            {
                continue;
            }

            var width = Math.Min(i == 0 ? flexMinWidth : desired, availableWidth);
            if (x > 0 && x + width > availableWidth)
            {
                row++;
                x = 0;
            }

            slots[i] = new WrapRowSlot(row, x, width);
            x += width + spacing;
        }

        ExpandFirst(slots, availableWidth, spacing, flexMaxWidth);
        return slots;
    }

    // 行の分け方は最小幅で決めてから、余った幅を先頭の要素へ足し、同じ行の後ろの要素をずらす
    private static void ExpandFirst(WrapRowSlot?[] slots, double availableWidth, double spacing, double flexMaxWidth)
    {
        if (slots.Length == 0 || slots[0] is not { } first)
        {
            return;
        }

        var used = first.Width;
        for (var i = 1; i < slots.Length; i++)
        {
            if (slots[i] is { } slot && slot.Row == first.Row)
            {
                used += spacing + slot.Width;
            }
        }

        var extra = Math.Max(0, Math.Min(flexMaxWidth - first.Width, availableWidth - used));
        slots[0] = first with { Width = first.Width + extra };
        for (var i = 1; i < slots.Length; i++)
        {
            if (slots[i] is { } slot && slot.Row == first.Row)
            {
                slots[i] = slot with { X = slot.X + extra };
            }
        }
    }
}
