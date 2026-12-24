namespace PhotoGeoExplorer.Services.AreaNames;

/// <summary>
/// 読み込んだ地域データを、都道府県単位で保持する（LRU）。字地名の判定と境界の表示で、同じデータを二重に読まないために共有する
/// </summary>
internal sealed class AreaDatasetCache
{
    internal const int DefaultCapacity = 4;

    private readonly IAreaDataSource _dataSource;
    private readonly int _capacity;
    private readonly object _lock = new();

    // 読み込み済みのデータ（LRU）と、進行中の読み込みは分けて持つ。
    // 進行中の読み込みを LRU の追い出しの対象にすると、同じ都道府県を二重に読むことになる
    private readonly Dictionary<string, AreaDataset> _loaded = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _recentlyUsed = new();
    private readonly Dictionary<string, Task<AreaDataset?>> _loading = new(StringComparer.Ordinal);

    // データの変更で破棄した後に、変更前から続いていた読み込みの結果を保存しないための世代
    private int _generation;

    public AreaDatasetCache(IAreaDataSource dataSource, int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);

        _dataSource = dataSource ?? throw new ArgumentNullException(nameof(dataSource));
        _capacity = capacity;
        _dataSource.DataChanged += OnDataChanged;
    }

    /// <summary>
    /// 地域データが追加・置換・削除され、保持していたデータを破棄した
    /// </summary>
    public event EventHandler? Invalidated;

    /// <returns>その都道府県のデータが導入されていなければ null</returns>
    /// <exception cref="IOException">データを読めなかった</exception>
    public async Task<AreaDataset?> GetAsync(string prefectureCode, CancellationToken cancellationToken)
    {
        Task<AreaDataset?> loading;
        lock (_lock)
        {
            if (_loaded.TryGetValue(prefectureCode, out var loaded))
            {
                _recentlyUsed.Remove(prefectureCode);
                _recentlyUsed.AddFirst(prefectureCode);
                return loaded;
            }

            if (!_loading.TryGetValue(prefectureCode, out loading!))
            {
                loading = LoadAndStoreAsync(prefectureCode, _generation);

                // 同期的に完了した読み込みは、この時点で結果の保存まで済んでいる
                if (!loading.IsCompleted)
                {
                    _loading[prefectureCode] = loading;
                }
            }
        }

        return await loading.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    // 呼び出し元のキャンセルでは止めない（他の呼び出しと共有するため）。
    // 導入されていない（null）・失敗した読み込みは保持しない（後から導入されたデータを読めるようにするため）
    private async Task<AreaDataset?> LoadAndStoreAsync(string prefectureCode, int generation)
    {
        AreaDataset? dataset = null;
        try
        {
            dataset = await _dataSource.LoadAsync(prefectureCode, CancellationToken.None).ConfigureAwait(false);
            return dataset;
        }
        finally
        {
            lock (_lock)
            {
                // 破棄済みなら何も保存しない。_loading には、破棄後に始まった同じ県の読み込みが入っていることがある
                if (generation == _generation)
                {
                    _loading.Remove(prefectureCode);
                }

                if (generation == _generation && dataset is not null)
                {
                    _loaded[prefectureCode] = dataset;
                    _recentlyUsed.AddFirst(prefectureCode);
                    while (_recentlyUsed.Count > _capacity)
                    {
                        _loaded.Remove(_recentlyUsed.Last!.Value);
                        _recentlyUsed.RemoveLast();
                    }
                }
            }
        }
    }

    private void OnDataChanged(object? sender, EventArgs e)
    {
        lock (_lock)
        {
            _generation++;
            _loaded.Clear();
            _recentlyUsed.Clear();
            _loading.Clear();
        }

        Invalidated?.Invoke(this, EventArgs.Empty);
    }
}
