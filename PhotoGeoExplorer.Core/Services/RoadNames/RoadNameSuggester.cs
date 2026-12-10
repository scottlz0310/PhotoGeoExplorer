using System.Collections.Frozen;
using PhotoGeoExplorer.Models;
using PhotoMapStudio.Tiles.Vector;

namespace PhotoGeoExplorer.Services.RoadNames;

/// <summary>
/// OpenFreeMap（OpenMapTiles スキーマ）の <c>transportation_name</c> レイヤーから、座標の最寄りの道路名の候補を求める
/// </summary>
/// <remarks>
/// 候補は確定値ではない。種別（国道・都道府県道など）は推定せず、データにある名称と路線番号だけを返す
/// （OpenFreeMap の日本の道路は、経路網が地域区分を持たず、道路種別からの推定は外れることがある）。
/// 国道は、名称が「国道53号」の形で入っているので、そのまま名称として返る。
/// 道路の区切りと同一性は現地の名前と路線番号で決め、表示する名前だけを UI の言語に合わせて選ぶ（言語を切り替えても、候補の数・順序・番号の対応は変わらない）。
/// 残りの言語の名前は <see cref="RoadNameCandidate.OtherNames"/> に持たせる
/// </remarks>
internal sealed class RoadNameSuggester : IRoadNameSuggester
{
    /// <summary>OpenFreeMap のベクタータイルの最大ズーム</summary>
    internal const int TileZoom = 14;

    /// <summary>この距離（メートル）以内の道路だけを候補にする</summary>
    internal const double SearchRadiusMeters = 50d;

    internal const int MaxCandidates = 3;

    private const string LayerName = "transportation_name";

    // 歩行者用の経路（path。駅のホームなど）や農林道（track）は、「道路名」として出すと不自然なので候補にしない
    private static readonly FrozenSet<string> RoadClasses = new[]
    {
        "motorway", "trunk", "primary", "secondary", "tertiary", "minor", "service",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly char[] ValueSeparators = [';'];

    private const char RouteSeparator = '・';

    // 先にあるほど優先する。地図の地名・道路名（OpenMapTilesLabelLanguage）と同じ順
    private static readonly string[] JapaneseNameKeys = ["name:ja", "name"];
    private static readonly string[] EnglishNameKeys = ["name:en", "name:latin", "name"];
    // 道路の区切りと同一性に使う順。UI の言語には依存させない
    private static readonly string[] IdentityNameKeys = ["name", "name:ja", "name:latin", "name:en"];

    private readonly IRoadTileSource _tiles;
    private readonly string[] _nameKeys;

    public RoadNameSuggester(IRoadTileSource tiles, RoadNameLanguage language)
    {
        _tiles = tiles ?? throw new ArgumentNullException(nameof(tiles));
        _nameKeys = language == RoadNameLanguage.Japanese ? JapaneseNameKeys : EnglishNameKeys;
    }

    public async Task<IReadOnlyList<RoadNameCandidate>> SuggestAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken)
    {
        // 撮影位置は EXIF から読むため、メルカトルで表せない値（極付近・非数）が来ることがある
        if (!RoadTileGeometry.IsRepresentable(latitude, longitude))
        {
            return [];
        }

        var (tileX, tileY) = RoadTileGeometry.ToTileCoordinates(latitude, longitude, TileZoom);
        var tileWidthMeters = RoadTileGeometry.TileWidthMeters(latitude, TileZoom);
        var nearest = new Dictionary<(string? Identity, string? Ref), Accumulator>();

        foreach (var (x, y) in SelectTiles(tileX, tileY, tileWidthMeters))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tile = await _tiles.GetTileAsync(x, y, cancellationToken).ConfigureAwait(false);
            if (tile?.GetLayer(LayerName) is not { } layer)
            {
                continue;
            }

            // 地点が、このタイルの外にあることもある（隣接タイルの道路を調べるとき）。座標はタイルの単位で、タイルの外へはみ出してよい
            var extent = (double)layer.Extent;
            var metersPerUnit = tileWidthMeters / extent;
            var pointX = (tileX - x) * extent;
            var pointY = (tileY - y) * extent;

            foreach (var feature in layer.Features)
            {
                Collect(feature, pointX, pointY, metersPerUnit, nearest);
            }
        }

        // 同じ距離でも、UI の言語で順序と件数が変わらないように、現地の名前と番号で並べる
        var shown = MergeSegments(nearest.Values)
            .OrderBy(road => road.DistanceMeters)
            .ThenBy(road => road.Identity, StringComparer.Ordinal)
            .ThenBy(road => road.Ref, StringComparer.Ordinal)
            .Take(MaxCandidates)
            .ToList();

        return [.. shown.Select(road => ToCandidate(road, shown))];
    }

    /// <summary>
    /// 同じ現地の名前でも、路線番号が重ならなければ別の道路。重用区間（「53・373」と「53」）は同じ道路にする。
    /// 番号のない区間は、番号のある道路が 1 つだけならそれに含める
    /// </summary>
    private static IEnumerable<Accumulator> MergeSegments(IEnumerable<Accumulator> segments)
    {
        foreach (var group in segments.GroupBy(segment => segment.Identity, StringComparer.Ordinal))
        {
            // 名称のない道路は、番号の組ごとに分かれている
            if (group.Key is null)
            {
                foreach (var road in group)
                {
                    yield return road;
                }

                continue;
            }

            // 近い区間から順にまとめ、番号は近い区間のものにする（地物の並び順に左右されないようにする）
            var numbered = new List<Accumulator>();
            foreach (var segment in group
                .Where(segment => segment.Ref is not null)
                .OrderBy(segment => segment.DistanceMeters)
                .ThenBy(segment => segment.Ref, StringComparer.Ordinal))
            {
                var index = numbered.FindIndex(road => SharesRoute(road.Ref!, segment.Ref!));
                if (index < 0)
                {
                    numbered.Add(segment);
                }
                else
                {
                    numbered[index] = Merge(numbered[index], segment);
                }
            }

            if (group.SingleOrDefault(segment => segment.Ref is null) is { } unnumbered)
            {
                if (numbered.Count == 1)
                {
                    numbered[0] = Merge(numbered[0], unnumbered);
                }
                else
                {
                    numbered.Add(unnumbered);
                }
            }

            foreach (var road in numbered)
            {
                yield return road;
            }
        }
    }

    private static bool SharesRoute(string left, string right)
        => left.Split(RouteSeparator).Intersect(right.Split(RouteSeparator), StringComparer.Ordinal).Any();

    private static RoadNameCandidate ToCandidate(Accumulator road, List<Accumulator> shown)
    {
        // 確定は名称と番号で保存する。訳名が、番号の同じ別の道路の名前（どの言語でも）と重なると、
        // 確定がその道路に照合されることがあるので、現地の名前で出す。現地の名前と番号の組は、道路ごとに異なる
        var collides = road.Name is { } translated
            && shown.Any(other => !ReferenceEquals(other, road) && other.Ref == road.Ref && other.AllNames.Contains(translated));
        var name = collides ? road.Identity : road.Name;
        return new RoadNameCandidate(name, road.Ref, road.DistanceMeters)
        {
            LocalName = road.Identity,
            OtherNames = [.. road.AllNames.Where(other => other != name)],
        };
    }

    /// <summary>
    /// 地点を含むタイルと、地点が探索半径以内で縁に近い側の隣接タイル（斜めを含む）。地点を含むタイルが先頭
    /// </summary>
    private static List<(int X, int Y)> SelectTiles(double tileX, double tileY, double tileWidthMeters)
    {
        var x = (int)Math.Floor(tileX);
        var y = (int)Math.Floor(tileY);
        var margin = SearchRadiusMeters / tileWidthMeters;
        var inTileX = tileX - x;
        var inTileY = tileY - y;

        var columns = new List<int> { 0 };
        if (inTileX < margin)
        {
            columns.Add(-1);
        }
        else if (inTileX > 1d - margin)
        {
            columns.Add(1);
        }

        var rows = new List<int> { 0 };
        if (inTileY < margin)
        {
            rows.Add(-1);
        }
        else if (inTileY > 1d - margin)
        {
            rows.Add(1);
        }

        var tileCount = 1 << TileZoom;
        var tiles = new List<(int X, int Y)>();
        foreach (var row in rows)
        {
            foreach (var column in columns)
            {
                var candidateX = x + column;
                var candidateY = y + row;
                if (candidateX >= 0 && candidateX < tileCount && candidateY >= 0 && candidateY < tileCount)
                {
                    tiles.Add((candidateX, candidateY));
                }
            }
        }

        return tiles;
    }

    private void Collect(
        VectorTileFeature feature,
        double pointX,
        double pointY,
        double metersPerUnit,
        Dictionary<(string? Identity, string? Ref), Accumulator> nearest)
    {
        if (feature.GeometryType != VectorGeometryType.LineString
            || feature.GetString("class") is not { } roadClass
            || !RoadClasses.Contains(roadClass))
        {
            return;
        }

        var identities = SplitValues(IdentityNameKeys.Select(feature.GetString).FirstOrDefault(value => value is not null));
        var routes = SplitValues(feature.GetString("ref"));
        if (identities.Length == 0 && routes.Length == 0)
        {
            return;
        }

        var distance = DistanceMeters(feature, pointX, pointY) * metersPerUnit;
        if (distance > SearchRadiusMeters)
        {
            return;
        }

        if (identities.Length == 0)
        {
            // 名称のない路線は、番号を表示側が「路線番号 N」と整える
            var route = JoinRoutes(routes);
            Add(nearest, new Accumulator(null, null, 0, route, distance, []));
            return;
        }

        // 重なった道路の訳名は、現地の名前と同じ順で並ぶ。数が合うときだけ同じ位置どうしを対応させ、合わない言語は使わない
        string[]?[] translations = [.. _nameKeys.Select(key => Align(feature.GetString(key), identities.Length))];
        string[]?[] allTranslations = [.. IdentityNameKeys.Select(key => Align(feature.GetString(key), identities.Length))];

        for (var i = 0; i < identities.Length; i++)
        {
            // 重なった複数の道路は「名称;名称」「番号;番号」と並ぶ。数が合うときだけ、同じ位置どうしを対応させる
            var route = routes.Length == identities.Length
                ? routes[i]
                : (identities.Length == 1 ? JoinRoutes(routes) : null);

            var rank = Array.FindIndex(translations, values => values is not null);
            var name = rank < 0 ? identities[i] : translations[rank]![i];
            var allNames = new HashSet<string>(StringComparer.Ordinal) { identities[i] };
            allNames.UnionWith(allTranslations.OfType<string[]>().Select(values => values[i]));

            Add(nearest, new Accumulator(identities[i], name, rank < 0 ? _nameKeys.Length : rank, route, distance, allNames));
        }
    }

    private static string[]? Align(string? value, int count)
    {
        var values = SplitValues(value);
        return values.Length == count ? values : null;
    }

    private static void Add(Dictionary<(string? Identity, string? Ref), Accumulator> nearest, Accumulator found)
    {
        var key = (found.Identity, found.Ref);
        nearest[key] = nearest.TryGetValue(key, out var existing) ? Merge(existing, found) : found;
    }

    /// <summary>
    /// 同じ道路の区間をまとめる。距離はいちばん近いもの、番号は <paramref name="road"/> のもの。
    /// 表示名は、UI の言語に近いものを優先し（訳名のない区間がある）、同じなら近い区間のものを使う
    /// </summary>
    private static Accumulator Merge(Accumulator road, Accumulator other)
    {
        road.AllNames.UnionWith(other.AllNames);

        var preferOther = other.NameRank != road.NameRank
            ? other.NameRank < road.NameRank
            : other.DistanceMeters < road.DistanceMeters
                || (other.DistanceMeters == road.DistanceMeters && string.CompareOrdinal(other.Name, road.Name) < 0);
        return road with
        {
            Name = preferOther ? other.Name : road.Name,
            NameRank = preferOther ? other.NameRank : road.NameRank,
            DistanceMeters = Math.Min(road.DistanceMeters, other.DistanceMeters),
        };
    }

    private static double DistanceMeters(VectorTileFeature feature, double pointX, double pointY)
    {
        var best = double.MaxValue;
        foreach (var part in feature.GeometryParts)
        {
            for (var i = 0; i + 1 < part.Count; i++)
            {
                best = Math.Min(
                    best,
                    RoadTileGeometry.DistanceToSegment(pointX, pointY, part[i].X, part[i].Y, part[i + 1].X, part[i + 1].Y));
            }
        }

        return best;
    }

    private static string[] SplitValues(string? value)
        => value is null
            ? []
            : value.Split(ValueSeparators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    // 複数の路線番号は「・」でつなぐ（表示側が「路線番号 53・373」と整える）
    private static string? JoinRoutes(string[] routes) => routes.Length == 0 ? null : string.Join(RouteSeparator, routes);

    /// <param name="Identity">現地の名前。名称のない路線は null</param>
    /// <param name="Name">表示する名前</param>
    /// <param name="NameRank">表示名を取ったキーの順位（小さいほど UI の言語に近い）</param>
    private sealed record Accumulator(
        string? Identity,
        string? Name,
        int NameRank,
        string? Ref,
        double DistanceMeters,
        HashSet<string> AllNames);
}
