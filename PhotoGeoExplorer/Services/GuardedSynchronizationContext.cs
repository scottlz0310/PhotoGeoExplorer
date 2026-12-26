using System;
using System.Threading;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// UI スレッドの <see cref="SynchronizationContext"/> を包み、渡された処理から抜ける例外をアプリ共通の処理へ渡す。
/// </summary>
/// <remarks>
/// <c>async void</c> から抜けた例外は <see cref="Post"/> 経由で投げ直されるため、ここで受ければ、
/// 個々のイベントハンドラーの失敗でアプリ全体が落ちない（#514）。
/// </remarks>
internal sealed class GuardedSynchronizationContext : SynchronizationContext
{
    private readonly SynchronizationContext _inner;
    private readonly Func<Exception, bool> _tryHandle;

    public GuardedSynchronizationContext(SynchronizationContext inner, Func<Exception, bool> tryHandle)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _tryHandle = tryHandle ?? throw new ArgumentNullException(nameof(tryHandle));
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);
        _inner.Post(s => UiCallbackGuard.Run(() => d(s), _tryHandle), state);
    }

    // 例外は呼び出し元へ戻るため、ここでは扱わない
    public override void Send(SendOrPostCallback d, object? state) => _inner.Send(d, state);

    public override SynchronizationContext CreateCopy() => new GuardedSynchronizationContext(_inner.CreateCopy(), _tryHandle);
}
