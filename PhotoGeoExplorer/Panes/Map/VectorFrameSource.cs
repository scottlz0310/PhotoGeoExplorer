using System;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoMapStudio.Rendering;
using SkiaSharp;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// ベクタータイルを、表示範囲全体の 1 枚の画像として描く部分（OpenFreeMap）。描画エンジンに依存せず、
/// 視点の要求を受けて背景スレッドで描き、描けた画像を UI スレッドで <c>showFrame</c> へ渡す。画像をどう表示するかは呼び出し側が決める。
/// </summary>
internal sealed class VectorFrameSource : IDisposable
{
    /// <summary>
    /// 描画元とスタイルの識別子。値が違う画像どうしは互いの代わりに表示できない。スタイルの見た目を変えたら版を上げる。
    /// </summary>
    internal const string SourceKey = "openfreemap-vector:1";

    /// <summary>
    /// 地図で選べるズームレベルの上限。現行の既定（OpenStreetMap のラスタ）の上限と同じにして、操作の範囲を変えない。
    /// </summary>
    internal const int MaxZoomLevel = 19;

    // 並列の帯の数。最良値はコア数に近く、多すぎると遅くなる（設計合意 #295）
    private static readonly int DefaultBandCount = Math.Clamp(Environment.ProcessorCount, 1, 8);

    private readonly IVectorMapRenderer _renderer;
    private readonly ViewExtentRenderCoordinator<SKImage> _coordinator;
    private readonly ViewExtentPrefetchScheduler? _prefetchScheduler;
    private bool _wasIncomplete;

    /// <param name="renderer">描画エンジン。このソースが所有し、破棄のときに（<see cref="IDisposable"/> なら）破棄する。</param>
    /// <param name="tryPostToUi">処理を UI スレッドへ渡す。渡せなかったら false。</param>
    /// <param name="showFrame">UI スレッドで呼ばれ、画像を表示へ反映する。受け取った参照は呼び出された側が解放する。</param>
    /// <param name="prefetcher">
    /// 操作が止まったときに、中心付近のタイルを先に取得・デコードする。<paramref name="renderer"/> と同じデコード済みキャッシュを
    /// 共有していること（別のキャッシュへ入れても描画に効かない）。<see langword="null"/> なら事前デコードをしない。
    /// 破棄は <paramref name="renderer"/> の破棄に含まれる前提で、このソースは破棄しない。
    /// </param>
    /// <param name="timeProvider">事前デコードの待ち時間の計測に使う時計。テストで差し替える（<see langword="null"/> なら既定）。</param>
    internal VectorFrameSource(
        IVectorMapRenderer renderer,
        Func<Action, bool> tryPostToUi,
        Action<ViewExtentFrame<SKImage>> showFrame,
        IVectorMapPrefetcher? prefetcher = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(tryPostToUi);
        ArgumentNullException.ThrowIfNull(showFrame);

        _renderer = renderer;
        _coordinator = new ViewExtentRenderCoordinator<SKImage>(RenderAsync, tryPostToUi, showFrame, OnRenderFailed);
        _coordinator.BusyChanged += OnCoordinatorBusyChanged;
        _coordinator.LatestFrameShown += OnCoordinatorLatestFrameShown;
        if (prefetcher is not null)
        {
            _prefetchScheduler = new ViewExtentPrefetchScheduler(
                (request, cancellationToken) => prefetcher.PrefetchAsync(CreatePrefetchRequest(request), cancellationToken),
                () => _coordinator.IsBusy,
                OnPrefetchFailed,
                ViewExtentPrefetchScheduler.DefaultIdleDelay,
                timeProvider);
        }
    }

    /// <summary>描画中、未着手の要求がある、または描いた画像の反映待ちか。待機中は地図画像を保存できない。</summary>
    internal bool IsBusy => _coordinator.IsBusy;

    /// <summary><see cref="IsBusy"/> が変化したとき。任意のスレッドから呼ばれる。</summary>
    internal event EventHandler? BusyChanged;

    /// <summary>最新の要求に対応する画像が <c>showFrame</c> へ渡された直後。UI スレッドで呼ばれる。</summary>
    internal event EventHandler<ViewExtentFrame<SKImage>>? LatestFrameShown;

    /// <summary>描画を要求する。任意のスレッドから呼べ、破棄後は何もしない。</summary>
    internal void Submit(ViewExtentRequest request)
    {
        _coordinator.Submit(request);
        _prefetchScheduler?.Notify(request);
    }

    /// <summary>
    /// 保存用に、指定の要求を確定描画する。表示中の描画には触らない。保存では欠けた地図を黙って書き出さないので、
    /// 欠落タイルがあれば描画側が例外にする。返した画像は呼び出し側が破棄する。
    /// </summary>
    internal async Task<SKImage> RenderCompleteAsync(ViewExtentRequest request, CancellationToken cancellationToken)
    {
        using var result = await _renderer
            .RenderViewAsync(CreateViewRequest(request, allowIncompleteMaps: false), cancellationToken)
            .ConfigureAwait(false);
        return result.TakeImage();
    }

    public void Dispose()
    {
        _coordinator.BusyChanged -= OnCoordinatorBusyChanged;
        _coordinator.LatestFrameShown -= OnCoordinatorLatestFrameShown;
        _prefetchScheduler?.Dispose();
        _coordinator.Dispose();
        (_renderer as IDisposable)?.Dispose();
    }

    /// <summary>
    /// 描画要求を、描画エンジンの入力（緯度経度・連続ズーム・物理ピクセル寸法）へ変換する。
    /// </summary>
    /// <param name="request">表示範囲の描画要求。</param>
    /// <param name="allowIncompleteMaps">
    /// 通信の失敗などで欠けたタイルを許して、取得できたタイルだけで描くか。表示では許し（結果で判別する）、保存では許さない。
    /// </param>
    internal static VectorViewRequest CreateViewRequest(ViewExtentRequest request, bool allowIncompleteMaps)
    {
        ArgumentNullException.ThrowIfNull(request);

        return new VectorViewRequest(
            WebMercator.ToLatitude(request.CenterY),
            WebMercator.ToLongitude(request.CenterX),
            WebMercator.ZoomFromResolution(request.Resolution, request.PixelDensity),
            request.ImageWidth,
            request.ImageHeight)
        {
            // ズームと画像寸法は物理ピクセル。文字・線幅など、スタイルの大きさを画面上（論理ピクセル）で一定にするため、画素密度も伝える
            PixelRatio = request.PixelDensity,
            Bearing = request.View.Bearing,
            Pitch = request.View.Pitch,
            // 傾けた地図の論理ズーム 17 以上でだけ効く。建物の高さを持つ OpenFreeMap 以外の地図は変わらない
            ExtrudeBuildings = true,
            AllowIncompleteMaps = allowIncompleteMaps,
            BandCount = DefaultBandCount,
            ParallelLabels = true,
        };
    }

    /// <summary>
    /// 表示範囲の描画要求を、事前デコードの入力（中心の緯度経度と連続ズーム）へ変換する。
    /// </summary>
    internal static VectorPrefetchRequest CreatePrefetchRequest(ViewExtentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return new VectorPrefetchRequest(
            WebMercator.ToLatitude(request.CenterY),
            WebMercator.ToLongitude(request.CenterX),
            WebMercator.ZoomFromResolution(request.Resolution, request.PixelDensity));
    }

    private async Task<SKImage> RenderAsync(ViewExtentRequest request, CancellationToken cancellationToken)
    {
        using var result = await _renderer
            .RenderViewAsync(CreateViewRequest(request, allowIncompleteMaps: true), cancellationToken)
            .ConfigureAwait(false);
        ReportCompleteness(result);
        return result.TakeImage();
    }

    // 欠けたタイルは白地のまま表示される。気づけるよう、欠けた状態になったときと戻ったときだけ記録する
    // （描画は 1 つずつ逐次に走るので、状態の更新に排他は要らない）
    private void ReportCompleteness(VectorViewResult result)
    {
        if (result.IsComplete == !_wasIncomplete)
        {
            return;
        }

        _wasIncomplete = !result.IsComplete;
        AppLog.Info(result.IsComplete
            ? "The vector map is complete again."
            : $"The vector map has missing tiles (unavailable: {result.UnavailableTileCount}, absent: {result.AbsentTileCount}).");
    }

    private static void OnRenderFailed(ViewExtentRequest request, Exception exception)
        => AppLog.Error("Failed to render the vector map.", exception);

    // 事前デコードは最適化で、失敗しても描画の中で取得・デコードされる。表示は損なわれないので、記録だけ残す
    private static void OnPrefetchFailed(ViewExtentRequest request, Exception exception)
        => AppLog.Error("Failed to prefetch the vector map tiles.", exception);

    private void OnCoordinatorBusyChanged(object? sender, EventArgs e)
        => BusyChanged?.Invoke(this, EventArgs.Empty);

    private void OnCoordinatorLatestFrameShown(object? sender, ViewExtentFrame<SKImage> frame)
        => LatestFrameShown?.Invoke(this, frame);
}
