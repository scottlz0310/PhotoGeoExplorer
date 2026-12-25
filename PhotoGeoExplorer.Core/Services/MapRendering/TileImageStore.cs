using System.Diagnostics.CodeAnalysis;

namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// ラスタ背景のタイルの画像を取得して持つ（#389 順序 3）。描画側は、手元にあるタイルを <see cref="TryGet"/> で引き、
/// 足りないタイルを <see cref="Request"/> で優先順に伝える。取得・復号・保管の詳細は呼び出し側が渡す関数で決め、画像の型は知らない。
/// </summary>
/// <remarks>
/// <para>
/// 取得の要求は、そのたびに「いま要るタイルの順序つきの一覧」で置き換える。一覧から外れた取得は取り消し、
/// 配信元の同時接続の上限（<c>maxConcurrent</c>）を守って先頭から取得する。ズームやパンで要るタイルが変わるたびに、
/// 古い視点のタイルへ通信を割かないため。
/// </para>
/// <para>
/// 画像の破棄は <see cref="Trim"/> だけが行う。描画と <see cref="Trim"/> は同じスレッド（UI スレッド）から呼ぶこと。
/// 描画中の画像が別のスレッドから破棄されないよう、取得の完了（任意のスレッド）では画像を足すだけにしている。
/// </para>
/// <para>
/// タイルが無い（<c>null</c>）と返された場合は、配信元の提供範囲外として覚え、再取得しない。
/// 取得や復号の失敗は <c>reportFailure</c> へ伝え、<c>retryDelay</c> が過ぎるまで同じタイルを再取得しない。
/// </para>
/// </remarks>
/// <typeparam name="TImage">復号した画像。破棄できること</typeparam>
internal sealed class TileImageStore<TImage> : IDisposable
    where TImage : class, IDisposable
{
    private sealed class Entry(TImage image, long lastUsedFrame)
    {
        internal TImage Image { get; } = image;

        internal long LastUsedFrame { get; set; } = lastUsedFrame;
    }

    private readonly Func<TileKey, CancellationToken, Task<byte[]?>> _fetch;
    private readonly Func<byte[], TImage?> _decode;
    private readonly Action<TileKey, Exception> _reportFailure;
    private readonly int _maxConcurrent;
    private readonly int _capacity;
    private readonly TimeSpan _retryDelay;
    private readonly TimeProvider _timeProvider;
    private readonly object _gate = new();
    private readonly Dictionary<TileKey, Entry> _loaded = [];
    private readonly Dictionary<TileKey, CancellationTokenSource> _inFlight = [];
    private readonly HashSet<TileKey> _absent = [];
    private readonly Dictionary<TileKey, long> _failedAt = [];
    private readonly Queue<(TileKey Key, CancellationTokenSource Cancellation)> _startQueue = [];
    private bool _starting;
    private List<TileKey> _wanted = [];
    private long _frame;
    private bool _disposed;

    /// <param name="fetch">タイルの画像データを取得する。提供範囲外（無い）なら <c>null</c>。失敗は例外</param>
    /// <param name="decode">画像データを復号する。壊れていれば <c>null</c>。任意のスレッドから呼ばれる</param>
    /// <param name="reportFailure">取得・復号の失敗の通知。任意のスレッドから呼ばれる</param>
    /// <param name="maxConcurrent">同時に取得するタイルの数。配信元の利用規約の上限以下にする</param>
    /// <param name="capacity">手元に持つ復号済みのタイルの数の目安。<see cref="Trim"/> で、これを超えた分の古いものを破棄する</param>
    /// <param name="retryDelay">失敗したタイルを再び取得するまでの待ち</param>
    /// <param name="timeProvider">失敗の時刻を測る時計</param>
    internal TileImageStore(
        Func<TileKey, CancellationToken, Task<byte[]?>> fetch,
        Func<byte[], TImage?> decode,
        Action<TileKey, Exception> reportFailure,
        int maxConcurrent,
        int capacity,
        TimeSpan retryDelay,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        ArgumentNullException.ThrowIfNull(decode);
        ArgumentNullException.ThrowIfNull(reportFailure);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrent, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(retryDelay, TimeSpan.Zero);
        _fetch = fetch;
        _decode = decode;
        _reportFailure = reportFailure;
        _maxConcurrent = maxConcurrent;
        _capacity = capacity;
        _retryDelay = retryDelay;
        _timeProvider = timeProvider;
    }

    /// <summary>タイルが 1 枚、手元に加わった（または提供範囲外と分かった）とき。任意のスレッドから呼ばれる。</summary>
    internal event EventHandler? TileLoaded;

    /// <summary>
    /// 取得が 1 件終わったとき（手元に加わった・提供範囲外と分かった・失敗・取り消しのどれでも）。<see cref="IsBusy"/> の変化を追うために使う。
    /// 任意のスレッドから呼ばれる。
    /// </summary>
    internal event EventHandler? FetchCompleted;

    /// <summary>取得中、または取得を待っているタイルがあるか。</summary>
    internal bool IsBusy
    {
        get
        {
            lock (_gate)
            {
                return _inFlight.Count > 0 || _wanted.Count > 0;
            }
        }
    }

    /// <summary>
    /// 取得に失敗して、再び取得するのを待っているタイルの数（後で取得できた分は含まない）。失敗の記録は、取得中の一覧から外れるのと同じ臨界区間で確定するので、
    /// <see cref="IsBusy"/> が偽になった時点で、その失敗は必ずここに数えられている。
    /// </summary>
    internal int FailedCount
    {
        get
        {
            lock (_gate)
            {
                return _failedAt.Count;
            }
        }
    }

    /// <summary>手元の復号済みタイルの数。</summary>
    internal int Count
    {
        get
        {
            lock (_gate)
            {
                return _loaded.Count;
            }
        }
    }

    /// <summary>
    /// 手元の画像を返す。返した画像は、次の <see cref="Trim"/> まで破棄されない（そのフレームで使ったものとして覚える）。
    /// </summary>
    internal bool TryGet(TileKey key, [NotNullWhen(true)] out TImage? image)
    {
        lock (_gate)
        {
            if (_loaded.TryGetValue(key, out var entry))
            {
                entry.LastUsedFrame = _frame;
                image = entry.Image;
                return true;
            }
        }

        image = null;
        return false;
    }

    /// <summary>配信元の提供範囲外と分かっているタイルか。</summary>
    internal bool IsAbsent(TileKey key)
    {
        lock (_gate)
        {
            return _absent.Contains(key);
        }
    }

    /// <summary>
    /// 新しいフレームを始める。<see cref="TryGet"/> で引いた画像は、このフレームのうちは <see cref="Trim"/> で破棄されない。
    /// </summary>
    internal void BeginFrame()
    {
        lock (_gate)
        {
            _frame++;
        }
    }

    /// <summary>
    /// いま要るタイルを、優先順（先頭が最優先）で伝える。前の一覧にあって今回の一覧に無い取得は取り消す。
    /// 手元にあるタイル・提供範囲外のタイル・取得中のタイル・失敗の待ちの途中のタイルは取得しない。
    /// </summary>
    internal void Request(IReadOnlyList<TileKey> wanted)
    {
        ArgumentNullException.ThrowIfNull(wanted);

        List<CancellationTokenSource> cancellations;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _wanted = [.. wanted.Where(key => NeedsFetch(key))];
            var wantedSet = _wanted.ToHashSet();
            cancellations = [.. _inFlight.Where(pair => !wantedSet.Contains(pair.Key)).Select(pair => pair.Value)];
            ReserveStarts();
        }

        // 取り消しは、登録されたコールバックを同期的に走らせる。取得の完了が gate を取り直すため、gate の外で行う。
        // 取り消しの完了の中で新たに始める取得は、ここで予約した取得の後ろに積まれる
        foreach (var cancellation in cancellations)
        {
            cancellation.Cancel();
        }

        StartReserved();
    }

    /// <summary>
    /// 持つ数が目安（<c>capacity</c>）を超えていれば、古く使われたタイルから破棄する。直前のフレームで使ったものは残す。
    /// 描画と同じスレッドから呼ぶ。
    /// </summary>
    internal void Trim()
    {
        lock (_gate)
        {
            var excess = _loaded.Count - _capacity;
            if (excess <= 0)
            {
                return;
            }

            var evict = _loaded
                .Where(pair => pair.Value.LastUsedFrame != _frame)
                .OrderBy(pair => pair.Value.LastUsedFrame)
                .Take(excess)
                .ToList();
            foreach (var (key, entry) in evict)
            {
                _loaded.Remove(key);
                entry.Image.Dispose();
            }
        }
    }

    /// <summary>
    /// 手元の画像を破棄し、取得を取り消す。取り消した取得の終わりは待たない。取得が使う資源は、<see cref="IsBusy"/> が偽になってから破棄すること
    /// （終わるたびに <see cref="FetchCompleted"/> で知らせる）。
    /// </summary>
    public void Dispose()
    {
        List<CancellationTokenSource> cancellations;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _wanted = [];
            // 予約しただけで始めていない取得は、終わりの処理が来ない。残すと IsBusy が偽に戻らない
            foreach (var (key, _) in _startQueue)
            {
                _inFlight.Remove(key);
            }

            _startQueue.Clear();
            cancellations = [.. _inFlight.Values];
            foreach (var entry in _loaded.Values)
            {
                entry.Image.Dispose();
            }

            _loaded.Clear();
        }

        foreach (var cancellation in cancellations)
        {
            cancellation.Cancel();
        }
    }

    // gate の中で呼ぶ
    private bool NeedsFetch(TileKey key)
    {
        if (_loaded.ContainsKey(key) || _absent.Contains(key))
        {
            return false;
        }

        return !_failedAt.TryGetValue(key, out var failedAt) || _timeProvider.GetElapsedTime(failedAt) >= _retryDelay;
    }

    // gate の中で呼ぶ。もう要らなくなったものを一覧から外し、空きの分だけ先頭から取得を予約して、開始の待ち行列へ積む。
    // 予約と待ち行列への追加を同じ臨界区間で行うので、複数のスレッドや入れ子の完了からでも、予約した順に始まる。
    // 取得中のタイルは一覧に残す（取り消し中に再び要るようになったとき、取り消しの終わりで取得し直すため）
    private void ReserveStarts()
    {
        _wanted.RemoveAll(NotNeeded);
        var reserved = new HashSet<TileKey>();
        foreach (var key in _wanted)
        {
            if (_inFlight.Count >= _maxConcurrent)
            {
                break;
            }

            if (_inFlight.ContainsKey(key))
            {
                continue;
            }

            // 破棄しない。リンクもタイマーも持たないので解放するものがなく、取り消し（gate の外）との競合で破棄済みを取り消さないため
            var cancellation = new CancellationTokenSource();
            _inFlight[key] = cancellation;
            _startQueue.Enqueue((key, cancellation));
            reserved.Add(key);
        }

        _wanted.RemoveAll(reserved.Contains);
    }

    private bool NotNeeded(TileKey key) => !NeedsFetch(key);

    // 予約した取得を、待ち行列の順に始める。取得が同期的に完了すると、完了の中で次の取得が予約されて、この関数が入れ子で呼ばれる。
    // 入れ子の呼び出しは何もせず戻り、外側の 1 本の繰り返しが、積まれた順に始める
    private void StartReserved()
    {
        lock (_gate)
        {
            if (_starting)
            {
                return;
            }

            _starting = true;
        }

        try
        {
            while (true)
            {
                (TileKey Key, CancellationTokenSource Cancellation) next;
                lock (_gate)
                {
                    if (!_startQueue.TryDequeue(out next))
                    {
                        _starting = false;
                        return;
                    }
                }

                _ = FetchAsync(next.Key, next.Cancellation);
            }
        }
        catch
        {
            lock (_gate)
            {
                _starting = false;
            }

            throw;
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "どの失敗も reportFailure へ伝え、そのタイルだけを再試行の待ちにする。1 枚の失敗で他のタイルの取得を止めない。")]
    private async Task FetchAsync(TileKey key, CancellationTokenSource cancellation)
    {
        TImage? image = null;
        var absent = false;
        Exception? failure = null;
        try
        {
            var data = await _fetch(key, cancellation.Token).ConfigureAwait(false);
            if (data is null)
            {
                absent = true;
            }
            else
            {
                image = _decode(data) ?? throw new InvalidDataException($"The map tile image is broken: {key}.");
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // 要る一覧から外れた、または破棄された取得。失敗ではない
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        var loaded = Complete(key, image, absent, failure);
        if (failure is not null)
        {
            _reportFailure(key, failure);
        }

        if (loaded)
        {
            TileLoaded?.Invoke(this, EventArgs.Empty);
        }

        FetchCompleted?.Invoke(this, EventArgs.Empty);
    }

    // 取得の結果を反映して、空いた枠で次の取得を始める。TileLoaded を知らせるべきなら true
    private bool Complete(TileKey key, TImage? image, bool absent, Exception? failure)
    {
        var changed = false;
        lock (_gate)
        {
            _inFlight.Remove(key);
            if (image is not null)
            {
                if (_disposed)
                {
                    image.Dispose();
                }
                else
                {
                    _failedAt.Remove(key);
                    _loaded[key] = new Entry(image, _frame);
                    changed = true;
                }
            }
            else if (absent && !_disposed)
            {
                _absent.Add(key);
                changed = true;
            }
            else if (failure is not null && !_disposed)
            {
                _failedAt[key] = _timeProvider.GetTimestamp();
            }

            if (!_disposed)
            {
                ReserveStarts();
            }
        }

        StartReserved();
        return changed;
    }
}
