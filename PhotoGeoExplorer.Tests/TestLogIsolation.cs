using System.Runtime.CompilerServices;

namespace PhotoGeoExplorer.Tests;

/// <summary>
/// テストのログを、実アプリの app.log と別のフォルダーへ向ける（#426）。
/// </summary>
internal static class TestLogIsolation
{
    internal static string LogDirectory { get; } = Path.Combine(Path.GetTempPath(), "PhotoGeoExplorer.Tests", "Logs");

    // AppLog は静的クラスで、出力先を最初の使用時に 1 度だけ決める。テストのコードより前に設定する必要があるため、
    // モジュールの初期化で行う。ライブラリではなくテストのアセンブリなので、CA2255 の懸念（利用側への影響）は当たらない。
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Initialize()
        => Environment.SetEnvironmentVariable(AppLogLocation.DirectoryEnvironmentVariable, LogDirectory);

    // ローテーションで世代ファイルへ移ることがあるため、全世代を読む（呼び出し側は、GUID などの一意な文字列で自分の行を見分ける）。
    internal static string ReadAllLogs()
    {
        var directory = Path.GetDirectoryName(AppLog.LogFilePath)!;
        if (!Directory.Exists(directory))
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder();
        foreach (var path in Directory.GetFiles(directory, "app*.log"))
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                builder.Append(reader.ReadToEnd());
            }
            catch (FileNotFoundException)
            {
                // 列挙後にローテーションで世代名が変わった。移動先の世代ファイルは別の反復で読まれる。
            }
        }

        return builder.ToString();
    }
}
