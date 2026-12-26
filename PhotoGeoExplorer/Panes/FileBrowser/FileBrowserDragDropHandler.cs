using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;

namespace PhotoGeoExplorer.Panes.FileBrowser;

/// <summary>
/// FileBrowser ペインのドラッグ＆ドロップ処理を担う View 層ハンドラ。
/// 内部項目の移動/コピー・外部ファイル/フォルダの受け入れ・Explorer 等へのドラッグアウト・
/// ブレッドクラムへのドロップを扱う。ビジュアルツリー操作・DataPackage 操作を伴う純粋な
/// View 責務のため、ViewModel ではなく View 層のヘルパーとして分離する（MVVM ガードレール準拠）。
/// 操作の種類の決定とドロップ後の処理は <see cref="FileBrowserDragDropCoordinator"/> が行う。
/// </summary>
internal sealed class FileBrowserDragDropHandler
{
    private const string InternalDragKey = "PhotoGeoExplorer.InternalDrag";

    private readonly FrameworkElement _root;
    private readonly FileBrowserDragDropCoordinator _coordinator;

    public FileBrowserDragDropHandler(FrameworkElement root, FileBrowserDragDropCoordinator coordinator)
    {
        _root = root;
        _coordinator = coordinator;
    }

    public void OnBreadcrumbDragOver(object sender, DragEventArgs e)
    {
        var hasTarget = IsInternalDrag(e)
            && sender is BreadcrumbBar breadcrumbBar
            && TryGetBreadcrumbTarget(breadcrumbBar, e, out _);
        Accept(e, FileBrowserDragDropCoordinator.GetInternalOperation(hasTarget, isCopyRequested: false));
    }

    public async Task OnBreadcrumbDropAsync(object sender, DragEventArgs e)
    {
        if (IsInternalDrag(e)
            && sender is BreadcrumbBar breadcrumbBar
            && TryGetBreadcrumbTarget(breadcrumbBar, e, out var target))
        {
            await _coordinator.DropOnFolderAsync(target.FullPath, DataPackageOperation.Move).ConfigureAwait(true);
        }
    }

    public void OnFileListDragOver(object sender, DragEventArgs e)
    {
        if (!IsInternalDrag(e))
        {
            Accept(e, FileBrowserDragDropCoordinator.GetExternalOperation(e.DataView.Contains(StandardDataFormats.StorageItems)));
            return;
        }

        var hasTarget = sender is ListViewBase listView && TryGetDropTargetFolder(listView, e, out _);
        var ctrlState = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control);
        var isCtrlDown = (ctrlState & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
        Accept(e, FileBrowserDragDropCoordinator.GetInternalOperation(hasTarget, isCtrlDown));
    }

    public async Task OnFileListDropAsync(object sender, DragEventArgs e)
    {
        if (IsInternalDrag(e))
        {
            if (sender is ListViewBase listView && TryGetDropTargetFolder(listView, e, out var targetFolder))
            {
                await _coordinator.DropOnFolderAsync(targetFolder.FilePath, e.AcceptedOperation).ConfigureAwait(true);
            }

            return;
        }

        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var items = await e.DataView.GetStorageItemsAsync();
        await _coordinator.DropExternalAsync(
            items.Where(item => item is StorageFolder or StorageFile)
                .Select(item => (item.Path, item is StorageFolder))
                .ToList()).ConfigureAwait(true);
    }

    public void OnFileItemsDragStarting(object sender, DragItemsStartingEventArgs e)
    {
        if (_coordinator.BeginDrag(e.Items) is not { } dragItems)
        {
            return;
        }

        // Copy と Move の両方を提供することで、外部アプリがドライブ情報に基づき操作を決定できる
        e.Data.RequestedOperation = DataPackageOperation.Copy | DataPackageOperation.Move;
        e.Data.Properties[InternalDragKey] = true;

        // ドラッグアウト: StorageItems を遅延提供して Explorer や他アプリが受け取れるようにする
        e.Data.SetDataProvider(StandardDataFormats.StorageItems, async request =>
        {
            var deferral = request.GetDeferral();
            try
            {
                var storageItems = new List<IStorageItem>();
                foreach (var item in dragItems)
                {
                    try
                    {
                        IStorageItem storageItem = item.IsFolder
                            ? await StorageFolder.GetFolderFromPathAsync(item.FilePath)
                            : await StorageFile.GetFileFromPathAsync(item.FilePath);
                        storageItems.Add(storageItem);
                    }
                    catch (Exception ex) when (ex is FileNotFoundException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or NotSupportedException
                        or PathTooLongException
                        or COMException)
                    {
                        AppLog.Error($"Failed to provide drag storage item: {item.FilePath}", ex);
                    }
                }

                request.SetData(storageItems);
            }
            finally
            {
                deferral.Complete();
            }
        });
    }

    public Task OnFileItemsDragCompletedAsync(object sender, DragItemsCompletedEventArgs e)
        => _coordinator.CompleteDragAsync(e.DropResult);

    private static void Accept(DragEventArgs e, DataPackageOperation operation)
    {
        e.AcceptedOperation = operation;
        if (FileBrowserDragDropCoordinator.GetCaption(operation) is { } caption)
        {
            e.DragUIOverride.Caption = caption;
            e.DragUIOverride.IsCaptionVisible = true;
        }

        e.Handled = true;
    }

    private static bool IsInternalDrag(DragEventArgs e)
    {
        if (!e.DataView.Properties.TryGetValue(InternalDragKey, out var value))
        {
            return false;
        }

        return value is bool isInternal && isInternal;
    }

    private bool TryGetDropTargetFolder(ListViewBase listView, DragEventArgs e, out PhotoListItem target)
    {
        target = null!;
        var point = e.GetPosition(_root);
        var elements = Microsoft.UI.Xaml.Media.VisualTreeHelper.FindElementsInHostCoordinates(point, _root);
        foreach (var element in elements)
        {
            var container = element as SelectorItem ?? FindAncestor<SelectorItem>(element);
            if (container is null)
            {
                continue;
            }

            if (!IsDescendantOf(container, listView))
            {
                continue;
            }

            if (listView.ItemFromContainer(container) is not PhotoListItem item || !item.IsFolder)
            {
                continue;
            }

            target = item;
            return true;
        }

        return false;
    }

    private bool TryGetBreadcrumbTarget(BreadcrumbBar breadcrumbBar, DragEventArgs e, out BreadcrumbSegment target)
    {
        target = null!;
        var point = e.GetPosition(_root);
        var elements = Microsoft.UI.Xaml.Media.VisualTreeHelper.FindElementsInHostCoordinates(point, _root);
        foreach (var element in elements)
        {
            var container = element as BreadcrumbBarItem ?? FindAncestor<BreadcrumbBarItem>(element);
            if (container is null)
            {
                continue;
            }

            if (!IsDescendantOf(container, breadcrumbBar))
            {
                continue;
            }

            if (container.DataContext is not BreadcrumbSegment segment)
            {
                continue;
            }

            target = segment;
            return true;
        }

        return false;
    }

    private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        var current = source;
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    private static bool IsDescendantOf(DependencyObject? child, DependencyObject ancestor)
    {
        var current = child;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current);
        }

        return false;
    }
}
