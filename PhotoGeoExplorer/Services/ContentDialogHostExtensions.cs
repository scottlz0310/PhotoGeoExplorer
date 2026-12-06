using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PhotoGeoExplorer.Services;

internal static class ContentDialogHostExtensions
{
    /// <summary>
    /// ダイアログの表示先をホストに結び付け、ホストの配色を引き継ぐ。
    /// </summary>
    /// <remarks>
    /// <see cref="ContentDialog"/> は Popup として表示され、ホストの子孫ではない。
    /// ホストに設定したテーマ（<see cref="FrameworkElement.RequestedTheme"/>）が届かないため、
    /// 実際に適用されているテーマを明示しないと、アプリの設定ではなく Windows のテーマで表示される。
    /// </remarks>
    internal static void AttachTo(this ContentDialog dialog, FrameworkElement host)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(host);

        dialog.XamlRoot = host.XamlRoot;
        dialog.RequestedTheme = host.ActualTheme;
    }
}
