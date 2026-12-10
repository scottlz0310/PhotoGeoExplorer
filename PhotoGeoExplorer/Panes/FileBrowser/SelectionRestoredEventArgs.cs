using System;
using System.Collections.Generic;
using PhotoGeoExplorer.ViewModels;

namespace PhotoGeoExplorer.Panes.FileBrowser;

/// <summary>
/// 読み直しの後に戻した選択。
/// </summary>
internal sealed class SelectionRestoredEventArgs(IReadOnlyList<PhotoListItem> items) : EventArgs
{
    /// <summary>戻した項目。先頭が主となる選択。</summary>
    internal IReadOnlyList<PhotoListItem> Items { get; } = items;
}
