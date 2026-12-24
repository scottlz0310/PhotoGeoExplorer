using PhotoGeoExplorer.Services.MapRendering;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// 小地域（町丁・字等）1 件分の境界
/// </summary>
/// <param name="KeyCode">e-Stat の KEY_CODE。飛び地は、同じコードの別の境界になる</param>
/// <param name="Rings">外周と穴の輪（始点と終点は同じ）。穴は偶奇規則で抜く</param>
internal sealed record AreaBoundary(string KeyCode, IReadOnlyList<IReadOnlyList<WorldPoint>> Rings);

/// <summary>
/// 導入済みの地域データから、範囲内の小地域の境界を返す。通信はしない
/// </summary>
internal interface IAreaBoundaryProvider
{
    /// <summary>
    /// 地域データが追加・置換・削除され、これまでの結果が古くなった
    /// </summary>
    event EventHandler? Invalidated;

    /// <param name="extent">範囲</param>
    /// <param name="tolerance">線を簡略化するときに許すずれ（Web メルカトルのメートル）</param>
    /// <param name="cancellationToken">取り消し</param>
    /// <returns>範囲にかかる陸の小地域。データが導入されていなければ空</returns>
    /// <exception cref="IOException">地域データを読めなかった</exception>
    Task<IReadOnlyList<AreaBoundary>> GetBoundariesAsync(GeoExtent extent, double tolerance, CancellationToken cancellationToken);
}
