using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PhotoGeoExplorer.Services;

[ExcludeFromCodeCoverage(Justification = "ContentDialog の表示先とテーマの設定には実ウィンドウが必要なため。")]
internal static class ContentDialogHostExtensions
{
    // 同時に開けるのはアプリ全体で 1 つなので、表示元ごとに分けず共有する
    private static readonly DialogGate Gate = new();

    /// <summary>
    /// ホストの上にダイアログを表示する。ほかのダイアログが開いていれば、閉じるまで待つ。
    /// </summary>
    internal static Task<ContentDialogResult> ShowOnAsync(this ContentDialog dialog, FrameworkElement host, CancellationToken cancellationToken = default)
        => Gate.RunAsync(() => ShowCoreAsync(dialog, host, cancellationToken), cancellationToken);

    /// <summary>
    /// ホストの上にダイアログを表示する。ほかのダイアログが開いていれば、表示せずに null を返す。
    /// </summary>
    internal static Task<ContentDialogResult?> ShowOnIfIdleAsync(this ContentDialog dialog, FrameworkElement host, CancellationToken cancellationToken = default)
        => Gate.RunIfIdleAsync<ContentDialogResult?>(
            async () => await ShowCoreAsync(dialog, host, cancellationToken).ConfigureAwait(true),
            busyResult: null);

    private static async Task<ContentDialogResult> ShowCoreAsync(ContentDialog dialog, FrameworkElement host, CancellationToken cancellationToken)
    {
        dialog.AttachTo(host);
        return await dialog.ShowAsync().AsTask(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>
    /// ダイアログの表示先をホストに結び付け、ホストの配色を引き継ぐ。
    /// </summary>
    /// <remarks>
    /// <see cref="ContentDialog"/> は Popup として表示され、ホストの子孫ではない。
    /// ホストに設定したテーマ（<see cref="FrameworkElement.RequestedTheme"/>）が届かないため、
    /// 実際に適用されているテーマを明示しないと、アプリの設定ではなく Windows のテーマで表示される。
    /// 設定ペインはダイアログの中でテーマを切り替えられるため、表示している間はホストのテーマの変更にも追従する。
    /// </remarks>
    private static void AttachTo(this ContentDialog dialog, FrameworkElement host)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(host);

        dialog.XamlRoot = host.XamlRoot;
        dialog.RequestedTheme = host.ActualTheme;

        // 表示されなかったダイアログがホストに残らないよう、購読は表示の間だけにする
        void OnHostThemeChanged(FrameworkElement sender, object args) => dialog.RequestedTheme = sender.ActualTheme;
        dialog.Opened += (_, _) => host.ActualThemeChanged += OnHostThemeChanged;
        dialog.Closed += (_, _) => host.ActualThemeChanged -= OnHostThemeChanged;
    }
}
