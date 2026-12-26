using System;
using System.Threading;
using System.Threading.Tasks;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// ダイアログの表示を 1 つずつにする。
/// </summary>
/// <remarks>
/// WinUI は <c>ContentDialog</c> を同時に 1 つしか開けず、2 つ目の表示は例外になる。
/// 表示を始めた処理が <c>async void</c> やコマンドだと、その例外でアプリが終了する（#510）。
/// </remarks>
internal sealed class DialogGate : IDisposable
{
    private readonly SemaphoreSlim _slot = new(1, 1);

    /// <summary>先に表示しているものが終わるまで待ってから表示する</summary>
    /// <remarks>
    /// 表示中のダイアログの中から呼んで完了を待つと、そのダイアログが閉じるまで戻らない。
    /// 続きの処理がある場合は、完了を待たずに呼ぶ。
    /// </remarks>
    public async Task<T> RunAsync<T>(Func<Task<T>> show, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(show);

        await _slot.WaitAsync(cancellationToken).ConfigureAwait(true);
        return await RunAndReleaseAsync(show).ConfigureAwait(true);
    }

    /// <summary>ほかに表示しているものがなければ表示する。あれば表示せず、<paramref name="busyResult"/> を返す</summary>
    public async Task<T> RunIfIdleAsync<T>(Func<Task<T>> show, T busyResult)
    {
        ArgumentNullException.ThrowIfNull(show);

        return _slot.Wait(0, CancellationToken.None)
            ? await RunAndReleaseAsync(show).ConfigureAwait(true)
            : busyResult;
    }

    public void Dispose() => _slot.Dispose();

    private async Task<T> RunAndReleaseAsync<T>(Func<Task<T>> show)
    {
        try
        {
            return await show().ConfigureAwait(true);
        }
        finally
        {
            _slot.Release();
        }
    }
}
