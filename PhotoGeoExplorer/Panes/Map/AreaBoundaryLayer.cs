using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 地図に重ねる字地名の境界
/// </summary>
/// <param name="Boundaries">境界。1 件以上</param>
/// <param name="HighlightedKeyCode">強調する小地域（選択中の写真の撮影位置）。なければ <see langword="null"/></param>
internal sealed record AreaBoundaryLayer(IReadOnlyList<AreaBoundary> Boundaries, string? HighlightedKeyCode);

/// <summary>
/// 視点に写る境界を取得する。重ねる境界がなければ <see langword="null"/> を返す
/// </summary>
internal delegate Task<AreaBoundaryLayer?> AreaBoundaryLoader(MapViewState view, CancellationToken cancellationToken);
