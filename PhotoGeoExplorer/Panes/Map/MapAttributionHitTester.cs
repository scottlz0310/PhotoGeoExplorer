using System;
using PhotoGeoExplorer.Services.MapRendering;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 表示面上のタップ位置から、当たった帰属表示の項目のリンク先を求める。配置は描画（<see cref="MapAttributionLayout"/>）と同じ。
/// </summary>
internal static class MapAttributionHitTester
{
    /// <summary>
    /// タップ位置にある項目のリンク先を返す。位置を含める項目（<see cref="MapAttributionLink.TracksViewport"/>）は、表示中の中心と倍率を含める。
    /// </summary>
    /// <param name="descriptor">表示中の背景の定義</param>
    /// <param name="view">視点。大きさが確定していなければ何も当たらない</param>
    /// <param name="screenX">タップの X（表示面の左端から、論理ピクセル）</param>
    /// <param name="screenY">タップの Y（表示面の上端から、論理ピクセル）</param>
    /// <returns>リンク先。項目に当たらなければ <see langword="null"/></returns>
    internal static string? FindUrl(MapBackgroundDescriptor descriptor, MapViewState view, double screenX, double screenY)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        if (!view.HasSize)
        {
            return null;
        }

        foreach (var placement in MapAttributionLayout.PlaceLinks(descriptor))
        {
            var (left, top, right, bottom) = MapAttributionLayout.GetLinkRect(placement, view.WidthDip, view.HeightDip);
            if (screenX < left || screenX > right || screenY < top || screenY > bottom)
            {
                continue;
            }

            var link = descriptor.AttributionLinks[placement.LinkIndex];
            return link.TracksViewport
                ? MapAttribution.BuildMapboxFeedbackUrl(
                    WebMercator.ToLongitude(view.CenterX),
                    WebMercator.ToLatitude(view.CenterY),
                    view.Resolution)
                : link.Url;
        }

        return null;
    }
}
