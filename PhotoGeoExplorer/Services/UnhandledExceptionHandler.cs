using System;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// どこにも捕まらなかった例外を、<see cref="UnhandledExceptionPolicy"/> の判断に従って記録・通知する（#514）。
/// </summary>
internal sealed class UnhandledExceptionHandler
{
    private readonly ICrashReportService _crashReportService;
    private readonly UnhandledExceptionPolicy _policy;
    private readonly Func<bool> _isWindowShown;
    private readonly Action _notifyUser;

    /// <param name="notifyUser">例外の後もアプリを続けることを、画面で知らせる処理。</param>
    public UnhandledExceptionHandler(
        ICrashReportService crashReportService,
        UnhandledExceptionPolicy policy,
        Func<bool> isWindowShown,
        Action notifyUser)
    {
        _crashReportService = crashReportService ?? throw new ArgumentNullException(nameof(crashReportService));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _isWindowShown = isWindowShown ?? throw new ArgumentNullException(nameof(isWindowShown));
        _notifyUser = notifyUser ?? throw new ArgumentNullException(nameof(notifyUser));
    }

    /// <summary>
    /// 終了につながる例外、または観測されなかった Task の例外を記録したか。
    /// </summary>
    public bool CrashDetected { get; private set; }

    /// <summary>
    /// XAML のイベントから抜けた例外を扱う。
    /// </summary>
    /// <returns>アプリを続ける場合は true。</returns>
    public bool TryHandleXamlException(Exception? exception)
    {
        const string Context = "UI thread unhandled exception.";

        // WinRT マーシャリング由来の例外は StackTrace が null になる。
        // これらはフォルダ遷移等で発生する回復可能な例外であるため、ログだけを残して継続する。
        if (exception?.StackTrace is null)
        {
            AppLog.Error($"{Context} {exception?.ToString() ?? "null"}");
            return true;
        }

        return TryHandle(exception, Context);
    }

    /// <summary>
    /// DispatcherQueue の処理から抜けた例外を扱う。
    /// </summary>
    /// <returns>アプリを続ける場合は true。</returns>
    public bool TryHandleCallbackException(Exception exception)
        => TryHandle(exception, "Unhandled exception in a dispatcher callback.");

    /// <summary>
    /// 続けるかどうかをここで選べない例外（AppDomain・観測されなかった Task）を記録する。
    /// </summary>
    public void ReportCrash(Exception? exception, string context)
    {
        CrashDetected = true;
        AppLog.Error(context, exception);
        _crashReportService.WriteCrashLog(exception);
    }

    private bool TryHandle(Exception exception, string context)
    {
        var decision = _policy.Decide(exception, _isWindowShown());
        if (decision == UnhandledExceptionDecision.Ignore)
        {
            AppLog.Info($"{context} Canceled: {exception.Message}");
            return true;
        }

        // WinRT マーシャリングにより StackTrace が欠けることがあるため、ToString() の全体を記録する
        AppLog.Error($"{context} Decision: {decision}. {exception}");
        _crashReportService.WriteCrashLog(exception);
        if (decision == UnhandledExceptionDecision.Terminate)
        {
            CrashDetected = true;
            return false;
        }

        _notifyUser();
        return true;
    }
}
