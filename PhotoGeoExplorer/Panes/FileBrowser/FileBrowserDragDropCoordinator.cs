using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.ViewModels;
using Windows.ApplicationModel.DataTransfer;

namespace PhotoGeoExplorer.Panes.FileBrowser;

/// <summary>
/// ドラッグ＆ドロップの操作の種類、対象の項目、ドロップ後の処理を決める。
/// 座標から項目を探す処理と DataPackage の受け渡しは <see cref="FileBrowserDragDropHandler"/> が行う。
/// </summary>
internal sealed class FileBrowserDragDropCoordinator
{
    private readonly Func<FileBrowserPaneViewModel?> _viewModelAccessor;
    private readonly IFileTransferDialogs _dialogs;

    private IReadOnlyList<PhotoListItem>? _dragItems;
    private bool _wasInternalDrop;

    public FileBrowserDragDropCoordinator(
        Func<FileBrowserPaneViewModel?> viewModelAccessor,
        IFileTransferDialogs dialogs)
    {
        _viewModelAccessor = viewModelAccessor ?? throw new ArgumentNullException(nameof(viewModelAccessor));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
    }

    private FileBrowserPaneViewModel? ViewModel => _viewModelAccessor();

    /// <summary>
    /// 一覧の項目をフォルダーへドラッグしているときの操作
    /// </summary>
    public static DataPackageOperation GetInternalOperation(bool hasTargetFolder, bool isCopyRequested)
    {
        if (!hasTargetFolder)
        {
            return DataPackageOperation.None;
        }

        return isCopyRequested ? DataPackageOperation.Copy : DataPackageOperation.Move;
    }

    /// <summary>
    /// 他のアプリからドラッグしているときの操作
    /// </summary>
    public static DataPackageOperation GetExternalOperation(bool hasStorageItems)
        => hasStorageItems ? DataPackageOperation.Copy : DataPackageOperation.None;

    /// <returns>ポインターに添える文言。受け付けないなら <see langword="null"/></returns>
    public static string? GetCaption(DataPackageOperation operation)
    {
        return operation switch
        {
            DataPackageOperation.Copy => LocalizationService.GetString("DragCaption.Copy"),
            DataPackageOperation.Move => LocalizationService.GetString("DragCaption.Move"),
            _ => null
        };
    }

    /// <returns>ドラッグする項目。始められないなら <see langword="null"/></returns>
    public IReadOnlyList<PhotoListItem>? BeginDrag(IEnumerable<object> draggedItems)
    {
        if (ViewModel is not { } viewModel)
        {
            return null;
        }

        var items = draggedItems.OfType<PhotoListItem>().ToList();
        _dragItems = items.Count > 0 ? items : viewModel.SelectedItems.ToList();
        return _dragItems;
    }

    public async Task DropOnFolderAsync(string folderPath, DataPackageOperation operation)
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        _wasInternalDrop = true;
        var items = _dragItems ?? viewModel.SelectedItems;
        if (operation == DataPackageOperation.Copy)
        {
            var copied = await viewModel.ExecuteCopyItemsToFolderAsync(items, folderPath, _dialogs.ShowCopyConflictAsync).ConfigureAwait(true);
            if (copied.HasReportableFailures)
            {
                await _dialogs.ShowCopyOperationErrorAsync(copied).ConfigureAwait(true);
            }

            return;
        }

        var moved = await viewModel.ExecuteMoveItemsToFolderAsync(items, folderPath).ConfigureAwait(true);
        if (moved.HasReportableFailures)
        {
            await _dialogs.ShowMoveOperationErrorAsync(moved).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// 他のアプリからドロップされたもののうち、最初のフォルダーを開く。フォルダーが無ければ、最初のファイルのあるフォルダーを開く
    /// </summary>
    public async Task DropExternalAsync(IReadOnlyList<(string Path, bool IsFolder)> droppedItems)
    {
        if (ViewModel is not { } viewModel || droppedItems.Count == 0)
        {
            return;
        }

        var folder = droppedItems.FirstOrDefault(item => item.IsFolder);
        if (folder.IsFolder)
        {
            await viewModel.LoadFolderAsync(folder.Path).ConfigureAwait(true);
            return;
        }

        await viewModel.HandleExternalFileDropAsync(droppedItems[0].Path).ConfigureAwait(true);
    }

    public async Task CompleteDragAsync(DataPackageOperation result)
    {
        var hadItems = _dragItems is { Count: > 0 };
        var wasInternalDrop = _wasInternalDrop;
        _dragItems = null;
        _wasInternalDrop = false;

        // 外部アプリへの Move 完了後にリストを更新して移動済みアイテムを除去する
        if (ViewModel is { } viewModel && hadItems && result == DataPackageOperation.Move && !wasInternalDrop)
        {
            await viewModel.RefreshAsync().ConfigureAwait(false);
        }
    }
}
