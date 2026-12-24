using PhotoGeoExplorer.ViewModels;

namespace PhotoGeoExplorer.Models;

internal enum MapTileSourceType
{
    OpenStreetMap = 0,
    EsriWorldImagery = 1,
    MapboxSatellite = 2,
    OpenFreeMapVector = 3,
    GsiStandard = 4,
    GsiPale = 5,
    GsiPhoto = 6,
    GsiVector = 7,
    EsriWorldImageryRoads = 8,
    MapboxSatelliteRoads = 9,
    OpenFreeMapRoadNames = 10
}

internal enum PaneLayoutPreset
{
    LeftCenterRight = 0,
    LeftAndRightSplit = 1,
    LeftSplitAndRight = 2
}

internal enum PaneViewType
{
    File = 0,
    Preview = 1,
    Map = 2,
    Places = 3
}

internal sealed class AppSettings
{
    internal const string DefaultExternalContentBaseUrl = "https://photogeoexplorer.pages.dev";
    /// <summary>新規インストール・未設定・設定のリセットでの背景地図（単一情報源）。保存済みの設定は変えない</summary>
    internal const MapTileSourceType DefaultMapTileSource = MapTileSourceType.OpenFreeMapRoadNames;
    internal const PaneLayoutPreset DefaultPaneLayoutPreset = PaneLayoutPreset.LeftAndRightSplit;
    internal const PaneViewType DefaultPaneRegion1View = PaneViewType.File;
    internal const PaneViewType DefaultPaneRegion2View = PaneViewType.Preview;
    internal const PaneViewType DefaultPaneRegion3View = PaneViewType.Map;

    public string? LastFolderPath { get; set; }
    public bool ShowImagesOnly { get; set; } = true;
    public FileViewMode FileViewMode { get; set; } = FileViewMode.Details;
    public bool ShowDetailsModifiedColumn { get; set; } = true;
    public bool ShowDetailsResolutionColumn { get; set; } = true;
    public bool ShowDetailsSizeColumn { get; set; } = true;
    public bool ShowDetailsTakenAtColumn { get; set; }
    public bool ShowDetailsLocationColumn { get; set; }
    public string? Language { get; set; }
    public ThemePreference Theme { get; set; } = ThemePreference.System;
    public bool AutoCheckUpdates { get; set; } = true;
    public int MapDefaultZoomLevel { get; set; } = 14;
    public MapTileSourceType MapTileSource { get; set; } = DefaultMapTileSource;
    public bool? JapanMapSourcesEnabled { get; set; }
    public bool ShowMapHeaderAddress { get; set; } = true;
    public bool ShowMapHeaderRoadName { get; set; } = true;
    public bool ShowMapHeaderCoordinates { get; set; } = true;
    public bool ShowMapHeaderZoom { get; set; } = true;
    public bool MapHeaderIncludePrefecture { get; set; }
    /// <summary>撮影方向がある写真を 1 枚選んだとき、地図に撮影方向の扇形を描く</summary>
    public bool ShowMapShotDirection { get; set; } = true;
    /// <summary>導入済みの地域データから、字地名（小地域）の境界を地図に重ねる</summary>
    public bool ShowMapAreaBoundaries { get; set; }
    /// <summary>字地名の地域データが無い地域の写真を選んだときの動作（確認する・確認せずに取得する・何もしない）</summary>
    public AreaDataDownloadMode AreaDataDownloadMode { get; set; } = AreaDataDownloadMode.Ask;
    public bool ShowQuickStartOnStartup { get; set; }
    public string? ExternalContentBaseUrl { get; set; } = DefaultExternalContentBaseUrl;
    public PaneLayoutPreset PaneLayoutPreset { get; set; } = DefaultPaneLayoutPreset;
    public PaneViewType PaneRegion1View { get; set; } = DefaultPaneRegion1View;
    public PaneViewType PaneRegion2View { get; set; } = DefaultPaneRegion2View;
    public PaneViewType PaneRegion3View { get; set; } = DefaultPaneRegion3View;
}
