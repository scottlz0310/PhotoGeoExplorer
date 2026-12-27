using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace PhotoGeoExplorer.Tests;

/// <summary>
/// カバレッジの計測対象から外したコードの大きさを固定する減算ラチェット（#517）。
/// 除外したコードに入り込んだ判断は、カバレッジの数字に出ない。
/// 増えたら Service / ViewModel へ移せないかを先に確かめ、減ったら上限も下げる
/// </summary>
public class CoverageExclusionBudgetTests
{
    // キーは型の完全名・「型の完全名.メンバー名」・ファイルのパス。
    // 上限を上げるときは、Service / ViewModel へ移せない理由をその行のコメントに書く
    private static readonly Dictionary<string, CodeSize> Budgets = new(StringComparer.Ordinal)
    {
        ["PhotoGeoExplorer.App"] = new(211, 20),
        ["PhotoGeoExplorer.MainWindow"] = new(614, 36), // 613 から: HelpService から分けた HelpDialog を生成して渡す行。組み立ては Shell の責務（#517）
        ["PhotoGeoExplorer.Panes.Map.MapViewConeHover"] = new(74, 8),
        ["PhotoGeoExplorer.Panes.Map.SkiaAdapter.SkiaMapView"] = new(196, 21),
        ["PhotoGeoExplorer.Program"] = new(207, 14),
        ["PhotoGeoExplorer.Services.ContentDialogHostExtensions"] = new(26, 0),
        ["PhotoGeoExplorer.Services.CrashReportDialog"] = new(54, 5),
        ["PhotoGeoExplorer.Services.DialogService.ShowContentDialogAsync"] = new(10, 1),
        ["PhotoGeoExplorer.Services.DialogService.ShowMapImageSaveFilePickerAsync"] = new(27, 1),
        ["PhotoGeoExplorer.Services.DialogService.ShowMessageDialogAsync"] = new(19, 0),
        ["PhotoGeoExplorer.Services.HelpDialog"] = new(45, 1),
        ["PhotoGeoExplorer.Services.HelpHtmlWindowController"] = new(170, 16),
        ["PhotoGeoExplorer.Services.ShellLauncher"] = new(21, 0),
        ["PhotoGeoExplorer.Services.WindowSizing.Capture"] = new(19, 3),
        ["PhotoGeoExplorer.Services.WindowSizing.GetDpi"] = new(6, 1),
        ["PhotoGeoExplorer.Services.WindowSizing.GetMonitorDpi"] = new(9, 2),
        ["PhotoGeoExplorer.Services.WindowSizing.Resize"] = new(11, 0),
        ["PhotoGeoExplorer.Services.WindowSizing.Restore"] = new(21, 3),
        ["PhotoGeoExplorer/Panes/FileBrowser/FileBrowserDialogs.cs"] = new(256, 21),
        ["PhotoGeoExplorer/Panes/FileBrowser/FileBrowserDragDropHandler.cs"] = new(171, 22),
        ["PhotoGeoExplorer/Panes/FileBrowser/FileBrowserMenuBuilder.cs"] = new(288, 17),
        ["PhotoGeoExplorer/Panes/FileBrowser/FileBrowserPaneView.xaml.cs"] = new(510, 68), // 501・66 から: 空の一覧へのフォーカスと、項目が入ったときの移し替え。フォーカスの読み取りと移動は実際の部品でしかできない。空かどうかの判断は ViewModel にある（#529）
        ["PhotoGeoExplorer/Panes/FileBrowser/WrapRowPanel.cs"] = new(63, 13),
        ["PhotoGeoExplorer/Panes/Map/MapImageExportDialog.xaml.cs"] = new(92, 4),
        ["PhotoGeoExplorer/Panes/Map/MapPaneViewControl.xaml.cs"] = new(564, 71),
        ["PhotoGeoExplorer/Panes/Map/PriorityCollapsePanel.cs"] = new(105, 11),
        ["PhotoGeoExplorer/Panes/Places/PlacesPaneView.xaml.cs"] = new(15, 2),
        ["PhotoGeoExplorer/Panes/Preview/PreviewPaneViewControl.xaml.cs"] = new(95, 4),
        ["PhotoGeoExplorer/Services/PanZoom/PanZoomInputAdapter.cs"] = new(85, 11) // 82 から: 押されたボタンと修飾キーを OrientationDrag へ渡す行。ポインターの状態は実際の入力からしか読めない。判断は OrientationDrag にある（#502）
    };

    [Fact]
    public void ExcludedCodeMatchesTheBudget()
    {
        var problems = FindProblems(Budgets, MeasureExcludedCode());

        Assert.True(
            problems.Count == 0,
            "カバレッジから除外したコードの大きさが、CoverageExclusionBudgetTests の上限と一致しません。"
            + Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [InlineData(10, 2, 10, 2, null)]
    [InlineData(10, 2, 11, 2, "増えました")]
    [InlineData(10, 2, 10, 3, "増えました")]
    [InlineData(10, 2, 9, 3, "増えました")]
    [InlineData(10, 2, 9, 2, "減りました")]
    [InlineData(10, 2, 10, 1, "減りました")]
    public void FindProblemsReportsAnyDifferenceFromTheBudget(int lines, int branches, int actualLines, int actualBranches, string? expected)
    {
        var problems = FindProblems(
            new Dictionary<string, CodeSize> { ["A"] = new(lines, branches) },
            new Dictionary<string, CodeSize> { ["A"] = new(actualLines, actualBranches) });

        if (expected is null)
        {
            Assert.Empty(problems);
        }
        else
        {
            Assert.Contains(expected, Assert.Single(problems), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void FindProblemsReportsMissingAndStaleBudgets()
    {
        var problems = FindProblems(
            new Dictionary<string, CodeSize> { ["Stale"] = new(1, 0) },
            new Dictionary<string, CodeSize> { ["Missing"] = new(1, 0) });

        Assert.Equal(2, problems.Count);
        Assert.Contains(problems, problem => problem.StartsWith("Missing:", StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.StartsWith("Stale:", StringComparison.Ordinal));
    }

    private static Dictionary<string, CodeSize> MeasureExcludedCode()
    {
        // 許可リストが実際の設定と一致することは CoverageExclusionRatchetTests が確かめる
        var measurer = ExcludedCodeMeasurer.FromRepository(RepositoryPaths.FindRoot(), "PhotoGeoExplorer", "PhotoGeoExplorer.Core");
        return CoverageExclusionRatchetTests.AllowedCodecovIgnores.Keys
            .SelectMany(measurer.MeasureFiles)
            .Concat(CoverageExclusionRatchetTests.AllowedExcludedMembers.Keys
                .Select(target => KeyValuePair.Create(target, measurer.MeasureMember(target))))
            .ToDictionary(StringComparer.Ordinal);
    }

    private static List<string> FindProblems(Dictionary<string, CodeSize> budgets, Dictionary<string, CodeSize> actual)
    {
        var problems = new List<string>();
        foreach (var target in budgets.Keys.Union(actual.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (!actual.TryGetValue(target, out var size))
            {
                problems.Add($"{target}: 除外の対象ではなくなりました。上限を消してください。");
            }
            else if (!budgets.TryGetValue(target, out var budget))
            {
                problems.Add($"{target}: 上限がありません。new({size.Lines}, {size.Branches}) を加えてください。");
            }
            else if (size.Lines > budget.Lines || size.Branches > budget.Branches)
            {
                problems.Add($"{target}: 増えました（行 {budget.Lines} → {size.Lines}、分岐 {budget.Branches} → {size.Branches}）。"
                    + "増えた判断や手順を Service / ViewModel へ移せないか、先に確かめてください。移せない場合だけ、理由を書いて上限を上げます。");
            }
            else if (size != budget)
            {
                problems.Add($"{target}: 減りました。上限を new({size.Lines}, {size.Branches}) に下げてください。");
            }
        }

        return problems;
    }
}
