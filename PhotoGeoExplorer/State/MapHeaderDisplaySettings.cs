using System;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.ViewModels;

namespace PhotoGeoExplorer.State;

/// <summary>
/// 地図の表示の切り替え。地図ヘッダーに表示する撮影位置情報の項目と、地図に重ねる撮影方向の扇形・字地名の境界。
/// 設定画面と地図ヘッダー（右クリックメニュー・チェックボックス）の両方から切り替えるため、ペイン間で共有する
/// </summary>
internal sealed class MapHeaderDisplaySettings : BindableBase
{
    private bool _showAddress;
    private bool _showRoadName;
    private bool _showCoordinates;
    private bool _showZoom;
    private bool _includePrefecture;
    private bool _showShotDirection;
    private bool _showAreaBoundaries;

    public MapHeaderDisplaySettings()
    {
        Apply(new AppSettings());
    }

    public bool ShowAddress
    {
        get => _showAddress;
        set => SetProperty(ref _showAddress, value);
    }

    public bool ShowRoadName
    {
        get => _showRoadName;
        set => SetProperty(ref _showRoadName, value);
    }

    public bool ShowCoordinates
    {
        get => _showCoordinates;
        set => SetProperty(ref _showCoordinates, value);
    }

    public bool ShowZoom
    {
        get => _showZoom;
        set => SetProperty(ref _showZoom, value);
    }

    public bool IncludePrefecture
    {
        get => _includePrefecture;
        set => SetProperty(ref _includePrefecture, value);
    }

    public bool ShowShotDirection
    {
        get => _showShotDirection;
        set => SetProperty(ref _showShotDirection, value);
    }

    public bool ShowAreaBoundaries
    {
        get => _showAreaBoundaries;
        set => SetProperty(ref _showAreaBoundaries, value);
    }

    internal void Apply(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        ShowAddress = settings.ShowMapHeaderAddress;
        ShowRoadName = settings.ShowMapHeaderRoadName;
        ShowCoordinates = settings.ShowMapHeaderCoordinates;
        ShowZoom = settings.ShowMapHeaderZoom;
        IncludePrefecture = settings.MapHeaderIncludePrefecture;
        ShowShotDirection = settings.ShowMapShotDirection;
        ShowAreaBoundaries = settings.ShowMapAreaBoundaries;
    }

    internal void ResetToDefaults() => Apply(new AppSettings());
}
