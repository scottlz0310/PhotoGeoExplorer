using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class TileImageStoreTests
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);
    private static readonly TileKey A = new(3, 0, 0);
    private static readonly TileKey B = new(3, 1, 0);
    private static readonly TileKey C = new(3, 2, 0);
    private static readonly TileKey D = new(3, 3, 0);

    private sealed class FakeImage(byte[] data) : IDisposable
    {
        internal byte[] Data { get; } = data;

        internal bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    // 取得を、テストが完了させるまで保留する。xUnit のテストスレッドには同期コンテキストがあり、そのまま完了させると
    // 続きがスレッドプールへ回って結果が非決定になる。完了・要求・破棄は、コンテキストを外して同期的に走らせる
    private sealed class Harness : IDisposable
    {
        private readonly Dictionary<TileKey, TaskCompletionSource<byte[]?>> _pending = [];
        private readonly Dictionary<TileKey, CancellationToken> _tokens = [];
        private readonly bool _observeCancellation;

        /// <param name="observeCancellation">偽なら、取り消されても取得が完了するまで終わらない配信元（取り消しを無視する取得）を模す</param>
        internal Harness(int maxConcurrent = 2, int capacity = 100, bool observeCancellation = true)
        {
            _observeCancellation = observeCancellation;
            Store = new TileImageStore<FakeImage>(
                Fetch,
                data => data.Length == 0 ? null : new FakeImage(data),
                (key, exception) =>
                {
                    Failures.Add((key, exception));
                    // 失敗の通知は取得の完了より後なので、コンストラクターの代入は済んでいる
                    ObservedAtFailureReport.Add((Store!.IsBusy, Store.FailedCount));
                },
                maxConcurrent,
                capacity,
                RetryDelay,
                Time);
            Store.TileLoaded += (_, _) => LoadedCount++;
            Store.FetchCompleted += (_, _) => CompletedCount++;
        }

        internal TileImageStore<FakeImage> Store { get; }

        internal ManualTimestampProvider Time { get; } = new();

        internal List<TileKey> Fetched { get; } = [];

        internal List<(TileKey Key, Exception Exception)> Failures { get; } = [];

        // 失敗の通知の時点で見えた IsBusy と FailedCount
        internal List<(bool IsBusy, int FailedCount)> ObservedAtFailureReport { get; } = [];

        internal int LoadedCount { get; private set; }

        internal int CompletedCount { get; private set; }

        internal bool IsCanceled(TileKey key) => _tokens[key].IsCancellationRequested;

        internal void Request(IReadOnlyList<TileKey> wanted) => WithoutContext(() => Store.Request(wanted));

        internal void Complete(TileKey key, byte[]? data) => WithoutContext(() => _pending[key].SetResult(data));

        internal void Fail(TileKey key, Exception exception) => WithoutContext(() => _pending[key].SetException(exception));

        public void Dispose() => WithoutContext(Store.Dispose);

        private static void WithoutContext(Action action)
        {
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                action();
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
            }
        }

        private Task<byte[]?> Fetch(TileKey key, CancellationToken cancellationToken)
        {
            Fetched.Add(key);
            _tokens[key] = cancellationToken;
            var completion = new TaskCompletionSource<byte[]?>();
            if (_observeCancellation)
            {
                cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
            }

            _pending[key] = completion;
            return completion.Task;
        }
    }

    [Fact]
    public void FetchesInPriorityOrderUpToTheConcurrencyLimitAndStartsTheNextOnCompletion()
    {
        using var harness = new Harness(maxConcurrent: 2);

        harness.Request([A, B, C, D]);

        Assert.Equal([A, B], harness.Fetched);
        harness.Complete(A, [1]);
        Assert.Equal([A, B, C], harness.Fetched);
        harness.Complete(B, [2]);
        Assert.Equal([A, B, C, D], harness.Fetched);
    }

    // 取得が同期的に完了しても（キャッシュにあるタイルなど）、要求の優先順のとおりに取得を始める
    [Fact]
    public void StartsFetchesInPriorityOrderEvenWhenTheyCompleteSynchronously()
    {
        var fetched = new List<TileKey>();
        using var store = new TileImageStore<FakeImage>(
            (key, _) =>
            {
                fetched.Add(key);
                return Task.FromResult<byte[]?>([1]);
            },
            data => new FakeImage(data),
            (_, _) => { },
            maxConcurrent: 2,
            capacity: 100,
            RetryDelay,
            TimeProvider.System);

        store.Request([A, B, C, D]);

        Assert.Equal([A, B, C, D], fetched);
        Assert.True(store.TryGet(A, out _));
        Assert.True(store.TryGet(D, out _));
        Assert.False(store.IsBusy);
    }

    // 取り消しの完了が同期的に走って次の取得が始まっても、要求の優先順（予約した順）のとおりに始める
    [Fact]
    public void StartsFetchesInPriorityOrderEvenWhenCancellationCompletesSynchronously()
    {
        using var harness = new Harness(maxConcurrent: 3);
        harness.Request([A, B]);

        // A は外れて取り消され、C・D が新たに要る。同時取得の枠は A の取り消しで 1 つ空く
        harness.Request([B, C, D]);

        Assert.Equal([A, B, C, D], harness.Fetched);
    }

    [Fact]
    public void ServesTheDecodedImageAndRaisesTileLoaded()
    {
        using var harness = new Harness();
        harness.Request([A]);

        harness.Complete(A, [7, 8]);

        Assert.True(harness.Store.TryGet(A, out var image));
        Assert.Equal([7, 8], image.Data);
        Assert.Equal(1, harness.LoadedCount);
        Assert.False(harness.Store.IsBusy);
    }

    [Fact]
    public void DoesNotFetchTilesAlreadyLoadedOrInFlight()
    {
        using var harness = new Harness();
        harness.Request([A, B]);
        harness.Complete(A, [1]);

        harness.Request([A, B, C]);

        Assert.Equal([A, B, C], harness.Fetched);
    }

    [Fact]
    public void CancelsFetchesNoLongerWantedWithoutCountingThemAsFailures()
    {
        using var harness = new Harness(maxConcurrent: 2);
        harness.Request([A, B]);

        harness.Request([B, C]);

        Assert.True(harness.IsCanceled(A));
        Assert.False(harness.IsCanceled(B));
        Assert.Empty(harness.Failures);
        // 取り消した A は、空いた枠で次の C に譲る
        Assert.Equal([A, B, C], harness.Fetched);
        Assert.False(harness.Store.TryGet(A, out _));
    }

    [Fact]
    public void FetchesAgainATileThatWasCanceledAndIsWantedLater()
    {
        using var harness = new Harness(maxConcurrent: 1);
        harness.Request([A]);
        harness.Request([B]);

        harness.Request([A]);

        Assert.Equal([A, B, A], harness.Fetched);
    }

    [Fact]
    public void RemembersATileThatTheSourceDoesNotHaveAndDoesNotFetchItAgain()
    {
        using var harness = new Harness();
        harness.Request([A]);

        harness.Complete(A, null);
        harness.Request([A]);

        Assert.True(harness.Store.IsAbsent(A));
        Assert.False(harness.Store.TryGet(A, out _));
        Assert.Single(harness.Fetched);
        Assert.Equal(1, harness.LoadedCount);
        Assert.False(harness.Store.IsBusy);
    }

    [Fact]
    public void ReportsAFailureAndRetriesOnlyAfterTheDelay()
    {
        using var harness = new Harness();
        harness.Request([A]);
        var error = new IOException("network");

        harness.Fail(A, error);
        harness.Request([A]);
        harness.Time.Advance(RetryDelay - TimeSpan.FromSeconds(1));
        harness.Request([A]);

        var failure = Assert.Single(harness.Failures);
        Assert.Equal(A, failure.Key);
        Assert.Same(error, failure.Exception);
        Assert.Single(harness.Fetched);

        harness.Time.Advance(TimeSpan.FromSeconds(1));
        harness.Request([A]);

        Assert.Equal([A, A], harness.Fetched);
    }

    // 忙しさ（IsBusy）の変化を追う呼び出し側のために、取得が終わるたびに、結果によらず知らせる
    [Fact]
    public void RaisesFetchCompletedForEveryOutcomeButTileLoadedOnlyWhenTheTileIsAdded()
    {
        using var harness = new Harness(maxConcurrent: 4);
        harness.Request([A, B, C]);

        harness.Complete(A, [1]);
        harness.Complete(B, null);
        harness.Fail(C, new IOException("network"));

        Assert.Equal(3, harness.CompletedCount);
        Assert.Equal(2, harness.LoadedCount);
        Assert.False(harness.Store.IsBusy);
    }

    [Fact]
    public void RaisesFetchCompletedWhenAFetchIsCanceled()
    {
        using var harness = new Harness(maxConcurrent: 1);
        harness.Request([A]);

        harness.Request([B]);

        Assert.Equal(1, harness.CompletedCount);
        Assert.Equal(0, harness.LoadedCount);
    }

    [Fact]
    public void ReportsABrokenImageAsAFailure()
    {
        using var harness = new Harness();
        harness.Request([A]);

        // 空のデータは、テストの復号が壊れた画像として扱う
        harness.Complete(A, []);

        var failure = Assert.Single(harness.Failures);
        Assert.IsType<InvalidDataException>(failure.Exception);
        Assert.False(harness.Store.TryGet(A, out _));
        Assert.Equal(0, harness.LoadedCount);
    }

    // 取得の一覧から外れた時点（IsBusy が偽になった時点）で、失敗はもう数えられている。保存が、この 2 つを続けて読んで完了を判定する
    [Fact]
    public void CountsAFailureBeforeTheStoreStopsBeingBusy()
    {
        using var harness = new Harness();
        harness.Request([A]);
        Assert.Equal(0, harness.Store.FailedCount);

        harness.Fail(A, new IOException("network"));

        Assert.Equal((false, 1), Assert.Single(harness.ObservedAtFailureReport));
        Assert.Equal(1, harness.Store.FailedCount);
    }

    [Fact]
    public void StopsCountingATileOnceItIsFetchedAfterTheRetryDelay()
    {
        using var harness = new Harness();
        harness.Request([A]);
        harness.Fail(A, new IOException("network"));
        harness.Time.Advance(RetryDelay);

        harness.Request([A]);
        harness.Complete(A, [1]);

        Assert.Equal(0, harness.Store.FailedCount);
        Assert.True(harness.Store.TryGet(A, out _));
    }

    [Fact]
    public void KeepsFetchingTheOtherTilesWhenOneFails()
    {
        using var harness = new Harness(maxConcurrent: 1);
        harness.Request([A, B]);

        harness.Fail(A, new IOException("network"));
        harness.Complete(B, [2]);

        Assert.True(harness.Store.TryGet(B, out _));
    }

    [Fact]
    public void TrimDisposesTheLeastRecentlyUsedTilesBeyondTheCapacity()
    {
        using var harness = new Harness(maxConcurrent: 4, capacity: 2);
        harness.Request([A, B, C, D]);
        harness.Complete(A, [1]);
        harness.Complete(B, [2]);
        harness.Complete(C, [3]);
        harness.Complete(D, [4]);
        Assert.True(harness.Store.TryGet(A, out var imageA));
        Assert.True(harness.Store.TryGet(B, out var imageB));
        Assert.True(harness.Store.TryGet(C, out var imageC));
        Assert.True(harness.Store.TryGet(D, out var imageD));

        // 次のフレームで C と D だけを使う
        harness.Store.BeginFrame();
        _ = harness.Store.TryGet(C, out _);
        _ = harness.Store.TryGet(D, out _);
        harness.Store.Trim();

        Assert.Equal(2, harness.Store.Count);
        Assert.True(imageA.Disposed);
        Assert.True(imageB.Disposed);
        Assert.False(imageC.Disposed);
        Assert.False(imageD.Disposed);
    }

    [Fact]
    public void TrimKeepsTheTilesUsedInTheCurrentFrameEvenOverTheCapacity()
    {
        using var harness = new Harness(maxConcurrent: 3, capacity: 1);
        harness.Request([A, B, C]);
        harness.Complete(A, [1]);
        harness.Complete(B, [2]);
        harness.Complete(C, [3]);
        harness.Store.BeginFrame();
        Assert.True(harness.Store.TryGet(A, out var imageA));
        Assert.True(harness.Store.TryGet(B, out var imageB));
        Assert.True(harness.Store.TryGet(C, out var imageC));

        harness.Store.Trim();

        Assert.Equal(3, harness.Store.Count);
        Assert.False(imageA.Disposed || imageB.Disposed || imageC.Disposed);
    }

    [Fact]
    public void DisposeCancelsFetchesAndDisposesTheImages()
    {
        var harness = new Harness();
        harness.Request([A, B]);
        harness.Complete(A, [1]);
        Assert.True(harness.Store.TryGet(A, out var imageA));

        harness.Dispose();

        Assert.True(imageA.Disposed);
        Assert.True(harness.IsCanceled(B));
        Assert.Equal(0, harness.Store.Count);
    }

    [Fact]
    public void DisposesAnImageThatArrivesAfterDispose()
    {
        var harness = new Harness(observeCancellation: false);
        harness.Request([A]);
        harness.Dispose();

        harness.Complete(A, [1]);

        Assert.Equal(0, harness.Store.Count);
        Assert.Equal(0, harness.LoadedCount);
    }

    // 1 件目の取得を始めている間に破棄されると、2 件目は予約されたまま始まらない
    [Fact]
    public void IsNotBusyAfterDisposeEvenWhenAReservedFetchNeverStarted()
    {
        var fetched = new List<TileKey>();
        Action disposeStore = () => { };
        using var store = new TileImageStore<FakeImage>(
            (key, cancellationToken) =>
            {
                fetched.Add(key);
                disposeStore();
                return Task.FromCanceled<byte[]?>(cancellationToken);
            },
            data => new FakeImage(data),
            (_, _) => { },
            maxConcurrent: 2,
            capacity: 10,
            RetryDelay,
            new ManualTimestampProvider());
        disposeStore = store.Dispose;

        store.Request([A, B]);

        Assert.Equal([A], fetched);
        Assert.False(store.IsBusy);
    }

    [Fact]
    public void IgnoresRequestsAfterDispose()
    {
        var harness = new Harness();
        harness.Dispose();

        harness.Request([A]);

        Assert.Empty(harness.Fetched);
    }

    // 複数のスレッドから要求し続けても、同時取得数の上限を守り、例外や失敗を出さず、取り消しを失敗にしない
    [Fact]
    public async Task KeepsTheConcurrencyLimitAndReportsNoFailureUnderConcurrentRequests()
    {
        const int MaxConcurrent = 3;
        var active = 0;
        var maxActive = 0;
        var failures = 0;
        using var store = new TileImageStore<FakeImage>(
            async (key, cancellationToken) =>
            {
                var now = Interlocked.Increment(ref active);
                int seen;
                while (now > (seen = Volatile.Read(ref maxActive)) && Interlocked.CompareExchange(ref maxActive, now, seen) != seen)
                {
                }

                try
                {
                    await Task.Delay(1, cancellationToken).ConfigureAwait(false);
                    return [1];
                }
                finally
                {
                    Interlocked.Decrement(ref active);
                }
            },
            data => new FakeImage(data),
            (_, _) => Interlocked.Increment(ref failures),
            MaxConcurrent,
            capacity: 16,
            RetryDelay,
            TimeProvider.System);
        var keys = Enumerable.Range(0, 40).Select(x => new TileKey(6, x, 0)).ToArray();

        var workers = Enumerable.Range(0, 4).Select(worker => Task.Run(() =>
        {
            for (var i = 0; i < 300; i++)
            {
                // 要る一覧を、スレッドと回ごとにずらして頻繁に入れ替える（一覧に残るもの・外れるものが混ざる）
                var start = ((i * 7) + (worker * 13)) % keys.Length;
                var count = 1 + ((i + worker) % 11);
                store.Request([.. Enumerable.Range(start, count).Select(index => keys[index % keys.Length])]);
                store.BeginFrame();
                foreach (var key in keys.Take(8))
                {
                    _ = store.TryGet(key, out _);
                }

                store.Trim();
            }
        }));
        await Task.WhenAll(workers);
        store.Request([]);
        await Task.Delay(100);

        Assert.InRange(maxActive, 1, MaxConcurrent);
        Assert.Equal(0, failures);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void RejectsANonPositiveConcurrencyOrCapacity(int maxConcurrent, int capacity)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new Harness(maxConcurrent, capacity));
}
