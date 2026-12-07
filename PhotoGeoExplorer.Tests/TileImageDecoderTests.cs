using PhotoGeoExplorer.Panes.Map;
using SkiaSharp;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class TileImageDecoderTests
{
    [Fact]
    public void DecodesAWholeImageToItsPixels()
    {
        using var bitmap = TileImageDecoder.Decode(SkiaRasterBackgroundTests.SolidPng(SKColors.ForestGreen, 64));

        Assert.NotNull(bitmap);
        Assert.Equal(64, bitmap.Width);
        Assert.Equal(64, bitmap.Height);
        Assert.Equal(SKColors.ForestGreen, bitmap.GetPixel(10, 10));
    }

    // 途中で切れた画像は、ヘッダーが読めても壊れているとみなす（遅延復号だと、描くときまで気づけない）
    [Fact]
    public void TreatsATruncatedImageAsBroken()
    {
        var png = SkiaRasterBackgroundTests.SolidPng(SKColors.ForestGreen, 256);

        Assert.Null(TileImageDecoder.Decode(png[..(png.Length / 2)]));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 })]
    public void TreatsDataThatIsNotAnImageAsBroken(byte[] data)
        => Assert.Null(TileImageDecoder.Decode(data));
}
