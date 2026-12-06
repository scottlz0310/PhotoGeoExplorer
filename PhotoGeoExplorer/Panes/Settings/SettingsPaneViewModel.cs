using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.FileBrowser;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.State;
using PhotoGeoExplorer.ViewModels;

namespace PhotoGeoExplorer.Panes.Settings;

/// <summary>
/// 設定PaneのViewModel。
/// 実行中アプリの設定状態を編集し、SettingsCoordinatorに反映します。
/// </summary>
internal sealed class SettingsPaneViewModel : PaneViewModelBase
{
    private readonly ISettingsCoordinator _settingsCoordinator;
    private readonly FileBrowserPaneViewModel _fileBrowserPaneViewModel;
    private readonly MainViewModel _shellViewModel;
    private readonly MapTileChoice[] _mapTileChoices;
    private const string SystemLanguageOptionValue = "system";

    private string? _language;
    private ThemePreference _theme = ThemePreference.System;
    private int _mapDefaultZoomLevel = MapZoomLevelCatalog.Default;
    private MapTileSourceType _mapTileSource = AppSettings.DefaultMapTileSource;
    private bool _japanMapSourcesEnabled;
    private bool _showImagesOnly = true;
    private bool _showQuickStartOnStartup;
    private string? _lastFolderPath;
    private bool _suppressDirtyTracking;
    private bool _updatingMapTileChoices;
    private bool _hasPendingChanges;
    private int _languageChangeVersion;

    internal SettingsPaneViewModel(
        ISettingsCoordinator settingsCoordinator,
        FileBrowserPaneViewModel fileBrowserPaneViewModel,
        MainViewModel shellViewModel,
        ISecretStore secretStore,
        IMapboxConnectionTester mapboxConnectionTester,
        SettingsPaneAreaDataSectionViewModel areaData)
    {
        _settingsCoordinator = settingsCoordinator ?? throw new ArgumentNullException(nameof(settingsCoordinator));
        _fileBrowserPaneViewModel = fileBrowserPaneViewModel ?? throw new ArgumentNullException(nameof(fileBrowserPaneViewModel));
        _shellViewModel = shellViewModel ?? throw new ArgumentNullException(nameof(shellViewModel));
        Title = LocalizationService.GetString("MenuSettings.Title");
        PaneLayout = new SettingsPaneLayoutSectionViewModel(
            _settingsCoordinator,
            notifyChanged: () => _hasPendingChanges = true);
        Mapbox = new SettingsPaneMapboxSectionViewModel(
            secretStore,
            mapboxConnectionTester,
            tokenChanged: _settingsCoordinator.RefreshMapBackground);
        _mapTileChoices = MapBackgroundCatalog.All.Select(descriptor => new MapTileChoice(descriptor)).ToArray();
        Mapbox.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Mapbox.HasToken))
            {
                UpdateMapboxAvailability();
            }
        };
        UpdateMapboxAvailability();
        UpdateMapTileChoices();
        AreaData = areaData ?? throw new ArgumentNullException(nameof(areaData));

        SaveCommand = new RelayCommand(() => SaveAsync());
        ResetCommand = new RelayCommand(() => ResetAsync());
        ExportCommand = new RelayCommand(() => ExportAsync());
        ImportCommand = new RelayCommand(() => ImportAsync());
    }

    public string? Language
    {
        get => _language;
        set
        {
            if (SetProperty(ref _language, value))
            {
                ApplyLanguageChange();
            }
        }
    }

    public ThemePreference Theme
    {
        get => _theme;
        set
        {
            if (SetProperty(ref _theme, value))
            {
                ApplyThemeChange();
                OnPropertyChanged(nameof(ThemeIndex));
            }
        }
    }

    public int ThemeIndex
    {
        get => _theme switch
        {
            ThemePreference.Light => 1,
            ThemePreference.Dark => 2,
            _ => 0
        };
        set
        {
            var normalizedTheme = value switch
            {
                1 => ThemePreference.Light,
                2 => ThemePreference.Dark,
                _ => ThemePreference.System
            };

            Theme = normalizedTheme;
        }
    }

    public int MapDefaultZoomLevel
    {
        get => _mapDefaultZoomLevel;
        set
        {
            var normalizedLevel = SettingsNormalization.SnapMapZoomLevelToNearest(value);
            if (SetProperty(ref _mapDefaultZoomLevel, normalizedLevel))
            {
                ApplyMapZoomLevelChange();
                OnPropertyChanged(nameof(MapDefaultZoomLevelValue));
            }
        }
    }

    public double MapDefaultZoomLevelValue
    {
        get => MapDefaultZoomLevel;
        set
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return;
            }

            MapDefaultZoomLevel = (int)Math.Round(value);
        }
    }

    public MapTileSourceType MapTileSource
    {
        get => _mapTileSource;
        set
        {
            if (SetProperty(ref _mapTileSource, value))
            {
                ApplyMapTileSourceChange();
                OnPropertyChanged(nameof(MapTileSourceIndex));
            }
        }
    }

    public int MapTileSourceIndex
    {
        get => MapTileChoices.ToList().FindIndex(choice => choice.Type == _mapTileSource);
        set
        {
            if (!_updatingMapTileChoices)
            {
                MapTileSource = value >= 0 && value < MapTileChoices.Count
                    ? MapTileChoices[value].Type
                    : MapBackgroundCatalog.Default.Type;
            }
        }
    }

    public ObservableCollection<MapTileChoice> MapTileChoices { get; } = [];

    public bool JapanMapSourcesEnabled
    {
        get => _japanMapSourcesEnabled;
        set
        {
            if (!SetProperty(ref _japanMapSourcesEnabled, value))
            {
                return;
            }

            if (!_suppressDirtyTracking)
            {
                _settingsCoordinator.JapanMapSourcesEnabled = value;
                MapTileSource = MapBackgroundCatalog.ResolveSource(MapTileSource, value);
                _hasPendingChanges = true;
            }

            UpdateMapTileChoices();
        }
    }

    private void UpdateMapTileChoices()
    {
        _updatingMapTileChoices = true;
        try
        {
            // 残る項目はそのままにして、差分だけを出し入れすると、選択中のボタンを失わない。
            var listed = _mapTileChoices.Where(choice => choice.IsListed(JapanMapSourcesEnabled)).ToArray();
            for (var index = MapTileChoices.Count - 1; index >= 0; index--)
            {
                if (!listed.Contains(MapTileChoices[index]))
                {
                    MapTileChoices.RemoveAt(index);
                }
            }

            for (var index = 0; index < listed.Length; index++)
            {
                if (index >= MapTileChoices.Count || MapTileChoices[index] != listed[index])
                {
                    MapTileChoices.Insert(index, listed[index]);
                }
            }
        }
        finally
        {
            _updatingMapTileChoices = false;
        }

        // 途中の項目を出し入れすると、選択中の項目の位置が変わる
        OnPropertyChanged(nameof(MapTileSourceIndex));
    }

    private void UpdateMapboxAvailability()
    {
        foreach (var choice in _mapTileChoices)
        {
            choice.UpdateAvailability(Mapbox.HasToken);
        }
    }

    internal sealed class MapTileChoice(MapBackgroundDescriptor descriptor) : BindableBase
    {
        private bool _isEnabled;

        public MapTileSourceType Type => descriptor.Type;
        public string DisplayName => descriptor.DisplayName;
        internal bool IsListed(bool japanMapSourcesEnabled)
            => MapBackgroundCatalog.IsListed(descriptor, japanMapSourcesEnabled);

        public bool IsEnabled
        {
            get => _isEnabled;
            private set => SetProperty(ref _isEnabled, value);
        }

        internal void UpdateAvailability(bool hasMapboxToken)
            => IsEnabled = MapBackgroundCatalog.IsUsable(descriptor, hasMapboxToken);
    }

    public SettingsPaneLayoutSectionViewModel PaneLayout { get; }

    public SettingsPaneMapboxSectionViewModel Mapbox { get; }

    public SettingsPaneAreaDataSectionViewModel AreaData { get; }

    public MapHeaderDisplaySettings MapHeader => _settingsCoordinator.MapHeaderDisplay;

    public bool ShowImagesOnly
    {
        get => _showImagesOnly;
        set
        {
            if (SetProperty(ref _showImagesOnly, value))
            {
                ApplyShowImagesOnlyChange();
            }
        }
    }

    public bool ShowQuickStartOnStartup
    {
        get => _showQuickStartOnStartup;
        set
        {
            if (SetProperty(ref _showQuickStartOnStartup, value))
            {
                ApplyShowQuickStartOnStartupChange();
            }
        }
    }

    public string? LastFolderPath
    {
        get => _lastFolderPath;
        private set => SetProperty(ref _lastFolderPath, value);
    }

    public ICommand SaveCommand { get; }

    public ICommand ResetCommand { get; }

    public ICommand ExportCommand { get; }

    public ICommand ImportCommand { get; }

    internal Task SaveIfDirtyAsync()
    {
        return _hasPendingChanges ? SaveAsync() : Task.CompletedTask;
    }

    protected override async Task OnInitializeAsync()
    {
        RefreshFromCurrentState();
        _hasPendingChanges = false;
        await AreaData.RefreshAsync().ConfigureAwait(true);
    }

    private async Task SaveAsync()
    {
        _languageChangeVersion++;

        try
        {
            var normalizedLanguage = SettingsNormalization.NormalizeLanguageSetting(Language);
            _settingsCoordinator.ChangeTheme(Theme);
            _settingsCoordinator.ChangeMapZoomLevel(MapDefaultZoomLevel);
            _settingsCoordinator.ChangeMapTileSource(MapTileSource);
            _settingsCoordinator.ShowQuickStartOnStartup = ShowQuickStartOnStartup;
            PaneLayout.ApplyToCoordinator();

            if (_fileBrowserPaneViewModel.ShowImagesOnly != ShowImagesOnly)
            {
                _fileBrowserPaneViewModel.ShowImagesOnly = ShowImagesOnly;
            }

            var languageChanged = !string.Equals(
                _settingsCoordinator.LanguageOverride,
                normalizedLanguage,
                StringComparison.OrdinalIgnoreCase);
            await _settingsCoordinator.ChangeLanguageAsync(normalizedLanguage, showRestartPrompt: true).ConfigureAwait(true);
            if (!languageChanged)
            {
                await _settingsCoordinator.SaveAsync().ConfigureAwait(true);
            }

            RefreshFromCurrentState();
            _hasPendingChanges = false;
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ArgumentException)
        {
            AppLog.Error("Failed to save settings from SettingsPaneViewModel.", ex);
        }
    }

    private async Task ResetAsync()
    {
        _suppressDirtyTracking = true;
        try
        {
            Language = SystemLanguageOptionValue;
            Theme = ThemePreference.System;
            MapDefaultZoomLevel = MapZoomLevelCatalog.Default;
            _settingsCoordinator.ResetJapanMapSources();
            JapanMapSourcesEnabled = _settingsCoordinator.JapanMapSourcesEnabled;
            MapTileSource = AppSettings.DefaultMapTileSource;
            MapHeader.ResetToDefaults();
            ShowImagesOnly = true;
            ShowQuickStartOnStartup = false;
            PaneLayout.ResetToDefaults();
            LastFolderPath = _fileBrowserPaneViewModel.CurrentFolderPath;
        }
        finally
        {
            _suppressDirtyTracking = false;
        }

        await SaveAsync().ConfigureAwait(true);
    }

    private async Task ExportAsync()
    {
        try
        {
            await _settingsCoordinator.ExportSettingsAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ArgumentException)
        {
            AppLog.Error("Failed to export settings from SettingsPaneViewModel.", ex);
        }
    }

    private async Task ImportAsync()
    {
        try
        {
            await _settingsCoordinator.ImportSettingsAsync().ConfigureAwait(true);
            RefreshFromCurrentState();
            _hasPendingChanges = false;
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ArgumentException)
        {
            AppLog.Error("Failed to import settings from SettingsPaneViewModel.", ex);
        }
    }

    private void RefreshFromCurrentState()
    {
        _suppressDirtyTracking = true;
        try
        {
            Language = _shellViewModel.CurrentLanguage ?? SystemLanguageOptionValue;
            Theme = _shellViewModel.CurrentTheme;
            MapDefaultZoomLevel = _shellViewModel.CurrentMapZoomLevel;
            JapanMapSourcesEnabled = _settingsCoordinator.JapanMapSourcesEnabled;
            MapTileSource = _shellViewModel.CurrentMapTileSource;
            ShowImagesOnly = _fileBrowserPaneViewModel.ShowImagesOnly;
            ShowQuickStartOnStartup = _settingsCoordinator.ShowQuickStartOnStartup;
            PaneLayout.RefreshFromCoordinator();
            Mapbox.Refresh();
            LastFolderPath = _fileBrowserPaneViewModel.CurrentFolderPath;
        }
        finally
        {
            _suppressDirtyTracking = false;
        }
    }

    private void ApplyThemeChange()
    {
        if (_suppressDirtyTracking)
        {
            return;
        }

        _settingsCoordinator.ChangeTheme(Theme);
        _hasPendingChanges = true;
    }

    private void ApplyMapZoomLevelChange()
    {
        if (_suppressDirtyTracking)
        {
            return;
        }

        _settingsCoordinator.ChangeMapZoomLevel(MapDefaultZoomLevel);
        _hasPendingChanges = true;
    }

    private void ApplyMapTileSourceChange()
    {
        if (_suppressDirtyTracking)
        {
            return;
        }

        _settingsCoordinator.ChangeMapTileSource(MapTileSource);
        _hasPendingChanges = true;
    }

    private void ApplyShowImagesOnlyChange()
    {
        if (_suppressDirtyTracking)
        {
            return;
        }

        if (_fileBrowserPaneViewModel.ShowImagesOnly != ShowImagesOnly)
        {
            _fileBrowserPaneViewModel.ShowImagesOnly = ShowImagesOnly;
        }

        _hasPendingChanges = true;
    }

    private void ApplyShowQuickStartOnStartupChange()
    {
        if (_suppressDirtyTracking)
        {
            return;
        }

        _settingsCoordinator.ShowQuickStartOnStartup = ShowQuickStartOnStartup;
        _settingsCoordinator.ScheduleSave();
        _hasPendingChanges = true;
    }

    private void ApplyLanguageChange()
    {
        if (_suppressDirtyTracking)
        {
            return;
        }

        _hasPendingChanges = true;
        _languageChangeVersion++;
        _ = ApplyLanguageChangeAsync(Language, _languageChangeVersion);
    }

    private async Task ApplyLanguageChangeAsync(string? language, int changeVersion)
    {
        try
        {
            if (changeVersion != _languageChangeVersion)
            {
                return;
            }

            var normalizedLanguage = SettingsNormalization.NormalizeLanguageSetting(language);
            await _settingsCoordinator.ChangeLanguageAsync(normalizedLanguage, showRestartPrompt: false).ConfigureAwait(true);

            if (changeVersion != _languageChangeVersion)
            {
                return;
            }
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ArgumentException)
        {
            AppLog.Error("Failed to apply language setting from SettingsPaneViewModel.", ex);
        }
    }

}
