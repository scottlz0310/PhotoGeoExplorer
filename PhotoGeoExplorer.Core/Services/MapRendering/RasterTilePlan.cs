namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>矩形（左上と大きさ）。置き先は表示面の論理ピクセル、切り出し元はタイルの画素で数える。</summary>
internal readonly record struct TileRect(double Left, double Top, double Width, double Height);

/// <summary>
/// 1 回の描画で、どのタイルのどこを、表示面のどこへ描くか。
/// </summary>
/// <param name="Source">描くタイル。必要な階層のタイルが無いときは、その祖先や子になる</param>
/// <param name="SourceRect">タイルの画素（0 以上、タイルの大きさ以下）で切り出す範囲</param>
/// <param name="Destination">北を上にした表示面の論理ピクセルでの置き先。地図が傾いているときは、描く側が表示面の中心のまわりに回す</param>
internal readonly record struct TileDraw(TileKey Source, TileRect SourceRect, TileRect Destination);

/// <summary>
/// ラスタの背景を 1 回描くための計画。描く順序（粗い代替も含む）と、取得するタイルの順序を持つ。
/// </summary>
/// <param name="Level">必要な階層</param>
/// <param name="Draws">描くもの。タイルの並びの順</param>
/// <param name="Requests">必要な階層のタイルのうち、まだ無いもの。表示の中心に近い順</param>
internal sealed record RasterTilePlan(int Level, IReadOnlyList<TileDraw> Draws, IReadOnlyList<TileKey> Requests)
{
    /// <summary>必要な階層のタイルがすべて揃っているか（代替の描画なしで、鮮明に描ける）。</summary>
    internal bool IsComplete => Requests.Count == 0;

    internal static RasterTilePlan Empty { get; } = new(0, [], []);
}
