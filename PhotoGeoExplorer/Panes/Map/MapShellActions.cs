using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 地図に表示している位置を、クリップボードやブラウザーへ渡す
/// </summary>
internal sealed class MapShellActions
{
    private readonly Func<MapPaneViewModel?> _viewModelAccessor;
    private readonly IShellLauncher _shellLauncher;

    public MapShellActions(Func<MapPaneViewModel?> viewModelAccessor, IShellLauncher shellLauncher)
    {
        _viewModelAccessor = viewModelAccessor ?? throw new ArgumentNullException(nameof(viewModelAccessor));
        _shellLauncher = shellLauncher ?? throw new ArgumentNullException(nameof(shellLauncher));
    }

    /// <summary>
    /// 見出しに表示している緯度・経度をコピーし、結果を知らせる
    /// </summary>
    public void CopyCoordinates()
    {
        if (_viewModelAccessor() is not { LocationInfo.CoordinatesText: { Length: > 0 } coordinates } viewModel)
        {
            return;
        }

        try
        {
            _shellLauncher.CopyText(coordinates);
        }
        catch (COMException ex)
        {
            // 他のアプリがクリップボードを開いている間は失敗する
            AppLog.Error("Failed to copy the coordinates to the clipboard.", ex);
            viewModel.RequestNotification(LocalizationService.GetString("Message.CoordinatesCopyFailed"), InfoBarSeverity.Error);
            return;
        }

        viewModel.RequestNotification($"{LocalizationService.GetString("Message.CoordinatesCopied")} {coordinates}", InfoBarSeverity.Success);
    }

    /// <summary>
    /// 撮影位置を Google マップで開く。ブラウザーを起動できなければ知らせる
    /// </summary>
    public async Task OpenInGoogleMapsAsync(PhotoMetadata? metadata)
    {
        if (GoogleMapsLink.Create(metadata) is not { } uri)
        {
            return;
        }

        try
        {
            await _shellLauncher.OpenUriAsync(uri).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or COMException or ArgumentException)
        {
            AppLog.Error("Failed to launch Google Maps URL.", ex);
            _viewModelAccessor()?.RequestNotification(LocalizationService.GetString("Message.LaunchBrowserFailed"), InfoBarSeverity.Error);
        }
    }
}
