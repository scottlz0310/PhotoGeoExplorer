namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// 視点（<see cref="MapViewState"/>）に対する、地球上の位置と表示面上の位置（左上が原点、論理ピクセル、Y は下向き）の変換。
/// マーカーと選択枠の描画・ヒット判定が同じ式を使うための単一の場所。
/// </summary>
internal static class MapViewProjection
{
    /// <summary>
    /// 地球上の位置を、表示面上の位置へ変換する。大きさが確定する前の視点では、結果を信用しない。
    /// </summary>
    internal static (double X, double Y) ToScreen(MapViewState view, GeoPoint position)
        => ToScreen(view, new WorldPoint(WebMercator.FromLongitude(position.Longitude), WebMercator.FromLatitude(position.Latitude)));

    /// <summary>
    /// 投影座標系での位置を、表示面上の位置へ変換する。大きさが確定する前の視点では、結果を信用しない。
    /// </summary>
    internal static (double X, double Y) ToScreen(MapViewState view, WorldPoint position)
        => (
            (view.WidthDip / 2) + ((position.X - view.CenterX) / view.Resolution),
            (view.HeightDip / 2) - ((position.Y - view.CenterY) / view.Resolution));
}
