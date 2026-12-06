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

    internal static string ResolveDirectory(string? overrideDirectory, string localAppData)
        => string.IsNullOrWhiteSpace(overrideDirectory)
            ? Path.Combine(localAppData, "PhotoGeoExplorer", "Logs")
            : Path.GetFullPath(overrideDirectory);
}
