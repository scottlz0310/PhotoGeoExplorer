namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>投影座標系（EPSG:3857 の m）での位置。</summary>
internal readonly record struct WorldPoint(double X, double Y);
