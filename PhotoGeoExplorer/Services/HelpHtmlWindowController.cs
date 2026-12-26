using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// HTML ヘルプウィンドウ（WebView2）の生成・破棄と、WebView2 のイベントの受け渡しを担う。判断は <see cref="HelpHtmlNavigation"/> が行う
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class HelpHtmlWindowController : IHelpHtmlWindow
{
    // 論理サイズ（DIP）。表示倍率を掛けた物理サイズは WindowSizing が決める
    private const int HelpWindowWidthDip = 980;
    private const int HelpWindowHeightDip = 720;

    private readonly HelpHtmlNavigation _navigation;
    private bool _disposed;
    private Window? _window;
    private WebView2? _webView;

    public HelpHtmlWindowController(
        Func<string?> getExternalContentBaseUrl,
        Action<string, InfoBarSeverity> showNotification)
    {
        _navigation = new HelpHtmlNavigation(getExternalContentBaseUrl, showNotification);
    }

    public void ShowOrNavigate(Uri uri, Uri? localFallbackUri, Uri? externalBaseUri, string windowTitle)
    {
        _navigation.Start(localFallbackUri, externalBaseUri);

        if (_window is not null)
        {
            _window.Title = windowTitle;
            if (_webView is not null)
            {
                _webView.Source = uri;
            }

            _window.Activate();
            return;
        }

        var webView = CreateHelpHtmlWebView(uri);
        _webView = webView;

        var container = new Grid();
        container.Children.Add(webView);

        var window = new Window
        {
            Title = windowTitle,
            Content = container
        };
        window.Closed += (_, _) => CleanupHelpHtmlWindow();

        _window = window;
        window.Activate();
        TryResizeHelpWindow(window, HelpWindowWidthDip, HelpWindowHeightDip);
    }

    public void Close()
    {
        CloseHelpHtmlWindow();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Close();
        GC.SuppressFinalize(this);
    }

    private WebView2 CreateHelpHtmlWebView(Uri uri)
    {
        var webView = new WebView2
        {
            Source = uri,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };

        webView.NavigationStarting += OnHelpWebViewNavigationStarting;
        webView.NavigationCompleted += OnHelpWebViewNavigationCompleted;
        webView.CoreWebView2Initialized += OnHelpWebViewInitialized;
        return webView;
    }

    private void CleanupHelpHtmlWindow()
    {
        CloseHelpHtmlWebView();
        _window = null;
    }

    private void CloseHelpHtmlWindow()
    {
        if (_window is null)
        {
            CleanupHelpHtmlWindow();
            return;
        }

        try
        {
            _window.Close();
        }
        catch (Exception ex) when (ex is InvalidOperationException
            or System.Runtime.InteropServices.COMException
            or UnauthorizedAccessException)
        {
            AppLog.Error("Failed to close help window.", ex);
            CleanupHelpHtmlWindow();
        }
    }

    private void CloseHelpHtmlWebView()
    {
        if (_webView is null)
        {
            return;
        }

        try
        {
            _webView.NavigationStarting -= OnHelpWebViewNavigationStarting;
            _webView.NavigationCompleted -= OnHelpWebViewNavigationCompleted;
            _webView.CoreWebView2Initialized -= OnHelpWebViewInitialized;
            if (_webView.CoreWebView2 is not null)
            {
                _webView.CoreWebView2.NewWindowRequested -= OnHelpWebViewNewWindowRequested;
            }

            _webView.Close();
        }
        catch (Exception ex) when (ex is InvalidOperationException
            or System.Runtime.InteropServices.COMException)
        {
            AppLog.Error("Failed to close help WebView2.", ex);
        }
        finally
        {
            _webView = null;
            _navigation.Reset();
        }
    }

    private void OnHelpWebViewInitialized(WebView2 sender, CoreWebView2InitializedEventArgs args)
    {
        if (args.Exception is not null)
        {
            AppLog.Error("Help WebView2 initialization failed.", args.Exception);
            return;
        }

        sender.CoreWebView2.NewWindowRequested += OnHelpWebViewNewWindowRequested;
    }

    private void OnHelpWebViewNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs args)
    {
        if (!_navigation.TryHandleNewWindow(args.Uri, out var insideUri))
        {
            return;
        }

        args.Handled = true;
        if (insideUri is not null && _webView is not null)
        {
            _webView.Source = insideUri;
        }
    }

    private void OnHelpWebViewNavigationStarting(WebView2 sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (_navigation.TryOpenInBrowser(args.Uri))
        {
            args.Cancel = true;
        }
    }

    private void OnHelpWebViewNavigationCompleted(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess && _navigation.GetFallbackAfterFailure(sender.Source) is { } fallbackUri)
        {
            sender.Source = fallbackUri;
        }
    }

    private static void TryResizeHelpWindow(Window window, int width, int height)
    {
        try
        {
            WindowSizing.Resize(window, width, height);
        }
        catch (Exception ex) when (ex is ArgumentException
            or InvalidOperationException
            or System.Runtime.InteropServices.COMException)
        {
            AppLog.Error("Failed to resize help window.", ex);
        }
    }
}
