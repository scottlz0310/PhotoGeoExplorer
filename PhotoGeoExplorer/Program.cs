using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using PhotoGeoExplorer.Services;

// SDK の初期化用 P/Invoke でも作業ディレクトリや PATH から DLL を読み込ませない。
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]

namespace PhotoGeoExplorer;

[ExcludeFromCodeCoverage]
internal static partial class Program
{
    private const int AppModelErrorNoPackage = 15700;
    private const string SingleInstanceKey = "PhotoGeoExplorer_MainInstance";
    private static AppInstance? _mainInstance;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, IntPtr packageFullName);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("ole32.dll")]
    private static extern uint CoWaitForMultipleObjects(
        uint dwFlags, uint dwMilliseconds, uint nHandles, IntPtr[] pHandles, out uint dwIndex);

    /// <summary>
    /// 起動時に一度だけ取得した activation 引数。パッケージアプリでは最初の取得でしか引数を得られないため、
    /// 起動ファイルの解決はこの値を共有する。取得に失敗した場合は null。
    /// </summary>
    internal static AppActivationArguments? InitialActivationArgs { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        // 共有ログの初期化は単一インスタンスと確定したプロセスのみが行う（リダイレクト元が既存プロセスのログを消さないため）。
        AppLog.Info($"Program.Main starting. SessionId: {AppLog.CurrentSessionId}");

        var isPackaged = IsRunningAsPackagedApp();
        AppLog.Info($"Running as packaged app: {isPackaged}");

        var bootstrapInitialized = false;

        // MSIX パッケージ（Store 版）では Bootstrap は不要（呼ぶとエラーになる）
        // 非パッケージでもランタイム同梱時は Bootstrap による外部ランタイムの登録を行わない。
#if !MICROSOFT_WINDOWSAPPSDK_SELFCONTAINED
        if (!isPackaged)
        {
            try
            {
                Microsoft.Windows.ApplicationModel.DynamicDependency.Bootstrap.Initialize(Microsoft.WindowsAppSDK.Release.MajorMinor);
                bootstrapInitialized = true;
                AppLog.Info("Windows App Runtime bootstrap initialized.");
            }
            catch (Exception ex) when (
                ex is BadImageFormatException or
                DllNotFoundException or
                EntryPointNotFoundException or
                FileNotFoundException or
                InvalidOperationException or
                System.Runtime.InteropServices.COMException or
                UnauthorizedAccessException)
            {
                AppLog.Error("Windows App SDK bootstrap failed. Application cannot continue.", ex);
                ShowFatalErrorDialog(
                    "起動エラー / Startup Error",
                    "Windows App SDK の初期化に失敗しました。\n" +
                    "アプリケーションを起動できません。\n\n" +
                    "Windows App SDK initialization failed.\n" +
                    "The application cannot start.\n\n" +
                    $"詳細 / Details: {ex.Message}");
                return;
            }
        }
#endif

        if (!TryClaimSingleInstance())
        {
            AppLog.Info("Another instance is already running. Activation was redirected; exiting this process.");
            ShutdownBootstrapIfInitialized(bootstrapInitialized);
            return;
        }

        AppLog.Info($"Program.Main continuing as the primary instance. SessionId: {AppLog.CurrentSessionId}, packaged: {isPackaged}");

        try
        {
            AppLog.Info("Calling Application.Start.");
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(startArgs =>
            {
                UiCallbackGuard.Initialize(App.TryHandleCallbackException);
                var context = new GuardedSynchronizationContext(
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()),
                    App.TryHandleCallbackException);
                SynchronizationContext.SetSynchronizationContext(context);
                _ = startArgs;
                _ = new App();
            });
            AppLog.Info("Application.Start returned.");
        }
        catch (Exception ex) when (
            ex is InvalidOperationException or
            System.Runtime.InteropServices.COMException or
            UnauthorizedAccessException)
        {
            AppLog.Error("Application.Start failed.", ex);
            throw;
        }
        finally
        {
            AppLog.Info("Program.Main entering shutdown sequence.");
            ShutdownBootstrapIfInitialized(bootstrapInitialized);
            AppLog.Info("Program.Main finished.");
        }
    }

    /// <summary>
    /// 単一インスタンスとして自プロセスを登録します。
    /// 既に別プロセスが稼働中の場合はアクティベーション引数をそちらへリダイレクトします。
    /// </summary>
    /// <returns>
    /// 自プロセスが唯一のインスタンスとして起動を継続すべき場合は true。
    /// 起動有無を判定できない場合（GetActivatedEventArgs/FindOrRegisterForKey 失敗時）も安全側として true を返す。
    /// 既存インスタンスの存在が確定した後は、リダイレクトの成否によらず必ず false を返す。
    /// リダイレクトに失敗したまま true を返すと、後発プロセスも Application.Start まで進んでしまい、
    /// このメソッドが防ぐはずの running.lock 競合（複数プロセスによる CrashReportService.RecordStartup 同時実行）が再発するため。
    /// </returns>
    private static bool TryClaimSingleInstance()
    {
        AppActivationArguments activatedArgs;
        try
        {
            activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
            InitialActivationArgs = activatedArgs;
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            AppLog.Error("Failed to get activation arguments for single-instance check.", ex);
            return true;
        }

        AppInstance mainInstance;
        try
        {
            mainInstance = AppInstance.FindOrRegisterForKey(SingleInstanceKey);
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            AppLog.Error("Failed to register single-instance key.", ex);
            return true;
        }

        if (mainInstance.IsCurrent)
        {
            mainInstance.Activated += App.OnRedirectedActivation;
            _mainInstance = mainInstance;
            return true;
        }

        try
        {
            AppLog.Info($"Redirecting activation to the existing instance. Kind: {activatedArgs.Kind}, TargetProcessId: {mainInstance.ProcessId}");
            RedirectActivationTo(mainInstance, activatedArgs);
            AppLog.Info("Activation redirect completed.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            AppLog.Error("Failed to redirect activation to the existing instance. Exiting without starting a second instance to avoid running.lock contention.", ex);
        }

        return false;
    }

    /// <summary>
    /// 既存インスタンスへ activation を転送します。
    /// STA スレッドで RedirectActivationToAsync を同期待機すると、既存プロセスとの COM 通信が STA のメッセージ処理を要求したときに
    /// デッドロック／CoreMessagingXP.dll のクラッシュ（#240）を招くため、転送は別スレッドで行い、STA 側は COM メッセージを処理しながら待機する。
    /// </summary>
    private static void RedirectActivationTo(AppInstance mainInstance, AppActivationArguments args)
    {
        using var completed = new ManualResetEvent(false);
        var redirectTask = Task.Run(async () =>
        {
            try
            {
                await mainInstance.RedirectActivationToAsync(args).AsTask().ConfigureAwait(false);
            }
            finally
            {
                _ = completed.Set();
            }
        });

        const uint InfiniteTimeout = 0xFFFFFFFF;
        var hr = CoWaitForMultipleObjects(0, InfiniteTimeout, 1, [completed.SafeWaitHandle.DangerousGetHandle()], out _);
        if (hr != 0)
        {
            Marshal.ThrowExceptionForHR((int)hr);
        }

        // 完了済みのため同期的に結果を取得できる。転送に失敗していた場合はここで例外が再スローされる。
        redirectTask.GetAwaiter().GetResult();
    }

    private static void ShutdownBootstrapIfInitialized(bool bootstrapInitialized)
    {
        // Bootstrap が成功した場合のみ Shutdown を呼ぶ
        if (!bootstrapInitialized)
        {
            return;
        }

        try
        {
            Microsoft.Windows.ApplicationModel.DynamicDependency.Bootstrap.Shutdown();
            AppLog.Info("Windows App Runtime bootstrap shutdown.");
        }
        catch (Exception ex) when (
            ex is BadImageFormatException or
            DllNotFoundException or
            EntryPointNotFoundException or
            FileNotFoundException or
            InvalidOperationException or
            UnauthorizedAccessException)
        {
            AppLog.Error("Windows App SDK bootstrap shutdown failed.", ex);
        }
    }

    /// <summary>
    /// MSIX パッケージとして実行されているかどうかを判定します。
    /// Win32 API を使用した堅牢な判定方法です。
    /// Package.Current による判定は特定の環境で不安定なため使用しません。
    /// </summary>
    private static bool IsRunningAsPackagedApp()
    {
        try
        {
            var length = 0;
            var result = GetCurrentPackageFullName(ref length, IntPtr.Zero);

            // APPMODEL_ERROR_NO_PACKAGE (15700) が返された場合は非パッケージ
            return result != AppModelErrorNoPackage;
        }
        catch (DllNotFoundException ex)
        {
            // P/Invoke 失敗時は安全側（非パッケージ扱い）に倒す
            AppLog.Error("Failed to determine package status via Win32 API.", ex);
            return false;
        }
        catch (EntryPointNotFoundException ex)
        {
            AppLog.Error("Failed to determine package status via Win32 API.", ex);
            return false;
        }
    }

    /// <summary>
    /// 致命的なエラーダイアログを表示します。
    /// WinUI/XAML が初期化されていない状態でも表示できるよう Win32 MessageBox を使用します。
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "MessageBox failure should not propagate")]
    private static void ShowFatalErrorDialog(string title, string message)
    {
        try
        {
            _ = MessageBox(IntPtr.Zero, message, title, 0x10); // MB_ICONERROR
        }
        catch (Exception ex)
        {
            // MessageBox すら失敗した場合はログのみ
            AppLog.Error("Failed to show fatal error dialog.", ex);
        }
    }
}
