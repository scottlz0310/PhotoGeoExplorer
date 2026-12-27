using PhotoGeoExplorer.Services.PanZoom;

namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// 地図の視点へ、ジェスチャー 1 回分を適用する純粋な計算（#362 段階 1）。視点の状態は持たない。
/// </summary>
/// <remarks>
/// 向きや傾きのついた視点でも、移動量は画面の向きで受ける。
/// </remarks>
internal static class MapViewGesture
{
    // 表示面の中心の近くを引いたときに、わずかな動きで大きく回らないようにする距離（論理ピクセル）
    private const double MinRotationRadius = 100;

    /// <summary>
    /// 表示面の中心をつまんで回すように引いたときの、地図の回転（度。画面上で時計回りが正）。引いた地点は、指やポインターについて動く。傾いた地図では、地面の上の角度で測る。
    /// </summary>
    internal static double RotationFromDrag(MapViewState view, PanZoomPoint from, PanZoomPoint to)
    {
        var (x, y) = MapViewProjection.ToGroundOffset(view, from.X, from.Y);
        var (toX, toY) = MapViewProjection.ToGroundOffset(view, to.X, to.Y);
        var radiusSquared = Math.Max((x * x) + (y * y), MinRotationRadius * MinRotationRadius);
        return ((x * (toY - y)) - (y * (toX - x))) / radiusSquared * 180 / Math.PI;
    }

    /// <summary>
    /// <paramref name="pivot"/> の下にある地点が、拡大のあと <c>pivot + 移動量</c> の位置へ移る視点を返す。
    /// </summary>
    /// <param name="view">適用前の視点。大きさが確定していないときは、そのまま返す</param>
    /// <param name="pivot">拡大の基準（表示面の左上が原点、論理ピクセル）</param>
    /// <param name="scaleFactor">倍率の変化（2 なら 2 倍に拡大）</param>
    /// <param name="translationX">X の移動量（論理ピクセル）</param>
    /// <param name="translationY">Y の移動量（論理ピクセル）</param>
    /// <param name="rotation">地図の回転（度。画面上で時計回りが正）。方位は、その分だけ小さくなる</param>
    /// <exception cref="ArgumentOutOfRangeException">倍率が正の有限値でないか、座標・移動量・回転が有限でないとき</exception>
    internal static MapViewState Apply(MapViewState view, PanZoomPoint pivot, double scaleFactor, double translationX, double translationY, double rotation = 0)
    {
        if (!PanZoomController.IsValidManipulation(pivot, scaleFactor, translationX, translationY) || !double.IsFinite(rotation))
        {
            throw new ArgumentOutOfRangeException(nameof(scaleFactor), "The pivot, scale factor, translation, and rotation must be finite, and the scale factor must be positive.");
        }

        if (!view.HasSize)
        {
            return view;
        }

        var world = MapViewProjection.ToWorld(view, pivot.X, pivot.Y);
        return MapViewProjection.PlaceAt(
            view with { Resolution = view.Resolution / scaleFactor, Bearing = MapViewProjection.NormalizeBearing(view.Bearing - rotation) },
            world,
            pivot.X + translationX,
            pivot.Y + translationY);
    }
}
