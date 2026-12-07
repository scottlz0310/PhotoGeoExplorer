using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Mapsui;
using Mapsui.Extensions;
using Mapsui.Layers;
using Mapsui.Rendering;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoMapStudio.Rendering;
using SkiaSharp;

namespace PhotoGeoExplorer.Panes.Map.MapsuiAdapter;

/// <summary>
/// ベクタータイルを表示範囲全体の 1 枚の画像として描く背景（OpenFreeMap）。視点が変わるたびに描画を要求し、
/// 描けた画像を <see cref="ViewExtentImageLayer"/> へ載せる。操作中は直前の画像が視点に追従する。
/// </summary>
/// <remarks>
/// <see cref="Attach"/> を呼ぶまでは描かない。Mapsui はアニメーション中の視点変更を UI スレッド以外で通知するため、
/// 通知の処理では XAML に触らず、画素密度は呼び出し側が渡す取得関数（任意のスレッドから呼べること）で読む。
/// </remarks>
internal sealed class VectorMapBackground : IMapsuiBackground
{
    // Mapsui はズームの段階（解像度の一覧）をタイルレイヤーのスキーマから得る。ベクター背景のレイヤーにはスキーマが無く、
    // 一覧が空だとズームレベルでの移動（写真を選んだときの ZoomToLevel）が効かず、視点の解像度が 0 のまま何も描けない
    private readonly double[] _zoomResolutions = WebMercator.ZoomLevelResolutions(VectorFrameSource.MaxZoomLevel);

    // ズームの上下限も、レイヤーからは決まらない（ベクター背景のレイヤーの範囲は直前に描いた 1 枚で、描画の前は何も無い）。
    // 上下限が無いと、ホイールやピンチで際限なく拡大・縮小できる。Mapsui がタイルレイヤーのスキーマの解像度から導く値
    // （最小＝最後の段階の半分、最大＝最初の段階）と同じにして、ラスタ（OpenStreetMap）と操作の範囲を揃える
    private readonly MMinMax _zoomBounds;

    // パンの範囲も、レイヤーからは決まらない。Mapsui はレイヤーの範囲から自動で決めるが、ベクター背景のレイヤーの範囲は
    // 直前に描いた 1 枚（＝表示範囲）で、実行中に背景を切り替えた後は、パンできる範囲が視点の中心の 1 点（Min = Max）になり、
    // 何をしてもパンできなくなる（実機で確認）。世界全体を明示して、レイヤーに依存させない。ズームの上下限と同じく、
    // 自分が設定した値のときだけ破棄で戻す（背景の差し替えで、新しい背景の設定を消さない）
    private readonly MRect _panBounds = new(
        -WebMercator.HalfWorldExtent,
        -WebMercator.HalfWorldExtent,
        WebMercator.HalfWorldExtent,
        WebMercator.HalfWorldExtent);

    private readonly ViewExtentImageLayer _layer;
    private readonly VectorFrameSource _source;
    private readonly Lock _renderStateGate = new();
    private Mapsui.Map? _map;
    private Func<double>? _getPixelDensity;
    private ViewExtentRequest? _latestSubmittedRequest;
    private ViewExtentRequest? _shownLatestRequest;
    private long _shownLatestGeneration;
    private long _notifiedGeneration;
    private bool _disposed;

    /// <param name="renderer">描画エンジン。この背景が所有し、破棄のときに（<see cref="IDisposable"/> なら）破棄する。</param>
    /// <param name="tryPostToUi">処理を UI スレッドへ渡す。渡せなかったら false。</param>
    /// <param name="prefetcher">
    /// 操作が止まったときに、中心付近のタイルを先に取得・デコードする。<paramref name="renderer"/> と同じデコード済みキャッシュを
    /// 共有していること（別のキャッシュへ入れても描画に効かない）。<see langword="null"/> なら事前デコードをしない。
    /// 破棄は <paramref name="renderer"/> の破棄に含まれる前提で、この背景は破棄しない。
    /// </param>
    /// <param name="timeProvider">事前デコードの待ち時間の計測に使う時計。テストで差し替える（<see langword="null"/> なら既定）。</param>
    /// <param name="sourceType">描画対象のベクター背景</param>
    internal VectorMapBackground(
        IVectorMapRenderer renderer,
        Func<Action, bool> tryPostToUi,
        IVectorMapPrefetcher? prefetcher = null,
        TimeProvider? timeProvider = null,
        MapTileSourceType sourceType = MapTileSourceType.OpenFreeMapVector)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(tryPostToUi);

        _zoomBounds = new MMinMax(_zoomResolutions[^1] / 2, _zoomResolutions[0]);
        _layer = new ViewExtentImageLayer("VectorMapBackground");
        Layers = [_layer.Layer];
        SourceType = sourceType;
        AttributionText = string.Join(' ', MapBackgroundCatalog.Get(sourceType).AttributionLinks.Select(link => link.Text));
        _source = new VectorFrameSource(renderer, tryPostToUi, _layer.Show, prefetcher, timeProvider);
        _source.BusyChanged += OnSourceBusyChanged;
        _source.LatestFrameShown += OnSourceLatestFrameShown;
    }

    public IReadOnlyList<ILayer> Layers { get; }

    public MapTileSourceType SourceType { get; }

    public string AttributionText { get; }

    public bool IsBusy => _source.IsBusy;

    public event EventHandler? BusyChanged;

    public event EventHandler? FrameRendered;

    /// <summary>
    /// 地図の視点の監視を始め、今の視点で最初の描画を要求する。1 回だけ呼べる。
    /// </summary>
    public void Attach(Mapsui.Map map, Func<double> getPixelDensity)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(getPixelDensity);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_map is not null)
        {
            throw new InvalidOperationException("The vector map background is already attached.");
        }

        _map = map;
        _getPixelDensity = getPixelDensity;
        map.Navigator.OverrideResolutions = _zoomResolutions;
        map.Navigator.OverrideZoomBounds = _zoomBounds;
        map.Navigator.OverridePanBounds = _panBounds;
        map.Navigator.ViewportChanged += OnViewportChanged;
        SubmitCurrentViewport();
    }

    public void OnPixelDensityChanged() => SubmitCurrentViewport();

    public Action? BeginMapRender(Viewport viewport, IReadOnlyList<ILayer> layers, RenderService renderService)
    {
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(renderService);

        if (_disposed
            || _map is not { } map
            || _getPixelDensity is not { } getPixelDensity
            || !ContainsLayer(layers, _layer.Layer)
            || !MatchesCurrentViewport(map, viewport))
        {
            return null;
        }

        if (!ViewExtentRequest.TryCreate(
                viewport.CenterX,
                viewport.CenterY,
                viewport.Resolution,
                viewport.Width,
                viewport.Height,
                getPixelDensity(),
                VectorFrameSource.SourceKey,
                out var renderedRequest))
        {
            return null;
        }

        long generation;
        lock (_renderStateGate)
        {
            if (_shownLatestGeneration <= _notifiedGeneration
                || !MatchesRequest(_latestSubmittedRequest, renderedRequest)
                || !MatchesRequest(_shownLatestRequest, renderedRequest))
            {
                return null;
            }

            generation = _shownLatestGeneration;
        }

        return () => CompleteMapRender(generation, renderedRequest, viewport);
    }

    /// <summary>
    /// PNG 保存用のレイヤーを、指定のビューポートと密度で確定描画する。表示中のレイヤーには触らない。
    /// </summary>
    public async Task<IMapExportLayers> CreateExportLayersAsync(
        Viewport viewport,
        float pixelDensity,
        CancellationToken cancellationToken)
    {
        if (!ViewExtentRequest.TryCreate(
                viewport.CenterX,
                viewport.CenterY,
                viewport.Resolution,
                viewport.Width,
                viewport.Height,
                pixelDensity,
                VectorFrameSource.SourceKey,
                out var request))
        {
            throw new ArgumentException("The viewport cannot be rendered.", nameof(viewport));
        }

        var image = await _source.RenderCompleteAsync(request, cancellationToken).ConfigureAwait(false);

        var layer = new ViewExtentImageLayer("VectorMapBackgroundExport");
        layer.Show(new ViewExtentFrame<SKImage>(request, 0, new SharedResource<SKImage>(image)));
        return new ExportLayers(layer);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_map is { } map)
        {
            map.Navigator.ViewportChanged -= OnViewportChanged;

            // 次の背景（ラスタ）が、自分のスキーマの解像度を使えるように戻す。ほかが設定した値は消さない
            if (ReferenceEquals(map.Navigator.OverrideResolutions, _zoomResolutions))
            {
                map.Navigator.OverrideResolutions = null;
            }

            if (ReferenceEquals(map.Navigator.OverrideZoomBounds, _zoomBounds))
            {
                map.Navigator.OverrideZoomBounds = null;
            }

            if (ReferenceEquals(map.Navigator.OverridePanBounds, _panBounds))
            {
                map.Navigator.OverridePanBounds = null;
            }
        }

        _source.BusyChanged -= OnSourceBusyChanged;
        _source.LatestFrameShown -= OnSourceLatestFrameShown;
        _source.Dispose();
        _layer.Dispose();
    }

    private void OnViewportChanged(object? sender, EventArgs e) => SubmitCurrentViewport();

    private void SubmitCurrentViewport()
    {
        if (_map is not { } map || _getPixelDensity is not { } getPixelDensity)
        {
            return;
        }

        var viewport = map.Navigator.Viewport;
        if (ViewExtentRequest.TryCreate(
                viewport.CenterX,
                viewport.CenterY,
                viewport.Resolution,
                viewport.Width,
                viewport.Height,
                getPixelDensity(),
                VectorFrameSource.SourceKey,
                out var request))
        {
            lock (_renderStateGate)
            {
                _latestSubmittedRequest = request;
            }

            _source.Submit(request);
        }
    }

    private void OnSourceBusyChanged(object? sender, EventArgs e)
        => BusyChanged?.Invoke(this, EventArgs.Empty);

    private void OnSourceLatestFrameShown(object? sender, ViewExtentFrame<SKImage> frame)
    {
        lock (_renderStateGate)
        {
            _shownLatestRequest = frame.Request;
            _shownLatestGeneration = frame.Generation;
        }
    }

    private void CompleteMapRender(long renderedGeneration, ViewExtentRequest renderedRequest, Viewport renderedViewport)
    {
        if (_disposed
            || _map is not { } map
            || !MatchesCurrentViewport(map, renderedViewport))
        {
            return;
        }

        lock (_renderStateGate)
        {
            if (_shownLatestGeneration != renderedGeneration
                || _notifiedGeneration >= renderedGeneration
                || !MatchesRequest(_latestSubmittedRequest, renderedRequest)
                || !MatchesRequest(_shownLatestRequest, renderedRequest))
            {
                return;
            }

            _notifiedGeneration = renderedGeneration;
        }

        FrameRendered?.Invoke(this, EventArgs.Empty);
    }

    private static bool MatchesRequest(ViewExtentRequest? candidate, ViewExtentRequest expected)
        => candidate is not null && candidate.HasSameView(expected);

    private static bool MatchesCurrentViewport(Mapsui.Map map, Viewport renderedViewport)
    {
        var current = map.Navigator.Viewport;
        return current.HasSize() && current == renderedViewport;
    }

    private static bool ContainsLayer(IReadOnlyList<ILayer> layers, ILayer target)
    {
        for (var i = 0; i < layers.Count; i++)
        {
            if (ReferenceEquals(layers[i], target))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class ExportLayers(ViewExtentImageLayer layer) : IMapExportLayers
    {
        public IReadOnlyList<ILayer> Layers { get; } = [layer.Layer];

        public void Dispose() => layer.Dispose();
    }
}
