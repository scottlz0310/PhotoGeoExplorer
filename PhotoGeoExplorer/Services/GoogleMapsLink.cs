using System;
using System.Globalization;
using PhotoGeoExplorer.Models;

namespace PhotoGeoExplorer.Services;

internal static class GoogleMapsLink
{
    /// <returns>撮影位置を示す Google マップの URL。位置が無いか無効なら <see langword="null"/></returns>
    public static Uri? Create(PhotoMetadata? metadata)
    {
        return metadata is { HasValidLocation: true }
            ? new Uri(string.Create(CultureInfo.InvariantCulture, $"https://www.google.com/maps?q={metadata.Latitude},{metadata.Longitude}"))
            : null;
    }
}
