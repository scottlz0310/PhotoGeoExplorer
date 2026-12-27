namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>画面上の矩形（論理ピクセル。原点は左上、y は下向き）。</summary>
internal readonly record struct ScreenRect(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
}

/// <summary>
/// 表示範囲画像を、現在の視点の画面上のどこへ・どの品質で描くかの計算。
/// 画像は描いた時点の視点で作られるため、操作中は視点とずれる。画面での置き先を求めて拡大・移動・回転させることで、
/// 直前の画像が地図の動きに追従する。
/// </summary>
internal static class ViewExtentPlacement
{
    /// <summary>
    /// これ未満の拡大率（縮小表示）では、ミップマップを使う。使わないと縮小のエイリアシングで線や文字が崩れ、
    /// 位置がずれて見える。
    /// </summary>
    internal const double MipmapScaleThreshold = 0.9;

    /// <summary>
    /// <paramref name="drawn"/> の視点で描いた画像を、<paramref name="current"/> の視点の画面へ置く矩形。
    /// 向きが違うときは、この矩形を、その中心のまわりに <see cref="RotationDegrees"/> だけ回して描く。
    /// </summary>
    public static ScreenRect ToScreenRect(MapViewState drawn, MapViewState current)
    {
        var (x, y) = MapViewProjection.ToScreen(current, new WorldPoint(drawn.CenterX, drawn.CenterY));
        var scale = drawn.Resolution / current.Resolution;
        var halfWidth = drawn.WidthDip * scale / 2;
        var halfHeight = drawn.HeightDip * scale / 2;
        return new ScreenRect(x - halfWidth, y - halfHeight, x + halfWidth, y + halfHeight);
    }

    /// <summary>
    /// 中心のまわりにどれだけ回しても、画面の隅が欠けない大きさ（対角線を一辺とする正方形）の視点。回転中の画像に使う。
    /// </summary>
    public static MapViewState CoverAnyBearing(MapViewState view)
    {
        var diagonal = Math.Ceiling(Math.Sqrt((view.WidthDip * view.WidthDip) + (view.HeightDip * view.HeightDip)));
        return view with { WidthDip = diagonal, HeightDip = diagonal };
    }

    // 傾いた地図の操作中に、画面より広く描いておく割合。約 10 度の回転まで隅が欠けず、画素数は 1.7 倍に収まる
    private const double TiltedCoverScale = 1.3;

    /// <summary>
    /// 傾いた地図の操作中の画像に使う、画面より一回り広い視点。遠くまで写るので、どの向きでも足りる大きさにはできない。
    /// </summary>
    public static MapViewState CoverTilted(MapViewState view)
        => view with { WidthDip = Math.Ceiling(view.WidthDip * TiltedCoverScale), HeightDip = Math.Ceiling(view.HeightDip * TiltedCoverScale) };

    /// <summary>
    /// <paramref name="drawn"/> の視点で描いた画像（論理ピクセル）を、<paramref name="current"/> の視点の画面へ移す変換。どちらかが傾いているときに使う。
    /// </summary>
    public static PlaneTransform ToScreenTransform(MapViewState drawn, MapViewState current)
        => MapViewProjection.GroundToScreen(current)
            * PlaneTransform.Translation((drawn.CenterX - current.CenterX) / current.Resolution, (current.CenterY - drawn.CenterY) / current.Resolution)
            * PlaneTransform.Scaling(drawn.Resolution / current.Resolution)
            * MapViewProjection.GroundToScreen(drawn).Invert();

    /// <summary>描いた時点の画像を、現在の視点の向きに合わせて回す角度（度。画面上で時計回りが正）。</summary>
    public static double RotationDegrees(MapViewState drawn, MapViewState current) => drawn.Bearing - current.Bearing;

    /// <summary>
    /// 画像の拡大率（描画先の物理ピクセル幅 / 画像の画素幅）。論理ピクセルで比べない。DPI が 100% を超えると、
    /// 同じ画素寸法でも論理ピクセルでは 1/密度（150% で 0.67）になり、等倍なのに縮小用の補間へ入って遅くなる。
    /// </summary>
    public static double ComputeScale(ScreenRect destination, double deviceScale, int imageWidthPixels)
    {
        if (imageWidthPixels <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(imageWidthPixels), imageWidthPixels, "画像の画素幅は正の値でなければならない。");
        }

        return destination.Width * deviceScale / imageWidthPixels;
    }

    public static bool ShouldUseMipmaps(double scale) => scale < MipmapScaleThreshold;
}
