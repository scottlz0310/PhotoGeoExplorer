using System.Threading.Tasks;
using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.Panes.FileBrowser;

/// <summary>
/// ファイル一覧の操作で利用者に尋ねるダイアログと、失敗を伝えるダイアログ
/// </summary>
internal interface IFileBrowserDialogs : IFileTransferDialogs
{
    /// <returns>選ばれたフォルダー。取り消されたら <see langword="null"/></returns>
    Task<string?> PickFolderAsync(string settingsIdentifier, string? suggestedStartFolder);

    /// <returns>入力された文字。取り消されたら <see langword="null"/></returns>
    Task<string?> ShowTextInputAsync(string title, string primaryButtonText, string? defaultText, string placeholderText);

    Task<bool> ShowConfirmationAsync(string title, string message, string primaryButtonText);

    Task<ConflictResolution> ShowMoveConflictAsync(string fileName, bool isFolder);

    Task ShowFileOperationErrorAsync(FileOperationError error, string defaultTitleKey);

    Task ShowDeleteOperationErrorAsync(FileOperationSummary summary);
}
