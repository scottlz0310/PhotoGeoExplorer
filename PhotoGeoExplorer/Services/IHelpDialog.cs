using System.Threading.Tasks;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// ヘルプの本文を出すダイアログの表示
/// </summary>
internal interface IHelpDialog
{
    /// <returns>表示できたら <see langword="true"/>。ウィンドウの準備前なら <see langword="false"/></returns>
    Task<bool> ShowHelpAsync(string title, string message);

    /// <param name="showOnStartup">「起動時に表示する」の初期値</param>
    /// <returns>閉じたときの「起動時に表示する」の値。ウィンドウの準備前で表示できなければ <see langword="null"/></returns>
    Task<bool?> ShowQuickStartAsync(string title, string message, bool showOnStartup);
}
