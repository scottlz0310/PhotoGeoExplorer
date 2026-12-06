using System;
using Microsoft.UI.Xaml;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 地図を画面に出す表示用のコントロールの契約。View（<c>MapPaneViewControl</c>）は、描画エンジン（Mapsui・自前）の型を知らず、
/// この契約だけを見る（#389）。実装は <see cref="IMapEngine"/> が作る。
/// </summary>
internal interface IMapView
{
    /// <summary>画面へ置く要素。サイズの変化を購読する対象でもある。</summary>
    FrameworkElement Element { get; }

    /// <summary>ポインタ入力を受ける要素。ポインタのイベントの購読・キャプチャ・フライアウトの基準位置に使う。</summary>
    FrameworkElement InputElement { get; }

    /// <summary>
    /// 表示する表示面。そのエンジンが作った表示面だけを受け付ける。<see langword="null"/> にすると接続を外す。
    /// </summary>
    IMapSurface? Surface { get; set; }

    /// <summary>写真マーカーがクリックされたとき（UI スレッド）。</summary>
    event EventHandler<MapMarker>? MarkerClicked;

    /// <summary>地図の表示状態（データ・視点・レイヤー）が変わったとき。アニメーション中などは UI 以外のスレッドから呼ばれる。</summary>
    event EventHandler? MapStateChanged;
}
