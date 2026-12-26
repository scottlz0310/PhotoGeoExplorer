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
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class FileBrowserActionsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pge-actions-").FullName;
    private readonly string _source;
    private readonly string _target;
    private readonly FakeDialogs _dialogs = new();
    private readonly FileBrowserPaneViewModel _viewModel;
    private readonly FileBrowserActions _actions;
    private bool _isPaneClosed;
    private string _home = string.Empty;

    public FileBrowserActionsTests()
    {
        _source = Directory.CreateDirectory(Path.Combine(_root, "source")).FullName;
        _target = Directory.CreateDirectory(Path.Combine(_root, "target")).FullName;
        _viewModel = new FileBrowserPaneViewModel(new FileBrowserPaneService(), new WorkspaceState(), folderWatcherService: NoOpFolderWatcherService.Shared, getHomeFolderPath: () => _home);
        _actions = new FileBrowserActions(() => _isPaneClosed ? null : _viewModel, _dialogs);
    }

    public void Dispose()
    {
        _viewModel.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task PickedFolderIsOpenedAndRemembered()
    {
        await _viewModel.LoadFolderAsync(_source);
        _dialogs.PickedFolder = _target;

        await _actions.OpenFolderAsync();

        Assert.Equal(_target, _viewModel.CurrentFolderPath);
        Assert.Equal([(FileBrowserDialogs.OpenFolderPickerSettingsIdentifier, _source)], _dialogs.Pickers);

        await _viewModel.LoadFolderAsync(_source);
        await _actions.OpenFolderAsync();

        Assert.Equal((FileBrowserDialogs.OpenFolderPickerSettingsIdentifier, _target), _dialogs.Pickers[^1]);
    }

    [Fact]
    public async Task CancellingTheFolderPickerKeepsEverything()
    {
        await _viewModel.LoadFolderAsync(_source);
        var file = CreateFile("a.jpg");
        _viewModel.UpdateSelection([file]);

        await _actions.OpenFolderAsync();
        await _actions.MoveSelectionAsync();
        await _actions.CopySelectionAsync();

        Assert.Equal(3, _dialogs.Pickers.Count);
        Assert.Equal(_source, _viewModel.CurrentFolderPath);
        Assert.True(File.Exists(file.FilePath));
        Assert.Empty(_dialogs.Shown);
    }

    [Theory]
    [InlineData("新しい", true, new[] { "text" })]
    [InlineData(null, false, new[] { "text" })]
    [InlineData("a?b", false, new[] { "text", "error Dialog.CreateFolderFailed.Title" })]
    public async Task FolderIsCreatedWithTheEnteredName(string? name, bool created, string[] shown)
    {
        await _viewModel.LoadFolderAsync(_source);
        _dialogs.EnteredText = name;

        await _actions.CreateFolderAsync();

        Assert.Equal(created, Directory.GetDirectories(_source).Length == 1);
        Assert.Equal(shown, _dialogs.Shown);
    }

    [Theory]
    [InlineData("後", "後", new[] { "text" })]
    [InlineData(null, "前", new[] { "text" })]
    [InlineData("a?b", "前", new[] { "text", "error Dialog.RenameFailed.Title" })]
    public async Task SelectedItemIsRenamedToTheEnteredName(string? name, string expected, string[] shown)
    {
        var folder = CreateFolder("前");
        await _viewModel.LoadFolderAsync(_source);
        _viewModel.UpdateSelection([folder]);
        _dialogs.EnteredText = name;

        await _actions.RenameSelectionAsync();

        Assert.Equal([expected], Directory.GetDirectories(_source).Select(path => Path.GetFileName(path)));
        Assert.Equal("前", _dialogs.DefaultText);
        Assert.Equal(shown, _dialogs.Shown);
    }

    [Fact]
    public async Task RenameNeedsExactlyOneItem()
    {
        _viewModel.UpdateSelection([CreateFile("a.jpg"), CreateFile("b.jpg")]);

        await _actions.RenameSelectionAsync();

        Assert.Empty(_dialogs.Shown);
    }

    [Theory]
    [InlineData(false, false, FileBrowserDialogs.MoveFolderPickerSettingsIdentifier)]
    [InlineData(true, true, FileBrowserDialogs.CopyFolderPickerSettingsIdentifier)]
    public async Task SelectionIsTransferredToThePickedFolder(bool copy, bool remains, string picker)
    {
        var file = CreateFile("a.jpg");
        _viewModel.UpdateSelection([file]);
        _dialogs.PickedFolder = _target;

        await TransferSelectionAsync(copy);

        Assert.Equal(["a.jpg"], FileNames(_target));
        Assert.Equal(remains, File.Exists(file.FilePath));
        Assert.Equal(picker, Assert.Single(_dialogs.Pickers).Identifier);
        Assert.Empty(_dialogs.Shown);
    }

    [Theory]
    [InlineData(false, "move-error")]
    [InlineData(true, "copy-error")]
    public async Task FailedTransferIsReportedWithTheDialogOfTheOperation(bool copy, string dialog)
    {
        _viewModel.UpdateSelection([CreateMissingFile("a.jpg")]);
        _dialogs.PickedFolder = _target;

        await TransferSelectionAsync(copy);

        Assert.Equal([dialog], _dialogs.Shown);
    }

    [Fact]
    public async Task MovingASingleFolderOpensIt()
    {
        var folder = CreateFolder("inner");
        _viewModel.UpdateSelection([folder]);

        await _actions.MoveSelectionAsync();

        Assert.Equal(folder.FilePath, _viewModel.CurrentFolderPath);
        Assert.Empty(_dialogs.Pickers);
    }

    [Theory]
    [InlineData(true, new string[0])]
    [InlineData(false, new[] { "move-error" })]
    public async Task SelectionIsMovedToTheParentFolder(bool exists, string[] shown)
    {
        await _viewModel.LoadFolderAsync(_source);
        _viewModel.UpdateSelection([exists ? CreateFile("a.jpg") : CreateMissingFile("a.jpg")]);

        await _actions.MoveSelectionToParentAsync();

        Assert.Equal(exists, File.Exists(Path.Combine(_root, "a.jpg")));
        Assert.Equal(shown, _dialogs.Shown);
    }

    [Theory]
    [InlineData(false, false, false, new string[0])]
    [InlineData(true, false, false, new string[0])]
    [InlineData(false, true, false, new[] { "copy-conflict" })]
    [InlineData(true, true, false, new[] { "move-conflict" })]
    [InlineData(false, false, true, new[] { "copy-error" })]
    [InlineData(true, false, true, new[] { "move-error" })]
    public async Task PasteUsesTheDialogsOfTheClipboardOperation(bool cut, bool conflict, bool missing, string[] shown)
    {
        await _viewModel.LoadFolderAsync(_target);
        _viewModel.UpdateSelection([missing ? CreateMissingFile("a.jpg") : CreateFile("a.jpg")]);
        if (cut)
        {
            _viewModel.CutSelectionToClipboard();
        }
        else
        {
            _viewModel.CopySelectionToClipboard();
        }

        if (conflict)
        {
            await File.WriteAllTextAsync(Path.Combine(_target, "a.jpg"), "existing");
        }

        await _actions.PasteAsync();

        Assert.Equal(missing ? [] : ["a.jpg"], FileNames(_target));
        Assert.Equal(!missing && (!cut || conflict), File.Exists(Path.Combine(_source, "a.jpg")));
        Assert.Equal(shown, _dialogs.Shown);
    }

    // 成功する削除はごみ箱にファイルを残すので、実行されたことは失敗の通知で確かめる
    [Theory]
    [InlineData(true, new[] { "confirm", "delete-error" })]
    [InlineData(false, new[] { "confirm" })]
    public async Task SelectionIsDeletedOnlyAfterConfirmation(bool confirmed, string[] shown)
    {
        _viewModel.UpdateSelection([CreateMissingFile("a.jpg")]);
        _dialogs.Confirms = confirmed;

        await _actions.DeleteSelectionAsync();

        Assert.Equal(_viewModel.BuildDeleteConfirmationMessage(), _dialogs.ConfirmationMessage);
        Assert.Equal(shown, _dialogs.Shown);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NothingIsAskedWithoutATarget(bool hasViewModel)
    {
        var actions = new FileBrowserActions(() => hasViewModel ? _viewModel : null, _dialogs);

        await actions.CreateFolderAsync();
        await actions.RenameSelectionAsync();
        await actions.MoveSelectionAsync();
        await actions.MoveSelectionToParentAsync();
        await actions.CopySelectionAsync();
        await actions.PasteAsync();
        await actions.DeleteSelectionAsync();
        await actions.PerformKeyCommandAsync(FileListKeyCommand.Copy);
        await actions.PerformKeyCommandAsync(FileListKeyCommand.Cut);
        if (!hasViewModel)
        {
            await actions.OpenFolderAsync();
        }

        Assert.Empty(_dialogs.Shown);
        Assert.Empty(_dialogs.Pickers);
    }

    [Theory]
    [InlineData("open")]
    [InlineData("create")]
    [InlineData("rename")]
    [InlineData("move")]
    [InlineData("copy")]
    [InlineData("delete")]
    public async Task NothingIsChangedWhenThePaneIsClosedDuringTheDialog(string operation)
    {
        await _viewModel.LoadFolderAsync(_source);
        var file = operation == "delete" ? CreateMissingFile("a.jpg") : CreateFile("a.jpg");
        _viewModel.UpdateSelection([file]);
        _dialogs.PickedFolder = _target;
        _dialogs.EnteredText = "b";
        _dialogs.Confirms = true;
        _dialogs.Answering = () => _isPaneClosed = true;

        await (operation switch
        {
            "open" => _actions.OpenFolderAsync(),
            "create" => _actions.CreateFolderAsync(),
            "rename" => _actions.RenameSelectionAsync(),
            "move" => _actions.MoveSelectionAsync(),
            "copy" => _actions.CopySelectionAsync(),
            _ => _actions.DeleteSelectionAsync()
        }).ConfigureAwait(true);

        Assert.True(_isPaneClosed);
        Assert.Equal(_source, _viewModel.CurrentFolderPath);
        Assert.Equal(operation == "delete" ? [] : ["a.jpg"], FileNames(_source));
        Assert.Empty(Directory.GetDirectories(_source));
        Assert.Empty(FileNames(_target));
        Assert.DoesNotContain("delete-error", _dialogs.Shown);
    }

    [Fact]
    public async Task StatusActionOpensThePickedFolder()
    {
        _dialogs.PickedFolder = _target;

        await _actions.PerformStatusActionAsync(StatusAction.OpenFolder);

        Assert.Equal(_target, _viewModel.CurrentFolderPath);
    }

    [Fact]
    public async Task StatusActionGoesToTheHomeFolder()
    {
        await _viewModel.LoadFolderAsync(_source);
        _home = _target;

        await _actions.PerformStatusActionAsync(StatusAction.GoHome);

        Assert.Equal(_target, _viewModel.CurrentFolderPath);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnavailableHomeFolderIsReportedAndTheFolderIsKept(bool hasPath)
    {
        await _viewModel.LoadFolderAsync(_source);
        _home = hasPath ? Path.Combine(_root, "missing") : string.Empty;

        await _actions.PerformStatusActionAsync(StatusAction.GoHome);

        Assert.Equal(_source, _viewModel.CurrentFolderPath);
        Assert.Equal(LocalizationService.GetString("Message.PicturesFolderNotFound"), _viewModel.Status.StatusDetail);
    }

    [Theory]
    [InlineData(nameof(StatusAction.OpenFolder))]
    [InlineData(nameof(StatusAction.GoHome))]
    [InlineData(nameof(StatusAction.ResetFilters))]
    public async Task StatusActionDoesNothingAfterThePaneIsClosed(string action)
    {
        await _viewModel.LoadFolderAsync(_source);
        _viewModel.SearchText = "tokyo";
        _home = _target;
        _dialogs.PickedFolder = _target;
        _isPaneClosed = true;

        await _actions.PerformStatusActionAsync(Enum.Parse<StatusAction>(action));

        Assert.Equal(_source, _viewModel.CurrentFolderPath);
        Assert.Equal("tokyo", _viewModel.SearchText);
        Assert.Empty(_dialogs.Pickers);
    }

    [Theory]
    [InlineData(nameof(StatusAction.ResetFilters), null)]
    [InlineData(nameof(StatusAction.None), "tokyo")]
    public async Task StatusActionResetsTheFiltersOnlyWhenAsked(string action, string? searchText)
    {
        _viewModel.SearchText = "tokyo";

        await _actions.PerformStatusActionAsync(Enum.Parse<StatusAction>(action));

        Assert.Equal(searchText, _viewModel.SearchText);
        Assert.Empty(_dialogs.Pickers);
    }

    [Theory]
    [InlineData(nameof(FileListKeyCommand.Copy), true)]
    [InlineData(nameof(FileListKeyCommand.Cut), false)]
    public async Task KeyCommandsCopyOrCutTheSelectionAndPasteIt(string command, bool remains)
    {
        await _viewModel.LoadFolderAsync(_target);
        var file = CreateFile("a.jpg");
        _viewModel.UpdateSelection([file]);

        await _actions.PerformKeyCommandAsync(Enum.Parse<FileListKeyCommand>(command));
        await _actions.PerformKeyCommandAsync(FileListKeyCommand.Paste);

        Assert.Equal(["a.jpg"], FileNames(_target));
        Assert.Equal(remains, File.Exists(file.FilePath));
    }

    [Theory]
    [InlineData(nameof(FileListKeyCommand.Delete), new[] { "confirm" })]
    [InlineData(nameof(FileListKeyCommand.Rename), new[] { "text" })]
    [InlineData(nameof(FileListKeyCommand.SelectAll), new string[0])]
    [InlineData(nameof(FileListKeyCommand.ClearSelection), new string[0])]
    public async Task KeyCommandsAskBeforeChangingTheSelectedItem(string command, string[] shown)
    {
        _viewModel.UpdateSelection([CreateFile("a.jpg")]);

        await _actions.PerformKeyCommandAsync(Enum.Parse<FileListKeyCommand>(command));

        Assert.Equal(shown, _dialogs.Shown);
        Assert.Equal(["a.jpg"], FileNames(_source));
    }

    private Task TransferSelectionAsync(bool copy) => copy ? _actions.CopySelectionAsync() : _actions.MoveSelectionAsync();

    private PhotoListItem CreateFile(string name)
    {
        var path = Path.Combine(_source, name);
        File.WriteAllText(path, name);
        return CreateItem(path, isFolder: false);
    }

    private PhotoListItem CreateMissingFile(string name) => CreateItem(Path.Combine(_source, name), isFolder: false);

    private PhotoListItem CreateFolder(string name)
        => CreateItem(Directory.CreateDirectory(Path.Combine(_source, name)).FullName, isFolder: true);

    private static PhotoListItem CreateItem(string path, bool isFolder)
        => new(
            new PhotoItem(path, sizeBytes: 1, DateTimeOffset.UtcNow, isFolder, thumbnailPath: null, pixelWidth: null, pixelHeight: null),
            thumbnail: null,
            toolTipText: null,
            thumbnailKey: null);

    private static string[] FileNames(string folder)
        => [.. Directory.GetFiles(folder).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)];

    private sealed class FakeDialogs : IFileBrowserDialogs
    {
        public List<string> Shown { get; } = [];

        public List<(string Identifier, string? StartFolder)> Pickers { get; } = [];

        public string? PickedFolder { get; set; }

        public string? EnteredText { get; set; }

        public string? DefaultText { get; private set; }

        public bool Confirms { get; set; }

        public Action? Answering { get; set; }

        public string? ConfirmationMessage { get; private set; }

        public Task<string?> PickFolderAsync(string settingsIdentifier, string? suggestedStartFolder)
        {
            Pickers.Add((settingsIdentifier, suggestedStartFolder));
            Answering?.Invoke();
            return Task.FromResult(PickedFolder);
        }

        public Task<string?> ShowTextInputAsync(string title, string primaryButtonText, string? defaultText, string placeholderText)
        {
            Shown.Add("text");
            DefaultText = defaultText;
            Answering?.Invoke();
            return Task.FromResult(EnteredText);
        }

        public Task<bool> ShowConfirmationAsync(string title, string message, string primaryButtonText)
        {
            Shown.Add("confirm");
            ConfirmationMessage = message;
            Answering?.Invoke();
            return Task.FromResult(Confirms);
        }

        public Task<ConflictResolution> ShowMoveConflictAsync(string fileName, bool isFolder) => ResolveConflict("move-conflict");

        public Task<ConflictResolution> ShowCopyConflictAsync(string fileName, bool isFolder) => ResolveConflict("copy-conflict");

        public Task ShowFileOperationErrorAsync(FileOperationError error, string defaultTitleKey) => Record($"error {defaultTitleKey}");

        public Task ShowMoveOperationErrorAsync(FileOperationSummary summary) => Record("move-error");

        public Task ShowCopyOperationErrorAsync(FileOperationSummary summary) => Record("copy-error");

        public Task ShowDeleteOperationErrorAsync(FileOperationSummary summary) => Record("delete-error");

        private Task<ConflictResolution> ResolveConflict(string dialog)
        {
            Shown.Add(dialog);
            return Task.FromResult(ConflictResolution.Cancel);
        }

        private Task Record(string dialog)
        {
            Shown.Add(dialog);
            return Task.CompletedTask;
        }
    }
}
