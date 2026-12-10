using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services.RoadNames;
using PhotoMapStudio.Tiles.Vector;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public class RoadNameSuggesterTests
{
    // 京都市内のタイル（z14）。地点を、このタイルの中心（4096 単位の座標で 2048, 2048）に置く
    private const int TileX = 14370;
    private const int TileY = 6489;
    private const double Extent = 4096d;

    [Theory]
    [InlineData(0d, true)]
    [InlineData(30d, true)]
    [InlineData(49d, true)]
    [InlineData(51d, false)]
    [InlineData(60d, false)]
    public async Task OnlyRoadsWithinTheSearchRadiusAreCandidates(double offsetMeters, bool expected)
    {
        var tiles = new FakeRoadTileSource { [(TileX, TileY)] = Tile(Road("四条通", "primary", HorizontalLine(offsetMeters))) };

        var candidates = await Suggest(tiles, 0.5, 0.5).ConfigureAwait(true);

        Assert.Equal(expected, candidates.Count == 1);
        if (expected)
        {
            Assert.Equal("四条通", candidates[0].Name);
            Assert.InRange(candidates[0].DistanceMeters, offsetMeters - 0.5, offsetMeters + 0.5);
        }
    }

    [Fact]
    public async Task RoadsAreGroupedByNameWithTheShortestDistanceAndOrderedNearestFirst()
    {
        var tiles = new FakeRoadTileSource
        {
            [(TileX, TileY)] = Tile(
                Road("河原町通", "primary", HorizontalLine(40)),
                Road("四条通", "primary", HorizontalLine(20)),
                Road("四条通", "primary", HorizontalLine(10)),
                Road("寺町通", "minor", HorizontalLine(30))),
        };

        var candidates = await Suggest(tiles, 0.5, 0.5).ConfigureAwait(true);

        string[] expected = ["四条通", "寺町通", "河原町通"];
        Assert.Equal(expected, candidates.Select(candidate => candidate.Name));
        Assert.InRange(candidates[0].DistanceMeters, 9.5, 10.5);
    }

    [Fact]
    public async Task AtMostThreeCandidatesAreReturned()
    {
        var tiles = new FakeRoadTileSource
        {
            [(TileX, TileY)] = Tile(
                Enumerable.Range(1, 5).Select(index => Road($"道{index}", "minor", HorizontalLine(index * 5))).ToArray()),
        };

        var candidates = await Suggest(tiles, 0.5, 0.5).ConfigureAwait(true);

        string[] expected = ["道1", "道2", "道3"];
        Assert.Equal(expected, candidates.Select(candidate => candidate.Name));
    }

    [Theory]
    [InlineData("丸の内仲通り", "Marunouchi Naka-dori", "丸の内仲通り")]
    [InlineData(null, "Marunouchi Naka-dori", "Marunouchi Naka-dori")]
    [InlineData("丸の内仲通り", null, "丸の内仲通り")]
    public async Task TheJapaneseNameIsPreferredToTheDefaultName(string? nameJa, string? name, string expected)
    {
        var tiles = new FakeRoadTileSource { [(TileX, TileY)] = Tile(Road(name, "tertiary", HorizontalLine(10), nameJa: nameJa)) };

        var candidates = await Suggest(tiles, 0.5, 0.5).ConfigureAwait(true);

        Assert.Equal(expected, Assert.Single(candidates).Name);
    }

    [Theory]
    [InlineData("国道53号", "53;373", "国道53号", "53・373")]
    [InlineData("山の手通り", "203", "山の手通り", "203")]
    [InlineData("丸山通", null, "丸山通", null)]
    [InlineData(null, "203", null, "203")]
    [InlineData(null, "203;1172", null, "203・1172")]
    public async Task TheNameAndTheRouteNumbersAreReturnedWithoutInferringTheRoadType(
        string? name,
        string? route,
        string? expectedName,
        string? expectedRoute)
    {
        var tiles = new FakeRoadTileSource { [(TileX, TileY)] = Tile(Road(name, "secondary", HorizontalLine(10), route: route)) };

        var candidates = await Suggest(tiles, 0.5, 0.5).ConfigureAwait(true);

        var candidate = Assert.Single(candidates);
        Assert.Equal(expectedName, candidate.Name);
        Assert.Equal(expectedRoute, candidate.Ref);
    }

    [Fact]
    public async Task OverlappingRoadsAreSplitAndTheirRouteNumbersArePairedByPosition()
    {
        var tiles = new FakeRoadTileSource
        {
            [(TileX, TileY)] = Tile(Road("山の手通り;栗谷小西谷1号線", "minor", HorizontalLine(10), route: "203;1172")),
        };

        var candidates = await Suggest(tiles, 0.5, 0.5).ConfigureAwait(true);

        Assert.Equal(
            new[] { ("山の手通り", "203"), ("栗谷小西谷1号線", "1172") },
            candidates.Select(candidate => (candidate.Name!, candidate.Ref!)));
    }

    [Fact]
    public async Task RouteNumbersAreNotPairedWhenTheNumberOfNamesAndRoutesDiffer()
    {
        var tiles = new FakeRoadTileSource
        {
            [(TileX, TileY)] = Tile(Road("山の手通り;栗谷小西谷1号線", "minor", HorizontalLine(10), route: "203")),
        };

        var candidates = await Suggest(tiles, 0.5, 0.5).ConfigureAwait(true);

        Assert.Equal(2, candidates.Count);
        Assert.All(candidates, candidate => Assert.Null(candidate.Ref));
    }

    [Theory]
    [InlineData("motorway", true)]
    [InlineData("trunk", true)]
    [InlineData("primary", true)]
    [InlineData("secondary", true)]
    [InlineData("tertiary", true)]
    [InlineData("minor", true)]
    [InlineData("service", true)]
    [InlineData("path", false)]
    [InlineData("track", false)]
    [InlineData("motorway_construction", false)]
    [InlineData("ferry", false)]
    public async Task OnlyRoadClassesForVehiclesAndPeopleAreCandidates(string roadClass, bool expected)
    {
        var tiles = new FakeRoadTileSource { [(TileX, TileY)] = Tile(Road("名称", roadClass, HorizontalLine(10))) };

        var candidates = await Suggest(tiles, 0.5, 0.5).ConfigureAwait(true);

        Assert.Equal(expected, candidates.Count == 1);
    }

    [Fact]
    public async Task FeaturesWithoutANameOrARouteNumberAreIgnored()
    {
        var tiles = new FakeRoadTileSource { [(TileX, TileY)] = Tile(Road(null, "minor", HorizontalLine(10))) };

        var candidates = await Suggest(tiles, 0.5, 0.5).ConfigureAwait(true);

        Assert.Empty(candidates);
    }

    [Theory]
    [InlineData(VectorGeometryType.Point)]
    [InlineData(VectorGeometryType.Polygon)]
    [InlineData(VectorGeometryType.Unknown)]
    public async Task OnlyLinesAreCandidates(VectorGeometryType geometryType)
    {
        var tiles = new FakeRoadTileSource
        {
            [(TileX, TileY)] = Tile(Road("名称", "minor", HorizontalLine(10), geometryType: geometryType)),
        };

        var candidates = await Suggest(tiles, 0.5, 0.5).ConfigureAwait(true);

        Assert.Empty(candidates);
    }

    [Fact]
    public async Task ATileWithoutTheRoadLayerContributesNothing()
    {
        var tiles = new FakeRoadTileSource
        {
            [(TileX, TileY)] = new VectorTile { Layers = [new VectorTileLayer { Name = "water" }] },
        };

        Assert.Empty(await Suggest(tiles, 0.5, 0.5).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(0.5, 0.5, new[] { 0 })]
    [InlineData(0.99, 0.5, new[] { 0, 1 })]
    [InlineData(0.01, 0.5, new[] { 0, -1 })]
    public async Task NeighboringTilesAreReadOnlyWhenThePointIsNearTheirEdge(double inTileX, double inTileY, int[] columns)
    {
        var tiles = new FakeRoadTileSource();

        await Suggest(tiles, inTileX, inTileY).ConfigureAwait(true);

        Assert.Equal(
            columns.Select(column => (TileX + column, TileY)).Order().ToArray(),
            tiles.Requests.Order().ToArray());
    }

    [Fact]
    public async Task ThePointTileIsReadFirstAndACornerReadsFourTiles()
    {
        var tiles = new FakeRoadTileSource();

        await Suggest(tiles, 0.99, 0.99).ConfigureAwait(true);

        Assert.Equal((TileX, TileY), tiles.Requests[0]);
        Assert.Equal(
            new[] { (TileX, TileY), (TileX + 1, TileY), (TileX, TileY + 1), (TileX + 1, TileY + 1) }.Order().ToArray(),
            tiles.Requests.Order().ToArray());
    }

    [Fact]
    public async Task ARoadInTheNeighboringTileIsFoundFromThePointOutsideThatTile()
    {
        const double inTileX = 0.99;
        var tiles = new FakeRoadTileSource
        {
            // 隣（東）のタイルの西の縁に沿った縦線。地点からは、タイルの外へ約 0.01 タイル分
            [(TileX + 1, TileY)] = Tile(Road("東の通り", "minor", new[] { (0, 0), (0, 4096) })),
        };

        var candidates = await Suggest(tiles, inTileX, 0.5).ConfigureAwait(true);

        var candidate = Assert.Single(candidates);
        Assert.Equal("東の通り", candidate.Name);
        var expected = (1d - inTileX) * Extent * MetersPerUnit();
        Assert.InRange(candidate.DistanceMeters, expected - 0.5, expected + 0.5);
    }

    [Fact]
    public async Task AMissingTileIsSkippedAndTheOthersAreStillUsed()
    {
        var tiles = new FakeRoadTileSource
        {
            [(TileX, TileY)] = null,
            [(TileX + 1, TileY)] = Tile(Road("東の通り", "minor", new[] { (0, 0), (0, 4096) })),
        };

        var candidates = await Suggest(tiles, 0.99, 0.5).ConfigureAwait(true);

        Assert.Equal("東の通り", Assert.Single(candidates).Name);
    }

    [Theory]
    [InlineData(90d, 135d)]
    [InlineData(-89d, 135d)]
    [InlineData(double.NaN, 135d)]
    [InlineData(35d, double.PositiveInfinity)]
    [InlineData(35d, 181d)]
    public async Task ACoordinateThatCannotBeProjectedHasNoCandidatesAndReadsNoTile(double latitude, double longitude)
    {
        var tiles = new FakeRoadTileSource();
        var suggester = new RoadNameSuggester(tiles, RoadNameLanguage.Japanese);

        var candidates = await suggester.SuggestAsync(latitude, longitude, CancellationToken.None).ConfigureAwait(true);

        Assert.Empty(candidates);
        Assert.Empty(tiles.Requests);
    }

    [Fact]
    public async Task CancellationIsPropagatedFromTheTileSource()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync().ConfigureAwait(true);
        var tiles = new FakeRoadTileSource();
        var (latitude, longitude) = PointAt(0.5, 0.5);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new RoadNameSuggester(tiles, RoadNameLanguage.Japanese).SuggestAsync(latitude, longitude, cancellation.Token)).ConfigureAwait(true);
    }

    [Fact]
    public async Task FailuresOfTheTileSourceAreNotHidden()
    {
        var tiles = new FakeRoadTileSource { Failure = new HttpRequestException("offline") };
        var (latitude, longitude) = PointAt(0.5, 0.5);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => new RoadNameSuggester(tiles, RoadNameLanguage.Japanese).SuggestAsync(latitude, longitude, CancellationToken.None)).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(35d)]
    [InlineData(43.3d)]
    public void MetersPerUnitAtTheTileMatchesTheKnownWebMercatorScale(double latitude)
    {
        // z14 のタイル幅（メートル）は、赤道での 2445 m ほどに、緯度の余弦を掛けたもの
        var expected = 2445.98490512564 * Math.Cos(latitude * Math.PI / 180d);

        Assert.Equal(expected, RoadTileGeometry.TileWidthMeters(latitude, 14), precision: 3);
    }

    // 地図の地名と同じ順で選ぶ。残りの言語の名前は、確定した名前の照合のために持たせる
    [Theory]
    [InlineData(true, "山手通り", new[] { "Yamate Avenue", "Yamate-dori", "山の手通り" })]
    [InlineData(false, "Yamate Avenue", new[] { "Yamate-dori", "山の手通り", "山手通り" })]
    public async Task TheNameFollowsTheUiLanguage(bool japanese, string expected, string[] expectedOthers)
    {
        var road = Road("山の手通り", "minor", HorizontalLine(10), nameJa: "山手通り", nameEn: "Yamate Avenue", nameLatin: "Yamate-dori");
        var tiles = new FakeRoadTileSource { [(TileX, TileY)] = Tile(road) };
        var language = japanese ? RoadNameLanguage.Japanese : RoadNameLanguage.English;

        var candidate = Assert.Single(await SuggestAt(tiles, language).ConfigureAwait(true));

        Assert.Equal(expected, candidate.Name);
        Assert.Equal(expectedOthers, candidate.OtherNames.Order(StringComparer.Ordinal));
    }

    [Theory]
    // 英語名が無ければローマ字表記、どちらも無ければ現地の名前
    [InlineData("Shijo-dori", "Shijo-dori")]
    [InlineData(null, "四条通")]
    public async Task EnglishFallsBackToTheLatinNameAndThenToTheLocalName(string? nameLatin, string expected)
    {
        var road = Road("四条通", "primary", HorizontalLine(10), nameLatin: nameLatin);
        var tiles = new FakeRoadTileSource { [(TileX, TileY)] = Tile(road) };

        var candidate = Assert.Single(await SuggestAt(tiles, RoadNameLanguage.English).ConfigureAwait(true));

        Assert.Equal(expected, candidate.Name);
    }

    [Fact]
    public async Task OtherNamesOfOverlappingRoadsArePairedByPositionOnlyWhenTheCountsMatch()
    {
        var road = Road("甲通り;乙通り", "minor", HorizontalLine(10), nameEn: "Kou Street;Otsu Street", nameLatin: "Kou-dori");
        var tiles = new FakeRoadTileSource { [(TileX, TileY)] = Tile(road) };

        var candidates = await SuggestAt(tiles, RoadNameLanguage.Japanese).ConfigureAwait(true);

        Assert.Equal(["Kou Street"], candidates.Single(candidate => candidate.Name == "甲通り").OtherNames);
        Assert.Equal(["Otsu Street"], candidates.Single(candidate => candidate.Name == "乙通り").OtherNames);
    }

    // 英語名が同じでも現地の名前が違えば別の道路。まとめず、確定を区別できるように現地の名前で出す
    [Fact]
    public async Task DifferentRoadsWithTheSameTranslatedNameStaySeparate()
    {
        var tiles = new FakeRoadTileSource
        {
            [(TileX, TileY)] = Tile(
                Road("甲通り", "minor", HorizontalLine(5), nameEn: "Central Street"),
                Road("乙通り", "minor", HorizontalLine(30), nameEn: "Central Street")),
        };

        var candidates = await SuggestAt(tiles, RoadNameLanguage.English).ConfigureAwait(true);

        Assert.Equal(["甲通り", "乙通り"], candidates.Select(candidate => candidate.Name));
        Assert.All(candidates, candidate => Assert.Equal(["Central Street"], candidate.OtherNames));
        Assert.Equal(1, new ConfirmedRoadName("乙通り", null).FindIn(candidates));
    }

    [Fact]
    public async Task TheSameTranslatedNameIsKeptWhenTheRouteNumbersTellTheRoadsApart()
    {
        var tiles = new FakeRoadTileSource
        {
            [(TileX, TileY)] = Tile(
                Road("甲通り", "minor", HorizontalLine(5), route: "12", nameEn: "Central Street"),
                Road("乙通り", "minor", HorizontalLine(30), route: "34", nameEn: "Central Street")),
        };

        var candidates = await SuggestAt(tiles, RoadNameLanguage.English).ConfigureAwait(true);

        Assert.Equal(["Central Street", "Central Street"], candidates.Select(candidate => candidate.Name));
        Assert.Equal(["12", "34"], candidates.Select(candidate => candidate.Ref));
        Assert.Equal(1, new ConfirmedRoadName("乙通り", "34").FindIn(candidates));
    }

    // 訳名の数が現地の名前と合わなくても、道路の分け方と路線番号の対応は UI の言語で変わらない
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATranslationWithADifferentCountDoesNotChangeHowRoadsAreSplit(bool japanese)
    {
        var road = Road("甲通り;乙通り", "minor", HorizontalLine(10), route: "12;34", nameEn: "Kou Street");
        var tiles = new FakeRoadTileSource { [(TileX, TileY)] = Tile(road) };
        var language = japanese ? RoadNameLanguage.Japanese : RoadNameLanguage.English;

        var candidates = await SuggestAt(tiles, language).ConfigureAwait(true);

        Assert.Equal(
            [("甲通り", "12"), ("乙通り", "34")],
            candidates.OrderBy(candidate => candidate.Ref, StringComparer.Ordinal).Select(candidate => (candidate.Name!, candidate.Ref!)));
        Assert.NotEqual(-1, new ConfirmedRoadName("甲通り", "12").FindIn(candidates));
    }

    // 訳名のない区間があっても同じ道路は 1 件にまとめ、訳名と、いちばん近い距離を使う
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SegmentsOfOneRoadShareTheTranslatedNameAndTheShortestDistance(bool translatedFirst)
    {
        var translated = Road("山手通り", "minor", HorizontalLine(20), nameEn: "Yamate Avenue");
        var untranslated = Road("山手通り", "minor", HorizontalLine(5));
        var tiles = new FakeRoadTileSource
        {
            [(TileX, TileY)] = translatedFirst ? Tile(translated, untranslated) : Tile(untranslated, translated),
        };

        var candidate = Assert.Single(await SuggestAt(tiles, RoadNameLanguage.English).ConfigureAwait(true));

        Assert.Equal("Yamate Avenue", candidate.Name);
        Assert.Equal(["山手通り"], candidate.OtherNames);
        Assert.Equal(5d, candidate.DistanceMeters, 1d);
    }

    // 現地の名前が同じでも路線番号が違えば別の道路。名称・番号・距離を混ぜない
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RoadsWithTheSameLocalNameAndDifferentRouteNumbersStaySeparate(bool fartherFirst)
    {
        var farther = Road("中央通り", "minor", HorizontalLine(30), nameJa: "乙通り", route: "34");
        var nearer = Road("中央通り", "minor", HorizontalLine(5), nameJa: "甲通り", route: "12");
        var tiles = new FakeRoadTileSource
        {
            [(TileX, TileY)] = fartherFirst ? Tile(farther, nearer) : Tile(nearer, farther),
        };

        var candidates = await SuggestAt(tiles, RoadNameLanguage.Japanese).ConfigureAwait(true);

        Assert.Equal(
            [("甲通り", "12"), ("乙通り", "34")],
            candidates.Select(candidate => (candidate.Name!, candidate.Ref!)));
        Assert.Equal(30d, candidates[1].DistanceMeters, 1d);
        Assert.Equal(1, new ConfirmedRoadName("乙通り", "34").FindIn(candidates));
    }

    // 重用区間が最寄りでも、番号の重ならない道路を吸収しない
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AConcurrentSegmentDoesNotAbsorbTheRoadsItShares(bool japanese)
    {
        var tiles = new FakeRoadTileSource
        {
            [(TileX, TileY)] = Tile(
                Road("中央通り", "minor", HorizontalLine(5), route: "12;34"),
                Road("中央通り", "minor", HorizontalLine(20), nameJa: "甲通り", route: "12"),
                Road("中央通り", "minor", HorizontalLine(30), nameJa: "乙通り", route: "34")),
        };
        var language = japanese ? RoadNameLanguage.Japanese : RoadNameLanguage.English;

        var candidates = await SuggestAt(tiles, language).ConfigureAwait(true);

        Assert.Equal(["12・34", "12", "34"], candidates.Select(candidate => candidate.Ref));
        Assert.Equal(2, new ConfirmedRoadName(japanese ? "乙通り" : "中央通り", "34").FindIn(candidates));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RouteNumbersInADifferentOrderAreTheSameRoadAndTakeTheNearerOrder(bool nearerFirst)
    {
        var nearer = Road("国道53号", "primary", HorizontalLine(5), route: "373;53");
        var farther = Road("国道53号", "primary", HorizontalLine(20), route: "53;373");
        var tiles = new FakeRoadTileSource
        {
            [(TileX, TileY)] = nearerFirst ? Tile(nearer, farther) : Tile(farther, nearer),
        };

        var candidate = Assert.Single(await SuggestAt(tiles, RoadNameLanguage.Japanese).ConfigureAwait(true));

        Assert.Equal("373・53", candidate.Ref);
        Assert.Equal(5d, candidate.DistanceMeters, 1d);
    }

    // 番号のない区間は、番号の組が 1 つだけならその道路。2 つ以上あれば、どれとも決めない
    [Fact]
    public async Task AnUnnumberedSegmentJoinsTheOnlyNumberedRoad()
    {
        var unnumbered = Road("国道53号", "primary", HorizontalLine(5));
        var numbered = Road("国道53号", "primary", HorizontalLine(20), route: "53");
        var other = Road("国道53号", "primary", HorizontalLine(30), route: "53;373");

        var single = Assert.Single(await SuggestAt(
            new FakeRoadTileSource { [(TileX, TileY)] = Tile(unnumbered, numbered) },
            RoadNameLanguage.Japanese).ConfigureAwait(true));
        var several = await SuggestAt(
            new FakeRoadTileSource { [(TileX, TileY)] = Tile(unnumbered, numbered, other) },
            RoadNameLanguage.Japanese).ConfigureAwait(true);

        Assert.Equal("53", single.Ref);
        Assert.Equal(5d, single.DistanceMeters, 1d);
        Assert.Equal([null, "53", "53・373"], several.Select(candidate => candidate.Ref));
    }

    // 現地の名前に戻した後の名前も、別の道路の訳名と重ならない
    [Fact]
    public async Task ATranslatedNameThatIsAnotherRoadsLocalNameFallsBackToo()
    {
        var tiles = new FakeRoadTileSource
        {
            [(TileX, TileY)] = Tile(
                Road("Main Road", "minor", HorizontalLine(5), nameEn: "Central Street"),
                Road("River Road", "minor", HorizontalLine(20), nameEn: "Central Street"),
                Road("Riverside Road", "minor", HorizontalLine(35), nameEn: "River Road")),
        };

        var candidates = await SuggestAt(tiles, RoadNameLanguage.English).ConfigureAwait(true);

        Assert.Equal(["Main Road", "River Road", "Riverside Road"], candidates.Select(candidate => candidate.Name));
        Assert.Equal(2, new ConfirmedRoadName("Riverside Road", null).FindIn(candidates));
    }

    // どの言語の UI で確定しても、どの言語の UI でも同じ道路に戻る
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task AConfirmedRoadIsFoundAgainInEitherLanguage(bool confirmInJapanese, bool readInJapanese)
    {
        // 訳名どうし、訳名と現地の名前が、言語をまたいで重なる道路
        var tiles = new FakeRoadTileSource
        {
            [(TileX, TileY)] = Tile(
                Road("甲", "minor", HorizontalLine(5), nameEn: "River Road"),
                Road("River Road", "minor", HorizontalLine(20), nameJa: "川通り"),
                Road("丙", "minor", HorizontalLine(35), nameJa: "甲", nameEn: "Hei Street")),
        };

        var written = await SuggestAt(tiles, Language(confirmInJapanese)).ConfigureAwait(true);
        var read = await SuggestAt(tiles, Language(readInJapanese)).ConfigureAwait(true);

        Assert.Equal(written.Select(candidate => candidate.LocalName), read.Select(candidate => candidate.LocalName));
        Assert.All(
            Enumerable.Range(0, written.Count),
            index => Assert.Equal(index, ConfirmedRoadName.From(written[index]).FindIn(read)));

        static RoadNameLanguage Language(bool japanese) => japanese ? RoadNameLanguage.Japanese : RoadNameLanguage.English;
    }

    private static Task<IReadOnlyList<RoadNameCandidate>> SuggestAt(FakeRoadTileSource tiles, RoadNameLanguage language)
    {
        var (latitude, longitude) = PointAt(0.5, 0.5);
        return new RoadNameSuggester(tiles, language).SuggestAsync(latitude, longitude, CancellationToken.None);
    }

    private static Task<IReadOnlyList<RoadNameCandidate>> Suggest(FakeRoadTileSource tiles, double inTileX, double inTileY)
    {
        var (latitude, longitude) = PointAt(inTileX, inTileY);
        return new RoadNameSuggester(tiles, RoadNameLanguage.Japanese).SuggestAsync(latitude, longitude, CancellationToken.None);
    }

    // タイル（TileX, TileY）の中の位置（0〜1）を、緯度経度にする
    private static (double Latitude, double Longitude) PointAt(double inTileX, double inTileY)
    {
        var tiles = Math.Pow(2, 14);
        var longitude = ((TileX + inTileX) / tiles * 360d) - 180d;
        var latitude = Math.Atan(Math.Sinh(Math.PI * (1d - (2d * (TileY + inTileY) / tiles)))) * 180d / Math.PI;
        return (latitude, longitude);
    }

    private static double MetersPerUnit()
        => RoadTileGeometry.TileWidthMeters(PointAt(0.5, 0.5).Latitude, 14) / Extent;

    // 地点（タイルの中心）から、南へ指定のメートルだけ離れた、タイルを横切る線
    private static (int X, int Y)[] HorizontalLine(double offsetMeters)
    {
        var y = (int)Math.Round((Extent / 2d) + (offsetMeters / MetersPerUnit()));
        return [(0, y), (4096, y)];
    }

    private static VectorTile Tile(params VectorTileFeature[] features)
        => new() { Layers = [new VectorTileLayer { Name = "transportation_name", Extent = 4096, Features = features }] };

    private static VectorTileFeature Road(
        string? name,
        string roadClass,
        (int X, int Y)[] line,
        string? nameJa = null,
        string? route = null,
        VectorGeometryType geometryType = VectorGeometryType.LineString,
        string? nameEn = null,
        string? nameLatin = null)
    {
        var properties = new Dictionary<string, object> { ["class"] = roadClass };
        if (name is not null)
        {
            properties["name"] = name;
        }

        if (nameJa is not null)
        {
            properties["name:ja"] = nameJa;
        }

        if (nameEn is not null)
        {
            properties["name:en"] = nameEn;
        }

        if (nameLatin is not null)
        {
            properties["name:latin"] = nameLatin;
        }

        if (route is not null)
        {
            properties["ref"] = route;
        }

        return new VectorTileFeature
        {
            GeometryType = geometryType,
            Properties = properties,
            GeometryParts = [line.Select(point => new VectorPoint(point.X, point.Y)).ToArray()],
        };
    }

    private sealed class FakeRoadTileSource : IRoadTileSource
    {
        private readonly Dictionary<(int X, int Y), VectorTile?> _tiles = new();

        public List<(int X, int Y)> Requests { get; } = new();

        public Exception? Failure { get; init; }

        public VectorTile? this[(int X, int Y) key]
        {
            set => _tiles[key] = value;
        }

        public Task<VectorTile?> GetTileAsync(int x, int y, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests.Add((x, y));
            if (Failure is not null)
            {
                throw Failure;
            }

            return Task.FromResult(_tiles.GetValueOrDefault((x, y)));
        }
    }
}
