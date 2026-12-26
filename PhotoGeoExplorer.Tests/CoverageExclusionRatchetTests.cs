using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using Xunit;

namespace PhotoGeoExplorer.Tests;

/// <summary>
/// カバレッジの計測対象からコードを外す設定を固定する（#303）。
/// 除外を増やす・変えるときは、このファイルの許可リストを理由つきで更新する。
/// 除外した中身の大きさは <see cref="CoverageExclusionBudgetTests"/> が固定する（#517）。
/// 方針（#171）: View 層の UI 構築コードは除外し、純粋関数・ViewModel・Service は計測対象に残す
/// </summary>
public partial class CoverageExclusionRatchetTests
{
    private const string CoverletTrackerNamespace = "Coverlet.Core.Instrumentation.Tracker";

    // codecov.yml の ignore。キーは codecov.yml に書いた文字列そのもの
    internal static readonly Dictionary<string, string> AllowedCodecovIgnores = new(StringComparer.Ordinal)
    {
        ["PhotoGeoExplorer.Tests/**"] = "テストコード",
        ["PhotoGeoExplorer.E2E/**"] = "テストコード",
        ["PhotoGeoExplorer/Panes/**/*.xaml.cs"] = "ペインの View のコードビハインド。WinUI の実行環境が必要で単体テストできない。残すのは、部品への反映・イベントの配線・ポインターのキャプチャ・ダイアログの組み立てだけ。一覧の操作とキーの判断は FileBrowserActions・FileBrowserShellActions・FileListKeyCommands、地図の操作は MapRectangleSelection・MapRotationDrag・MapShellActions・MarkerFlyoutContent でテストする（#517）",
        ["PhotoGeoExplorer/Panes/FileBrowser/FileBrowserDialogs.cs"] = "View 層の UI 構築ヘルパー。WinRT 型を直接生成する（#171）。残すのは、ダイアログと OS のフォルダー選択の組み立て・表示と、押されたボタンの変換だけ。操作の手順は FileBrowserActions、エラーの文面は FileBrowserDialogErrorMap でテストする（#517）",
        ["PhotoGeoExplorer/Panes/FileBrowser/FileBrowserDragDropHandler.cs"] = "座標から項目を探す処理と DataPackage の受け渡し。実ウィンドウとドラッグ操作が必要。操作の種類とドロップ後の処理は FileBrowserDragDropCoordinator でテストする（#517）",
        ["PhotoGeoExplorer/Panes/FileBrowser/FileBrowserMenuBuilder.cs"] = "View 層の UI 構築ヘルパー。WinRT 型を直接生成する（#171）。残すのは、メニューの項目の組み立てと配線だけ。項目を使えるかは FileBrowserPaneViewModel、選ばれた後の処理は FileBrowserActions・FileBrowserShellActions でテストする（#517）",
        ["PhotoGeoExplorer/Panes/FileBrowser/WrapRowPanel.cs"] = "WinUI の Panel。測定・配置は単体テストできない。折り返しの計算は WrapRowLayout に分けてテストしている（#467）",
        ["PhotoGeoExplorer/Panes/Map/PriorityCollapsePanel.cs"] = "WinUI の Panel。測定・配置は単体テストできない。幅の割り当ては PriorityCollapseLayout に分けてテストしている",
        ["PhotoGeoExplorer/Services/PanZoom/PanZoomInputAdapter.cs"] = "View 層の入力配線。ManipulationMode とポインターイベントは実ウィンドウが必要で単体テストできない。変換ロジックは Core の PanZoomController に分けてテストしている（#370）"
    };

    // [ExcludeFromCodeCoverage] を付けてよい型・メンバー。キーは型の完全名、メンバーは「型の完全名.メンバー名」
    internal static readonly Dictionary<string, string> AllowedExcludedMembers = new(StringComparer.Ordinal)
    {
        ["PhotoGeoExplorer.App"] = "アプリの起動処理。WinUI の実行環境が必要。残すのは、OS のイベントの受け取りと、起動時の窓の生成・表示の順序。例外の扱いは UnhandledExceptionHandler・UnhandledExceptionPolicy、転送された起動の保留は RedirectedActivationQueue でテストする（#517）",
        ["PhotoGeoExplorer.MainWindow"] = "Shell のウィンドウ。WinUI の実行環境が必要。残すのは、部品の生成と接続、起動・終了の順序、イベントの委譲で、Shell の責務。配置は MainWindowLayoutCoordinator、起動時のファイルは StartupCoordinator、設定は SettingsCoordinator が担う（#517）",
        ["PhotoGeoExplorer.Program"] = "エントリーポイント。残すのは、Windows App SDK の初期化、単一インスタンスの登録と転送、メッセージループの開始で、どれも実プロセスの OS 呼び出し（#517）",
        ["PhotoGeoExplorer.Panes.Map.MapViewConeHover"] = "撮影方向の扇形に重ねたときのカーソルとツールチップの UI 配線。実ウィンドウが必要。扇形に当たるかの判定は ViewConeHitTester と SkiaMapSurface.HitsViewCone でテストしている（#477）",
        ["PhotoGeoExplorer.Panes.Map.SkiaAdapter.SkiaMapView"] = "SKXamlCanvas を包む UI 配線。実ウィンドウが必要。視点・マーカー・選択枠・背景の判断は SkiaMapSurface に置いてあり、単体テストしている（#389）",
        ["PhotoGeoExplorer.Services.ContentDialogHostExtensions"] = "ContentDialog の表示先とテーマの設定。実ウィンドウが必要（#420）",
        ["PhotoGeoExplorer.Services.CrashReportDialog"] = "ContentDialog の組み立てと表示。実ウィンドウが必要。選ばれた後の処理は CrashReportDialogService でテストする（#517）",
        ["PhotoGeoExplorer.Services.DialogService.ShowContentDialogAsync"] = "ContentDialog の表示。実ウィンドウが必要（#420）",
        ["PhotoGeoExplorer.Services.DialogService.ShowMapImageSaveFilePickerAsync"] = "OS の保存ダイアログ。実ウィンドウとユーザー操作が必要",
        ["PhotoGeoExplorer.Services.DialogService.ShowMessageDialogAsync"] = "メッセージの ContentDialog の組み立てと表示。実ウィンドウが必要。表示されることは E2E（ResettingTheLanguageInSettingsShowsTheNoticeAfterSettingsClose）で確認している（#510）",
        ["PhotoGeoExplorer.Services.HelpDialog"] = "ContentDialog の組み立てと表示。実ウィンドウが必要。開くヘルプや保存の判断は HelpService でテストする（#517）",
        ["PhotoGeoExplorer.Services.HelpHtmlWindowController"] = "ヘルプウィンドウと WebView2 の生成・破棄とイベントの受け渡し。実ウィンドウが必要。リンクの開き先と、失敗したときの切り替えの判断は HelpHtmlNavigation でテストする（#517）",
        ["PhotoGeoExplorer.Services.ShellLauncher"] = "OS のシェルとクリップボードの呼び出しだけ。実行すると他のアプリが開く。エクスプローラーで項目を示す呼び出しは FileBrowserPaneView から移した（#517）",
        ["PhotoGeoExplorer.Services.WindowSizing.Resize"] = "窓の大きさの設定。実ウィンドウと実モニターが必要。倍率の換算は ToPhysicalSize でテストしている（#427）",
        ["PhotoGeoExplorer.Services.WindowSizing.Restore"] = "保存した配置への移動と最大化。実ウィンドウと実モニターが必要。モニターにかかるかの判定と矩形の計算は ToRestoreBounds でテストしている",
        ["PhotoGeoExplorer.Services.WindowSizing.Capture"] = "窓の配置の読み取り（Win32）。実ウィンドウが必要。座標と倍率の換算は ToScreenPosition・ToLogicalSize でテストしている",
        ["PhotoGeoExplorer.Services.WindowSizing.GetDpi"] = "窓のあるモニターの DPI の読み取り（Win32）。実ウィンドウが必要",
        ["PhotoGeoExplorer.Services.WindowSizing.GetMonitorDpi"] = "指定したモニターの DPI の読み取り（Win32）。実モニターが必要"
    };

    // coverlet.runsettings の除外設定。値は設定ファイルに書いた文字列そのもの
    private static readonly Dictionary<string, string> AllowedCoverletExclusions = new(StringComparer.Ordinal)
    {
        ["Exclude"] = "[xunit.*]*,[*.Tests]*,[*.E2E]*",
        ["ExcludeByAttribute"] = "ExcludeFromCodeCoverage,GeneratedCodeAttribute,CompilerGeneratedAttribute",
        ["ExcludeByFile"] = "**/*.g.cs;**/*.g.i.cs;**/*.designer.cs"
    };

    [Fact]
    public void CodecovIgnoreMatchesTheAllowlist()
    {
        var actual = ReadCodecovIgnores(File.ReadAllLines(Path.Combine(RepositoryPaths.FindRoot(), "codecov.yml")));

        AssertSameSet(AllowedCodecovIgnores.Keys, actual, "codecov.yml の ignore");
    }

    [Fact]
    public void ExcludeFromCodeCoverageAttributeIsUsedOnlyOnAllowlistedMembers()
    {
        var actual = new[] { typeof(MapPaneViewModel).Assembly, typeof(AppSettings).Assembly }
            .SelectMany(FindExcludedMembers)
            .ToArray();

        AssertSameSet(AllowedExcludedMembers.Keys, actual, "[ExcludeFromCodeCoverage]");
    }

    [Fact]
    public void CoverletExclusionsMatchTheAllowlist()
    {
        var configuration = XDocument.Load(Path.Combine(RepositoryPaths.FindRoot(), "coverlet.runsettings"))
            .Descendants("Configuration")
            .Single();
        var actual = configuration.Elements()
            .Where(element => element.Name.LocalName.StartsWith("Exclude", StringComparison.Ordinal))
            .ToDictionary(element => element.Name.LocalName, element => element.Value, StringComparer.Ordinal);

        AssertSameSet(
            AllowedCoverletExclusions.Select(pair => $"{pair.Key}={pair.Value}"),
            actual.Select(pair => $"{pair.Key}={pair.Value}"),
            "coverlet.runsettings の除外設定");
    }

    [Fact]
    public void EveryAllowlistEntryHasAReason()
    {
        Assert.All(
            AllowedCodecovIgnores.Concat(AllowedExcludedMembers),
            pair => Assert.False(string.IsNullOrWhiteSpace(pair.Value), $"{pair.Key} の理由が空です。"));
    }

    [Theory]
    [InlineData("ignore:\n  - \"a/**\"\n  # comment\n  - 'b.cs'\n  - c.cs\n\nflags:\n  - \"not-ignore\"", "a/**|b.cs|c.cs")]
    [InlineData("coverage:\n  status: {}\nignore:\n  - \"only.cs\"", "only.cs")]
    [InlineData("coverage:\n  status: {}", "")]
    public void ReadCodecovIgnoresReadsOnlyTheTopLevelIgnoreList(string yaml, string expected)
    {
        ArgumentNullException.ThrowIfNull(yaml);

        var actual = ReadCodecovIgnores(yaml.Split('\n'));

        Assert.Equal(expected, string.Join('|', actual));
    }

    [Theory]
    [InlineData("ignore:\n  - [\"a\", \"b\"]")]
    [InlineData("ignore: [\"a\"]")]
    [InlineData("ignore:\n  nested:\n    - a")]
    public void ReadCodecovIgnoresRejectsFormsItCannotRead(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);

        Assert.Throws<InvalidDataException>(() => ReadCodecovIgnores(yaml.Split('\n')));
    }

    // YAML 全体は解釈しない。codecov.yml で使っている「トップレベルの ignore: と、その下の文字列の並び」だけを読み、
    // それ以外の書き方は読み落とさずに失敗させる
    private static List<string> ReadCodecovIgnores(IEnumerable<string> lines)
    {
        var ignores = new List<string>();
        var inIgnore = false;
        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd();
            if (line.Length == 0 || line.TrimStart().StartsWith('#'))
            {
                continue;
            }

            if (!char.IsWhiteSpace(line[0]))
            {
                if (line.StartsWith("ignore:", StringComparison.Ordinal) && line != "ignore:")
                {
                    throw new InvalidDataException($"codecov.yml の ignore を読めません: {line}");
                }

                inIgnore = line == "ignore:";
                continue;
            }

            if (!inIgnore)
            {
                continue;
            }

            var match = IgnoreItemPattern().Match(line);
            if (!match.Success)
            {
                throw new InvalidDataException($"codecov.yml の ignore を読めません: {line}");
            }

            ignores.Add(match.Groups["value"].Value);
        }

        return ignores;
    }

    private static IEnumerable<string> FindExcludedMembers(Assembly assembly)
    {
        const BindingFlags DeclaredMembers = BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (var type in assembly.GetTypes())
        {
            // カバレッジ計測付きの実行では、Coverlet が計測用の型（名前に実行ごとの GUID を含み、
            // [ExcludeFromCodeCoverage] 付き）をアセンブリへ挿入する。アプリが宣言した除外ではない
            if (type.Namespace == CoverletTrackerNamespace)
            {
                continue;
            }

            if (type.IsDefined(typeof(ExcludeFromCodeCoverageAttribute), inherit: false))
            {
                yield return type.FullName!;
            }

            foreach (var member in type.GetMembers(DeclaredMembers))
            {
                if (member is not Type && member.IsDefined(typeof(ExcludeFromCodeCoverageAttribute), inherit: false))
                {
                    yield return $"{type.FullName}.{member.Name}";
                }
            }
        }
    }

    private static void AssertSameSet(IEnumerable<string> allowed, IEnumerable<string> actual, string description)
    {
        var allowedSet = allowed.ToHashSet(StringComparer.Ordinal);
        var actualList = actual.ToList();
        var notAllowed = actualList.Where(item => !allowedSet.Contains(item)).Order(StringComparer.Ordinal).ToList();
        var stale = allowedSet.Except(actualList, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var duplicated = actualList.GroupBy(item => item, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();

        Assert.True(
            notAllowed.Count == 0 && stale.Count == 0 && duplicated.Count == 0,
            $"{description} が許可リストと一致しません。除外を変える場合は CoverageExclusionRatchetTests の許可リストを理由つきで更新してください。"
            + $" 許可リストにない除外: [{string.Join(", ", notAllowed)}]"
            + $" / 許可リストにあるが使われていない: [{string.Join(", ", stale)}]"
            + $" / 重複: [{string.Join(", ", duplicated)}]");
    }

    [GeneratedRegex("""^\s+-\s+(?:"(?<value>[^"]+)"|'(?<value>[^']+)'|(?<value>[^\s"'\[\]{}#][^#]*?))\s*$""")]
    private static partial Regex IgnoreItemPattern();
}
