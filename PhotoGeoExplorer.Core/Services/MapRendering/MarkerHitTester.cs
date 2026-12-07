using System;
using System.Collections.Generic;

namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// ヒット判定の対象となる 1 件のマーカー。
/// </summary>
/// <param name="Position">マーカーの位置</param>
/// <param name="IsPin">ピン画像で描くか。<see langword="false"/> のときは既定の印（円）</param>
internal readonly record struct MarkerHitTarget(GeoPoint Position, bool IsPin);

/// <summary>
/// 表示面上のタップ位置から、当たったマーカーを求める。描画の形（<see cref="PinSize"/>・<see cref="FallbackDiameter"/>）と
/// 同じ寸法を使い、描いた範囲をタップで選べるようにする。
/// </summary>
internal static class MarkerHitTester
{
    /// <summary>ピン画像の辺（論理ピクセル）。下辺の中央が位置に合う。</summary>
    internal const double PinSize = 32;

    /// <summary>既定の印（円）の直径（論理ピクセル）。中心が位置に合う。</summary>
    internal const double FallbackDiameter = 25.6;

    /// <summary>指での操作を許すため、描いた範囲に足す余白（論理ピクセル）。</summary>
    internal const double Tolerance = 4;

    /// <summary>
    /// タップ位置に当たるマーカーのうち、最も手前（後に描くもの）の添字を返す。
    /// </summary>
    /// <param name="view">視点。大きさが確定していなければ何も当たらない</param>
    /// <param name="targets">描く順のマーカー</param>
    /// <param name="screenX">タップの X（表示面の左端から、論理ピクセル）</param>
    /// <param name="screenY">タップの Y（表示面の上端から、論理ピクセル）</param>
    /// <returns>当たったマーカーの添字。無ければ -1</returns>
    internal static int FindTopmost(MapViewState view, IReadOnlyList<MarkerHitTarget> targets, double screenX, double screenY)
    {
        ArgumentNullException.ThrowIfNull(targets);

        if (!view.HasSize || !double.IsFinite(screenX) || !double.IsFinite(screenY))
        {
            return -1;
        }

        for (var i = targets.Count - 1; i >= 0; i--)
        {
            var (x, y) = MapViewProjection.ToScreen(view, targets[i].Position);
            var dx = screenX - x;
            var dy = screenY - y;
            var hit = targets[i].IsPin
                ? Math.Abs(dx) <= (PinSize / 2) + Tolerance && dy >= -PinSize - Tolerance && dy <= Tolerance
                : (dx * dx) + (dy * dy) <= Math.Pow((FallbackDiameter / 2) + Tolerance, 2);
            if (hit)
            {
                return i;
            }
        }

        return -1;
    }
}
