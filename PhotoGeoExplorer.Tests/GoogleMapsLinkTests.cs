using System.Globalization;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class GoogleMapsLinkTests
{
    [Theory]
    [InlineData(35.5, 139.25, "https://www.google.com/maps?q=35.5,139.25")]
    [InlineData(-33.5, -70.25, "https://www.google.com/maps?q=-33.5,-70.25")]
    [InlineData(0.0, 0.0, null)]
    [InlineData(null, null, null)]
    public void TheLinkPointsToTheValidLocation(double? latitude, double? longitude, string? expected)
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var metadata = new PhotoMetadata(takenAt: null, cameraMake: null, cameraModel: null, latitude, longitude);

            Assert.Equal(expected, GoogleMapsLink.Create(metadata)?.AbsoluteUri);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
