using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Services;
using Xunit;

namespace PhotoGeoExplorer.Tests;

/// <summary>
/// UiDispatcher のテスト
/// テスト環境では DispatcherQueue が取得できないため、フォールバック動作と、
/// 専用スレッドで動く代わりのキューを通る経路を検証する
/// </summary>
public class UiDispatcherTests
{
    [Fact]
    public void IsAvailableReturnsFalseWithoutDispatcherQueue()
    {
        // Arrange
        var dispatcher = new UiDispatcher();

        // Assert
        Assert.False(dispatcher.IsAvailable);
    }

    [Fact]
    public async Task RunAsyncExecutesSynchronouslyWithoutDispatcherQueue()
    {
        // Arrange
        var dispatcher = new UiDispatcher();
        var executed = false;

        // Act
        await dispatcher.RunAsync(() => executed = true);

        // Assert
        Assert.True(executed);
    }

    [Fact]
    public async Task RunAsyncPropagatesExceptionWithoutDispatcherQueue()
    {
        // Arrange
        var dispatcher = new UiDispatcher();

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => dispatcher.RunAsync(() => throw new InvalidOperationException("test")));
    }

    [Fact]
    public async Task EnqueueAsyncExecutesDirectlyWithoutDispatcherQueue()
    {
        // Arrange
        var dispatcher = new UiDispatcher();

        // Act
        var result = await dispatcher.EnqueueAsync(() => Task.FromResult(42));

        // Assert
        Assert.Equal(42, result);
    }

    [Fact]
    public void TryEnqueueReturnsFalseWithoutDispatcherQueue()
    {
        // Arrange
        var dispatcher = new UiDispatcher();
        var executed = false;

        // Act
        var enqueued = dispatcher.TryEnqueue(() => executed = true);

        // Assert
        Assert.False(enqueued);
        Assert.False(executed);
    }

    [Fact]
    public void CreateTimerReturnsNullWithoutDispatcherQueue()
    {
        // Arrange
        var dispatcher = new UiDispatcher();

        // Assert
        Assert.Null(dispatcher.CreateTimer());
    }

    [Fact]
    public async Task RunAsyncThroughTheQueuePassesTheExceptionOnlyToTheCaller()
    {
        using var queue = new DedicatedThreadQueue();
        var dispatcher = new UiDispatcher(queue.TryEnqueue);
        var expected = new InvalidOperationException("test");

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() => dispatcher.RunAsync(() => throw expected));

        Assert.Same(expected, actual);
        await AssertQueueKeepsRunningAsync(dispatcher, queue);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnqueueAsyncThroughTheQueuePassesTheExceptionOnlyToTheCaller(bool throwAfterAwait)
    {
        using var queue = new DedicatedThreadQueue();
        var dispatcher = new UiDispatcher(queue.TryEnqueue);
        var expected = new InvalidOperationException("test");

        async Task<int> FailAsync()
        {
            if (throwAfterAwait)
            {
                await Task.Yield();
            }

            throw expected;
        }

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() => dispatcher.EnqueueAsync(FailAsync));

        Assert.Same(expected, actual);
        await AssertQueueKeepsRunningAsync(dispatcher, queue);
    }

    [Fact]
    public async Task EnqueueAsyncThroughTheQueueReturnsTheResult()
    {
        using var queue = new DedicatedThreadQueue();
        var dispatcher = new UiDispatcher(queue.TryEnqueue);

        Assert.True(dispatcher.IsAvailable);
        Assert.Equal(queue.ThreadId, await dispatcher.EnqueueAsync(() => Task.FromResult(Environment.CurrentManagedThreadId)));
    }

    [Fact]
    public async Task TryEnqueueRunsTheActionOnTheQueue()
    {
        using var queue = new DedicatedThreadQueue();
        var dispatcher = new UiDispatcher(queue.TryEnqueue);
        var threadId = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        Assert.True(dispatcher.TryEnqueue(() => threadId.SetResult(Environment.CurrentManagedThreadId)));

        Assert.Equal(queue.ThreadId, await threadId.Task.ConfigureAwait(true));
    }

    [Fact]
    public async Task TheCallerIsNotifiedWhenTheQueueRefusesTheAction()
    {
        var dispatcher = new UiDispatcher(_ => false);
        var executed = false;

        await Assert.ThrowsAsync<InvalidOperationException>(() => dispatcher.RunAsync(() => executed = true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => dispatcher.EnqueueAsync(() => Task.FromResult(executed = true)));

        Assert.False(dispatcher.TryEnqueue(() => executed = true));
        Assert.False(executed);
    }

    // 例外の後もキューのスレッドが次の処理を実行し、キューの外へ例外が抜けていないこと
    private static async Task AssertQueueKeepsRunningAsync(UiDispatcher dispatcher, DedicatedThreadQueue queue)
    {
        var threadId = 0;
        await dispatcher.RunAsync(() => threadId = Environment.CurrentManagedThreadId).ConfigureAwait(false);

        Assert.Equal(queue.ThreadId, threadId);
        Assert.Empty(queue.EscapedExceptions);
    }

    /// <summary>
    /// 専用スレッドで処理を順に実行するキュー。DispatcherQueue ではアプリの終了につながる、処理から抜けた例外を控える。
    /// </summary>
    private sealed class DedicatedThreadQueue : IDisposable
    {
        private readonly BlockingCollection<Action> _actions = [];
        private readonly Thread _thread;

        public DedicatedThreadQueue()
        {
            _thread = new Thread(Run) { IsBackground = true };
            _thread.Start();
        }

        public int ThreadId => _thread.ManagedThreadId;

        public ConcurrentQueue<Exception> EscapedExceptions { get; } = new();

        public bool TryEnqueue(Action action) => _actions.TryAdd(action);

        public void Dispose()
        {
            _actions.CompleteAdding();

            // await の続きはこのキューのスレッドで動くことがある。そこで終了を待つと、自分自身を待って固まる
            if (Environment.CurrentManagedThreadId != ThreadId)
            {
                _thread.Join();
                _actions.Dispose();
            }
        }

        private void Run()
        {
            foreach (var action in _actions.GetConsumingEnumerable())
            {
                if (Record.Exception(action) is { } exception)
                {
                    EscapedExceptions.Enqueue(exception);
                }
            }
        }
    }
}
