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
    /// 表示面に写る範囲を囲む矩形を返す。地図が回っているときや傾いているときは、画面の四隅に写る地面を含む分だけ広くなる。大きさが確定する前の視点では、結果を信用しない。
    /// </summary>
    /// <param name="view">視点</param>
    /// <param name="marginRatio">上下左右へ広げる量（写る範囲を囲む矩形の幅・高さに対する割合）</param>
    internal static GeoExtent FromView(MapViewState view, double marginRatio = 0)
    {
        var corners = MapViewProjection.GroundCorners(view);
        var west = corners.Min(c => c.East);
        var east = corners.Max(c => c.East);
        var north = corners.Min(c => c.South);
        var south = corners.Max(c => c.South);
        var marginX = (east - west) * marginRatio;
        var marginY = (south - north) * marginRatio;
        return new GeoExtent(
            view.CenterX + ((west - marginX) * view.Resolution),
            view.CenterY - ((south + marginY) * view.Resolution),
            view.CenterX + ((east + marginX) * view.Resolution),
            view.CenterY - ((north - marginY) * view.Resolution));
    }
}
