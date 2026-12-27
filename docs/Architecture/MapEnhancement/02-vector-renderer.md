# 設計: ベクター地図レンダラーの統合

- 状態: 設計（PoC 未着手）
- 追跡 Issue: #293（PoC）、#295（製品統合）、#297（航空写真＋道路オーバーレイ）、#362（Mapsui 依存の境界整理。完了。§11）、#389（Mapsui からの脱却）／親: #290
- 概要・依存関係: [README.md](README.md)
- 参照: photo-map-studio `docs/development/vector-map-architecture.md`、Google ドキュメント『PhotoMapStudio / PhotoGeoExplorer ベクター地図レンダラー拡張アイデア・ロードマップ』（コード照合日 2026-10-24）

## 1. 目的と成功条件

PhotoMapStudio の SkiaSharp ベクター描画エンジンを、地図ペインの背景として使えるようにする。第一の目標は、**見た目・操作方法・応答性を保ったまま、スタイル・レイヤー合成・道路形状の利用を拡張しやすくすること**である。生活道路名の優先表示（撮影地点が「どの道路沿いか」を一目で分かる地図）は、その拡張性の上で実現する成果と位置づける。

**成功条件は「利用者が変化にほぼ気づかない」こと**である。パン・ズームの追従、写真選択時の地図移動、初回表示、再訪時の表示が現行から退行しないことを、採用の前提にする。自由度が上がることだけを理由に、退行を受け入れない。

比較の基準は 2 つあり、混同しない。

| 観点 | 基準 |
|---|---|
| 見た目・性能 | 現行の PhotoGeoExplorer |
| 道路表現・ラベル処理の実装品質 | PhotoMapStudio |

PhotoMapStudio の静止画向けの計測値（1 枚あたりの描画時間など）は、対話操作での達成値として流用しない。

## 2. 現状と再利用する資産

### PhotoGeoExplorer 側の接続点

- `MapPaneService` が背景（`IMapBackground`。ラスタは `RasterMapBackground`）を作り、`MapPaneViewModel` が背景の切り替え（`SwitchTileSource`）と写真マーカーの `MemoryLayer` を管理する。
- `MapsuiMapImageRenderer` が `MapRenderer.RenderToBitmapStream` で PNG を保存する。保存に使うレイヤーは、背景の `CreateExportLayersAsync` が返す保存用レイヤーと、写真マーカーなど背景以外のレイヤーを `MapExportLayers.Compose` で合成して渡す。
- 背景は `IMapBackground`（#295 の PR ① で導入）で扱い、`IMapPaneService` と `MapPaneViewModel` は背景の種類（ラスタ・ベクター）を知らない。

### PhotoMapStudio 側の資産（`PhotoMapStudio.Core/Tiles/Vector`）

| 資産 | 役割 | SkiaSharp 依存 |
|---|---|---|
| `IVectorTileSource`、`OpenFreeMapTileSource`、`GsiVectorTileSource`、`Pmtiles/*`、`CachedVectorTileSource` | MVT の取得とディスクキャッシュ | なし |
| `VectorTileDecoder`、`VectorTileModel` | MVT のデコード | なし |
| `IVectorMapStyle`、`OpenMapTilesStyle`、`GsiVectorStyle`、`OpenMapTilesRoadSymbols` | スキーマ解釈とスタイル | あり |
| `VectorMapRenderer`、`LabelCollisionGrid`、`PathLabelRenderer` | 表示範囲全体への描画、ラベルの衝突判定、道路沿いラベル | あり |

### そのままでは足りない点

- `IVectorMapRenderer.RenderToCanvasAsync` は**整数ズーム**（`int zoom`）と中心座標・幅・高さを取る。Mapsui は連続的な解像度（m/px）で表示するため、取得ズーム（整数）と表示倍率（連続）を分けた入口が要る。
- 静止画の一括生成向けの設計で、描画の途中キャンセル、デコード済みモデルのキャッシュ、DPI の指定がない。
- 道路名を地名・施設名より優先し POI を間引く、PhotoGeoExplorer 向けのスタイル調整がない。

## 3. アーキテクチャ: 表示範囲単位の非同期描画

256×256 のタイル画像に分割して描くと、ラベルがタイル境界で切れる。これを避けるため、**表示範囲全体を 1 枚の画像として背景スレッドで描き、操作中は直前の画像を地理座標に合わせて変形表示する**。

```mermaid
sequenceDiagram
    participant V as Mapsui Viewport
    participant C as ViewExtentRenderCoordinator
    participant R as VectorMapRenderer（背景スレッド）
    participant L as ViewExtentImageLayer

    V->>C: ビューポート変更
    C->>C: 要求を集約（未着手の古い要求を置換、世代番号を採番）
    C->>R: RenderRequest（不変スナップショット）
    Note over L: 操作中は直前の画像を地理範囲に合わせて変形表示
    R-->>C: 確定画像（世代番号つき）
    C->>C: 最新世代でなければ破棄
    C->>L: UI スレッドで画像を交換、旧画像を解放
```

### 3.1 描画要求（`VectorRenderRequest`）

不変のレコードとして、次を持つ。

- 中心座標、表示解像度（m/px）、画面サイズ（論理ピクセル）、DPI 倍率
- ソース（OpenFreeMap／地理院）とスタイルの版
- 世代番号

取得ズームは解像度から決める整数、表示倍率は連続値として分ける。操作後は表示倍率と物理ピクセル寸法に合わせて描き直すため、ベクターの過拡大でも線と文字が鮮明になる。

### 3.2 実行制御（`ViewExtentRenderCoordinator`）

- 同時に走る描画は 1 つ。待ち行列は持たず、**未着手の要求は最新の 1 件で置き換える**。
- **実行中の描画は、原則として最後まで走らせる。** 新しい要求のたびにキャンセルすると、連続したパン・ズームの間は確定描画が一度も完了せず、直前画像が表示範囲から外れて背景が白紙になる。完了した画像は最新の要求とは少しずれるが、地理範囲に合わせて配置するので位置は正しく、直前画像として使える。
- 実行中の描画をキャンセルするのは、結果が使えないと分かっている場合だけにする: ソース・スタイルの切り替え、レイヤーの破棄、実行中の描画範囲が現在の表示範囲と重ならなくなった場合、取得ズームが変わった場合。描画の主要ループ（レイヤー・フィーチャー単位）でキャンセルを確認する。
- この方針（完走させる／キャンセルする条件）は P2 で連続操作の計測をして確定する。
- 完了した画像は世代番号を照合し、最新でなければ破棄する（古い画像への巻き戻りを防ぐ）。
- 画像の交換は UI スレッドへ移す（`PhotoGeoExplorer.Core` のコーディネーターは UI への受け渡しを関数で受け取り、アプリ側が `IUiDispatcher` を渡す）。
- **スレッド**: `Submit` は任意のスレッドから呼べ、破棄後も例外を投げない。Mapsui は**アニメーション中（ホイールズームなど）の `Navigator.ViewportChanged` を UI スレッド以外で発火する**ため、視点を受けるコードはハンドラ内で XAML（`XamlRoot`・`GetPixelDensity()`）に触れない。ピクセル密度は UI スレッドで取得してキャッシュする。PoC で、ハンドラが `GetPixelDensity()` を呼んで `COMException 0x8001010E`（スレッド違い）となり、Mapsui のアニメーションが 1 フレーム目で中断して回復しなかった（#295 の条件①）。
- 描画は 1 つずつ逐次に走るので、結果は世代の昇順に届く。最新の要求と互換でない・範囲が重ならない古い結果は破棄する（世代の大小の照合は不要）。描画の失敗はキャンセルと区別し、必ず通知する（コーディネーターがキャンセルを要求していないのに届いた `OperationCanceledException`、たとえば描画側の独自のタイムアウトは、失敗として通知する）。結果の使用可否は、描画の完了時と、UI へ反映する直前の 2 回、最新の要求と照合する（UI の待機中にも要求は変わるため）。
- **画像の所有権**: `SKImage` は参照カウントつきのホルダーで持つ。描画する側（Mapsui のスタイルレンダラー、PNG 保存）は描画の間だけ参照を取得し、終わったら返す。交換で外れた画像は、参照がすべて返ってから `Dispose` する。Mapsui の描画が UI スレッド以外で走る構成でも、解放済みの画像を描かないようにするため。交換の直後に無条件で `Dispose` しない。
- このクラスは Mapsui にも WinUI にも依存させず、単体テストで順序・キャンセル・世代を検証できるようにする。

### 3.3 Mapsui への注入（`ViewExtentImageLayer`）

- 第 1 候補: 専用レイヤー（1 フィーチャー＝「画像＋その地理範囲」）と、カスタムスタイルレンダラーで `SKImage` を地理範囲の画面矩形へ描く。エンコードを挟まず、Mapsui がビューポート変換を行うので、操作中の「直前画像の追従」がレイヤーの通常描画として成立する。`RenderToBitmapStream`（PNG 保存）にも同じ経路で乗る。
- 比較案: Mapsui の `RasterFeature`（エンコード済み画像＋範囲）。実装は少ないが、交換のたびに PNG エンコード・デコードが入る。
- PoC P1 で両方を実装して確定描画から表示までの時間を測り、第 1 候補が Mapsui 5.1 の公開 API で成立しない、または差が無視できる場合は比較案を採る。
- 写真マーカーの `MemoryLayer` は現行のまま上に重ねる（ピンは Mapsui が描くので、位置の一致は範囲の正しさだけで決まる）。

### 3.4 キャッシュ

| 層 | 内容 | 鍵 | 方針 |
|---|---|---|---|
| MVT バイト列 | 取得したタイル | ソース識別子・版・z/x/y | PhotoMapStudio のディスクキャッシュ（保持期間・容量上限・LRU）をそのまま使う |
| デコード済みモデル | `VectorTileModel` | 上に同じ | メモリ上の容量制限つき LRU（新設） |
| 表示用画像 | 確定画像 | 範囲・倍率・DPI・スタイル版 | 直前の 1 枚だけ保持（タイル単位の画像キャッシュは持たない） |

### 3.5 ラベルの安定性

現行の `VectorMapRenderer` は、描画のたびに衝突判定を作り直す。対話操作では、パンのたびにラベルの位置が飛ぶ、表示が出入りする、という見え方になりうる。PoC で録画して観察し、問題になる場合だけ配置の継続性（前回の配置を優先する等）を改善する。

余白つきの描画（表示範囲より広く描いて、パン時の再描画を減らす）は、描画範囲とメモリへの効果を測ってから採否を決める。

### 3.6 先行取得

第 1 段階では表示範囲に必要なタイルだけを取得する。外周の先行取得は、応答性の計測（P2）で必要と分かった場合の第 2 段階とし、配信元の取得制限・並列数・キャンセルを守る。

### 3.7 PNG 保存

保存時のビューポートと `pixelDensity` で確定描画を 1 回行い、**保存専用のレイヤー**に入れて `RenderToBitmapStream` へ渡す。操作中の変形表示（低解像度）のまま保存しない。

- 表示中のレイヤーには触らない。保存用の画像を表示中のレイヤーへ設定すると、画面が一瞬ずれた表示になり、コーディネーターの交換・解放と競合する。
- `MapsuiMapImageRenderer` は、`map.Layers` ではなく、呼び出し側が渡すレイヤーのリスト（保存用の背景レイヤー［`IMapBackground.CreateExportLayersAsync` の戻り値］＋写真マーカーなど背景以外のレイヤー）を描く。合成は `MapExportLayers.Compose`、呼び出しは `MapPaneViewModel.CaptureMapImageAsync`。ラスタの背景は表示中のレイヤーをそのまま返す（破棄しない）。
- 保存用のレイヤーと画像は、保存が終わったら破棄する。
- 背景とピンは同じビューポートのスナップショットから描くので、古い背景と新しいピンが混在しない。

### 3.8 型契約の整理

`IMapPaneService` の `TileLayer` 固定を外し、背景を次の抽象で扱う。

```csharp
internal interface IMapBackground : IDisposable
{
    IReadOnlyList<ILayer> Layers { get; }   // 下から順。ラスタ・ベクター単体は 1 要素
    string AttributionText { get; }

    // 表示に必要な読み込み・描画の待機中か。待機中は PNG を保存できない。View は背景の種類を問わずこれで保存可否を決める。
    bool IsBusy { get; }
    event EventHandler? BusyChanged;   // 任意のスレッドから呼ばれる

    // PNG 保存用。ラスタは Layers をそのまま返す。ベクターは保存用に確定描画した別レイヤーを返す。
    Task<IMapExportLayers> CreateExportLayersAsync(Viewport viewport, float pixelDensity, CancellationToken ct);
}

internal interface IMapExportLayers : IDisposable
{
    IReadOnlyList<ILayer> Layers { get; }   // 保存用の背景レイヤー（下から順）。保存後に破棄する
}
```

レイヤーは最初から複数を前提にする。航空写真＋道路オーバーレイ（§9）は 2 層になるため、単一レイヤーの契約で始めると `MapPaneViewModel`・PNG 保存・破棄処理を後で作り直すことになる。

> **#362 による見直し（§11）**: この契約は `ILayer`・`Mapsui.Map`・`Viewport` を `IMapBackground` の外へ出している。Mapsui を脱却する際の手戻りを避けるため、§11.4 で、Mapsui の型を `Panes/Map/Mapsui/` の中へ閉じ込める契約へ置き換える（実装は #297 の前）。ここの記述は、#295 時点の実装の説明として残す。

この整理は [01](01-mapbox-satellite.md) の `MapBackgroundRequest` と合わせて行い、`MapPaneViewModel` はラスタ／ベクターの違いを知らない状態にする。

実装: #295 の PR ①（ラスタのみ・挙動不変）。ラスタは `RasterMapBackground`（`TileLayer` を 1 枚包み、`TileLayer.Busy` を `IsBusy` として転送する）。ベクターは PR ③ の `VectorMapBackground`（§3.9）。

### 3.9 ベクター背景（`VectorMapBackground`。#295 の PR ③）

`IMapBackground` のベクター実装。`PhotoMapStudio.Rendering`（NuGet）の `IVectorMapRenderer.RenderViewAsync` を、`ViewExtentRenderCoordinator`（§3.2）と `ViewExtentImageLayer`（§3.3）につなぐ。

- **描画要求の変換**: `ViewExtentRequest`（Mapsui の中心［m］・解像度［m/論理ピクセル］・論理寸法・密度）を、`VectorViewRequest`（緯度経度・連続ズーム・物理ピクセル寸法）へ変換する。変換式は Core の `WebMercator` に集約する（ズームは `log2(ZoomZeroResolution × 密度 / 解像度)`。画像寸法は `ViewExtentRequest` が丸めた値を使い、配置［§3.3］と食い違わせない）。帯の数は `Math.Clamp(ProcessorCount, 1, 8)`、注記は並列。**画素密度は `VectorViewRequest.PixelRatio` にも渡す**（#359。`PhotoMapStudio.Rendering` 0.3.0 以降）。スタイルの大きさ（文字 11 px・縁取り・点・盾・線幅。道路幅は `幅 × ZoomScale(整数ズーム)`）は物理ピクセルで決まるため、伝えないと、密度が高いほど画面上（論理ピクセル）で小さくなる（実測: POI 名は OSM 比で 100% が 1.10、150% が 0.74、200% が 0.58。国道の帯の幅は 100% の 25.0 DIP から 175% の 14.3 DIP へ細くなり、ズーム 19 の境界の 200% で 21.5 DIP へ段差状に太くなる）。伝えると、レンダラーがスタイルの判定・位置・衝突判定の範囲を論理ピクセルで扱い、キャンバスを密度倍に拡大して描くため、文字・道路幅が全倍率で DIP 一定になる（実測: POI 名は 100〜200% で約 10.7 DIP、国道の帯は約 25.5 DIP）。`Zoom` と画像寸法は従来どおり物理ピクセルで渡し、取得するタイルの集合は密度に依らない。
- **接続**: 視点の監視と最初の描画要求は `Attach(Map, Func<double> getPixelDensity)` で始める（1 回だけ）。視点の通知は UI スレッド以外から来るため（§3.2）、密度は呼び出し側が渡す取得関数で読み、ハンドラは XAML に触らない。
- **欠落タイル**: 表示は欠けたタイルを許して取得できた分を描き、欠けた状態になったとき・戻ったときだけログに残す（白地のまま気づかれないのを避ける）。**PNG 保存は欠落を許さない**（描画エンジンが例外にし、欠けた地図を黙って書き出さない）。描画の失敗は握りつぶさずログへ出し、以後の描画は続ける。
- **エンジンの組み立て**: `TileVectorMapRenderer` が通信・ディスクキャッシュ（`Cache\Tiles\OpenFreeMapVector`。ラスタと同じくタイルのキャッシュのルートの下に背景ごとのディレクトリを置く。道路名の `Cache\RoadTiles` とは別。容量はパッケージの既定）・配信元ごとのスタイル（OpenFreeMap は `OpenMapTilesStyle`、地理院は `GsiVectorStyle`）・デコード済みタイルのキャッシュ（128MB 固定）を所有する。破棄は進行中の描画が終わってから行う。
- **道路名優先の背景（#352。2026-12-06）**: 背景カタログの `OpenFreeMapRoadNames`（列挙値 10。`settings.json` には文字列 `"openFreeMapRoadNames"` で保存される）。`MapBackgroundDescriptor.RoadNamePriority` が真のとき、`TileVectorMapRenderer` が `OpenMapTilesStyle(OpenMapTilesStyleProfile.RoadNamePriority)` を作る（`PhotoMapStudio.Rendering` 0.6.0）。タイルの配信元とキャッシュは `OpenFreeMapVector` と共有する（`MapsuiMapFactory.GetVectorTileSource`）。道路名は secondary 以下を 1 ズーム低い所から出し、飲食・買い物・宿泊・文化・公園運動・その他の施設名をズーム 17 以降に絞る（交通・駐車場・医療・教育は変えない）。注記を置く順序、面・線、配色は変えない。
- **既定の背景（#352 項目 3。2026-12-06）**: 新規インストール・設定の未保存・設定のリセット・無効な背景（トークンのない Mapbox、無効にした国内向け）の代替の背景を、「OpenFreeMap（ベクター地図・道路名優先）」にした。値は `AppSettings.DefaultMapTileSource` の 1 か所で、`MapBackgroundCatalog.Default`・各 ViewModel の初期値・`MapViewStatus.Empty` が参照する。保存済みの `mapTileSource` は変えない。現行の OSM ラスタと通常のベクターは、選択式で残す。判断の根拠は、同日の評価（見た目・描画時間・通信量。資料は Dropbox の `asset/issue-352-default-vector/`）と、OpenFreeMap の利用条件（無料・登録と API キーが不要・商用可・帰属表示が必須・SLA なし）。評価の要点: 確定描画のウォーム中央値は z16 以上で 61〜179 ms（都心の z15 だけ 245〜267 ms で、補助目標の 200 ms を超える）、初回表示の通信量は都心でラスタの約 2〜4 倍・地方は同程度（ベクターは z14 の 1 枚が z14〜z20 を覆うため、同じ街を見続けると再取得は少ない。この点は計算による推定）。
- **帰属表示**: 「OpenFreeMap © OpenMapTiles Data from OpenStreetMap」を、項目ごとのリンクで示す（`MapBackgroundCatalog.Get(MapTileSourceType.OpenFreeMapVector).AttributionLinks`）。
- **接続（#295 の PR ④-1）**: `MapTileSourceType.OpenFreeMapVector`（設定の保存値は 3）を追加し、設定の選択肢に出す。**既定は現行ラスタのまま**。`MapPaneService.CreateBackground` が、背景の種類で `RasterMapBackground` と `VectorMapBackground` を作り分ける（ベクターは `MapBackgroundRequest.TryPostToUi` が必須）。`Attach` と `OnPixelDensityChanged` は `IMapBackground` に上げた（背景を作る時点では `Map` がまだ無く、ラスタは何もしない）。`MapPaneViewModel` は背景を地図へ載せた後に `Attach` を呼び、密度は View から受けて保持する。
- **ズームの段階（解像度の一覧）**: Mapsui はズームの段階をタイルレイヤーのスキーマから得る。ベクター背景のレイヤーにはスキーマが無く、一覧が空だと、写真を選んだときの `ZoomToLevel`（`MapMarkerPresenter` は `Resolutions` が空だと呼ばない）が効かず、視点の解像度が 0 のまま**何も描かれない**。`Attach` で `Navigator.OverrideResolutions` に 0〜19（現行の既定 OpenStreetMap のラスタと同じ上限。値は Core の `WebMercator.ZoomLevelResolutions`）を与え、破棄で（自分が設定した値のときだけ）戻す。**ズームの上下限（`OverrideZoomBounds`）も同様に明示する**: レイヤーからは決まらず（ベクター背景のレイヤーの範囲は直前に描いた 1 枚で、描画の前は何も無い）、与えないとホイール・ピンチで際限なく拡大・縮小できる（実機でユーザーが指摘）。値は Mapsui がタイルレイヤーのスキーマの解像度から導く値（最小＝最後の段階の半分、最大＝最初の段階）と同じにして、ラスタと操作の範囲を揃える。**ズームの段階が空で解像度が 0 になる不具合は単体テストでは見つからず、#295 の PR ④-1 の実機確認（この PC でベクターを選んで写真を選択）で初めて分かった。** PoC のハーネスは `OverrideResolutions` を与えていたため、PoC では起きなかった。
- **パンの範囲**: ズームの上下限と同じく、パンの範囲（`PanBounds`）も Mapsui がレイヤーの範囲から自動で決める。ベクター背景のレイヤーの範囲は直前に描いた 1 枚（＝表示範囲）なので、**実行中に背景を切り替えた後は、パンできる範囲が視点の中心の 1 点（Min = Max）になり、パンできなくなる**（実機で確認。起動直後にベクターを選んだ場合は範囲が空で、パンできる）。`Attach` で `Navigator.OverridePanBounds` に世界全体（Core の `WebMercator.HalfWorldExtent`）を与え、破棄で（自分が設定した値のときだけ）戻す。背景を入れ替える順序（新旧の `Attach`・`Dispose`）で、新しい背景の設定を消さないよう、値はインスタンスごとに持つ。
- **画素密度の更新**: 密度は XAML（`XamlRoot.RasterizationScale`）からしか分からず、視点の通知は UI スレッド以外から来る。そのため View が読み込み時と `XamlRoot.Changed`（別の表示倍率のモニターへ動かした場合など）で `MapPaneViewModel.UpdatePixelDensity` を呼び、ViewModel が値を保持して背景へ取得関数で渡す。値が変わったときだけ背景へ伝え、ベクターは新しい密度で描き直す。無効な値（非有限・0 以下）は無視する。**密度は必ず `XamlRoot.RasterizationScale` から読み、Mapsui の `MapControl.GetPixelDensity()` は使わない**（後者は `SKXamlCanvas.CanvasSize.Width / ActualWidth` で、表示倍率の変更の直後は 2 つの値の更新が追いつかず古い値や中途半端な比になり、その後も訂正されない。実行中に倍率を変えると、変更前の密度で描かれたままになった。#358）。再発は `PixelDensitySourceTests` が防ぐ。画像保存の密度も同じ取得元を使う。
- **事前デコード（#295 の PR ④-2）**: 操作が止まって 120 ms 後に、視点の中心を囲む 2×2 枚のタイルを、描画せずに取得・デコードしてデコード済みキャッシュへ入れる。ズームアウトで未見の隣のタイルが必要になったとき、描画の中でデコードする（密集市街地で 1 枚 30 ms 以上）のを避ける（PoC の結果。キャッシュ 128MB が前提で、64MB は追い出しで効果が半減する）。描画エンジン側は `PhotoMapStudio.Rendering` 0.2.0 の `IVectorMapPrefetcher.PrefetchAsync`（photo-map-studio #138）で、`TileVectorMapRenderer` が `RenderViewAsync` と同じ破棄の管理（進行中の呼び出しが終わってから資源を解放）で提供する。呼ぶ時機は Core の `ViewExtentPrefetchScheduler`（Mapsui 非依存）が決める。
- **使うレイヤーだけのデコード（#418。2026-12-26）**: `PhotoMapStudio.Tiles` 0.2.0 は、地物をレイヤーが使われたときに読む。それまでは z14 で描かない建物・番地なども読み、東京 z14 の 1 画面（タイル 15 枚）が約 225 MB と数えられてキャッシュ 128 MB に収まらず、描き直すたびにデコードしていた（384 ms）。変更後は約 78 MB で、描き直しは 47 ms（i7-12700K、1532×857、150%、線の間引きを含む）。事前デコードは、これまでどおり全レイヤーを読む。
- **低いズームの線の間引き（#418。2026-12-26）**: `PhotoMapStudio.Rendering` 0.9.0 は、ズーム 14 以下で、地下鉄などのトンネル（`class=transit`）と歩道・自転車道を描かない。`class=rail` のトンネルは、省くと山間部で鉄道が途切れて見えるため、描き続ける。
  - 描画が実行中の間は始めない（描画と CPU を取り合う）。終わるまで待ち時間ごとに確認し直す。
  - 直前に済ませた 2×2 枚と同じなら繰り返さない。重複は、中心のタイルではなく**先読みする 2×2 の起点（取得ズームと `floor(中心のタイル座標 − 0.5)`）**で判定する（描画エンジンは中心の属するタイルと最も近い隣を選ぶため、中心が同じタイルの中でも半タイルを越えると対象が変わる）。新しい視点が来たら、実行中の事前デコードを取り消し、取り消されたものは済んだことにしない。
  - 失敗は `AppLog` に記録する（最適化なので、失敗しても描画の中で取得・デコードされ、表示は損なわれない）。同じ 2×2 で失敗し続けて記録があふれないよう、2×2 が変わるまで再試行しない。
- **ウォームアップは入れていない**: PoC の起動時ウォームアップ（別地点の 256×256 を z16・z18 で描いて JIT・フォント・スレッドプールの一回限りのコストを先に払う。最初のジャンプで約 15〜30 ms）は、製品では実タイルの通信になる。`Attach` の時点の視点は既定位置で、写真の位置ではないため、「今の視点の中心」で行っても意味のあるタイルにならず、固定地点への通信になる。`Attach` で行う最初の描画が、すでに一部の一回限りのコストを払う。実機で最初のジャンプの遅さを測ってから、必要なら別の方法（通信しない合成タイルなど）を検討する（PR ④-3）。
- **実機の実測（2026-11-18、#295 ④-3。この PC・OpenFreeMap の実通信・表示倍率 150%・地図ペイン 1532×857 px）**: 最初の描画（アプリ起動後の最初の写真選択）は約 1.3 秒、その後の遠距離ジャンプ（未取得のタイルを通信で取得）は 210〜318 ms、取得済みの場所へ戻ると約 110 ms。ズームアウトは、先読みした 2×2 の範囲内なら 25〜90 ms、範囲を超えて未取得のタイルが多く要る大きなズームアウトでは 0.5〜2.4 秒（通信が支配的）。先読みは未取得の場合 266〜508 ms、取得済みなら 1〜47 ms。最初の描画の約 1 秒が一回限りのコスト（初回の通信接続・TileJSON の取得・初回の JIT。curl の計測で、初回接続は約 0.46 秒、2 回目は約 0.14 秒）。PoC の「確定描画 100 ms 以下」は、保存済みのタイルを使った値で、通信するタイルを含む実運用の値ではない。
- **実機で確認済み（2026-11-18、自動操作）**: ベクターの選択と表示・写真ピン、帰属表示、ホイールズームの完走（ズームレベル 20 から 12 まで）、PNG 保存（欠落なし・ピンと帰属表示つき）、設定でのラスタ⇄ベクターの切り替え（双方向）、遠距離ジャンプ、事前デコード。ホイール・パン・ピンの中心・上下限は、ユーザーが 2026-11-17 に確認済み。
- **未確認（ユーザー確認待ち）**: 見た目とラベルの比較（ラスタとの差）、表示倍率の違うモニター間の移動、通信を切ったときの表示・PNG 保存、先読みの効果の A/B 計測（先読みを無効にした実行との比較。開発ビルドの再起動が要る）。ヘルプ・プライバシーポリシー・手動テスト項目は、④-3 の PR で追記した。

## 4. スタイル方針

- **初期導入は、現行に近い見た目を基準にする。** 名称の密度や優先順位を大きく変える表現は、別のスタイルプロファイル（後続の変更）として評価する。エンジンの置換とスタイルの変更を同時に行わない。
- 現行のラスタ（OSM Carto）と MVT（OpenMapTiles）では配信される内容が違う。見た目の差を評価するときは、**配信データの違いによる差**と**描画エンジンの違いによる差**を分ける。
- 配置の優先順は、経路番号の盾（高速・国道・都道府県道）→ 道路名 → 地名・施設名。PhotoMapStudio の順序と衝突回避を維持する。
- 道路名優先のプロファイル（後続）: 生活道路（`minor`・`service`）の名称を低いズームから出し、POI の密度を下げる。表示できる名称は取得元のデータに依存する。取得元の最大ズームを超えて拡大しても、情報量は増えない。
- スタイルの差分は `OpenMapTilesStyle` のオプション（プロファイル）として持たせ、PhotoMapStudio の既定の見た目は変えない。
- PoC では、既存のスタイルを保ったまま道路名の優先順位またはレイヤー構成を変える小さな実証を行い、拡張性が実際に上がることを確認する。

## 5. 実装の共有方法

- **PoC（#293）**: スパイクブランチで PhotoMapStudio の `Tiles/Vector` を一時的に取り込む。このブランチは `main` へマージしない。手順書・基準値・計測結果などの成果物（`docs/Architecture/MapEnhancement/poc/`）は、取り込んだコードを含まない別ブランチの PR で `main` へ入れる。
- **製品統合（#295）**: PhotoMapStudio 側でライブラリを切り出して NuGet パッケージにし、PhotoGeoExplorer は `PackageReference` で使う。共有の形は操作 PoC が成立してから確定する（PoC の前に抽出作業を始めない）。
  - 取得・デコード層（SkiaSharp 非依存）と描画層（SkiaSharp 依存）を別パッケージにする。最寄り道路名（[03](03-location-info.md)）は前者だけで足りる。
  - コピーでの二重保守、サブモジュール（Core 全体と不要な依存を引き込む）は採らない。
  - **取得・デコード層のパッケージ化は、描画の採否と独立に進める。** #296（最寄り道路名）の着手時に photo-map-studio へ起票する。#293 が「不採用」でも行う。
  - 描画層のパッケージ化は、#293 の採否が「採用」になった時点で photo-map-studio に起票する。

## 6. 依存関係の方針

- SkiaSharp を継続利用する。PhotoGeoExplorer は Mapsui.Rendering.Skia と PNG 保存で既に Skia に依存しており、ImageSharp.Drawing へ移してもネイティブ依存はなくならない。
- **SkiaSharp の版**: PhotoMapStudio は 4.x、Mapsui 5.1.0 は自身の依存する版を持つ。同一プロセスでは 1 つの版に統一されるので、P1 の最初に「解決後の版で Mapsui の描画と PNG 保存が動くこと」を確認する。動かない場合はダウングレードせず、Mapsui の対応版を待つ（PoC は保留）。
  - 確認済み（#293 の関門）。製品では、`SkiaSharp`・`SkiaSharp.Views.WinUI`・`SkiaSharp.HarfBuzz`・`SkiaSharp.NativeAssets.WinUI`・`SkiaSharp.NativeAssets.Win32` を `PhotoGeoExplorer.csproj` で `PhotoMapStudio.Rendering` と同じ版（4.156.0）に明示する（#295 の PR ③）。Renovate の共有プリセットは NuGet の更新を種別ごとに 1 グループへまとめるため、これらは同時に上がる。Mapsui 側の推移的な `SkiaSharp.NativeAssets.Linux` は 3.119.2 のまま残るが、Windows 専用のため読み込まれない。

## 7. PoC 計画（#293）

PoC の主題は、**見た目と操作性能をほぼ変えずに、描画内部の自由度・拡張性を高められるか**である。最初に、Mapsui 上で表示範囲画像を地理的に正しく配置できるかを確認する。

### 7.1 段階

| 段階 | 内容 | 完了の判定 |
|---|---|---|
| P0 比較基準の固定 | 現行版と PoC のコミット、端末、画面範囲・寸法、DPI、写真選択、パン・ズームの操作手順、キャッシュ条件を固定し、基準画像・操作録画・性能値を採取する。PhotoMapStudio の保存 MVT と基準画像、利用するコミットも固定する | 手順書と基準値が `docs/Architecture/MapEnhancement/poc/` にあり、**許容差が決まっている** |
| P1 オフライン操作 | 保存済み MVT で、Mapsui の中心・解像度に合わせた表示範囲画像を描いて配置する。SkiaSharp の版整合、注入方式の比較もここで行う | パン・連続ズーム・リサイズ・DPI 切り替え・複数ピンで、ピンと背景の位置が一致する |
| P2 応答性 | 背景スレッド描画、要求の集約、世代管理、デコード済みキャッシュを足す | 高速な連続操作、描画中のソース切り替え、画面終了で、古い結果が反映されない |
| P3 通信と既存機能 | 実タイルの取得、失敗・欠落・キャンセル、OSM／航空写真への切り替え、PNG 保存 | 保存した PNG に背景・ピン・出典が含まれ、古い背景と新しいピンが混在しない |

P0 の成果物（手順・基準値・基準画像・許容差）は [poc/README.md](poc/README.md)、P1（注入方式の比較と位置の整合）の結果は [poc/p1/README.md](poc/p1/README.md)。

**PoC に含めないもの**: ImageSharp への移植、航空写真への道路の重ね合わせ、最寄り道路の検索、すべての取得元への対応。初期は OpenMapTiles 系の保存データで進め、成立後に地理院 PMTiles などを足す。

### 7.2 計測条件

- 記録するもの: Windows・CPU・GPU・アーキテクチャ、DPI、物理描画寸法、データ範囲、ソースのコミット、キャッシュの状態
- 対象の場所: 住宅地と郊外の境界、密集市街地、タイル境界
- 寸法と DPI: 800×600 と実際のペイン寸法、100%・150%・200%
- ズーム: z15〜19 と連続倍率
- 現行版と PoC を同じ条件で複数回測り、通常の測定ばらつきを見たうえで差分を評価する
- 現行のラスタと MVT で配信内容が違うため、**描画だけの比較**と**通信を含む比較**を分ける

### 7.3 採否の判断基準

**基準は現行版との差分である。** 下の数値は補助的な暫定目標で、現行より遅くなることを許す根拠にしない。許容差は、P0 の基準計測のあと、採否を判定する前に決める。

| 項目 | 基準 |
|---|---|
| 入力追従 | フレーム時間の p50／p95、長い停止、入力から画面反映までの遅延を現行と比較する。60fps 相当（約 16.7ms/フレーム）は補助目標。**目標値以内でも、現行より体感できる退行があれば不合格** |
| 確定描画 | 初回表示・ウォーム時・再訪時・操作停止後に鮮明な画像が出るまでの時間を、p50／p95 で現行と比較する。ウォーム時 p95 200ms 以下は補助目標（現行がより速い場合に 200ms まで遅くなってよい、という意味ではない）。通信待ちと描画時間を分ける。**直前画像の追従表示だけで合格にしない** |
| 処理内訳 | 取得、デコード、線・面の描画、ラベル配置、画像の転送・反映を別々に測る。要求数、破棄した旧要求、キャッシュ命中率、CPU、ピーク・定常メモリ、ネイティブ画像の解放を記録する |
| 他機能への影響 | 背景スレッドの描画が、写真一覧・サムネイル・プレビューを遅くしない |
| 正しさ | ピン位置のずれ、古い結果への巻き戻り、意図しない白紙化、繰り返し操作でのメモリの単調増加がない。PNG 保存が正しい |
| 品質 | 現行に近い見た目。道路名の折れ線追従・境界付近の配置を基準画像と比較する。ラベルの出入り・位置飛びを録画で評価する |
| 拡張性 | 既存のスタイルを保ったまま、道路名の優先順位またはレイヤー構成を変える小さな実証ができる |

採用の条件は、現行に近い見た目、体感上の性能の非退行、位置の整合、PNG 保存を満たし、拡張性の実証ができること。遅い場合は計測に沿って改善する（デコードの再利用、要求の集約、配置処理など）。改善できなければ方式を見直す。ImageSharp への移植を、性能問題の自動的な解決策として扱わない。

### 7.4 成果物

- 再現できる操作 PoC
- 固定データによる基準画像と操作録画
- 性能・メモリの計測表
- Mapsui への接続方式と制約
- 次の実装単位の提案

結果は #293 に記録し、「採用／条件つき採用／不採用」を決める。不採用の場合、#295・#297 は閉じる。取得・デコード層の共有（道路名サジェスト用）は、描画の採否と切り離して進める（§5）。

## 8. 製品統合（#295）の範囲

- `MapTileSourceType` に `OpenFreeMapVector`（必要なら `GsiVector`。#295 の PR ④-1 で `OpenFreeMapVector` を追加済み）を追加し、設定の選択肢に出す。**最初のリリースは選択式で、既定は現行ラスタのままだった。目標だった既定のベクター化は、#352 項目 3 で「OpenFreeMap（ベクター地図・道路名優先）」を既定にして実施した（2026-12-06。§3.9）。現行の OSM ラスタは選択式で残す**。
- 初期のスタイルは現行に近い見た目にする。道路名優先のプロファイルは、エンジンの統合が済んでから、選べるスタイルとして別の PR で追加する（§4）。
- 描画・取得の失敗時の表示（部分的に取得できない、オフライン）。失敗を隠して別の背景へ自動で切り替えない。
- 帰属表示（OSM、OpenFreeMap、国土地理院）を画面と PNG に出す。
- ベクタータイルのキャッシュ設定（容量上限）を設定画面に出すかを決める。
- テスト: `ViewExtentRenderCoordinator` の順序・キャンセル・世代（パラメータ化）、E2E は背景切り替えとピン表示の非退行。

## 9. 将来拡張: 航空写真＋道路ベクターの透過オーバーレイ（#297）

航空写真（Esri／Mapbox）の上に、道路の芯線と道路名ラベル（白フチつき）だけを透過で重ねる表示モード。

- 背景を透過でクリアし、面ポリゴンを描かず、道路線とラベルだけを描くスタイルプロファイルを足す。
- 航空写真と同じビューポート・倍率・DPI で描き、PNG 保存でも両方を合成する。
- 構成は「ラスタ ＋ 透過ベクター」の 2 層になる。**§3.8 の `IMapBackground.Layers`（`ILayer` の配列）に 2 要素を入れる設計は取り下げる**。Mapsui の型の上に 2 層を載せると、Mapsui を脱却する際に最も手戻りが大きいため（#362）。代わりに §11.4 の背景カタログで「合成（ラスタ＋透過ベクター）」を 1 つの背景として定義し、Mapsui 上では `ILayer` 2 層、自前の表示面では 1 つのキャンバスへの 2 回描画として、実装側で吸収する。
- **着手は #362（§11）の境界整理の後**とする（#297 の Issue の依存に反映する）。
- **実装（2026-11-27）**: 背景カタログに種類「合成」と、下に敷く背景（`ImagerySource`）を追加し、「Esri 航空写真＋道路名」「Mapbox 航空写真＋道路名」を定義した。道路のスタイルは描画ライブラリの `OpenMapTilesRoadOverlayStyle`（`PhotoMapStudio.Rendering` 0.5.0。背景は透明で、道路の芯線・道路名・路線番号だけ。トンネルは破線、歩道・階段・通路・ホームは描かない）。Mapsui アダプタの `CompositeMapBackground` が、ラスタ背景とベクター背景の 2 つを 1 つの背景にまとめる。タイルのキャッシュは、航空写真は単独の背景と、道路は `OpenFreeMapVector` と共有する。保存画像も 2 層を合成し、タイル枚数の上限は両方の合計に適用する。

## 10. リスク

| リスク | 対応 |
|---|---|
| SkiaSharp の版が Mapsui と合わない | P1 の最初に確認。合わなければ保留（ダウングレードしない） |
| カスタムレンダラーが Mapsui 5.1 の公開 API で書けない | `RasterFeature` 案へ切り替え、性能を再計測 |
| 大都市部・高ズームで確定描画が遅い | デコード済みキャッシュ、POI の間引き。基準を満たさなければ不採用 |
| OpenFreeMap の配信条件の変更 | 取得元は抽象化済み。PMTiles の BYO を選択肢に残す |

## 11. 地図表示面の境界と Mapsui の位置づけ（#362・#389）

- **完了（2026-12-07）**: 地図は自前の表示面で描き、Mapsui への依存はない（§11.12 の末尾）。この節の以下の記述は、当時の調査と判断の記録で、`MapsuiAdapter` などは現在のコードにはない。§3 の Mapsui への組み込みの記述も同じ。
- 状態: 設計。段階 1 は 2026-11-26 のスパイクで**条件つき採用**（§11.10）。**設計の合意は PR #376 で取り、境界分離の実装（§11.6 の 2〜3）は #297 の着手前に完了させる**。#362 起票時の「実装は #297 と一緒に行う」から変更した（理由は §11.9）。調査日 2026-11-25（`main` `dc7111f`）。
- 方針: **Mapsui からの脱却を目標とする**（2026-11-26 に決定。完了まで #389 で追跡する）。急ぐかどうかは、§11.7 の条件と状況で決める。描画・タイルの取得・座標変換は photo-map-studio の資産を使い、**新しい地図エンジンは作らない**。作るのは対話的な表示面（§11.5 の段階 2）で、そこへ手戻りなしで進める形を保つ。

### 11.1 判断軸

2026-11-25 にユーザーから次の 2 点を示された。以降の判断はこれに従う。

1. **二重実装に近い状態が長く続くなら、脱却を早める。**
2. **Mapsui のアニメーション効果に残す価値があるなら、急がず、恒久的に残してよい。**

2026-11-26 に、脱却を目標と決めた（§11.9）。2 の「恒久的に残してよい」は採らない。1 と 2 は、着手を急ぐかどうかの判断軸として残る。

### 11.2 現状の調査

**依存の範囲。** Mapsui の型を使うアプリのファイルは本体 21・テスト 14。`PhotoGeoExplorer.csproj` が参照する Mapsui 系は 4 パッケージ（`Mapsui`・`Mapsui.WinUI`・`Mapsui.Nts`・`Mapsui.Rendering.Skia`、いずれも 5.2.0）。#362 起票時の「約 18（テスト 12）」から増えたのは #363・#364 による。

**境界の漏れ。** `IMapBackground` だけではなく、地図 Pane の契約の広い範囲に Mapsui の型が出ている。

| 契約 | 漏れている Mapsui の型 |
|---|---|
| `IMapBackground` | `ILayer`（`Layers`）、`Mapsui.Map`（`Attach`）、`Viewport`・`RenderService`（`BeginMapRender`）、`CreateExportLayersAsync` の `Viewport` |
| `IMapExportLayers` | `ILayer` |
| `IMapPaneService.InitializeMap` | `Mapsui.Map`、`MemoryLayer`（写真マーカー） |
| `IMapImageRenderer` / `IMapImageService` | `Map`、`ILayer`、`Viewport`（PNG 保存） |
| `MapMarkerPresenter` / `MapPaneSelectionHelper` / `MapExifLocationPicker` | `MemoryLayer`・`PointFeature`・`MPoint`・`MRect`、`Navigator.CenterOn` / `ZoomToBox` |
| `MapPaneViewControl` | `MapControl`、`MapInfo`（ヒット判定）、`Navigator.PanLock`（矩形選択中のパン禁止）、`ViewportChanged` |
| `MapViewController`（#363） | `Navigator`（`IMapViewController` 自体は Core にあり、Mapsui 非依存） |

**背景ソース定義の散在。** `MapTileSourceType` の分岐が、`MapPaneService`（生成）・`MapAttribution` / `MapAttributionPresenter`（帰属）・`SettingsPaneViewModel`（選択肢の index 変換）・`MapPaneViewModel`・`MapViewController`・`MainViewModel` など約 7 か所にある。#368（国土地理院）と #366（保存ダイアログのタイルソース選択）を別々に載せると、この一覧が二重管理になる。

**二重実装の実態。** 重複しているのは**入力の層**（パン・ズーム・慣性・ホイール）に限られる。

| | 画像プレビュー（#370） | 地図（Mapsui） |
|---|---|---|
| 入力の方式 | `ManipulationMode`＋`ManipulationDelta`＋OS の慣性（`PanZoomInputAdapter`） | 移動・拡大は同じ方式（Mapsui 5.2.0 の WinUI `MapControl` も `ManipulationMode`＋`ManipulationDelta`）。ただし `ManipulationMode` に `TranslateInertia` は含まず、OS の慣性は使わない |
| 状態 | `PanZoomController`（Core） | `Navigator`（Mapsui） |
| ホイール | 回転量に比例する連続倍率、カーソル基準 | 解像度の段階を 1 つ進める、600 ms・`QuarticOut`、カーソル基準 |
| 慣性 | OS の慣性 | Mapsui 自前の `FlingTracker`＋`FlingAnimation`。共有 `MapControl.OnPointerReleased` が `UseFling`（既定 true）のとき `Navigator.Fling` を呼ぶ（速度が `FlingTracker.MinVelocity` 以上で、最大 1000 ms、`SinIn`）。WinUI の `MapControl.cs` 自身には慣性の呼び出しがなく、**`ManipulationDelta` 経由の操作で実際に発動するかは実機で未確認**（2026-11-26 に発動を確認。§11.10） |

つまり、移動・拡大の入力は同じ仕組みの重複だが、慣性の実装（OS と Mapsui 自前）とホイールの挙動が食い違っている。**慣性の挙動は、地図とプレビューで異なる可能性がある**（段階 1 で実機確認する）。

**アニメーションの実態。** アプリが明示するアニメーションは**ない**。`CenterOn`・`ZoomToBox`・`CenterOnAndZoomTo` の呼び出しはすべて duration が 0（即時）で、`MouseWheelAnimation` の設定も変えていない。実際に使われているのは Mapsui の組み込みの 2 つだけ。

- **ホイールズーム**: 解像度の段階を 1 つ進める 600 ms の補間（`QuarticOut`）。連続して回すと、補間中の目標解像度から次の段階へ進む。
- **慣性（Fling）**: Mapsui 自前の実装（上の表）。WinUI の操作で発動するかは実機で未確認（2026-11-26 に発動を確認。§11.10）。プレビュー（#370）は OS の慣性を持つ。

**回転。** アプリは `RotationLock` を設定していない。Mapsui 既定の回転ジェスチャーをアプリが許しているかは本調査で確かめていない（検証項目に入れる。2026-11-26 に、現行が回転を許していることを確認。§11.10）。

### 11.3 Mapsui 代替の再見積り

「Mapsui なしで成立するか」を、役割ごとに見る。**photo-map-studio（`PhotoMapStudio.Tiles`・`Rendering`・`Core`）と #370 で、どこまで足りているか**。

| 役割 | 状況 | 根拠・残る作業 |
|---|---|---|
| ベクター描画 | **解決済み** | `PhotoMapStudio.Rendering`（もともと Mapsui に依存しない） |
| タイルの取得・キャッシュ・流量制御 | **ほぼ解決** | `PhotoMapStudio.Tiles`（`ITileProvider`、`FileSystemTileCache`、レート制御）。Esri・Mapbox は `TileSources` のプリセットに無く、`Custom(urlTemplate…)` で足す。401/403 の通知はアプリ側で要る |
| 座標変換 | **解決済み** | Core の `WebMercator`、Rendering の `MercatorProjection` |
| パン・ズームの入力と慣性 | **ほぼ解決** | #370 の `PanZoomController`・`PanZoomInputAdapter`。**ただし拡張が要る**: 現在の核は「固定サイズのコンテンツを、ビューポート内で拡大・移動する」モデル（倍率 1＝フィット、コンテンツ境界で制約）。地図は「中心（緯度経度）＋連続ズーム、ズーム上下限・パン範囲」で、制約の定義が違う。アンカー保持のズーム・ジェスチャー一括適用の算術は共有できる |
| ホイールの補間（600 ms・`QuarticOut`） | **小さな作業** | 視点の補間（アンカー保持）を Core の純ロジックにすれば再現できる。Mapsui と同じ easing・時間を使える |
| 対話的な表示面 | **未解決** | `SKXamlCanvas`（`SkiaSharp.Views.WinUI`。すでに依存にある）上の再描画・密度・破棄。photo-map-studio に地図コントロールは無い（App は静止画のプレビュー） |
| ラスタの連続ズーム表示 | **未解決・最大の山** | `SkiaMapImageComposer` は整数ズーム・固定サイズの静止画合成。表示用の「タイル階層の選択、読み込み中の親タイルの拡大、非同期読み込み、Busy 状態」が無い |
| 写真マーカー・矩形選択・ヒット判定 | **未解決** | 写真マーカーの描画（選択の強調を含む）、タップのヒット判定、矩形選択、パン禁止。静止画のピン 1 本の資産しかない |
| PNG 保存 | **部分的** | ベクターの確定描画は既にある。ラスタ・マーカー・帰属表示の合成は自前で要る |
| プログラムからの移動（`CenterOn`・`ZoomToBox`） | **自明** | duration 0 なので、視点を即時に置き換えるだけ |

**結論**: エンジン（描画・取得・座標）は足りている。足りないのは**対話的な表示面**で、規模を決めるのは「ラスタの連続ズーム表示」と「マーカーの層（描画・ヒット判定・矩形選択）」の 2 つ。パン・ズーム・慣性は #370 で大きく減り、アニメーションは小さい。

### 11.4 境界の設計（Mapsui の型を `Panes/Map` の外へ出さない）

Mapsui を使うかどうかに関係なく成り立つ、2 層の構成にする。

**(1) Mapsui 非依存の契約（Core、または Mapsui を参照しない `Panes/Map` の型）**

- **視点 `MapViewState`**: 中心（Web メルカトル［m］）・解像度（m/論理ピクセル）・論理寸法・画素密度。**視点だけ**を表す不変の値で、Core の `ViewExtentRequest` の視点の部分を切り出して作る。`ViewExtentRequest` は、`MapViewState` に**描画元・スタイルの識別（`SourceKey`）と互換判定（`IsCompatibleWith`）を加えた描画要求**として残す。`ViewExtentRenderCoordinator` は `SourceKey` で、処理中の描画を取り消すか、結果を再利用できるかを判断しており、同じ視点でも背景やスタイルが違えば旧フレームを互換と見なしてはならないため。視点の型を共通にしても、`SourceKey` を視点側へ寄せない（背景を切り替えたときに、視点が同じ旧フレームを再利用してしまう）。
- **背景カタログ（単一情報源）**: 背景ごとに、識別子・表示名・種類（ラスタ／ベクター／合成）・可用性（常時／Mapbox トークン必須／地域設定）・帰属表示のリンク・合成の構成（例: 航空写真＋透過ベクター）を 1 箇所に定義する。地図の生成・設定画面の選択肢・帰属表示・保存ダイアログ（#366）・国土地理院（#368）・オーバーレイ（#297）は、すべてこの一覧を参照する。設定ファイルの保存値（`MapTileSourceType` の 0〜3）は互換のため変えず、新しい背景は後ろに足す。
- **表示面 `IMapSurface`**: View と ViewModel が見る窓口。視点の取得・設定（即時）・変化の通知（任意スレッド）、マーカーの設定、タップのヒット判定（写真の識別子を返す）、矩形選択の範囲（緯度経度）、パン禁止、描画完了の通知、PNG の確定描画（`MapViewState`・寸法・背景・マーカーを渡し、`Stream` を返す）。`IMapViewController`（#363）は、この視点の部分と統合する。
- **背景 `IMapBackground`**: `Layers`・`Attach(Map)`・`BeginMapRender`・`Viewport` を外し、帰属表示・`IsBusy`・`FrameRendered`・密度の変化の通知・保存用の確定描画だけにする。

**(2) Mapsui アダプタ（`Panes/Map/MapsuiAdapter/`、名前空間 `PhotoGeoExplorer.Panes.Map.MapsuiAdapter`。`using Mapsui` はここだけ）**

- `IMapSurface` の Mapsui 実装（`MapControl`・`Navigator`・`MemoryLayer`・`MapInfo`・`PanLock`）。
- ラスタ背景（`TileLayer`）、ベクター背景（`ViewExtentImageLayer`）、合成背景（ラスタ＋ベクターの 2 層）。
- PNG 保存（`MapsuiMapImageRenderer`）。

これで、`MapPaneViewModel`・`MapMarkerPresenter`・`MapExifLocationPicker`・`MapImageService` などは Mapsui の型を知らなくなり、テストは Mapsui なしでできる。脱却（段階 2。#389）では、アダプタだけを自前の表示面へ差し替える。

**境界の置き方の原則**: Mapsui のタイル層は「取得」と「表示」を 1 つのレイヤーが持つため、ラスタ背景は契約の内側では「視点を受け取り、表示される」までしか言えない。ラスタを `MapViewState` から画像を返す形にそろえるのは、自前の表示面（§11.5 段階 2）の作業で、境界の設計の段階では要求しない。

### 11.5 二重実装の解消の段階

| 段階 | 内容 | 二重実装 | 規模・リスク |
|---|---|---|---|
| 0（現状） | Preview は `PanZoomController`、地図は Mapsui の入力 | あり（入力の層） | — |
| 1（候補） | **入力の一本化**: `PanZoomInputAdapter` を `MapControl` に付け、Mapsui の入力はロックして、状態は Core の核が持ち、`Navigator` へは視点を即時に反映する。Mapsui は表示面だけになる | 解消（実装では、慣性とホイールの挙動の違いが残る。§11.11） | 小〜中。**要検証**（下記） |
| 2 | **表示面の置換**: `SKXamlCanvas` 上の自前の表示面。ラスタの連続ズーム表示・マーカー層・保存 | 解消（Mapsui 依存も消える） | 大。スパイクで見積もる |

**段階 1 の検証項目**（実装前に小さなスパイクで確かめる。段階 2 は目標として決定済みで（#389）、結果は着手時期の判断に使う。2026-11-26 に実施し、結果と採用した反映の方法は §11.10）:

- Mapsui の `ZoomLock` / `PanLock` で、`MapControl` 自身の入力を止めても、`CenterOnAndZoomTo`（duration 0）での視点の設定は効くか。`PanLock` は矩形選択で既に使っている（#362 の漏れの表）ため、衝突しない別の仕組みが要る。
- `MapControl` 自身の `ManipulationDelta`・ホイールのハンドラと、アダプタが並走して二重に動かないか。
- タップ・ホバー（`MapInfo`）・矩形選択が壊れないか。
- `ViewportChanged` の発火元が自分の設定になり、核の `Changed` との往復が起きないか（ベクターの再描画も二重に始めない）。
- 回転ジェスチャーの扱い（許す／許さない）。許さない前提にできれば、核と描画が単純になる。
- ベクター背景の入力追従（#295 の基準。描画間隔 p95 ≒ 20 ms、ウォーム中央値 50 ms 超の停止 0）が悪化しない。
- **ラスタ背景の取得頻度と入力追従**: Mapsui 標準のドラッグは `Navigator.Manipulate` で視点を更新し、操作の完了時に `RefreshData` を呼ぶ。入力のたびに `CenterOnAndZoomTo`（duration 0）で反映すると、そのたびに `ChangeType.Discrete` の取得要求が出る可能性がある（`Navigator` の `OnFetchRequested`）。未キャッシュの領域を連続ドラッグし、**取得要求の頻度・Busy 表示・入力追従を、現状（Mapsui 標準の入力）と比較**する。悪化する場合は、段階 1 を採用しない、または連続操作中の反映の方法を変える（`Manipulate` 相当の経路を使うなど）ことを検討する。
- **慣性の有無**: 現状の地図（Mapsui の `Fling`）に慣性が実際に効いているかを実機で確認する。効いていれば、段階 1 でも同等の慣性（OS の慣性、または自前の補間）を維持するかを決める。効いていなければ、現状との差ではなく、プレビューと合わせることだけを基準にする。

**アニメーションの扱い**: 残すべき効果は「ホイールの 600 ms・`QuarticOut` の補間」と「慣性」で、どちらも Mapsui に固有ではない。補間は Core の純ロジックで再現でき、慣性は OS の慣性（プレビューと同じ）で持てる（現状の Mapsui の慣性が実際に効いているかは、上の検証項目で確認する）。したがって、**アニメーションの価値は Mapsui を恒久的に残す理由にはならない**（価値があれば、そのまま持ち込める）。段階 2 の規模を左右するのは、ラスタの連続ズーム表示とマーカー層の置換コストのほうである。一方、ベクターでは、補間中の中間フレームごとに描き直すより、最後のフレームを拡大して見せ、止まってから確定描画するほうが軽くできる余地がある（自前の表示面の利点。段階 2 のスパイクで確かめる）。

### 11.6 優先度と順序（提案）

1. 本章（境界・背景カタログ・再見積り）の合意（この PR）。
2. 背景カタログの実装（#368・#366 の共通の土台。Mapsui のまま、挙動不変）。
3. `IMapSurface` と Mapsui アダプタへの分離（挙動不変のリファクタリング。#297 の前に行う）。
4. **段階 1 のスパイク**（入力の一本化。上の検証項目）。実施済み（§11.10。条件つき採用）。製品への実装は 5 の前に行う（§11.11）。
5. #368、#366、#297 を、整理した境界の上に実装する。
6. **段階 2（表示面の置換。#389）**。まずスパイク（§11.8）で方式と規模を決める。§11.7 の条件が成り立てば着手を早め、成り立たなければ状況を見て時期を決める。

2〜4 は、判断軸 1（二重実装を長引かせない）に合わせて、#297 の前に置く。#297（航空写真＋道路）を Mapsui の 2 層のまま作ると、段階 2 で作り直しになるため。

### 11.7 段階 2 の着手を早める条件

脱却は目標である（#389）。次のいずれかが成り立った時点で、段階 2 のスパイクに着手し、規模を見積もる。どれも成り立たない場合の着手時期は、状況を見て決める（起票時の #362 では「成り立たなければ脱却しない」条件だったものを、2026-11-26 に改めた）。

- #352 の項目 3（既定背景のベクター化）で、入力追従・確定描画の採否基準を、Mapsui 上で満たせない。
- #297 の 2 層合成で、座標のずれ・入力追従の受け入れ条件を、Mapsui 上で満たせない。
- Mapsui の保守停止、または大きな破壊的変更（Dependency Dashboard #48 で検知）。
- 新しい要件が Mapsui の枠を超える（傾き＝俯瞰表示、分数ズームでのベクター再描画、ベクタータイルのネイティブ表示など）。2 次元の回転は Mapsui でも扱えるため、これだけでは該当しない。
- **（追加）段階 1 のスパイクの結果、入力の一本化が Mapsui 上で成り立たず、二重実装が許容できないと判断したとき**（判断軸 1）。→ 2026-11-26 に段階 1 は成り立ち、該当しない（§11.10）。

**将来の対象（将来案）**: 2 次元の回転と、傾き（俯瞰）。回転は当面固定している（§11.11）。段階 2 の表示面は、後から回転と傾きを足せる構造にする。

### 11.8 段階 2 のスパイクで確かめること

- `SKXamlCanvas` 上で、ラスタのタイル階層の選択・読み込み中の親タイルの拡大・非同期読み込みが、入力に追従するか（描画間隔 p95 ≒ 20 ms を目安）。
- 連続ズームでのラスタの見え方（整数ズームのタイルの拡大・縮小）が、Mapsui（タイルを段階的に切り替える）と同等以上か。
- ベクター（`RenderViewAsync`）と同じキャンバスへ重ねる合成（#297）で、座標のずれが出ないか。
- マーカー（数千件の写真）の描画・ヒット判定・矩形選択の速度。
- PNG 保存の合成（ラスタ・ベクター・マーカー・帰属表示）。
- 慣性とホイールの補間をアプリ側で持つ形（画像プレビューと揃えるか、地図の現行の挙動を再現するか）。
- 回転と傾き（俯瞰。将来案）を後から足せる構造か。視点の型、座標変換、ヒット判定、矩形選択、ラスタとベクターの合成が、拡張を妨げないこと。

### 11.9 判断の履歴

- 2026-11-23: #362 起票。優先度は「中。いまは脱却に着手せず、境界の整理を #297 の前に行う」。
- 2026-11-24: #370（PR #374・#375）で、パン・ズームの共通の核とアダプタを導入。
- 2026-11-25: 現状を再調査（本章）。境界の対象を地図 Pane 全体へ広げ、背景ソース定義の単一情報源を本章に含めることをユーザーが承認。判断軸 2 点（§11.1）を確認。アニメーションの実態（アプリ明示は duration 0、Mapsui の組み込みはホイール補間と、実機で未確認の慣性のみ）から、アニメーションは Mapsui を残す理由にならないと整理した。**§11.6 の順序・段階 1 の採否は、本章の合意で確定する。**
- 2026-11-25（レビュー #376 の反映）: ①#362 起票時の「実装は #297 と一緒に行う」を、「**境界分離の実装は #297 の着手前に完了させる**」へ変更した（#297 を旧 `ILayer` 契約の上に作ると、段階 2 で作り直しになるため。#362 の「進め方」2・3 の順序を、この設計に合わせて改める）。②Mapsui の慣性の説明を訂正した（WinUI の `ManipulationMode` に `TranslateInertia` はなく、慣性は Mapsui 自前の `Fling`。実機で未確認）。③視点の共通型と描画要求を分けた（`SourceKey`・`IsCompatibleWith` は描画要求側に残す）。④段階 1 のスパイクに、ラスタ背景の取得頻度と入力追従の比較を追加した。
- 2026-11-25（§11.6 の 2 を実装）: `MapBackgroundCatalog`（`Panes/Map/`、Mapsui 非依存）を追加。識別子・描画方式（ラスタ／ベクター）・Mapbox トークンの要否・ロゴの要否・帰属リンクを 1 箇所に定義し、`MapAttribution.GetLinks` と、`MapPaneService`・`MapPaneViewModel`・`MapAttributionPresenter`・`SettingsPaneViewModel` の `MapTileSourceType` 分岐をカタログ参照へ置き換えた（挙動不変）。**§11.4 の「表示名」「合成」「地域設定による可用性」は、使う側が現れる PR（#368・#366・#297）で足す**（使われない定義を先に置かない）。設定画面のラジオボタン（`x:Uid`）は静的 XAML のままで、#366・#368 で一覧からの生成へ移すかを判断する。
- 2026-11-25（§11.6 の 3 を 5 PR に分割。ユーザー承認）: ①視点（`MapViewState`・`IMapSurface` の視点部分・`MapViewController` の Mapsui 非依存化）→ ②マーカー・選択・ヒット判定・パン禁止 → ③背景（`IMapBackground` から `Layers`・`Attach(Map)`・`BeginMapRender`・`Viewport` を外す。帰属ウィジェットもここ）→ ④PNG 保存（`IMapImageRenderer`・`IMapImageService`・`IMapPaneService.InitializeMap`）→ ⑤仕上げ（ファイル集約・`using Mapsui` のソース走査ガード・View の薄型化）。アダプタのフォルダ・名前空間は `MapsuiAdapter`（`Panes.Map.Mapsui` は `Mapsui.Map` の完全修飾と衝突するため、§11.4 の記述を改めた）。**①は、`MapViewController` と、その購読を担う `MapsuiMapSurface` に限る**。View・背景の `Viewport` 参照（`BeginMapRender` の同一性判定、`ScreenToWorld`、保存時の `Viewport`）は、描画パイプラインやマーカー層と不可分なので、それぞれ ③・②・④で扱う。
- 2026-11-25（§11.6-3 PR ②＝マーカー・選択・ヒット判定・パン固定）: `IMapSurface` に `Markers`・`ShowMarker`・`ShowMarkers`・`ClearMarkers`・`TryGetGeoPosition`・`LockPan`/`RestorePan`・`ShowSelectionRectangle`/`ClearSelectionRectangle` を追加し、`IDisposable` にした（マーカーのレイヤーは表示面が持つ）。`MapMarker`（写真・メタデータ・ピン画像のパス）と `GeoPoint`（Core）を新設。`MapMarkerPresenter`・`MapPaneSelectionHelper`（矩形は緯度・経度のまま比べる。メルカトルは単調なので結果は同じ）・`MapExifLocationPicker` は Mapsui の型を知らなくなった。`IMapPaneService.InitializeMap` は、マーカーレイヤーの代わりに表示面を返す。**`MapControl.Info`（Mapsui の型の引数）だけは View のハンドラが残るため、`MapsuiMarkerHitTest.FindMarker` を一時的に呼ぶ。PR ⑤ で、`MapControl` を包むアダプタのコントロールへ移す**。
- 2026-11-25（§11.6-3 PR ③＝背景・帰属表示・密度・PNG 保存。**PR ③ と PR ④ を 1 本にした**）: PNG 保存は背景の保存用レイヤー（`CreateExportLayersAsync`）と不可分で、分けると中間状態で Mapsui の型が ViewModel に残るため。`IMapBackground` は Mapsui フリー（`SourceType`・`AttributionText`・`IsBusy`・`BusyChanged`・`FrameRendered`）にし、`Layers`・`Attach(Map, Func<double>)`・`OnPixelDensityChanged`・`BeginMapRender`・`CreateExportLayersAsync` は `MapsuiAdapter` の `IMapsuiBackground` へ分けた（Raster/Vector の背景が実装）。`IMapSurface` に `PixelDensity`・`ReplaceBackground`・`RenderPngAsync` を追加し、帰属ウィジェット（`MapAttributionPresenter`）・保存用レイヤーの合成・`MapsuiMapImageRenderer` は表示面が使う。`IMapPaneService.InitializeMap` は背景のレイヤーを地図へ載せず、表示面の `ReplaceBackground` が載せる。`IMapImageService.RenderPng` と `IMapImageRenderer` は不要になり削除。`MapControl` の描画フック（`ObservingMapRenderer`）は引数が Mapsui の型なので、PR ⑤ まで View のハンドラから `MapsuiMapSurface.BeginMapRender` を直接呼ぶ。**残り（PR ⑤）**: ファイルのアダプタ配下への集約、`MapControl` を包むアダプタのコントロール（`Info`・描画フック・`DataChanged` などの購読を表示面へ）、`IMapPaneService.InitializeMap` が返す `Mapsui.Map` と View の `Map` の参照の解消、`using Mapsui` のソース走査ガード。
- 2026-11-25（§11.6-3 PR ⑤a＝ファイル集約とソース走査ガード。PR ⑤ を ⑤a・⑤b に分割。ユーザー承認）: Raster/Vector の背景・`ViewExtentImageLayer`・`ViewExtentImageStyleRenderer`・`ObservingMapRenderer`・`MapAttributionPresenter`・`MapboxSatelliteTileSource`・`MapExportLayers`・`MapsuiMapImageRenderer` を `Panes/Map/MapsuiAdapter` へ移し、名前空間をそろえた（中身は変えない）。`MapsuiBoundaryTests` を追加: アダプタの外で `Mapsui`・`BruTile`（C# のコメントを除く）を使うとテストが失敗する。**移行途中の 5 ファイル（`IMapPaneService`・`MapPaneService`・`MapPaneViewModel`・`MapPaneViewControl.xaml(.cs)`）だけを一覧で許可**し、使わなくなったファイルが一覧に残っているときも失敗させる（一覧が新しい漏れを隠さないように）。**⑤b** で、`MapControl` を包むアダプタのコントロール・`InitializeMap` が返す `Mapsui.Map` の解消を行い、この一覧を空にする。
- 2026-11-25（§11.6-3 PR ⑤b＝`MapControl` を包むアダプタのコントロール。**§11.6 の 3 が完了**）: `MapsuiAdapter/MapsuiMapView`（コード生成のみの `UserControl`）を追加。`MapControl` の生成・`SetMapRenderer`（描画フック）・`Info`（マーカーのヒット判定）・`DataChanged`/`Navigator.ViewportChanged`/`Layers.Changed` の購読を包み、View へは `MarkerClicked`・`MapStateChanged` と、ポインタ入力・フライアウトの基準になる `InputElement`（`FrameworkElement`）だけを出す。自動操作の識別子 `MapControl` は内側のコントロールに付けたまま。`MapPaneViewControl.xaml` は `<mapsui:MapControl>` から `<MapsuiMapView>` へ。`IMapPaneService.InitializeMap` は `(背景, 表示面)` を返し、地図（`Mapsui.Map`）は表示面が持って破棄する（`MapsuiMapSurface.Create()`）。`MapPaneViewModel.Map` を廃止し、`Surface`（通知つき）を View が接続する。`MapPaneService` の背景・タイル・キャッシュの生成は `MapsuiMapFactory` へ。`MapsuiBoundaryTests` の許可一覧を撤廃し、`PhotoGeoExplorer.Core` も走査対象にした。**残り**: §11.6 の 4（段階 1 のスパイク: 入力の一本化）。`MapsuiMarkerHitTest.FindMarker` の自動テスト（`MapInfoEventArgs` を作る手段が未確認）と、`SwitchTileSource` 中の `ReplaceBackground` の失敗時に旧背景が破棄されない件（#381 の non-blocking）は、必要になった時点で対応する。
- 2026-11-26（段階 1 のスパイク）: 入力の一本化を WinUI 実機で比べ、**分割版で条件つき採用**とした（§11.10）。起票時の想定だった「`CenterOnAndZoomTo` での即時の反映」は、ラスタの取得が増えるため採らない。回転は当面許さない（恒久の決定ではない）。
- 2026-11-26（脱却の位置づけ）: **Mapsui からの脱却を目標と決めた**。#362 は受け入れ条件がすべて完了したためクローズし、脱却の完了まで #389 で追跡する。§11.7 は、脱却するかどうかの条件から、着手を早める条件へ改めた。将来の対象を、回転に加えて傾き（俯瞰）まで広げた（将来案）。
- 2026-12-07（段階 2 のスパイク）: v2.0.0 の条件に #389 を入れた（#418 は含めない）。製品へ実装する前に、§11.8 の項目を使い捨てのスパイクで測った（§11.12）。レビューで、重ね合わせの現行 Mapsui が未測定だと指摘され、同条件で測って追記した（連続ズームは同程度、パンは自前が良い）。

### 11.10 段階 1 のスパイクの結果（2026-11-26）

**判定: 分割版（下の表）で、段階 1 を条件つきで採用する**（2026-11-26 に合意）。製品への実装と、実装で改めた点は §11.11。

#### 条件

- `main`（`3c7f650`）に、記録と試作を足したビルド（Release x64）。試作のコードは使い捨てのローカルブランチ `spike/362-p1-input` にあり、**`main` へはマージしない**。測定のスクリプトと生データは、実施者のハンドオフに保管する。
- Windows 11（10.0.26300）、AMD Ryzen AI 9 HX 370、表示倍率 150%、地図ペイン 843×679 DIP。#295 の基準を採った端末とは違うため、**同じ端末の現行との差**で判定した。
- 入力は、`SendInput` のマウス（8 ms 刻み）と、`InjectSyntheticPointerInput` の合成タッチ。実機のタッチ端末は使っていない。
- ラスタは、固定の遅延（100 ms）を持つローカルのタイルサーバー（OpenStreetMap の背景の取得先を差し替え、各回とも空のキャッシュから）。ベクターは OpenFreeMap（取得済み）。
- ドラッグとホイールは各 3 回、操作確認は各 1 回。合成タッチは現行・`set`・`manipulate` が各 1 回、分割版が 3 回。分割版は、他の方式の約 1 時間後に測った。

#### 比べた方式

試作はいずれも、`MapControl` の `PanLock`・`ZoomLock`・`RotationLock` をかけて `UseFling` を無効にし、`PanZoomInputAdapter`（#370）で入力を受ける。違いは、受けた入力の反映の方法である。ホイールは、どの試作も `CenterOnAndZoomTo`（duration 0）で反映した。

| 方式 | ドラッグ・ピンチの反映 | 視点を計算する側 |
|---|---|---|
| 現行 | Mapsui の `MapControl` の入力 | Mapsui |
| `set` | `CenterOnAndZoomTo`（duration 0） | アプリ |
| `manipulate` | `Navigator.Manipulate` を 1 回（呼ぶ間だけロックを外す） | Mapsui |
| **分割版** | 画面中心の拡大と、平行移動の 2 回の `Navigator.Manipulate`（呼ぶ間だけロックを外す） | アプリ |

#### 結果（中央値）

| 項目 | 現行 | `set` | `manipulate` | 分割版 |
|---|---|---|---|---|
| ベクターの描画間隔 p95（取得済みの範囲） | 25.0 ms | 23.7 ms | 23.4 ms | 23.5 ms |
| 同、50 ms 超の停止 | 0 | 0 | 0 | 0 |
| ベクターの入力→描画 p95（取得済みの範囲） | 17.7 ms | 16.6 ms | 16.7 ms | 16.2 ms |
| ラスタのドラッグ中の取得要求（未取得の範囲の 8 回） | 0 | 1,039（入力のたび） | 0 | 0 |
| ラスタのタイル要求数（同上） | 140 | **171** | 142 | 135 |
| ラスタの描画間隔 p95（同上） | 25.0 ms | 23.1 ms | 24.8 ms | 25.2 ms |
| 同、50 ms 超の停止（3 回の各値） | 1・0・0 | 0・0・0 | 0・0・0 | 0・0・0 |
| ラスタの入力→描画 p95（同上） | 13.3 ms | 12.5 ms | 13.8 ms | 13.9 ms |
| ホイール区間のラスタのタイル要求数（拡大の幅が違うため比較しない） | 19 | 30 | 26 | 25 |
| 4 倍のピンチの中心のずれ | **1,861 DIP** | 1.5 DIP | 27.8 DIP | 1.5 DIP |
| 60 度の回転操作 | **回転する**（中心も 603 DIP ずれる） | 回転しない | 回転しない | 回転しない |
| 速いドラッグ後の慣性（ラスタ） | 901 DIP・0.36 秒 | 1,894 DIP・1.0 秒 | 1,879 DIP・1.0 秒 | 1,945 DIP・1.0 秒 |
| 同（ベクター） | 751 DIP・0.36 秒 | 4,191 DIP・1.5 秒 | 5,191 DIP・1.7 秒 | 3,439 DIP・1.4 秒 |
| ホイール 5 ノッチ | 16 倍（戻しの 5 ノッチで開始の 0.5 倍） | 1.61 倍（戻して 1 倍） | 同左 | 同左 |

- 描画間隔は、目安の p95 ≒ 20 ms にはこの端末の現行でも届かないため、現行との差で見た。コールドのベクターでは、`manipulate` の 1 回だけ 50 ms 超の停止が 3 回出た（その回は入力のイベントが約 3 分の 2 に減っていた。原因は未特定）。
- 慣性の距離はばらつきが大きい。`manipulate` のベクターは、1 回が 23,127 DIP まで伸びた。
- 分割版の 1.5 DIP は、合成タッチの指の中心が 2 DIP 動くためで、記録した入力を正確な式で再計算した視点との差は、ピンチで 0.1 DIP 以下、拡大と移動を同時に行ってズームの上限に当たる操作で 0.4 DIP 以下だった。
- ホイール区間（拡大 5 ノッチと縮小 5 ノッチ。ドラッグの後に測ったため、キャッシュは空ではない）は、現行が 16 倍まで拡大するのに対し、試作は 1.61 倍までで、**タイル要求数を方式の間で比べられない**。試作は拡大の幅が小さいのに要求が多いため、ホイールでは要求が増える可能性が残る（採用の条件 2）。

#### §11.5 の検証項目への回答

| 検証項目 | 結果 |
|---|---|
| ロック中の視点の設定 | `CenterOnAndZoomTo` はロックを見ないため効く。`Manipulate` はロックに従うため、呼ぶ間だけ外す必要がある |
| 入力の二重動作 | なし。ドラッグの移動量と地図の移動量の比は 1.0 |
| タップ・矩形選択 | マーカーのクリック、矩形選択中の視点の固定と解除後の移動は、現行と同じ。ホバーと、矩形選択で写真が選ばれることは未確認 |
| `ViewportChanged` との往復 | 起きない。視点の状態は `Navigator` だけが持ち、試作は現在の視点から次の視点を計算する |
| 回転 | 現行は回転を許している（合成タッチで確認） |
| ベクターの入力追従 | 悪化しない |
| ラスタの取得頻度（ドラッグ） | `set` は取得要求が入力のたびに出て、タイル要求が約 22% 増える。分割版は現行と同等。ホイールは未比較（採用の条件 2） |
| ラスタの入力追従（ドラッグ） | 未取得の範囲で、描画間隔と入力→描画の p95 は、分割版でも現行と同等（差は 1 ms 未満） |
| Busy 表示 | 記録していないため、**未確認**（実装の PR で確認する） |
| 慣性の有無 | 現行の地図にもある（`Fling`）。試作は OS の慣性で、現行より長く滑る |

あわせて、`MapControl` がホイールを処理済みにしても、同じ要素の後からの購読に届くことを確認した。

現行の中心のずれは、Mapsui 5.2.0 の WinUI `MapControl` が、要素相対の `ManipulationDelta` の座標から要素の原点をさらに引くことによる（原点から予測したずれと、実測がほぼ一致する。#384）。`manipulate` の 27.8 DIP は、`Navigator.Manipulate` が拡大の補正に拡大前の解像度の座標を使う近似による（同じ式で再計算して一致する）。分割版は、中心基準の拡大と、拡大を伴わない移動に分けるため、この近似の影響を受けない。ラスタの帰属表示が二重に描かれることも見つかった（#385。段階 1 とは別）。

#### 判定の理由

- `set` は、ラスタの取得が増えるため不採用。Mapbox は利用者自身のトークンで使うため、要求の増加は利用枠の消費につながる。
- `manipulate` は基準を満たすが、ピンチの中心がずれ、視点の計算が Mapsui に残る。
- 分割版は、ドラッグの取得の回数と描画が現行と同等で、中心が正確で、視点の計算を Core に置ける。

#### 実装の方針

- **入力**: `PanZoomInputAdapter` の渡し先をインターフェイス（ジェスチャー 1 回分の適用とホイール）にして、プレビューと地図で共用する。
- **計算**: 現在の視点とジェスチャーから次の視点を返す純粋な計算を Core に置く。視点の状態は `Navigator` が持ち、Core に別の状態を作らない（§11.5 の段階 1 の「状態は Core の核が持ち」を改める。状態の二重化と往復を避けるため）。
- **反映**: アダプタの中でロックを外し、画面中心の拡大、平行移動の順に `Manipulate` する。移動先は、ズームの上下限で丸められた**実際の倍率**で計算する。正確な計算との一致・取得要求を出さないこと・ロックの復元・上下限を、テストで固定する。
- **取得**: 操作の終了時の取得は、現行どおり `MapControl` が行う。
- **矩形選択**: パンの固定中は、アダプタ側で移動を止め、中心基準の拡大だけを通す。
- **回転**: **当面は許さない**（`RotationLock` をかけ、入力でも回転を受けない）。将来の対応は妨げないため、視点の型と計算に回転を足せる形を保つ。傾き（俯瞰）も将来の対象とする（§11.7）。

#### 採用の条件と残る確認

1. 慣性の速度の上限と減速を調整し、現行から大きく離れないようにする（OS の慣性をそのまま使うと長く滑る）。
2. ホイールの 1 ノッチの倍率、補間の要否、反映の方法を決める（プレビューと同じ 1.1 倍は、地図には弱い）。決める実装の PR では、**同じ拡大の幅**で未取得の範囲を操作して現行と比べ、**ラスタのタイル要求数が現行と同程度であること**を採用の条件にする。
3. 実装の PR で確認する: Busy 表示（未取得の範囲の操作中）、EXIF 位置ピック、矩形選択で写真が選ばれること、ホバー、手で操作した感触、実機のタッチ、他の表示倍率、Esri・Mapbox の背景。
4. ロックの一時解除と、`Manipulate` の分割は、Mapsui の振る舞いに依存する。Mapsui の更新時に、上のテストと実機で確認する。

段階 1 は Mapsui 上で成り立ったため、§11.7 の「段階 1 の結果」を理由に段階 2 を早めることはしない。

### 11.11 段階 1 の実装（2026-11-26）

§11.10 の条件を満たす形で、製品へ実装した（#384）。§11.10 の「実装の方針」から、次の点を改めた。

| 項目 | 実装 | 理由 |
|---|---|---|
| 慣性 | 地図では OS の慣性を使わず、速さの追跡（`FlingTracker`）と `Navigator.Fling` を表示面から呼ぶ | OS の慣性は、指定した減速度より長く滑り、速度の見積もりも従来と異なるため、実機で従来の距離に合わなかった。呼び出せば、従来と同じ滑り方になる |
| ホイール | `Navigator.MouseWheelZoom` を表示面から呼ぶ（段階ズームと 600 ms の補間）。地図は、横のホイール（チルトホイールなど）も従来どおりズームにする（画像プレビューは縦だけ） | 従来と同じ挙動とタイルの取得になる（採用の条件 2） |
| 矩形選択 | パンを止めている間の動きは速さに数えず、その操作では滑らせない | ボタンを離すと、慣性の開始より先にパンの停止が解かれるため |

- ドラッグ・ピンチの反映は、方針どおり分割版（視点を Core の `MapViewGesture` で計算し、中心基準の拡大と平行移動の 2 回の `Manipulate`）。
- `MapControl` の移動・拡大・回転は、`PanLock`・`ZoomLock`・`RotationLock` で常に止め、表示面が呼ぶ間だけ外す。
- 入力アダプタ `PanZoomInputAdapter` の受け手を `IPanZoomTarget` にして、画像プレビューと地図で共用する（プレビューの挙動は変えない）。
- **二重実装の残り**: 一本化したのは、入力の受け取りと、ドラッグ・ピンチの視点の計算である。慣性とホイールの挙動は画像プレビューと地図で異なるままで、補間は Mapsui の処理に任せている。段階 2（表示面の置換。#389）で、アプリ側に持つ必要がある。

#### 実機の確認

条件は §11.10 と同じ（合成のマウス・タッチ、ローカルのタイルサーバー、同じ端末・表示倍率）。現行の値は、同じ日の約 2 時間前に測ったもの。

| 項目（中央値） | 現行 | 実装後 |
|---|---|---|
| ベクターの描画間隔 p95（取得済みの範囲） | 25.0 ms | 24.5 ms |
| 同、50 ms 超の停止（3 回の各値） | 0・0・0 | 0・1・0 |
| ラスタの描画間隔 p95（未取得の範囲） | 25.0 ms | 24.2 ms |
| ラスタのドラッグ中の取得要求 | 0 | 0 |
| ラスタのタイル要求数（未取得の範囲の 8 回） | 140 | 143 |
| ホイール 5 ノッチずつの拡大・縮小 | 16 倍、開始の 0.5 倍 | 同じ |
| 同、ラスタのタイル要求数 | 19 | 19 |
| 速いドラッグ後の慣性（ラスタ） | 901 DIP・0.36 秒 | 865 DIP・0.36 秒 |
| 同（ベクター） | 751 DIP・0.36 秒 | 912 DIP・0.37 秒 |
| 合成タッチの速いドラッグ後の慣性 | 994 DIP | 958 DIP |
| 4 倍のピンチの中心のずれ | 1,861 DIP | 1.5 DIP |
| 60 度の回転操作 | 回転する | 回転しない |

あわせて、速度の上限を超えるドラッグ（約 1,070 DIP で止まる）、慣性中のホイール（1 段階拡大する）、矩形選択（地図が動かず、離しても滑らない。範囲に写真がなければ選択が解ける）、マーカーのクリック、ダブルクリックでズームしないこと、タイルの読み込み中に保存ボタンが無効になること、画像プレビューのホイールとドラッグ、EXIF 位置ピック（ピック中のドラッグは地図を動かすだけで、クリックで位置が確定する）を確認した。

**未確認**: ホバー、手で操作した感触、実機のタッチ、横のホイールを持つ機器、他の表示倍率、Esri・Mapbox の背景。

### 11.12 段階 2 のスパイクの結果（2026-12-07）

**判定（提案。合意は未了）**: 測定で裏づけられたのは次の範囲に限る。①**ラスタだけ**: 3 方式（`SKXamlCanvas`・`SKSwapChainPanel`・Mapsui）とも 60 Hz の上限で、描画間隔では区別できない。②**マーカー**: 自前の描画は Mapsui の約 1/7 の時間（5,000 件で 7.6 ms 対 約 55 ms）。③**ラスタ＋ベクターの重ね合わせ**（最大化相当 1900×1000）: 現行の Mapsui の連続ズームは描画間隔 p95 25.6 ms（50 ms 超 7 回）、パンは 18.8 ms。自前の `SKXamlCanvas` は 27.6 ms（同 4 回）、16.9 ms。**連続ズームは現行と同程度で、§11.8 の目安（約 20 ms）を超える点も現行と同じ。パンは自前が良い**。`SKSwapChainPanel` は重ね合わせで 30 Hz に落ちた。ただし、Mapsui の下地は Esri 航空写真（自前は OpenStreetMap）で、配信元と画像形式が違う（下の条件）。

**提案（暫定。方式の確定ではない）**: 最初の実装は、試作の 2 方式のうち重ね合わせで劣化が小さかった `SKXamlCanvas`（CPU 描画）を暫定案とする。上の差（連続ズーム 27.6 ms 対 25.6 ms、パン 16.9 ms 対 18.8 ms）は、**下地の配信元・形式（取得・復号）の差を含む参考値**で、現行と同等以上・改善とは言えない。連続ズームは自前も現行も §11.8 の目安（約 20 ms）を超える。**Mapsui を削除する前（実装順序の 7）に、同じ下地・同じキャッシュ条件（同じ配信元・形式）で自前と現行を再比較し、目安（描画間隔 p95 約 20 ms。#418 の判断基準にも関わる）と現行からの悪化がないことを確かめる。満たせない場合は、方式（描画面・ベクター画像の描き方）を見直す**。`SKSwapChainPanel`（GPU）は、重ね合わせで 30 Hz に落ち、原因を調べていないため採らない。マーカーは、数千件を毎フレーム全件描くと目標（4 ms）を超えるため、設計で抑える（下の表）。

#### 条件

- `main`（`2bbd38a`）に、試作を足したビルド（Release x64）。試作のコードは使い捨てのローカルブランチ `spike/389-p0`（`Diagnostics/Spike389/`）にあり、**`main` へはマージしない**。測定のスクリプトと生データは、実施者のハンドオフに保管する。
- Windows 11（10.0.26300）、AMD Ryzen AI 9 HX 370、モニター 2 枚（各 1920×1080、**表示倍率 100%**）。§11.10 の測定（表示倍率 150%・843×679 DIP）とは端末の状態が違い、**他の表示倍率は測っていない**。
- 描画面の大きさは 800×600 DIP と、最大化相当の 1900×1000 DIP（約 190 万画素）。入力は、コードから視点を直接動かす（合成の指やマウスは使わない）。表示面の入力の受け取りは、§11.11 で実装済みの `PanZoomInputAdapter` と同じものが使えるため、ここでは測っていない。
- 場所は、札幌の大通・丘珠・タイルの境界の 3 か所。ラスタは OpenStreetMap（ネットワーク。同じキャッシュを共有）、ベクターは OpenFreeMap（取得済み）。操作は、z10→z18 のジャンプ、z15〜19 の段階移動、z15→z19 の連続ズーム（150 刻み）、z17 のパン（150 刻み×6 px）、再訪。
- 各方式 3 回ずつ（重ね合わせは自前の 2 方式が 2 回ずつ、Mapsui が 3 回）。方式は、`SKXamlCanvas`（xaml）、`SKSwapChainPanel`（swap）、現行の Mapsui。
- **重ね合わせの Mapsui（2026-12-07 に追加）**: 製品の経路そのまま（`MapsuiMapFactory` の合成背景＝Esri 航空写真＋道路のベクター、`MapsuiMapView`、`ReplaceBackground`）。最大化相当（1900×1000）、同じ 3 地点・同じ操作、キャッシュを温めた後に 3 回。**下地が自前（OpenStreetMap の PNG）と違う（Esri の JPEG）**ため、描画間隔の比較は参考で、下地の取得・復号の差は分けていない。
- **測定の限界**: 描画間隔は 60 Hz の垂直同期（16.7 ms）で頭打ちになり、ラスタだけでは 3 方式を描画間隔で区別できない。「確定までの時間」は、最小 4 フレーム（約 66 ms）が下限のため、これも区別できない。区別できるのは、描画の CPU 時間と、重ね合わせ・マーカーを足したときの余裕だけである。

#### 結果

| 項目（中央値、最大化相当 1900×1000） | xaml（CPU） | swap（GPU） | Mapsui |
|---|---|---|---|
| ラスタ: 連続ズームの描画間隔 p95 | 16.9 ms | 17.6 ms | 17.0 ms |
| ラスタ: パンの描画間隔 p95 | 16.9 ms | 17.4 ms | 17.3 ms |
| ラスタ: 50 ms 超の停止（9 回の合計） | 0 | 1 | 0 |
| ラスタ: 描画の CPU 時間 p95（連続ズーム） | 6.8 ms | 1.9 ms | 測っていない |
| ラスタ＋ベクター: 連続ズームの描画間隔 p95 | 27.6 ms（50 ms 超 4 回） | 49.5 ms（同 15 回） | 25.6 ms（同 7 回。下地は Esri） |
| ラスタ＋ベクター: パンの描画間隔 p95 | 16.9 ms | 33.6 ms | 18.8 ms（同 0 回） |
| ラスタ＋ベクター: 描画の CPU 時間 p95（連続ズーム） | 約 11 ms | 約 1.6 ms | 測っていない |

- 800×600 では、ラスタ＋ベクターの xaml は連続ズーム・パンとも 60 Hz のまま（描画間隔 p95 16.9 ms、50 ms 超 0 回）。swap は 34 ms 前後（30 Hz）に落ち、50 ms 超が 38 回あった。**swap の落ち込みの原因は未調査**（描画の CPU 時間は 1 ms 前後で、GPU 側の待ちか、ベクター画像のテクスチャ化の可能性がある）。
- xaml の描画は、最大化相当の連続ズームで、ラスタだけなら p95 6.8 ms、ベクターを足すと約 11 ms。16.7 ms に収まるが、**表示倍率 150%〜200% では画素が 2.25〜4 倍になる**ため、余裕は小さい。ここで別の表示倍率を測っていない。
- **ベクターの重ね合わせの位置**: 描いた時点の画像を、現在の視点（中心・解像度）の矩形へ拡大・移動して描く既存の計算（`ViewExtentPlacement`）を、そのまま使えた。古い画像を拡大・移動して描いた結果と、その視点で描き直した結果を、道路の線の画素で比べると、4 象限とも 0 px のずれ（一致率 88〜90%）。ラスタの道路とベクターの縁取りの重なりは、合成画像（z18）の目視で、二重の縁が出ないことを確認した。**道路の色から機械的にずれを測る試みは、道路の幅・色の違いで結論が出なかった**ため、絶対位置の保証は目視にとどまる。
- ベクターの再描画は、コーディネーター（`ViewExtentRenderCoordinator<SKImage>`）をそのまま使えた（Mapsui の型は不要）。失敗は 0 件。

#### マーカーと PNG 保存（描画面に依存しない部分。800×600、表示範囲に全件が入る最悪の場合）

| 件数 | 自前の描画（スプライト 1 枚ずつ） | 自前（`DrawAtlas`） | Mapsui | 自前のヒット判定（格子） | 矩形選択 |
|---|---|---|---|---|---|
| 1,000 | 1.6 ms | 2.1 ms | 12.9 ms | 0.001 ms 未満 | 0.001 ms 未満 |
| 5,000 | **7.6 ms** | 10.4 ms | 54.9 ms | 0.001 ms 未満 | 0.001 ms |
| 20,000 | 30.2 ms | 41.6 ms | 221 ms | 0.001 ms | 0.002 ms |

- ヒット判定・矩形選択は、画面座標の格子（64 DIP）で、5,000 件でも 1 ms を大きく下回る（目標の 1 ms 以内）。格子の構築は 5,000 件で 0.2 ms、20,000 件で 6 ms。全件の線形走査の結果と一致することを、各回で確認した。
- 描画は、5,000 件で 7.6 ms となり、**S4 の目標（4 ms 以内）を超える**。ただし Mapsui の約 55 ms の 1/7 で、現行より大きく改善する。目標を満たすには、①画面の外の点を描かない、②パン中は、マーカー層を別の画像に描いて平行移動だけにする、③ズームが小さいときは束ねる、のいずれか（または組み合わせ）が要る。実装の PR で決める。`DrawAtlas` は CPU 描画では遅く、採らない。
- PNG 保存の合成: 自前の面は、ラスタ・ベクター・（マーカー）を、画面とは別の `SKSurface` へ同じ描画コードで描いて、PNG へ符号化できる（z14・z16・z18 で保存できた。ラスタのみ・オーバーレイのみの分解画像も保存できる。目視で見たのは z18 の合成画像だけ）。帰属表示の合成と、取得の完了待ち（#366 の「必要なタイルをすべて取得してから描く」）は、実装の PR で行う。

#### 慣性・ホイール・回転と傾き

- 慣性とホイールの補間は、このスパイクでは作っていない。§11.11 のとおり、慣性は速さの追跡（`FlingTracker`、Core）と減速の計算、ホイールは段階ズームと 600 ms の補間で、いずれも Mapsui の型に依存しない計算へ移せる。実装の PR で、画像プレビューと同じ型へそろえるか、地図の現行の挙動を再現するかを決める（§11.11 の「二重実装の残り」）。
- 回転と傾き: 試作の視点は、中心・解像度・大きさだけで、回転はない。タイル・ベクター画像を、回転した視点で描くには、描画の行列に回転を足すだけで済む見込みだが、ヒット判定・矩形選択の座標変換とあわせて、実装の PR で確かめる。**傾き（俯瞰）はこのスパイクでは確かめていない**。

#### 既存の設計への示唆

- 自前のラスタ取得は、同時取得数を自分で決める必要がある。`PhotoMapStudio.Tiles` の OpenStreetMap の既定（1 件・125 ms 間隔）は、取得元の利用規約に基づく上限で、連続ズームの追従には足りない場合がある。試作は 4 件で測ったが、**本番の上限は、利用規約を確かめてから決める**。
- 自前の表示面は、`ViewExtentRenderCoordinator<T>`・`ViewExtentPlacement`・`SharedResource<T>`・`WebMercator`・`MapViewState` など、すでに Mapsui 非依存の Core の部品の上に作れる。足りないのは、ラスタのタイル階層の計画（どの階層・タイルを描くか）、祖先タイルでの代替描画、タイルの保管と取得である。

#### 実装の順序（提案。1 PR ずつ）

1. Core: 視点の計算と補間（慣性・ホイール）。
2. Core: ラスタのタイル階層の計画（必要なタイルの列挙・代替描画の計画）。
3. 自前の `IMapSurface`（`SKXamlCanvas`）。開発用のスイッチ（環境変数）で、Mapsui と並行して動かす。
4. マーカー・矩形選択（格子のヒット判定、画面外の除外）。
5. 帰属表示・PNG 保存。
6. 慣性・ホイールの接続。
7. **同じ下地・キャッシュ条件で、自前と現行を再比較**（満たせなければ方式を見直す）。そのうえで、既定を自前へ切り替え、Mapsui とスイッチを削除する。

**進捗と順序の見直し（2026-12-07）**:

- 1〜4 は実装済み（#439・#440・#441・#443〜#446）。環境変数 `PHOTO_GEO_EXPLORER_MAP_ENGINE=skia` のときだけ、視点・ラスタ背景・マーカーの描画とクリック判定・選択枠が自前の表示面で動く。
- 実装してみて、上の 5 を次の 3 つに分けた。ベクター・合成の背景は、元の 7 項目に無かったが、既定の切り替えの前に必要なので、**5b として追加**する。
  - **5a 画面の帰属表示**（Skia の描画・クリック。Mapbox のロゴ（SVG）を含む）。`Svg.Skia` を直接参照にした（Mapsui を外した後も要るため）。配置は `MapAttributionLayout.PlaceLinks` に集約し、Mapsui のウィジェットも同じ配置を使う（実際のウィジェットとの位置の一致をテストで固定）。
  - **5b ベクター・合成の背景**（`PhotoMapStudio.Rendering` の確定描画を、自前の表示面の背景として描く。Esri・Mapbox の航空写真＋道路名の合成を含む）。
    - 実装済み（#450）。描画の要求の変換・事前デコード・欠落の記録・描画器の生成は、Mapsui 側と共通の `VectorFrameSource`・`VectorTileRendererFactory` に集約した。表示は `SkiaVectorBackground`（表示範囲の画像を視点に合わせて描く）と `SkiaCompositeBackground`（航空写真の上へ、地を塗らない道路を重ねる）。
  - **5c PNG 保存**。保存は表示面とは独立の `IMapImageExporter`（現行は Mapsui 実装）なので、Skia の実装を別に作る。ラスタ・ベクター・合成・マーカー・帰属表示の合成と、取得の完了待ちが要り、5b の背景の描画を使うため、5b の後に行う。
    - 実装済み（#451）。`SkiaMapImageExporter` が、保存用の背景（ラスタは画面と同じ描画を必要なタイルが届くまで繰り返す／ベクターは `VectorFrameSource.RenderCompleteAsync` の確定描画）にピンと帰属表示を重ねて PNG にする。取得・復号に失敗したタイルは `TileImageStore.FailedCount`（取得中の一覧から外れるのと同じ臨界区間で確定）で検出して失敗にする。エンジンは `IMapEngine.CreateImageExporter` で保存も切り替える。
- **順序 6 慣性・ホイールの接続**: 実装済み。Mapsui の現行の動きを、時刻から求める形で Core に移した（実機で従来の距離に合わせた §11.11 の方針を引き継ぐ）。
  - 慣性（`FlingMotion`）: 滑る時間は速さ÷10 ミリ秒（上限 1 秒、速さ 100 未満・16 ミリ秒未満は滑らせない）。速さは `1 - SinIn` で落ち、移動量は `速さ × 時間 × (2/π) × sin(π/2 × 経過の割合)`。Mapsui の 16 ミリ秒ごとの加算と、各ステップの中点で足した和が一致することをテストで固定した（描画の間隔に左右されない）。
  - ホイール（`ViewTransition`）: 中心と解像度を `QuarticOut` の同じ割合で線形に補間する。終わりの中心を「基準の下の地点が動かない」ように決めるので、補間の途中でも基準は動かない。目標は `WheelZoomPlanner`（補間中は前の目標から数える）。補間が手の操作で止められたときは `Reset` で、次のノッチを実際の解像度から数える（Mapsui にない小さな改善）。
  - `MapViewMotion` が慣性と補間を 1 つずつ持ち（同時に動くのは 1 つ。新しいものが置き換える）、`Advance` で時刻の視点を `MapViewport` へ反映する。`SkiaMapView` は動いている間だけ `CompositionTarget.Rendering` で `Advance` を呼ぶ。
  - 手でドラッグ・ピンチ・`SetView`・マーカーの表示で動かしたときは、動いているものを止める。矩形選択（パンの固定）の間は速さに数えず、離した後も滑らせない。
  - 実アプリ（skia、OpenStreetMap）で、ホイール 1 ノッチが z18.0 から z19.0 へ補間され、基準（ピン）が動かないこと、約 1,200 px/s・108 px のドラッグを離すと約 60 px 余分に滑って止まることを確認した。
  - **未確認（順序 7 の同条件の比較で確認する）**: 補間・慣性中のタイル要求の数（Mapsui との比較。現状は描画のたびに要求を更新する）、実機のタッチ、125〜200% の表示倍率、`Tapped` の二重発火（Ctrl クリックの選択）。

**未確認**: 表示倍率 125%〜200%、`SKSwapChainPanel` の落ち込みの原因、合成の入力（マウス・タッチ）での実機の操作感、Esri・Mapbox の背景、ホバー、傾き、2 枚のモニターの倍率が違う環境。これらは、実装の PR の実機確認（v2.0.0 の最終確認を含む）で確かめる。

#### 順序 7 の比較の結果（2026-12-07）

**判定: 未達。既定の切り替えと Mapsui の削除は行っていない。** 方針（下の「決めること」）の合意後に、直して測り直す。

**測り方**: 製品の計測モード（`Panes/Map/Benchmark/`）。環境変数 `PHOTO_GEO_EXPLORER_MAP_BENCHMARK=<出力先>` で起動し、`PHOTO_GEO_EXPLORER_MAP_ENGINE`（未設定は Mapsui）のエンジンを、同じ台本で操作する。操作は利用者の入力と同じ `IMapSurface` の経路で、札幌の 2 地点・ピン 100 件、ジャンプ（z10→z17）・ドラッグ・ピンチ（z15→z19）・ホイール 4 ノッチずつ・慣性。背景は `..._BACKGROUND`、大きさは `..._SIZE`、タイルのキャッシュは `..._CACHE` で指定し、エンジンごとに別の空のキャッシュを「未取得」、同じものでの 2 回目を「取得済み」とした。端末は §11.12 の「条件」と同じ（表示倍率 100%）。**各条件 1 回**。

| 背景・大きさ | 状態 | 描画間隔 p95（Mapsui／自前） | 50 ms 超の停止 | ジャンプ後に揃うまで | HTTP 要求（全体） |
|---|---|---|---|---|---|
| OpenStreetMap 800×600 | 未取得 | 17.1〜20.1／17.2 ms 以下 | 0／0 | 479／1,950 ms | 177／176 |
| OpenStreetMap 800×600 | 取得済み | 17.1〜19.0／17.0〜17.5 ms | 0／1 | 65／74 ms | 0／46 |
| 地理院 標準 1900×1000 | 未取得 | 16.9〜21.9／17.6〜25.9 ms | 0／0 | 2,154／2,647 ms | 378／356 |
| 地理院 標準 1900×1000 | 取得済み | 17.9〜22.2／17.3〜26.0 ms | 0／13（最大 381 ms） | 65／499 ms | 0／112 |
| Esri 航空写真＋道路名 1900×1000 | 未取得 | 21.0〜33.1／41.6〜62.2 ms | 0／85 | 1,459／5,539 ms | 534／490 |
| Esri 航空写真＋道路名 1900×1000 | 取得済み | 17.5〜32.8／40.0〜73.8 ms | 0／77（最大 636 ms） | 74／607 ms | 1／120 |
| OpenFreeMap ベクター 1900×1000 | 未取得 | 17.8〜25.9／17.6〜25.8 ms | 0／0 | 157／299 ms | 72／73 |
| OpenFreeMap ベクター 1900×1000 | 取得済み | 16.9〜26.5／17.4〜23.3 ms | 0／0 | 73／107 ms | 1／1 |

描画間隔は操作（ドラッグ・ピンチ・ホイール・慣性）ごと・地点ごとの p95 の最小〜最大。停止は全操作の合計。

**原因 1: 再描画の要求をまとめていない（確認済み）**。`SkiaMapView` は、視点の変化と、タイルが 1 枚届くたびに `SKXamlCanvas.Invalidate` を呼び、そのたびに全面を描き直す（1900×1000 で 1 回 12〜17 ms）。内訳の計測では、復号はほぼすべてバックグラウンドで、停止の原因ではなかった。使い捨ての変更で再描画を 1 フレーム 1 回にまとめると（取得済みの 2 条件）、次のようになった。

| 背景（取得済み、自前） | 描画回数 | 描画間隔 p95 | 停止 | ジャンプ後に揃うまで |
|---|---|---|---|---|
| 地理院 標準 | 1,428 → 803 | 16.9〜17.3 ms | 13 → 0（最大 22 ms） | 516 → 66 ms |
| Esri 航空写真＋道路名 | 2,304 → 913 | 18.3〜28.3 ms | 66 → 0（最大 44 ms） | 607 → 91 ms |

この変更はコミットしていない。未取得の状態では測っていない。

**原因 2: 取得のレート制御（値は確認済み）**。自前は `PhotoMapStudio.Tiles` の制御を通る（OpenStreetMap は同時 1 件・125 ms 間隔、Esri は同時 2 件・125 ms、地理院は同時 4 件・50 ms）。未取得の状態で揃うまでの時間は、要るタイル数 × 間隔と合う。Mapsui（BruTile）は間隔を空けない。[OpenStreetMap のタイル利用規約](https://operations.osmfoundation.org/policies/tiles/)（2026-12-07 に確認）には、同時接続数・間隔の数値の指定はなく、固有の User-Agent、キャッシュの尊重、表示中のタイルだけの取得（先読み・一括取得の禁止）が求められている。**Esri の利用条件は確認していない**。

**取得済みでも要求が出る（原因はコードからの推定）**: 自前は操作中も描くたびに要るタイルを置き換え、外れた取得は取り消すため、途中の階層は始めては取り消されて、キャッシュに残らないと考えられる。Mapsui は操作の終了時に要求する。全体の要求数（未取得）は同程度。

**未測定**: 表示倍率 125〜200% と 4K（自前は CPU 描画で、画素数に比例して重くなる）、Mapbox、実機のタッチ。

**決めること**:

1. 原因 1 は、再描画を 1 フレーム 1 回にまとめて直し、全条件を測り直す。
2. 原因 2 は、いまの制御を保つ（未取得の表示が遅いまま）か、画面の表示用に緩める（配信元の利用条件を確認して値を決める）か。
3. 操作中の要求は、いまのままにするか、操作の終了まで控えるか。

#### 順序 7 の再測定（再描画と取得間隔の調整後、2026-12-07）

**合意（2026-12-07）**: 原因 1 は直す。原因 2 は画面の表示で間隔を外す。操作中の要求は、測り直してから決める。

**変更**: ①`FrameRepaintCoalescer` で、最初の再描画の要求はすぐに描き、次の画面の更新までに届いた要求は 1 回にまとめる。②画面の表示のラスタは、同時取得数の上限（OpenStreetMap 1・Esri 2・地理院 4）を保ち、間隔を空けない。地図画像の保存は間隔を空ける。Esri のサービス別の利用条件（[E300](https://www.esri.com/content/dam/esrisites/en-us/media/legal/product-specific-terms-of-use/e300.pdf)、2026-12-07 に確認）と、地理院の一覧・利用規約の読めた範囲に、同時数・間隔の指定はない。[OpenStreetMap の利用方針](https://operations.osmfoundation.org/policies/tiles/)にも数値の指定はない（地理院の「地理院タイルのご利用について」は本文を取得できず、未確認）。

同じ計測モードで、全条件を空のキャッシュから測り直した（各条件 1 回。Mapsui の値は、通信の状況で前回と違う）。

| 背景・大きさ | 状態 | 描画間隔 p95（Mapsui／自前） | 50 ms 超の停止 | ジャンプ後に揃うまで | HTTP 要求（全体） |
|---|---|---|---|---|---|
| OpenStreetMap 800×600 | 未取得 | 17.0〜18.1／16.8〜17.4 ms | 0／0 | 528／682 ms | 177／231 |
| OpenStreetMap 800×600 | 取得済み | 16.9〜18.0／16.9〜17.3 ms | 0／0 | 66／65 ms | 0／44 |
| 地理院 標準 1900×1000 | 未取得 | 16.8〜18.5／16.8〜17.3 ms | 0／0 | 1,144／406 ms | 378／555 |
| 地理院 標準 1900×1000 | 取得済み | 16.8〜19.1／16.9〜17.4 ms | 0／0 | 58／66 ms | 0／159 |
| Esri 航空写真＋道路名 1900×1000 | 未取得 | 17.4〜31.5／17.7〜30.1 ms | 0／1（最大 55 ms） | 2,441／1,027 ms | 534／623 |
| Esri 航空写真＋道路名 1900×1000 | 取得済み | 17.4〜31.2／18.2〜29.8 ms | 1／0 | 65／82 ms | 1／158 |
| OpenFreeMap ベクター 1900×1000 | 未取得 | 16.9〜24.0／16.8〜19.8 ms | 0／0 | 166／357 ms | 72／73 |
| OpenFreeMap ベクター 1900×1000 | 取得済み | 16.9〜26.3／16.8〜19.7 ms | 0／0 | 74／107 ms | 1／1 |

- **描画間隔と停止は、Mapsui と同等になった**。Esri の合成のホイールは、両方とも p95 約 30 ms で、目安の 20 ms を超える。
- **揃うまでの時間**: 未取得では、地理院と Esri は Mapsui より速く、OpenStreetMap は約 150 ms、ベクターは約 190 ms 遅い。取得済みでは、OpenStreetMap と地理院はほぼ同じで、Esri は約 20 ms、ベクターは約 30 ms 遅い。
- **HTTP 要求は、現行より多い（未解決）**。増えるのはズーム操作だけで、ジャンプ・ドラッグは自前のほうが少なく、慣性は両方 0。間隔を外したことで、途中の階層の要求が実際に出るようになった。

| 未取得の要求（Mapsui／自前） | ジャンプ | ドラッグ | ピンチ | ホイール |
|---|---|---|---|---|
| OpenStreetMap | 57／31 | 25／21 | 38／90 | 0／40 |
| 地理院 標準 | 133／85 | 48／35 | 27／188 | 0／109 |
| Esri 航空写真＋道路名 | 139／93 | 48／35 | 108／212 | 0／97 |

**決めること（残り）**: ピンチ・ホイールで拡大・縮小している間は、タイルを要求せず手元のもの（親の階層の拡大など）で描き、止まってから要求するか。ドラッグは、いまのままにする。

#### 順序 7 の拡大・縮小中の取得の調整（2026-12-07）

**合意（2026-12-07）**: 当初は「拡大・縮小中は要求せず、止まってから要求する」（案 A）に合意して実装した。実アプリで、ホイールで 4 段縮小すると約 0.9 秒、画面全体が灰色になると分かった（子のタイルの代用は 1 階層だけで、写真の位置へ直接移った直後は祖先のタイルが手元に無いため）。そこで、**ホイールは回した時点で行き先の視点のタイルだけを要求する**（案 B）に改めて合意した。ピンチは行き先が分からないので、指を離すまで要求しない。ドラッグと慣性は変えない。ベクターは要求数が Mapsui と同程度なので変えない。

**変更**: 表示面が拡大・縮小の途中かと行き先（`MapZooming`）を持ち、描画で背景へ渡す。ラスタ背景は、途中の視点のタイルを要求しない。拡大・縮小が終わったら、視点が変わらない場合も描き直す。

**未取得の HTTP 要求（全操作の合計）**

| 背景・大きさ | Mapsui | 調整前（#454） | 案 A | 案 B（採用） |
|---|---|---|---|---|
| OpenStreetMap 800×600 | 177 | 231 | 129 | 161 |
| 地理院 標準 1900×1000 | 378 | 555 | 282 | 388 |
| Esri 航空写真＋道路名 1900×1000 | 534 | 623 | 399 | 472 |

**案 B の測定**（同じ計測モード、各条件 1 回、空のキャッシュから。値は Mapsui／自前）

| 背景 | 状態 | 描画間隔 p95 | 50 ms 超の停止 | ジャンプ後に揃うまで（2 地点の平均） | ホイール操作の要求 |
|---|---|---|---|---|---|
| OpenStreetMap | 未取得 | 16.9〜18.0／16.9〜17.4 ms | 0／0 | 540／606 ms | 0／32 |
| OpenStreetMap | 取得済み | 16.9〜18.5／16.9〜17.5 ms | 0／0 | 65／66 ms | 0／25 |
| 地理院 標準 | 未取得 | 16.8〜18.0／16.8〜17.3 ms | 0／0 | 1,334／486 ms | 0／104 |
| 地理院 標準 | 取得済み | 16.8〜18.9／16.9〜17.3 ms | 0／0 | 66／66 ms | 0／59 |
| Esri 航空写真＋道路名 | 未取得 | 17.0〜30.2／16.8〜29.5 ms | 0／1 | 1,424／1,070 ms | 0／73 |
| Esri 航空写真＋道路名 | 取得済み | 17.3〜30.1／16.8〜29.4 ms | 1／1 | 77／82 ms | 0／53 |
| OpenFreeMap ベクター | 未取得 | 17.6〜25.9／16.8〜19.6 ms | 0／0 | 165／398 ms | 0／0 |
| OpenFreeMap ベクター | 取得済み | 17.2〜25.6／16.8〜19.6 ms | 0／0 | 74／107 ms | 0／0 |

- **ラスタの要求の総数は、現行と同程度になった**（未取得で −9%・+3%・−12%）。順序 7 の条件を満たす。
- **ホイールの要求は残る**。計測のホイールは約 200 ms おきに回すので、ノッチごとの行き先を要求し、次のノッチで取り消す。取り消した分は端末に保存されないため、取得済みの状態でも繰り返し要求する。Mapsui が 0 なのは、途中の階層を直前の操作で取得して保持しているためとみられる（未確認）。
- **ピンチの後に揃うまで**は、OpenStreetMap で 583 ms と Mapsui の 349 ms より遅い（指を離してから要求するため。同時取得数は 1）。地理院と Esri は Mapsui より速い。
- 未取得のジャンプは今回の変更が働かない操作で、値は通信でばらつく。別に 3 回ずつ測ると、OpenStreetMap は Mapsui 466〜684 ms／自前 554〜748 ms、ベクターは Mapsui 81〜268 ms／自前 249〜398 ms だった。
- 実アプリ（Esri 航空写真、端末にキャッシュ済み）の 4 段縮小では、端に一瞬の欠けが出るだけで、約 0.9 秒で鮮明になった（Mapsui は約 1.4 秒で、途中は単色）。キャッシュが無い場合の見え方と、実機のピンチは未確認。

#### 順序 7 の既定の切り替え（2026-12-07）

**合意（2026-12-07）**: 先に既定を自前のエンジンへ切り替え、実アプリで確かめてから、別の PR で Mapsui を削除する。切り替えの後も、削除までは `PHOTO_GEO_EXPLORER_MAP_ENGINE=mapsui` で比べられる。

**切り替えの確認で見つけた欠陥（修正済み）**: ラスタのタイルを画素の途中の位置に描いていたため、等倍でも補間がかかり、全体がぼやけていた。順序 7 の比較は描画の速さと要求の数が中心で、画質を比べていなかった。タイルの辺を物理ピクセルへ丸めて描くように直した。

**実アプリの確認**（表示倍率 100%、環境変数なし。Mapsui と同じ操作で比較）

| 項目 | 結果 |
|---|---|
| 全 11 背景の表示（地図・写真ピン・帰属表示。Mapbox はロゴを含む） | 表示でき、エラーログなし |
| 地理院の標準・航空写真、OpenFreeMap ベクターの画素 | Mapsui と完全に一致（差 0） |
| 複数の写真の選択（全ピンが入る視点） | Mapsui と同じ（上端のピンの頭が少し欠けるのも同じ） |
| ピンのクリック、Ctrl クリック、Ctrl ドラッグの矩形選択 | Mapsui と同じ結果 |
| ホイール、ドラッグ、道路を重ねた航空写真 | 動作する |
| 地図画像の保存（PNG の実ファイル） | 表示範囲と同じ大きさで保存できた |

**未確認**: 表示倍率 125〜200%、実機のタッチ（ピンチ）。

**Mapsui の削除で扱うこと**: 以前のラスタのキャッシュ（`Cache\Tiles` の直下の背景ごとのディレクトリ）の扱い、計測モードと環境変数の削除、README・`AgentGuidelineSource.md`・ストアの掲載文・`docs/ManualTestChecklist.md` の記述、CHANGELOG の開発中の項目の整理。

#### 順序 7 の Mapsui の削除（2026-12-07）

既定の切り替えの後、利用者の確認（表示倍率を含む）を経て、Mapsui を削除した。

- 削除したもの: `Panes/Map/MapsuiAdapter`、計測モード（`Panes/Map/Benchmark`）、エンジンを選ぶ環境変数、パッケージ `Mapsui`・`Mapsui.WinUI`・`Mapsui.Nts`・`Mapsui.Rendering.Skia`（と間接の BruTile など）。
- 残したもの: 表示面の契約（`IMapEngine`・`IMapSurface`・`IMapView`・`IMapBackground`）。View と ViewModel が描画の型を知らない形と、単体テストでの差し替えを保つ。
- 以前のラスタのキャッシュ: 起動時に削除する（`LegacyRasterTileCache`。背景ごとのディレクトリと、初期の版の階層番号のディレクトリ）。ベクターのキャッシュは引き続き使う。
- `NetTopologySuite.Features` は、Mapsui 経由で解決していた版（2.1.0）が下がらないよう、使っている Core に直接参照を置いた。

### 俯瞰（#502。2026-12-27 着手）

決めた仕様と PR の順番は Issue #502 にある。ここには、コードを読むだけでは分からないことを残す。

- **投影の正本**: アプリの `MapViewProjection` と `PhotoMapStudio.Rendering`（0.10.0 以降の `VectorViewRequest.Pitch`）が、同じ投影の式を別々に持つ。カメラから中心までの距離は、表示面の高さの 1.5 倍。片方だけを変えるとピンと地図がずれるので、`MapViewProjectionTests.TheVectorMapIsDrawnWithTheSameProjection` が両者の位置を比べる。
- **カメラより後ろの地面**: 傾けると、地面の一部がカメラの後ろに回る。そのまま割り算すると反転して画面に現れるため、`ToScreen` は無限遠を返す（ピン・ヒット判定・囲む選択のどれにも当たらない）。
- **地平線より上**: ドラッグで画面の外へ出たときに限り、地平線より上の位置を地面へ直すことがある。遠くへ飛ばないよう、奥行きに下限を置く。画面の中の位置は、上限の 45 度でも地平線より下にある。
- **タイル選び**: 画面に写る地面は台形になる。それを囲む矩形ではなく、台形と重なるタイルだけを選ぶ。
- **カメラの後ろへ続く輪**: 1 つのパスに、カメラの後ろへ出ていく輪郭と後ろから入ってくる輪郭が混ざると、Skia は両者をつないで関係のない所を塗る（東京駅の線路で確認）。Skia に渡す前に切り落とす。ベクター地図は `PhotoMapStudio.Rendering` の `CameraFront`、字地名の境界は `PlaneTransform.MapRing` が受け持つ。
- **操作中の描画**: 傾いた地図では、直前の画像やタイルを射影変換で置く。CPU では遅いので、`SkiaPlane` が画面を横の帯に分けて並列に描く（1920×1000 全体の中央値は、表示倍率 100 / 150 / 200% で 16 / 18 / 31 ms。並列にしないと 18 / 44 / 81 ms）。UI スレッドの待機中にほかの処理が割り込むと描画へ再入し得るので、`Parallel.For` を使わず、割り込まれない待ち方をする。
- **操作中の描き直し**: ボタンやキーで傾けるときは、途中の向きを描かず、行き先だけを画面より 1.3 倍広く描く。止まったら画面の大きさで描き直す。
- **建物の立体表示**: `PhotoMapStudio.Rendering`（0.11.0 以降の `VectorViewRequest.ExtrudeBuildings`）がベクター画像の一部として描く。アプリは高さを扱わないので、操作中は直前の画像の建物も地面と同じ射影で動き、止まると正しい形に描き直される。ピンのヒット判定にも建物は関係しない。効くのは、建物の高さを持つ OpenFreeMap の地図だけ。
