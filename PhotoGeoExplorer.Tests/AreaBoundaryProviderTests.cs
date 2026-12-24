using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using PhotoGeoExplorer.Services.AreaNames;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public class AreaBoundaryProviderTests
{
    private static readonly GeoExtent Everywhere = Extent(130, 30, 150, 40);

    [Fact]
    public async Task ReturnsTheLandAreasInTheExtentFromEveryInstalledPrefecture()
    {
        var source = new Source
        {
            ["01"] = Dataset("01", ("01001", "POLYGON((139 35,139.1 35,139.1 35.1,139 35.1,139 35))", false), ("01002", "POLYGON((145 35,145.1 35,145.1 35.1,145 35.1,145 35))", false)),
            ["02"] = Dataset("02", ("02001", "POLYGON((139.1 35,139.2 35,139.2 35.1,139.1 35.1,139.1 35))", false), ("02002", "POLYGON((139.2 35,139.3 35,139.3 35.1,139.2 35.1,139.2 35))", true))
        };
        var provider = new AreaBoundaryProvider(new Locator("01", "02", "03"), new AreaDatasetCache(source));

        var boundaries = await provider.GetBoundariesAsync(Extent(138.9, 34.9, 139.4, 35.2), 1, CancellationToken.None).ConfigureAwait(true);

        // 範囲外（01002）・水面（02002）・データのない都道府県（03）は含まない
        Assert.Equal(["01001", "02001"], boundaries.Select(boundary => boundary.KeyCode));
    }

    [Fact]
    public async Task ReturnsProjectedRingsIncludingHolesAndDetachedParts()
    {
        const string Wkt = "MULTIPOLYGON(((139 35,140 35,140 36,139 36,139 35),(139.4 35.4,139.6 35.4,139.6 35.6,139.4 35.6,139.4 35.4)),((141 35,142 35,142 36,141 36,141 35)))";
        var provider = CreateProvider(Wkt);

        var boundary = Assert.Single(await provider.GetBoundariesAsync(Everywhere, 1, CancellationToken.None).ConfigureAwait(true));

        Assert.Equal(3, boundary.Rings.Count);
        Assert.All(boundary.Rings, ring => Assert.Equal(ring[0], ring[^1]));
        Assert.Contains(new WorldPoint(WebMercator.FromLongitude(139), WebMercator.FromLatitude(35)), boundary.Rings[0]);
    }

    [Theory]
    // 辺の途中の、約 11 m ずれた点は、許すずれに応じて省く
    [InlineData(1, 6)]
    [InlineData(100, 5)]
    public async Task SimplifiesTheRingsWithinTheTolerance(double tolerance, int expectedPoints)
    {
        var provider = CreateProvider("POLYGON((139 35,139.5 35.0001,140 35,140 36,139 36,139 35))");

        var boundary = Assert.Single(await provider.GetBoundariesAsync(Everywhere, tolerance, CancellationToken.None).ConfigureAwait(true));

        Assert.Equal(expectedPoints, Assert.Single(boundary.Rings).Count);
    }

    [Fact]
    public async Task LeavesOutAreasSmallerThanTheTolerance()
    {
        var provider = CreateProvider("POLYGON((139 35,139.0001 35,139.0001 35.0001,139 35.0001,139 35))");

        Assert.Empty(await provider.GetBoundariesAsync(Everywhere, 1000, CancellationToken.None).ConfigureAwait(true));
    }

    // 地図の見出しの字地名と境界で、同じデータを二重に読まない
    [Fact]
    public async Task SharesTheLoadedDataWithTheAreaNameResolver()
    {
        var source = new Source { ["01"] = Dataset("01", ("01001", "POLYGON((139 35,140 35,140 36,139 36,139 35))", false)) };
        var datasets = new AreaDatasetCache(source);
        var locator = new Locator("01");
        var resolver = new AreaNameResolver(locator, datasets);
        var provider = new AreaBoundaryProvider(locator, datasets);

        var name = await resolver.ResolveAsync(35.5, 139.5, CancellationToken.None).ConfigureAwait(true);
        var boundary = Assert.Single(await provider.GetBoundariesAsync(Everywhere, 1, CancellationToken.None).ConfigureAwait(true));

        Assert.Equal(name!.KeyCode, boundary.KeyCode);
        Assert.Equal(1, source.LoadCount);
    }

    [Fact]
    public void NotifiesWhenTheDataChanges()
    {
        var source = new Source();
        var provider = new AreaBoundaryProvider(new Locator(), new AreaDatasetCache(source));
        var invalidated = 0;
        provider.Invalidated += (_, _) => invalidated++;

        source.RaiseDataChanged();

        Assert.Equal(1, invalidated);
    }

    private static AreaBoundaryProvider CreateProvider(string wkt)
        => new(new Locator("01"), new AreaDatasetCache(new Source { ["01"] = Dataset("01", ("01001", wkt, false)) }));

    private static GeoExtent Extent(double west, double south, double east, double north)
        => new(WebMercator.FromLongitude(west), WebMercator.FromLatitude(south), WebMercator.FromLongitude(east), WebMercator.FromLatitude(north));

    private static AreaDataset Dataset(string code, params (string KeyCode, string Wkt, bool IsWater)[] regions)
        => new(code, 2020, regions.Select(region => new AreaRegion(region.KeyCode, "合成県", "合成市", "町", region.IsWater, new WKTReader().Read(region.Wkt))).ToArray());

    private sealed class Locator(params string[] candidates) : IPrefectureLocator
    {
        public IReadOnlyList<string> FindCandidates(double latitude, double longitude) => candidates;

        public IReadOnlyList<string> FindCandidates(Envelope area) => candidates;
    }

    private sealed class Source : IAreaDataSource
    {
        private readonly Dictionary<string, AreaDataset> _datasets = new(StringComparer.Ordinal);

        public event EventHandler? DataChanged;

        public int LoadCount { get; private set; }

        public AreaDataset this[string code]
        {
            set => _datasets[code] = value;
        }

        public Task<AreaDataset?> LoadAsync(string prefectureCode, CancellationToken cancellationToken)
        {
            LoadCount++;
            return Task.FromResult(_datasets.GetValueOrDefault(prefectureCode));
        }

        public void RaiseDataChanged() => DataChanged?.Invoke(this, EventArgs.Empty);
    }
}
