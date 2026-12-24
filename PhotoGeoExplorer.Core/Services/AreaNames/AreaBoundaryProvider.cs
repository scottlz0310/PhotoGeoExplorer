using NetTopologySuite.Geometries;
using NetTopologySuite.Simplify;
using PhotoGeoExplorer.Services.MapRendering;

namespace PhotoGeoExplorer.Services.AreaNames;

/// <summary>
/// 国勢調査 小地域のポリゴンから、地図に重ねる境界を作る
/// </summary>
internal sealed class AreaBoundaryProvider : IAreaBoundaryProvider
{
    // 閉じた輪として面積を持つ最小の点数（三角形と、始点に戻る点）
    private const int MinRingPoints = 4;

    private readonly IPrefectureLocator _prefectureLocator;
    private readonly AreaDatasetCache _datasets;

    public AreaBoundaryProvider(IPrefectureLocator prefectureLocator, AreaDatasetCache datasets)
    {
        _prefectureLocator = prefectureLocator ?? throw new ArgumentNullException(nameof(prefectureLocator));
        _datasets = datasets ?? throw new ArgumentNullException(nameof(datasets));
        _datasets.Invalidated += (_, _) => Invalidated?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Invalidated;

    // 都道府県の検索と図形の変換で、呼び出し元の UI スレッドを止めない
    public Task<IReadOnlyList<AreaBoundary>> GetBoundariesAsync(GeoExtent extent, double tolerance, CancellationToken cancellationToken)
        => Task.Run(() => GetBoundariesCoreAsync(extent, tolerance, cancellationToken), cancellationToken);

    private async Task<IReadOnlyList<AreaBoundary>> GetBoundariesCoreAsync(GeoExtent extent, double tolerance, CancellationToken cancellationToken)
    {
        var area = new Envelope(
            WebMercator.ToLongitude(extent.MinX),
            WebMercator.ToLongitude(extent.MaxX),
            WebMercator.ToLatitude(extent.MinY),
            WebMercator.ToLatitude(extent.MaxY));
        var boundaries = new List<AreaBoundary>();
        foreach (var prefectureCode in _prefectureLocator.FindCandidates(area))
        {
            var dataset = await _datasets.GetAsync(prefectureCode, cancellationToken).ConfigureAwait(false);
            if (dataset is null)
            {
                continue;
            }

            foreach (var region in dataset.FindLandRegions(area))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var rings = ToRings(region.Geometry, tolerance);
                if (rings.Count > 0)
                {
                    boundaries.Add(new AreaBoundary(region.KeyCode, rings));
                }
            }
        }

        return boundaries;
    }

    private static List<IReadOnlyList<WorldPoint>> ToRings(Geometry geometry, double tolerance)
    {
        var rings = new List<IReadOnlyList<WorldPoint>>();
        for (var i = 0; i < geometry.NumGeometries; i++)
        {
            var polygon = (Polygon)geometry.GetGeometryN(i);
            foreach (var ring in polygon.InteriorRings.Prepend(polygon.ExteriorRing))
            {
                var projected = Array.ConvertAll(
                    ring.Coordinates,
                    point => new Coordinate(WebMercator.FromLongitude(point.X), WebMercator.FromLatitude(point.Y)));

                // 許すずれより小さい輪は潰れるので、描かない
                var simplified = DouglasPeuckerLineSimplifier.Simplify(projected, tolerance);
                if (simplified.Length >= MinRingPoints)
                {
                    rings.Add(Array.ConvertAll(simplified, point => new WorldPoint(point.X, point.Y)));
                }
            }
        }

        return rings;
    }
}
