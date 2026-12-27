using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.Services.PanZoom;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 地図の表示面。View と ViewModel はこの契約だけを見て、描画の型を知らない（#362）。
/// 実装は <c>SkiaAdapter</c> に置く。UI スレッドから使う（<see cref="View"/> の読み取りを除く）。
/// </summary>
internal interface IMapSurface : IDisposable
{
    /// <summary>現在の視点。任意のスレッドから読める。</summary>
    MapViewState View { get; }

    /// <summary>視点が変わったとき。</summary>
    event EventHandler? ViewChanged;

    /// <summary>
    /// 視点の中心と解像度を即座に置き換える（アニメーションなし）。UI スレッドから呼ぶ。
    /// </summary>
    /// <param name="centerX">中心の X（Web メルカトル、メートル）</param>
    /// <param name="centerY">中心の Y（Web メルカトル、メートル）</param>
    /// <param name="resolution">表示解像度（メートル／論理ピクセル）</param>
    void SetView(double centerX, double centerY, double resolution);

    /// <summary>いま地図に置いているマーカー。</summary>
    IReadOnlyList<MapMarker> Markers { get; }

    /// <summary>マーカーを 1 件だけ置き、その位置を中心にして、指定のズーム段階へ移る。</summary>
    /// <param name="marker">置くマーカー</param>
    /// <param name="zoomLevel">ズーム段階（0 起点。表示面が持つ段階の範囲に丸める）</param>
    void ShowMarker(MapMarker marker, int zoomLevel);

    /// <summary>マーカーを複数置き、すべてが収まるように視点を移す。</summary>
    void ShowMarkers(IReadOnlyList<MapMarker> markers);

    /// <summary>マーカーをすべて外す（視点は動かさない）。</summary>
    void ClearMarkers();

    /// <summary>
    /// 表示面上の位置（論理ピクセル）を、地球上の位置へ変換する。
    /// </summary>
    /// <param name="screenX">表示面の左端からの X</param>
    /// <param name="screenY">表示面の上端からの Y</param>
    /// <param name="position">変換した位置</param>
    /// <returns>変換できたとき true</returns>
    bool TryGetGeoPosition(double screenX, double screenY, out GeoPoint position);

    /// <summary>
    /// 入力によるパンを止める。矩形選択中に地図が動かないようにするために使う。拡大・縮小は、中心を基準にして受ける。
    /// <see cref="RestorePan"/> で戻す。重ねて呼んでもよい。
    /// </summary>
    void LockPan();

    /// <summary><see cref="LockPan"/> で止めたパンを戻す。止めていなければ何もしない。</summary>
    void RestorePan();

    /// <summary>
    /// ドラッグ・ピンチの 1 回分を視点へ反映する。タイルの取得は要求しない（操作の終了時に表示コントロールが行う）。
    /// UI スレッドから呼ぶ。
    /// </summary>
    /// <param name="pivot">拡大の基準（表示面の左上が原点、論理ピクセル）</param>
    /// <param name="scaleFactor">倍率の変化。正の有限値</param>
    /// <param name="translationX">X の移動量（論理ピクセル）</param>
    /// <param name="translationY">Y の移動量（論理ピクセル）</param>
    /// <param name="rotation"><paramref name="pivot"/> のまわりの回転（度。画面上で時計回りが正）。パンを止めている間は回さない</param>
    void ApplyGesture(PanZoomPoint pivot, double scaleFactor, double translationX, double translationY, double rotation = 0);

    /// <summary>
    /// ドラッグ・ピンチが終わった。直前の動きが速ければ、慣性で滑らせる。
    /// 途中でパンを止めた操作では滑らせない。UI スレッドから呼ぶ。
    /// </summary>
    void CompleteGesture();

    /// <summary>
    /// ホイールの回転で、ズームの段階を 1 つ進める（補間つき）。UI スレッドから呼ぶ。
    /// </summary>
    /// <param name="wheelDelta">回転量。正で拡大、負で縮小</param>
    /// <param name="anchor">拡大の基準（表示面の左上が原点、論理ピクセル）。パンを止めている間は中心を基準にする</param>
    void ZoomByWheel(int wheelDelta, PanZoomPoint anchor);

    /// <summary>
    /// 画面の上にする方位（度。北が 0、東が 90）まで、表示面の中心のまわりに補間つきで回す。パンを止めている間は回さない。UI スレッドから呼ぶ。
    /// </summary>
    void TurnTo(double bearing);

    /// <summary>
    /// 画面の上にする方位を、指定の角度（度。正で時計回りの方位へ）だけ補間つきで変える。補間の途中で続けて呼ぶと、行き先に足す。UI スレッドから呼ぶ。
    /// </summary>
    void TurnBy(double degrees);

    /// <summary>
    /// 見下ろす傾きを、指定の角度（度。正で遠くまで見える側へ）だけ補間つきで変える。0〜45 度に丸め、補間の途中で続けて呼ぶと、行き先に足す。パンを止めている間は変えない。UI スレッドから呼ぶ。
    /// </summary>
    void TiltBy(double degrees);

    /// <summary>北を上に、真上から見る向きへ、補間つきで戻す。パンを止めている間は戻さない。UI スレッドから呼ぶ。</summary>
    void ResetOrientation();

    /// <summary>
    /// ドラッグ 1 回分だけ、向きと傾きを補間なしで変える。終わったら <see cref="CompleteGesture"/> を呼ぶ。パンを止めている間は変えない。UI スレッドから呼ぶ。
    /// </summary>
    /// <param name="turnDegrees">画面の上にする方位に足す角度（度）</param>
    /// <param name="tiltDegrees">傾きに足す角度（度）</param>
    void ApplyOrbit(double turnDegrees, double tiltDegrees);

    /// <summary>画面の上にする方位（度）。補間で回っている途中は、回り終わる向き。UI スレッドから読む。</summary>
    double TargetBearing { get; }

    /// <summary>矩形選択の枠（対角の 2 点）を表示する。表示中なら置き換える。</summary>
    void ShowSelectionRectangle(WorldPoint corner1, WorldPoint corner2);

    /// <summary>矩形選択の枠を消す。表示していなければ何もしない。</summary>
    void ClearSelectionRectangle();

    /// <summary>
    /// 画素密度（物理ピクセル／論理ピクセル）。表示倍率が変わったときに設定する。
    /// 値が変わると、視点に応じて描き直す背景は新しい密度で描き直す。任意のスレッドから読める。UI スレッドから設定する。
    /// </summary>
    double PixelDensity { get; set; }

    /// <summary>撮影方向の扇形を描くかどうか。扇形を持つマーカーは <see cref="MapMarker.ShowsViewCone"/> で決まる。</summary>
    bool ShowsViewCones { get; set; }

    /// <summary>
    /// 表示面上の位置（論理ピクセル）のクリックが、撮影方向の扇形に当たるか。上に重なるピンと帰属表示を優先し、扇形を描いていないときは当たらない。
    /// </summary>
    bool HitsViewCone(double screenX, double screenY);

    /// <summary>背景の上に重ねる字地名の境界。重ねないときは <see langword="null"/>。重ねている間は、その出典も表示する。</summary>
    AreaBoundaryLayer? AreaBoundaries { get; set; }

    /// <summary>
    /// 背景を差し替える。表示中の背景のレイヤーを外し、新しい背景のレイヤーを最背面へ載せて、帰属表示を更新する。
    /// 古い背景の破棄は呼び出し側が行う。作成に失敗した背景で表示中の背景を壊さないよう、新しい背景を先に作ってから呼ぶ。
    /// </summary>
    /// <param name="background">この表示面が扱える背景（実装が作ったもの）</param>
    void ReplaceBackground(IMapBackground background);
}
