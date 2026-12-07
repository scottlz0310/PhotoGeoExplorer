using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoMapStudio.Tiles;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class RasterTileFetcherTests : IDisposable
{
    private static readonly byte[] TileBytes = [1, 2, 3, 4];

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "pge-raster-fetcher-" + Guid.NewGuid().ToString("N"));

    private static readonly TileSource Source = new(
        "Test",
        "https://tiles.example.test/{z}/{x}/{y}.png?access_token=secret-token",
        minZoom: 2,
        maxZoom: 6,
        "attribution",
        TileRateLimit.Loopback,
        new Uri("https://example.test/"));

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        private int _count;

        internal int Count => _count;

        internal List<string> UserAgents { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _count);
            lock (UserAgents)
            {
                UserAgents.Add(request.Headers.UserAgent.ToString());
            }

            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Ok() => new(HttpStatusCode.OK) { Content = new ByteArrayContent(TileBytes) };

    private static RasterTileFetcher Create(StubHandler handler, string? cacheDirectory = null, Action? authenticationFailed = null)
        => new(Source, "PhotoGeoExplorerTest/1.0", cacheDirectory, authenticationFailed, _ => { }, handler);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task FetchesTheTileWithTheUserAgentAndExposesTheConcurrencyLimit()
    {
        using var handler = new StubHandler(_ => Ok());
        using var fetcher = Create(handler);

        var data = await fetcher.FetchAsync(new TileKey(3, 4, 5), CancellationToken.None);

        Assert.Equal(TileBytes, data);
        Assert.Contains("PhotoGeoExplorerTest/1.0", Assert.Single(handler.UserAgents), StringComparison.Ordinal);
        Assert.Equal(TileRateLimit.Loopback.MaxConcurrentRequests, fetcher.MaxConcurrent);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public async Task ReturnsNullWithoutRequestingATileOutsideTheProvidedZooms(int zoom)
    {
        using var handler = new StubHandler(_ => Ok());
        using var fetcher = Create(handler);

        var data = await fetcher.FetchAsync(new TileKey(zoom, 0, 0), CancellationToken.None);

        Assert.Null(data);
        Assert.Equal(0, handler.Count);
    }

    [Fact]
    public async Task TreatsANotFoundTileAsAbsent()
    {
        using var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var fetcher = Create(handler);

        Assert.Null(await fetcher.FetchAsync(new TileKey(3, 0, 0), CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task ReportsAnAuthenticationFailureAndRethrows(HttpStatusCode status)
    {
        var failed = 0;
        using var handler = new StubHandler(_ => new HttpResponseMessage(status));
        using var fetcher = Create(handler, authenticationFailed: () => failed++);

        var error = await Assert.ThrowsAsync<TileFetchException>(() => fetcher.FetchAsync(new TileKey(3, 0, 0), CancellationToken.None));

        Assert.Equal(status, error.StatusCode);
        Assert.Equal(1, failed);
    }

    [Fact]
    public async Task ThrowsOtherFailuresWithoutTreatingThemAsAuthenticationFailures()
    {
        var failed = 0;
        using var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        using var fetcher = Create(handler, authenticationFailed: () => failed++);

        var error = await Assert.ThrowsAsync<TileFetchException>(() => fetcher.FetchAsync(new TileKey(3, 0, 0), CancellationToken.None));

        Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
        Assert.Equal(0, failed);
    }

    [Fact]
    public async Task ServesARepeatedTileFromTheCacheWhenOneIsGiven()
    {
        using var handler = new StubHandler(_ => Ok());
        Directory.CreateDirectory(_directory);
        using var fetcher = Create(handler, _directory);

        var first = await fetcher.FetchAsync(new TileKey(3, 1, 1), CancellationToken.None);
        var second = await fetcher.FetchAsync(new TileKey(3, 1, 1), CancellationToken.None);

        Assert.Equal(TileBytes, first);
        Assert.Equal(TileBytes, second);
        Assert.Equal(1, handler.Count);
    }

    [Fact]
    public async Task FetchesEveryTimeWithoutACache()
    {
        using var handler = new StubHandler(_ => Ok());
        using var fetcher = Create(handler);

        await fetcher.FetchAsync(new TileKey(3, 1, 1), CancellationToken.None);
        await fetcher.FetchAsync(new TileKey(3, 1, 1), CancellationToken.None);

        Assert.Equal(2, handler.Count);
    }
}
