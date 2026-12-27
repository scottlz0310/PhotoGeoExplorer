using System;
using PhotoGeoExplorer.Models;

namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// 表示面上の位置が、撮影方向の扇形の中にあるかを求める。描画と同じ寸法（<see cref="Radius"/>）を使う。
/// </summary>
internal static class ViewConeHitTester
{
    /// <summary>扇形の半径（論理ピクセル）。撮影距離は分からないため、画面上の固定の大きさにする。</summary>
    internal const double Radius = 96;

    internal static bool Contains(MapViewState view, GeoPoint position, ShotDirection direction, double screenX, double screenY)
    {
        ArgumentNullException.ThrowIfNull(direction);

        if (!view.HasSize || !double.IsFinite(screenX) || !double.IsFinite(screenY))
        {
            return false;
        }

        var (x, y) = MapViewProjection.ToScreen(view, position);
        // 描画と同じだけ、傾いた地面に寝かせてつぶす
        var (shear, scaleY) = MapViewProjection.GroundTiltAt(view, x, y);
        var dy = (screenY - y) / scaleY;
        var dx = screenX - x - (shear * dy);
        if ((dx * dx) + (dy * dy) > Radius * Radius)
        {
            return false;
        }

        // 画面の上を 0 度とした時計回りの角度に、画面の上の方位を足すと、地図の上の方位になる
        var bearing = (Math.Atan2(dx, -dy) * 180 / Math.PI) + view.Bearing;
        return MapViewProjection.BearingDistance(bearing, direction.Degrees) <= direction.HorizontalFieldOfViewDegrees / 2;
    }
}
