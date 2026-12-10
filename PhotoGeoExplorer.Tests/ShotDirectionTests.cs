using System.Xml.Linq;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;

namespace PhotoGeoExplorer.Tests;

public sealed class ShotDirectionTests
{
    [Theory]
    // 4:3 の横位置。28 mm 換算の対角の画角から、横方向の画角を出す
    [InlineData(28, 1600, 1200, 1, 63.4)]
    [InlineData(31, 1600, 1200, null, 58.3)]
    // 縦位置は、見えている画像の横が短辺になる。保存の向きと Orientation のどちらでも同じ
    [InlineData(28, 1200, 1600, 1, 49.7)]
    [InlineData(28, 1600, 1200, 6, 49.7)]
    [InlineData(28, 1600, 1200, 8, 49.7)]
    // 180 度の回転は、幅と高さを入れ替えない
    [InlineData(28, 1600, 1200, 3, 63.4)]
    // 3:2 は 35 mm 判と同じ形
    [InlineData(36, 3000, 2000, 1, 53.1)]
    public void HorizontalFieldOfViewFollowsTheDisplayedShape(int focalLength, int width, int height, int? orientation, double expected)
    {
        var actual = ShotDirection.HorizontalFieldOfView(focalLength, width, height, orientation);

        Assert.Equal(expected, actual, precision: 1);
    }

    [Theory]
    [InlineData(null, 1600, 1200)]
    [InlineData(0, 1600, 1200)]
    [InlineData(28, null, 1200)]
    [InlineData(28, 1600, null)]
    [InlineData(28, 0, 1200)]
    public void HorizontalFieldOfViewFallsBackToTheDefaultWithoutTheLensOrTheSize(int? focalLength, int? width, int? height)
    {
        var actual = ShotDirection.HorizontalFieldOfView(focalLength, width, height, orientation: 1);

        Assert.Equal(ShotDirection.DefaultFieldOfViewDegrees, actual);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(64.5, 65)]
    [InlineData(330.2, 330)]
    [InlineData(359.6, 0)]
    public void RoundDegreesStaysBelowAFullTurn(double degrees, int expected)
    {
        Assert.Equal(expected, ShotDirectionText.RoundDegrees(degrees));
    }

    [Theory]
    [InlineData("ja-JP")]
    [InlineData("en-US")]
    public void EveryReferenceHasAFormatWithTheDegrees(string language)
    {
        var path = Path.Combine(RepositoryPaths.FindRoot(), "PhotoGeoExplorer", "Strings", language, "Resources.resw");
        var values = XDocument.Load(path).Root!
            .Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => element.Element("value")!.Value);

        foreach (var reference in Enum.GetValues<ShotDirectionReference>())
        {
            Assert.Contains("{0}", values[ShotDirectionText.ResourceKey(reference)], StringComparison.Ordinal);
        }
    }
}
