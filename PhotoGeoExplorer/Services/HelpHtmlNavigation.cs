using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// HTML ヘルプのリンクをウィンドウの中とブラウザーのどちらで開くか、読めないときに同梱のヘルプへ切り替えるかを決める
/// </summary>
internal sealed class HelpHtmlNavigation
{
    private readonly Func<string?> _getExternalContentBaseUrl;
    private readonly Action<string, InfoBarSeverity> _showNotification;
    private readonly IShellLauncher _shellLauncher;
    private Uri? _localFallbackUri;
    private Uri? _externalBaseUri;

    public HelpHtmlNavigation(
        Func<string?> getExternalContentBaseUrl,
        Action<string, InfoBarSeverity> showNotification,
        IShellLauncher? shellLauncher = null)
    {
        _getExternalContentBaseUrl = getExternalContentBaseUrl ?? throw new ArgumentNullException(nameof(getExternalContentBaseUrl));
        _showNotification = showNotification ?? throw new ArgumentNullException(nameof(showNotification));
        _shellLauncher = shellLauncher ?? new ShellLauncher();
    }

    public void Start(Uri? localFallbackUri, Uri? externalBaseUri)
    {
        _localFallbackUri = localFallbackUri;
        _externalBaseUri = externalBaseUri;
    }

    public void Reset() => Start(null, null);

    /// <summary>
    /// ヘルプの外へのリンクならブラウザーで開く
    /// </summary>
    /// <returns>ブラウザーで開くため、ウィンドウの中の移動を取り消すなら <see langword="true"/></returns>
    public bool TryOpenInBrowser(string? uriString)
    {
        if (ParseWebUri(uriString) is not { } uri || IsInsideHelp(uri))
        {
            return false;
        }

        _ = OpenInBrowserAsync(ResolveBrowserUri(uri));
        return true;
    }

    /// <summary>
    /// 新しいウィンドウで開くリンクを、ブラウザーかヘルプのウィンドウの中で開く
    /// </summary>
    /// <param name="insideUri">ヘルプのウィンドウの中で開くページ。ブラウザーで開いたなら <see langword="null"/></param>
    /// <returns>既定の処理（新しいウィンドウ）を止めるなら <see langword="true"/></returns>
    public bool TryHandleNewWindow(string? uriString, out Uri? insideUri)
    {
        insideUri = null;
        if (ParseWebUri(uriString) is not { } uri)
        {
            return false;
        }

        if (!TryOpenInBrowser(uriString))
        {
            insideUri = uri;
        }

        return true;
    }

    /// <summary>
    /// 外部のページを読めなかったとき、代わりに開く同梱のヘルプを返す
    /// </summary>
    /// <returns>切り替えないなら <see langword="null"/></returns>
    public Uri? GetFallbackAfterFailure(Uri? failedUri)
    {
        if (_externalBaseUri is null || _localFallbackUri is null || failedUri is null || AreSameUri(failedUri, _localFallbackUri))
        {
            return null;
        }

        AppLog.Info("External help page load failed. Falling back to local help content.");
        _externalBaseUri = null;
        return _localFallbackUri;
    }

    private bool IsInsideHelp(Uri uri) => _externalBaseUri is not null && AreSameOrigin(uri, _externalBaseUri);

    private Uri ResolveBrowserUri(Uri uri)
    {
        return uri.AbsolutePath.Contains("privacy-policy", StringComparison.OrdinalIgnoreCase)
            ? HelpService.GetExternalPrivacyPolicyUri(_getExternalContentBaseUrl()) ?? uri
            : uri;
    }

    private async Task OpenInBrowserAsync(Uri uri)
    {
        try
        {
            await _shellLauncher.OpenUriAsync(uri).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException
            or UnauthorizedAccessException
            or COMException
            or ArgumentException)
        {
            AppLog.Error("Failed to launch help link.", ex);
            _showNotification(LocalizationService.GetString("Message.LaunchBrowserFailed"), InfoBarSeverity.Error);
        }
    }

    private static Uri? ParseWebUri(string? uriString)
    {
        return Uri.TryCreate(uriString, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                ? uri
                : null;
    }

    private static bool AreSameOrigin(Uri left, Uri right)
    {
        return string.Equals(left.Scheme, right.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(left.Host, right.Host, StringComparison.OrdinalIgnoreCase)
            && left.Port == right.Port;
    }

    private static bool AreSameUri(Uri left, Uri right)
    {
        return string.Equals(left.AbsoluteUri, right.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
    }
}
