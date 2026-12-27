# PhotoGeoExplorer

[![Microsoft Store](https://get.microsoft.com/images/en-us%20dark.svg)](https://apps.microsoft.com/detail/9P0WNR54441B)

PhotoGeoExplorer は、写真の位置情報を地図上に表示する Windows デスクトップアプリです。
Windows 10/11 を対象とし、WinUI 3 と SkiaSharp で地図を描画します。

## インストール

### winget 経由

Windows 10/11 のターミナル（PowerShell または コマンド プロンプト）で以下のコマンドを実行してインストールできます。

```powershell
winget install --id 9P0WNR54441B --source msstore
# または名前指定
winget install --exact PhotoGeoExplorer --source msstore
```

### Microsoft Store 経由

[Microsoft Store](https://apps.microsoft.com/detail/9P0WNR54441B) から入手・インストールできます。

> [!NOTE]
> - MSI インストーラーによる配布は v1.5.1 で終了しました。
> - ストア申請/運用メモは [`docs/MicrosoftStore.md`](docs/MicrosoftStore.md)、WACK 結果は [`docs/WACK-TestResults.md`](docs/WACK-TestResults.md) を参照してください。

## ステータス

- Microsoft Store で公開済み: https://apps.microsoft.com/detail/9P0WNR54441B
- GitHub リリース: https://github.com/scottlz0310/PhotoGeoExplorer/releases/latest

## 現在の機能

- ファイルブラウザ（フォルダ選択、検索/画像フィルタ、パンくず、表示切替）
- ファイル操作（新規フォルダ/移動/リネーム/削除、ドラッグ&ドロップ）
- EXIF/GPS 抽出、複数選択の地図マーカー表示と自動フィット
- **地図上での矩形選択**: Ctrl + ドラッグで複数の写真を一括選択
- 地図マーカークリック時のツールチップ（撮影日時、カメラ、ファイル名、解像度、Google Maps リンク）
- 背景地図の切り替え（OpenStreetMap、Esri 航空写真、航空写真＋道路名）
- OpenFreeMap ベクター地図（道路名を優先した表示が新規インストールの初期設定）
- 国土地理院の地図（標準・淡色・航空写真・ベクター）
- 背景・サイズ・ズーム・文字の大きさを選んで地図を画像として保存
- 地図の回転と、斜めに見下ろす俯瞰（右上の円形ボタン、Shift + ドラッグ、右ドラッグ、2 本指、キーボード）
- 俯瞰での建物の立体表示（OpenFreeMap、ズーム 17 以上）
- 撮影方向が記録された写真は、向きと画角を地図に扇形で表示し、その方向を上にして見られる
- 取り込み済みの地域データから、字地名の境界を地図に重ねて表示
- Mapbox Satellite（利用者自身のアクセストークンを設定した場合）
- 画像プレビュー（ズーム/パン/最大化、前後ナビ）
- 地図表示とオフラインタイルキャッシュ
- 設定の永続化、言語/テーマ切替、設定のエクスポート/インポート
- アップデート通知（GitHub Release 参照）
- `%LocalAppData%\PhotoGeoExplorer\Logs\app.log` へのアプリログ出力（1 MB ごとに世代管理し、最大 5 ファイル）

## 今後の方向性

- 長期的機能追加に向けた設計見直し
- パフォーマンス/非同期最適化
- Microsoft Store 版の改善とフィードバック反映

## 技術スタック

- .NET 10 / C# (WinUI 3, Windows App SDK)
- 地図描画は SkiaSharp（ベクター地図は PhotoMapStudio.Rendering）
- EXIF 抽出に MetadataExtractor
- サムネイル/画像処理に SixLabors.ImageSharp
- 字地名の判定（空間インデックス・Shapefile の読み込み）に NetTopologySuite

## アーキテクチャ

PhotoGeoExplorer は **Shell + Pane** アーキテクチャを採用しています：

- **MainWindow (Shell)**: レイアウトとペイン配置のみを担当
- **Pane (UserControl)**: 機能単位のUI + ViewModel + Service

この設計により、MainWindow の肥大化を防ぎ、機能の独立性とテスト容易性を確保しています。

詳細は [`docs/Architecture/PaneSystem.md`](docs/Architecture/PaneSystem.md) を参照してください。

**サンプル実装:**
- [`PhotoGeoExplorer/Panes/Settings/`](PhotoGeoExplorer/Panes/Settings/) - 設定Paneのサンプル実装

## 前提条件

- Windows 10/11
- .NET 10 SDK
- Visual Studio 2026 (WinUI 3 ワークロード。IDE で使う場合は任意)
- WebView2 Runtime

詳細は [Developer Guide](docs/DeveloperGuide.md) を参照してください。

## 開発インストール (Local Dev Install)

Store 提出用パッケージ相当をローカルでビルド・署名・インストールするには、以下のスクリプトを使用します（Windows SDK が必要です）。

```powershell
.\scripts\DevInstall.ps1
```

## ビルド (Core Build)

コマンドラインでの単純ビルド:

```powershell
dotnet restore PhotoGeoExplorer.sln
dotnet build PhotoGeoExplorer.sln -c Release -p:Platform=x64
```

## 実行

```powershell
dotnet run --project PhotoGeoExplorer/PhotoGeoExplorer.csproj -c Release -p:Platform=x64
```

## フォーマット/品質チェック

```powershell
dotnet format --verify-no-changes PhotoGeoExplorer.sln
dotnet build PhotoGeoExplorer.sln -c Release -p:Platform=x64 -p:TreatWarningsAsErrors=true -p:AnalysisLevel=latest
```

任意のフック（lefthook の版は `mise.toml`。`mise install` は PATH に入れないため、`mise activate` で有効化するか、コマンドに `mise exec --` を付ける）:

```powershell
mise install
lefthook install
```

## テスト

```powershell
dotnet test PhotoGeoExplorer.sln -c Release -p:Platform=x64
```

### カバレッジ（任意）

生成ファイルは `TestResults/` に出力されます。不要なら実行後に削除してください（git では除外済み）。

```powershell
dotnet test PhotoGeoExplorer.sln -c Release -p:Platform=x64 --collect "XPlat Code Coverage" --settings coverlet.runsettings
[xml]$x = Get-Content (Get-ChildItem -Recurse -Filter coverage.cobertura.xml TestResults | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
"Line: {0:P2}  Branch: {1:P2}" -f $x.coverage.'line-rate', $x.coverage.'branch-rate'
# 不要なら実行後に削除
Remove-Item -Recurse -Force TestResults
```

E2E は通常スキップします。UIA (FlaUI) による WinUI 自動化は、デスクトップの対話セッションが必要で
環境依存の不安定さがあるため、日常の品質確認は手動テストを重視する方針です。
実行する場合は `PHOTO_GEO_EXPLORER_RUN_E2E=1` を指定して手動環境で実行してください。

## MSIX (試験的)

MSIX を使う場合は、証明書の信頼登録が必要です。以下のスクリプトで、署名済みパッケージの生成とインストール（証明書含）を一括で行えます。

```powershell
./scripts/DevInstall.ps1
```

アンインストールする場合:

```powershell
./scripts/DevInstall.ps1 -Clean
```

管理者権限で動作し、証明書は LocalMachine にインポートされます。
既定では毎回リビルドし、既存ビルドを再利用したい場合は `-ReuseBuild` を指定します。
ストア向けパッケージ生成やテストの詳細は `docs/DeveloperGuide.md` を参照してください。

## ライセンス

このプロジェクトは MIT License の下でライセンスされています。詳細は [LICENSE](LICENSE) ファイルを参照してください。

## プライバシーポリシー

プライバシーポリシーは [こちら](https://photogeoexplorer.pages.dev/privacy-policy) で確認できます。
