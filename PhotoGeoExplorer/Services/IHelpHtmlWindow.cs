using System;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// HTML ヘルプのウィンドウの表示
/// </summary>
internal interface IHelpHtmlWindow : IDisposable
{
    /// <param name="localFallbackUri">外部のページを読めないときに開く同梱のヘルプ</param>
    /// <param name="externalBaseUri">ウィンドウの中で開く外部サイト。同梱のヘルプを開くときは <see langword="null"/></param>
    void ShowOrNavigate(Uri uri, Uri? localFallbackUri, Uri? externalBaseUri, string windowTitle);

    void Close();
}
