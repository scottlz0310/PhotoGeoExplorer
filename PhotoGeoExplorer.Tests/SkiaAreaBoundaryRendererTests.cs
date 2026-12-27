using System.Linq;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class SkiaAreaBoundaryRendererTests
{
    // 日本付近の大きい座標でも位置がずれないことを確かめるため、中心を原点から離す。1 論理ピクセル = 2 m の 300×300
    private const double CenterX = 15_734_000;
    private const double CenterY = 5_321_000;
    private static readonly MapViewState View = new(true, CenterX, CenterY, 2, 300, 300);

    // 中心からの距離（画面のピクセル。右と上が正）で指定した正方形の輪
    private static WorldPoint[] Square(double left, double bottom, double size)
    {
        WorldPoint At(double x, double y) => new(CenterX + (x * 2), CenterY + (y * 2));
        return [At(left, bottom), At(left + size, bottom), At(left + size, bottom + size), At(left, bottom + size), At(left, bottom)];
    }

    private static SKBitmap Paint(AreaBoundaryLayer? layer, MapViewState view, SkiaAreaBoundaryRenderer renderer)
    {
        var bitmap = new SKBitmap(300, 300, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        renderer.Draw(canvas, view, layer);
        return bitmap;
    }

    private static bool HasLineNear(SKBitmap bitmap, int x, int y)
        => Enumerable.Range(x - 1, 3).Any(column => bitmap.GetPixel(column, y) != SKColors.White);

    [Fact]
    public void DrawsTheOutlineAndFollowsTheView()
    {
        using var renderer = new SkiaAreaBoundaryRenderer();
        var layer = new AreaBoundaryLayer([new AreaBoundary("01", [Square(-50, -50, 100)])], null);

        using var bitmap = Paint(layer, View, renderer);
        Assert.True(HasLineNear(bitmap, 100, 150));
        Assert.True(HasLineNear(bitmap, 200, 150));
        Assert.Equal(SKColors.White, bitmap.GetPixel(150, 150));

        // 同じ境界のまま、東へ 30 ピクセル移動し、2 倍に拡大する
        using var moved = Paint(layer, View with { CenterX = CenterX + 60, Resolution = 1 }, renderer);
        Assert.True(HasLineNear(moved, 190, 150));
        Assert.False(HasLineNear(moved, 100, 150));
    }

    [Fact]
    public void HighlightsEveryPartOfTheSelectedAreaExceptItsHoles()
    {
        using var renderer = new SkiaAreaBoundaryRenderer();
        var layer = new AreaBoundaryLayer(
            [
                new AreaBoundary("01", [Square(-100, -30, 60), Square(-80, -10, 20)]),
                new AreaBoundary("01", [Square(0, -30, 40)]),
                new AreaBoundary("02", [Square(80, -30, 40)])
            ],
            "01");

        using var bitmap = Paint(layer, View, renderer);

        Assert.NotEqual(SKColors.White, bitmap.GetPixel(60, 170));
        Assert.NotEqual(SKColors.White, bitmap.GetPixel(170, 160));
        Assert.Equal(SKColors.White, bitmap.GetPixel(80, 150));
        Assert.Equal(SKColors.White, bitmap.GetPixel(250, 160));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void DrawsNothingWithoutALayerOrBeforeTheViewHasASize(bool hasLayer, bool hasSize)
    {
        using var renderer = new SkiaAreaBoundaryRenderer();
        var layer = hasLayer ? new AreaBoundaryLayer([new AreaBoundary("01", [Square(-50, -50, 100)])], "01") : null;

        using var bitmap = Paint(layer, View with { HasSize = hasSize }, renderer);

        Assert.All(bitmap.Pixels, pixel => Assert.Equal(SKColors.White, pixel));
    }

    // 中心の東にある区画は、東を上にすると中心の上に見える
    [Fact]
    public void TheOutlineTurnsWithTheMap()
    {
        using var renderer = new SkiaAreaBoundaryRenderer();
        var layer = new AreaBoundaryLayer([new AreaBoundary("01", [Square(40, -20, 40)])], "01");

        using var bitmap = Paint(layer, View with { Bearing = 90 }, renderer);

        Assert.NotEqual(SKColors.White, bitmap.GetPixel(150, 90));
        Assert.Equal(SKColors.White, bitmap.GetPixel(210, 150));
    }

    // 辺の一部がカメラの後ろまで続いていても、見えている部分は投影どおりの位置に出る
    [Fact]
    public void ABoundaryReachingBehindTheCameraIsDrawnInPerspective()
    {
        using var renderer = new SkiaAreaBoundaryRenderer();
        var view = View with { Pitch = 45 };
        // 手前で後ろへ出ていく輪と、後ろから入ってくる輪（頂点の始まりが逆）を 1 つの境界に入れる
        var layer = new AreaBoundaryLayer([new AreaBoundary("01", [Square(-50, -5000, 10_000), [.. Square(-5100, -5000, 5000).Reverse()]])], null);

        using var bitmap = Paint(layer, view, renderer);

        foreach (var north in new[] { 60.0, 0.0, -60.0 })
        {
            var (x, y) = MapViewProjection.ToScreen(view, new WorldPoint(CenterX - 100, CenterY + (north * 2)));
            Assert.True(HasLineNear(bitmap, (int)x, (int)y));
        }

        Assert.Equal(SKColors.White, bitmap.GetPixel(200, 150));
    }
}
