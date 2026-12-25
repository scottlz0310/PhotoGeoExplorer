using PhotoGeoExplorer.Services.MapRendering;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// 拡大・縮小や回転の操作の途中であること（#389 順序 7、#475）。途中の階層のタイルは届く前に要らなくなるので、背景は、この間の取得を絞る。
/// </summary>
/// <param name="Destination">
/// 行き先の視点。ホイールは回した時点で分かる。ピンチは指を離すまで分からないので <see langword="null"/>。
/// 回転だけのジェスチャーは、階層が変わらないので、いまの視点
/// </param>
internal readonly record struct MapZooming(MapViewState? Destination);
