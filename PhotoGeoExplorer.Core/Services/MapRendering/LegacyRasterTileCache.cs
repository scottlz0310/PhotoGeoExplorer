using System.Globalization;

namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// v1.x の地図ライブラリが保存したラスタタイルを消す。いまの取得は <c>Raster</c> の下に別の形式で保存するので、残っていても読まれない。
/// ベクタータイルのキャッシュ（<c>OpenFreeMapVector</c>・<c>GsiVector</c>）は、いまも使うので消さない。
/// </summary>
public static class LegacyRasterTileCache
{
    // 初期の版は、背景ごとに分けず、ルートの直下に階層番号（0〜19）のディレクトリを作っていた
    private const int MaxLegacyLevel = 19;

    private static readonly string[] LegacySourceDirectories =
        ["OpenStreetMap", "EsriWorldImagery", "GsiStandard", "GsiPale", "GsiPhoto"];

    /// <param name="tileCacheRootDirectory">タイルのキャッシュのルート</param>
    /// <param name="reportFailure">消せなかったディレクトリと例外。残りのディレクトリの削除は続け、次の起動で再び試みる</param>
    public static void Delete(string tileCacheRootDirectory, Action<string, Exception> reportFailure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tileCacheRootDirectory);
        ArgumentNullException.ThrowIfNull(reportFailure);

        var levels = Enumerable.Range(0, MaxLegacyLevel + 1).Select(level => level.ToString(CultureInfo.InvariantCulture));
        foreach (var name in LegacySourceDirectories.Concat(levels))
        {
            var directory = Path.Combine(tileCacheRootDirectory, name);
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                reportFailure(directory, ex);
            }
        }
    }
}
