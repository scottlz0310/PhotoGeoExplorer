using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.Panes.FileBrowser;

/// <summary>
/// 選んでいる項目や開いているフォルダーを、エクスプローラー、ブラウザー、クリップボードへ渡す
/// </summary>
internal sealed class FileBrowserShellActions
{
    private readonly Func<FileBrowserPaneViewModel?> _viewModelAccessor;
    private readonly IShellLauncher _shellLauncher;

    public FileBrowserShellActions(Func<FileBrowserPaneViewModel?> viewModelAccessor, IShellLauncher shellLauncher)
    {
        _viewModelAccessor = viewModelAccessor ?? throw new ArgumentNullException(nameof(viewModelAccessor));
        _shellLauncher = shellLauncher ?? throw new ArgumentNullException(nameof(shellLauncher));
    }

    /// <summary>
    /// 選んでいる項目のあるフォルダーをエクスプローラーで開き、その項目を選ぶ
    /// </summary>
    public void ShowSelectedItemInExplorer()
    {
        if (_viewModelAccessor()?.SelectedItem is { } item)
        {
            _shellLauncher.ShowInExplorer(item.FilePath);
        }
    }

    public async Task OpenCurrentFolderInExplorerAsync()
    {
        var folderPath = _viewModelAccessor()?.CurrentFolderPath;
        if (!string.IsNullOrWhiteSpace(folderPath))
        {
            await _shellLauncher.OpenFolderAsync(folderPath).ConfigureAwait(true);
        }
    }

    public void CopySelectedPaths()
    {
        if (_viewModelAccessor() is { SelectedItems.Count: > 0 } viewModel)
        {
            _shellLauncher.CopyText(string.Join(Environment.NewLine, viewModel.SelectedItems.Select(item => item.FilePath)));
        }
    }

    public async Task OpenSelectedLocationInGoogleMapsAsync()
    {
        if (GoogleMapsLink.Create(_viewModelAccessor()?.Status.SelectedMetadata) is not { } uri)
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
        }
    }
}
