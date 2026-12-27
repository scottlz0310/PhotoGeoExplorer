using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// ラスタのタイルを描く背景（#389 順序 3）。どのタイルをどこへ描くかは <see cref="RasterTilePlanner"/>、
/// タイルの取得と保管は <see cref="TileImageStore{TImage}"/> が決め、ここは描画と、描画の完了・待機の通知だけを持つ。
/// </summary>
/// <remarks>
/// 描画は UI スレッド。取得したタイルは任意のスレッドで加わり、<see cref="Invalidated"/> で描き直しを求める。
/// タイルは論理ピクセルの座標へ描く（画素密度の高い画面では、現行と同じく標準の階層のタイルを引き伸ばす）。
/// </remarks>
internal sealed class SkiaRasterBackground : ISkiaMapBackground
{
    // 取得できていないタイルの下地。タイルが届くと、この上へ描かれる
    private static readonly SKColor MissingTileColor = new(0xE8, 0xE8, 0xE8);

    // 描く前に残しておく復号済みタイルの数の目安（1 枚 256 KB で約 100 MB）
    private const int DecodedTileCapacity = 400;

    // 失敗したタイルを再び取得するまでの待ち。通信の障害の間、同じタイルへ要求を繰り返さない
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    // 傾いた地図で、隣のタイルと重ねる幅（地面の上の物理ピクセル）
    private const double TiltedTileOverlapPixels = 0.25;

    private readonly RasterTilePlanner _planner;
    private readonly TileImageStore<SKImage> _store;
    private readonly SKPaint _paint = new() { IsAntialias = false };
    private readonly SkiaPlane _plane = new();
    private readonly SKSamplingOptions _sampling = new(SKFilterMode.Linear, SKMipmapMode.None);
    private IDisposable? _owned;
    private MapViewState _lastView;
    private bool _lastPlanComplete;
    private int _dirty;
    private int _busy;
    private bool _disposed;

    /// <param name="sourceType">この背景が表示する地図の種類</param>
    /// <param name="attributionText">表示中の帰属表示の文言</param>
    /// <param name="minLevel">配信元が提供する最小の階層</param>
    /// <param name="maxLevel">配信元が提供する最大の階層</param>
    /// <param name="maxConcurrent">同時に取得するタイルの数</param>
    /// <param name="fetch">タイルの画像データを取得する。提供範囲外（無い）なら <see langword="null"/>、失敗は例外</param>
    /// <param name="reportFailure">取得・復号の失敗の通知。任意のスレッドから呼ばれる</param>
    /// <param name="owned">取得に使う資源。この背景を破棄したとき、取り消した取得がすべて終わってから破棄する</param>
    /// <param name="timeProvider">失敗の時刻を測る時計</param>
    internal SkiaRasterBackground(
        MapTileSourceType sourceType,
        string attributionText,
        int minLevel,
        int maxLevel,
        int maxConcurrent,
        Func<TileKey, CancellationToken, Task<byte[]?>> fetch,
        Action<TileKey, Exception> reportFailure,
        IDisposable? owned = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(attributionText);
        ArgumentNullException.ThrowIfNull(fetch);
        ArgumentNullException.ThrowIfNull(reportFailure);

        SourceType = sourceType;
        AttributionText = attributionText;
        _owned = owned;
        _planner = new RasterTilePlanner(minLevel, maxLevel);
        _store = new TileImageStore<SKImage>(
            fetch,
            DecodeImage,
            reportFailure,
            maxConcurrent,
            DecodedTileCapacity,
            RetryDelay,
            timeProvider ?? TimeProvider.System);
        _store.TileLoaded += OnTileLoaded;
        _store.FetchCompleted += OnFetchCompleted;
    }

    public MapTileSourceType SourceType { get; }

    public string AttributionText { get; }

    public bool IsBusy => _store.IsBusy;

    /// <summary>取得や復号に失敗して、まだ手元に無いタイルの数。保存が、欠けた画像を作らずに失敗するために使う。</summary>
    internal int FailureCount => _store.FailedCount;

    public event EventHandler? BusyChanged;

    public event EventHandler? Invalidated;

    public event EventHandler? FrameRendered;

    public void Draw(SKCanvas canvas, MapViewState view, double pixelDensity, MapZooming? zooming = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (view != _lastView)
        {
            _lastView = view;
            Volatile.Write(ref _dirty, 1);
        }

        _store.BeginFrame();
        canvas.Clear(MissingTileColor);
        var plan = _planner.Plan(view, HasTile);

        // 拡大・縮小の途中は、描く視点（途中の階層）のタイルを要求しない。行き先が分かれば、その視点のタイルだけを要求する。
        // 届いたものは、途中の描画の代わりにもなる。回すだけなら階層は変わらず、途中の角度でだけ見えるタイルがあるので、両方を要求する。行き先が分からない間は要る一覧を変えず（始まる前の視点の取得は続く）、止まった後の描画で要求する
        var requests = zooming switch
        {
            null => plan.Requests,
            { Destination: { } destination } when destination.Resolution == view.Resolution
                => [.. plan.Requests.Union(_planner.Plan(destination, HasTile).Requests)],
            { Destination: { } destination } => _planner.Plan(destination, HasTile).Requests,
            _ => null
        };
        if (requests is not null)
        {
            _store.Request(requests);
        }

        NotifyBusyIfChanged();

        var tiles = new List<(SKImage Image, SKRect Source, SKRect Destination)>(plan.Draws.Count);
        foreach (var draw in plan.Draws)
        {
            if (_store.TryGet(draw.Source, out var image))
            {
                tiles.Add((image, ToRect(draw.SourceRect), SnapToPixels(draw.Destination, pixelDensity)));
            }
        }

        // タイルの置き先は、北を上にして真上から見た表示面の位置
        var matrix = SkiaPlane.ToMatrix(
            MapViewProjection.GroundToScreen(view) * PlaneTransform.Translation(-view.WidthDip / 2, -view.HeightDip / 2));
        if (view.Pitch == 0)
        {
            _plane.Release();
            DrawTiles(canvas, matrix, tiles);
        }
        else
        {
            var overlap = (float)(TiltedTileOverlapPixels / pixelDensity);

            // 遠近をつけると、隣のタイルと共有する辺でも、タイルごとの丸めの差で下地が見えることがある。見て分からない幅だけ重ねる
            var overlapping = tiles.ConvertAll(tile => tile with { Destination = SKRect.Inflate(tile.Destination, overlap, overlap) });
            _plane.Draw(canvas, view, pixelDensity, target => DrawTiles(target, matrix, overlapping));
        }

        _lastPlanComplete = plan.IsComplete;
        _store.Trim();
    }

    public void OnFramePainted()
    {
        if (_lastPlanComplete && Interlocked.Exchange(ref _dirty, 0) == 1)
        {
            FrameRendered?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _store.TileLoaded -= OnTileLoaded;
        _store.FetchCompleted -= OnFetchCompleted;
        _store.FetchCompleted += OnFetchCompletedAfterDispose;
        _store.Dispose();
        DisposeOwnedWhenIdle();
        _paint.Dispose();
        _plane.Dispose();
    }

    private void OnFetchCompletedAfterDispose(object? sender, EventArgs e) => DisposeOwnedWhenIdle();

    // 取得の途中で通信やキャッシュを破棄すると、書き込み中の取得は失敗としてログに残り、順番待ちの取得は取り消しても終わらなくなる
    private void DisposeOwnedWhenIdle()
    {
        if (!_store.IsBusy)
        {
            Interlocked.Exchange(ref _owned, null)?.Dispose();
        }
    }

    private void DrawTiles(SKCanvas canvas, SKMatrix matrix, List<(SKImage Image, SKRect Source, SKRect Destination)> tiles)
    {
        canvas.Save();
        canvas.Concat(matrix);
        foreach (var (image, source, destination) in tiles)
        {
            canvas.DrawImage(image, source, destination, _sampling, _paint);
        }

        canvas.Restore();
    }

    private bool HasTile(TileKey key) => _store.TryGet(key, out _);

    private static SKImage? DecodeImage(byte[] data)
    {
        using var bitmap = TileImageDecoder.Decode(data);
        if (bitmap is null)
        {
            return null;
        }

        // 画像が画素を共有できるように、変更できない状態にしてから渡す（コピーしない）
        bitmap.SetImmutable();
        return SKImage.FromBitmap(bitmap);
    }

    private static SKRect ToRect(TileRect rect)
        => SKRect.Create((float)rect.Left, (float)rect.Top, (float)rect.Width, (float)rect.Height);

    // 画素の途中から描くと、等倍でも補間がかかってぼやける。辺ごとに物理ピクセルへ丸める（隣のタイルと共有する辺は同じ値になり、隙間が空かない）
    private static SKRect SnapToPixels(TileRect rect, double pixelDensity)
    {
        float Snap(double value) => (float)(Math.Round(value * pixelDensity) / pixelDensity);

        return new SKRect(Snap(rect.Left), Snap(rect.Top), Snap(rect.Left + rect.Width), Snap(rect.Top + rect.Height));
    }

    private void OnTileLoaded(object? sender, EventArgs e)
    {
        Volatile.Write(ref _dirty, 1);
        Invalidated?.Invoke(this, EventArgs.Empty);
    }

    private void OnFetchCompleted(object? sender, EventArgs e) => NotifyBusyIfChanged();

    private void NotifyBusyIfChanged()
    {
        var busy = _store.IsBusy ? 1 : 0;
        if (Interlocked.Exchange(ref _busy, busy) != busy)
        {
            BusyChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
