using PhotoGeoExplorer.Models;

namespace PhotoGeoExplorer.Services.AreaNames;

/// <summary>
/// 国勢調査 小地域のポリゴンへの内包判定で、座標から字地名を求める
/// </summary>
internal sealed class AreaNameResolver : IAreaNameResolver
{
    private readonly IPrefectureLocator _prefectureLocator;
    private readonly AreaDatasetCache _datasets;

    public AreaNameResolver(IPrefectureLocator prefectureLocator, AreaDatasetCache datasets)
    {
        _prefectureLocator = prefectureLocator ?? throw new ArgumentNullException(nameof(prefectureLocator));
        _datasets = datasets ?? throw new ArgumentNullException(nameof(datasets));
        _datasets.Invalidated += (_, _) => ResultsInvalidated?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? ResultsInvalidated;

    public async Task<AreaName?> ResolveAsync(double latitude, double longitude, CancellationToken cancellationToken)
    {
        var candidates = _prefectureLocator.FindCandidates(latitude, longitude);
        AreaMatch? best = null;
        foreach (var prefectureCode in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dataset = await _datasets.GetAsync(prefectureCode, cancellationToken).ConfigureAwait(false);
            var match = dataset?.Find(latitude, longitude);
            if (match is null)
            {
                continue;
            }

            // 陸の町丁字への内包は、他の都道府県の結果で覆らない
            if (!match.IsWater && !match.Name.SnappedToNearest)
            {
                return match.Name;
            }

            if (best is null || IsBetter(match, best))
            {
                best = match;
            }
        }

        return best?.Name;
    }

    // 候補の都道府県をまたいでも、AreaDataset.Find と同じ優先順位にする:
    // 30m 以内の陸（近い順）→ 内包する水面 → 30m 以内の水面（近い順）
    private static bool IsBetter(AreaMatch candidate, AreaMatch current)
        => candidate.IsWater != current.IsWater
            ? !candidate.IsWater
            : candidate.DistanceMeters < current.DistanceMeters;
}
