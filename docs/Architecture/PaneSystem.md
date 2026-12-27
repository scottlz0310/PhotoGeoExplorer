# Pane System アーキテクチャガイド

## 概要

PhotoGeoExplorer では、MainWindow の肥大化を防ぎ、スリム化後の構成を維持するため、**Shell + Pane** アーキテクチャを採用します。

- **MainWindow (Shell)**: レイアウトとペイン配置のみを担当
- **Pane (View)**: 機能単位のUI + ViewModel + Service（Viewは UserControl または DataTemplate）

このドキュメントは、新しいPaneの作成方法と、アーキテクチャの責務境界を定義します。

> 更新（2026-02-20）: MainWindow スリム化（第2期、ISSUE #95 / PR-1〜PR-8）が完了し、MainWindow.xaml.cs は 619 行（目標 800 行以下）です。

**サンプル実装:**
- [`PhotoGeoExplorer/Panes/Settings/`](../../PhotoGeoExplorer/Panes/Settings/) - 設定Paneの実装
  - `SettingsPaneViewModel.cs` - ViewModel の実装（状態管理、コマンド、サービス連携）
  - `SettingsPaneService.cs` - Service の実装（I/O処理の分離）
  - `SettingsPaneView.xaml` - View の実装（ResourceDictionary + DataTemplate / `SettingsPaneTemplate`）
- [`PhotoGeoExplorer/Panes/Map/`](../../PhotoGeoExplorer/Panes/Map/) - 地図Paneの実装
  - `MapPaneViewModel.cs` - ViewModel の実装（地図の表示面の寿命、初期化と後始末の順序、機能ごとの部品の接続）
  - `MapSelectionPresenter.cs` - 選択された写真の地図への反映
  - `MapBackgroundViewModel.cs` / `MapBackgroundRequestResolver.cs` - 背景地図の切り替え / 実際に表示する背景の決定
  - `MapImageSaveViewModel.cs` - 地図画像の保存の可否と手順
  - `MapStatusViewModel.cs` - 地図に重ねる案内カード
  - `MapPaneService.cs` - Service の実装（タイルキャッシュ管理、座標計算）
  - `MapPaneViewControl.xaml` - View の実装（UserControl）
  - `MapPaneViewControl.xaml.cs` - View のコードビハインド（Map UIイベント/Flyout/EXIF位置選択）
- [`PhotoGeoExplorer.Tests/SettingsPaneViewModelTests.cs`](../../PhotoGeoExplorer.Tests/SettingsPaneViewModelTests.cs) - ViewModel のテスト
- [`PhotoGeoExplorer.Tests/SettingsPaneServiceTests.cs`](../../PhotoGeoExplorer.Tests/SettingsPaneServiceTests.cs) - Service のテスト
- [`PhotoGeoExplorer.Tests/MapPaneViewModelTests.cs`](../../PhotoGeoExplorer.Tests/MapPaneViewModelTests.cs) - ViewModel のテスト
- [`PhotoGeoExplorer.Tests/MapPaneServiceTests.cs`](../../PhotoGeoExplorer.Tests/MapPaneServiceTests.cs) - Service のテスト

## アーキテクチャ原則

### MainWindow の責務（Shell専任）

**✅ OK（MainWindowでやること）**

1. レイアウト（Grid / SplitView / Pane配置）
2. ペインの表示切替（どのPaneを出すか）
3. アプリ全体イベントの入口（Window閉じる等）
   - ただし、処理本体はServiceへ委譲
4. Composition Root（DI初期化・VM生成）

**❌ NG（MainWindowでやってはいけないこと）**

1. 業務ロジック
2. 状態管理（選択状態、編集状態、ロード状態…）
3. I/O（ファイル、DB、外部API、設定保存）
4. 増殖するイベントハンドラ
   - 何かやるならCommand/Serviceへ

### Pane の責務

**✅ Pane + PaneViewModel + Service で完結させる**

- UI表示とユーザー操作の受付
- ViewModel による状態管理
- Service によるビジネスロジックとI/O

**❌ 他のPaneへの直接参照は禁止**

- PaneA が PaneB を直接呼ぶ構造は密結合を生む
- 連携が必要な場合は以下を使用：
  - **WorkspaceState（共有状態ストア）**
  - **Messenger/Event（疎結合通信）**

## ディレクトリ構成

```
/PhotoGeoExplorer
  /Panes
    /Map
      MapPaneViewControl.xaml   # UI定義
      MapPaneViewControl.xaml.cs # コードビハインド
      MapPaneViewModel.cs       # ViewModel（部品の接続と寿命）
      MapSelectionPresenter.cs  # 選択された写真の反映
      MapBackgroundViewModel.cs # 背景地図の切り替え
      MapImageSaveViewModel.cs  # 地図画像の保存
      MapStatusViewModel.cs     # 案内カード
    /Preview
      PreviewPaneViewControl.xaml
      PreviewPaneViewControl.xaml.cs
      PreviewPaneViewModel.cs
    /FileBrowser
      FileBrowserPaneView.xaml
      FileBrowserPaneView.xaml.cs
      FileBrowserPaneViewModel.cs
    PaneViewModelDataTemplateSelector.cs  # VM→View解決
  /Services
    IPhotoService.cs
    PhotoService.cs
    ISettingsService.cs
    SettingsService.cs
  /State
    WorkspaceState.cs           # ペイン間共有状態
  /ViewModels
    IPaneViewModel.cs           # Pane VMインターフェース
    PaneViewModelBase.cs        # Pane VM基底クラス
    BindableBase.cs             # INotifyPropertyChanged実装
    MainViewModel.cs            # MainWindow用VM（Shell管理のみ）
```

## Pane の作成方法

### 0. Service を作成（ビジネスロジックとI/O処理）

Pane に対応する Service を作成し、I/O処理とビジネスロジックを分離します。

```csharp
using System;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.Panes.Settings;

/// <summary>
/// 設定Pane専用のサービス
/// I/O処理とビジネスロジックを分離
/// </summary>
internal sealed class SettingsPaneService
{
    private readonly SettingsService _settingsService;

    public SettingsPaneService()
        : this(new SettingsService())
    {
    }

    internal SettingsPaneService(SettingsService settingsService)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
    }

    public Task<AppSettings> LoadSettingsAsync()
    {
        return _settingsService.LoadAsync();
    }

    public Task SaveSettingsAsync(AppSettings settings)
    {
        if (settings is null)
        {
            throw new ArgumentNullException(nameof(settings));
        }

        return _settingsService.SaveAsync(settings);
    }
}
```

### 1. ViewModel を作成

`PaneViewModelBase` を継承し、`IPaneViewModel` を実装します。

```csharp
using System;
using System.Threading.Tasks;
using System.Windows.Input;
using PhotoGeoExplorer.ViewModels;

namespace PhotoGeoExplorer.Panes.Settings;

internal sealed class SettingsPaneViewModel : PaneViewModelBase
{
    private readonly SettingsPaneService _service;
    private string? _language;

    public SettingsPaneViewModel()
        : this(new SettingsPaneService())
    {
    }

    internal SettingsPaneViewModel(SettingsPaneService service)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        Title = "Settings";
        SaveCommand = new RelayCommand(async () => await SaveAsync().ConfigureAwait(false));
    }

    public string? Language
    {
        get => _language;
        set => SetProperty(ref _language, value);
    }

    public ICommand SaveCommand { get; }

    protected override async Task OnInitializeAsync()
    {
        // 設定の読み込み
        var settings = await _service.LoadSettingsAsync().ConfigureAwait(false);
        Language = settings.Language;
    }

    protected override void OnCleanup()
    {
        // クリーンアップ処理
    }

    protected override void OnActiveChanged()
    {
        // IsActiveが変更されたときの処理
    }

    private async Task SaveAsync()
    {
        // 設定の保存
        var settings = new AppSettings { Language = Language };
        await _service.SaveSettingsAsync(settings).ConfigureAwait(false);
    }
}
```

### 2. View を作成（UserControl もしくは DataTemplate）

**MapPaneViewControl.xaml（UserControl 例）**

```xml
<UserControl
    x:Class="PhotoGeoExplorer.Panes.Map.MapPaneViewControl"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
    xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
    mc:Ignorable="d">
    <Grid>
        <TextBlock Text="{Binding Title}" />
        <!-- 地図表示のUIコントロール -->
    </Grid>
</UserControl>
```

**MapPaneViewControl.xaml.cs（UserControl 例）**

```csharp
using Microsoft.UI.Xaml.Controls;

namespace PhotoGeoExplorer.Panes.Map;

public sealed partial class MapPaneViewControl : UserControl
{
    public MapPaneViewControl()
    {
        InitializeComponent();
}
}
```

**MapPaneTemplates.xaml（DataTemplate 例）**

```xml
<ResourceDictionary
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:vm="using:PhotoGeoExplorer.Panes.Map">
    <DataTemplate x:Key="MapPaneTemplate" x:DataType="vm:MapPaneViewModel">
        <Grid>
            <TextBlock Text="{Binding Title}" />
            <!-- 地図表示のUIコントロール -->
        </Grid>
    </DataTemplate>
</ResourceDictionary>
```

### 3. MainWindow.xaml に DataTemplate を追加 / 参照

**UserControl を使う場合（MainWindow 側でテンプレート定義）**

```xml
<Window.Resources>
    <DataTemplate x:DataType="vm:MapPaneViewModel">
        <panes:MapPaneViewControl DataContext="{Binding}" />
    </DataTemplate>
</Window.Resources>
```

**DataTemplate を ResourceDictionary に置く場合（マージして参照）**

```xml
<Window.Resources>
    <ResourceDictionary>
        <ResourceDictionary.MergedDictionaries>
            <ResourceDictionary Source="ms-appx:///Panes/Map/MapPaneTemplates.xaml" />
        </ResourceDictionary.MergedDictionaries>
    </ResourceDictionary>
</Window.Resources>

<!-- 使用例: -->
<ContentControl
    Content="{Binding CurrentPane}"
    ContentTemplate="{StaticResource MapPaneTemplate}" />
```

### 4. MainWindow で Pane を表示

**MainWindow.xaml に DataTemplate を追加**

```xml
<Window.Resources>
    <ResourceDictionary>
        <ResourceDictionary.MergedDictionaries>
            <!-- Settings Pane の DataTemplate を読み込み -->
            <ResourceDictionary Source="ms-appx:///Panes/Settings/SettingsPaneView.xaml" />
        </ResourceDictionary.MergedDictionaries>
    </ResourceDictionary>
</Window.Resources>
```

**MainWindow.xaml.cs で Pane を初期化**

```csharp
// MainWindow.xaml.cs
public sealed partial class MainWindow : Window
{
    private SettingsPaneViewModel? _settingsPane;

    private void InitializePanes()
    {
        // Settings Pane を初期化
        _settingsPane = new SettingsPaneViewModel();
        
        // 初期化処理（必要に応じて非同期で実行）
        _ = _settingsPane.InitializeAsync();
    }

    private void ShowSettingsPane()
    {
        // Settings Pane を表示する場合
        // ContentControl の Content に設定
        // または MainViewModel の CurrentPane プロパティに設定
    }
}
```

**メニューやコマンドから Pane を表示**

```xml
<!-- MainWindow.xaml -->
<MenuBarItem Title="Settings">
    <MenuFlyoutItem Text="Open Settings..." Click="OnOpenSettingsClicked" />
</MenuBarItem>
```

```csharp
// MainWindow.xaml.cs
private void OnOpenSettingsClicked(object sender, RoutedEventArgs e)
{
    ShowSettingsPane();
}
```

## MainWindow との統合パターン

### パターン1: ContentControl による表示切替

MainWindow に ContentControl を配置し、CurrentPane プロパティで切り替える方法。

```xml
<!-- MainWindow.xaml -->
<ContentControl Content="{Binding CurrentPane}" />
```

```csharp
// MainViewModel.cs
public class MainViewModel : BindableBase
{
    private IPaneViewModel? _currentPane;

    public IPaneViewModel? CurrentPane
    {
        get => _currentPane;
        set => SetProperty(ref _currentPane, value);
    }

    public void ShowSettingsPane(SettingsPaneViewModel settingsPane)
    {
        CurrentPane = settingsPane;
    }
}
```

### パターン2: ダイアログやフライアウトとして表示

設定Paneをダイアログとして表示する場合。

```csharp
private async Task ShowSettingsDialogAsync()
{
    var dialog = new ContentDialog
    {
        Title = "Settings",
        Content = _settingsPane, // SettingsPaneViewModel
        CloseButtonText = "Close",
        XamlRoot = Content.XamlRoot
    };

    await dialog.ShowAsync();
}
```

### パターン3: 専用ウィンドウとして表示

設定Paneを別ウィンドウで表示する場合。

```csharp
private void ShowSettingsWindow()
{
    var window = new Window
    {
        Title = "Settings"
    };
    
    var content = new ContentControl
    {
        Content = _settingsPane,
        ContentTemplate = (DataTemplate)Resources["SettingsPaneTemplate"]
    };
    
    window.Content = content;
    window.Activate();
}
```

## 命名規則

### ディレクトリとファイル

- **ディレクトリ名**: PascalCase（例: `/Panes/Map`, `/Panes/Preview`）
- **View**: `{機能名}PaneView*.xaml` / `{機能名}PaneView*.xaml.cs`
- **ViewModel**: `{機能名}PaneViewModel.cs`

### クラス名

- **View**: `{機能名}PaneView` または `{機能名}PaneViewControl`（例: `MapPaneViewControl`, `PreviewPaneViewControl`）
- **ViewModel**: `{機能名}PaneViewModel`（例: `MapPaneViewModel`, `PreviewPaneViewModel`）

### プロパティとフィールド

- **public プロパティ**: `PascalCase`
- **private フィールド**: `_camelCase`（アンダースコアプレフィックス）

## ペイン間通信

### WorkspaceState を使用した状態共有

```csharp
// WorkspaceState はアプリ全体で共有される状態
public class WorkspaceState : BindableBase
{
    private string? _currentFolderPath;

    public string? CurrentFolderPath
    {
        get => _currentFolderPath;
        set => SetProperty(ref _currentFolderPath, value);
    }
}

// Pane ViewModel で使用
public class FileBrowserPaneViewModel : PaneViewModelBase
{
    private readonly WorkspaceState _workspaceState;

    public FileBrowserPaneViewModel(WorkspaceState workspaceState)
    {
        _workspaceState = workspaceState;
    }

    public void NavigateToFolder(string path)
    {
        // 状態を更新すると、他のPaneも反応できる
        _workspaceState.CurrentFolderPath = path;
    }
}
```

### Messenger パターン（将来的な拡張）

疎結合なイベント通信が必要な場合は、Messengerパターンを使用します（実装は将来的に追加）。

## テスト方針

### Unit Test（優先）

- **PaneViewModel のテスト**: 状態遷移、コマンド実行、例外処理
- **Service のテスト**: ビジネスロジック、I/O、外部API呼び出し

### Integration Test

- Service と ViewModel の連携テスト

### UI Test（最小限）

- 起動確認
- 主要Paneの表示確認

### E2E Test（オプション）

- 自動E2Eは「できたら追加」でOK（必須ではない）

## ガードレール（運用・レビュー基準）

### PRレビュー時のチェックリスト

すべてのPRは以下を満たす必要があります：

- [ ] MainWindowに新規ロジックを追加していない
  - 追加した場合は理由と代替案を明示
- [ ] 新機能は PaneVM/Service に入れた
- [ ] ペイン間の直接参照を追加していない
  - 共有State/Messenger経由で連携
- [ ] ロジック変更と構造変更を混ぜていない

### MainWindow 封鎖ルール

**「Shell以外のロジック」をMainWindowに追加するPRは原則Reject**

- 例外を認める場合は、チーム合意が必要
- 代わりに Pane/Service へ移動する計画を示す

## 移行計画

### フェーズ1: 土台構築（このドキュメントで完了）

- [x] `/Panes`, `/State` ディレクトリ作成
- [x] `IPaneViewModel`, `PaneViewModelBase` 定義
- [x] `WorkspaceState` 作成
- [x] アーキテクチャドキュメント整備

### フェーズ2: 標準形の確立（完了）

- [x] 独立Paneを1つ移植（設定Pane）
  - [x] SettingsPaneViewModel の実装（状態管理とコマンド）
  - [x] SettingsPaneService の作成（I/O処理の分離）
  - [x] Export/Import/Reset 機能の実装
  - [x] 単体テストの追加（SettingsPaneViewModel, SettingsPaneService）
- [x] 命名/構成/DIの標準を確立
  - [x] `{機能名}PaneViewModel` の命名規則
  - [x] `{機能名}PaneService` の命名規則  
  - [x] コンストラクタインジェクションによるDI
- [x] 「次からこの型で増やせば良い」を共有
  - [x] サンプル実装を実運用レベルに昇格
  - [x] テストパターンの確立

### フェーズ3: 段階的移行（完了）

- [x] Map Pane の移植（フェーズ3-1完了）
  - [x] MapPaneViewModel の実装（地図状態管理、マーカー表示、ズーム制御）
  - [x] MapPaneService の実装（タイルキャッシュ管理、座標計算）
  - [x] MapPaneViewControl.xaml の実装（UserControl）
  - [x] WorkspaceState 拡張（SelectedPhotos プロパティ追加）
  - [x] 単体テストの追加（MapPaneViewModel, MapPaneService）
  - [x] MainWindow からの地図関連コードの移行（MapPaneViewControl へ集約）
- [x] Preview Pane の移植（フェーズ3-2完了）
  - [x] PreviewPaneViewModel の実装（画像表示、ズーム/パン制御）
  - [x] PreviewPaneService の実装（画像ロード、フィッティング計算、DPI対応）
  - [x] PreviewPaneViewControl.xaml の実装（UserControl）
  - [x] PreviewPaneViewControl.xaml.cs の実装（ScrollViewer イベント処理）
  - [x] WorkspaceState 連携（SelectedPhotos を監視して画像ロード）
  - [x] 単体テストの追加（PreviewPaneViewModel, PreviewPaneService）
  - [x] MainWindow との統合（PreviewPaneViewControl の配置と既存コードの削除）
  - [x] 最大化機能の実装（MaximizeChanged イベント経由）
  - [x] 前後ナビゲーション機能の実装（WorkspaceState 拡張）
- [x] FileBrowser Pane の移植（フェーズ3-3完了）
  - [x] FileBrowserPaneViewModel の実装（ファイル一覧状態管理、ナビゲーション、ソート、フィルタ）
  - [x] FileBrowserPaneService の実装（ファイル読込、ナビゲーション履歴、ソート、ブレッドクラム）
  - [x] サムネイル生成の非同期処理（並列3、バッチ更新300ms）
  - [x] WorkspaceState 連携（SelectedPhotos、CurrentPhotoIndex、PhotoListCount）
  - [x] 単体テストの追加（FileBrowserPaneViewModel, FileBrowserPaneService）
  - [x] FileBrowserPaneView.xaml の実装（UserControl）
  - [x] MainWindow との統合（FileBrowser UI の配置）
  - [x] MainWindow からファイルブラウザ関連コードの段階的移行（UI/イベント移行）
  - [x] MainWindow 旧 FileBrowser イベント/ヘルパーの削除
- [x] 設定メニュー統合（宙ぶらりん状態の解消）
  - [x] `Settings (development)` 入口と MainWindow 直下の個別設定項目（言語/テーマ/地図/Export/Import）の導線を統一
  - [x] 設定変更処理の責務境界（MainWindow / SettingsPaneViewModel / Service）を再定義して重複を解消
  - [x] 運用方針を `docs/Architecture/MainWindow-Orchestration-Review.md` と同期
- [x] PR-8 最終クリーンアップ・文書更新
  - [x] MainWindow.xaml.cs の残存不要 `using` を整理し、最終行数 619 行（目標 800 行以下）を確認
  - [x] `docs/Architecture/PaneSystem.md` / `MainWindow-Orchestration-Review.md` / `MainWindowSlimdown-Plan.md` を完了状態へ更新

## 参考資料

- [MVVM パターン（Microsoft Docs）](https://docs.microsoft.com/ja-jp/windows/uwp/data-binding/data-binding-and-mvvm)
- [WinUI 3 ドキュメント](https://docs.microsoft.com/ja-jp/windows/apps/winui/winui3/)
- ISSUE #70: MainWindowのShell化・Paneコンポーネント化による段階的リファクタ計画提案

## FAQ

### Q: なぜ MainWindow に直接ロジックを書いてはいけないのか？

**A**: MainWindow が肥大化し、以下の問題が発生するためです：

- **保守性の低下**: 4000行超のコードは変更が困難
- **テスト困難**: UIと密結合したロジックはテストしにくい
- **衝突リスク**: 複数人が同じファイルを編集すると競合が頻発
- **再利用不可**: 他の画面や機能で再利用できない

### Q: WorkspaceState と PaneViewModel の違いは？

**A**:

- **WorkspaceState**: アプリ全体で共有される状態（現在のフォルダ、選択状態など）
- **PaneViewModel**: 特定のPaneに閉じた状態と振る舞い

### Q: 既存の MainWindow のコードはどうするか？

**A**: 段階的に Pane へ移行します：

1. **独立度の高い機能から移行**（例: 設定、ヘルプ）
2. **Service を抽出してから VM へ移行**（I/Oロジックを分離）
3. **1PR = 1Pane or 1責務** を原則とし、レビュー可能な単位で進める

### Q: 既存テストは動き続けるか？

**A**: はい、既存テストは動き続けます：

- MainWindow の外部インターフェースは維持
- 内部実装を Pane へ移行するのみ
- 新しい Pane には新しいテストを追加

## 更新履歴

- **2026-01-31**: 初版作成（PR#1: 土台構築）
- **2026-01-31**: View を DataTemplate（ResourceDictionary）でも扱えるように追記
- **2026-02-05**: FileBrowser Pane の基盤実装（Service, ViewModel, Tests）- フェーズ3-3開始
- **2026-02-05**: FileBrowser Pane の UI 統合（UserControl + MainWindow 統合）- フェーズ3-3完了
- **2026-02-05**: MainWindow の旧 FileBrowser イベント整理とテスト拡充
- **2026-02-06**: 次回タスクに「設定メニュー統合（宙ぶらりん状態の解消）」を追記
- **2026-02-20**: MainWindow スリム化（第2期）完了（PR-8）、最終行数と関連文書を同期
