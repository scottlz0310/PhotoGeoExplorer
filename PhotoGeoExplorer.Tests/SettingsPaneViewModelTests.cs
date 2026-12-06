using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.FileBrowser;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Settings;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.State;
using PhotoGeoExplorer.ViewModels;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class SettingsPaneViewModelTests : IDisposable
{
    private readonly WorkspaceState _workspaceState = new();
    private readonly MainViewModel _mainViewModel;
    private readonly FileBrowserPaneViewModel _fileBrowserPaneViewModel;
    private readonly InMemorySecretStore _secretStore = new();
    private readonly FakeMapboxConnectionTester _connectionTester = new();
    private readonly SettingsPaneAreaDataSectionViewModel _areaData = new(new FakeAreaDataStore(), _ => Task.FromResult<string?>(null));

    public SettingsPaneViewModelTests()
    {
        _mainViewModel = new MainViewModel(_workspaceState);
        _fileBrowserPaneViewModel = new FileBrowserPaneViewModel(
            new FileBrowserPaneService(),
            _workspaceState,
            folderWatcherService: NoOpFolderWatcherService.Shared);
    }

    [Fact]
    public async Task InitializeAsyncReflectsCurrentRuntimeState()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel)
        {
            ShowQuickStartOnStartup = true,
            PaneLayoutPreset = PaneLayoutPreset.LeftCenterRight,
            PaneRegion1View = PaneViewType.Preview,
            PaneRegion2View = PaneViewType.File,
            PaneRegion3View = PaneViewType.Map
        };

        _mainViewModel.ApplySettingsState(
            language: "ja-JP",
            theme: ThemePreference.Dark,
            mapZoomLevel: 16,
            mapTileSource: MapTileSourceType.EsriWorldImagery);
        _fileBrowserPaneViewModel.ShowImagesOnly = false;

        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        Assert.Equal("ja-JP", viewModel.Language);
        Assert.Equal(ThemePreference.Dark, viewModel.Theme);
        Assert.Equal(16, viewModel.MapDefaultZoomLevel);
        Assert.Equal(MapTileSourceType.EsriWorldImagery, viewModel.MapTileSource);
        Assert.False(viewModel.ShowImagesOnly);
        Assert.True(viewModel.ShowQuickStartOnStartup);
        Assert.Equal(0, viewModel.PaneLayout.PaneLayoutPresetIndex);
        Assert.Equal(1, viewModel.PaneLayout.PaneRegion1ViewIndex);
        Assert.Equal(0, viewModel.PaneLayout.PaneRegion2ViewIndex);
        Assert.Equal(2, viewModel.PaneLayout.PaneRegion3ViewIndex);
    }

    [Fact]
    public async Task InitializeAsyncWithSystemLanguageShowsSystemOptionValue()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        _mainViewModel.ApplySettingsState(
            language: null,
            theme: ThemePreference.System,
            mapZoomLevel: 14,
            mapTileSource: MapTileSourceType.OpenStreetMap);

        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        Assert.Equal("system", viewModel.Language);
    }

    [Theory]
    [InlineData(0, MapTileSourceType.OpenStreetMap)]
    [InlineData(1, MapTileSourceType.EsriWorldImagery)]
    [InlineData(2, MapTileSourceType.MapboxSatellite)]
    [InlineData(3, MapTileSourceType.OpenFreeMapVector)]
    [InlineData(99, MapTileSourceType.OpenFreeMapRoadNames)]
    internal async Task MapTileSourceIndexMapsToSourceType(int index, MapTileSourceType expected)
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);
        viewModel.MapTileSource = MapTileSourceType.EsriWorldImagery;

        viewModel.MapTileSourceIndex = index;

        Assert.Equal(expected, viewModel.MapTileSource);
        Assert.Equal(expected, coordinator.LastMapTileSource);
        Assert.Equal(expected, viewModel.MapTileChoices[viewModel.MapTileSourceIndex].Type);
    }

    [Fact]
    public async Task DisablingJapanMapSourcesHidesItsChoicesAndSelectsTheDefaultBackground()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        Assert.DoesNotContain(viewModel.MapTileChoices, choice => choice.Type == MapTileSourceType.GsiVector);
        viewModel.JapanMapSourcesEnabled = true;
        Assert.Contains(viewModel.MapTileChoices, choice => choice.Type == MapTileSourceType.GsiVector);
        viewModel.MapTileSource = MapTileSourceType.GsiVector;

        viewModel.JapanMapSourcesEnabled = false;

        Assert.Equal(AppSettings.DefaultMapTileSource, viewModel.MapTileSource);
        Assert.Equal(AppSettings.DefaultMapTileSource, coordinator.LastMapTileSource);
        Assert.Equal(AppSettings.DefaultMapTileSource, viewModel.MapTileChoices[viewModel.MapTileSourceIndex].Type);
        Assert.DoesNotContain(viewModel.MapTileChoices, choice => choice.Type == MapTileSourceType.GsiVector);
    }

    // 国内向けの項目は一覧の途中にあるので、出し入れしても、後ろの背景の選択と位置がずれないことを確かめる
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TogglingJapanMapSourcesKeepsABackgroundListedAfterThemSelected(bool initiallyEnabled)
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);
        viewModel.JapanMapSourcesEnabled = initiallyEnabled;
        viewModel.MapTileSource = MapTileSourceType.EsriWorldImageryRoads;
        var notified = new List<string?>();
        viewModel.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        viewModel.JapanMapSourcesEnabled = !initiallyEnabled;

        Assert.Equal(MapTileSourceType.EsriWorldImageryRoads, viewModel.MapTileSource);
        Assert.Equal(MapTileSourceType.EsriWorldImageryRoads, viewModel.MapTileChoices[viewModel.MapTileSourceIndex].Type);
        Assert.Contains(nameof(SettingsPaneViewModel.MapTileSourceIndex), notified);
        Assert.Equal(
            MapBackgroundCatalog.All
                .Where(item => MapBackgroundCatalog.IsListed(item, !initiallyEnabled))
                .Select(item => item.Type),
            viewModel.MapTileChoices.Select(choice => choice.Type));

        // 画面が位置で選んでも、その位置の背景になる
        viewModel.MapTileSourceIndex = viewModel.MapTileChoices.Count - 1;
        Assert.Equal(MapTileSourceType.OpenFreeMapRoadNames, viewModel.MapTileSource);
    }

    [Fact]
    public async Task MapboxTokenSaveAndRemoveToggleAvailabilityAndRefreshMap()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);
        Assert.False(viewModel.Mapbox.HasToken);

        viewModel.Mapbox.TokenInput = "pk.public-token";
        viewModel.Mapbox.SaveTokenCommand.Execute(null);

        Assert.True(viewModel.Mapbox.HasToken);
        Assert.Equal(1, coordinator.RefreshMapBackgroundCallCount);

        viewModel.Mapbox.RemoveTokenCommand.Execute(null);

        Assert.False(viewModel.Mapbox.HasToken);
        Assert.Equal(2, coordinator.RefreshMapBackgroundCallCount);
    }

    [Fact]
    public async Task InitializeReflectsStoredMapboxToken()
    {
        _secretStore.Set(SecretKeys.MapboxAccessToken, "pk.public-token");
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);

        await viewModel.InitializeAsync().ConfigureAwait(true);

        Assert.True(viewModel.Mapbox.HasToken);
        Assert.Equal(string.Empty, viewModel.Mapbox.TokenInput);
    }

    [Fact]
    public async Task SaveCommandPersistsCurrentState()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        viewModel.Language = "en-US";
        viewModel.Theme = ThemePreference.Light;
        viewModel.MapDefaultZoomLevel = 18;
        viewModel.MapTileSource = MapTileSourceType.EsriWorldImagery;
        viewModel.ShowImagesOnly = false;
        viewModel.ShowQuickStartOnStartup = true;
        viewModel.PaneLayout.PaneLayoutPresetIndex = 2;
        viewModel.PaneLayout.PaneRegion1ViewIndex = 2;
        viewModel.PaneLayout.PaneRegion2ViewIndex = 1;
        viewModel.PaneLayout.PaneRegion3ViewIndex = 0;

        Assert.True(viewModel.SaveCommand.CanExecute(null));

        var saveCallCountBefore = coordinator.SaveCallCount;
        viewModel.SaveCommand.Execute(null);
        await WaitForAsync(() => coordinator.SaveCallCount == saveCallCountBefore + 1).ConfigureAwait(true);

        Assert.Equal("en-US", coordinator.LastLanguageTag);
        Assert.Equal(ThemePreference.Light, coordinator.LastTheme);
        Assert.Equal(18, coordinator.LastMapZoomLevel);
        Assert.Equal(MapTileSourceType.EsriWorldImagery, coordinator.LastMapTileSource);
        Assert.True(coordinator.ShowQuickStartOnStartup);
        Assert.False(_fileBrowserPaneViewModel.ShowImagesOnly);
        Assert.Equal(PaneLayoutPreset.LeftSplitAndRight, coordinator.PaneLayoutPreset);
        Assert.Equal(PaneViewType.Map, coordinator.PaneRegion1View);
        Assert.Equal(PaneViewType.Preview, coordinator.PaneRegion2View);
        Assert.Equal(PaneViewType.File, coordinator.PaneRegion3View);
    }

    [Fact]
    public async Task PropertyChangesApplyImmediately()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        viewModel.ThemeIndex = 2;
        viewModel.MapDefaultZoomLevelValue = 17;
        viewModel.MapTileSourceIndex = 1;
        viewModel.ShowImagesOnly = false;
        viewModel.ShowQuickStartOnStartup = true;

        Assert.Equal(ThemePreference.Dark, coordinator.LastTheme);
        Assert.Equal(16, coordinator.LastMapZoomLevel);
        Assert.Equal(MapTileSourceType.EsriWorldImagery, coordinator.LastMapTileSource);
        Assert.False(_fileBrowserPaneViewModel.ShowImagesOnly);
        Assert.Equal(1, coordinator.ScheduleSaveCallCount);
    }

    [Fact]
    public async Task PaneRegionViewSelectionSwapsDuplicateAssignments()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        viewModel.PaneLayout.PaneRegion1ViewIndex = (int)PaneViewType.Map;

        Assert.Equal(PaneViewType.Map, (PaneViewType)viewModel.PaneLayout.PaneRegion1ViewIndex);
        Assert.Equal(PaneViewType.Preview, (PaneViewType)viewModel.PaneLayout.PaneRegion2ViewIndex);
        Assert.Equal(PaneViewType.File, (PaneViewType)viewModel.PaneLayout.PaneRegion3ViewIndex);
        Assert.Equal(PaneViewType.Map, coordinator.PaneRegion1View);
        Assert.Equal(PaneViewType.Preview, coordinator.PaneRegion2View);
        Assert.Equal(PaneViewType.File, coordinator.PaneRegion3View);
    }

    [Fact]
    public async Task PaneLayoutPresetIndexMapsKnownAndDefaultValues()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        viewModel.PaneLayout.PaneLayoutPresetIndex = 0;
        Assert.Equal(PaneLayoutPreset.LeftCenterRight, viewModel.PaneLayout.SelectedPaneLayoutPreset);

        viewModel.PaneLayout.PaneLayoutPresetIndex = 1;
        Assert.Equal(PaneLayoutPreset.LeftAndRightSplit, viewModel.PaneLayout.SelectedPaneLayoutPreset);
    }

    [Fact]
    public async Task RegionLabelsFollowSelectedLayoutPreset()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        Assert.Equal(LocalizationService.GetString("SettingsPaneLayoutRegionLeft"), viewModel.PaneLayout.Region1Label);
        Assert.Equal(LocalizationService.GetString("SettingsPaneLayoutRegionTopRight"), viewModel.PaneLayout.Region2Label);
        Assert.Equal(LocalizationService.GetString("SettingsPaneLayoutRegionBottomRight"), viewModel.PaneLayout.Region3Label);

        viewModel.PaneLayout.PaneLayoutPresetIndex = 0;
        Assert.Equal(LocalizationService.GetString("SettingsPaneLayoutRegionLeft"), viewModel.PaneLayout.Region1Label);
        Assert.Equal(LocalizationService.GetString("SettingsPaneLayoutRegionCenter"), viewModel.PaneLayout.Region2Label);
        Assert.Equal(LocalizationService.GetString("SettingsPaneLayoutRegionRight"), viewModel.PaneLayout.Region3Label);

        viewModel.PaneLayout.PaneLayoutPresetIndex = 2;
        Assert.Equal(LocalizationService.GetString("SettingsPaneLayoutRegionTopLeft"), viewModel.PaneLayout.Region1Label);
        Assert.Equal(LocalizationService.GetString("SettingsPaneLayoutRegionBottomLeft"), viewModel.PaneLayout.Region2Label);
        Assert.Equal(LocalizationService.GetString("SettingsPaneLayoutRegionRight"), viewModel.PaneLayout.Region3Label);
    }

    [Fact]
    public async Task PaneRegion2SelectionSwapsWithRegion1WhenDuplicate()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        viewModel.PaneLayout.PaneRegion2ViewIndex = (int)PaneViewType.File;

        Assert.Equal(PaneViewType.Preview, (PaneViewType)viewModel.PaneLayout.PaneRegion1ViewIndex);
        Assert.Equal(PaneViewType.File, (PaneViewType)viewModel.PaneLayout.PaneRegion2ViewIndex);
        Assert.Equal(PaneViewType.Map, (PaneViewType)viewModel.PaneLayout.PaneRegion3ViewIndex);
    }

    [Fact]
    public async Task PaneRegion2SelectionSwapsWithRegion3WhenDuplicate()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        viewModel.PaneLayout.PaneRegion2ViewIndex = (int)PaneViewType.Map;

        Assert.Equal(PaneViewType.File, (PaneViewType)viewModel.PaneLayout.PaneRegion1ViewIndex);
        Assert.Equal(PaneViewType.Map, (PaneViewType)viewModel.PaneLayout.PaneRegion2ViewIndex);
        Assert.Equal(PaneViewType.Preview, (PaneViewType)viewModel.PaneLayout.PaneRegion3ViewIndex);
    }

    [Fact]
    public async Task PaneRegion3SelectionSwapsWithRegion1OrRegion2WhenDuplicate()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        viewModel.PaneLayout.PaneRegion3ViewIndex = (int)PaneViewType.Preview;
        Assert.Equal(PaneViewType.File, (PaneViewType)viewModel.PaneLayout.PaneRegion1ViewIndex);
        Assert.Equal(PaneViewType.Map, (PaneViewType)viewModel.PaneLayout.PaneRegion2ViewIndex);
        Assert.Equal(PaneViewType.Preview, (PaneViewType)viewModel.PaneLayout.PaneRegion3ViewIndex);

        viewModel.PaneLayout.PaneRegion3ViewIndex = (int)PaneViewType.File;
        Assert.Equal(PaneViewType.Preview, (PaneViewType)viewModel.PaneLayout.PaneRegion1ViewIndex);
        Assert.Equal(PaneViewType.Map, (PaneViewType)viewModel.PaneLayout.PaneRegion2ViewIndex);
        Assert.Equal(PaneViewType.File, (PaneViewType)viewModel.PaneLayout.PaneRegion3ViewIndex);
    }

    [Fact]
    public async Task PaneRegionSelectionAcceptsUnexpectedEnumWithoutSwapping()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        viewModel.PaneLayout.PaneRegion2View = (PaneViewType)99;

        Assert.Equal(PaneViewType.File, (PaneViewType)viewModel.PaneLayout.PaneRegion1ViewIndex);
        Assert.Equal(PaneViewType.Map, (PaneViewType)viewModel.PaneLayout.PaneRegion3ViewIndex);
        Assert.Equal((PaneViewType)99, coordinator.PaneRegion2View);
    }

    [Fact]
    public async Task MapDefaultZoomLevelValueIgnoresNaNAndInfinity()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        viewModel.MapDefaultZoomLevel = 14;

        viewModel.MapDefaultZoomLevelValue = double.NaN;
        Assert.Equal(14, viewModel.MapDefaultZoomLevel);

        viewModel.MapDefaultZoomLevelValue = double.PositiveInfinity;
        Assert.Equal(14, viewModel.MapDefaultZoomLevel);

        viewModel.MapDefaultZoomLevelValue = double.NegativeInfinity;
        Assert.Equal(14, viewModel.MapDefaultZoomLevel);
    }

    [Fact]
    public async Task SaveIfDirtyAsyncPersistsCurrentState()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        viewModel.ThemeIndex = 2;
        viewModel.MapDefaultZoomLevelValue = 17;
        viewModel.MapTileSourceIndex = 1;

        await viewModel.SaveIfDirtyAsync().ConfigureAwait(true);

        Assert.Equal(ThemePreference.Dark, coordinator.LastTheme);
        Assert.Equal(16, coordinator.LastMapZoomLevel);
        Assert.Equal(MapTileSourceType.EsriWorldImagery, coordinator.LastMapTileSource);
        Assert.Equal(1, coordinator.SaveCallCount);
    }

    [Fact]
    public async Task SaveIfDirtyAsyncSkipsWhenNoChanges()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        await viewModel.SaveIfDirtyAsync().ConfigureAwait(true);

        Assert.Equal(0, coordinator.SaveCallCount);
    }

    [Fact]
    public async Task ResetCommandAppliesDefaultsImmediately()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel);
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        viewModel.Theme = ThemePreference.Dark;
        viewModel.MapDefaultZoomLevel = 16;
        viewModel.MapHeader.ShowCoordinates = false;
        viewModel.MapHeader.ShowZoom = false;
        viewModel.MapHeader.IncludePrefecture = true;

        viewModel.ResetCommand.Execute(null);
        await WaitForAsync(() => coordinator.SaveCallCount == 1).ConfigureAwait(true);

        Assert.Equal("system", viewModel.Language);
        Assert.Equal(ThemePreference.System, viewModel.Theme);
        Assert.Equal(14, viewModel.MapDefaultZoomLevel);
        Assert.Equal(AppSettings.DefaultMapTileSource, viewModel.MapTileSource);
        Assert.True(viewModel.ShowImagesOnly);
        Assert.False(viewModel.ShowQuickStartOnStartup);
        Assert.Equal((int)AppSettings.DefaultPaneLayoutPreset, viewModel.PaneLayout.PaneLayoutPresetIndex);
        Assert.Equal((int)AppSettings.DefaultPaneRegion1View, viewModel.PaneLayout.PaneRegion1ViewIndex);
        Assert.Equal((int)AppSettings.DefaultPaneRegion2View, viewModel.PaneLayout.PaneRegion2ViewIndex);
        Assert.Equal((int)AppSettings.DefaultPaneRegion3View, viewModel.PaneLayout.PaneRegion3ViewIndex);
        Assert.Same(coordinator.MapHeaderDisplay, viewModel.MapHeader);
        Assert.True(viewModel.MapHeader.ShowAddress);
        Assert.True(viewModel.MapHeader.ShowRoadName);
        Assert.True(viewModel.MapHeader.ShowCoordinates);
        Assert.True(viewModel.MapHeader.ShowZoom);
        Assert.False(viewModel.MapHeader.IncludePrefecture);
    }

    [Fact]
    public async Task ImportCommandRefreshesStateFromCoordinator()
    {
        using var coordinator = new FakeSettingsCoordinator(_mainViewModel)
        {
            ShowQuickStartOnStartup = false
        };
        var viewModel = new SettingsPaneViewModel(coordinator, _fileBrowserPaneViewModel, _mainViewModel, _secretStore, _connectionTester, _areaData);
        await viewModel.InitializeAsync().ConfigureAwait(true);

        viewModel.Theme = ThemePreference.Dark;

        coordinator.OnImport = () =>
        {
            _mainViewModel.ApplySettingsState(
                language: "en-US",
                theme: ThemePreference.Light,
                mapZoomLevel: 12,
                mapTileSource: MapTileSourceType.EsriWorldImagery);
            _fileBrowserPaneViewModel.ShowImagesOnly = false;
            coordinator.ShowQuickStartOnStartup = true;
            return Task.CompletedTask;
        };

        viewModel.ImportCommand.Execute(null);
        await WaitForAsync(() => coordinator.ImportCallCount == 1).ConfigureAwait(true);

        Assert.Equal("en-US", viewModel.Language);
        Assert.Equal(ThemePreference.Light, viewModel.Theme);
        Assert.Equal(12, viewModel.MapDefaultZoomLevel);
        Assert.Equal(MapTileSourceType.EsriWorldImagery, viewModel.MapTileSource);
        Assert.False(viewModel.ShowImagesOnly);
        Assert.True(viewModel.ShowQuickStartOnStartup);
    }

    public void Dispose()
    {
        _fileBrowserPaneViewModel.Dispose();
    }

    private static async Task WaitForAsync(Func<bool> condition, int timeoutMs = 2000)
    {
        var elapsed = 0;
        while (!condition() && elapsed < timeoutMs)
        {
            await Task.Delay(20).ConfigureAwait(true);
            elapsed += 20;
        }

        Assert.True(condition());
    }

    private sealed class FakeSettingsCoordinator : ISettingsCoordinator
    {
        private readonly MainViewModel _mainViewModel;

        public FakeSettingsCoordinator(MainViewModel mainViewModel)
        {
            _mainViewModel = mainViewModel;
            LastTheme = ThemePreference.System;
            LastMapZoomLevel = 14;
            LastMapTileSource = MapTileSourceType.OpenStreetMap;
            PaneLayoutPreset = AppSettings.DefaultPaneLayoutPreset;
            PaneRegion1View = AppSettings.DefaultPaneRegion1View;
            PaneRegion2View = AppSettings.DefaultPaneRegion2View;
            PaneRegion3View = AppSettings.DefaultPaneRegion3View;
        }

        public bool SettingsFileExistsAtStartup => false;

        public string? LanguageOverride => LastLanguageTag;

        public string? ExternalContentBaseUrl => null;

        public bool ShowQuickStartOnStartup { get; set; }

        public PaneLayoutPreset PaneLayoutPreset { get; set; }

        public PaneViewType PaneRegion1View { get; set; }

        public PaneViewType PaneRegion2View { get; set; }

        public PaneViewType PaneRegion3View { get; set; }

        public event EventHandler<PaneLayoutChangedEventArgs>? PaneLayoutChanged;

        public int SaveCallCount { get; private set; }

        public int ImportCallCount { get; private set; }
        public int ScheduleSaveCallCount { get; private set; }

        public string? LastLanguageTag { get; private set; }

        public ThemePreference LastTheme { get; private set; }

        public int LastMapZoomLevel { get; private set; }

        public MapTileSourceType LastMapTileSource { get; private set; }

        public Func<Task>? OnImport { get; set; }

        public Task LoadAsync()
        {
            return Task.CompletedTask;
        }

        public void ScheduleSave()
        {
            ScheduleSaveCallCount++;
        }

        public Task SaveAsync()
        {
            SaveCallCount++;
            return Task.CompletedTask;
        }

        public Task ChangeLanguageAsync(string? languageTag, bool showRestartPrompt)
        {
            var changed = !string.Equals(LastLanguageTag, languageTag, StringComparison.OrdinalIgnoreCase);
            LastLanguageTag = languageTag;
            _mainViewModel.ApplySettingsState(LastLanguageTag, LastTheme, LastMapZoomLevel, LastMapTileSource);
            if (showRestartPrompt && changed)
            {
                SaveCallCount++;
            }

            return Task.CompletedTask;
        }

        public void ChangeTheme(ThemePreference preference)
        {
            LastTheme = preference;
            _mainViewModel.ApplySettingsState(LastLanguageTag, LastTheme, LastMapZoomLevel, LastMapTileSource);
        }

        public void ChangeMapZoomLevel(int level)
        {
            LastMapZoomLevel = level;
            _mainViewModel.ApplySettingsState(LastLanguageTag, LastTheme, LastMapZoomLevel, LastMapTileSource);
        }

        public bool JapanMapSourcesEnabled { get; set; }

        public void ResetJapanMapSources() => JapanMapSourcesEnabled = false;

        public void ChangeMapTileSource(MapTileSourceType sourceType)
        {
            LastMapTileSource = sourceType;
            _mainViewModel.ApplySettingsState(LastLanguageTag, LastTheme, LastMapZoomLevel, LastMapTileSource);
        }

        public MapHeaderDisplaySettings MapHeaderDisplay { get; } = new();

        public void RefreshMapBackground()
        {
            RefreshMapBackgroundCallCount++;
        }

        public int RefreshMapBackgroundCallCount { get; private set; }

        public void ChangePaneLayout(PaneLayoutPreset preset, PaneViewType region1View, PaneViewType region2View, PaneViewType region3View)
        {
            PaneLayoutPreset = preset;
            PaneRegion1View = region1View;
            PaneRegion2View = region2View;
            PaneRegion3View = region3View;
            PaneLayoutChanged?.Invoke(this, new PaneLayoutChangedEventArgs(preset, region1View, region2View, region3View));
        }

        public Task ExportSettingsAsync()
        {
            return Task.CompletedTask;
        }

        public async Task ImportSettingsAsync()
        {
            ImportCallCount++;
            if (OnImport is not null)
            {
                await OnImport().ConfigureAwait(true);
            }
        }

        public void Dispose()
        {
        }
    }
}
