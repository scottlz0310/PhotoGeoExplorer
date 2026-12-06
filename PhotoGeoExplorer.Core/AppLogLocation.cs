using System;
using System.IO;

namespace PhotoGeoExplorer;

/// <summary>
/// ログの出力先フォルダーの決定。既定は実アプリの <c>%LocalAppData%\PhotoGeoExplorer\Logs</c>。
/// </summary>
internal static class AppLogLocation
{
    /// <summary>
    /// 設定すると、出力先をこのフォルダーへ切り替える。テストが実アプリのログへ書き込まないようにするためのもので、
    /// <see cref="AppLog"/> の初期化前（プロセスの開始時）に設定する。
    /// </summary>
    internal const string DirectoryEnvironmentVariable = "PHOTO_GEO_EXPLORER_LOG_DIRECTORY";

    /// <remarks>
    /// <see cref="AppLog"/> の静的初期化から呼ばれる。ログ機構自身は失敗させない方針のため、
    /// 上書きがパスとして使えないとき（不正な文字・長すぎるなど）は、起動を止めずに既定の出力先へ戻す。
    /// 上書きは絶対パスだけを受け付ける。相対パスは作業ディレクトリで解決先が変わり、
    /// アプリとそれを起動したプロセスで出力先がずれるため、既定へ戻す。
    /// </remarks>
    internal static string ResolveDirectory(string? overrideDirectory, string localAppData)
    {
        var defaultDirectory = Path.Combine(localAppData, "PhotoGeoExplorer", "Logs");
        if (string.IsNullOrWhiteSpace(overrideDirectory) || !Path.IsPathFullyQualified(overrideDirectory))
        {
            return defaultDirectory;
        }

        try
        {
            return Path.GetFullPath(overrideDirectory);
        }
        catch (ArgumentException)
        {
            return defaultDirectory;
        }
        catch (NotSupportedException)
        {
            return defaultDirectory;
        }
        catch (IOException)
        {
            // PathTooLongException を含む
            return defaultDirectory;
        }
    }
}
