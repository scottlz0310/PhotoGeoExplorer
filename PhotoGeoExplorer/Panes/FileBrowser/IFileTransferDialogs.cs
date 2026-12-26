using System.Threading.Tasks;
using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.Panes.FileBrowser;

/// <summary>
/// ファイルの移動・コピーの途中と後に利用者へ見せるダイアログ
/// </summary>
internal interface IFileTransferDialogs
{
    Task<ConflictResolution> ShowCopyConflictAsync(string fileName, bool isFolder);

    Task ShowMoveOperationErrorAsync(FileOperationSummary summary);

    Task ShowCopyOperationErrorAsync(FileOperationSummary summary);
}
