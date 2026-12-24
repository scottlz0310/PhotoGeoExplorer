namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// 視点に応じた、小地域の境界の取得条件。少しの移動・拡大で取り直さないよう、表示範囲より広く、整数のズーム段階ごとに決める
/// </summary>
/// <param name="Level">整数のズーム段階</param>
/// <param name="Extent">取得する範囲</param>
/// <param name="Tolerance">線を簡略化するときに許すずれ（m）</param>
internal readonly record struct AreaBoundaryQuery(int Level, GeoExtent Extent, double Tolerance)
{
    /// <summary>境界を表示する最小のズーム。これより広い範囲では、市街地の区画が密集して背景の地図が読めない</summary>
    internal const double MinLogicalZoom = 14;

    // 先読みの量（表示面の幅・高さに対する、片側の割合）。半画面分の移動まで取り直さない
    private const double MarginRatio = 0.5;

    // 許すずれ（論理ピクセル）。隣り合う区画を別々に簡略化しても、共有する線が 2 本に見えない小ささにする
    private const double TolerancePixels = 0.25;

    // 段階ちょうどのズームが、浮動小数点の誤差で 1 つ下の段階にならないようにする
    private const double ZoomEpsilon = 1e-6;

    /// <summary>この視点で境界を表示するかどうか。</summary>
    internal static bool IsVisibleAt(MapViewState view) => view.HasSize && IsVisibleAt(WebMercator.LogicalZoomFromResolution(view.Resolution));

    /// <summary>このズームで境界を表示するかどうか。</summary>
    internal static bool IsVisibleAt(double logicalZoom) => logicalZoom >= MinLogicalZoom - ZoomEpsilon;

    /// <summary>視点に合う取得条件を返す。</summary>
    internal static AreaBoundaryQuery For(MapViewState view)
    {
        var level = LevelOf(view);
        return new AreaBoundaryQuery(level, GeoExtent.FromView(view, MarginRatio), WebMercator.ResolutionFromLogicalZoom(level) * TolerancePixels);
    }

    /// <summary>この条件で取得した境界を、視点の表示にそのまま使えるかどうか。</summary>
    internal bool Covers(MapViewState view) => LevelOf(view) == Level && Extent.Contains(GeoExtent.FromView(view));

    private static int LevelOf(MapViewState view) => (int)Math.Floor(WebMercator.LogicalZoomFromResolution(view.Resolution) + ZoomEpsilon);
}
