using System;
using System.Linq;
using System.Threading.Tasks;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.ViewModels;

namespace PhotoGeoExplorer.Panes.FileBrowser;

/// <summary>
/// ファイル一覧の操作を、利用者への確認、ViewModel での実行、失敗の通知の順に進める。
/// ボタン、メニュー、キー操作のどこから始めても同じ手順になる。
/// </summary>
internal sealed class FileBrowserActions
{
    private readonly Func<FileBrowserPaneViewModel?> _viewModelAccessor;
    private readonly IFileBrowserDialogs _dialogs;

    public FileBrowserActions(Func<FileBrowserPaneViewModel?> viewModelAccessor, IFileBrowserDialogs dialogs)
    {
        _viewModelAccessor = viewModelAccessor ?? throw new ArgumentNullException(nameof(viewModelAccessor));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
    }

    private FileBrowserPaneViewModel? ViewModel => _viewModelAccessor();

    // ダイアログを開いている間にウィンドウが閉じられると、ViewModel は画面から外されて破棄される。
    // その後に結果が返っても、ファイルを操作しない
    private bool IsCurrent(FileBrowserPaneViewModel viewModel) => ReferenceEquals(ViewModel, viewModel);

    public async Task OpenFolderAsync()
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        var folder = await PickFolderAsync(viewModel, FileBrowserDialogs.OpenFolderPickerSettingsIdentifier).ConfigureAwait(true);
        if (folder is not null)
        {
            await viewModel.LoadFolderAsync(folder).ConfigureAwait(true);
        }
    }

    public async Task CreateFolderAsync()
    {
        if (ViewModel is not { CanCreateFolder: true } viewModel)
        {
            return;
        }

        var folderName = await _dialogs.ShowTextInputAsync(
            LocalizationService.GetString("Dialog.NewFolder.Title"),
            LocalizationService.GetString("Dialog.NewFolder.Primary"),
            LocalizationService.GetString("Dialog.NewFolder.DefaultName"),
            LocalizationService.GetString("Dialog.NewFolder.Placeholder")).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(folderName) || !IsCurrent(viewModel))
        {
            return;
        }

        var result = await viewModel.ExecuteCreateFolderAsync(folderName).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            await _dialogs.ShowFileOperationErrorAsync(result.Error, "Dialog.CreateFolderFailed.Title").ConfigureAwait(true);
        }
    }

    public async Task RenameSelectionAsync()
    {
        if (ViewModel is not { SelectedItems: [var item] } viewModel)
        {
            return;
        }

        var newName = await _dialogs.ShowTextInputAsync(
            LocalizationService.GetString("Dialog.Rename.Title"),
            LocalizationService.GetString("Dialog.Rename.Primary"),
            item.FileName,
            LocalizationService.GetString("Dialog.Rename.Placeholder")).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(newName) || !IsCurrent(viewModel))
        {
            return;
        }

        var result = await viewModel.ExecuteRenameAsync(item, newName).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            await _dialogs.ShowFileOperationErrorAsync(result.Error, "Dialog.RenameFailed.Title").ConfigureAwait(true);
        }
    }

    /// <summary>
    /// 選んだフォルダーへ移動する。フォルダーを 1 つだけ選んでいるときは、移動せずにそのフォルダーを開く
    /// </summary>
    public async Task MoveSelectionAsync()
    {
        if (ViewModel is not { SelectedItems.Count: > 0 } viewModel)
        {
            return;
        }

        if (viewModel.IsSingleFolderSelected)
        {
            await viewModel.LoadFolderAsync(viewModel.SelectedItems[0].FilePath).ConfigureAwait(true);
            return;
        }

        var destination = await PickFolderAsync(viewModel, FileBrowserDialogs.MoveFolderPickerSettingsIdentifier).ConfigureAwait(true);
        if (destination is null)
        {
            return;
        }

        var summary = await viewModel.ExecuteMoveItemsToFolderAsync(
            viewModel.SelectedItems, destination, _dialogs.ShowMoveConflictAsync).ConfigureAwait(true);
        await ReportMoveFailuresAsync(summary).ConfigureAwait(true);
    }

    public async Task MoveSelectionToParentAsync()
    {
        if (ViewModel is not { SelectedItems.Count: > 0 } viewModel)
        {
            return;
        }

        await ReportMoveFailuresAsync(await viewModel.ExecuteMoveToParentAsync().ConfigureAwait(true)).ConfigureAwait(true);
    }

    public async Task CopySelectionAsync()
    {
        if (ViewModel is not { SelectedItems.Count: > 0 } viewModel)
        {
            return;
        }

        var destination = await PickFolderAsync(viewModel, FileBrowserDialogs.CopyFolderPickerSettingsIdentifier).ConfigureAwait(true);
        if (destination is null)
        {
            return;
        }

        var summary = await viewModel.ExecuteCopyItemsToFolderAsync(viewModel.SelectedItems, destination).ConfigureAwait(true);
        await ReportCopyFailuresAsync(summary).ConfigureAwait(true);
    }

    public async Task PasteAsync()
    {
        if (ViewModel is not { CanPasteSelection: true } viewModel)
        {
            return;
        }

        if (viewModel.IsCutClipboard)
        {
            var moved = await viewModel.ExecutePasteAsync(resolveMoveConflictAsync: _dialogs.ShowMoveConflictAsync).ConfigureAwait(true);
            await ReportMoveFailuresAsync(moved).ConfigureAwait(true);
            return;
        }

        var copied = await viewModel.ExecutePasteAsync(resolveCopyConflictAsync: _dialogs.ShowCopyConflictAsync).ConfigureAwait(true);
        await ReportCopyFailuresAsync(copied).ConfigureAwait(true);
    }

    public async Task DeleteSelectionAsync()
    {
        if (ViewModel is not { SelectedItems.Count: > 0 } viewModel)
        {
            return;
        }

        var confirmed = await _dialogs.ShowConfirmationAsync(
            LocalizationService.GetString("Dialog.DeleteConfirm.Title"),
            viewModel.BuildDeleteConfirmationMessage(),
            LocalizationService.GetString("Common.Delete")).ConfigureAwait(true);
        if (!confirmed || !IsCurrent(viewModel))
        {
            return;
        }

        var summary = await viewModel.ExecuteDeleteItemsAsync(viewModel.SelectedItems.ToList()).ConfigureAwait(true);
        if (summary.HasReportableFailures)
        {
            await _dialogs.ShowDeleteOperationErrorAsync(summary).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// 一覧に項目が無いときなどの案内に付くボタンの操作
    /// </summary>
    public Task PerformStatusActionAsync(StatusAction action)
    {
        switch (action)
        {
            case StatusAction.OpenFolder:
                return OpenFolderAsync();
            case StatusAction.GoHome:
                return ViewModel?.OpenHomeAsync() ?? Task.CompletedTask;
            case StatusAction.ResetFilters:
                // フォルダーの再読み込みまで ResetFilters が行う。ここで RefreshAsync を重ねると、読み込みが並行する（#164 と同根）
                ViewModel?.ResetFilters();
                return Task.CompletedTask;
            default:
                return Task.CompletedTask;
        }
    }

    /// <summary>
    /// キー操作のうち、項目に対するものを行う。選択を変える操作は一覧の側で行う
    /// </summary>
    public Task PerformKeyCommandAsync(FileListKeyCommand command)
    {
        switch (command)
        {
            case FileListKeyCommand.Copy:
                ViewModel?.CopySelectionToClipboard();
                return Task.CompletedTask;
            case FileListKeyCommand.Cut:
                ViewModel?.CutSelectionToClipboard();
                return Task.CompletedTask;
            case FileListKeyCommand.Paste:
                return PasteAsync();
            case FileListKeyCommand.Delete:
                return DeleteSelectionAsync();
            case FileListKeyCommand.Rename:
                return RenameSelectionAsync();
            default:
                return Task.CompletedTask;
        }
    }

    private async Task<string?> PickFolderAsync(FileBrowserPaneViewModel viewModel, string settingsIdentifier)
    {
        var folder = await _dialogs.PickFolderAsync(settingsIdentifier, viewModel.GetFolderPickerStartFolder(settingsIdentifier)).ConfigureAwait(true);
        if (folder is null || !IsCurrent(viewModel))
        {
            return null;
        }

        viewModel.RecordFolderPickerSelection(settingsIdentifier, folder);
        return folder;
    }

    private Task ReportMoveFailuresAsync(FileOperationSummary summary)
        => summary.HasReportableFailures ? _dialogs.ShowMoveOperationErrorAsync(summary) : Task.CompletedTask;

    private Task ReportCopyFailuresAsync(FileOperationSummary summary)
        => summary.HasReportableFailures ? _dialogs.ShowCopyOperationErrorAsync(summary) : Task.CompletedTask;
}
