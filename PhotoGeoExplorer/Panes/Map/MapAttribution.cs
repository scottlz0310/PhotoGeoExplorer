using System;
using System.Globalization;
using System.IO;
using PhotoGeoExplorer.Services.MapRendering;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 帰属表示の 1 項目（文言とリンク先）。
/// </summary>
/// <param name="Text">表示する文言</param>
/// <param name="Url">クリックで開くページ</param>
/// <param name="TracksViewport">リンク先に、表示中の地図の位置と倍率を含めるかどうか</param>
internal sealed record MapAttributionLink(string Text, string Url, bool TracksViewport = false);

/// <summary>
/// 背景地図ごとの帰属表示（文言とリンク先）。
/// </summary>
internal static class MapAttribution
{
    internal const string OpenStreetMapText = "© OpenStreetMap contributors";
    internal const string OpenStreetMapUrl = "https://www.openstreetmap.org/copyright";
    internal const string EsriText = "Source: Esri, Vantor, Earthstar Geographics, and the GIS User Community";
    internal const string EsriUrl = "https://www.esri.com/";
    internal const string MapboxText = "© Mapbox © OpenStreetMap Improve this map";
    internal const string MapboxUrl = "https://www.mapbox.com/about/maps";
    internal const string MapboxFeedbackUrl = "https://apps.mapbox.com/feedback/";
    internal const string OpenFreeMapText = "OpenFreeMap";
    internal const string OpenFreeMapUrl = "https://openfreemap.org";
    internal const string OpenMapTilesText = "© OpenMapTiles";
    internal const string OpenMapTilesUrl = "https://www.openmaptiles.org/";
    internal const string OpenStreetMapDataText = "Data from OpenStreetMap";

    internal const string EStatUrl = "https://www.e-stat.go.jp/";

    /// <summary>
    /// 字地名の境界を重ねている間、背景の帰属表示の上に 1 行ずつ足す項目（出典と、実際と一致しない場合がある旨）。
    /// 帰属表示の書体は日本語の字形を持たないため、背景の帰属表示と同じく英語にする
    /// </summary>
    internal static IReadOnlyList<MapAttributionLink> AreaBoundaryLinks { get; } =
    [
        new("Boundaries: Census small areas, e-Stat (Japan), modified", EStatUrl),
        new("Boundaries may not match actual town boundaries", EStatUrl)
    ];

    /// <summary>
    /// 1 つの背景が持つ帰属項目の最大数
    /// </summary>
    internal const int MaxLinkCount = 6;

    /// <summary>
    /// Mapbox のロゴ（帰属表示用の公式 SVG）。Mapbox の背景を表示するときは文言とあわせて表示が必須。
    /// </summary>
    internal static string MapboxLogoPath { get; } = Path.Combine(
        AppContext.BaseDirectory,
        "Assets",
        "MapAttribution",
        "mapbox-logo.svg");

    /// <summary>
    /// 地図の修正依頼ページの URL を、表示中の位置と倍率つきで組み立てる。
    /// 位置や倍率が定まっていない場合は、位置なしの URL を返す。
    /// </summary>
    /// <param name="longitude">中心の経度</param>
    /// <param name="latitude">中心の緯度</param>
    /// <param name="resolution">地図の解像度（1px あたりのメートル数。Web メルカトル）</param>
    internal static string BuildMapboxFeedbackUrl(double longitude, double latitude, double resolution)
    {
        if (!double.IsFinite(longitude)
            || !double.IsFinite(latitude)
            || !double.IsFinite(resolution)
            || resolution <= 0
            || Math.Abs(longitude) > 180
            || Math.Abs(latitude) > 90)
        {
            return MapboxFeedbackUrl;
        }

        // Mapbox のズームは 512px タイル基準のため、256px タイル基準の値より 1 小さい。
        var zoom = Math.Clamp(Math.Log2(WebMercator.ZoomZeroResolution / resolution) - 1, 0, 22);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{MapboxFeedbackUrl}#/{longitude:0.#####}/{latitude:0.#####}/{zoom:0.##}");
    }
}
