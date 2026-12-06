using PhotoGeoExplorer.Models;

namespace PhotoGeoExplorer.Tests;

public sealed class BreadcrumbSegmentTests
{
    // 画面読み上げは項目の ToString() を名前にする。型名にならないことを守る（#424）
    [Theory]
    [InlineData("Users")]
    [InlineData("写真 2026")]
    public void ToStringIsTheNameShownToScreenReaders(string title)
    {
        var segment = new BreadcrumbSegment(title, "C:\\" + title, []);

        Assert.Equal(title, segment.ToString());
    }
}
