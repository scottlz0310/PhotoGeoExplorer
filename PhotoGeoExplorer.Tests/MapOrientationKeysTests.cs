using PhotoGeoExplorer.Panes.Map;
using Windows.System;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapOrientationKeysTests
{
    [Theory]
    [InlineData(VirtualKey.Left, -15.0, null)]
    [InlineData(VirtualKey.Right, 15.0, null)]
    [InlineData(VirtualKey.Up, null, 15.0)]
    [InlineData(VirtualKey.Down, null, -15.0)]
    public void ShiftAndAnArrowKeyTurnsOrTilts(VirtualKey key, double? turn, double? tilt)
    {
        using var surface = new FakeMapSurface();

        Assert.True(MapOrientationKeys.TryApply(surface, key, isShiftDown: true));

        Assert.Equal(turn is { } t ? [t] : [], surface.Turns);
        Assert.Equal(tilt is { } p ? [p] : [], surface.Tilts);
    }

    [Theory]
    [InlineData(VirtualKey.Up, false)]
    [InlineData(VirtualKey.A, true)]
    public void OtherKeysAreLeftToOthers(VirtualKey key, bool isShiftDown)
    {
        using var surface = new FakeMapSurface();

        Assert.False(MapOrientationKeys.TryApply(surface, key, isShiftDown));
        Assert.False(MapOrientationKeys.TryApply(null, VirtualKey.Up, isShiftDown: true));
        Assert.Empty(surface.Turns);
        Assert.Empty(surface.Tilts);
    }
}
