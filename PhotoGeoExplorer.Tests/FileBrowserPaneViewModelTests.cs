using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.FileBrowser;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.State;
using PhotoGeoExplorer.ViewModels;
using Xunit;

namespace PhotoGeoExplorer.Tests;

/// <summary>
/// FileBrowserPaneViewModel のテスト
/// </summary>
public class FileBrowserPaneViewModelTests
{
    [Fact]
    public void ConstructorThrowsWhenServiceIsNull()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new FileBrowserPaneViewModel(null!, new WorkspaceState()));
    }

    [Fact]
    public void ConstructorThrowsWhenWorkspaceStateIsNull()
    {
        // Arrange
        var service = new FileBrowserPaneService();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new FileBrowserPaneViewModel(service, null!));
    }

    [Fact]
    public async Task GetFolderPickerStartFolderFallsBackToTheCurrentFolderWhenNothingIsRecorded()
    {
        var tempDir = CreateTempTestDirectory();
        using var viewModel = new FileBrowserPaneViewModel(new FileBrowserPaneService(), new WorkspaceState(), folderWatcherService: NoOpFolderWatcherService.Shared);

        try
        {
            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);

            Assert.Equal(tempDir, viewModel.GetFolderPickerStartFolder(FileBrowserDialogs.MoveFolderPickerSettingsIdentifier));
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task GetFolderPickerStartFolderPrefersTheRecordedFolderOverTheCurrentFolder()
    {
        var currentDir = CreateTempTestDirectory();
        var recordedDir = CreateTempTestDirectory();
        using var viewModel = new FileBrowserPaneViewModel(new FileBrowserPaneService(), new WorkspaceState(), folderWatcherService: NoOpFolderWatcherService.Shared);

        try
        {
            await viewModel.LoadFolderAsync(currentDir).ConfigureAwait(true);
            viewModel.RecordFolderPickerSelection(FileBrowserDialogs.CopyFolderPickerSettingsIdentifier, recordedDir);

            Assert.Equal(recordedDir, viewModel.GetFolderPickerStartFolder(FileBrowserDialogs.CopyFolderPickerSettingsIdentifier));
            Assert.Equal(currentDir, viewModel.GetFolderPickerStartFolder(FileBrowserDialogs.MoveFolderPickerSettingsIdentifier));
        }
        finally
        {
            CleanupTempDirectory(currentDir);
            CleanupTempDirectory(recordedDir);
        }
    }

    [Fact]
    public async Task GetFolderPickerStartFolderFallsBackToTheCurrentFolderWhenTheRecordedFolderIsGone()
    {
        var currentDir = CreateTempTestDirectory();
        var recordedDir = CreateTempTestDirectory();
        using var viewModel = new FileBrowserPaneViewModel(new FileBrowserPaneService(), new WorkspaceState(), folderWatcherService: NoOpFolderWatcherService.Shared);

        try
        {
            await viewModel.LoadFolderAsync(currentDir).ConfigureAwait(true);
            viewModel.RecordFolderPickerSelection(FileBrowserDialogs.OpenFolderPickerSettingsIdentifier, recordedDir);
            Directory.Delete(recordedDir);

            Assert.Equal(currentDir, viewModel.GetFolderPickerStartFolder(FileBrowserDialogs.OpenFolderPickerSettingsIdentifier));
        }
        finally
        {
            CleanupTempDirectory(currentDir);
            CleanupTempDirectory(recordedDir);
        }
    }

    [Fact]
    public void ConstructorInitializesProperties()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();

        // Act
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        // Assert
        Assert.NotNull(viewModel.Items);
        Assert.NotNull(viewModel.BreadcrumbItems);
        Assert.NotNull(viewModel.NavigateBackCommand);
        Assert.NotNull(viewModel.NavigateForwardCommand);
        Assert.NotNull(viewModel.NavigateUpCommand);
        Assert.NotNull(viewModel.NavigateHomeCommand);
        Assert.NotNull(viewModel.RefreshCommand);
        Assert.NotNull(viewModel.ToggleSortCommand);
        Assert.NotNull(viewModel.ResetFiltersCommand);
        Assert.NotNull(viewModel.ToggleImagesOnlyCommand);
        Assert.NotNull(viewModel.EditExifCommand);
        Assert.NotNull(viewModel.SetViewModeCommand);
        Assert.NotNull(viewModel.OpenFolderCommand);
        Assert.NotNull(viewModel.CreateFolderCommand);
        Assert.NotNull(viewModel.RenameSelectionCommand);
        Assert.NotNull(viewModel.MoveSelectionCommand);
        Assert.NotNull(viewModel.MoveSelectionToParentCommand);
        Assert.NotNull(viewModel.DeleteSelectionCommand);
    }

    [Fact]
    public void ShowImagesOnlyDefaultsToTrue()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();

        // Act
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        // Assert
        Assert.True(viewModel.ShowImagesOnly);
    }

    [Fact]
    public void FileViewModeDefaultsToDetails()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();

        // Act
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        // Assert
        Assert.Equal(FileViewMode.Details, viewModel.FileViewMode);
    }

    [Fact]
    public void DetailsColumnsDefaultStateMatchesExpected()
    {
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();

        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        Assert.True(viewModel.ShowDetailsModifiedColumn);
        Assert.True(viewModel.ShowDetailsResolutionColumn);
        Assert.True(viewModel.ShowDetailsSizeColumn);
        Assert.False(viewModel.ShowDetailsTakenAtColumn);
        Assert.False(viewModel.ShowDetailsLocationColumn);
        Assert.Equal(Visibility.Visible, viewModel.DetailsModifiedColumnVisibility);
        Assert.Equal(Visibility.Collapsed, viewModel.DetailsTakenAtColumnVisibility);
    }

    [Fact]
    public void SettingDetailsColumnVisibilityPropertiesUpdatesVisibility()
    {
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();

        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        viewModel.ShowDetailsModifiedColumn = false;
        viewModel.ShowDetailsTakenAtColumn = true;

        Assert.Equal(Visibility.Collapsed, viewModel.DetailsModifiedColumnVisibility);
        Assert.Equal(Visibility.Visible, viewModel.DetailsTakenAtColumnVisibility);
    }

    [Fact]
    public void SortColumnDefaultsToName()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();

        // Act
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        // Assert
        Assert.Equal(FileSortColumn.Name, viewModel.SortColumn);
    }

    [Fact]
    public void SortDirectionDefaultsToAscending()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();

        // Act
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        // Assert
        Assert.Equal(SortDirection.Ascending, viewModel.SortDirection);
    }

    [Fact]
    public void ToggleSortTogglesSortDirection()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        // Act
        viewModel.ToggleSort(FileSortColumn.Name);

        // Assert
        Assert.Equal(SortDirection.Descending, viewModel.SortDirection);
    }

    [Fact]
    public void ToggleSortChangesSortColumn()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        // Act
        viewModel.ToggleSort(FileSortColumn.Size);

        // Assert
        Assert.Equal(FileSortColumn.Size, viewModel.SortColumn);
        Assert.Equal(SortDirection.Ascending, viewModel.SortDirection);
    }

    [Fact]
    public void ToggleSortSupportsTakenAtAndLocationColumns()
    {
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        viewModel.ToggleSort(FileSortColumn.TakenAt);
        Assert.Equal(FileSortColumn.TakenAt, viewModel.SortColumn);
        Assert.Equal("▲", viewModel.TakenAtSortIndicator);

        viewModel.ToggleSort(FileSortColumn.Location);
        Assert.Equal(FileSortColumn.Location, viewModel.SortColumn);
        Assert.Equal("▲", viewModel.LocationSortIndicator);
    }

    [Fact]
    public void ResetFiltersClearsSearchText()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared)
        {
            SearchText = "test"
        };

        // Act
        viewModel.ResetFilters();

        // Assert
        Assert.Null(viewModel.SearchText);
    }

    [Fact]
    public void ResetFiltersSetsShowImagesOnlyToTrue()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared)
        {
            ShowImagesOnly = false
        };

        // Act
        viewModel.ResetFilters();

        // Assert
        Assert.True(viewModel.ShowImagesOnly);
    }

    [Fact]
    public void SettingSearchTextUpdatesHasActiveFilters()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        // Act
        viewModel.SearchText = "test";

        // Assert
        Assert.True(viewModel.HasActiveFilters);
    }

    [Fact]
    public void SettingShowImagesOnlyToFalseUpdatesHasActiveFilters()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        // Act
        viewModel.ShowImagesOnly = false;

        // Assert
        Assert.True(viewModel.HasActiveFilters);
    }

    [Fact]
    public void SelectedItemUpdatesWorkspaceState()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);
        var photoListItem = CreatePhotoListItem("test.jpg");

        // Act
        viewModel.SelectedItem = photoListItem;

        // Assert
        Assert.Equal(1, workspaceState.SelectedPhotoCount);
        Assert.NotNull(workspaceState.SelectedPhotos);
        Assert.Single(workspaceState.SelectedPhotos);
    }

    [Fact]
    public void SelectedFolderDoesNotUpdateWorkspaceState()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);
        var folderItem = CreateFolderListItem("TestFolder");

        // Act
        viewModel.SelectedItem = folderItem;

        // Assert
        Assert.Equal(0, workspaceState.SelectedPhotoCount);
    }

    [Fact]
    public void WorkspacePhotoFocusRequestSelectsMatchingItem()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);
        var first = CreatePhotoListItem("first.jpg");
        var second = CreatePhotoListItem("second.jpg");
        viewModel.Items.Add(first);
        viewModel.Items.Add(second);

        // Act
        workspaceState.RequestPhotoFocus(second.FilePath);

        // Assert
        Assert.Equal(second, viewModel.SelectedItem);
        Assert.Single(viewModel.SelectedItems);
        Assert.Equal(second, viewModel.SelectedItems[0]);
    }

    [Theory]
    [InlineData(0, true, 1, 1)]
    [InlineData(1, false, 0, 1)]
    [InlineData(1, true, 1, 0)]
    [InlineData(0, false, 0, 0)]
    public void NavigationRequestsRevealOnlyWhenSelectionMoves(int startIndex, bool forward, int expectedIndex, int expectedRequests)
    {
        // Arrange
        using var viewModel = new FileBrowserPaneViewModel(new FileBrowserPaneService(), new WorkspaceState(), folderWatcherService: NoOpFolderWatcherService.Shared);
        viewModel.Items.Add(CreatePhotoListItem("first.jpg"));
        viewModel.Items.Add(CreatePhotoListItem("second.jpg"));
        viewModel.SelectedItem = viewModel.Items[startIndex];
        var requests = 0;
        viewModel.SelectionRevealRequested += (_, _) => requests++;

        // Act
        if (forward)
        {
            viewModel.SelectNext();
        }
        else
        {
            viewModel.SelectPrevious();
        }

        // Assert
        Assert.Same(viewModel.Items[expectedIndex], viewModel.SelectedItem);
        Assert.Equal(expectedRequests, requests);
    }

    [Theory]
    [InlineData("second.jpg", 1)]
    [InlineData("missing.jpg", 0)]
    public void WorkspacePhotoFocusRequestRequestsRevealForListedPhoto(string fileName, int expectedRequests)
    {
        // Arrange
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(new FileBrowserPaneService(), workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);
        var second = CreatePhotoListItem("second.jpg");
        viewModel.Items.Add(second);
        viewModel.SelectedItem = second;
        var requests = 0;
        viewModel.SelectionRevealRequested += (_, _) => requests++;

        // Act: 選択済みの写真でも、一覧を別の位置へ動かした後なら表示し直す
        workspaceState.RequestPhotoFocus(CreatePhotoListItem(fileName).FilePath);

        // Assert
        Assert.Equal(expectedRequests, requests);
    }

    [Fact]
    public async Task LoadFolderAsyncUpdatesCurrentFolderPath()
    {
        // Arrange
        var tempDir = CreateTempTestDirectory();
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        try
        {
            // Act
            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);

            // Assert
            Assert.Equal(tempDir, viewModel.CurrentFolderPath);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task LoadFolderAsyncUpdatesWorkspaceState()
    {
        // Arrange
        var tempDir = CreateTempTestDirectory();
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        try
        {
            // Act
            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);

            // Assert
            Assert.Equal(tempDir, workspaceState.CurrentFolderPath);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Theory]
    [InlineData(new[] { "b.jpg" }, new[] { "b.jpg" })]
    // 主となる選択（最後に指定した c.jpg）が先頭になる
    [InlineData(new[] { "a.jpg", "c.jpg" }, new[] { "c.jpg", "a.jpg" })]
    [InlineData(new string[0], new string[0])]
    public async Task RefreshAsyncKeepsTheSelection(string[] selected, string[] expected)
    {
        var tempDir = CreateTempTestDirectory();
        foreach (var name in new[] { "a.jpg", "b.jpg", "c.jpg" })
        {
            await File.WriteAllBytesAsync(Path.Combine(tempDir, name), [0]).ConfigureAwait(true);
        }

        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(new FileBrowserPaneService(), workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        try
        {
            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);
            Select(viewModel, selected);
            var restored = new List<string>();
            viewModel.SelectionRestored += (_, e) => restored.AddRange(e.Items.Select(item => item.FileName));

            await viewModel.RefreshAsync().ConfigureAwait(true);

            Assert.Equal(expected, restored);
            Assert.Equal(expected, viewModel.SelectedItems.Select(item => item.FileName));
            Assert.NotNull(workspaceState.SelectedPhotos);
            Assert.Equal(expected, workspaceState.SelectedPhotos.Select(item => item.FileName));
            Assert.Equal(expected.FirstOrDefault(), viewModel.SelectedItem?.FileName);
            // 読み直した後の項目を指していること
            Assert.All(viewModel.SelectedItems, item => Assert.Contains(item, viewModel.Items));
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task RefreshAsyncDropsDeletedFilesFromTheSelection()
    {
        var tempDir = CreateTempTestDirectory();
        await File.WriteAllBytesAsync(Path.Combine(tempDir, "a.jpg"), [0]).ConfigureAwait(true);
        await File.WriteAllBytesAsync(Path.Combine(tempDir, "b.jpg"), [0]).ConfigureAwait(true);
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(new FileBrowserPaneService(), workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        try
        {
            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);
            Select(viewModel, ["a.jpg"]);
            await ChangeWhenReleasedAsync(() => File.Delete(Path.Combine(tempDir, "a.jpg"))).ConfigureAwait(true);

            await viewModel.RefreshAsync().ConfigureAwait(true);

            Assert.Null(viewModel.SelectedItem);
            Assert.Empty(viewModel.SelectedItems);
            Assert.NotNull(workspaceState.SelectedPhotos);
            Assert.Empty(workspaceState.SelectedPhotos);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    // 戻した選択は移動・削除の対象になるので、同じと言い切れない項目は選び直さない
    [Theory]
    // 同じ名前のフォルダーに置き換わった
    [InlineData(true)]
    // 大文字小文字だけが違う名前に変わった
    [InlineData(false)]
    public async Task RefreshAsyncDoesNotSelectAnotherItemInPlaceOfTheSelectedOne(bool replacedByFolder)
    {
        var tempDir = CreateTempTestDirectory();
        var path = Path.Combine(tempDir, "a.jpg");
        await File.WriteAllBytesAsync(path, [0]).ConfigureAwait(true);
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(new FileBrowserPaneService(), workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        try
        {
            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);
            Select(viewModel, ["a.jpg"]);
            if (replacedByFolder)
            {
                await ChangeWhenReleasedAsync(() => File.Delete(path)).ConfigureAwait(true);
                Directory.CreateDirectory(path);
            }
            else
            {
                await ChangeWhenReleasedAsync(() => File.Move(path, Path.Combine(tempDir, "A.jpg"))).ConfigureAwait(true);
            }

            await viewModel.RefreshAsync().ConfigureAwait(true);

            Assert.Single(viewModel.Items);
            Assert.Null(viewModel.SelectedItem);
            Assert.Empty(viewModel.SelectedItems);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task RefreshAsyncClearsTheSelectionWhenTheReloadFailsUnexpectedly()
    {
        var tempDir = CreateTempTestDirectory();
        var photo = CreatePhotoListItem("photo.jpg");
        var paneService = new GatedFileBrowserPaneService { SecondLoadResult = [photo] };
        paneService.FirstLoadGate.SetResult();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(
            paneService,
            workspaceState,
            null,
            null,
            new StubFileOperationService(),
            folderWatcherService: NoOpFolderWatcherService.Shared);

        try
        {
            // 1 回目は空、2 回目で写真が入り、3 回目は失敗させる
            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);
            await viewModel.RefreshAsync().ConfigureAwait(true);
            viewModel.UpdateSelection([photo]);
            viewModel.SelectedItem = photo;
            paneService.Failure = new InvalidOperationException("read failed");

            await viewModel.RefreshAsync().ConfigureAwait(true);

            Assert.Empty(viewModel.Items);
            Assert.Null(viewModel.SelectedItem);
            Assert.Empty(viewModel.SelectedItems);
            Assert.NotNull(workspaceState.SelectedPhotos);
            Assert.Empty(workspaceState.SelectedPhotos);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task LoadFolderAsyncClearsTheSelectionWhenAnotherFolderIsLoaded()
    {
        var first = CreateTempTestDirectory();
        var second = CreateTempTestDirectory();
        await File.WriteAllBytesAsync(Path.Combine(first, "a.jpg"), [0]).ConfigureAwait(true);
        await File.WriteAllBytesAsync(Path.Combine(second, "a.jpg"), [0]).ConfigureAwait(true);
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(new FileBrowserPaneService(), workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        try
        {
            await viewModel.LoadFolderAsync(first).ConfigureAwait(true);
            Select(viewModel, ["a.jpg"]);

            await viewModel.LoadFolderAsync(second).ConfigureAwait(true);

            Assert.Null(viewModel.SelectedItem);
            Assert.Empty(viewModel.SelectedItems);
            Assert.NotNull(workspaceState.SelectedPhotos);
            Assert.Empty(workspaceState.SelectedPhotos);
        }
        finally
        {
            CleanupTempDirectory(first);
            CleanupTempDirectory(second);
        }
    }

    // 解像度はサムネイルの生成で後から入る。進捗・完了の文言を表示している間は上書きしない
    [Theory]
    [InlineData(null, true)]
    [InlineData("コピー完了", false)]
    public async Task ResolutionArrivingLaterUpdatesTheStatusBar(string? overridingText, bool expected)
    {
        var tempDir = CreateTempTestDirectory();
        await File.WriteAllBytesAsync(Path.Combine(tempDir, "a.jpg"), [0]).ConfigureAwait(true);
        using var viewModel = new FileBrowserPaneViewModel(new FileBrowserPaneService(), new WorkspaceState(), folderWatcherService: NoOpFolderWatcherService.Shared);

        try
        {
            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);
            Select(viewModel, ["a.jpg"]);
            if (overridingText is not null)
            {
                viewModel.Status.SetStatusBarText(overridingText);
            }

            var item = viewModel.SelectedItem!;
            Assert.True(item.UpdateThumbnail(null, item.ThumbnailKey, item.Generation, 1234, 567));

            Assert.Equal(expected, viewModel.Status.StatusBarText!.Contains("1234", StringComparison.Ordinal));
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    // 読み込みの直後は、サムネイルの生成がファイルを開いていることがあるので、手放すまで待つ
    private static async Task ChangeWhenReleasedAsync(Action change)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                change();
                return;
            }
            catch (IOException) when (attempt < 100)
            {
                await Task.Delay(50).ConfigureAwait(true);
            }
        }
    }

    // 最後の名前を主となる選択にする
    private static void Select(FileBrowserPaneViewModel viewModel, string[] names)
    {
        var items = names.Select(name => viewModel.Items.Single(item => item.FileName == name)).ToList();
        viewModel.UpdateSelection(items);
        viewModel.SelectedItem = items.LastOrDefault();
    }

    [Fact]
    public async Task LoadFolderAsyncPublishesOnlyThePhotosOfTheFolder()
    {
        var tempDir = CreateTempTestDirectory();
        Directory.CreateDirectory(Path.Combine(tempDir, "sub"));
        await File.WriteAllBytesAsync(Path.Combine(tempDir, "a.jpg"), [0]).ConfigureAwait(true);
        await File.WriteAllBytesAsync(Path.Combine(tempDir, "b.jpg"), [0]).ConfigureAwait(true);
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(new FileBrowserPaneService(), workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        try
        {
            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);

            Assert.Contains(viewModel.Items, item => item.IsFolder);
            Assert.Equal(["a.jpg", "b.jpg"], workspaceState.PhotoItems.Select(item => item.FileName).Order());
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task LoadFolderAsyncReplacesThePublishedPhotosWhenAnotherFolderIsLoaded()
    {
        var first = CreateTempTestDirectory();
        var second = CreateTempTestDirectory();
        await File.WriteAllBytesAsync(Path.Combine(first, "a.jpg"), [0]).ConfigureAwait(true);
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(new FileBrowserPaneService(), workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        try
        {
            await viewModel.LoadFolderAsync(first).ConfigureAwait(true);
            Assert.Single(workspaceState.PhotoItems);

            await viewModel.LoadFolderAsync(second).ConfigureAwait(true);

            Assert.Empty(workspaceState.PhotoItems);
        }
        finally
        {
            CleanupTempDirectory(first);
            CleanupTempDirectory(second);
        }
    }

    [Fact]
    public async Task LoadFolderAsyncCancelledByConcurrentCallDoesNotShowErrorOverlay()
    {
        // 並行する LoadFolderAsync が先行呼び出しの CTS を Cancel + Dispose した後、
        // 先行側が破棄済み CTS に触れて ObjectDisposedException となり
        // エラーオーバーレイを誤表示しないこと（#164 回帰テスト）
        var tempDir = CreateTempTestDirectory();
        try
        {
            var paneService = new GatedFileBrowserPaneService
            {
                SecondLoadResult = [CreatePhotoListItem("photo.jpg")],
            };
            using var viewModel = new FileBrowserPaneViewModel(
                paneService,
                new WorkspaceState(),
                null,
                null,
                new StubFileOperationService(),
                folderWatcherService: NoOpFolderWatcherService.Shared);

            var firstLoad = viewModel.LoadFolderAsync(tempDir);
            await viewModel.LoadFolderAsync(tempDir, updateHistory: false).ConfigureAwait(true);

            paneService.FirstLoadGate.SetResult();
            await firstLoad.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);

            Assert.Equal(Visibility.Collapsed, viewModel.Status.StatusVisibility);
            Assert.Null(viewModel.Status.StatusMessage);
            Assert.Single(viewModel.Items);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task ShowImagesOnlyChangeReloadsFolderExactlyOnce()
    {
        // setter（UpdateFilterState）由来の再読み込みは 1 回だけであること（#164 二重発火対策）
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var viewModel = CreateViewModelWithFakes(out var fakePaneService, out _);
            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);
            Assert.Equal(1, fakePaneService.LoadFolderCallCount);

            viewModel.ShowImagesOnly = false;

            Assert.Equal(2, fakePaneService.LoadFolderCallCount);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task ToggleImagesOnlyCommandReloadsFolderExactlyOnce()
    {
        // コマンド経由のトグルでも再読み込みが重複しないこと（#164 二重発火対策）
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var viewModel = CreateViewModelWithFakes(out var fakePaneService, out _);
            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);
            Assert.Equal(1, fakePaneService.LoadFolderCallCount);

            viewModel.ToggleImagesOnlyCommand.Execute(null);

            Assert.False(viewModel.ShowImagesOnly);
            Assert.Equal(2, fakePaneService.LoadFolderCallCount);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task ResetFiltersWithBothFiltersActiveReloadsFolderExactlyOnce()
    {
        // 2 つのフィルタが同時に変化しても再読み込みは 1 回に合流すること（#164 と同根の二重発火対策）
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var viewModel = CreateViewModelWithFakes(out var fakePaneService, out _);
            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);
            viewModel.SearchText = "test";
            viewModel.ShowImagesOnly = false;
            Assert.Equal(3, fakePaneService.LoadFolderCallCount);

            viewModel.ResetFilters();

            Assert.Null(viewModel.SearchText);
            Assert.True(viewModel.ShowImagesOnly);
            Assert.Equal(4, fakePaneService.LoadFolderCallCount);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Theory]
    [InlineData(null, "tokyo", "tokyo")]
    [InlineData("tokyo", "osaka", "osaka")]
    [InlineData("tokyo", "tokyo", "tokyo")]
    [InlineData("tokyo", "", "")]
    [InlineData(null, "", null)]
    public async Task ApplySearchReloadsFolderExactlyOnce(string? current, string entered, string? expected)
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var viewModel = CreateViewModelWithFakes(out var fakePaneService, out _);
            viewModel.SearchText = current;
            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);
            Assert.Equal(1, fakePaneService.LoadFolderCallCount);

            await viewModel.ApplySearchAsync(entered).ConfigureAwait(true);

            Assert.Equal(expected, viewModel.SearchText);
            Assert.Equal(2, fakePaneService.LoadFolderCallCount);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task IsFileListEmptyChangesOnlyWhenTheLoadedListBecomesEmptyOrFilled()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var viewModel = CreateViewModelWithFakes(out var fakePaneService, out _);
            var changes = new List<bool>();
            viewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FileBrowserPaneViewModel.IsFileListEmpty))
                {
                    changes.Add(viewModel.IsFileListEmpty);
                }
            };
            Assert.False(viewModel.IsFileListEmpty);

            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);
            Assert.Equal([true], changes);

            fakePaneService.LoadResult = [new PhotoListItem(new PhotoItem(Path.Combine(tempDir, "a.jpg"), 1, DateTimeOffset.UnixEpoch, isFolder: false), thumbnail: null)];
            await viewModel.RefreshAsync().ConfigureAwait(true);
            Assert.Equal([true, false], changes);

            // 項目を入れ替える間は、一時的に空になっても変わらない
            await viewModel.RefreshAsync().ConfigureAwait(true);
            Assert.Equal([true, false], changes);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public void ResetFiltersWithDefaultFiltersDoesNotReloadFolder()
    {
        // フィルタが既定値のままなら再読み込みを起動しないこと
        using var viewModel = CreateViewModelWithFakes(out var fakePaneService, out _);

        viewModel.ResetFilters();

        Assert.Equal(0, fakePaneService.LoadFolderCallCount);
    }

    [Fact]
    public void CanCreateFolderDefaultsToFalse()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();

        // Act
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        // Assert
        Assert.False(viewModel.CanCreateFolder);
    }

    [Fact]
    public async Task CanCreateFolderBecomesTrueAfterLoadFolderAsync()
    {
        // Arrange
        var tempDir = CreateTempTestDirectory();
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        try
        {
            // Act
            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);

            // Assert
            Assert.True(viewModel.CanCreateFolder);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public void CanRenameSelectionTrueWhenSingleItemSelected()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);
        var item = CreatePhotoListItem("test.jpg");

        // Act
        viewModel.UpdateSelection(new[] { item });

        // Assert
        Assert.True(viewModel.CanRenameSelection);
    }

    [Fact]
    public void CanRenameSelectionFalseWhenNoSelection()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        // Act
        viewModel.UpdateSelection(Array.Empty<PhotoListItem>());

        // Assert
        Assert.False(viewModel.CanRenameSelection);
    }

    [Fact]
    public void CanRenameSelectionFalseWhenMultipleSelected()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);
        var first = CreatePhotoListItem("test1.jpg");
        var second = CreatePhotoListItem("test2.jpg");

        // Act
        viewModel.UpdateSelection(new[] { first, second });

        // Assert
        Assert.False(viewModel.CanRenameSelection);
    }

    [Fact]
    public void CanModifySelectionTrueWhenSelected()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);
        var item = CreatePhotoListItem("test.jpg");

        // Act
        viewModel.UpdateSelection(new[] { item });

        // Assert
        Assert.True(viewModel.CanModifySelection);
    }

    [Fact]
    public async Task CanMoveToParentSelectionTrueWithSelectionAndParentFolder()
    {
        // Arrange
        var tempDir = CreateTempTestDirectory();
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);
        var item = CreatePhotoListItem("test.jpg");

        try
        {
            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);

            // Act
            viewModel.UpdateSelection(new[] { item });

            // Assert
            Assert.True(viewModel.CanMoveToParentSelection);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public void CanMoveToParentSelectionFalseWithoutSelection()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        // Act
        viewModel.UpdateSelection(Array.Empty<PhotoListItem>());

        // Assert
        Assert.False(viewModel.CanMoveToParentSelection);
    }

    [Fact]
    public void DisposeCanBeCalledMultipleTimes()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        // Act & Assert (Should not throw)
        viewModel.Dispose();
        viewModel.Dispose();
    }

    [Fact]
    public void ToggleImagesOnlyCommandTogglesShowImagesOnly()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);
        var initialValue = viewModel.ShowImagesOnly;
        var expectedTextBeforeToggle = initialValue
            ? LocalizationService.GetString("MenuViewAllFiles.Text")
            : LocalizationService.GetString("MenuViewImagesOnly.Text");

        // Act
        var menuTextBeforeToggle = viewModel.ToggleImagesOnlyMenuText;
        viewModel.ToggleImagesOnlyCommand.Execute(null);

        // Assert
        Assert.Equal(expectedTextBeforeToggle, menuTextBeforeToggle);
        Assert.NotEqual(initialValue, viewModel.ShowImagesOnly);
        var expectedTextAfterToggle = viewModel.ShowImagesOnly
            ? LocalizationService.GetString("MenuViewAllFiles.Text")
            : LocalizationService.GetString("MenuViewImagesOnly.Text");
        Assert.Equal(expectedTextAfterToggle, viewModel.ToggleImagesOnlyMenuText);
    }

    [Fact]
    public void SetViewModeCommandChangesFileViewMode()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);

        // Act
        viewModel.SetViewModeCommand.Execute("Icon");

        // Assert
        Assert.Equal(FileViewMode.Icon, viewModel.FileViewMode);
    }

    [Fact]
    public void SetViewModeCommandIgnoresInvalidParameter()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);
        var original = viewModel.FileViewMode;

        // Act
        viewModel.SetViewModeCommand.Execute("InvalidMode");

        // Assert
        Assert.Equal(original, viewModel.FileViewMode);
    }

    [Fact]
    public void SetViewModeCommandIgnoresNullParameter()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);
        var original = viewModel.FileViewMode;

        // Act
        viewModel.SetViewModeCommand.Execute(null);

        // Assert
        Assert.Equal(original, viewModel.FileViewMode);
    }

    [Fact]
    public void ResolveItemsByFilePathsReturnsOnlyMatchingPhotoItems()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);
        var photo = CreatePhotoListItem("match.jpg");
        var folder = CreateFolderListItem("folder");
        viewModel.Items.Add(photo);
        viewModel.Items.Add(folder);

        // Act
        var requestedPaths = new[] { photo.FilePath.ToUpperInvariant(), folder.FilePath };
        var result = viewModel.ResolveItemsByFilePaths(requestedPaths);

        // Assert
        Assert.Collection(
            result,
            item => Assert.Equal(photo.FilePath, item.FilePath));
    }

    [Fact]
    public void ResolveItemsByFilePathsReturnsEmptyWhenNoMatch()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);
        viewModel.Items.Add(CreatePhotoListItem("exists.jpg"));

        // Act
        var requestedPaths = new[] { @"C:\test\missing.jpg" };
        var result = viewModel.ResolveItemsByFilePaths(requestedPaths);

        // Assert
        Assert.Empty(result);
    }

    [Fact]
    public async Task OpenFolderCommandInvokesConfiguredUiAction()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);
        var invokedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        viewModel.ConfigureUiActionHandlers(
            () =>
            {
                invokedTcs.TrySetResult(true);
                return Task.CompletedTask;
            },
            null,
            null,
            null,
            null,
            null);

        // Act
        viewModel.OpenFolderCommand.Execute(null);

        // Assert
        await TestTasks.AssertCompletesWithinAsync(invokedTcs.Task, TestTasks.HangTimeout).ConfigureAwait(true);
    }

    [Fact]
    public async Task CreateFolderCommandCanExecuteReflectsCurrentFolder()
    {
        // Arrange
        var tempDir = CreateTempTestDirectory();
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);
        viewModel.ConfigureUiActionHandlers(
            null,
            () => Task.CompletedTask,
            null,
            null,
            null,
            null);

        try
        {
            // Act & Assert
            Assert.False(viewModel.CreateFolderCommand.CanExecute(null));

            await viewModel.LoadFolderAsync(tempDir).ConfigureAwait(true);

            Assert.True(viewModel.CreateFolderCommand.CanExecute(null));
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public void RenameSelectionCommandCanExecuteReflectsSelectionCount()
    {
        // Arrange
        var service = new FileBrowserPaneService();
        var workspaceState = new WorkspaceState();
        using var viewModel = new FileBrowserPaneViewModel(service, workspaceState, folderWatcherService: NoOpFolderWatcherService.Shared);
        viewModel.ConfigureUiActionHandlers(
            null,
            null,
            () => Task.CompletedTask,
            null,
            null,
            null);
        var first = CreatePhotoListItem("first.jpg");
        var second = CreatePhotoListItem("second.jpg");

        // Act & Assert
        Assert.False(viewModel.RenameSelectionCommand.CanExecute(null));

        viewModel.UpdateSelection(new[] { first });
        Assert.True(viewModel.RenameSelectionCommand.CanExecute(null));

        viewModel.UpdateSelection(new[] { first, second });
        Assert.False(viewModel.RenameSelectionCommand.CanExecute(null));
    }

    private static string CreateTempTestDirectory()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"test-filebrowservm-{Guid.NewGuid()}");
        Directory.CreateDirectory(tempDir);
        return tempDir;
    }

    private static void CleanupTempDirectory(string directory)
    {
        if (Directory.Exists(directory))
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (UnauthorizedAccessException)
            {
                // ベストエフォート
            }
            catch (DirectoryNotFoundException)
            {
                // ベストエフォート
            }
            catch (PathTooLongException)
            {
                // ベストエフォート
            }
            catch (IOException)
            {
                // ベストエフォート
            }
        }
    }

    // =========================================================
    // ExecuteCreateFolderAsync
    // =========================================================

    [Fact]
    public async Task ExecuteCreateFolderAsync_NullCurrentFolder_ReturnsNoParent()
    {
        using var vm = CreateViewModelWithFakes(out _, out _);

        var result = await vm.ExecuteCreateFolderAsync("NewFolder");

        Assert.False(result.IsSuccess);
        Assert.Equal(FileOperationError.NoParent, result.Error);
    }

    [Fact]
    public async Task ExecuteCreateFolderAsync_InvalidName_ReturnsInvalidName()
    {
        using var vm = CreateViewModelWithFakes(out _, out _);

        var result = await vm.ExecuteCreateFolderAsync("bad:name");

        Assert.False(result.IsSuccess);
        Assert.Equal(FileOperationError.InvalidName, result.Error);
    }

    [Fact]
    public async Task ExecuteCreateFolderAsync_ServiceReturnsAlreadyExists_ReturnsAlreadyExists()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out var fakePaneService, out var stubOp);
            stubOp.CreateFolderResult = FileOperationResult.Failure(FileOperationError.AlreadyExists);
            await vm.LoadFolderAsync(tempDir).ConfigureAwait(true);

            var result = await vm.ExecuteCreateFolderAsync("ExistingFolder");

            Assert.False(result.IsSuccess);
            Assert.Equal(FileOperationError.AlreadyExists, result.Error);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task ExecuteCreateFolderAsync_Success_CallsRefresh()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out var fakePaneService, out var stubOp);
            stubOp.CreateFolderResult = FileOperationResult.Success(Path.Combine(tempDir, "NewFolder"));
            await vm.LoadFolderAsync(tempDir).ConfigureAwait(true);
            var before = fakePaneService.LoadFolderCallCount;

            var result = await vm.ExecuteCreateFolderAsync("NewFolder");

            Assert.True(result.IsSuccess);
            Assert.Equal(before + 1, fakePaneService.LoadFolderCallCount);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    // =========================================================
    // ExecuteRenameAsync
    // =========================================================

    [Fact]
    public async Task ExecuteRenameAsync_SameName_ReturnsSuccessWithoutRenameCall()
    {
        using var vm = CreateViewModelWithFakes(out _, out var stubOp);
        var item = CreatePhotoListItem("photo.jpg");

        var result = await vm.ExecuteRenameAsync(item, "photo.jpg");

        Assert.True(result.IsSuccess);
        Assert.False(stubOp.RenameItemWasCalled);
    }

    [Fact]
    public async Task ExecuteRenameAsync_InvalidName_ReturnsInvalidName()
    {
        using var vm = CreateViewModelWithFakes(out _, out _);
        var item = CreatePhotoListItem("photo.jpg");

        var result = await vm.ExecuteRenameAsync(item, "bad:name");

        Assert.False(result.IsSuccess);
        Assert.Equal(FileOperationError.InvalidName, result.Error);
    }

    [Fact]
    public async Task ExecuteRenameAsync_Success_CallsRefresh()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out var fakePaneService, out var stubOp);
            stubOp.RenameItemResult = FileOperationResult.Success(Path.Combine(tempDir, "renamed.jpg"));
            await vm.LoadFolderAsync(tempDir).ConfigureAwait(true);
            var before = fakePaneService.LoadFolderCallCount;
            var item = CreatePhotoListItem("original.jpg");

            var result = await vm.ExecuteRenameAsync(item, "renamed.jpg");

            Assert.True(result.IsSuccess);
            Assert.Equal(before + 1, fakePaneService.LoadFolderCallCount);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    // =========================================================
    // ExecuteMoveItemsToFolderAsync
    // =========================================================

    [Fact]
    public async Task ExecuteMoveItemsToFolderAsync_AllFail_DoesNotCallRefresh()
    {
        var failure = new FileOperationFailure("path", "photo.jpg", FileOperationError.AlreadyExists);
        using var vm = CreateViewModelWithFakes(out var fakePaneService, out var stubOp);
        stubOp.MoveItemsResult = new FileOperationSummary(0, 0, new[] { failure });

        var summary = await vm.ExecuteMoveItemsToFolderAsync(new List<PhotoListItem>(), Path.GetTempPath());

        Assert.Equal(0, summary.SuccessCount);
        Assert.True(summary.HasFailures);
        Assert.Equal(0, fakePaneService.LoadFolderCallCount);
    }

    [Fact]
    public async Task ExecuteMoveItemsToFolderAsync_PartialSuccess_CallsRefresh()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            var failure = new FileOperationFailure("path2", "file2.jpg", FileOperationError.AlreadyExists);
            using var vm = CreateViewModelWithFakes(out var fakePaneService, out var stubOp);
            stubOp.MoveItemsResult = new FileOperationSummary(1, 0, new[] { failure });
            await vm.LoadFolderAsync(tempDir).ConfigureAwait(true);
            var before = fakePaneService.LoadFolderCallCount;

            var summary = await vm.ExecuteMoveItemsToFolderAsync(new List<PhotoListItem>(), Path.GetTempPath());

            Assert.Equal(1, summary.SuccessCount);
            Assert.Equal(before + 1, fakePaneService.LoadFolderCallCount);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task ExecuteMoveItemsToFolderAsync_WithConflictCallback_UsesAsyncPath()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out var fakePaneService, out var stubOp);
            stubOp.MoveItemsResult = new FileOperationSummary(1, 0, Array.Empty<FileOperationFailure>());
            await vm.LoadFolderAsync(tempDir).ConfigureAwait(true);
            var before = fakePaneService.LoadFolderCallCount;
            var summary = await vm.ExecuteMoveItemsToFolderAsync(
                new List<PhotoListItem>(),
                Path.GetTempPath(),
                (_, _) => Task.FromResult(ConflictResolution.Skip));

            Assert.Equal(1, summary.SuccessCount);
            Assert.Equal(before + 1, fakePaneService.LoadFolderCallCount);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task ExecuteMoveItemsToFolderAsync_AllSkip_CallsRefresh()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out var fakePaneService, out var stubOp);
            stubOp.MoveItemsResult = new FileOperationSummary(0, 3, Array.Empty<FileOperationFailure>());
            await vm.LoadFolderAsync(tempDir).ConfigureAwait(true);
            var before = fakePaneService.LoadFolderCallCount;

            var summary = await vm.ExecuteMoveItemsToFolderAsync(new List<PhotoListItem>(), Path.GetTempPath());

            Assert.Equal(0, summary.SuccessCount);
            Assert.Equal(3, summary.SkipCount);
            Assert.Equal(before + 1, fakePaneService.LoadFolderCallCount);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task ExecuteMoveItemsToFolderAsync_WithConflictCallback_AllSkip_CallsRefresh()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out var fakePaneService, out var stubOp);
            stubOp.MoveItemsResult = new FileOperationSummary(0, 2, Array.Empty<FileOperationFailure>());
            await vm.LoadFolderAsync(tempDir).ConfigureAwait(true);
            var before = fakePaneService.LoadFolderCallCount;

            var summary = await vm.ExecuteMoveItemsToFolderAsync(
                new List<PhotoListItem>(),
                Path.GetTempPath(),
                (_, _) => Task.FromResult(ConflictResolution.Skip));

            Assert.Equal(0, summary.SuccessCount);
            Assert.Equal(2, summary.SkipCount);
            Assert.Equal(before + 1, fakePaneService.LoadFolderCallCount);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task ExecuteCopyItemsToFolderAsync_AllSkip_CallsRefresh()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out var fakePaneService, out var stubOp);
            stubOp.CopyItemsResult = new FileOperationSummary(0, 2, Array.Empty<FileOperationFailure>());
            await vm.LoadFolderAsync(tempDir).ConfigureAwait(true);
            var before = fakePaneService.LoadFolderCallCount;

            var summary = await vm.ExecuteCopyItemsToFolderAsync(new List<PhotoListItem>(), Path.GetTempPath());

            Assert.Equal(0, summary.SuccessCount);
            Assert.Equal(2, summary.SkipCount);
            Assert.Equal(before + 1, fakePaneService.LoadFolderCallCount);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    // =========================================================
    // ExecuteDeleteItemsAsync
    // =========================================================

    [Fact]
    public async Task ExecuteDeleteItemsAsync_AllFail_DoesNotCallRefresh()
    {
        var failure = new FileOperationFailure("path", "locked.jpg", FileOperationError.IoError);
        using var vm = CreateViewModelWithFakes(out var fakePaneService, out var stubOp);
        stubOp.DeleteItemsResult = new FileOperationSummary(0, 0, new[] { failure });

        var summary = await vm.ExecuteDeleteItemsAsync(new List<PhotoListItem>());

        Assert.Equal(0, summary.SuccessCount);
        Assert.True(summary.HasFailures);
        Assert.Equal(0, fakePaneService.LoadFolderCallCount);
    }

    [Fact]
    public async Task ExecuteDeleteItemsAsync_Success_CallsRefresh()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out var fakePaneService, out var stubOp);
            stubOp.DeleteItemsResult = new FileOperationSummary(1, 0, Array.Empty<FileOperationFailure>());
            await vm.LoadFolderAsync(tempDir).ConfigureAwait(true);
            var before = fakePaneService.LoadFolderCallCount;

            var summary = await vm.ExecuteDeleteItemsAsync(new List<PhotoListItem>());

            Assert.Equal(1, summary.SuccessCount);
            Assert.Equal(before + 1, fakePaneService.LoadFolderCallCount);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    // =========================================================
    // ExecuteMoveToParentAsync
    // =========================================================

    [Fact]
    public async Task ExecuteMoveToParentAsync_NoCurrentFolder_ReturnsEmptySummary()
    {
        using var vm = CreateViewModelWithFakes(out _, out _);

        var summary = await vm.ExecuteMoveToParentAsync();

        Assert.Equal(0, summary.SuccessCount);
        Assert.False(summary.HasFailures);
    }

    // =========================================================
    // HandleExternalFileDropAsync
    // =========================================================

    [Fact]
    public async Task HandleExternalFileDropAsync_NullDirectory_DoesNotLoadFolder()
    {
        using var vm = CreateViewModelWithFakes(out var fakePaneService, out var stubOp);
        stubOp.ParentPath = null;

        await vm.HandleExternalFileDropAsync("some_path_without_parent");

        Assert.Equal(0, fakePaneService.LoadFolderCallCount);
    }

    [Fact]
    public async Task HandleExternalFileDropAsync_ValidDirectory_LoadsFolder()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out var fakePaneService, out var stubOp);
            stubOp.ParentPath = tempDir;

            await vm.HandleExternalFileDropAsync(Path.Combine(tempDir, "photo.jpg"));

            Assert.Equal(1, fakePaneService.LoadFolderCallCount);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    // =========================================================
    // SetClipboard / ExecutePasteAsync
    // =========================================================

    [Fact]
    public void SetClipboard_WithNoCurrentFolder_CanPasteSelectionIsFalse()
    {
        using var vm = CreateViewModelWithFakes(out _, out _);
        var item = CreatePhotoListItem("photo.jpg");

        vm.SetClipboard(new List<PhotoListItem> { item }, ClipboardOperation.Copy);

        Assert.False(vm.CanPasteSelection);
    }

    [Fact]
    public async Task SetClipboard_WithCurrentFolder_CanPasteSelectionIsTrue()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out _, out _);
            await vm.LoadFolderAsync(tempDir);
            var item = CreatePhotoListItem("photo.jpg");

            vm.SetClipboard(new List<PhotoListItem> { item }, ClipboardOperation.Copy);

            Assert.True(vm.CanPasteSelection);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public void SetClipboard_CutOperation_IsCutClipboardIsTrue()
    {
        using var vm = CreateViewModelWithFakes(out _, out _);
        var item = CreatePhotoListItem("photo.jpg");

        vm.SetClipboard(new List<PhotoListItem> { item }, ClipboardOperation.Cut);

        Assert.True(vm.IsCutClipboard);
    }

    [Fact]
    public async Task ExecutePasteAsync_CopyOperation_CallsCopyItemsAndRefreshes()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out var fakePaneService, out var stubOp);
            stubOp.CopyItemsResult = new FileOperationSummary(1, 0, Array.Empty<FileOperationFailure>());
            await vm.LoadFolderAsync(tempDir);
            var before = fakePaneService.LoadFolderCallCount;
            vm.SetClipboard(new List<PhotoListItem> { CreatePhotoListItem("photo.jpg") }, ClipboardOperation.Copy);

            var summary = await vm.ExecutePasteAsync();

            Assert.Equal(1, summary.SuccessCount);
            Assert.Equal(before + 1, fakePaneService.LoadFolderCallCount);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task ExecuteCopyItemsToFolderAsync_WithConflictCallback_ReturnsAsyncSummary()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out var fakePaneService, out var stubOp);
            stubOp.CopyItemsResult = new FileOperationSummary(2, 0, Array.Empty<FileOperationFailure>());
            await vm.LoadFolderAsync(tempDir);
            var before = fakePaneService.LoadFolderCallCount;
            var items = new List<PhotoListItem> { CreatePhotoListItem("a.jpg"), CreatePhotoListItem("b.jpg") };

            var summary = await vm.ExecuteCopyItemsToFolderAsync(
                items, tempDir, (_, _) => Task.FromResult(ConflictResolution.Skip));

            Assert.Equal(2, summary.SuccessCount);
            Assert.Equal(before + 1, fakePaneService.LoadFolderCallCount);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task ExecutePasteAsync_CopyOperation_WithConflictCallback_ReturnsSuccess()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out _, out var stubOp);
            stubOp.CopyItemsResult = new FileOperationSummary(1, 0, Array.Empty<FileOperationFailure>());
            await vm.LoadFolderAsync(tempDir);
            vm.SetClipboard(new List<PhotoListItem> { CreatePhotoListItem("photo.jpg") }, ClipboardOperation.Copy);

            var summary = await vm.ExecutePasteAsync(
                resolveMoveConflictAsync: null,
                resolveCopyConflictAsync: (_, _) => Task.FromResult(ConflictResolution.Skip));

            Assert.Equal(1, summary.SuccessCount);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task ExecutePasteAsync_CutOperation_CallsMoveItemsAndClearsClipboard()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out _, out var stubOp);
            stubOp.MoveItemsResult = new FileOperationSummary(1, 0, Array.Empty<FileOperationFailure>());
            await vm.LoadFolderAsync(tempDir);
            vm.SetClipboard(new List<PhotoListItem> { CreatePhotoListItem("photo.jpg") }, ClipboardOperation.Cut);

            var summary = await vm.ExecutePasteAsync();

            Assert.Equal(1, summary.SuccessCount);
            Assert.False(vm.CanPasteSelection);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task ExecutePasteAsync_NoCurrentFolder_ReturnsEmptySummary()
    {
        using var vm = CreateViewModelWithFakes(out _, out _);
        vm.SetClipboard(new List<PhotoListItem> { CreatePhotoListItem("photo.jpg") }, ClipboardOperation.Copy);

        var summary = await vm.ExecutePasteAsync();

        Assert.Equal(0, summary.SuccessCount);
        Assert.False(summary.HasFailures);
    }

    [Fact]
    public async Task ExecutePasteAsync_CutOperation_AllSuccess_ClearsClipboard()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out _, out var stubOp);
            stubOp.MoveItemsResult = new FileOperationSummary(1, 0, Array.Empty<FileOperationFailure>());
            await vm.LoadFolderAsync(tempDir);
            vm.SetClipboard(new List<PhotoListItem> { CreatePhotoListItem("photo.jpg") }, ClipboardOperation.Cut);

            await vm.ExecutePasteAsync();

            Assert.False(vm.IsCutClipboard);
            Assert.False(vm.CanPasteSelection);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task ExecutePasteAsync_CutOperation_Failure_KeepsClipboard()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            var failure = new FileOperationFailure("path", "photo.jpg", FileOperationError.AlreadyExists);
            using var vm = CreateViewModelWithFakes(out _, out var stubOp);
            stubOp.MoveItemsResult = new FileOperationSummary(0, 0, new[] { failure });
            await vm.LoadFolderAsync(tempDir);
            vm.SetClipboard(new List<PhotoListItem> { CreatePhotoListItem("photo.jpg") }, ClipboardOperation.Cut);

            await vm.ExecutePasteAsync();

            Assert.True(vm.IsCutClipboard);
            Assert.True(vm.CanPasteSelection);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task ExecutePasteAsync_CutOperation_PartialSuccess_KeepsClipboard()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            var failure = new FileOperationFailure("path", "other.jpg", FileOperationError.AlreadyExists);
            using var vm = CreateViewModelWithFakes(out _, out var stubOp);
            stubOp.MoveItemsResult = new FileOperationSummary(1, 0, new[] { failure });
            await vm.LoadFolderAsync(tempDir);
            vm.SetClipboard(new List<PhotoListItem> { CreatePhotoListItem("photo.jpg") }, ClipboardOperation.Cut);

            await vm.ExecutePasteAsync();

            Assert.True(vm.IsCutClipboard);
            Assert.True(vm.CanPasteSelection);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task ExecutePasteAsync_CutOperation_WithSkip_KeepsClipboard()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out _, out var stubOp);
            stubOp.MoveItemsResult = new FileOperationSummary(1, 1, Array.Empty<FileOperationFailure>());
            await vm.LoadFolderAsync(tempDir);
            vm.SetClipboard(new List<PhotoListItem> { CreatePhotoListItem("photo.jpg") }, ClipboardOperation.Cut);

            await vm.ExecutePasteAsync();

            Assert.True(vm.IsCutClipboard);
            Assert.True(vm.CanPasteSelection);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    // =========================================================
    // MVVM 境界是正（#159）: View から VM へ移譲した判定ロジック
    // =========================================================

    [Theory]
    [InlineData(1, true, true)]   // 単一フォルダ → true
    [InlineData(1, false, false)] // 単一ファイル → false
    [InlineData(2, true, false)]  // 複数フォルダ → false
    [InlineData(0, true, false)]  // 選択なし → false
    public void IsSingleFolderSelected_ReturnsExpected(int count, bool isFolder, bool expected)
    {
        using var vm = CreateViewModelWithFakes(out _, out _);
        var items = new List<PhotoListItem>();
        for (var i = 0; i < count; i++)
        {
            items.Add(isFolder ? CreateFolderListItem($"folder{i}") : CreatePhotoListItem($"file{i}.jpg"));
        }

        vm.UpdateSelection(items);

        Assert.Equal(expected, vm.IsSingleFolderSelected);
    }

    [Fact]
    public void BuildDeleteConfirmationMessage_SingleFile_UsesFileKey()
    {
        using var vm = CreateViewModelWithFakes(out _, out _);
        vm.UpdateSelection(new[] { CreatePhotoListItem("photo.jpg") });

        // テストホストではローカライズ未解決のためリソースキーがそのまま返り、分岐選択を検証できる。
        Assert.Equal("Dialog.DeleteConfirm.File", vm.BuildDeleteConfirmationMessage());
    }

    [Fact]
    public void BuildDeleteConfirmationMessage_SingleFolder_UsesFolderKey()
    {
        using var vm = CreateViewModelWithFakes(out _, out _);
        vm.UpdateSelection(new[] { CreateFolderListItem("folder") });

        Assert.Equal("Dialog.DeleteConfirm.Folder", vm.BuildDeleteConfirmationMessage());
    }

    [Fact]
    public void BuildDeleteConfirmationMessage_MultipleItems_UsesMultipleKey()
    {
        using var vm = CreateViewModelWithFakes(out _, out _);
        vm.UpdateSelection(new[] { CreatePhotoListItem("a.jpg"), CreatePhotoListItem("b.jpg") });

        Assert.Equal("Dialog.DeleteConfirm.Multiple", vm.BuildDeleteConfirmationMessage());
    }

    [Fact]
    public async Task CopySelectionToClipboard_WithSelection_SetsCopyClipboard()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out _, out _);
            await vm.LoadFolderAsync(tempDir);
            vm.UpdateSelection(new[] { CreatePhotoListItem("photo.jpg") });

            vm.CopySelectionToClipboard();

            Assert.True(vm.CanPasteSelection);
            Assert.False(vm.IsCutClipboard);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task CutSelectionToClipboard_WithSelection_SetsCutClipboard()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out _, out _);
            await vm.LoadFolderAsync(tempDir);
            vm.UpdateSelection(new[] { CreatePhotoListItem("photo.jpg") });

            vm.CutSelectionToClipboard();

            Assert.True(vm.CanPasteSelection);
            Assert.True(vm.IsCutClipboard);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task CopySelectionToClipboard_WithoutSelection_DoesNotSetClipboard()
    {
        var tempDir = CreateTempTestDirectory();
        try
        {
            using var vm = CreateViewModelWithFakes(out _, out _);
            await vm.LoadFolderAsync(tempDir);
            vm.UpdateSelection(Array.Empty<PhotoListItem>());

            vm.CopySelectionToClipboard();

            Assert.False(vm.CanPasteSelection);
        }
        finally
        {
            CleanupTempDirectory(tempDir);
        }
    }

    [Fact]
    public void ResolveRightTapSelection_CurrentMultiSelectionContainsItem_ReturnsCurrent()
    {
        using var vm = CreateViewModelWithFakes(out _, out _);
        var a = CreatePhotoListItem("a.jpg");
        var b = CreatePhotoListItem("b.jpg");
        vm.UpdateSelection(new[] { a, b });

        var result = vm.ResolveRightTapSelection(a);

        Assert.Equal(new[] { a, b }, result);
    }

    [Fact]
    public void ResolveRightTapSelection_CurrentSingle_PriorMultiContainsItem_ReturnsPrior()
    {
        using var vm = CreateViewModelWithFakes(out _, out _);
        var a = CreatePhotoListItem("a.jpg");
        var b = CreatePhotoListItem("b.jpg");
        var prior = new[] { a, b };
        vm.UpdateSelectionFromList(prior);
        vm.UpdateSelectionFromList(new[] { a });

        var result = vm.ResolveRightTapSelection(a);

        Assert.Equal(prior, result);
    }

    [Fact]
    public void ResolveRightTapSelection_CurrentMultiWithoutItem_PriorMultiWithItem_ReturnsPrior()
    {
        using var vm = CreateViewModelWithFakes(out _, out _);
        var a = CreatePhotoListItem("a.jpg");
        var b = CreatePhotoListItem("b.jpg");
        var c = CreatePhotoListItem("c.jpg");
        var prior = new[] { a, b };
        vm.UpdateSelectionFromList(prior);
        vm.UpdateSelectionFromList(new[] { b, c });

        var result = vm.ResolveRightTapSelection(a);

        Assert.Equal(prior, result);
    }

    [Fact]
    public void ResolveRightTapSelection_NeitherContainsItem_ReturnsItemOnly()
    {
        using var vm = CreateViewModelWithFakes(out _, out _);
        var a = CreatePhotoListItem("a.jpg");
        var other = CreatePhotoListItem("other.jpg");
        vm.UpdateSelection(new[] { other });

        var result = vm.ResolveRightTapSelection(a);

        Assert.Single(result);
        Assert.Same(a, result[0]);
    }

    // =========================================================
    // Execute* 系テスト用ヘルパー
    // =========================================================

    private static FileBrowserPaneViewModel CreateViewModelWithFakes(
        out FakeFileBrowserPaneService fakePaneService,
        out StubFileOperationService stubOp)
    {
        fakePaneService = new FakeFileBrowserPaneService();
        stubOp = new StubFileOperationService();
        return new FileBrowserPaneViewModel(
            fakePaneService,
            new WorkspaceState(),
            null,
            null,
            stubOp,
            folderWatcherService: NoOpFolderWatcherService.Shared);
    }

    private sealed class FakeFileBrowserPaneService : IFileBrowserPaneService
    {
        public int LoadFolderCallCount { get; private set; }
        public List<PhotoListItem> LoadResult { get; set; } = [];

        public Task<List<PhotoListItem>> LoadFolderAsync(string folderPath, bool showImagesOnly, string? searchText)
        {
            LoadFolderCallCount++;
            return Task.FromResult(LoadResult.ToList());
        }

        public ObservableCollection<BreadcrumbSegment> GetBreadcrumbs(string folderPath) => [];
        public List<PhotoListItem> ApplySort(IEnumerable<PhotoListItem> items, FileSortColumn column, SortDirection direction) => [.. items];
        public PhotoListItem? FindItemByFilePath(IEnumerable<PhotoListItem> items, string filePath) => null;
        public IReadOnlyList<PhotoListItem> ResolveItemsByFilePaths(IEnumerable<PhotoListItem> items, IReadOnlyList<string> filePaths) => Array.Empty<PhotoListItem>();
        public IReadOnlyList<PhotoListItem> FindReloadedItems(IEnumerable<PhotoListItem> reloadedItems, IReadOnlyList<PhotoListItem> previousItems) => Array.Empty<PhotoListItem>();
        public string? NavigateBack(string currentPath) => null;
        public string? NavigateForward(string currentPath) => null;
        public void PushToBackStack(string path) { }
        public void PushToForwardStack(string path) { }
        public void ClearForwardStack() { }
        public bool CanNavigateBack => false;
        public bool CanNavigateForward => false;
    }

    /// <summary>最初の LoadFolderAsync 呼び出しだけ gate を待つ pane service。並行実行の競合再現用。</summary>
    private sealed class GatedFileBrowserPaneService : IFileBrowserPaneService
    {
        private int _loadFolderCallCount;

        public TaskCompletionSource FirstLoadGate { get; } = new();
        public List<PhotoListItem> SecondLoadResult { get; set; } = [];
        public Exception? Failure { get; set; }

        public async Task<List<PhotoListItem>> LoadFolderAsync(string folderPath, bool showImagesOnly, string? searchText)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            if (Interlocked.Increment(ref _loadFolderCallCount) == 1)
            {
                await FirstLoadGate.Task.ConfigureAwait(false);
                return [];
            }

            return SecondLoadResult;
        }

        public ObservableCollection<BreadcrumbSegment> GetBreadcrumbs(string folderPath) => [];
        public List<PhotoListItem> ApplySort(IEnumerable<PhotoListItem> items, FileSortColumn column, SortDirection direction) => [.. items];
        public PhotoListItem? FindItemByFilePath(IEnumerable<PhotoListItem> items, string filePath) => null;
        public IReadOnlyList<PhotoListItem> ResolveItemsByFilePaths(IEnumerable<PhotoListItem> items, IReadOnlyList<string> filePaths) => Array.Empty<PhotoListItem>();
        public IReadOnlyList<PhotoListItem> FindReloadedItems(IEnumerable<PhotoListItem> reloadedItems, IReadOnlyList<PhotoListItem> previousItems) => Array.Empty<PhotoListItem>();
        public string? NavigateBack(string currentPath) => null;
        public string? NavigateForward(string currentPath) => null;
        public void PushToBackStack(string path) { }
        public void PushToForwardStack(string path) { }
        public void ClearForwardStack() { }
        public bool CanNavigateBack => false;
        public bool CanNavigateForward => false;
    }

    private sealed class StubFileOperationService : IFileOperationService
    {
        public FileOperationResult CreateFolderResult { get; set; } = FileOperationResult.Success("result");
        public FileOperationResult RenameItemResult { get; set; } = FileOperationResult.Success("result");
        public FileOperationSummary MoveItemsResult { get; set; } = new(1, 0, Array.Empty<FileOperationFailure>());
        public FileOperationSummary CopyItemsResult { get; set; } = new(1, 0, Array.Empty<FileOperationFailure>());
        public FileOperationSummary DeleteItemsResult { get; set; } = new(1, 0, Array.Empty<FileOperationFailure>());
        public string? ParentPath { get; set; } = Path.GetTempPath();
        public bool RenameItemWasCalled { get; private set; }

        public bool ContainsInvalidFileNameChars(string name) => name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0;

        public string NormalizeName(PhotoListItem item, string newName)
        {
            var trimmed = newName.Trim();
            if (item.IsFolder)
            {
                return trimmed;
            }

            var originalExt = Path.GetExtension(item.FileName);
            if (string.IsNullOrEmpty(originalExt))
            {
                return trimmed;
            }

            var newExt = Path.GetExtension(trimmed);
            return string.IsNullOrEmpty(newExt) ? $"{trimmed}{originalExt}" : trimmed;
        }

        public bool IsDescendantPath(string root, string candidate) => false;
        public bool IsSamePath(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        public string? GetParentPath(string path) => ParentPath;
        public bool ItemExistsAtPath(string path) => false;
        public bool FolderExistsAtPath(string path) => Directory.Exists(path);
        public bool IsJpegFile(string filePath)
        {
            var ext = Path.GetExtension(filePath);
            return string.Equals(ext, ".jpg", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".jpeg", StringComparison.OrdinalIgnoreCase);
        }
        public FileOperationResult CreateFolder(string parentFolder, string folderName) => CreateFolderResult;

        public FileOperationResult RenameItem(PhotoListItem item, string normalizedName)
        {
            RenameItemWasCalled = true;
            return RenameItemResult;
        }

        public FileOperationSummary MoveItems(IReadOnlyList<PhotoListItem> items, string destinationFolder) => MoveItemsResult;
        public Task<FileOperationSummary> MoveItemsAsync(
            IReadOnlyList<PhotoListItem> items,
            string destinationFolder,
            Func<string, bool, Task<ConflictResolution>> resolveConflictAsync,
            IProgress<int>? progress = null,
            CancellationToken cancellationToken = default) => Task.FromResult(MoveItemsResult);
        public FileOperationSummary CopyItems(IReadOnlyList<PhotoListItem> items, string destinationFolder) => CopyItemsResult;
        public Task<FileOperationSummary> CopyItemsAsync(
            IReadOnlyList<PhotoListItem> items,
            string destinationFolder,
            Func<string, bool, Task<ConflictResolution>> resolveConflictAsync,
            IProgress<int>? progress = null,
            CancellationToken cancellationToken = default) => Task.FromResult(CopyItemsResult);
        public Task<FileOperationSummary> DeleteItemsAsync(IReadOnlyList<PhotoListItem> items) => Task.FromResult(DeleteItemsResult);
    }

    private static PhotoListItem CreatePhotoListItem(string fileName)
    {
        var photoItem = new PhotoItem(
            filePath: $"/test/{fileName}",
            sizeBytes: 1000,
            modifiedAt: DateTimeOffset.UtcNow,
            isFolder: false,
            thumbnailPath: null,
            pixelWidth: 100,
            pixelHeight: 100);

        return new PhotoListItem(photoItem, thumbnail: null, toolTipText: null, thumbnailKey: null);
    }

    private static PhotoListItem CreateFolderListItem(string folderName)
    {
        var photoItem = new PhotoItem(
            filePath: $"/test/{folderName}",
            sizeBytes: 0,
            modifiedAt: DateTimeOffset.UtcNow,
            isFolder: true,
            thumbnailPath: null,
            pixelWidth: null,
            pixelHeight: null);

        return new PhotoListItem(photoItem, thumbnail: null, toolTipText: null, thumbnailKey: null);
    }
}
