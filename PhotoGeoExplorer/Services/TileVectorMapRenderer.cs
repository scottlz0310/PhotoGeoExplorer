using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoMapStudio.Rendering;
using PhotoMapStudio.Tiles;
using PhotoMapStudio.Tiles.Vector;
using SkiaSharp;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// 選択した配信元のベクタータイルを、表示範囲全体の 1 枚の画像として描く。通信・タイルのキャッシュ・スタイル・
/// デコード済みタイルのキャッシュをこのクラスが所有する。描画のほかに、タイルを先に取得・デコードする事前デコードも提供する。
/// </summary>
/// <remarks>
/// 通信するのは描画を呼んだときだけ。<see cref="Dispose"/> は進行中の描画へキャンセルを要求するだけで、依存する資源
/// （通信・キャッシュ）の破棄は、進行中の描画がすべて終わってから行う（キャンセルの完了前に破棄すると、
/// 取得処理の終了処理が破棄済みの資源に触れるため）。
/// </remarks>
internal sealed class TileVectorMapRenderer : IVectorMapRenderer, IVectorMapPrefetcher, IDisposable
{
    // 応答のない通信で、描画を待たせ続けない
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    // 設計合意（#295）。ベクター背景を選んでいる間だけ持つ固定の上限で、設定にしない
    private const long DecodedTileCacheBytes = 128L * 1024L * 1024L;

    private readonly HttpClient _httpClient;
    private readonly FileSystemTileCache _cache;
    private readonly IVectorTileSource _tileSource;
    private readonly IVectorMapStyle _style;
    private readonly VectorMapRenderer _renderer;
    private readonly bool _isGsi;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _gate = new();
    private int _activeCalls;
    private bool _disposed;

    /// <param name="cacheDirectory">
    /// タイルのキャッシュの置き場。道路名の判定（<c>Cache\RoadTiles</c>。z14 の 1 枚ずつを上限つきで持つ用途）とは、
    /// 容量・消し方が違うため共有しない
    /// </param>
    /// <param name="userAgent">配信元へ表明する User-Agent（アプリの名称・版・連絡先）</param>
    /// <param name="handler">通信の中身。テストで差し替える（<see langword="null"/> なら既定）</param>
    /// <param name="sourceType">ベクタータイルの配信元</param>
    /// <param name="roadOverlay">航空写真などへ重ねるために、背景を透明にして道路だけを描く（OpenFreeMap のみ）</param>
    /// <param name="roadNamePriority">施設名より道路名を優先する描き方にする（OpenFreeMap の通常の描画のみ。<paramref name="roadOverlay"/> とは併用しない）</param>
    /// <param name="labelLanguage">地名・道路名の言語（OpenFreeMap のみ。地理院タイルは日本語だけ。<see langword="null"/> なら日本語）</param>
    public TileVectorMapRenderer(
        string cacheDirectory,
        string userAgent,
        HttpMessageHandler? handler = null,
        MapTileSourceType sourceType = MapTileSourceType.OpenFreeMapVector,
        bool roadOverlay = false,
        bool roadNamePriority = false,
        OpenMapTilesLabelLanguage? labelLanguage = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(userAgent);

        _httpClient = handler is null
            ? new HttpClient { Timeout = RequestTimeout }
            : new HttpClient(handler) { Timeout = RequestTimeout };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        _cache = new FileSystemTileCache(
            cacheDirectory,
            errorObserver: exception => AppLog.Error("The vector tile cache failed.", exception));
        _isGsi = sourceType == MapTileSourceType.GsiVector;
        if (_isGsi)
        {
            _tileSource = GsiVectorTileSource.Create(_httpClient);
            _style = new GsiVectorStyle();
        }
        else
        {
            _tileSource = new OpenFreeMapTileSource(_httpClient, urlTemplateStore: _cache);
            var language = labelLanguage ?? OpenMapTilesLabelLanguage.Japanese;
            _style = roadOverlay
                ? new OpenMapTilesRoadOverlayStyle(language)
                : new OpenMapTilesStyle(roadNamePriority ? OpenMapTilesStyleProfile.RoadNamePriority : OpenMapTilesStyleProfile.Default, language);
        }
        _renderer = new VectorMapRenderer(
            new CachedVectorTileSource(_tileSource, _cache),
            _style,
            new DecodedTileCache(DecodedTileCacheBytes));
    }

    /// <summary>使っている描き方の識別子（配信元・重ね表示・道路名優先・言語で変わる）</summary>
    internal string StyleId => _style.StyleId;

    public async Task<VectorViewResult> RenderViewAsync(VectorViewRequest request, CancellationToken cancellationToken = default)
    {
        EnterCall();
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
            return await _renderer.RenderViewAsync(request, linked.Token).ConfigureAwait(false);
        }
        catch (TileFetchException ex) when (_isGsi
            && ex.StatusCode == HttpStatusCode.NotFound
            && ex.RequestUri?.Scheme == "vector-tile")
        {
            // 描画器が全タイルを配信範囲外と判定した場合だけ仮想 URI を返す。
            // HTTP Range 要求の 404 はアーカイブ URL を持ち、通信障害として伝播させる。
            cancellationToken.ThrowIfCancellationRequested();
            _lifetime.Token.ThrowIfCancellationRequested();
            var info = new SKImageInfo(
                request.PixelWidth, request.PixelHeight, request.ColorType ?? SKImageInfo.PlatformColorType, SKAlphaType.Premul);
            using var bitmap = new SKBitmap(info);
            bitmap.Erase(_style.BackgroundColor);
            return new VectorViewResult(SKImage.FromBitmap(bitmap));
        }
        finally
        {
            ExitCall();
        }
    }

    public async Task PrefetchAsync(VectorPrefetchRequest request, CancellationToken cancellationToken = default)
    {
        EnterCall();
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
            await _renderer.PrefetchAsync(request, linked.Token).ConfigureAwait(false);
        }
        finally
        {
            ExitCall();
        }
    }

    public void Dispose()
    {
        bool releaseNow;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _lifetime.Cancel();
            releaseNow = _activeCalls == 0;
        }

        if (releaseNow)
        {
            ReleaseResources();
        }
    }

    private void EnterCall()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _activeCalls++;
        }
    }

    private void ExitCall()
    {
        bool releaseNow;
        lock (_gate)
        {
            _activeCalls--;
            releaseNow = _disposed && _activeCalls == 0;
        }

        if (releaseNow)
        {
            ReleaseResources();
        }
    }

    private void ReleaseResources()
    {
        (_style as IDisposable)?.Dispose();
        (_tileSource as IDisposable)?.Dispose();
        _cache.Dispose();
        _httpClient.Dispose();
        _lifetime.Dispose();
    }
}
