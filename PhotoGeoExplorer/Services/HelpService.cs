using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Windows.Globalization;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// どのヘルプを開くか・初回の案内を出すかを決め、表示を <see cref="IHelpDialog"/> と <see cref="IHelpHtmlWindow"/> に頼む
/// </summary>
internal sealed class HelpService : IHelpService
{
    private readonly IDialogService _dialogService;
    private readonly IHelpDialog _helpDialog;
    private readonly IHelpHtmlWindow _helpHtmlWindow;
    private readonly Func<string?> _getLanguageOverride;
    private readonly Func<string?> _getExternalContentBaseUrl;
    private readonly Func<bool> _getShowQuickStartOnStartup;
    private readonly Action<bool> _setShowQuickStartOnStartup;
    private readonly Func<Task> _saveQuickStartPreferenceAsync;
    private readonly bool _settingsFileExistsAtStartup;
    private readonly Func<IReadOnlyList<string>> _getPreferredLanguages;
    private readonly string _baseDirectory;
    private bool _disposed;

    public HelpService(
        IDialogService dialogService,
        IHelpDialog helpDialog,
        IHelpHtmlWindow helpHtmlWindow,
        Func<string?> getLanguageOverride,
        Func<string?> getExternalContentBaseUrl,
        Func<bool> getShowQuickStartOnStartup,
        Action<bool> setShowQuickStartOnStartup,
        Func<Task> saveQuickStartPreferenceAsync,
        bool settingsFileExistsAtStartup,
        Func<IReadOnlyList<string>>? getPreferredLanguages = null,
        string? baseDirectory = null)
    {
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _helpDialog = helpDialog ?? throw new ArgumentNullException(nameof(helpDialog));
        _helpHtmlWindow = helpHtmlWindow ?? throw new ArgumentNullException(nameof(helpHtmlWindow));
        _getLanguageOverride = getLanguageOverride ?? throw new ArgumentNullException(nameof(getLanguageOverride));
        _getExternalContentBaseUrl = getExternalContentBaseUrl ?? throw new ArgumentNullException(nameof(getExternalContentBaseUrl));
        _getShowQuickStartOnStartup = getShowQuickStartOnStartup ?? throw new ArgumentNullException(nameof(getShowQuickStartOnStartup));
        _setShowQuickStartOnStartup = setShowQuickStartOnStartup ?? throw new ArgumentNullException(nameof(setShowQuickStartOnStartup));
        _saveQuickStartPreferenceAsync = saveQuickStartPreferenceAsync ?? throw new ArgumentNullException(nameof(saveQuickStartPreferenceAsync));
        _settingsFileExistsAtStartup = settingsFileExistsAtStartup;
        _getPreferredLanguages = getPreferredLanguages ?? (() => ApplicationLanguages.Languages);
        _baseDirectory = baseDirectory ?? AppContext.BaseDirectory;
    }

    public async Task ShowGettingStartedAsync()
    {
        const string titleKey = "Dialog.Help.GettingStarted.Title";
        var showOnStartup = await _helpDialog.ShowQuickStartAsync(
            LocalizationService.GetString(titleKey),
            LocalizationService.GetString("Dialog.Help.GettingStarted.Detail"),
            _getShowQuickStartOnStartup()).ConfigureAwait(true);
        if (showOnStartup is null)
        {
            LogSkippedDialog(titleKey);
            return;
        }

        _setShowQuickStartOnStartup(showOnStartup.Value);
        await _saveQuickStartPreferenceAsync().ConfigureAwait(true);
    }

    public async Task ShowBasicsAsync()
    {
        const string titleKey = "Dialog.Help.Basics.Title";
        if (!await _helpDialog.ShowHelpAsync(
            LocalizationService.GetString(titleKey),
            LocalizationService.GetString("Dialog.Help.Basics.Detail")).ConfigureAwait(true))
        {
            LogSkippedDialog(titleKey);
        }
    }

    public async Task ShowHelpHtmlWindowAsync()
    {
        var localFallbackUri = TryGetHelpHtmlUri();
        var externalUri = TryGetExternalHelpHtmlUri(
            _getExternalContentBaseUrl(),
            _getLanguageOverride(),
            _getPreferredLanguages(),
            CultureInfo.CurrentUICulture.Name);
        var uri = externalUri ?? localFallbackUri;
        if (uri is null)
        {
            await ShowHelpHtmlMissingDialogAsync().ConfigureAwait(true);
            return;
        }

        var externalBaseUri = externalUri is null
            ? null
            : GetExternalContentBaseUri(_getExternalContentBaseUrl());

        _helpHtmlWindow.ShowOrNavigate(
            uri,
            localFallbackUri,
            externalBaseUri,
            LocalizationService.GetString("Dialog.Help.Html.Title"));
    }

    public async Task ShowAboutAsync()
    {
        var version = typeof(PhotoGeoExplorer.App).Assembly.GetName().Version?.ToString()
            ?? LocalizationService.GetString("Common.Unknown");

        await _dialogService.ShowMessageDialogAsync(
            LocalizationService.GetString("Dialog.About.Title"),
            LocalizationService.Format("Dialog.About.Detail", version)).ConfigureAwait(true);
    }

    public async Task ShowQuickStartIfNeededAsync()
    {
        if (_settingsFileExistsAtStartup && !_getShowQuickStartOnStartup())
        {
            return;
        }

        await ShowGettingStartedAsync().ConfigureAwait(true);
    }

    public void CloseHelpWindow()
    {
        _helpHtmlWindow.Close();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _helpHtmlWindow.Dispose();
        GC.SuppressFinalize(this);
    }

    internal static Uri? TryGetHelpHtmlUri(
        string baseDirectory,
        string? languageOverride,
        IReadOnlyList<string>? preferredLanguages,
        string currentUiCultureName)
    {
        ArgumentNullException.ThrowIfNull(baseDirectory);
        ArgumentNullException.ThrowIfNull(currentUiCultureName);

        var helpDirectory = Path.Combine(baseDirectory, "wwwroot", "help");
        var preferredFileName = GetHelpHtmlFileName(languageOverride, preferredLanguages, currentUiCultureName);
        var preferredPath = Path.Combine(helpDirectory, preferredFileName);
        if (File.Exists(preferredPath))
        {
            return new Uri(preferredPath);
        }

        var fallbackPath = Path.Combine(helpDirectory, "index.html");
        if (File.Exists(fallbackPath))
        {
            if (!string.Equals(preferredFileName, "index.html", StringComparison.OrdinalIgnoreCase))
            {
                AppLog.Info($"Help HTML fallback to {fallbackPath}");
            }

            return new Uri(fallbackPath);
        }

        AppLog.Error($"Help HTML not found: {preferredPath}");
        return null;
    }

    internal static string GetHelpHtmlFileName(
        string? languageOverride,
        IReadOnlyList<string>? preferredLanguages,
        string currentUiCultureName)
    {
        ArgumentNullException.ThrowIfNull(currentUiCultureName);

        var language = languageOverride;
        if (string.IsNullOrWhiteSpace(language))
        {
            language = preferredLanguages is { Count: > 0 }
                ? preferredLanguages[0]
                : currentUiCultureName;
        }

        if (!string.IsNullOrWhiteSpace(language)
            && language.StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            return "index.en.html";
        }

        return "index.html";
    }

    internal static Uri? TryGetExternalHelpHtmlUri(
        string? externalContentBaseUrl,
        string? languageOverride,
        IReadOnlyList<string>? preferredLanguages,
        string currentUiCultureName)
    {
        ArgumentNullException.ThrowIfNull(currentUiCultureName);

        var baseUri = GetExternalContentBaseUri(externalContentBaseUrl);
        if (baseUri is null)
        {
            return null;
        }

        var fileName = GetHelpHtmlFileName(languageOverride, preferredLanguages, currentUiCultureName);
        return new Uri(baseUri, $"help/{fileName}");
    }

    internal static Uri? GetExternalPrivacyPolicyUri(string? externalContentBaseUrl)
    {
        var baseUri = GetExternalContentBaseUri(externalContentBaseUrl);
        return baseUri is null
            ? null
            : new Uri(baseUri, "privacy-policy");
    }

    private static void LogSkippedDialog(string titleKey)
    {
        AppLog.Info($"Help dialog skipped because XamlRoot is unavailable: {titleKey}");
    }

    private Uri? TryGetHelpHtmlUri()
    {
        return TryGetHelpHtmlUri(
            _baseDirectory,
            _getLanguageOverride(),
            _getPreferredLanguages(),
            CultureInfo.CurrentUICulture.Name);
    }

    private static Uri? GetExternalContentBaseUri(string? externalContentBaseUrl)
    {
        if (string.IsNullOrWhiteSpace(externalContentBaseUrl))
        {
            return null;
        }

        var normalized = externalContentBaseUrl.Trim().TrimEnd('/') + "/";
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var parsed))
        {
            return null;
        }

        if (string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return parsed;
        }

        return null;
    }

    private async Task ShowHelpHtmlMissingDialogAsync()
    {
        await _dialogService.ShowMessageDialogAsync(
            LocalizationService.GetString("Dialog.Help.HtmlMissing.Title"),
            LocalizationService.GetString("Dialog.Help.HtmlMissing.Detail")).ConfigureAwait(true);
    }
}
