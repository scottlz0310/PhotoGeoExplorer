namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// ラスタのタイルの位置。Web メルカトルの標準の格子で、Z が階層（0 で世界全体が 1 枚）、X は西から東、Y は北から南へ数える。
/// </summary>
internal readonly record struct TileKey(int Z, int X, int Y)
{
    /// <summary>
    /// <paramref name="levels"/> 階層だけ粗い、このタイルを含む祖先を返す。
    /// </summary>
    internal TileKey Ancestor(int levels)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(levels);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(levels, Z);
        return new TileKey(Z - levels, X >> levels, Y >> levels);
    }

    /// <summary>
    /// 1 階層だけ細かい、このタイルを 4 分割した子を返す（西北・東北・西南・東南の順）。
    /// </summary>
    internal TileKey[] Children()
        =>
        [
            new TileKey(Z + 1, X * 2, Y * 2),
            new TileKey(Z + 1, (X * 2) + 1, Y * 2),
            new TileKey(Z + 1, X * 2, (Y * 2) + 1),
            new TileKey(Z + 1, (X * 2) + 1, (Y * 2) + 1),
        ];
}
