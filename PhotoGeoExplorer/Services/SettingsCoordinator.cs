using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.Windows.Globalization;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.FileBrowser;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.State;
using PhotoGeoExplorer.ViewModels;
using Windows.Storage.Pickers;

namespace PhotoGeoExplorer.Services;

internal sealed class SettingsCoordinator : ISettingsCoordinator
{
    private static readonly TimeSpan SaveDebounce = TimeSpan.FromMilliseconds(300);
    private static readonly IReadOnlyList<string> JsonFileTypeFilter = new[] { ".json" };
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> JsonFileTypeChoices =
        new Dictionary<string, IReadOnlyList<string>>
        {
            { "JSON", JsonFileTypeFilter }
        };
    private readonly SettingsService _settingsService;
    private readonly IDialogService _dialogService;
    private readonly Action<ElementTheme> _setRequestedTheme;
    private readonly FileBrowserPaneViewModel _fileBrowserPaneViewModel;
    private readonly MapPaneViewModel _mapPaneViewModel;
    private readonly MainViewModel _shellViewModel;
    private readonly Func<string?> _startupFilePathProvider;
    private readonly Func<TimeSpan, CancellationToken, Task> _debounceDelayAsync;
    private CancellationTokenSource? _settingsCts;
    private bool _isApplyingSettings;
    private string? _languageOverride;
    private ThemePreference _themePreference = ThemePreference.System;
    private int _mapDefaultZoomLevel = MapZoomLevelCatalog.Default;
    private MapTileSourceType _mapTileSource = AppSettings.DefaultMapTileSource;
    private bool? _japanMapSourcesEnabled;
    private bool _japanMapSourcesDefault;
    private bool _showQuickStartOnStartup;
    private string? _externalContentBaseUrl = AppSettings.DefaultExternalContentBaseUrl;
    private PaneLayoutPreset _paneLayoutPreset = AppSettings.DefaultPaneLayoutPreset;
    private PaneViewType _paneRegion1View = AppSettings.DefaultPaneRegion1View;
    private PaneViewType _paneRegion2View = AppSettings.DefaultPaneRegion2View;
    private PaneViewType _paneRegion3View = AppSettings.DefaultPaneRegion3View;
    private bool _disposed;

    public SettingsCoordinator(
        SettingsService settingsService,
        IDialogService dialogService,
        Action<ElementTheme> setRequestedTheme,
        FileBrowserPaneViewModel fileBrowserPaneViewModel,
        MapPaneViewModel mapPaneViewModel,
        MainViewModel shellViewModel,
        Func<string?> startupFilePathProvider,
        Func<TimeSpan, CancellationToken, Task>? debounceDelayAsync = null)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _setRequestedTheme = setRequestedTheme ?? throw new ArgumentNullException(nameof(setRequestedTheme));
        _fileBrowserPaneViewModel = fileBrowserPaneViewModel ?? throw new ArgumentNullException(nameof(fileBrowserPaneViewModel));
        _mapPaneViewModel = mapPaneViewModel ?? throw new ArgumentNullException(nameof(mapPaneViewModel));
        _shellViewModel = shellViewModel ?? throw new ArgumentNullException(nameof(shellViewModel));
        _startupFilePathProvider = startupFilePathProvider ?? throw new ArgumentNullException(nameof(startupFilePathProvider));
        _debounceDelayAsync = debounceDelayAsync ?? Task.Delay;
        SettingsFileExistsAtStartup = _settingsService.SettingsFileExists();
        UpdateShellSettingsState();
        _fileBrowserPaneViewModel.PropertyChanged += OnFileBrowserPanePropertyChanged;
        MapHeaderDisplay.PropertyChanged += OnMapHeaderDisplayPropertyChanged;
        _mapPaneViewModel.AreaDataAcquisition.PropertyChanged += OnAreaDataAcquisitionPropertyChanged;
        _mapPaneViewModel.IsJapanMapSourcesEnabled = () => JapanMapSourcesEnabled;
    }

    public bool SettingsFileExistsAtStartup { get; }

    public string? LanguageOverride => _languageOverride;

    public string? ExternalContentBaseUrl => _externalContentBaseUrl;

    public bool ShowQuickStartOnStartup
    {
        get => _showQuickStartOnStartup;
        set => _showQuickStartOnStartup = value;
    }

    public PaneLayoutPreset PaneLayoutPreset => _paneLayoutPreset;

    public PaneViewType PaneRegion1View => _paneRegion1View;

    public PaneViewType PaneRegion2View => _paneRegion2View;

    public PaneViewType PaneRegion3View => _paneRegion3View;

    public MapHeaderDisplaySettings MapHeaderDisplay => _mapPaneViewModel.LocationInfo.DisplaySettings;

    public event EventHandler<PaneLayoutChangedEventArgs>? PaneLayoutChanged;

    public async Task LoadAsync()
    {
        _isApplyingSettings = true;
        try
        {
            var settings = await _settingsService.LoadAsync().ConfigureAwait(true);
            await ApplySettingsAsync(settings).ConfigureAwait(true);
        }
        finally
        {
            _isApplyingSettings = false;
        }
    }

    public void ScheduleSave()
    {
        if (_isApplyingSettings)
        {
            return;
        }

        var previous = _settingsCts;
        _settingsCts = new CancellationTokenSource();
        previous?.Cancel();
        previous?.Dispose();

        var token = _settingsCts.Token;
        _ = SaveSettingsDelayedAsync(token);
    }

    public Task SaveAsync()
    {
        CancelPendingSave();
        var settings = BuildSettingsSnapshot();
        return _settingsService.SaveAsync(settings);
    }

    public Task ChangeLanguageAsync(string? languageTag, bool showRestartPrompt)
    {
        return ApplyLanguageSettingAsync(languageTag, showRestartPrompt);
    }

    public void ChangeTheme(ThemePreference preference)
    {
        ApplyThemePreference(preference, saveSettings: true);
    }

    public void ChangeMapZoomLevel(int level)
    {
        var normalized = SettingsNormalization.NormalizeMapZoomLevel(level);
        var changed = _mapDefaultZoomLevel != normalized;
        _mapDefaultZoomLevel = normalized;
        _mapPaneViewModel.MapDefaultZoomLevel = normalized;
        UpdateShellSettingsState();

        if (changed && !_isApplyingSettings)
        {
            ScheduleSave();
        }
    }

    public bool JapanMapSourcesEnabled
    {
        get => _japanMapSourcesEnabled ?? _japanMapSourcesDefault;
        set => SetJapanMapSourcesPreference(value);
    }

    public void ResetJapanMapSources() => SetJapanMapSourcesPreference(null);

    private void SetJapanMapSourcesPreference(bool? enabled)
    {
        if (_japanMapSourcesEnabled == enabled)
        {
            return;
        }

        _japanMapSourcesEnabled = enabled;
        var availableSource = MapBackgroundCatalog.ResolveSource(_mapTileSource, JapanMapSourcesEnabled);
        if (availableSource != _mapTileSource)
        {
            ChangeMapTileSource(availableSource);
        }
        else
        {
            ScheduleSave();
        }
    }

    public void ChangeMapTileSource(MapTileSourceType sourceType)
    {
        if (!Enum.IsDefined(sourceType))
        {
            return;
        }

        sourceType = MapBackgroundCatalog.ResolveSource(sourceType, JapanMapSourcesEnabled);
        var changed = _mapTileSource != sourceType;
        _mapTileSource = sourceType;
        _mapPaneViewModel.Background.SwitchTileSource(sourceType);
        UpdateShellSettingsState();

        if (changed && !_isApplyingSettings)
        {
            ScheduleSave();
        }
    }

    public void RefreshMapBackground()
    {
        _mapPaneViewModel.Background.SwitchTileSource(_mapTileSource);
    }

    public void ChangePaneLayout(PaneLayoutPreset preset, PaneViewType region1View, PaneViewType region2View, PaneViewType region3View)
    {
        var normalizedPreset = SettingsNormalization.NormalizePaneLayoutPreset(preset);
        var normalizedViews = SettingsNormalization.NormalizePaneRegionViews(region1View, region2View, region3View);
        ApplyPaneLayoutSettings(normalizedPreset, normalizedViews.Region1View, normalizedViews.Region2View, normalizedViews.Region3View, saveSettings: true);
    }

    public async Task ExportSettingsAsync()
    {
        var file = await _dialogService.ShowSaveFilePickerAsync(
            PickerLocationId.DocumentsLibrary,
            "PhotoGeoExplorer.settings",
            JsonFileTypeChoices).ConfigureAwait(true);
        if (file is null)
        {
            return;
        }

        var settings = BuildSettingsSnapshot();
        await SettingsService.ExportAsync(settings, file.Path).ConfigureAwait(true);
    }

    public async Task ImportSettingsAsync()
    {
        var file = await _dialogService.ShowFilePickerAsync(
            PickerLocationId.DocumentsLibrary,
            JsonFileTypeFilter).ConfigureAwait(true);
        if (file is null)
        {
            return;
        }

        var settings = await SettingsService.ImportAsync(file.Path).ConfigureAwait(true);
        if (settings is null)
        {
            _ = ShowNoticeAsync("Dialog.ImportFailed.Title", "Dialog.ImportFailed.Detail");
            return;
        }

        _isApplyingSettings = true;
        try
        {
            await ApplySettingsAsync(settings, showLanguagePrompt: true).ConfigureAwait(true);
        }
        finally
        {
            _isApplyingSettings = false;
        }

        await _settingsService.SaveAsync(settings).ConfigureAwait(true);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _fileBrowserPaneViewModel.PropertyChanged -= OnFileBrowserPanePropertyChanged;
        MapHeaderDisplay.PropertyChanged -= OnMapHeaderDisplayPropertyChanged;
        _mapPaneViewModel.AreaDataAcquisition.PropertyChanged -= OnAreaDataAcquisitionPropertyChanged;
        _settingsCts?.Cancel();
        _settingsCts?.Dispose();
        _settingsCts = null;
        GC.SuppressFinalize(this);
    }

    private async Task ApplySettingsAsync(AppSettings settings, bool showLanguagePrompt = false)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await ApplyLanguageSettingAsync(settings.Language, showLanguagePrompt).ConfigureAwait(true);
        ApplyThemePreference(settings.Theme, saveSettings: false);

        _mapDefaultZoomLevel = SettingsNormalization.NormalizeMapZoomLevel(settings.MapDefaultZoomLevel);
        _mapPaneViewModel.MapDefaultZoomLevel = _mapDefaultZoomLevel;
        _showQuickStartOnStartup = settings.ShowQuickStartOnStartup;
        _externalContentBaseUrl = SettingsNormalization.NormalizeExternalContentBaseUrl(settings.ExternalContentBaseUrl);
        MapHeaderDisplay.Apply(settings);
        _mapPaneViewModel.AreaDataAcquisition.Mode = Enum.IsDefined(settings.AreaDataDownloadMode) ? settings.AreaDataDownloadMode : AreaDataDownloadMode.Ask;

        // 表示言語の変更は再起動後に反映されるため、読み込み時点で未設定の場合の既定値を決める。
        _japanMapSourcesDefault = MapBackgroundCatalog.ResolveJapanMapSourcesEnabled(null, _languageOverride);
        _japanMapSourcesEnabled = settings.JapanMapSourcesEnabled;
        var savedTileSource = MapBackgroundCatalog.ResolveSource(settings.MapTileSource, JapanMapSourcesEnabled);
        if (savedTileSource != _mapTileSource)
        {
            _mapPaneViewModel.Background.SwitchTileSource(savedTileSource);
            _mapTileSource = savedTileSource;
        }

        _fileBrowserPaneViewModel.ShowImagesOnly = settings.ShowImagesOnly;
        _fileBrowserPaneViewModel.FileViewMode = Enum.IsDefined<FileViewMode>(settings.FileViewMode)
            ? settings.FileViewMode
            : FileViewMode.Details;
        _fileBrowserPaneViewModel.ShowDetailsModifiedColumn = settings.ShowDetailsModifiedColumn;
        _fileBrowserPaneViewModel.ShowDetailsResolutionColumn = settings.ShowDetailsResolutionColumn;
        _fileBrowserPaneViewModel.ShowDetailsSizeColumn = settings.ShowDetailsSizeColumn;
        _fileBrowserPaneViewModel.ShowDetailsTakenAtColumn = settings.ShowDetailsTakenAtColumn;
        _fileBrowserPaneViewModel.ShowDetailsLocationColumn = settings.ShowDetailsLocationColumn;
        var normalizedPreset = SettingsNormalization.NormalizePaneLayoutPreset(settings.PaneLayoutPreset);
        var normalizedViews = SettingsNormalization.NormalizePaneRegionViews(settings.PaneRegion1View, settings.PaneRegion2View, settings.PaneRegion3View);
        settings.PaneLayoutPreset = normalizedPreset;
        settings.PaneRegion1View = normalizedViews.Region1View;
        settings.PaneRegion2View = normalizedViews.Region2View;
        settings.PaneRegion3View = normalizedViews.Region3View;
        ApplyPaneLayoutSettings(
            normalizedPreset,
            normalizedViews.Region1View,
            normalizedViews.Region2View,
            normalizedViews.Region3View,
            saveSettings: false);

        UpdateShellSettingsState();

        var startupFilePath = _startupFilePathProvider();
        if (!string.IsNullOrWhiteSpace(startupFilePath) && File.Exists(startupFilePath))
        {
            AppLog.Info("Skipping LastFolderPath restoration because a valid startup file path is specified.");
            return;
        }

        if (!string.IsNullOrWhiteSpace(settings.LastFolderPath))
        {
            var validPath = SettingsNormalization.FindValidAncestorPath(settings.LastFolderPath);
            if (!string.IsNullOrWhiteSpace(validPath))
            {
                await _fileBrowserPaneViewModel.LoadFolderAsync(validPath).ConfigureAwait(true);

                if (!string.Equals(validPath, settings.LastFolderPath, StringComparison.OrdinalIgnoreCase))
                {
                    AppLog.Info($"LastFolderPath recovered from '{settings.LastFolderPath}' to ancestor '{validPath}'");
                    settings.LastFolderPath = validPath;
                    await _settingsService.SaveAsync(settings).ConfigureAwait(true);
                }
            }
        }
    }

    private async Task ApplyLanguageSettingAsync(string? languageTag, bool showRestartPrompt)
    {
        var normalized = SettingsNormalization.NormalizeLanguageSetting(languageTag);
        var changed = !string.Equals(_languageOverride, normalized, StringComparison.OrdinalIgnoreCase);
        _languageOverride = normalized;
        ApplyLanguageOverride(normalized);
        UpdateShellSettingsState();

        if (!showRestartPrompt || !changed)
        {
            return;
        }

        if (!_isApplyingSettings)
        {
            await SaveAsync().ConfigureAwait(true);
        }

        _ = ShowNoticeAsync("Dialog.LanguageChanged.Title", "Dialog.LanguageChanged.Detail");
    }

    // 設定画面（ダイアログ）の中から呼ばれると、設定画面が閉じるまで表示されない。
    // 待つと残りの設定の適用と画面の更新が止まるため、呼び出し側は完了を待たない（#510）
    private async Task ShowNoticeAsync(string titleKey, string detailKey)
    {
        try
        {
            await _dialogService.ShowMessageDialogAsync(
                LocalizationService.GetString(titleKey),
                LocalizationService.GetString(detailKey)).ConfigureAwait(true);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            AppLog.Error($"Failed to show the notice '{titleKey}'.", ex);
        }
    }

    private void ApplyThemePreference(ThemePreference preference, bool saveSettings)
    {
        var changed = _themePreference != preference;
        _themePreference = preference;
        ApplyTheme(preference);
        UpdateShellSettingsState();

        if (saveSettings && changed && !_isApplyingSettings)
        {
            ScheduleSave();
        }
    }

    private void ApplyTheme(ThemePreference preference)
    {
        var requestedTheme = preference switch
        {
            ThemePreference.Light => ElementTheme.Light,
            ThemePreference.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
        _setRequestedTheme(requestedTheme);
    }

    private void ApplyPaneLayoutSettings(
        PaneLayoutPreset preset,
        PaneViewType region1View,
        PaneViewType region2View,
        PaneViewType region3View,
        bool saveSettings)
    {
        var changed = _paneLayoutPreset != preset
            || _paneRegion1View != region1View
            || _paneRegion2View != region2View
            || _paneRegion3View != region3View;

        _paneLayoutPreset = preset;
        _paneRegion1View = region1View;
        _paneRegion2View = region2View;
        _paneRegion3View = region3View;

        if (!changed)
        {
            return;
        }

        PaneLayoutChanged?.Invoke(this, new PaneLayoutChangedEventArgs(
            _paneLayoutPreset,
            _paneRegion1View,
            _paneRegion2View,
            _paneRegion3View));

        if (saveSettings && !_isApplyingSettings)
        {
            ScheduleSave();
        }
    }

    private void OnFileBrowserPanePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FileBrowserPaneViewModel.ShowImagesOnly)
            or nameof(FileBrowserPaneViewModel.FileViewMode)
            or nameof(FileBrowserPaneViewModel.ShowDetailsModifiedColumn)
            or nameof(FileBrowserPaneViewModel.ShowDetailsResolutionColumn)
            or nameof(FileBrowserPaneViewModel.ShowDetailsSizeColumn)
            or nameof(FileBrowserPaneViewModel.ShowDetailsTakenAtColumn)
            or nameof(FileBrowserPaneViewModel.ShowDetailsLocationColumn)
            or nameof(FileBrowserPaneViewModel.CurrentFolderPath))
        {
            ScheduleSave();
        }
    }

    private void OnMapHeaderDisplayPropertyChanged(object? sender, PropertyChangedEventArgs e)
        => ScheduleSave();

    private void OnAreaDataAcquisitionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // 取得中の状態（進捗など）の変化では保存しない
        if (e.PropertyName == nameof(AreaDataAcquisitionViewModel.Mode))
        {
            ScheduleSave();
        }
    }

    private static void ApplyLanguageOverride(string? normalized)
    {
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return;
        }

        try
        {
            ApplicationLanguages.PrimaryLanguageOverride = normalized;
        }
        catch (ArgumentException ex)
        {
            AppLog.Error("Failed to apply language override.", ex);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            AppLog.Error("Failed to apply language override.", ex);
        }
    }

    private async Task SaveSettingsDelayedAsync(CancellationToken token)
    {
        try
        {
            await _debounceDelayAsync(SaveDebounce, token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await SaveAsync().ConfigureAwait(true);
    }

    private void CancelPendingSave()
    {
        var pending = Interlocked.Exchange(ref _settingsCts, null);
        pending?.Cancel();
        pending?.Dispose();
    }

    private AppSettings BuildSettingsSnapshot()
    {
        return new AppSettings
        {
            LastFolderPath = _fileBrowserPaneViewModel.CurrentFolderPath,
            ShowImagesOnly = _fileBrowserPaneViewModel.ShowImagesOnly,
            FileViewMode = _fileBrowserPaneViewModel.FileViewMode,
            ShowDetailsModifiedColumn = _fileBrowserPaneViewModel.ShowDetailsModifiedColumn,
            ShowDetailsResolutionColumn = _fileBrowserPaneViewModel.ShowDetailsResolutionColumn,
            ShowDetailsSizeColumn = _fileBrowserPaneViewModel.ShowDetailsSizeColumn,
            ShowDetailsTakenAtColumn = _fileBrowserPaneViewModel.ShowDetailsTakenAtColumn,
            ShowDetailsLocationColumn = _fileBrowserPaneViewModel.ShowDetailsLocationColumn,
            Language = _languageOverride,
            Theme = _themePreference,
            MapDefaultZoomLevel = _mapDefaultZoomLevel,
            MapTileSource = _mapTileSource,
            JapanMapSourcesEnabled = _japanMapSourcesEnabled,
            ShowMapHeaderAddress = MapHeaderDisplay.ShowAddress,
            ShowMapHeaderRoadName = MapHeaderDisplay.ShowRoadName,
            ShowMapHeaderCoordinates = MapHeaderDisplay.ShowCoordinates,
            ShowMapHeaderZoom = MapHeaderDisplay.ShowZoom,
            MapHeaderIncludePrefecture = MapHeaderDisplay.IncludePrefecture,
            ShowMapShotDirection = MapHeaderDisplay.ShowShotDirection,
            ShowMapAreaBoundaries = MapHeaderDisplay.ShowAreaBoundaries,
            AreaDataDownloadMode = _mapPaneViewModel.AreaDataAcquisition.Mode,
            ShowQuickStartOnStartup = _showQuickStartOnStartup,
            ExternalContentBaseUrl = _externalContentBaseUrl,
            PaneLayoutPreset = _paneLayoutPreset,
            PaneRegion1View = _paneRegion1View,
            PaneRegion2View = _paneRegion2View,
            PaneRegion3View = _paneRegion3View
        };
    }

    private void UpdateShellSettingsState()
    {
        _shellViewModel.ApplySettingsState(
            _languageOverride,
            _themePreference,
            _mapDefaultZoomLevel,
            _mapTileSource);
    }
}
