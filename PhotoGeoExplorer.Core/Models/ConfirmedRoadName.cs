namespace PhotoGeoExplorer.Models;

/// <summary>
/// 利用者が写真ごとに確定した道路名（最寄り道路の候補から選んだもの）
/// </summary>
/// <param name="Name">名称。名称のない道路は null</param>
/// <param name="Ref">路線番号。なければ null</param>
/// <remarks>
/// <see cref="RoadNameCandidate"/> から距離を除いたもの。<paramref name="Name"/> と <paramref name="Ref"/> の少なくとも一方がある
/// </remarks>
internal sealed record ConfirmedRoadName(string? Name, string? Ref)
{
    public static ConfirmedRoadName From(RoadNameCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return new ConfirmedRoadName(candidate.Name, candidate.Ref);
    }

    /// <summary>
    /// 確定した道路が、この候補の道路か。UI の言語を変えて確定時と表記が違っても、別の言語の名前が同じなら同じ道路とする
    /// </summary>
    public bool Matches(RoadNameCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return Ref == candidate.Ref
            && (Name == candidate.Name || (Name is not null && candidate.OtherNames.Contains(Name, StringComparer.Ordinal)));
    }

    /// <returns>
    /// 候補のうち、確定した道路にあたるものの位置。表記が同じ候補、現地の名前が同じ候補、別の言語の名前が同じ候補の順に選ぶ。無ければ -1
    /// </returns>
    public int FindIn(IReadOnlyList<RoadNameCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        var index = IndexOf(candidates, candidate => Name == candidate.Name && Ref == candidate.Ref);
        if (index < 0)
        {
            index = IndexOf(candidates, candidate => Name == candidate.LocalName && Ref == candidate.Ref);
        }

        return index < 0 ? IndexOf(candidates, Matches) : index;
    }

    private static int IndexOf(IReadOnlyList<RoadNameCandidate> candidates, Func<RoadNameCandidate, bool> predicate)
    {
        for (var i = 0; i < candidates.Count; i++)
        {
            if (predicate(candidates[i]))
            {
                return i;
            }
        }

        return -1;
    }
}
