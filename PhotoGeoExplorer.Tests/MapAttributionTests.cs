using PhotoGeoExplorer.Panes.Map;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapAttributionTests
{
    [Theory]
    [InlineData(139.7671, 35.6812, 156543.03392804097 / 2, "https://apps.mapbox.com/feedback/#/139.7671/35.6812/0")]
    [InlineData(-122.41941, 37.77493, 156543.03392804097 / 8192, "https://apps.mapbox.com/feedback/#/-122.41941/37.77493/12")]
    [InlineData(0, 0, 156543.03392804097, "https://apps.mapbox.com/feedback/#/0/0/0")]
    [InlineData(10.123456789, -20.987654321, 6.5, "https://apps.mapbox.com/feedback/#/10.12346/-20.98765/13.56")]
    [InlineData(double.NaN, 35, 10, "https://apps.mapbox.com/feedback/")]
    [InlineData(139, double.PositiveInfinity, 10, "https://apps.mapbox.com/feedback/")]
    [InlineData(139, 35, 0, "https://apps.mapbox.com/feedback/")]
    [InlineData(139, 35, -1, "https://apps.mapbox.com/feedback/")]
    [InlineData(139, 35, double.NaN, "https://apps.mapbox.com/feedback/")]
    [InlineData(181, 35, 10, "https://apps.mapbox.com/feedback/")]
    [InlineData(139, 91, 10, "https://apps.mapbox.com/feedback/")]
    public void BuildMapboxFeedbackUrlIncludesPositionWhenValid(double longitude, double latitude, double resolution, string expected)
    {
        Assert.Equal(expected, MapAttribution.BuildMapboxFeedbackUrl(longitude, latitude, resolution));
    }
}
