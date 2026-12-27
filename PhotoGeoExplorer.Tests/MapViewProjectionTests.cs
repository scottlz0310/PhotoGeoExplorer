using PhotoGeoExplorer.Services.MapRendering;
using PhotoMapStudio.Rendering;
using PhotoMapStudio.Tiles;
using PhotoMapStudio.Tiles.Vector;
using SkiaSharp;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapViewProjectionTests
{
    private const double Epsilon = 1e-6;

    // 1 論理ピクセル = 2 m
    private static MapViewState View(double bearing, double pitch = 0) => new(true, 1000, 2000, 2, 800, 600, bearing, pitch);

    [Theory]
    // 東へ 100 m（50 ピクセル）の地点は、北が上なら右、東が上なら上、南が上なら左、西が上なら下に見える
    [InlineData(0, 450, 300)]
    [InlineData(90, 400, 250)]
    [InlineData(180, 350, 300)]
    [InlineData(270, 400, 350)]
    public void ThePointInTheBearingIsAtTheTop(double bearing, double expectedX, double expectedY)
    {
        var (x, y) = MapViewProjection.ToScreen(View(bearing), new WorldPoint(1100, 2000));

        Assert.Equal(expectedX, x, Epsilon);
        Assert.Equal(expectedY, y, Epsilon);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(33)]
    [InlineData(200)]
    public void ToWorldIsTheInverseOfToScreen(double bearing)
    {
        var world = MapViewProjection.ToWorld(View(bearing), 123, 456);
        var (x, y) = MapViewProjection.ToScreen(View(bearing), world);

        Assert.Equal(123, x, Epsilon);
        Assert.Equal(456, y, Epsilon);
    }

    [Fact]
    public void PlaceAtMovesTheCenterSoThatThePositionIsAtThePoint()
    {
        var view = MapViewProjection.PlaceAt(View(33), new WorldPoint(5000, 6000), 123, 456);
        var (x, y) = MapViewProjection.ToScreen(view, new WorldPoint(5000, 6000));

        Assert.Equal(123, x, Epsilon);
        Assert.Equal(456, y, Epsilon);
        Assert.Equal(33, view.Bearing);
        Assert.Equal(2, view.Resolution);
    }

    [Theory]
    // 45 度では、幅も高さも (800 + 600) / √2 になる
    [InlineData(0, 800, 600)]
    [InlineData(90, 600, 800)]
    [InlineData(45, 989.9494936611666, 989.9494936611666)]
    public void TheExtentEnclosesTheTurnedScreen(double bearing, double widthDip, double heightDip)
    {
        var extent = GeoExtent.FromView(View(bearing));

        Assert.Equal(1000 - widthDip, extent.MinX, Epsilon);
        Assert.Equal(1000 + widthDip, extent.MaxX, Epsilon);
        Assert.Equal(2000 - heightDip, extent.MinY, Epsilon);
        Assert.Equal(2000 + heightDip, extent.MaxY, Epsilon);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(37)]
    [InlineData(143)]
    public void ACoverForAnyBearingContainsTheTurnedScreen(double bearing)
    {
        var view = new MapViewState(true, 0, 0, 1, 1920, 1000);

        var cover = ViewExtentPlacement.CoverAnyBearing(view);
        var extent = GeoExtent.FromView(view with { Bearing = bearing });

        Assert.True(cover.WidthDip >= extent.MaxX - extent.MinX && cover.HeightDip >= extent.MaxY - extent.MinY);
        Assert.Equal((view.CenterX, view.CenterY, view.Resolution), (cover.CenterX, cover.CenterY, cover.Resolution));
    }

    // カメラは中心から 900 論理ピクセル（高さの 1.5 倍）離れている。45 度傾けると、中心から手前へ 100 ピクセルの地点は、
    // 奥行きが 1 - 100 sin45 / 900 倍になり、下へ 100 cos45 / 奥行き の位置に大きく見える
    [Theory]
    [InlineData(0, 0, 400, 300)]
    [InlineData(100, 0, 500, 300)]
    [InlineData(0, 100, 400, 376.7395)]
    [InlineData(0, -100, 400, 234.4404)]
    [InlineData(100, 100, 508.5259, 376.7395)]
    public void ATiltedMapIsSeenInPerspective(double eastDip, double southDip, double expectedX, double expectedY)
    {
        var (x, y) = MapViewProjection.ToScreen(View(0, 45), new WorldPoint(1000 + (eastDip * 2), 2000 - (southDip * 2)));

        Assert.Equal(expectedX, x, 1e-3);
        Assert.Equal(expectedY, y, 1e-3);
    }

    [Theory]
    [InlineData(0, 45, 123, 456)]
    [InlineData(33, 45, 0, 0)]
    [InlineData(200, 20, 800, 600)]
    [InlineData(200, 45, 800, 0)]
    public void ToWorldIsTheInverseOfToScreenOnATiltedMap(double bearing, double pitch, double screenX, double screenY)
    {
        var view = View(bearing, pitch);

        var (x, y) = MapViewProjection.ToScreen(view, MapViewProjection.ToWorld(view, screenX, screenY));

        Assert.Equal(screenX, x, Epsilon);
        Assert.Equal(screenY, y, Epsilon);
    }

    // 後ろの地点をそのまま割り算すると、反転して画面の上側に現れる
    [Fact]
    public void AGroundPositionBehindTheCameraIsOffTheScreen()
    {
        var (x, y) = MapViewProjection.ToScreen(View(0, 45), new WorldPoint(1000, 2000 - (1300 * 2)));

        Assert.Equal((double.PositiveInfinity, double.PositiveInfinity), (x, y));
    }

    // 地平線は、中心から 900 ピクセル上（画面の上端より 600 ピクセル上）にある
    [Theory]
    [InlineData(-599)]
    [InlineData(-600)]
    [InlineData(-5000)]
    public void APointAboveTheHorizonStaysAtAFiniteDistanceInFront(double screenY)
    {
        var (east, south) = MapViewProjection.ToGroundOffset(View(0, 45), 400, screenY);

        Assert.Equal(0, east, Epsilon);
        Assert.InRange(south, -20000, -1000);
    }

    [Fact]
    public void PlaceAtWorksOnATiltedMap()
    {
        var view = MapViewProjection.PlaceAt(View(33, 45), new WorldPoint(5000, 6000), 123, 456);
        var (x, y) = MapViewProjection.ToScreen(view, new WorldPoint(5000, 6000));

        Assert.Equal(123, x, Epsilon);
        Assert.Equal(456, y, Epsilon);
        Assert.Equal((33, 45, 2), (view.Bearing, view.Pitch, view.Resolution));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(70)]
    public void TheExtentEnclosesTheGroundSeenOnATiltedMap(double bearing)
    {
        var view = View(bearing, 45);
        var corners = new[] { (0.0, 0.0), (800.0, 0.0), (800.0, 600.0), (0.0, 600.0) }.Select(c => MapViewProjection.ToWorld(view, c.Item1, c.Item2)).ToList();

        var extent = GeoExtent.FromView(view);

        Assert.Equal(corners.Min(c => c.X), extent.MinX, Epsilon);
        Assert.Equal(corners.Max(c => c.X), extent.MaxX, Epsilon);
        Assert.Equal(corners.Min(c => c.Y), extent.MinY, Epsilon);
        Assert.Equal(corners.Max(c => c.Y), extent.MaxY, Epsilon);
        Assert.True(extent.Contains(GeoExtent.FromView(View(bearing))) || bearing != 0);
    }

    // ピン・クリックの位置と、ベクター地図の描画がずれないこと。描画側のカメラの距離や向きの式が変わったら、ここで分かる
    [Theory]
    [InlineData(0, 45)]
    [InlineData(30, 45)]
    [InlineData(200, 20)]
    [InlineData(75, 0)]
    public async Task TheVectorMapIsDrawnWithTheSameProjection(double bearing, double pitch)
    {
        const double zoom = 14.3;
        const double density = 1.5;
        var center = MapViewProjection.ToWorld(new GeoPoint(35.68, 139.76));
        var view = new MapViewState(true, center.X, center.Y, WebMercator.ResolutionFromLogicalZoom(zoom), 800, 600, bearing, pitch);
        var style = new ProjectionRecordingStyle();
        var renderer = new VectorMapRenderer(new SingleLayerTileSource(), style);

        using var result = await renderer.RenderViewAsync(
            new VectorViewRequest(35.68, 139.76, zoom + Math.Log2(density), 1200, 900) { Bearing = bearing, Pitch = pitch, PixelRatio = density });

        // タイルの角（世界の座標が分かる）が写る位置を、描画側の行列とこちらの式で比べる
        const int level = 14;
        var tileMeters = 256 * WebMercator.ZoomZeroResolution / (1 << level);
        var tile = (X: Math.Floor((center.X + WebMercator.HalfWorldExtent) / tileMeters), Y: Math.Floor((WebMercator.HalfWorldExtent - center.Y) / tileMeters));
        var expected = MapViewProjection.ToScreen(
            view, new WorldPoint((tile.X * tileMeters) - WebMercator.HalfWorldExtent, WebMercator.HalfWorldExtent - (tile.Y * tileMeters)));
        Assert.Contains(style.TileOrigins, origin => Math.Abs(origin.X - expected.X) < 0.05 && Math.Abs(origin.Y - expected.Y) < 0.05);
    }

    private sealed class ProjectionRecordingStyle : IVectorMapStyle
    {
        public List<SKPoint> TileOrigins { get; } = [];

        public string StyleId => "projection";

        public SKColor BackgroundColor => SKColors.White;

        public void RenderPolygons(SKCanvas canvas, VectorTile tile, float tileScale, int zoom, CancellationToken cancellationToken)
        {
        }

        public void RenderLines(SKCanvas canvas, VectorTile tile, float tileScale, int zoom, CancellationToken cancellationToken)
        {
        }

        public void RenderLabels(
            SKCanvas canvas, VectorTile tile, SKMatrix tileToCanvasMatrix, int zoom, LabelCollisionGrid collisionGrid, SKRect viewport, CancellationToken cancellationToken)
            => TileOrigins.Add(tileToCanvasMatrix.MapPoint(0, 0));
    }

    private sealed class SingleLayerTileSource : IVectorTileSource
    {
        // 名前が a・版が 2 の、地物の無いレイヤー 1 つ
        private static readonly byte[] Tile = [0x1A, 0x05, 0x0A, 0x01, 0x61, 0x78, 0x02];

        public string SourceId => "single-layer";

        public int MaxZoom => 14;

        public Task<byte[]?> GetTileAsync(int z, int x, int y, TileFetchSession? session, CancellationToken cancellationToken = default)
            => Task.FromResult<byte[]?>(Tile);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(200, 0)]
    [InlineData(0, 45)]
    [InlineData(200, 30)]
    public void TheGroundTransformIsTheSameProjectionAsToScreen(double bearing, double pitch)
    {
        var view = View(bearing, pitch);
        var transform = MapViewProjection.GroundToScreen(view);
        foreach (var (east, south) in new[] { (0.0, 0.0), (150.0, -200.0), (-80.0, 120.0) })
        {
            var expected = MapViewProjection.ToScreen(view, new WorldPoint(1000 + (east * 2), 2000 - (south * 2)));
            var (x, y, depth) = transform.Map(east, south);
            Assert.True(depth > 0);
            Assert.Equal(expected.X, x, Epsilon);
            Assert.Equal(expected.Y, y, Epsilon);

            var (backEast, backSouth, _) = transform.Invert().Map(x, y);
            Assert.Equal(east, backEast, Epsilon);
            Assert.Equal(south, backSouth, Epsilon);
        }
    }

    // その位置の地面に小さな十字を置いて投影した向きと、つぶれ方が一致する
    [Theory]
    [InlineData(400, 300)]
    [InlineData(100, 50)]
    [InlineData(700, 580)]
    public void TheGroundTiltIsTheSlopeOfTheProjectionAtThePosition(double x, double y)
    {
        var view = View(0, 45);
        var ground = MapViewProjection.GroundToScreen(view);
        var (east, south, _) = ground.Invert().Map(x, y);
        const double Step = 1e-4;
        var right = ground.Map(east + Step, south);
        var down = ground.Map(east, south + Step);
        var unit = right.X - x;

        var (shear, scaleY) = MapViewProjection.GroundTiltAt(view, x, y);

        Assert.Equal((down.X - x) / unit, shear, 1e-3);
        Assert.Equal((down.Y - y) / unit, scaleY, 1e-3);
        Assert.Equal((0, 1), MapViewProjection.GroundTiltAt(View(77), x, y));
    }
}
