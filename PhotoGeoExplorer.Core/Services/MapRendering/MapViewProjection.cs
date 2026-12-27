namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// 視点（<see cref="MapViewState"/>）に対する、地球上の位置と表示面上の位置（左上が原点、論理ピクセル、Y は下向き）の変換。
/// 描画・ヒット判定・操作が同じ式（地図の向きと傾きを含む）を使うための単一の場所。大きさが確定する前の視点では、結果を信用しない。
/// </summary>
internal static class MapViewProjection
{
    /// <summary>傾きの上限（度）。これより傾けると、遠くのタイルが急に増える。</summary>
    internal const double MaxPitch = 45;

    // 表示面の高さに対する、カメラから中心までの距離。ベクター地図の描画（PhotoMapStudio.Rendering の Pitch）と同じ値にする
    private const double CameraDistanceFactor = 1.5;

    // 地平線に近い位置（表示面の外）を地面へ直すときの、奥行きの下限（真上から見たときに対する割合）。ドラッグで画面の外へ出ても、遠くへ飛ばない
    private const double MinHorizonRatio = 0.1;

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
    /// 投影座標系での位置を、表示面上の位置へ変換する。傾いた地図で、カメラより手前にあって写らない位置は、表示面の外の無限遠（正の無限大）にする。
    /// </summary>
    internal static (double X, double Y) ToScreen(MapViewState view, WorldPoint position)
    {
        var (sin, cos) = SinCos(view.Bearing);
        var east = (position.X - view.CenterX) / view.Resolution;
        var south = (view.CenterY - position.Y) / view.Resolution;
        var x = (east * cos) + (south * sin);
        var y = (south * cos) - (east * sin);
        if (view.Pitch != 0)
        {
            var (pitchSin, pitchCos) = SinCos(view.Pitch);
            var depth = 1 - (y * pitchSin / CameraDistance(view));
            if (depth <= 0)
            {
                return (double.PositiveInfinity, double.PositiveInfinity);
            }

            x /= depth;
            y *= pitchCos / depth;
        }

        return ((view.WidthDip / 2) + x, (view.HeightDip / 2) + y);
    }

    /// <summary>
    /// 表示面上の位置を、投影座標系での位置へ変換する。
    /// </summary>
    internal static WorldPoint ToWorld(MapViewState view, double screenX, double screenY)
    {
        var (east, south) = ToGroundOffset(view, screenX, screenY);
        return new WorldPoint(view.CenterX + (east * view.Resolution), view.CenterY - (south * view.Resolution));
    }

    /// <summary>
    /// 解像度・向き・傾きを保って、<paramref name="position"/> が表示面上の指定の位置に来るように中心を移した視点を返す。
    /// </summary>
    internal static MapViewState PlaceAt(MapViewState view, WorldPoint position, double screenX, double screenY)
    {
        var (east, south) = ToGroundOffset(view, screenX, screenY);
        return view with { CenterX = position.X - (east * view.Resolution), CenterY = position.Y + (south * view.Resolution) };
    }

    /// <summary>
    /// 表示面の四隅に写る地面の位置（中心から東・南への距離。論理ピクセル）。左上から時計回り。傾いた地図では台形になる。
    /// </summary>
    internal static (double East, double South)[] GroundCorners(MapViewState view)
        =>
        [
            ToGroundOffset(view, 0, 0),
            ToGroundOffset(view, view.WidthDip, 0),
            ToGroundOffset(view, view.WidthDip, view.HeightDip),
            ToGroundOffset(view, 0, view.HeightDip)
        ];

    /// <summary>
    /// 中心から見た地面の位置が、表示面の中心から左右 <paramref name="halfWidthDip"/>・上下 <paramref name="halfHeightDip"/> の範囲に収まる、最も小さい解像度（メートル／論理ピクセル）。
    /// </summary>
    /// <param name="view">視点。大きさ・向き・傾きだけを使う</param>
    /// <param name="east">東への距離（メートル）</param>
    /// <param name="south">南への距離（メートル）</param>
    /// <param name="padding">画面の向きで縦横に足す余白（メートル）</param>
    /// <param name="halfWidthDip">左右の範囲（論理ピクセル）</param>
    /// <param name="halfHeightDip">上下の範囲（論理ピクセル）</param>
    internal static double ResolutionToContain(
        MapViewState view, double east, double south, double padding, double halfWidthDip, double halfHeightDip)
    {
        var (sin, cos) = SinCos(view.Bearing);
        var (pitchSin, pitchCos) = SinCos(view.Pitch);
        var x = Math.Abs((east * cos) + (south * sin)) + padding;
        var y = (south * cos) - (east * sin);
        var depthPerDip = view.Pitch == 0 ? 0 : pitchSin / CameraDistance(view);

        // 余白は、近い側と遠い側の両方に足す。近い側（正）ほど大きく写るので、広い解像度が要る
        var near = y + padding;
        var far = y - padding;
        return Math.Max(
            (x / halfWidthDip) + (near * depthPerDip),
            Math.Max(
                near * ((pitchCos / halfHeightDip) + depthPerDip),
                -far * ((pitchCos / halfHeightDip) - depthPerDip)));
    }

    /// <summary>
    /// 地面の位置（中心から東・南への距離。論理ピクセル）を、表示面上の位置（論理ピクセル）へ移す変換。<see cref="ToScreen(MapViewState, WorldPoint)"/> と同じ投影。
    /// </summary>
    internal static PlaneTransform GroundToScreen(MapViewState view)
    {
        var (sin, cos) = SinCos(view.Bearing);
        var (pitchSin, pitchCos) = SinCos(view.Pitch);
        var depthPerDip = view.Pitch == 0 ? 0 : pitchSin / CameraDistance(view);
        var centerX = view.WidthDip / 2;
        var centerY = view.HeightDip / 2;
        var depthEast = depthPerDip * sin;
        var depthSouth = -depthPerDip * cos;
        return new PlaneTransform(
            cos + (centerX * depthEast), sin + (centerX * depthSouth), centerX,
            (-sin * pitchCos) + (centerY * depthEast), (cos * pitchCos) + (centerY * depthSouth), centerY,
            depthEast, depthSouth, 1);
    }

    /// <summary>
    /// 表示面上の位置に、地面に寝かせた図形を一定の大きさで置くときの、つぶれ方。図形の画面での奥行き（下が正）の 1 が、横へ <c>Shear</c>・縦へ <c>ScaleY</c> 動く。
    /// </summary>
    internal static (double Shear, double ScaleY) GroundTiltAt(MapViewState view, double screenX, double screenY)
    {
        if (view.Pitch == 0)
        {
            return (0, 1);
        }

        var (pitchSin, pitchCos) = SinCos(view.Pitch);
        var depthPerDip = pitchSin / CameraDistance(view);
        // 奥行きは、画面の上ほど大きい（中心が 1）
        var depth = pitchCos / (pitchCos + ((screenY - (view.HeightDip / 2)) * depthPerDip));
        return ((screenX - (view.WidthDip / 2)) * depthPerDip, pitchCos / depth);
    }

    /// <summary>表示面上の位置に写る地面の、中心から東と南への距離（論理ピクセル）。</summary>
    internal static (double East, double South) ToGroundOffset(MapViewState view, double screenX, double screenY)
    {
        var (sin, cos) = SinCos(view.Bearing);
        var x = screenX - (view.WidthDip / 2);
        var y = screenY - (view.HeightDip / 2);
        if (view.Pitch != 0)
        {
            var (pitchSin, pitchCos) = SinCos(view.Pitch);
            var depthPerDip = pitchSin / CameraDistance(view);
            y = Math.Max(y, (MinHorizonRatio - 1) * pitchCos / depthPerDip);
            var scale = 1 / (pitchCos + (y * depthPerDip));
            x *= pitchCos * scale;
            y *= scale;
        }

        return ((x * cos) - (y * sin), (x * sin) + (y * cos));
    }

    /// <summary>方位を 0 以上 360 未満の度へ直す。</summary>
    internal static double NormalizeBearing(double bearing) => ((bearing % 360) + 360) % 360;

    /// <summary>2 つの方位の差（度。0 以上 180 以下）。</summary>
    internal static double BearingDistance(double first, double second)
    {
        var difference = NormalizeBearing(first - second);
        return Math.Min(difference, 360 - difference);
    }

    private static (double Sin, double Cos) SinCos(double degrees) => Math.SinCos(degrees * Math.PI / 180);

    private static double CameraDistance(MapViewState view) => view.HeightDip * CameraDistanceFactor;
}
