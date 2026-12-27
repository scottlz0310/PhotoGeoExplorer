using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.State;
using PhotoGeoExplorer.ViewModels;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// Map Pane の ViewModel
/// 地図の表示面の寿命と、初期化・後始末の順序、機能ごとの部品の接続を受け持つ
/// </summary>
internal sealed class MapPaneViewModel : PaneViewModelBase
{
    private readonly IMapPaneService _service;
    private readonly WorkspaceState _workspaceState;
    private readonly AreaBoundaryOverlay _areaBoundaryOverlay;
    private readonly MapViewController _viewController = new();
    private readonly MapBackgroundRequestResolver _backgroundRequestResolver;
    private readonly IUiDispatcher _uiDispatcher;
    private double _pixelDensity = 1.0;
    private IMapSurface? _surface;
    private int _mapDefaultZoomLevel = MapZoomLevelCatalog.Default;
    private bool _isMapInitialized;

    public MapPaneViewModel()
        : this(new MapPaneService(), new WorkspaceState(), new MapImageService())
    {
    }

    internal MapPaneViewModel(IMapPaneService service)
        : this(service, new WorkspaceState(), new MapImageService())
    {
    }

    internal MapPaneViewModel(IMapPaneService service, WorkspaceState workspaceState)
        : this(service, workspaceState, new MapImageService())
    {
    }

    internal MapPaneViewModel(
        IMapPaneService service,
        WorkspaceState workspaceState,
        IMapImageService mapImageService,
        ISecretStore? secretStore = null,
        IAreaNameResolver? areaNameResolver = null,
        IRoadNameSuggester? roadNameSuggester = null,
        IRoadNameConfirmationStore? roadNameConfirmationStore = null,
        AreaDataAcquisitionViewModel? areaDataAcquisition = null,
        IUiDispatcher? uiDispatcher = null,
        IAreaBoundaryProvider? areaBoundaryProvider = null)
    {
        LocationInfo = new MapLocationInfoViewModel(areaNameResolver, roadNameSuggester, roadNameConfirmationStore);
        AreaDataAcquisition = areaDataAcquisition ?? new AreaDataAcquisitionViewModel();
        _backgroundRequestResolver = new MapBackgroundRequestResolver(secretStore ?? new PasswordVaultSecretStore());
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _workspaceState = workspaceState ?? throw new ArgumentNullException(nameof(workspaceState));
        ImageSave = new MapImageSaveViewModel(
            mapImageService, _workspaceState, () => IsMapInitialized, CreateExportSource, _service.CreateImageExporter);
        _uiDispatcher = uiDispatcher ?? new UiDispatcher();
        Background = new MapBackgroundViewModel(
            _service, _backgroundRequestResolver, _viewController, _uiDispatcher, GetInitializedSurface);
        Background.Switched += (_, _) => UpdateStatusPanelMargin();
        ZoomIndicator = new MapZoomIndicatorViewModel(_viewController, LocationInfo.DisplaySettings, _uiDispatcher);
        Compass = new MapCompassViewModel(_viewController, _uiDispatcher, () => Surface);
        ShotDirection = new MapShotDirectionViewModel(_viewController, _uiDispatcher, () => Surface);
        _areaBoundaryOverlay = new AreaBoundaryOverlay(areaBoundaryProvider, areaNameResolver)
        {
            IsEnabled = LocationInfo.DisplaySettings.ShowAreaBoundaries
        };
        _areaBoundaryOverlay.VisibilityChanged += (_, _) => UpdateStatusPanelMargin();
        LocationInfo.DisplaySettings.PropertyChanged += OnDisplaySettingsPropertyChanged;
        Selection = new MapSelectionPresenter(
            _service,
            Status,
            LocationInfo,
            ShotDirection,
            _areaBoundaryOverlay,
            AreaDataAcquisition,
            GetInitializedSurface,
            () => MapDefaultZoomLevel);
        Title = "Map";
        _workspaceState.PropertyChanged += OnWorkspaceStatePropertyChanged;
    }

    /// <summary>
    /// 地図の表示面（描画の型を出さない窓口）。地図が初期化されるまでは <see langword="null"/>
    /// </summary>
    internal IMapSurface? Surface
    {
        get => _surface;
        private set => SetProperty(ref _surface, value);
    }

    /// <summary>
    /// 地図の初期化状態
    /// </summary>
    public bool IsMapInitialized
    {
        get => _isMapInitialized;
        private set
        {
            if (SetProperty(ref _isMapInitialized, value))
            {
                ImageSave.NotifyMapInitializedChanged();
            }
        }
    }

    /// <summary>
    /// 地図画像の保存
    /// </summary>
    public MapImageSaveViewModel ImageSave { get; }

    /// <summary>
    /// 地図に重ねる案内カード（写真の未選択、位置情報なし、初期化の失敗）
    /// </summary>
    public MapStatusViewModel Status { get; } = new();

    /// <summary>
    /// 背景地図の切り替えと状態
    /// </summary>
    public MapBackgroundViewModel Background { get; }

    /// <summary>
    /// 描画エンジンに依存しない地図の表示状態の参照・操作契約（#362 / #363 / #364）
    /// </summary>
    internal IMapViewController ViewController => _viewController;

    /// <summary>
    /// 地図ヘッダーに表示する撮影位置情報
    /// </summary>
    public MapLocationInfoViewModel LocationInfo { get; }

    /// <summary>
    /// 地図ヘッダーに表示する現在の論理ズームレベル（#364）
    /// </summary>
    public MapZoomIndicatorViewModel ZoomIndicator { get; }

    /// <summary>地図の向きと傾きを変える円形のボタン</summary>
    public MapCompassViewModel Compass { get; }

    /// <summary>
    /// 撮影方向を画面の上にする操作。撮影方向がある写真を 1 枚選んでいる間だけ使える
    /// </summary>
    public MapShotDirectionViewModel ShotDirection { get; }

    /// <summary>字地名の地域データが無い地域の写真を選んだときの、ダウンロードの案内と取得</summary>
    public AreaDataAcquisitionViewModel AreaDataAcquisition { get; }

    /// <summary>選択された写真の、地図への反映</summary>
    internal MapSelectionPresenter Selection { get; }

    /// <summary>
    /// 日本国内向けの背景地図が有効かどうかの取得。値の持ち主（設定）が差し替える
    /// </summary>
    internal Func<bool> IsJapanMapSourcesEnabled { get; set; } = static () => false;

    /// <summary>
    /// 地図のデフォルトズームレベル
    /// </summary>
    public int MapDefaultZoomLevel
    {
        get => _mapDefaultZoomLevel;
        set
        {
            var normalized = SettingsNormalization.NormalizeMapZoomLevel(value);
            SetProperty(ref _mapDefaultZoomLevel, normalized);
        }
    }

    protected override async Task OnInitializeAsync()
    {
        try
        {
            if (!_uiDispatcher.IsAvailable)
            {
                // UI スレッドの無い環境（単体テスト）では、地図の初期化を省く
                AppLog.Info("UI dispatcher is not available. Skipping map initialization.");
                IsMapInitialized = true;
                return;
            }

            await _uiDispatcher.RunAsync(InitializeMapOrShowFailure).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            AppLog.Error("Failed to initialize map pane.", ex);
        }
        catch (NotSupportedException ex)
        {
            AppLog.Error("Failed to initialize map pane.", ex);
        }
    }

    private void InitializeMapOrShowFailure()
    {
        try
        {
            CompleteMapInitialization();
        }
        catch (Exception ex)
        {
            AppLog.Error("Failed to initialize map in MapPaneViewModel.", ex);
            Status.ShowInitializationFailed();
            throw;
        }
    }

    protected override void OnCleanup()
    {
        _workspaceState.PropertyChanged -= OnWorkspaceStatePropertyChanged;
        ImageSave.Stop();
        IsMapInitialized = false;
        Selection.Cancel();
        LocationInfo.Clear();
        ZoomIndicator.Dispose();
        Compass.Dispose();
        ShotDirection.Direction = null;
        ShotDirection.Dispose();
        _areaBoundaryOverlay.Detach();

        Background.Release();
        _viewController.Detach();
        var surface = _surface;
        Surface = null;
        surface?.Dispose();
    }

    // ダイアログの初期値にする、いまの地図
    private MapImageExportSource CreateExportSource()
    {
        var surface = _surface ?? throw new InvalidOperationException("The map surface is not initialized.");
        var background = Background.DisplayedRequest
            ?? throw new InvalidOperationException("The map background is not initialized.");
        return new MapImageExportSource(
            _backgroundRequestResolver.CreateChoices(background, IsJapanMapSourcesEnabled()),
            background.SourceType,
            surface.View,
            GetPixelDensity(),
            surface.Markers.ToArray(),
            surface.ShowsViewCones,
            _areaBoundaryOverlay.CreateLoader());
    }

    /// <summary>
    /// マーカーの写真へ移り、吹き出しに出す内容を返す。マーカーの写真は一覧を作った時点のもので、寸法を持たない。
    /// 寸法は一覧の項目へあとから入るため、解像度はそちらから取る
    /// </summary>
    internal MarkerFlyoutContent FocusMarkerPhoto(MapMarker marker)
    {
        ArgumentNullException.ThrowIfNull(marker);

        var listItem = _workspaceState.SelectedPhotos?.FirstOrDefault(
            photo => string.Equals(photo.FilePath, marker.Item.FilePath, StringComparison.OrdinalIgnoreCase));
        var content = MarkerFlyoutContent.Create(marker.Item.FileName, listItem?.ResolutionText, marker.Metadata);

        // 写真へ移ると選択が変わりうるため、内容を決めた後に行う
        RequestPhotoFocus(marker.Item.FilePath);
        return content;
    }

    internal void RequestPhotoFocus(string filePath)
    {
        _workspaceState.RequestPhotoFocus(filePath);
    }

    internal void RequestPhotoSelection(IReadOnlyList<string> filePaths)
    {
        _workspaceState.RequestPhotoSelection(filePaths);
    }

    internal void RequestNotification(string message, InfoBarSeverity severity)
    {
        _workspaceState.RequestNotification(message, severity);
    }

    private void OnDisplaySettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MapHeaderDisplaySettings.ShowShotDirection) && _surface is { } surface)
        {
            surface.ShowsViewCones = LocationInfo.DisplaySettings.ShowShotDirection;
        }
        else if (e.PropertyName is nameof(MapHeaderDisplaySettings.ShowAreaBoundaries))
        {
            _areaBoundaryOverlay.IsEnabled = LocationInfo.DisplaySettings.ShowAreaBoundaries;
        }
    }

    private void OnWorkspaceStatePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WorkspaceState.SelectedPhotos))
        {
            ApplyWorkspaceSelection();
        }
    }

    private async void ApplyWorkspaceSelection()
    {
        var selectedPhotos = _workspaceState.SelectedPhotos ?? Array.Empty<PhotoListItem>();
        await Selection.ApplyAsync(selectedPhotos).ConfigureAwait(true);
    }

    /// <summary>
    /// 地図を作り、それまでに確定した選択を反映する
    /// </summary>
    internal void CompleteMapInitialization()
    {
        InitializeMapCore();
        IsMapInitialized = true;

        // 起動時のフォルダー復元は地図の作成より先に終わる。その時点の選択の通知は
        // 地図が無いため反映されないので、ここで反映し直す
        ApplyWorkspaceSelection();
    }

    private void InitializeMapCore()
    {
        if (_surface is not null)
        {
            return;
        }

        var background = Background.CreateRequest(Background.CurrentTileSource, out var notice);
        var (mapBackground, surface) = _service.InitializeMap(background);

        _viewController.Attach(
            surface,
            Background.CurrentTileSource,
            background.SourceType,
            mapBackground.AttributionText,
            GetPixelDensity(),
            mapBackground.IsBusy,
            HideStatusOnUiThread,
            InvokeOnUiThreadAsync);
        surface.PixelDensity = GetPixelDensity();
        surface.ShowsViewCones = LocationInfo.DisplaySettings.ShowShotDirection;
        Background.Display(surface, mapBackground, Background.CurrentTileSource, background, notice);
        _areaBoundaryOverlay.Attach(surface);
        UpdateStatusPanelMargin();

        // Surface プロパティ経由で更新し、PropertyChanged を発火させる（View が地図を接続する）
        Surface = surface;
        Status.Hide();
        AppLog.Info($"Map initialized in MapPaneViewModel (displaying {background.SourceType})");
    }

    private void UpdateStatusPanelMargin()
    {
        if (Background.DisplayedRequest is { } displayed)
        {
            Status.AvoidAttribution(displayed.SourceType, _areaBoundaryOverlay.IsVisible);
        }
    }

    private IMapSurface? GetInitializedSurface() => IsMapInitialized ? _surface : null;

    private double GetPixelDensity() => Volatile.Read(ref _pixelDensity);

    /// <summary>
    /// 地図の画素密度（物理ピクセル／論理ピクセル）を更新する。View が読み込み時と、表示倍率の変化（別のモニターへの移動など）で呼ぶ。
    /// 密度は XAML からしか分からないので、ここで保持して表示面へ渡す。
    /// </summary>
    internal void UpdatePixelDensity(double pixelDensity)
    {
        if (!double.IsFinite(pixelDensity) || pixelDensity <= 0 || pixelDensity == GetPixelDensity())
        {
            return;
        }

        Volatile.Write(ref _pixelDensity, pixelDensity);
        _viewController.UpdatePixelDensity(pixelDensity);
        if (_surface is { } surface)
        {
            surface.PixelDensity = pixelDensity;
        }
    }

    private void HideStatusOnUiThread()
    {
        if (!_uiDispatcher.TryEnqueue(Status.Hide))
        {
            Status.Hide();
        }
    }

    private Task InvokeOnUiThreadAsync(Action action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _uiDispatcher.RunAsync(action).WaitAsync(cancellationToken);
    }
}
