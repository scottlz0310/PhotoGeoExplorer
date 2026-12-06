namespace PhotoGeoExplorer.Tests;

public sealed class AppLogLocationTests
{
    // 実アプリの出力先の契約。上書きがないとき、%LocalAppData%\PhotoGeoExplorer\Logs のまま
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void WithoutAnOverrideTheDirectoryIsTheAppDataLogsFolder(string? overrideDirectory)
    {
        var directory = AppLogLocation.ResolveDirectory(overrideDirectory, @"C:\Users\someone\AppData\Local");

        Assert.Equal(@"C:\Users\someone\AppData\Local\PhotoGeoExplorer\Logs", directory);
    }

    // 不正な上書きで静的初期化が例外になると、アプリの起動が止まる。ログ機構は失敗させず既定へ戻す
    [Fact]
    public void AnOverrideWithAnInvalidCharacterFallsBackToTheDefaultDirectory()
    {
        var directory = AppLogLocation.ResolveDirectory("C:\\logs\0dir", @"C:\Users\someone\AppData\Local");

        Assert.Equal(@"C:\Users\someone\AppData\Local\PhotoGeoExplorer\Logs", directory);
    }

    // 相対パスは作業ディレクトリで解決先が変わり、アプリと起動元でずれる。絶対パスだけを受け付ける
    [Theory]
    [InlineData("logs")]
    [InlineData(@"..\logs")]
    [InlineData(@"\logs")]
    [InlineData("C:logs")]
    public void ARelativeOverrideFallsBackToTheDefaultDirectory(string overrideDirectory)
    {
        var directory = AppLogLocation.ResolveDirectory(overrideDirectory, @"C:\Users\someone\AppData\Local");

        Assert.Equal(@"C:\Users\someone\AppData\Local\PhotoGeoExplorer\Logs", directory);
    }

    [Fact]
    public void ARelativeOverrideThatIsTooLongFallsBackToTheDefaultDirectory()
    {
        var directory = AppLogLocation.ResolveDirectory(new string('a', 32760), @"C:\Users\someone\AppData\Local");

        Assert.Equal(@"C:\Users\someone\AppData\Local\PhotoGeoExplorer\Logs", directory);
    }

    [Fact]
    public void AnOverrideThatIsTooLongFallsBackToTheDefaultDirectory()
    {
        var directory = AppLogLocation.ResolveDirectory("C:\\" + new string('a', 40000), @"C:\Users\someone\AppData\Local");

        Assert.Equal(@"C:\Users\someone\AppData\Local\PhotoGeoExplorer\Logs", directory);
    }

    [Fact]
    public void AnOverrideReplacesTheDirectoryWithItsFullPath()
    {
        var overrideDirectory = Path.Combine(Path.GetTempPath(), "somewhere", "..", "logs-here");

        var directory = AppLogLocation.ResolveDirectory(overrideDirectory, @"C:\Users\someone\AppData\Local");

        Assert.Equal(Path.GetFullPath(overrideDirectory), directory);
    }

    // 実アプリの app.log を汚さない（#426）
    [Fact]
    public void TestsWriteTheirLogOutsideTheAppDataLogsFolder()
    {
        var appLogs = AppLogLocation.ResolveDirectory(null, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

        Assert.Equal(Path.Combine(TestLogIsolation.LogDirectory, "app.log"), AppLog.LogFilePath);
        Assert.NotEqual(appLogs, Path.GetDirectoryName(AppLog.LogFilePath));
    }
}
