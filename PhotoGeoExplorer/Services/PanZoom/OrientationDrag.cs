using Windows.System;

namespace PhotoGeoExplorer.Services.PanZoom;

/// <summary>マウスのドラッグが、移動ではなく向きや傾きを変える操作かの判断（#475、#502）。</summary>
internal static class OrientationDrag
{
    /// <summary>右ボタンか、Shift と左ボタン。Ctrl と左ボタンは範囲の選択に使うので、Shift も押していれば選択を優先する。</summary>
    internal static bool Starts(bool isLeftButton, bool isRightButton, VirtualKeyModifiers modifiers)
        => isRightButton
            || (isLeftButton && modifiers.HasFlag(VirtualKeyModifiers.Shift) && !modifiers.HasFlag(VirtualKeyModifiers.Control));
}
