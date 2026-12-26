using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PhotoGeoExplorer.Services;

internal enum UnhandledExceptionDecision
{
    /// <summary>取り消しなど、問題ではないもの。ログだけを残して続ける。</summary>
    Ignore,

    /// <summary>記録して利用者へ知らせ、アプリを続ける。</summary>
    Continue,

    /// <summary>記録してから終了する。</summary>
    Terminate,
}

/// <summary>
/// UI スレッドの処理から抜けた例外で、アプリを続けるか終了するかを決める（#514）。
/// </summary>
/// <remarks>
/// 1 つの操作の失敗でアプリ全体を落とさないことを優先する。続けても操作できない場合
/// （致命的な例外、ウィンドウの表示前、短時間の繰り返し）だけ終了する。
/// </remarks>
internal sealed class UnhandledExceptionPolicy
{
    internal const int MaxExceptionsInWindow = 5;
    internal static readonly TimeSpan RepeatWindow = TimeSpan.FromSeconds(10);

    private readonly TimeProvider _timeProvider;
    private readonly Queue<long> _recent = new();

    public UnhandledExceptionPolicy(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public UnhandledExceptionDecision Decide(Exception exception, bool isWindowShown)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is OperationCanceledException)
        {
            return UnhandledExceptionDecision.Ignore;
        }

        if (!isWindowShown || IsFatal(exception))
        {
            return UnhandledExceptionDecision.Terminate;
        }

        return IsRepeating() ? UnhandledExceptionDecision.Terminate : UnhandledExceptionDecision.Continue;
    }

    private static bool IsFatal(Exception exception)
        => exception is OutOfMemoryException or AccessViolationException or InsufficientExecutionStackException
            || exception.GetType() == typeof(SEHException);

    private bool IsRepeating()
    {
        while (_recent.TryPeek(out var oldest) && _timeProvider.GetElapsedTime(oldest) > RepeatWindow)
        {
            _recent.Dequeue();
        }

        _recent.Enqueue(_timeProvider.GetTimestamp());
        return _recent.Count > MaxExceptionsInWindow;
    }
}
