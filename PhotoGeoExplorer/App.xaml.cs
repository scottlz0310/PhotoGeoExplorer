using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Windows.Globalization;
using Microsoft.Windows.AppLifecycle;
using Microsoft.UI.Xaml;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using Windows.ApplicationModel.Activation;
using Windows.Storage;

namespace PhotoGeoExplorer;

[SuppressMessage("Design", "CA1515:Consider making public types internal")]
[ExcludeFromCodeCoverage]
public partial class App : Application
{
    private const int MinimumSplashDurationMs = 3000;
    private Window? _window;
    private SplashWindow? _splashWindow;
    private string? _startupFilePath;
    private DateTimeOffset _splashShownAt;
    private bool _splashCloseRequested;
    private bool _crashDetected;
    private bool _mainWindowShown;
    private static readonly object PendingActivationLock = new();
    private static App? _current;
    private static RedirectedActivation? _pendingRedirectedActivation;
    private static readonly Services.CrashReportService CrashReporter = new();
    private static readonly UnhandledExceptionPolicy ExceptionPolicy = new(TimeProvider.System);

    public App()
    {
        CrashReporter.RecordStartup();
        InitializeComponent();
        UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        lock (PendingActivationLock)
        {
            _current = this;
        }

        AppLog.Info("App constructed.");
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        AppLog.Info("App launched.");
        _ = Task.Run(() => LegacyRasterTileCache.Delete(
            Panes.Map.MapPaneService.DefaultTileCacheRootDirectory,
            (directory, exception) => AppLog.Error($"Failed to delete the old map tile cache '{directory}'.", exception)));
        ApplyLanguageOverrideFromSettings();
        _startupFilePath = GetFileActivationPath();
        AppLog.Info($"Running as packaged app (App context): {IsPackaged()}");
        _splashWindow = new SplashWindow();
        _splashWindow.Activate();
        _splashShownAt = DateTimeOffset.UtcNow;

        var mainWindow = new MainWindow();
        mainWindow.SetCrashReportService(CrashReporter);
        if (!string.IsNullOrWhiteSpace(_startupFilePath))
        {
            mainWindow.SetStartupFilePath(_startupFilePath);
        }

        // _window の公開と、App 構築前から保留された pending の回収を同じ lock 境界で直列化し、
        // 起動シーケンスのどの時点で activation が届いても取りこぼさない。
        RedirectedActivation? pendingActivation;
        lock (PendingActivationLock)
        {
            _window = mainWindow;
            pendingActivation = _pendingRedirectedActivation;
            _pendingRedirectedActivation = null;
        }

        if (pendingActivation is not null)
        {
            ApplyRedirectedActivation(mainWindow, pendingActivation);
        }

        _window.Activated += OnMainWindowActivated;
        _window.Activate();
    }

    internal static void OnRedirectedActivation(object? sender, AppActivationArguments args)
    {
        // 転送元プロセスはこのハンドラの復帰後すぐに終了する。args.Data の StorageFile は転送元プロセス上のオブジェクトで、
        // 復帰後に参照すると RPC_S_SERVER_UNAVAILABLE となり CoreMessagingXP.dll がクラッシュする（#240）ため、必ずここでパスへ解決する。
        var activation = new RedirectedActivation(ResolveRedirectedFilePath(args));

        // Program で Application.Start 前に購読するため、App 構築前に届いた activation も pending に保留する。
        MainWindow? mainWindow;
        lock (PendingActivationLock)
        {
            if (_current?._window is MainWindow existing)
            {
                mainWindow = existing;
            }
            else
            {
                _pendingRedirectedActivation = activation;
                AppLog.Info($"Redirected activation received before the main window was ready. Kind: {args.Kind}. Pending.");
                return;
            }
        }

        AppLog.Info($"Redirected activation received. Kind: {args.Kind}");

        ApplyRedirectedActivation(mainWindow, activation);
    }

    private static string? ResolveRedirectedFilePath(AppActivationArguments args)
    {
        try
        {
            return GetFileActivationPath(args);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            AppLog.Error("Failed to resolve the file path of the redirected activation.", ex);
            return null;
        }
    }

    private static void ApplyRedirectedActivation(MainWindow mainWindow, RedirectedActivation activation)
    {
        mainWindow.DispatcherQueue.TryEnqueueGuarded(() =>
        {
            mainWindow.BringToForeground();

            if (!string.IsNullOrWhiteSpace(activation.FilePath))
            {
                _ = mainWindow.NavigateToFileAsync(activation.FilePath).ContinueWith(
                    task => AppLog.Error("Failed to navigate to redirected file.", task.Exception),
                    System.Threading.CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted,
                    TaskScheduler.Default);
            }
        });
    }

    private sealed record RedirectedActivation(string? FilePath);

    private void OnMainWindowActivated(object sender, Microsoft.UI.Xaml.WindowActivatedEventArgs e)
    {
        _mainWindowShown = true;
        if (_window is not null)
        {
            _window.Activated -= OnMainWindowActivated;
        }

        if (_splashWindow is not null)
        {
            _ = CloseSplashAsync();
        }
    }

    private async Task CloseSplashAsync()
    {
        if (_splashCloseRequested)
        {
            return;
        }

        _splashCloseRequested = true;
        var splashWindow = _splashWindow;
        if (splashWindow is null)
        {
            return;
        }

        var elapsed = DateTimeOffset.UtcNow - _splashShownAt;
        var remaining = TimeSpan.FromMilliseconds(MinimumSplashDurationMs) - elapsed;
        if (remaining > TimeSpan.Zero)
        {
            await Task.Delay(remaining).ConfigureAwait(false);
        }

        splashWindow.DispatcherQueue.TryEnqueueGuarded(() =>
        {
            splashWindow.Close();
        });
        _splashWindow = null;
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        // WinRT マーシャリング由来の例外は StackTrace が null になる。
        // これらはフォルダ遷移等で発生する回復可能な例外であるため、ログだけを残して継続する。
        if (e.Exception?.StackTrace is null)
        {
            AppLog.Error($"UI thread unhandled exception. {e.Exception?.ToString() ?? "null"}");
            e.Handled = true;
            return;
        }

        e.Handled = TryHandleException(e.Exception, "UI thread unhandled exception.");
    }

    /// <summary>
    /// <see cref="Application.UnhandledException"/> に届かない、DispatcherQueue の処理の例外を扱う。
    /// </summary>
    /// <returns>アプリを続ける場合は true。</returns>
    internal static bool TryHandleCallbackException(Exception exception)
        => TryHandleException(exception, "Unhandled exception in a dispatcher callback.");

    private static bool TryHandleException(Exception exception, string context)
    {
        var app = _current;
        var decision = ExceptionPolicy.Decide(exception, app?._mainWindowShown == true);
        if (decision == UnhandledExceptionDecision.Ignore)
        {
            AppLog.Info($"{context} Canceled: {exception.Message}");
            return true;
        }

        // WinRT マーシャリングにより StackTrace が欠けることがあるため、ToString() の全体を記録する
        AppLog.Error($"{context} Decision: {decision}. {exception}");
        CrashReporter.WriteCrashLog(exception);
        if (decision == UnhandledExceptionDecision.Terminate)
        {
            if (app is not null)
            {
                app._crashDetected = true;
            }

            return false;
        }

        (app?._window as MainWindow)?.NotifyUnexpectedError();
        return true;
    }

    private void OnDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        _crashDetected = true;
        var exception = e.ExceptionObject as Exception;
        var exceptionInfo = $"IsTerminating: {e.IsTerminating}, Type: {exception?.GetType().FullName ?? "Unknown"}, Message: {exception?.Message ?? "Unknown"}";
        AppLog.Error($"AppDomain unhandled exception. {exceptionInfo}", exception);
        CrashReporter.WriteCrashLog(exception);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        var exceptionInfo = $"Type: {e.Exception?.GetType().FullName ?? "Unknown"}, InnerExceptions: {e.Exception?.InnerExceptions.Count ?? 0}";
        AppLog.Error($"Unobserved task exception. {exceptionInfo}", e.Exception);
        _crashDetected = true;
        CrashReporter.WriteCrashLog(e.Exception);
    }

    private void OnProcessExit(object? sender, EventArgs e)
    {
        // クラッシュ検出済みの場合は running.lock を残して次回起動時に異常終了を通知する
        if (!_crashDetected)
        {
            CrashReporter.RecordNormalExit();
        }

        AppLog.Info("ProcessExit event received.");
    }

    private static void ApplyLanguageOverrideFromSettings()
    {
        var settingsService = new SettingsService();
        var languageOverride = settingsService.LoadLanguageOverride();
        if (string.IsNullOrWhiteSpace(languageOverride))
        {
            return;
        }

        try
        {
            ApplicationLanguages.PrimaryLanguageOverride = languageOverride;
        }
        catch (ArgumentException ex)
        {
            AppLog.Error("Failed to apply language override.", ex);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            AppLog.Error("Failed to apply language override.", ex);
        }
    }

    // パッケージアプリでは起動引数を最初の GetActivatedEventArgs でしか取得できないため、Program が取得済みの値を使う。
    private static string? GetFileActivationPath()
    {
        var activationArgs = Program.InitialActivationArgs;
        return activationArgs is null ? null : GetFileActivationPath(activationArgs);
    }

    private static string? GetFileActivationPath(AppActivationArguments activationArgs)
    {
        if (activationArgs.Kind != ExtendedActivationKind.File)
        {
            return null;
        }

        if (activationArgs.Data is not FileActivatedEventArgs fileArgs)
        {
            return null;
        }

        var files = fileArgs.Files.OfType<StorageFile>().ToList();
        if (files.Count == 0)
        {
            return null;
        }

        if (files.Count > 1)
        {
            AppLog.Info($"File activation received {files.Count} items. Using the first file.");
        }

        return files[0].Path;
    }

    private static bool IsPackaged()
    {
        try
        {
            _ = Windows.ApplicationModel.Package.Current;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }
}
