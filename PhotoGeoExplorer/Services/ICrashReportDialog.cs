using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// 問題レポートのダイアログで選ばれた報告の方法
/// </summary>
internal enum CrashReportChoice
{
    None,
    GitHubIssue,
    Mail
}

/// <summary>
/// 問題レポートのダイアログの表示
/// </summary>
internal interface ICrashReportDialog
{
    /// <param name="summaryLines">問題の要約。1 件もなければ要約の欄を出さない</param>
    /// <param name="openFolderAsync">「ログフォルダーを開く」が押されたときの処理</param>
    Task<CrashReportChoice> ChooseReportAsync(IReadOnlyList<string> summaryLines, Func<Task> openFolderAsync);
}
