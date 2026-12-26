using PhotoGeoExplorer.Panes.FileBrowser;
using Windows.System;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class FileListKeyCommandsTests
{
    [Theory]
    [InlineData(VirtualKey.A, true, nameof(FileListKeyCommand.SelectAll))]
    [InlineData(VirtualKey.C, true, nameof(FileListKeyCommand.Copy))]
    [InlineData(VirtualKey.X, true, nameof(FileListKeyCommand.Cut))]
    [InlineData(VirtualKey.V, true, nameof(FileListKeyCommand.Paste))]
    [InlineData(VirtualKey.A, false, nameof(FileListKeyCommand.None))]
    [InlineData(VirtualKey.C, false, nameof(FileListKeyCommand.None))]
    [InlineData(VirtualKey.X, false, nameof(FileListKeyCommand.None))]
    [InlineData(VirtualKey.V, false, nameof(FileListKeyCommand.None))]
    [InlineData(VirtualKey.Delete, false, nameof(FileListKeyCommand.Delete))]
    [InlineData(VirtualKey.F2, false, nameof(FileListKeyCommand.Rename))]
    [InlineData(VirtualKey.Escape, false, nameof(FileListKeyCommand.ClearSelection))]
    [InlineData(VirtualKey.Enter, false, nameof(FileListKeyCommand.None))]
    public void KeyIsResolvedToTheCommand(VirtualKey key, bool isControlDown, string expected)
        => Assert.Equal(expected, FileListKeyCommands.Resolve(key, isControlDown, canModifySelection: true, canRenameSelection: true).ToString());

    [Theory]
    [InlineData(false, false, nameof(FileListKeyCommand.None), nameof(FileListKeyCommand.None))]
    [InlineData(true, false, nameof(FileListKeyCommand.Delete), nameof(FileListKeyCommand.None))]
    [InlineData(true, true, nameof(FileListKeyCommand.Delete), nameof(FileListKeyCommand.Rename))]
    public void KeysThatChangeItemsNeedASuitableSelection(bool canModify, bool canRename, string delete, string rename)
    {
        Assert.Equal(delete, FileListKeyCommands.Resolve(VirtualKey.Delete, isControlDown: false, canModify, canRename).ToString());
        Assert.Equal(rename, FileListKeyCommands.Resolve(VirtualKey.F2, isControlDown: false, canModify, canRename).ToString());
    }
}
