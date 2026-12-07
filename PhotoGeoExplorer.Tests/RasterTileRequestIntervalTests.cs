using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoMapStudio.Tiles;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class RasterTileRequestIntervalTests
{
    [Theory]
    [InlineData(nameof(MapTileSourceType.OpenStreetMap))]
    [InlineData(nameof(MapTileSourceType.EsriWorldImagery))]
    [InlineData(nameof(MapTileSourceType.GsiStandard))]
    public void TheDisplaySourceKeepsTheConcurrencyAndDropsTheInterval(string type)
    {
        var source = RasterTileSources.Get(Enum.Parse<MapTileSourceType>(type), mapboxAccessToken: null);

        var display = RasterTileSources.WithoutRequestInterval(source);

        Assert.Equal(new TileRateLimit(source.RateLimit.MaxConcurrentRequests, TimeSpan.Zero), display.RateLimit);
        Assert.Equal(
            (source.Name, source.UrlTemplate, source.MinZoom, source.MaxZoom, source.Attribution, source.AttributionUri),
            (display.Name, display.UrlTemplate, display.MinZoom, display.MaxZoom, display.Attribution, display.AttributionUri));
    }

    // 時計を進めずに、続けての要求がすべて通ることで、間隔を空けていないと確かめる。公式の OpenStreetMap も同じ
    [Fact]
    public async Task TheLibraryDoesNotPaceTheDisplaySource()
    {
        var source = RasterTileSources.WithoutRequestInterval(RasterTileSources.OpenStreetMap);
        using var client = new ThrottledTileClient(new ImmediateTileClient(), new ManualTimeProvider());

        var requests = Enumerable.Range(0, 4).Select(x => client.GetTileAsync(source, 2, x, 0, CancellationToken.None)).ToArray();

        await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(10));
    }

    private sealed class ImmediateTileClient : ITileClient
    {
        public Task<byte[]> GetTileAsync(TileSource source, int zoom, int x, int y, CancellationToken cancellationToken, TileFetchSession? session = null)
            => Task.FromResult(Array.Empty<byte>());
    }
}
