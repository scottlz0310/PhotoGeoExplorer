using System;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class TileKeyTests
{
    [Theory]
    [InlineData(3, 5, 6, 1, 2, 3)]
    [InlineData(3, 5, 6, 2, 1, 1)]
    [InlineData(3, 5, 6, 3, 0, 0)]
    [InlineData(3, 5, 6, 0, 5, 6)]
    public void AncestorIsTheTileContainingThisOne(int z, int x, int y, int levels, int expectedX, int expectedY)
    {
        var ancestor = new TileKey(z, x, y).Ancestor(levels);

        Assert.Equal(new TileKey(z - levels, expectedX, expectedY), ancestor);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    public void AncestorRejectsLevelsOutsideTheKey(int levels)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new TileKey(3, 5, 6).Ancestor(levels));

    [Fact]
    public void ChildrenSplitTheTileIntoFourFromNorthWestToSouthEast()
    {
        var children = new TileKey(2, 1, 3).Children();

        Assert.Equal(
            [new TileKey(3, 2, 6), new TileKey(3, 3, 6), new TileKey(3, 2, 7), new TileKey(3, 3, 7)],
            children);
    }
}
