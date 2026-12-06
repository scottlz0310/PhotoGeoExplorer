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
}
