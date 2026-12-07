using System;
using PhotoGeoExplorer.Models;
using PhotoMapStudio.Tiles;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// ラスタの背景が取得するタイルの配信元（URL・提供するズーム・レート制御）の定義（単一情報源）。
/// どの描画エンジンも、ここを参照する。
/// </summary>
internal static class RasterTileSources
{
    /// <summary>Mapbox Satellite の URL テンプレート。<c>{k}</c> はアクセストークンの置き場で、トークンの文字列そのものはテンプレートに持たない。</summary>
    internal const string MapboxSatelliteUrlTemplate = "https://api.mapbox.com/v4/mapbox.satellite/{z}/{x}/{y}.jpg90?access_token={k}";

    /// <summary>地図の画面の既定のズーム段階（階層 0〜19）。配信元がこれ以上を提供しても、画面はここまで拡大する。</summary>
    private const int MaxDisplayZoom = 19;

    internal static TileSource OpenStreetMap { get; } = TileSources.OpenStreetMap;

    internal static TileSource EsriWorldImagery { get; } = new(
        "Esri WorldImagery",
        "https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}",
        minZoom: 0,
        maxZoom: MaxDisplayZoom,
        MapAttribution.EsriText,
        TileRateLimit.Conservative,
        new Uri(MapAttribution.EsriUrl));

    internal static TileSource GsiPhoto { get; } = new(
        "GSI Aerial Imagery",
        "https://cyberjapandata.gsi.go.jp/xyz/seamlessphoto/{z}/{x}/{y}.jpg",
        minZoom: 2,
        maxZoom: 18,
        "Geospatial Information Authority of Japan",
        TileRateLimit.Relaxed,
        new Uri(MapBackgroundCatalog.GsiAttributionUrl));

    /// <summary>
    /// ラスタの背景の配信元を返す。Mapbox のタイルは、アクセストークンを URL へ入れて取得する（<see cref="MapboxSatellite"/>）。
    /// </summary>
    /// <exception cref="ArgumentException">ラスタの背景ではないとき</exception>
    internal static TileSource Get(MapTileSourceType type, string? mapboxAccessToken)
        => type switch
        {
            MapTileSourceType.OpenStreetMap => OpenStreetMap,
            MapTileSourceType.EsriWorldImagery => EsriWorldImagery,
            MapTileSourceType.MapboxSatellite => MapboxSatellite(mapboxAccessToken),
            MapTileSourceType.GsiStandard => TileSources.GsiStandard,
            MapTileSourceType.GsiPale => TileSources.GsiPale,
            MapTileSourceType.GsiPhoto => GsiPhoto,
            _ => throw new ArgumentException($"The background is not a raster background: {type}.", nameof(type))
        };

    /// <summary>
    /// 画面の表示で使う配信元。同時取得数の上限は保ち、要求の間隔は空けない（#389 順序 7）。
    /// 同時取得数は、現行の表示（Mapsui。同時 4 件・間隔なし）を超えない。要求の総数は、ズーム操作の途中の階層も要求する分、現行より多い。
    /// 地図画像の保存は、間隔を空ける元の配信元を使う。
    /// </summary>
    internal static TileSource WithoutRequestInterval(TileSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        return new TileSource(
            source.Name,
            source.UrlTemplate,
            source.MinZoom,
            source.MaxZoom,
            source.Attribution,
            new TileRateLimit(source.RateLimit.MaxConcurrentRequests, TimeSpan.Zero),
            source.AttributionUri);
    }

    /// <summary>
    /// Mapbox Satellite の配信元。URL にトークンが入るので、ログや例外の文面へ URL を出さないこと。
    /// </summary>
    internal static TileSource MapboxSatellite(string? accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);

        return new TileSource(
            "Mapbox Satellite",
            MapboxSatelliteUrlTemplate.Replace("{k}", Uri.EscapeDataString(accessToken), StringComparison.Ordinal),
            minZoom: 0,
            maxZoom: MaxDisplayZoom,
            MapAttribution.MapboxText,
            TileRateLimit.Relaxed,
            new Uri(MapAttribution.MapboxUrl));
    }
}
