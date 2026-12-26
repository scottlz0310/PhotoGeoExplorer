using Windows.System;

namespace PhotoGeoExplorer.Panes.FileBrowser;

/// <summary>
/// ファイル一覧でキーを押したときの操作
/// </summary>
internal enum FileListKeyCommand
{
    None,
    SelectAll,
    ClearSelection,
    Copy,
    Cut,
    Paste,
    Delete,
    Rename
}

internal static class FileListKeyCommands
{
    /// <returns>キーに割り当てた操作。割り当てが無いか、今の選択ではできないなら <see cref="FileListKeyCommand.None"/></returns>
    public static FileListKeyCommand Resolve(VirtualKey key, bool isControlDown, bool canModifySelection, bool canRenameSelection)
    {
        return key switch
        {
            VirtualKey.A when isControlDown => FileListKeyCommand.SelectAll,
            VirtualKey.C when isControlDown => FileListKeyCommand.Copy,
            VirtualKey.X when isControlDown => FileListKeyCommand.Cut,
            VirtualKey.V when isControlDown => FileListKeyCommand.Paste,
            VirtualKey.Delete when canModifySelection => FileListKeyCommand.Delete,
            VirtualKey.F2 when canRenameSelection => FileListKeyCommand.Rename,
            VirtualKey.Escape => FileListKeyCommand.ClearSelection,
            _ => FileListKeyCommand.None
        };
    }
}
