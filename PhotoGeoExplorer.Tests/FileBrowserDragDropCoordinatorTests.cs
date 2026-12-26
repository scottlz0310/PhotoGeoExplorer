using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.FileBrowser;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.State;
using PhotoGeoExplorer.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class FileBrowserDragDropCoordinatorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pge-dragdrop-").FullName;
    private readonly string _source;
    private readonly string _target;
    private readonly FakeDialogs _dialogs = new();
    private readonly FileBrowserPaneViewModel _viewModel;
    private readonly FileBrowserDragDropCoordinator _coordinator;

    public FileBrowserDragDropCoordinatorTests()
    {
        _source = Directory.CreateDirectory(Path.Combine(_root, "source")).FullName;
        _target = Directory.CreateDirectory(Path.Combine(_root, "target")).FullName;
        _viewModel = new FileBrowserPaneViewModel(new FileBrowserPaneService(), new WorkspaceState(), folderWatcherService: NoOpFolderWatcherService.Shared);
        _coordinator = new FileBrowserDragDropCoordinator(() => _viewModel, _dialogs);
    }

    public void Dispose()
    {
        _viewModel.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData(false, false, DataPackageOperation.None)]
    [InlineData(false, true, DataPackageOperation.None)]
    [InlineData(true, false, DataPackageOperation.Move)]
    [InlineData(true, true, DataPackageOperation.Copy)]
    public void InternalDragMovesUnlessCopyIsRequested(bool hasTargetFolder, bool isCopyRequested, DataPackageOperation expected)
        => Assert.Equal(expected, FileBrowserDragDropCoordinator.GetInternalOperation(hasTargetFolder, isCopyRequested));

    [Theory]
    [InlineData(true, DataPackageOperation.Copy)]
    [InlineData(false, DataPackageOperation.None)]
    public void ExternalDragIsAcceptedOnlyWithFiles(bool hasStorageItems, DataPackageOperation expected)
        => Assert.Equal(expected, FileBrowserDragDropCoordinator.GetExternalOperation(hasStorageItems));

    [Theory]
    [InlineData(DataPackageOperation.Copy, "DragCaption.Copy")]
    [InlineData(DataPackageOperation.Move, "DragCaption.Move")]
    [InlineData(DataPackageOperation.None, null)]
    public void CaptionMatchesTheOperation(DataPackageOperation operation, string? key)
        => Assert.Equal(key is null ? null : LocalizationService.GetString(key), FileBrowserDragDropCoordinator.GetCaption(operation));

    [Fact]
    public void DraggedItemsTakePrecedenceOverTheSelection()
    {
        var dragged = CreateFile("a.jpg");
        _viewModel.UpdateSelection([CreateFile("b.jpg")]);

        Assert.Equal([dragged], _coordinator.BeginDrag([dragged, "項目ではないもの"]));
    }

    [Fact]
    public void SelectionIsDraggedWhenTheEventHasNoItems()
    {
        var selected = CreateFile("a.jpg");
        _viewModel.UpdateSelection([selected]);

        Assert.Equal([selected], _coordinator.BeginDrag([]));
    }

    [Theory]
    [InlineData(DataPackageOperation.Move, false)]
    [InlineData(DataPackageOperation.Copy, true)]
    public async Task DropOnFolderTransfersTheDraggedItems(DataPackageOperation operation, bool remains)
    {
        var dragged = CreateFile("a.jpg");
        var selected = CreateFile("b.jpg");
        _coordinator.BeginDrag([dragged]);
        _viewModel.UpdateSelection([selected]);

        await _coordinator.DropOnFolderAsync(_target, operation);

        Assert.Equal(["a.jpg"], FileNames(_target));
        Assert.Equal(remains, File.Exists(dragged.FilePath));
        Assert.True(File.Exists(selected.FilePath));
        Assert.Empty(_dialogs.Shown);
    }

    [Fact]
    public async Task DropOnFolderUsesTheSelectionWithoutDraggedItems()
    {
        _viewModel.UpdateSelection([CreateFile("a.jpg")]);

        await _coordinator.DropOnFolderAsync(_target, DataPackageOperation.Move);

        Assert.Equal(["a.jpg"], FileNames(_target));
    }

    [Theory]
    [InlineData(DataPackageOperation.Move, "move-error")]
    [InlineData(DataPackageOperation.Copy, "copy-error")]
    public async Task FailureIsReportedWithTheDialogOfTheOperation(DataPackageOperation operation, string dialog)
    {
        var missing = CreateFile("a.jpg");
        File.Delete(missing.FilePath);
        _coordinator.BeginDrag([missing]);

        await _coordinator.DropOnFolderAsync(_target, operation);

        Assert.Equal([dialog], _dialogs.Shown);
    }

    [Fact]
    public async Task CancellingACopyConflictIsNotReportedAsAnError()
    {
        var dragged = CreateFile("a.jpg");
        await File.WriteAllTextAsync(Path.Combine(_target, "a.jpg"), "existing");
        _coordinator.BeginDrag([dragged]);

        await _coordinator.DropOnFolderAsync(_target, DataPackageOperation.Copy);

        Assert.Equal(["copy-conflict"], _dialogs.Shown);
        Assert.Equal("existing", await File.ReadAllTextAsync(Path.Combine(_target, "a.jpg")));
    }

    [Fact]
    public async Task ExternalDropOpensTheFirstFolder()
    {
        var file = CreateFile("a.jpg");

        await _coordinator.DropExternalAsync([(file.FilePath, false), (_target, true), (_root, true)]);

        Assert.Equal(_target, _viewModel.CurrentFolderPath);
    }

    [Fact]
    public async Task ExternalDropOfFilesOpensTheFolderOfTheFirstFileAndSelectsIt()
    {
        var first = CreateFile("b.jpg");
        var second = CreateFile("a.jpg");
        // 選ばれた写真は裏で EXIF を読まれ、後片付けの削除とぶつかる。一覧ができたら消しておく
        _viewModel.Items.CollectionChanged += (_, _) =>
        {
            File.Delete(first.FilePath);
            File.Delete(second.FilePath);
        };

        await _coordinator.DropExternalAsync([(first.FilePath, false), (second.FilePath, false)]);

        Assert.Equal(_source, _viewModel.CurrentFolderPath);
        Assert.Equal(first.FilePath, _viewModel.SelectedItem?.FilePath);
    }

    [Fact]
    public async Task ExternalDropWithoutFilesDoesNothing()
    {
        await _coordinator.DropExternalAsync([]);

        Assert.Null(_viewModel.CurrentFolderPath);
    }

    [Theory]
    [InlineData(DataPackageOperation.Move, true, false, true)]
    [InlineData(DataPackageOperation.Move, true, true, false)]
    [InlineData(DataPackageOperation.Move, false, false, false)]
    [InlineData(DataPackageOperation.Copy, true, false, false)]
    [InlineData(DataPackageOperation.None, true, false, false)]
    public async Task ListIsRefreshedOnlyAfterMovingItemsToAnotherApp(
        DataPackageOperation result, bool hasItems, bool droppedInside, bool refreshed)
    {
        var item = CreateFile("a.jpg");
        await _viewModel.LoadFolderAsync(_source);
        _coordinator.BeginDrag(hasItems ? [item] : []);
        if (droppedInside)
        {
            // 失敗する移動にして、ドロップの処理そのものでは一覧が更新されないようにする
            File.Delete(item.FilePath);
            await _coordinator.DropOnFolderAsync(_target, DataPackageOperation.Move);
        }

        CreateFile("added.jpg");
        await _coordinator.CompleteDragAsync(result);

        Assert.Equal(refreshed, _viewModel.Items.Any(listed => listed.FileName == "added.jpg"));
    }

    [Fact]
    public async Task CompletedDragIsForgotten()
    {
        var dragged = CreateFile("a.jpg");
        var selected = CreateFile("b.jpg");
        _coordinator.BeginDrag([dragged]);
        await _coordinator.CompleteDragAsync(DataPackageOperation.None);
        _viewModel.UpdateSelection([selected]);

        await _coordinator.DropOnFolderAsync(_target, DataPackageOperation.Move);

        Assert.Equal(["b.jpg"], FileNames(_target));
    }

    [Fact]
    public async Task NothingHappensWithoutAViewModel()
    {
        var coordinator = new FileBrowserDragDropCoordinator(() => null, _dialogs);
        var item = CreateFile("a.jpg");

        Assert.Null(coordinator.BeginDrag([item]));
        await coordinator.DropOnFolderAsync(_target, DataPackageOperation.Move);
        await coordinator.DropExternalAsync([(_target, true)]);
        await coordinator.CompleteDragAsync(DataPackageOperation.Move);

        Assert.True(File.Exists(item.FilePath));
        Assert.Empty(FileNames(_target));
        Assert.Empty(_dialogs.Shown);
    }

    private PhotoListItem CreateFile(string name)
    {
        var path = Path.Combine(_source, name);
        File.WriteAllText(path, name);
        return new PhotoListItem(
            new PhotoItem(path, sizeBytes: 1, DateTimeOffset.UtcNow, isFolder: false, thumbnailPath: null, pixelWidth: null, pixelHeight: null),
            thumbnail: null,
            toolTipText: null,
            thumbnailKey: null);
    }

    private static string[] FileNames(string folder)
        => [.. Directory.GetFiles(folder).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)];

    private sealed class FakeDialogs : IFileTransferDialogs
    {
        public List<string> Shown { get; } = [];

        public Task<ConflictResolution> ShowCopyConflictAsync(string fileName, bool isFolder)
        {
            Shown.Add("copy-conflict");
            return Task.FromResult(ConflictResolution.Cancel);
        }

        public Task ShowMoveOperationErrorAsync(FileOperationSummary summary) => Record("move-error");

        public Task ShowCopyOperationErrorAsync(FileOperationSummary summary) => Record("copy-error");

        private Task Record(string dialog)
        {
            Shown.Add(dialog);
            return Task.CompletedTask;
        }
    }
}
