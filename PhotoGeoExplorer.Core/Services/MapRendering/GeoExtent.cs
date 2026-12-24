namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// 投影座標系（EPSG:3857 の m）での矩形範囲。
/// </summary>
internal readonly record struct GeoExtent(double MinX, double MinY, double MaxX, double MaxY)
{
    /// <summary>辺が接するだけの範囲は重なりとみなさない。</summary>
    public bool Intersects(GeoExtent other)
        => MinX < other.MaxX && MaxX > other.MinX && MinY < other.MaxY && MaxY > other.MinY;

    public bool Contains(GeoExtent other)
        => other.MinX >= MinX && other.MaxX <= MaxX && other.MinY >= MinY && other.MaxY <= MaxY;

    /// <summary>
    /// 表示面に写る範囲を囲む矩形を返す。地図が傾いているときは、画面の四隅を含む分だけ広くなる。大きさが確定する前の視点では、結果を信用しない。
    /// </summary>
    /// <param name="view">視点</param>
    /// <param name="marginRatio">上下左右へ広げる量（表示面の幅・高さに対する割合）</param>
    internal static GeoExtent FromView(MapViewState view, double marginRatio = 0)
    {
        var (width, height) = MapViewProjection.RotatedBounds(view.WidthDip, view.HeightDip, view.Bearing);
        var halfWidth = width * view.Resolution * (0.5 + marginRatio);
        var halfHeight = height * view.Resolution * (0.5 + marginRatio);
        return new GeoExtent(view.CenterX - halfWidth, view.CenterY - halfHeight, view.CenterX + halfWidth, view.CenterY + halfHeight);
    }
}
