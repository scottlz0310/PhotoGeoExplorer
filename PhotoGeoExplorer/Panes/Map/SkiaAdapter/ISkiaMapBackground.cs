using System;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// 自前の表示面（<see cref="SkiaMapSurface"/>）が描く背景。描画は UI スレッドで、論理ピクセルの座標系へ描く。
/// </summary>
internal interface ISkiaMapBackground : IMapBackground
{
    /// <summary>
    /// 視点が同じでも、描き直しが要るとき（取得したタイルが加わったなど）。任意のスレッドから呼ばれる。
    /// </summary>
    event EventHandler? Invalidated;

    /// <summary>
    /// 背景を描く。キャンバスは、論理ピクセル（左上が原点）の座標系に拡大済み。
    /// </summary>
    /// <param name="canvas">描画先</param>
    /// <param name="view">描く視点。大きさが確定していないときは呼ばれない</param>
    /// <param name="pixelDensity">画素密度（物理ピクセル／論理ピクセル）</param>
    /// <param name="zooming">拡大・縮小や回転の操作の途中なら、その状態。タイル単位で取得する背景は、途中の階層を取得しない</param>
    void Draw(SKCanvas canvas, MapViewState view, double pixelDensity, MapZooming? zooming = null);

    /// <summary>
    /// 直前の <see cref="Draw"/> の結果が画面へ出た。<see cref="IMapBackground.FrameRendered"/> の通知などに使う。
    /// </summary>
    void OnFramePainted();
}
