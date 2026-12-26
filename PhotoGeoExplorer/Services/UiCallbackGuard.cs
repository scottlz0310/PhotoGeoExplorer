using System;
using Microsoft.UI.Dispatching;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// <see cref="DispatcherQueue"/> から呼ばれる処理の例外を、アプリ共通の処理へ渡す。
/// </summary>
/// <remarks>
/// この経路から抜けた例外は <c>Application.UnhandledException</c> にも <c>AppDomain.UnhandledException</c> にも届かず、
/// 何も記録しないままプロセスが終了する（#514）。
/// </remarks>
internal static class UiCallbackGuard
{
    private static Func<Exception, bool>? _tryHandle;

    /// <param name="tryHandle">例外を記録し、アプリを続ける場合に true を返す処理。</param>
    internal static void Initialize(Func<Exception, bool> tryHandle)
    {
        ArgumentNullException.ThrowIfNull(tryHandle);
        _tryHandle = tryHandle;
    }

    internal static void Run(Action callback) => Run(callback, _tryHandle);

    internal static void Run(Action callback, Func<Exception, bool>? tryHandle)
    {
        ArgumentNullException.ThrowIfNull(callback);

        try
        {
            callback();
        }
        catch (Exception ex) when (tryHandle?.Invoke(ex) == true)
        {
            // 記録と通知は tryHandle が済ませている。続けない場合は捕捉せず、投げた時点のスタックをダンプに残す。
        }
    }

    /// <summary>
    /// 処理の例外をアプリ共通の処理へ渡す <see cref="DispatcherQueue.TryEnqueue(DispatcherQueueHandler)"/>。
    /// </summary>
    internal static bool TryEnqueueGuarded(this DispatcherQueue dispatcherQueue, Action callback)
    {
        ArgumentNullException.ThrowIfNull(dispatcherQueue);
        ArgumentNullException.ThrowIfNull(callback);
        return dispatcherQueue.TryEnqueue(() => Run(callback));
    }
}
