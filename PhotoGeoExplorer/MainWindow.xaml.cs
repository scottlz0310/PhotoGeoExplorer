using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using PhotoGeoExplorer.Panes.Export;
using PhotoGeoExplorer.Panes.FileBrowser;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Places;
using PhotoGeoExplorer.Panes.Preview;
using PhotoGeoExplorer.Panes.Settings;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.AreaNames;
using PhotoGeoExplorer.Services.AreaTree;
using PhotoGeoExplorer.Services.E2E;
using PhotoGeoExplorer.Services.Export;
using PhotoGeoExplorer.Services.RoadNames;
using PhotoGeoExplorer.State;
using PhotoGeoExplorer.ViewModels;
using Windows.System;
using WinRT.Interop;

namespace PhotoGeoExplorer;

[SuppressMessage("Design", "CA1515:Consider making public types internal")]
[ExcludeFromCodeCoverage]
public sealed partial class MainWindow : Window, IDisposable
{
    private readonly MainViewModel _viewModel;
    private readonly SettingsCoordinator _settingsCoordinator;
    private readonly StartupCoordinator _startupCoordinator;
    private readonly FileBrowserPaneViewModel _fileBrowserPaneViewModel;
    private readonly PreviewPaneViewModel _previewPaneViewModel;
    private readonly MapPaneViewModel _mapPaneViewModel;
    private readonly PlacesPaneViewModel _placesPaneViewModel;
    private readonly GeoExportViewModel _geoExportViewModel;
    private readonly PasswordVaultSecretStore _secretStore = new();
    private readonly AreaDataStore _areaDataStore = new(AreaDataStore.DefaultRootDirectory);
    private readonly AreaNameResolver _areaNameResolver;
    private readonly OpenFreeMapRoadNameSuggester _roadNameSuggester;
    private readonly JsonRoadNameConfirmationStore _roadNameConfirmationStore = new();
    private readonly AreaDataArchivePicker _areaDataArchivePicker;
    private readonly System.Net.Http.HttpClient _areaDataHttpClient = new();
    private Services.ICrashReportService? _crashReportService;
    // 論理サイズ（DIP）。表示倍率を掛けた物理サイズは WindowSizing が決める
    private const int InitialWindowWidthDip = 1200;
    private const int InitialWindowHeightDip = 800;

    private bool _mapInitialized;
    private bool _disposed;
    private bool _windowSized;
    private readonly WindowPlacementStore _windowPlacementStore = new();
    private bool _windowIconSet;
    private readonly HelpService _helpService;
    private readonly MainWindowLayoutCoordinator _layoutCoordinator;
    private readonly CrashReportDialogService _crashReportDialogService;
    private readonly UpdateCheckDialogService _updateCheckDialogService;
    private E2EMapStartupApplier? _e2eMapStartupApplier;
    private E2EMapControlServer? _e2eMapControlServer;
    internal FileBrowserPaneViewModel FileBrowserPaneViewModel => _fileBrowserPaneViewModel;
    internal GeoExportViewModel GeoExportViewModel => _geoExportViewModel;

    internal void SetCrashReportService(Services.ICrashReportService crashReportService)
    {
        _crashReportService = crashReportService ?? throw new ArgumentNullException(nameof(crashReportService));
    }

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        var dialogService = new DialogService(RootGrid, this);
        _areaDataArchivePicker = new AreaDataArchivePicker(dialogService);
        var prefectureLocator = PrefectureLocator.CreateFromEmbeddedData();
        var areaDatasets = new AreaDatasetCache(_areaDataStore);
        _areaNameResolver = new AreaNameResolver(prefectureLocator, areaDatasets);
        // 表示言語の上書きは、このウィンドウを作る前に適用されている。言語の変更は、再起動後に反映する
        _roadNameSuggester = new OpenFreeMapRoadNameSuggester(
            OpenFreeMapRoadNameSuggester.DefaultCacheDirectory,
            UserAgentProvider.UserAgent,
            VectorTileRendererFactory.ResolveRoadNameLanguage(LocalizationService.GetString("MapLabelLanguage")));
        var exifEditorService = new ExifEditorService(
            dialogService,
            new ExifMetadataService(),
            MapPaneControl.ExifLocationPicker,
            (message, severity) => _viewModel.ShowNotificationMessage(message, severity));
        // MainWindow のコンストラクタは UI スレッドで実行されるため、
        // ここで生成した UiDispatcher が UI スレッドの DispatcherQueue を捕捉する
        _fileBrowserPaneViewModel = new FileBrowserPaneViewModel(
            new FileBrowserPaneService(),
            _viewModel.WorkspaceState,
            exifEditorService,
            dialogService,
            uiDispatcher: new UiDispatcher());
        _startupCoordinator = new StartupCoordinator(_fileBrowserPaneViewModel);
        _previewPaneViewModel = new PreviewPaneViewModel(
            new PreviewPaneService(),
            _viewModel.WorkspaceState,
            new UiDispatcher());
        var mapImageService = new MapImageService();
        _areaDataHttpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgentProvider.UserAgent);
        var areaDataDownloadDisabled = E2EOptions.IsAreaDataDownloadDisabled();
        if (areaDataDownloadDisabled)
        {
            AppLog.Info("Area data download is disabled by the E2E option.");
        }

        var areaDataAcquisition = areaDataDownloadDisabled
            ? new AreaDataAcquisitionViewModel()
            : new AreaDataAcquisitionViewModel(
                new AreaDataNeedDetector(prefectureLocator, _areaDataStore),
                new AreaDataDownloadService(_areaDataHttpClient, _areaDataStore),
                (prefectureNames, cancellationToken) => MapPaneControl.AskAreaDataConsentAsync(prefectureNames, cancellationToken),
                (message, severity) => _viewModel.ShowNotificationMessage(message, severity),
                createProgress: null);
        _mapPaneViewModel = new MapPaneViewModel(
            new MapPaneService(),
            _viewModel.WorkspaceState,
            mapImageService,
            secretStore: _secretStore,
            areaNameResolver: _areaNameResolver,
            roadNameSuggester: _roadNameSuggester,
            roadNameConfirmationStore: _roadNameConfirmationStore,
            areaDataAcquisition: areaDataAcquisition,
            uiDispatcher: new UiDispatcher(),
            areaBoundaryProvider: new AreaBoundaryProvider(prefectureLocator, areaDatasets));
        // 書き出しは、設定の道路名表示（地図ヘッダーと共通）がオンのときだけ、未確定の写真の道路名の候補を通信して求める
        var headerSettings = _mapPaneViewModel.LocationInfo.DisplaySettings;
        _geoExportViewModel = new GeoExportViewModel(
            _viewModel.WorkspaceState,
            new PhotoGeoRecordLoader(new ExifMetadataService().GetMetadataAsync, _areaNameResolver),
            new GeoExportService(),
            new GeoExportUi(dialogService, new FileBrowserDialogs(RootGrid, () => this), (message, severity) => _viewModel.ShowNotificationMessage(message, severity)),
            new PhotoRoadNameResolver(_roadNameConfirmationStore, _roadNameSuggester),
            () => headerSettings.ShowRoadName);

        _placesPaneViewModel = new PlacesPaneViewModel(
            _viewModel.WorkspaceState,
            new PhotoAreaClassifier(new PhotoCoordinateReader(new ExifMetadataService()).ReadAsync, _areaNameResolver, progressBatchSize: 200),
            _areaNameResolver,
            new UiDispatcher());
        _settingsCoordinator = new SettingsCoordinator(
            new SettingsService(),
            dialogService,
            theme => RootGrid.RequestedTheme = theme,
            _fileBrowserPaneViewModel,
            _mapPaneViewModel,
            _viewModel,
            () => _startupCoordinator.StartupFilePath);
        _helpService = new HelpService(
            dialogService,
            new HelpDialog(dialogService),
            new HelpHtmlWindowController(() => _settingsCoordinator.ExternalContentBaseUrl, (message, severity) => _viewModel.ShowNotificationMessage(message, severity)),
            () => _settingsCoordinator.LanguageOverride,
            () => _settingsCoordinator.ExternalContentBaseUrl,
            () => _settingsCoordinator.ShowQuickStartOnStartup,
            value => _settingsCoordinator.ShowQuickStartOnStartup = value,
            () => _settingsCoordinator.SaveAsync(),
            _settingsCoordinator.SettingsFileExistsAtStartup);
        _crashReportDialogService = new CrashReportDialogService(
            new CrashReportDialog(dialogService),
            () => _crashReportService,
            () => _viewModel.CrashReportsDirectoryPath,
            (message, severity) => _viewModel.ShowNotificationMessage(message, severity));
        _updateCheckDialogService = new UpdateCheckDialogService(ShowMessageDialogAsync);
        _viewModel.ConfigureHelpService(_helpService);
        _viewModel.ConfigureSettingsCoordinator(_settingsCoordinator);
        RootGrid.DataContext = _viewModel;
        FileBrowserPaneControl.DataContext = _fileBrowserPaneViewModel;
        FileBrowserPaneControl.HostWindow = this;
        FileBrowserPaneControl.GeoExport = _geoExportViewModel;
        PreviewPaneControl.DataContext = _previewPaneViewModel;
        PreviewPaneControl.MaximizeChanged += OnPreviewMaximizeChanged;
        MapPaneControl.DataContext = _mapPaneViewModel;
        MapPaneControl.ConfigureMapImageExport(dialogService);
        PlacesPaneControl.DataContext = _placesPaneViewModel;
        var paneLayoutHostService = new PaneLayoutHostService(
            FileBrowserPane,
            DetailPane,
            MainSplitter,
            LeftSingleHost,
            LeftVerticalSplitHost,
            LeftTopHost,
            LeftBottomHost,
            LeftRowSplitter,
            RightSingleHost,
            RightVerticalSplitHost,
            RightTopHost,
            RightBottomHost,
            MapPane,
            MapRowSplitter,
            RightHorizontalSplitHost,
            RightHorizontalLeftHost,
            RightHorizontalRightHost,
            RightColumnSplitter,
            PaneStagingArea,
            FileBrowserPaneControl,
            PreviewPaneControl,
            MapPaneControl,
            PlacesPaneControl);
        _layoutCoordinator = new MainWindowLayoutCoordinator(
            paneLayoutHostService,
            PreviewPaneControl,
            FileBrowserColumn,
            SplitterColumn,
            DetailColumn,
            MainContentGrid,
            RightVerticalSplitHost,
            PreviewRow,
            MapRow,
            MapSplitterRow,
            LeftVerticalSplitHost,
            LeftTopRow,
            LeftBottomRow,
            LeftSplitterRow,
            RightHorizontalSplitHost,
            RightLeftColumn,
            RightRightColumn,
            RightSplitterColumn,
            shown => _placesPaneViewModel.IsActive = shown);
        _settingsCoordinator.PaneLayoutChanged += OnPaneLayoutChanged;
        _layoutCoordinator.ApplyPaneLayout(
            _settingsCoordinator.PaneLayoutPreset,
            _settingsCoordinator.PaneRegion1View,
            _settingsCoordinator.PaneRegion2View,
            _settingsCoordinator.PaneRegion3View);
        UpdateToggleImagesOnlyMenuText();
        Title = LocalizationService.GetString("MainWindow.Title");
        AppLog.Info("MainWindow constructed.");
        Activated += OnActivated;
        Closed += OnClosed;
        _fileBrowserPaneViewModel.PropertyChanged += OnFileBrowserPanePropertyChanged;
        _viewModel.WorkspaceState.PhotoSelectionRequested += OnWorkspacePhotoSelectionRequested;
        _viewModel.WorkspaceState.NotificationRequested += OnWorkspaceNotificationRequested;
    }

    private async Task InitializeE2EMapVerificationAsync()
    {
        if (E2EOptions.IsControlChannelEnabled())
        {
            _e2eMapControlServer = E2EMapControlServer.TryStart(
                _mapPaneViewModel.ViewController,
                logInfo: AppLog.Info,
                logError: message => AppLog.Error(message));
        }

        if (E2EOptions.TryGetStartupMapView(out var target, out var error))
        {
            _e2eMapStartupApplier = new E2EMapStartupApplier(
                _mapPaneViewModel.ViewController,
                AppLog.Info,
                message => AppLog.Error(message));
            await _e2eMapStartupApplier.ApplyAsync(target).ConfigureAwait(true);
        }
        else if (error is not null)
        {
            AppLog.Error($"[E2E][MapView] Invalid {E2EOptions.MapViewVariable}: {error}");
        }
    }

    private void OnPreviewMaximizeChanged(object? sender, bool maximize)
    {
        _layoutCoordinator.TogglePreviewMaximize(maximize);
        _viewModel.PersistLayoutSettingsCommand.Execute(null);
    }

    private async void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_mapInitialized)
        {
            return;
        }

        EnsureWindowSize();
        EnsureWindowIcon();
        _mapInitialized = true;
        AppLog.Info("MainWindow activated.");

        try
        {
            // 保存済みの背景を最初の描画に使うため、設定は地図の初期化より先に読む。
            // 逆順だと、既定の背景（OpenFreeMap）のタイルを先に取得し始めてしまう。
            await _settingsCoordinator.LoadAsync().ConfigureAwait(true);
            await _mapPaneViewModel.InitializeAsync().ConfigureAwait(true);
            await _startupCoordinator.ApplyStartupAsync().ConfigureAwait(true);
            await _fileBrowserPaneViewModel.InitializeAsync().ConfigureAwait(true);
            await InitializeE2EMapVerificationAsync().ConfigureAwait(true);
        }
        finally
        {
            // 失敗時も通知し、初期化中に届いたリダイレクトが永久に待機されないようにする。
            _startupCoordinator.NotifyInitializationCompleted();
        }

        // XamlRoot が確定するまでワンテンポ遅らせてからダイアログを表示
        DispatcherQueue.TryEnqueueGuarded(async () =>
        {
            if (_crashReportService?.HasReportableCrash == true)
            {
                _viewModel.ShowCrashReportBanner(_crashReportService.CrashReportsDirectoryPath);
            }

            await _helpService.ShowQuickStartIfNeededAsync().ConfigureAwait(true);
        });
    }

    /// <summary>
    /// 想定外の例外を記録して続けたことを知らせる。例外の処理中に呼ばれるため、表示は次の処理へ回す。
    /// </summary>
    internal void NotifyUnexpectedError()
    {
        _ = DispatcherQueue.TryEnqueueGuarded(() => _viewModel.ShowNotificationMessage(
            LocalizationService.GetString("Message.UnexpectedErrorContinued"),
            InfoBarSeverity.Error));
    }

    private void EnsureWindowSize()
    {
        if (_windowSized)
        {
            return;
        }

        _windowSized = true;

        try
        {
            if (_windowPlacementStore.Load() is { } placement)
            {
                WindowSizing.Restore(this, placement);
            }
            else
            {
                WindowSizing.Resize(this, InitialWindowWidthDip, InitialWindowHeightDip);
            }
        }
        catch (ArgumentException ex)
        {
            AppLog.Error("Failed to set initial window size.", ex);
        }
        catch (InvalidOperationException ex)
        {
            AppLog.Error("Failed to set initial window size.", ex);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            AppLog.Error("Failed to set initial window size.", ex);
        }
    }

    private void EnsureWindowIcon()
    {
        if (_windowIconSet)
        {
            return;
        }

        _windowIconSet = true;

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "icon.ico");
        if (!File.Exists(iconPath))
        {
            AppLog.Error($"Window icon not found: {iconPath}");
            return;
        }

        try
        {
            AppWindow.SetIcon(iconPath);
        }
        catch (ArgumentException ex)
        {
            AppLog.Error("Failed to set window icon.", ex);
        }
        catch (InvalidOperationException ex)
        {
            AppLog.Error("Failed to set window icon.", ex);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            AppLog.Error("Failed to set window icon.", ex);
        }
    }
    public void SetStartupFilePath(string filePath)
    {
        _startupCoordinator.SetStartupFilePath(filePath);
    }

    /// <summary>
    /// 別プロセスから RedirectActivationToAsync 経由でファイルが指定された際、
    /// 既存ウィンドウ側でフォルダ遷移・該当ファイル選択を行います。
    /// </summary>
    internal Task NavigateToFileAsync(string filePath)
    {
        return _startupCoordinator.NavigateToFileAsync(filePath);
    }

    /// <summary>
    /// ウィンドウを前面化します。単一インスタンス化で別プロセスからのアクティベーションを
    /// リダイレクトされた際、既存ウィンドウをユーザーに確実に見せるために使用します。
    /// </summary>
    internal void BringToForeground()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            ShowWindow(hwnd, ShowWindowRestore);
            SetForegroundWindow(hwnd);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            AppLog.Error("Failed to bring window to foreground.", ex);
        }
    }

    private const int ShowWindowRestore = 9;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private void OnFileBrowserPanePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // 地図の更新は WorkspaceState 経由で MapPaneViewModel が行うため、ここでは不要

        if (e.PropertyName is nameof(FileBrowserPaneViewModel.ShowImagesOnly))
        {
            DispatcherQueue.TryEnqueueGuarded(UpdateToggleImagesOnlyMenuText);
        }
    }

    private void UpdateToggleImagesOnlyMenuText()
    {
        ToggleImagesOnlyMenuItem.Text = _fileBrowserPaneViewModel.ToggleImagesOnlyMenuText;
    }

    private void OnWorkspacePhotoSelectionRequested(object? sender, WorkspacePhotoSelectionRequestedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        FileBrowserPaneControl.SelectItemsByFilePaths(e.FilePaths);
    }

    private void OnWorkspaceNotificationRequested(object? sender, WorkspaceNotificationRequestedEventArgs e)
    {
        _viewModel.ShowNotificationMessage(e.Message, e.Severity);
    }

    private void OnPaneLayoutChanged(object? sender, PaneLayoutChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueueGuarded(() =>
        {
            _layoutCoordinator.ApplyPaneLayout(
                e.Preset,
                e.Region1View,
                e.Region2View,
                e.Region3View);
        });
    }

    private void OnMainSplitterDragDelta(object sender, DragDeltaEventArgs e)
    {
        _layoutCoordinator.ApplyMainSplitterDelta(e.HorizontalChange);
    }

    private void OnMainSplitterDragCompleted(object sender, DragCompletedEventArgs e)
    {
        _viewModel.PersistLayoutSettingsCommand.Execute(null);
    }

    private void OnMapSplitterDragDelta(object sender, DragDeltaEventArgs e)
    {
        _layoutCoordinator.ApplyMapSplitterDelta(e.VerticalChange);
    }

    private void OnMapSplitterDragCompleted(object sender, DragCompletedEventArgs e)
    {
        _viewModel.PersistLayoutSettingsCommand.Execute(null);
    }

    private void OnLeftSplitterDragDelta(object sender, DragDeltaEventArgs e)
    {
        _layoutCoordinator.ApplyLeftSplitterDelta(e.VerticalChange);
    }

    private void OnRightHorizontalSplitterDragDelta(object sender, DragDeltaEventArgs e)
    {
        _layoutCoordinator.ApplyRightHorizontalSplitterDelta(e.HorizontalChange);
    }

    private void OnInnerSplitterDragCompleted(object sender, DragCompletedEventArgs e)
    {
        _viewModel.PersistLayoutSettingsCommand.Execute(null);
    }

    private async void OnOpenSettingsPaneClicked(object sender, RoutedEventArgs e)
    {
        if (!await EnsureXamlRootAsync().ConfigureAwait(true))
        {
            return;
        }

        if (Application.Current.Resources["SettingsPaneTemplate"] is not DataTemplate template)
        {
            AppLog.Error("Settings pane template not found.");
            return;
        }

        var viewModel = new SettingsPaneViewModel(
            _settingsCoordinator,
            _fileBrowserPaneViewModel,
            _viewModel,
            _secretStore,
            new MapboxConnectionTester(),
            new SettingsPaneAreaDataSectionViewModel(_areaDataStore, _areaDataArchivePicker.PickAsync, _mapPaneViewModel.AreaDataAcquisition));
        await viewModel.InitializeAsync().ConfigureAwait(true);
        viewModel.IsActive = true;

        var content = new ContentControl
        {
            Content = viewModel,
            ContentTemplate = template
        };

        var dialog = new ContentDialog
        {
            Title = LocalizationService.GetString("SettingsDialog.Title"),
            Content = content,
            CloseButtonText = LocalizationService.GetString("Common.Ok")
        };

        try
        {
            await dialog.ShowOnAsync(RootGrid).ConfigureAwait(true);
            await viewModel.SaveIfDirtyAsync().ConfigureAwait(true);
        }
        finally
        {
            viewModel.IsActive = false;
            viewModel.Cleanup();
        }
    }

    private async void OnNotificationActionClicked(object sender, RoutedEventArgs e)
    {
        var url = _viewModel.NotificationActionUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            await Launcher.LaunchUriAsync(uri);
        }
    }

    private void OnExitClicked(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        AppLog.Info("MainWindow.Closed event received.");
        SaveWindowPlacement();
        Dispose();
    }

    private void SaveWindowPlacement()
    {
        // 初期の大きさを決める前に閉じた窓の配置は、利用者が決めたものではないので残さない
        if (!_windowSized)
        {
            return;
        }

        try
        {
            _windowPlacementStore.Save(WindowSizing.Capture(this));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            AppLog.Error("Failed to save the window placement.", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        AppLog.Info("MainWindow dispose started.");

        try
        {
            _helpService.Dispose();
            _startupCoordinator.Dispose();
            _settingsCoordinator.PaneLayoutChanged -= OnPaneLayoutChanged;
            _settingsCoordinator.Dispose();

            // WorkspaceState イベントをアンサブスクライブ
            _viewModel.WorkspaceState.PhotoSelectionRequested -= OnWorkspacePhotoSelectionRequested;
            _viewModel.WorkspaceState.NotificationRequested -= OnWorkspaceNotificationRequested;
            _fileBrowserPaneViewModel.PropertyChanged -= OnFileBrowserPanePropertyChanged;

            // E2E 検証用の入口を先に停止し、破棄済みの地図状態へアクセスさせない
            _e2eMapControlServer?.Dispose();
            _e2eMapControlServer = null;
            _e2eMapStartupApplier?.Dispose();
            _e2eMapStartupApplier = null;

            // MapPaneViewModel のクリーンアップ
            _mapPaneViewModel.Cleanup();
            _placesPaneViewModel.Cleanup();
            _geoExportViewModel.Dispose();

            // 判定中の通信は、上の Cleanup でキャンセルされている
            _roadNameSuggester.Dispose();
            _areaDataHttpClient.Dispose();

            if (PreviewPaneControl is not null)
            {
                PreviewPaneControl.MaximizeChanged -= OnPreviewMaximizeChanged;
                PreviewPaneControl.DataContext = null;
            }

            if (FileBrowserPaneControl is not null)
            {
                FileBrowserPaneControl.DataContext = null;
                FileBrowserPaneControl.HostWindow = null;
                FileBrowserPaneControl.GeoExport = null;
            }

            if (MapPaneControl is not null)
            {
                MapPaneControl.DataContext = null;
            }

            if (PlacesPaneControl is not null)
            {
                PlacesPaneControl.DataContext = null;
            }

            _previewPaneViewModel?.Cleanup();
            _fileBrowserPaneViewModel.Dispose();

        }
        finally
        {
            AppLog.Info("MainWindow dispose completed.");
            GC.SuppressFinalize(this);
        }
    }

    private async void OnReportCrashClicked(object sender, RoutedEventArgs e)
    {
        await _crashReportDialogService.ShowCrashReportDialogAsync().ConfigureAwait(true);
    }

    private async void OnOpenLogFolderClicked(object sender, RoutedEventArgs e)
    {
        await _crashReportDialogService.OpenLogFolderAsync().ConfigureAwait(true);
    }

    private async void OnCheckUpdatesClicked(object sender, RoutedEventArgs e)
    {
        await _updateCheckDialogService.CheckForUpdatesAsync().ConfigureAwait(true);
    }

    private async Task ShowMessageDialogAsync(string title, string message)
    {
        if (!await EnsureXamlRootAsync().ConfigureAwait(true))
        {
            return;
        }

        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap
            },
            CloseButtonText = LocalizationService.GetString("Common.Ok")
        };

        await dialog.ShowOnAsync(RootGrid).ConfigureAwait(true);
    }

    /// <summary>
    /// XamlRoot が利用可能になるまで待機します。
    /// WinUI 3 では OnActivated 直後に XamlRoot が null になる環境があるため、
    /// Loaded イベントまたは DispatcherQueue で待機してから ContentDialog を表示します。
    /// </summary>
    /// <returns>XamlRoot が利用可能になった場合は true、タイムアウトした場合は false。</returns>
    private async Task<bool> EnsureXamlRootAsync()
    {
        const int maxWaitMs = 3000;
        const int intervalMs = 50;

        if (RootGrid.XamlRoot is not null)
        {
            return true;
        }

        AppLog.Info("EnsureXamlRootAsync: XamlRoot is null, waiting for it to become available...");

        // RootGrid.Loaded を待つ（まだ Loaded されていない場合）
        var tcs = new TaskCompletionSource<bool>();
        void OnLoaded(object sender, RoutedEventArgs e)
        {
            RootGrid.Loaded -= OnLoaded;
            tcs.TrySetResult(true);
        }

        RootGrid.Loaded += OnLoaded;

        // 既に Loaded 済みの場合や、イベントが発火しない場合に備えてポーリングも併用
        var elapsed = 0;
        while (RootGrid.XamlRoot is null && elapsed < maxWaitMs)
        {
            await Task.Delay(intervalMs).ConfigureAwait(true);
            elapsed += intervalMs;

            // Loaded イベントが発火していたら終了
            if (tcs.Task.IsCompleted)
            {
                break;
            }
        }

        RootGrid.Loaded -= OnLoaded;

        if (RootGrid.XamlRoot is not null)
        {
            AppLog.Info($"EnsureXamlRootAsync: XamlRoot became available after {elapsed}ms.");
            return true;
        }

        AppLog.Info($"EnsureXamlRootAsync: XamlRoot still null after {elapsed}ms, giving up.");
        return false;
    }

}
