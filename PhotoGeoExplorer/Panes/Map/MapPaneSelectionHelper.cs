using System;
using System.Collections.Generic;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services.MapRendering;
using Windows.Foundation;

namespace PhotoGeoExplorer.Panes.Map;

internal static class MapPaneSelectionHelper
{
    /// <summary>
    /// 対角の 2 点で囲んだ、画面に見えている矩形（境界を含む）の中にあるマーカーの写真を、重複なく返す。
    /// 地図が傾いていると緯度・経度の範囲とは一致しないので、画面上の位置で比べる。
    /// 角は投影座標系で受ける。緯度経度にすると Web メルカトルの上限で丸められ、傾いた地図では角が画面の斜めにずれる。
    /// </summary>
    public static IReadOnlyList<PhotoItem> SelectPhotosInRectangle(
        IEnumerable<MapMarker>? markers,
        MapViewState view,
        WorldPoint corner1,
        WorldPoint corner2)
    {
        if (markers is null)
        {
            return Array.Empty<PhotoItem>();
        }

        var (x1, y1) = MapViewProjection.ToScreen(view, corner1);
        var (x2, y2) = MapViewProjection.ToScreen(view, corner2);

        var selectedPhotos = new List<PhotoItem>();
        var seenFilePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var marker in markers)
        {
            var (x, y) = MapViewProjection.ToScreen(view, new GeoPoint(marker.Latitude, marker.Longitude));
            if (x < Math.Min(x1, x2) || x > Math.Max(x1, x2) || y < Math.Min(y1, y2) || y > Math.Max(y1, y2))
            {
                continue;
            }

            if (seenFilePaths.Add(marker.Item.FilePath))
            {
                selectedPhotos.Add(marker.Item);
            }
        }

        return selectedPhotos;
    }

    public static bool IsPointerMovementWithinThreshold(Point startPoint, Point currentPoint, double threshold = 6)
    {
        if (threshold < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(threshold), "Threshold must be greater than or equal to zero.");
        }

        var deltaX = currentPoint.X - startPoint.X;
        var deltaY = currentPoint.Y - startPoint.Y;
        return Math.Abs(deltaX) <= threshold && Math.Abs(deltaY) <= threshold;
    }
}
