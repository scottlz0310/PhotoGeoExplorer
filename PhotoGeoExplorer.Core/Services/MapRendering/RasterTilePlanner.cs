namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// ラスタ背景の描画で、どの階層のどのタイルを描き、無いタイルを何で代えるかを決める（#389 順序 2）。
/// 画面にも保管にも依存しない純粋な計算で、タイルがあるかどうかは呼び出し側が渡す。
/// </summary>
/// <remarks>
/// 階層の選び方は、v1.x の Mapsui（BruTile の <c>GetNearestLevel</c>）と同じにしてある。解像度の線形な距離が近い階層で、
/// 同じ距離なら粗い側を取る。タイルの列挙は、画面に写る地面（回した地図では傾いた矩形、見下ろす地図では台形）と正の面積で重なるものだけ。代替は、まず祖先（粗いタイルの一部を拡大）、無ければ子（細かいタイルを縮小）の順。
/// 世界の外は描かず、端のタイルへ丸める。
/// </remarks>
internal sealed class RasterTilePlanner
{
    /// <summary>タイルの一辺の画素数。標準の Web メルカトルの格子。</summary>
    internal const int TileSize = 256;

    /// <summary>祖先を探す最大の階層数。これより粗いタイルを拡大すると、ぼけが大きく、代替として役に立たない。</summary>
    internal const int MaxAncestorLevels = 6;

    // 階層 1 つ分の隔たり（解像度が 2 倍）の線形な中間。これ以上なら粗い側が近い
    private const double CoarserLevelThreshold = 0.75;

    // 表示範囲と、タイル 1 枚の何分の 1 以下しか重ならないタイルは、描画に寄与しないので数えない（境界が一致したときの丸め誤差を吸収する）
    private const double OverlapTolerance = 1e-9;

    private readonly int _minLevel;
    private readonly int _maxLevel;

    /// <param name="minLevel">取得できる最小の階層</param>
    /// <param name="maxLevel">取得できる最大の階層。これより拡大しても、この階層のタイルを拡大して描く</param>
    internal RasterTilePlanner(int minLevel, int maxLevel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minLevel);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLevel, minLevel);
        _minLevel = minLevel;
        _maxLevel = maxLevel;
    }

    /// <summary>
    /// 視点に対する描画の計画を作る。
    /// </summary>
    /// <param name="view">視点。大きさが未確定なら空の計画を返す</param>
    /// <param name="hasTile">タイルが描ける状態で手元にあるか</param>
    internal RasterTilePlan Plan(MapViewState view, Func<TileKey, bool> hasTile)
    {
        ArgumentNullException.ThrowIfNull(hasTile);
        if (!view.HasSize)
        {
            return RasterTilePlan.Empty;
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(view.Resolution);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(view.WidthDip);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(view.HeightDip);

        var level = LevelFor(view.Resolution);
        var visible = VisibleTiles(view, level);
        var draws = new List<TileDraw>(visible.Count);
        var missing = new List<(TileKey Key, double Distance)>();
        foreach (var tile in visible)
        {
            var destination = Destination(view, tile);
            if (hasTile(tile))
            {
                draws.Add(new TileDraw(tile, new TileRect(0, 0, TileSize, TileSize), destination));
                continue;
            }

            missing.Add((tile, DistanceFromCenter(view, destination)));
            draws.AddRange(Substitutes(tile, destination, hasTile));
        }

        // 同じ距離なら、タイルの並びの順を保つ
        var requests = missing.OrderBy(m => m.Distance).Select(m => m.Key).ToList();
        return new RasterTilePlan(level, draws, requests);
    }

    /// <summary>
    /// 解像度に最も近い階層。線形の距離で比べ、同じ距離なら粗い側。
    /// </summary>
    internal int LevelFor(double resolution)
    {
        var coarse = Math.Clamp((int)Math.Floor(Math.Log2(WebMercator.ZoomZeroResolution / resolution)), 0, _maxLevel);
        var coarseResolution = WebMercator.ZoomZeroResolution / Math.Pow(2, coarse);
        // 粗い階層と、その半分の細かい階層の、ちょうど中間は粗い階層の 0.75 倍。距離を引き算で比べると、丸め誤差で同距離が崩れる
        var nearest = resolution >= coarseResolution * CoarserLevelThreshold ? coarse : coarse + 1;
        return Math.Clamp(nearest, _minLevel, _maxLevel);
    }

    /// <summary>
    /// 指定の階層で、表示範囲と重なるタイルの枚数。保存の事前検査が、取得するタイルの枚数を通信せずに知るために使う。
    /// </summary>
    internal static int CountVisibleTiles(MapViewState view, int level)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        return VisibleTiles(view, level).Count;
    }

    private static List<TileKey> VisibleTiles(MapViewState view, int level)
    {
        var (x0, x1, y0, y1) = VisibleRange(view, level);
        // 北が上で真上から見た画面なら、囲む矩形のとおり
        var ground = view.Bearing != 0 || view.Pitch != 0 ? MapViewProjection.GroundCorners(view) : null;
        var tiles = new List<TileKey>((x1 - x0 + 1) * (y1 - y0 + 1));
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                var tile = new TileKey(level, x, y);
                if (ground is null || IntersectsGround(ground, view, tile))
                {
                    tiles.Add(tile);
                }
            }
        }

        return tiles;
    }

    private static (int X0, int X1, int Y0, int Y1) VisibleRange(MapViewState view, int level)
    {
        var count = 1 << level;
        var tileMeters = TileSize * WebMercator.ZoomZeroResolution / count;
        var extent = GeoExtent.FromView(view);
        var x0 = FirstTile((extent.MinX + WebMercator.HalfWorldExtent) / tileMeters, count);
        var x1 = LastTile((extent.MaxX + WebMercator.HalfWorldExtent) / tileMeters, count);
        var y0 = FirstTile((WebMercator.HalfWorldExtent - extent.MaxY) / tileMeters, count);
        var y1 = LastTile((WebMercator.HalfWorldExtent - extent.MinY) / tileMeters, count);
        return (x0, x1, y0, y1);
    }

    // 写る地面を囲む矩形の隅には、画面に写らないタイルが入る（45 度回すと 2 倍近い）。地面は凸の四角形なので、どれか 1 辺の外側に全体があるタイルを除く
    private static bool IntersectsGround((double East, double South)[] ground, MapViewState view, TileKey tile)
    {
        var destination = Destination(view, tile);
        var west = destination.Left - (view.WidthDip / 2);
        var north = destination.Top - (view.HeightDip / 2);
        for (var i = 0; i < ground.Length; i++)
        {
            var from = ground[i];
            var to = ground[(i + 1) % ground.Length];

            // 四隅は画面で時計回りなので、内側を向く法線
            var normalEast = from.South - to.South;
            var normalSouth = to.East - from.East;
            var nearestEast = normalEast > 0 ? west + destination.Width : west;
            var nearestSouth = normalSouth > 0 ? north + destination.Height : north;
            var inside = (normalEast * (nearestEast - from.East)) + (normalSouth * (nearestSouth - from.South));
            if (inside <= destination.Width * OverlapTolerance * Math.Sqrt((normalEast * normalEast) + (normalSouth * normalSouth)))
            {
                return false;
            }
        }

        return true;
    }

    // 表示範囲の始まり（タイル単位の座標）を含むタイル
    private static int FirstTile(double coordinate, int count)
        => (int)Math.Clamp(Math.Floor(coordinate + OverlapTolerance), 0, count - 1);

    // 表示範囲の終わりを含むタイル。終わりがタイルの境界ちょうどなら、その手前のタイル
    private static int LastTile(double coordinate, int count)
        => (int)Math.Clamp(Math.Ceiling(coordinate - OverlapTolerance) - 1, 0, count - 1);

    private static TileRect Destination(MapViewState view, TileKey tile)
    {
        var tileMeters = TileSize * WebMercator.ZoomZeroResolution / (1 << tile.Z);
        var worldLeft = (tile.X * tileMeters) - WebMercator.HalfWorldExtent;
        var worldTop = WebMercator.HalfWorldExtent - (tile.Y * tileMeters);
        var left = ((worldLeft - view.CenterX) / view.Resolution) + (view.WidthDip / 2);
        var top = ((view.CenterY - worldTop) / view.Resolution) + (view.HeightDip / 2);
        var size = tileMeters / view.Resolution;
        return new TileRect(left, top, size, size);
    }

    private static double DistanceFromCenter(MapViewState view, TileRect destination)
    {
        var dx = destination.Left + (destination.Width / 2) - (view.WidthDip / 2);
        var dy = destination.Top + (destination.Height / 2) - (view.HeightDip / 2);
        return (dx * dx) + (dy * dy);
    }

    private List<TileDraw> Substitutes(TileKey tile, TileRect destination, Func<TileKey, bool> hasTile)
    {
        var deepest = Math.Min(MaxAncestorLevels, tile.Z);
        for (var levels = 1; levels <= deepest; levels++)
        {
            var ancestor = tile.Ancestor(levels);
            if (ancestor.Z < _minLevel || !hasTile(ancestor))
            {
                continue;
            }

            // 祖先の 1/2^levels の大きさの区画が、このタイルにあたる
            var size = (double)TileSize / (1 << levels);
            var left = (tile.X - (ancestor.X << levels)) * size;
            var top = (tile.Y - (ancestor.Y << levels)) * size;
            return [new TileDraw(ancestor, new TileRect(left, top, size, size), destination)];
        }

        return ChildDraws(tile, destination, hasTile);
    }

    private List<TileDraw> ChildDraws(TileKey tile, TileRect destination, Func<TileKey, bool> hasTile)
    {
        var draws = new List<TileDraw>(4);
        if (tile.Z + 1 > _maxLevel)
        {
            return draws;
        }

        var half = destination.Width / 2;
        var children = tile.Children();
        for (var index = 0; index < children.Length; index++)
        {
            if (!hasTile(children[index]))
            {
                continue;
            }

            var column = index % 2;
            var row = index / 2;
            draws.Add(new TileDraw(
                children[index],
                new TileRect(0, 0, TileSize, TileSize),
                new TileRect(destination.Left + (column * half), destination.Top + (row * half), half, half)));
        }

        return draws;
    }
}
