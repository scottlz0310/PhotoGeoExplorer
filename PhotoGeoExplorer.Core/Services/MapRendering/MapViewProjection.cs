namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// 視点（<see cref="MapViewState"/>）に対する、地球上の位置と表示面上の位置（左上が原点、論理ピクセル、Y は下向き）の変換。
/// 描画・ヒット判定・操作が同じ式（地図の向きを含む）を使うための単一の場所。大きさが確定する前の視点では、結果を信用しない。
/// </summary>
internal static class MapViewProjection
{
    /// <summary>
    /// 地球上の位置を、表示面上の位置へ変換する。
    /// </summary>
    internal static (double X, double Y) ToScreen(MapViewState view, GeoPoint position)
        => ToScreen(view, ToWorld(position));

    /// <summary>
    /// 地球上の位置を、投影座標系での位置へ変換する。緯度は Web メルカトルの上限で丸められる。
    /// </summary>
    internal static WorldPoint ToWorld(GeoPoint position)
        => new(WebMercator.FromLongitude(position.Longitude), WebMercator.FromLatitude(position.Latitude));

    /// <summary>
    /// 投影座標系での位置を、表示面上の位置へ変換する。
    /// </summary>
    internal static (double X, double Y) ToScreen(MapViewState view, WorldPoint position)
    {
        var (sin, cos) = SinCos(view.Bearing);
        var east = (position.X - view.CenterX) / view.Resolution;
        var south = (view.CenterY - position.Y) / view.Resolution;
        return (
            (view.WidthDip / 2) + (east * cos) + (south * sin),
            (view.HeightDip / 2) + (south * cos) - (east * sin));
    }

    /// <summary>
    /// 表示面上の位置を、投影座標系での位置へ変換する。
    /// </summary>
    internal static WorldPoint ToWorld(MapViewState view, double screenX, double screenY)
    {
        var (east, south) = ToGroundOffset(view, screenX, screenY);
        return new WorldPoint(view.CenterX + east, view.CenterY - south);
    }

    /// <summary>
    /// 解像度と向きを保って、<paramref name="position"/> が表示面上の指定の位置に来るように中心を移した視点を返す。
    /// </summary>
    internal static MapViewState PlaceAt(MapViewState view, WorldPoint position, double screenX, double screenY)
    {
        var (east, south) = ToGroundOffset(view, screenX, screenY);
        return view with { CenterX = position.X - east, CenterY = position.Y + south };
    }

    /// <summary>
    /// 地図の向きに合わせて傾けた、幅と高さの矩形を囲む、東西・南北の辺を持つ矩形の幅と高さ。
    /// </summary>
    internal static (double Width, double Height) RotatedBounds(double width, double height, double bearing)
    {
        var (sin, cos) = SinCos(bearing);
        return (
            (width * Math.Abs(cos)) + (height * Math.Abs(sin)),
            (width * Math.Abs(sin)) + (height * Math.Abs(cos)));
    }

    /// <summary>方位を 0 以上 360 未満の度へ直す。</summary>
    internal static double NormalizeBearing(double bearing) => ((bearing % 360) + 360) % 360;

    /// <summary>2 つの方位の差（度。0 以上 180 以下）。</summary>
    internal static double BearingDistance(double first, double second)
    {
        var difference = NormalizeBearing(first - second);
        return Math.Min(difference, 360 - difference);
    }

    /// <summary>度で表した方位の正弦と余弦。</summary>
    internal static (double Sin, double Cos) SinCos(double bearing) => Math.SinCos(bearing * Math.PI / 180);

    // 表示面の中心から見た位置を、東と南への距離（m）へ直す
    private static (double East, double South) ToGroundOffset(MapViewState view, double screenX, double screenY)
    {
        var (sin, cos) = SinCos(view.Bearing);
        var x = (screenX - (view.WidthDip / 2)) * view.Resolution;
        var y = (screenY - (view.HeightDip / 2)) * view.Resolution;
        return ((x * cos) - (y * sin), (x * sin) + (y * cos));
    }
}
