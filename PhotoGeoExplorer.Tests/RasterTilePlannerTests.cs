using System;
using System.Collections.Generic;
using System.Linq;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class RasterTilePlannerTests
{
    private const double Epsilon = 1e-6;
    private const double ZoomZero = WebMercator.ZoomZeroResolution;
    private const double Level2TileMeters = 256 * ZoomZero / 4;

    // 階層 2（世界が 4×4 枚）で、タイルが 1 枚 256 論理ピクセルに写る解像度。中心は世界の原点
    private static MapViewState Level2View(double centerX = 0, double centerY = 0, double size = 500)
        => new(true, centerX, centerY, ZoomZero / 4, size, size);

    private static Func<TileKey, bool> Has(params TileKey[] keys)
    {
        var set = keys.ToHashSet();
        return set.Contains;
    }

    // 階層 2 は世界が 4×4 枚。タイル 1 枚が 256 論理ピクセルに写る解像度では、表示範囲と重なる枚数は、タイルの境界へ合わせたときだけ増える
    [Theory]
    [InlineData(0, 0, 500, 4)]
    [InlineData(0, 0, 256, 4)]
    [InlineData(0, 0, 1024, 16)]
    [InlineData(0, 0, 100, 4)]
    [InlineData(128, 128, 200, 1)]
    public void CountsTheTilesThatOverlapTheView(double centerPixelX, double centerPixelY, double size, int expected)
    {
        var view = Level2View(centerPixelX * ZoomZero / 4, centerPixelY * ZoomZero / 4, size);

        Assert.Equal(expected, RasterTilePlanner.CountVisibleTiles(view, 2));
    }

    [Fact]
    public void CountingMatchesThePlannedRequestsOfAnEmptyStore()
    {
        var planner = new RasterTilePlanner(0, 19);
        var view = Level2View(size: 700);

        var plan = planner.Plan(view, _ => false);

        Assert.Equal(plan.Requests.Count, RasterTilePlanner.CountVisibleTiles(view, plan.Level));
    }

    [Fact]
    public void CountingRejectsANegativeLevel()
        => Assert.Throws<ArgumentOutOfRangeException>(() => RasterTilePlanner.CountVisibleTiles(Level2View(), -1));

    [Theory]
    // 階層ちょうどの解像度
    [InlineData(0, 1.0, 0)]
    [InlineData(3, 1.0, 3)]
    [InlineData(7, 1.0, 7)]
    // 階層 3 の解像度の 0.8 倍は、階層 3（距離 0.2）が階層 4（0.3）より近い。0.7 倍は階層 4 のほうが近い
    [InlineData(3, 0.8, 3)]
    [InlineData(3, 0.7, 4)]
    // 境目は階層 3 の 0.75 倍（両側の階層から等距離）。その両側で、近いほうの階層になる
    [InlineData(3, 0.7501, 3)]
    [InlineData(3, 0.7499, 4)]
    // 世界より粗い解像度は階層 0
    [InlineData(0, 4.0, 0)]
    // 取得できる最大の階層（19）を超える細かさは 19
    [InlineData(25, 1.0, 19)]
    public void PicksTheLevelNearestInResolution(int baseLevel, double factor, int expectedLevel)
    {
        var planner = new RasterTilePlanner(0, 19);

        Assert.Equal(expectedLevel, planner.LevelFor(ZoomZero / Math.Pow(2, baseLevel) * factor));
    }

    // 細かく刻んだ解像度のすべてで、解像度の線形な距離が最も近い階層になる
    [Fact]
    public void PicksTheLevelWithTheNearestResolution()
    {
        var planner = new RasterTilePlanner(0, 19);

        for (var step = 0; step <= 2000; step++)
        {
            // 階層 0 の解像度の 2 倍から、階層 19 の 1/4 までを、対数で等間隔に刻む
            var resolution = ZoomZero * Math.Pow(2, 1 - (step * (21.0 / 2000)));

            var expected = Enumerable.Range(0, 20).MinBy(level => Math.Abs((ZoomZero / Math.Pow(2, level)) - resolution));

            Assert.Equal(expected, planner.LevelFor(resolution));
        }
    }

    [Theory]
    [InlineData(4.0, 3, 5, 3)]
    [InlineData(0.000001, 3, 5, 5)]
    [InlineData(0.25, 3, 5, 3)]
    [InlineData(0.0625, 3, 5, 4)]
    public void ClampsTheLevelToTheSourceRange(double resolutionFraction, int minLevel, int maxLevel, int expectedLevel)
    {
        var planner = new RasterTilePlanner(minLevel, maxLevel);

        Assert.Equal(expectedLevel, planner.LevelFor(ZoomZero * resolutionFraction));
    }

    [Theory]
    [InlineData(-1, 5)]
    [InlineData(5, 4)]
    public void RejectsAnInvalidLevelRange(int minLevel, int maxLevel)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new RasterTilePlanner(minLevel, maxLevel));

    [Fact]
    public void ListsTheTilesCoveringTheViewAndPlacesThemInViewCoordinates()
    {
        var planner = new RasterTilePlanner(0, 19);
        var everything = new Func<TileKey, bool>(_ => true);

        var plan = planner.Plan(Level2View(), everything);

        Assert.Equal(2, plan.Level);
        Assert.True(plan.IsComplete);
        Assert.Equal(
            [new TileKey(2, 1, 1), new TileKey(2, 2, 1), new TileKey(2, 1, 2), new TileKey(2, 2, 2)],
            plan.Draws.Select(d => d.Source));
        var first = plan.Draws[0];
        Assert.Equal(new TileRect(0, 0, 256, 256), first.SourceRect);
        Assert.Equal(-6, first.Destination.Left, Epsilon);
        Assert.Equal(-6, first.Destination.Top, Epsilon);
        Assert.Equal(256, first.Destination.Width, Epsilon);
        Assert.Equal(256, first.Destination.Height, Epsilon);
        // 隣のタイルは、ちょうど 1 枚分だけずれて並ぶ
        Assert.Equal(250, plan.Draws[1].Destination.Left, Epsilon);
        Assert.Equal(250, plan.Draws[2].Destination.Top, Epsilon);
    }

    // 表示範囲がタイル 1 枚とちょうど一致するときは、その 1 枚だけが要る（隣のタイルは正の面積で重ならない）
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 3)]
    [InlineData(0, 3)]
    [InlineData(3, 0)]
    public void NeedsOnlyTheTileWhoseBoundsMatchTheView(int tileX, int tileY)
    {
        var planner = new RasterTilePlanner(0, 19);
        var view = new MapViewState(true, (tileX + 0.5 - 2) * Level2TileMeters, (2 - (tileY + 0.5)) * Level2TileMeters, ZoomZero / 4, 256, 256);

        var plan = planner.Plan(view, Has(new TileKey(2, tileX, tileY)));

        Assert.Equal(2, plan.Level);
        Assert.True(plan.IsComplete);
        Assert.Empty(plan.Requests);
        var draw = Assert.Single(plan.Draws);
        Assert.Equal(new TileKey(2, tileX, tileY), draw.Source);
        Assert.Equal(0, draw.Destination.Left, Epsilon);
        Assert.Equal(0, draw.Destination.Top, Epsilon);
    }

    // 階層ちょうどの中間（解像度の線形な距離が同じ）は、浮動小数点の丸めによらず粗い階層になる
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(12)]
    [InlineData(18)]
    public void PicksTheCoarserLevelAtTheExactMidpoint(int coarseLevel)
    {
        var planner = new RasterTilePlanner(0, 19);
        var resolution = ZoomZero / Math.Pow(2, coarseLevel) * 0.75;

        Assert.Equal(coarseLevel, planner.LevelFor(resolution));
    }

    [Fact]
    public void ClampsTheTilesToTheWorldAtTheEdge()
    {
        var planner = new RasterTilePlanner(0, 19);
        var cornerOfTheWorld = new MapViewState(true, WebMercator.HalfWorldExtent, WebMercator.HalfWorldExtent, ZoomZero / 2, 400, 400);

        var plan = planner.Plan(cornerOfTheWorld, _ => false);

        Assert.Equal(1, plan.Level);
        Assert.Equal([new TileKey(1, 1, 0)], plan.Requests);
    }

    [Fact]
    public void RequestsTheMissingTilesNearestTheCenterFirst()
    {
        var planner = new RasterTilePlanner(0, 19);
        // 中心を、階層 2 の座標で (2.3, 2.2) の位置へずらす
        var view = Level2View(centerX: 0.3 * Level2TileMeters, centerY: -0.2 * Level2TileMeters);

        var plan = planner.Plan(view, Has(new TileKey(2, 3, 2)));

        Assert.Equal(9 - 1, plan.Requests.Count);
        Assert.Equal([new TileKey(2, 2, 2), new TileKey(2, 2, 1), new TileKey(2, 1, 2)], plan.Requests.Take(3));
        Assert.DoesNotContain(new TileKey(2, 3, 2), plan.Requests);
        Assert.False(plan.IsComplete);
    }

    [Fact]
    public void DrawsNothingForATileWithNoSubstitute()
    {
        var planner = new RasterTilePlanner(0, 19);

        var plan = planner.Plan(Level2View(), _ => false);

        Assert.Empty(plan.Draws);
        Assert.Equal(4, plan.Requests.Count);
    }

    [Theory]
    // 1 階層粗い祖先（1,0,0）の、南東の区画（128,128）が、タイル（2,1,1）にあたる
    [InlineData(1, 0, 0, 128, 128, 128)]
    // 2 階層粗い祖先（0,0,0）の、(1,1) の区画（64,64）
    [InlineData(0, 0, 0, 64, 64, 64)]
    public void SubstitutesAnAncestorSectionForAMissingTile(int ancestorZ, int ancestorX, int ancestorY, double left, double top, double size)
    {
        var planner = new RasterTilePlanner(0, 19);

        var plan = planner.Plan(Level2View(), Has(new TileKey(ancestorZ, ancestorX, ancestorY)));

        var draw = plan.Draws.First(d => d.Destination.Left < 0 && d.Destination.Top < 0);
        Assert.Equal(new TileKey(ancestorZ, ancestorX, ancestorY), draw.Source);
        Assert.Equal(new TileRect(left, top, size, size), draw.SourceRect);
        Assert.Equal(256, draw.Destination.Width, Epsilon);
    }

    [Fact]
    public void PrefersTheNearestAncestor()
    {
        var planner = new RasterTilePlanner(0, 19);

        var plan = planner.Plan(Level2View(), Has(new TileKey(1, 0, 0), new TileKey(0, 0, 0)));

        Assert.Equal(new TileKey(1, 0, 0), plan.Draws[0].Source);
    }

    [Fact]
    public void DoesNotUseAnAncestorBelowTheMinimumLevel()
    {
        var planner = new RasterTilePlanner(1, 19);

        var plan = planner.Plan(Level2View(), Has(new TileKey(0, 0, 0)));

        Assert.Empty(plan.Draws);
    }

    [Theory]
    // 階層 8 のタイル（127,127）の 6 階層上は（2,1,1）。7 階層上（1,0,0）は遠すぎて使わない
    [InlineData(2, 1, 1, true)]
    [InlineData(1, 0, 0, false)]
    public void LimitsHowFarAnAncestorIsEnlarged(int ancestorZ, int ancestorX, int ancestorY, bool expectedDrawn)
    {
        var planner = new RasterTilePlanner(0, 19);
        var view = new MapViewState(true, 0, 0, ZoomZero / 256, 100, 100);

        var plan = planner.Plan(view, Has(new TileKey(ancestorZ, ancestorX, ancestorY)));

        Assert.Equal(8, plan.Level);
        Assert.Equal(expectedDrawn, plan.Draws.Count > 0);
        if (expectedDrawn)
        {
            var draw = Assert.Single(plan.Draws);
            Assert.Equal(new TileRect(252, 252, 4, 4), draw.SourceRect);
        }
    }

    [Fact]
    public void SubstitutesChildrenQuartersWhenNoAncestorExists()
    {
        var planner = new RasterTilePlanner(0, 19);
        // タイル（2,1,1）の子のうち、東北（3,3,2）だけがある
        var plan = planner.Plan(Level2View(), Has(new TileKey(3, 3, 2)));

        var draw = Assert.Single(plan.Draws);
        Assert.Equal(new TileKey(3, 3, 2), draw.Source);
        Assert.Equal(new TileRect(0, 0, 256, 256), draw.SourceRect);
        Assert.Equal(122, draw.Destination.Left, Epsilon);
        Assert.Equal(-6, draw.Destination.Top, Epsilon);
        Assert.Equal(128, draw.Destination.Width, Epsilon);
    }

    [Fact]
    public void DoesNotLookForChildrenBeyondTheMaximumLevel()
    {
        var planner = new RasterTilePlanner(0, 2);

        var plan = planner.Plan(Level2View(), Has(new TileKey(3, 3, 2)));

        Assert.Empty(plan.Draws);
    }

    [Fact]
    public void ReturnsAnEmptyPlanUntilTheViewHasASize()
    {
        var planner = new RasterTilePlanner(0, 19);

        var plan = planner.Plan(default, _ => true);

        Assert.Same(RasterTilePlan.Empty, plan);
        Assert.True(plan.IsComplete);
    }

    [Theory]
    [InlineData(0, 100, 100)]
    [InlineData(-1, 100, 100)]
    [InlineData(1, 0, 100)]
    [InlineData(1, 100, 0)]
    public void RejectsAViewWithNonPositiveExtents(double resolution, double width, double height)
    {
        var planner = new RasterTilePlanner(0, 19);

        Assert.Throws<ArgumentOutOfRangeException>(() => planner.Plan(new MapViewState(true, 0, 0, resolution, width, height), _ => true));
    }

    [Fact]
    public void RejectsANullTileQuery()
        => Assert.Throws<ArgumentNullException>(() => new RasterTilePlanner(0, 19).Plan(Level2View(), null!));

    // 回した画面や、見下ろす画面に写るタイルを、画面の点を細かく調べた結果と比べる（余分も不足も無い）
    [Theory]
    [InlineData(30, 700, 400)]
    [InlineData(45, 900, 200)]
    [InlineData(90, 700, 300)]
    [InlineData(200, 300, 800)]
    [InlineData(0, 700, 400, 45)]
    [InlineData(30, 700, 400, 45)]
    [InlineData(200, 300, 800, 30)]
    public void PlansExactlyTheTilesSeenOnATurnedOrTiltedScreen(double bearing, double width, double height, double pitch = 0)
    {
        const int level = 5;
        var tileMeters = 256 * ZoomZero / (1 << level);
        var view = new MapViewState(true, 0.3 * tileMeters, 0.4 * tileMeters, ZoomZero / (1 << level), width, height, bearing, pitch);
        var seen = new HashSet<TileKey>();
        for (var x = 0.5; x < width; x++)
        {
            for (var y = 0.5; y < height; y++)
            {
                var world = MapViewProjection.ToWorld(view, x, y);
                seen.Add(new TileKey(
                    level,
                    (int)Math.Floor((world.X + WebMercator.HalfWorldExtent) / tileMeters),
                    (int)Math.Floor((WebMercator.HalfWorldExtent - world.Y) / tileMeters)));
            }
        }

        var plan = new RasterTilePlanner(0, 19).Plan(view, _ => false);

        Assert.Equal(level, plan.Level);
        Assert.Equal(seen.OrderBy(key => key.Y).ThenBy(key => key.X), plan.Requests.OrderBy(key => key.Y).ThenBy(key => key.X));
        Assert.Equal(seen.Count, RasterTilePlanner.CountVisibleTiles(view, level));
    }
}
