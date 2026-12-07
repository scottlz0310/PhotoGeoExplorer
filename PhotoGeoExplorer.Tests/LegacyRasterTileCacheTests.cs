using System;
using System.Collections.Generic;
using System.IO;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class LegacyRasterTileCacheTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "PhotoGeoExplorerTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData("OpenStreetMap")]
    [InlineData("EsriWorldImagery")]
    [InlineData("GsiStandard")]
    [InlineData("GsiPale")]
    [InlineData("GsiPhoto")]
    [InlineData("0")]
    [InlineData("19")]
    public void DeletesTheRasterTilesOfOldVersions(string name)
    {
        var tile = CreateTile(name, "14", "1", "2.png");

        LegacyRasterTileCache.Delete(_root, FailOnReport);

        Assert.False(File.Exists(tile));
        Assert.False(Directory.Exists(Path.Combine(_root, name)));
    }

    [Theory]
    [InlineData("Raster")]
    [InlineData("OpenFreeMapVector")]
    [InlineData("GsiVector")]
    [InlineData("MapboxSatellite")]
    [InlineData("20")]
    public void KeepsEverythingElse(string name)
    {
        var tile = CreateTile(name, "OpenStreetMap", "2.png");

        LegacyRasterTileCache.Delete(_root, FailOnReport);

        Assert.True(File.Exists(tile));
    }

    [Fact]
    public void DoesNothingWhenThereIsNoCache()
    {
        LegacyRasterTileCache.Delete(_root, FailOnReport);

        Assert.False(Directory.Exists(_root));
    }

    [Fact]
    public void ReportsAFailureAndContinuesWithTheOtherDirectories()
    {
        var locked = CreateTile("OpenStreetMap", "1.png");
        var other = CreateTile("GsiPhoto", "1.png");
        var failures = new List<string>();

        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            LegacyRasterTileCache.Delete(_root, (directory, _) => failures.Add(directory));
        }

        Assert.Equal([Path.Combine(_root, "OpenStreetMap")], failures);
        Assert.True(File.Exists(locked));
        Assert.False(File.Exists(other));
    }

    private static void FailOnReport(string directory, Exception exception)
        => Assert.Fail($"{directory}: {exception}");

    private string CreateTile(params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [1]);
        return path;
    }
}
