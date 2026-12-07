using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map.Benchmark;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapBenchmarkTests
{
    [Fact]
    public void StatisticsUseTheNearestRankAndCountStalls()
    {
        // 1〜100 ミリ秒。nearest-rank の 50・95 パーセンタイルは、50 番目・95 番目の値
        var statistics = FrameStatistics.From([.. Enumerable.Range(1, 100).Reverse().Select(value => (double)value)]);

        Assert.Equal(new FrameStatistics(100, 50, 95, 100, 50), statistics);
    }

    [Theory]
    [InlineData(1, 16.7, 16.7)]
    [InlineData(3, 33, 50)]
    [InlineData(20, 10, 19)]
    public void StatisticsHandleSmallSamples(int count, double p50, double p95)
    {
        double[] values = count switch
        {
            1 => [16.7],
            3 => [16, 33, 50],
            _ => [.. Enumerable.Range(1, 20).Select(value => (double)value)]
        };

        var statistics = FrameStatistics.From(values);

        Assert.Equal((p50, p95), (statistics.P50, statistics.P95));
    }

    [Fact]
    public void StatisticsOfNothingAreZero()
        => Assert.Equal(default, FrameStatistics.From([]));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void WithoutAnOutputDirectoryThereIsNoBenchmark(string? output)
        => Assert.Null(Read((MapBenchmarkOptions.OutputVariable, output)));

    [Fact]
    public void OptionsDefaultToOpenStreetMapAt800By600()
    {
        var options = Read((MapBenchmarkOptions.OutputVariable, "out"));

        Assert.Equal(
            new MapBenchmarkOptions("out", Path.Combine("out", "cache"), MapTileSourceType.OpenStreetMap, 800, 600, "OpenStreetMap"),
            options);
    }

    [Fact]
    public void OptionsReadEveryVariable()
    {
        var options = Read(
            (MapBenchmarkOptions.OutputVariable, "out"),
            (MapBenchmarkOptions.CacheVariable, "tiles"),
            (MapBenchmarkOptions.BackgroundVariable, "esriworldimageryroads"),
            (MapBenchmarkOptions.SizeVariable, "1900x1000"),
            (MapBenchmarkOptions.LabelVariable, "skia-cold"));

        Assert.Equal(
            new MapBenchmarkOptions("out", "tiles", MapTileSourceType.EsriWorldImageryRoads, 1900, 1000, "skia-cold"),
            options);
    }

    [Theory]
    [InlineData(MapBenchmarkOptions.BackgroundVariable, "unknown")]
    [InlineData(MapBenchmarkOptions.BackgroundVariable, "999")]
    [InlineData(MapBenchmarkOptions.BackgroundVariable, "MapboxSatellite")]
    [InlineData(MapBenchmarkOptions.BackgroundVariable, "MapboxSatelliteRoads")]
    [InlineData(MapBenchmarkOptions.SizeVariable, "800")]
    [InlineData(MapBenchmarkOptions.SizeVariable, "800x0")]
    [InlineData(MapBenchmarkOptions.SizeVariable, "-800x600")]
    [InlineData(MapBenchmarkOptions.SizeVariable, "800x600x1")]
    public void InvalidOptionsAreRejectedInsteadOfFallingBack(string name, string value)
        => Assert.Throws<ArgumentException>(() => Read((MapBenchmarkOptions.OutputVariable, "out"), (name, value)));

    [Fact]
    public async Task TheCounterCountsRequestsStartedByAnyHttpClient()
    {
        using var counter = new HttpRequestCounter();

        // 接続の段階で失敗させ、通信はしない。リクエストの開始は、それより前に数えられる
        using var handler = new SocketsHttpHandler
        {
            ConnectCallback = (_, _) => ValueTask.FromException<Stream>(new IOException("no network"))
        };
        using var client = new HttpClient(handler);
        var before = counter.Count;

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(new Uri("http://example.invalid/")));

        // 並行する他のテストの通信も数えるので、増えたことだけを確かめる
        Assert.True(counter.Count > before);
    }

    private static MapBenchmarkOptions? Read(params (string Name, string? Value)[] variables)
    {
        var values = variables.ToDictionary(variable => variable.Name, variable => variable.Value, StringComparer.Ordinal);
        return MapBenchmarkOptions.FromEnvironment(name => values.GetValueOrDefault(name));
    }
}
