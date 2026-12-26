using Microsoft.UI.Xaml.Controls;
using PhotoGeoExplorer.Services;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace PhotoGeoExplorer.Tests;

public sealed class HelpServiceTests : IDisposable
{
    private static readonly string[] EnglishFirstPreferredLanguages = ["en-GB", "ja-JP"];
    private readonly List<string> _tempDirectories = new();
    private readonly FakeDialogService _messages = new();
    private readonly FakeHelpDialog _helpDialog = new();
    private readonly FakeHelpHtmlWindow _window = new();
    private readonly List<string> _preferenceChanges = [];
    private bool _showQuickStart = true;

    [Fact]
    public void GetHelpHtmlFileNameReturnsEnglishFileWhenLanguageOverrideIsEnglish()
    {
        var result = HelpService.GetHelpHtmlFileName(
            languageOverride: "en-US",
            preferredLanguages: null,
            currentUiCultureName: "ja-JP");

        Assert.Equal("index.en.html", result);
    }

    [Fact]
    public void GetHelpHtmlFileNameReturnsDefaultFileWhenLanguageOverrideIsJapanese()
    {
        var result = HelpService.GetHelpHtmlFileName(
            languageOverride: "ja-JP",
            preferredLanguages: null,
            currentUiCultureName: "en-US");

        Assert.Equal("index.html", result);
    }

    [Fact]
    public void GetHelpHtmlFileNameUsesPreferredLanguagesWhenLanguageOverrideIsMissing()
    {
        var result = HelpService.GetHelpHtmlFileName(
            languageOverride: null,
            preferredLanguages: EnglishFirstPreferredLanguages,
            currentUiCultureName: "ja-JP");

        Assert.Equal("index.en.html", result);
    }

    [Fact]
    public void GetHelpHtmlFileNameUsesCurrentCultureWhenLanguageOverrideAndPreferredLanguagesAreMissing()
    {
        var result = HelpService.GetHelpHtmlFileName(
            languageOverride: null,
            preferredLanguages: Array.Empty<string>(),
            currentUiCultureName: "en-US");

        Assert.Equal("index.en.html", result);
    }

    [Fact]
    public void TryGetHelpHtmlUriReturnsPreferredFileWhenItExists()
    {
        var root = CreateTempDirectory();
        var helpDirectory = Path.Combine(root, "wwwroot", "help");
        Directory.CreateDirectory(helpDirectory);

        var preferredPath = Path.Combine(helpDirectory, "index.en.html");
        File.WriteAllText(preferredPath, "<html>english</html>");
        File.WriteAllText(Path.Combine(helpDirectory, "index.html"), "<html>default</html>");

        var uri = HelpService.TryGetHelpHtmlUri(
            baseDirectory: root,
            languageOverride: "en-US",
            preferredLanguages: null,
            currentUiCultureName: "ja-JP");

        Assert.NotNull(uri);
        Assert.Equal(NormalizePath(preferredPath), NormalizePath(uri!.LocalPath));
    }

    [Fact]
    public void TryGetHelpHtmlUriFallsBackToDefaultFileWhenPreferredFileDoesNotExist()
    {
        var root = CreateTempDirectory();
        var helpDirectory = Path.Combine(root, "wwwroot", "help");
        Directory.CreateDirectory(helpDirectory);

        var fallbackPath = Path.Combine(helpDirectory, "index.html");
        File.WriteAllText(fallbackPath, "<html>default</html>");

        var uri = HelpService.TryGetHelpHtmlUri(
            baseDirectory: root,
            languageOverride: "en-US",
            preferredLanguages: null,
            currentUiCultureName: "ja-JP");

        Assert.NotNull(uri);
        Assert.Equal(NormalizePath(fallbackPath), NormalizePath(uri!.LocalPath));
    }

    [Fact]
    public void TryGetHelpHtmlUriReturnsNullWhenHelpFilesAreMissing()
    {
        var root = CreateTempDirectory();
        Directory.CreateDirectory(Path.Combine(root, "wwwroot", "help"));

        var uri = HelpService.TryGetHelpHtmlUri(
            baseDirectory: root,
            languageOverride: "ja-JP",
            preferredLanguages: null,
            currentUiCultureName: "ja-JP");

        Assert.Null(uri);
    }

    [Fact]
    public void TryGetExternalHelpHtmlUriReturnsNullWhenBaseUrlIsMissing()
    {
        var uri = HelpService.TryGetExternalHelpHtmlUri(
            externalContentBaseUrl: null,
            languageOverride: "ja-JP",
            preferredLanguages: null,
            currentUiCultureName: "ja-JP");

        Assert.Null(uri);
    }

    [Fact]
    public void TryGetExternalHelpHtmlUriBuildsEnglishHelpUrl()
    {
        var uri = HelpService.TryGetExternalHelpHtmlUri(
            externalContentBaseUrl: "https://photogeoexplorer.pages.dev",
            languageOverride: "en-US",
            preferredLanguages: null,
            currentUiCultureName: "ja-JP");

        Assert.NotNull(uri);
        Assert.Equal("https://photogeoexplorer.pages.dev/help/index.en.html", uri!.AbsoluteUri);
    }

    [Fact]
    public void GetExternalPrivacyPolicyUriBuildsExpectedUrl()
    {
        var uri = HelpService.GetExternalPrivacyPolicyUri("https://photogeoexplorer.pages.dev/");

        Assert.NotNull(uri);
        Assert.Equal("https://photogeoexplorer.pages.dev/privacy-policy", uri!.AbsoluteUri);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task GettingStartedSavesTheStartupPreferenceAfterClosing(bool initial, bool chosen)
    {
        _showQuickStart = initial;
        _helpDialog.QuickStartResult = chosen;
        using var service = CreateService();

        await service.ShowGettingStartedAsync().ConfigureAwait(true);

        var expected = $"quickstart {LocalizationService.GetString("Dialog.Help.GettingStarted.Title")} {initial}";
        Assert.Equal([expected], _helpDialog.Shown);
        Assert.Equal([$"set {chosen}", "save"], _preferenceChanges);
    }

    [Fact]
    public async Task GettingStartedKeepsThePreferenceWhenTheDialogCannotBeShown()
    {
        _helpDialog.QuickStartResult = null;
        using var service = CreateService();

        await service.ShowGettingStartedAsync().ConfigureAwait(true);

        Assert.Empty(_preferenceChanges);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    public async Task QuickStartIsShownOnTheFirstRunOrWhenEnabled(bool settingsFileExists, bool enabled, bool shown)
    {
        _showQuickStart = enabled;
        using var service = CreateService(settingsFileExists: settingsFileExists);

        await service.ShowQuickStartIfNeededAsync().ConfigureAwait(true);

        Assert.Equal(shown ? 1 : 0, _helpDialog.Shown.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BasicsNeverTouchesTheStartupPreference(bool canShow)
    {
        _helpDialog.CanShow = canShow;
        using var service = CreateService();

        await service.ShowBasicsAsync().ConfigureAwait(true);

        Assert.Equal([$"help {LocalizationService.GetString("Dialog.Help.Basics.Title")}"], _helpDialog.Shown);
        Assert.Empty(_preferenceChanges);
    }

    [Fact]
    public async Task AboutShowsTheAppVersion()
    {
        using var service = CreateService();

        await service.ShowAboutAsync().ConfigureAwait(true);

        var version = typeof(App).Assembly.GetName().Version!.ToString();
        Assert.Equal(
            [(LocalizationService.GetString("Dialog.About.Title"), LocalizationService.Format("Dialog.About.Detail", version))],
            _messages.Shown);
    }

    [Fact]
    public async Task HtmlHelpOpensTheExternalPageWithTheLocalFallback()
    {
        var root = CreateHelpFiles();
        using var service = CreateService(root, "https://example.com/app");

        await service.ShowHelpHtmlWindowAsync().ConfigureAwait(true);

        var opened = Assert.Single(_window.Opened);
        Assert.Equal("https://example.com/app/help/index.en.html", opened.Uri.AbsoluteUri);
        Assert.Equal(new Uri(Path.Combine(root, "wwwroot", "help", "index.html")), opened.LocalFallback);
        Assert.Equal("https://example.com/app/", opened.ExternalBase?.AbsoluteUri);
        Assert.Equal(LocalizationService.GetString("Dialog.Help.Html.Title"), opened.Title);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not a url")]
    [InlineData("ftp://example.com")]
    public async Task HtmlHelpOpensTheLocalPageWithoutAUsableExternalSite(string? externalSite)
    {
        using var service = CreateService(CreateHelpFiles(), externalSite);

        await service.ShowHelpHtmlWindowAsync().ConfigureAwait(true);

        var opened = Assert.Single(_window.Opened);
        Assert.Equal(opened.LocalFallback, opened.Uri);
        Assert.Null(opened.ExternalBase);
    }

    [Fact]
    public async Task HtmlHelpExplainsWhenNoPageIsAvailable()
    {
        using var service = CreateService(CreateTempDirectory());

        await service.ShowHelpHtmlWindowAsync().ConfigureAwait(true);

        Assert.Empty(_window.Opened);
        Assert.Equal(
            [(LocalizationService.GetString("Dialog.Help.HtmlMissing.Title"), LocalizationService.GetString("Dialog.Help.HtmlMissing.Detail"))],
            _messages.Shown);
    }

    [Fact]
    public void ClosingAndDisposingReachTheHelpWindowOnce()
    {
        var service = CreateService();

        service.CloseHelpWindow();
        service.Dispose();
        service.Dispose();

        Assert.Equal(1, _window.CloseCount);
        Assert.Equal(1, _window.DisposeCount);
    }

    public void Dispose()
    {
        _window.Dispose();
        foreach (var directory in _tempDirectories)
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private string CreateTempDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PhotoGeoExplorerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        _tempDirectories.Add(directory);
        return directory;
    }

    private string CreateHelpFiles()
    {
        var root = CreateTempDirectory();
        var helpDirectory = Path.Combine(root, "wwwroot", "help");
        Directory.CreateDirectory(helpDirectory);
        File.WriteAllText(Path.Combine(helpDirectory, "index.html"), "<html>default</html>");
        return root;
    }

    private HelpService CreateService(
        string? baseDirectory = null,
        string? externalContentBaseUrl = null,
        bool settingsFileExists = true)
        => new(
            _messages,
            _helpDialog,
            _window,
            () => null,
            () => externalContentBaseUrl,
            () => _showQuickStart,
            value => _preferenceChanges.Add($"set {value}"),
            () =>
            {
                _preferenceChanges.Add("save");
                return Task.CompletedTask;
            },
            settingsFileExists,
            () => EnglishFirstPreferredLanguages,
            baseDirectory);

    private static string NormalizePath(string path)
    {
        return Path.GetFullPath(path)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private sealed class FakeHelpDialog : IHelpDialog
    {
        public List<string> Shown { get; } = [];

        public bool CanShow { get; set; } = true;

        public bool? QuickStartResult { get; set; } = true;

        public Task<bool> ShowHelpAsync(string title, string message)
        {
            Shown.Add($"help {title}");
            return Task.FromResult(CanShow);
        }

        public Task<bool?> ShowQuickStartAsync(string title, string message, bool showOnStartup)
        {
            Shown.Add($"quickstart {title} {showOnStartup}");
            return Task.FromResult(QuickStartResult);
        }
    }

    private sealed class FakeHelpHtmlWindow : IHelpHtmlWindow
    {
        public List<(Uri Uri, Uri? LocalFallback, Uri? ExternalBase, string Title)> Opened { get; } = [];

        public int CloseCount { get; private set; }

        public int DisposeCount { get; private set; }

        public void ShowOrNavigate(Uri uri, Uri? localFallbackUri, Uri? externalBaseUri, string windowTitle)
            => Opened.Add((uri, localFallbackUri, externalBaseUri, windowTitle));

        public void Close() => CloseCount++;

        public void Dispose() => DisposeCount++;
    }

    private sealed class FakeDialogService : IDialogService
    {
        public List<(string Title, string Message)> Shown { get; } = [];

        public Task ShowMessageDialogAsync(string title, string message, CancellationToken cancellationToken = default)
        {
            Shown.Add((title, message));
            return Task.CompletedTask;
        }

        public Task<ContentDialogResult?> ShowContentDialogAsync(ContentDialog dialog, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<StorageFile?> ShowFilePickerAsync(
            PickerLocationId startLocation,
            IReadOnlyList<string>? fileTypeFilter = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<StorageFile?> ShowSaveFilePickerAsync(
            PickerLocationId startLocation,
            string suggestedFileName,
            IReadOnlyDictionary<string, IReadOnlyList<string>>? fileTypeChoices = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<string?> ShowMapImageSaveFilePickerAsync(
            MapImageSavePickerOptions options,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
