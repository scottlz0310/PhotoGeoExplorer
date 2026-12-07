using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoMapStudio.Tiles;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// ラスタのタイルの画像データを、配信元のレート制御（<see cref="TileSource.RateLimit"/>）を守って取得する。
/// 端末へ保存してよい配信元だけ、タイルを <see cref="FileSystemTileCache"/> に残す。
/// </summary>
/// <remarks>
/// 取得に失敗したときは、そのまま例外を伝える（呼び出し側が再試行の待ちを持つ）。URL にトークンが入る配信元があるので、
/// 例外の文面やログに URL を出さないこと。
/// </remarks>
internal sealed class RasterTileFetcher : IDisposable
{
    // 応答のない通信で、タイルの取得を待たせ続けない
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    private readonly TileSource _source;
    private readonly Action? _authenticationFailed;
    private readonly HttpClient _httpClient;
    private readonly ThrottledTileClient _client;
    private readonly FileSystemTileCache? _cache;
    private readonly TileProvider? _provider;

    /// <param name="source">タイルの配信元</param>
    /// <param name="userAgent">配信元へ表明する User-Agent（アプリの名称・版・連絡先）</param>
    /// <param name="cacheDirectory">タイルを端末へ残す場所。<see langword="null"/> なら残さない（配信元の利用条件が保存を許さないとき）</param>
    /// <param name="authenticationFailed">認証エラー（401・403）になったときの通知。任意のスレッドから呼ばれる</param>
    /// <param name="onCacheError">キャッシュの読み書きの失敗の通知（キャッシュなしで続ける）。例外を送出しないこと</param>
    /// <param name="handler">通信の中身。テストで差し替える（<see langword="null"/> なら既定）</param>
    internal RasterTileFetcher(
        TileSource source,
        string userAgent,
        string? cacheDirectory,
        Action? authenticationFailed,
        Action<Exception> onCacheError,
        HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(userAgent);
        ArgumentNullException.ThrowIfNull(onCacheError);

        _source = source;
        _authenticationFailed = authenticationFailed;
        _httpClient = handler is null
            ? new HttpClient { Timeout = RequestTimeout }
            : new HttpClient(handler) { Timeout = RequestTimeout };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        _client = new ThrottledTileClient(new HttpTileClient(new SingleClientFactory(_httpClient)));
        if (cacheDirectory is not null)
        {
            _cache = new FileSystemTileCache(cacheDirectory, errorObserver: onCacheError);
            _provider = new TileProvider(_client, _cache);
        }
    }

    /// <summary>同時に取得してよいタイルの数。配信元の利用条件の上限。</summary>
    internal int MaxConcurrent => _source.RateLimit.MaxConcurrentRequests;

    /// <summary>
    /// タイルの画像データを取得する。配信元が提供しないタイル（提供範囲外のズーム・404）は <see langword="null"/>。
    /// </summary>
    /// <exception cref="TileFetchException">取得に失敗したとき</exception>
    internal async Task<byte[]?> FetchAsync(TileKey key, CancellationToken cancellationToken)
    {
        if (!_source.SupportsZoom(key.Z))
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }

        try
        {
            return _provider is null
                ? await _client.GetTileAsync(_source, key.Z, key.X, key.Y, cancellationToken).ConfigureAwait(false)
                : await _provider.GetTileAsync(_source, key.Z, key.X, key.Y, cancellationToken).ConfigureAwait(false);
        }
        catch (TileFetchException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // 提供範囲外のタイルは 404 になる（地理院など）。失敗ではなく、無いものとして扱う
            return null;
        }
        catch (TileFetchException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            _authenticationFailed?.Invoke();
            throw;
        }
    }

    public void Dispose()
    {
        _client.Dispose();
        _cache?.Dispose();
        _httpClient.Dispose();
    }

    // HttpTileClient は IHttpClientFactory から名前つきのクライアントを受け取る。通信の設定（User-Agent・期限）は 1 つで足りる
    private sealed class SingleClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
}
