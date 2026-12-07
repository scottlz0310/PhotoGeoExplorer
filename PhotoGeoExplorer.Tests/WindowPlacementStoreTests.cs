using System;
using System.IO;
using PhotoGeoExplorer.Services;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class WindowPlacementStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"pge-window-{Guid.NewGuid():N}");

    private string FilePath => Path.Combine(_directory, "nested", "window-placement.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(100, 50, 1200, 800, false)]
    // 主モニターの左にあるモニターは、負の座標になる
    [InlineData(-1900, -3, 640, 480, true)]
    public void TheSavedPlacementIsLoadedBack(int x, int y, int width, int height, bool maximized)
    {
        var placement = new WindowPlacement(x, y, width, height, maximized);

        new WindowPlacementStore(FilePath).Save(placement);

        Assert.Equal(placement, new WindowPlacementStore(FilePath).Load());
    }

    [Fact]
    public void NothingIsLoadedBeforeTheFirstSave()
        => Assert.Null(new WindowPlacementStore(FilePath).Load());

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{ "x": 0, "y": 0, "logicalWidth": -1, "logicalHeight": 800 }""")]
    [InlineData("""{ "x": 0, "y": 0, "logicalWidth": 1200, "logicalHeight": 0 }""")]
    public void AnUnusableFileIsIgnored(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, content);

        Assert.Null(new WindowPlacementStore(FilePath).Load());
    }

    [Fact]
    public void AFailedWriteDoesNotThrow()
    {
        // 保存先と同じ名前のフォルダーがあると、書き込めない
        Directory.CreateDirectory(FilePath);

        var exception = Record.Exception(() => new WindowPlacementStore(FilePath).Save(new WindowPlacement(0, 0, 800, 600, false)));

        Assert.Null(exception);
    }
}
