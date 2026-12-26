using System;
using System.Collections.Generic;
using System.Linq;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// クラッシュの診断ログから、画面に出す要約と、報告先（GitHub Issue・メール）へ渡す内容を組み立てる
/// </summary>
internal static class CrashReportMessage
{
    /// <summary>
    /// ダイアログに出す要約。ログに無い項目は出さない
    /// </summary>
    public static IReadOnlyList<string> BuildSummaryLines(string? logContent)
    {
        (string LabelKey, string FieldName)[] fields =
        [
            ("CrashReportDialog.LabelVersion", "App Version:"),
            ("CrashReportDialog.LabelTimestamp", "Timestamp:"),
            ("CrashReportDialog.LabelException", "Exception Type:")
        ];

        return fields
            .Select(field => (field.LabelKey, Value: ParseField(logContent, field.FieldName)))
            .Where(field => !string.IsNullOrEmpty(field.Value))
            .Select(field => $"{LocalizationService.GetString(field.LabelKey)} {field.Value}")
            .ToList();
    }

    public static Uri BuildGitHubIssueUri(string? logContent)
    {
        const string baseUrl = "https://github.com/scottlz0310/PhotoGeoExplorer/issues/new";
        var exType = ParseField(logContent, "Exception Type:") ?? "Unknown";
        var title = Uri.EscapeDataString($"[Problem] {exType}");

        var truncated = logContent is { Length: > 2000 }
            ? logContent[..2000] + "\n...(truncated)"
            : logContent ?? "(no log)";

        var body = Uri.EscapeDataString(
            "## 問題レポート\n\n" +
            "PhotoGeoExplorer の実行中に問題が検出されました。\n\n" +
            "<details>\n<summary>診断ログ</summary>\n\n```\n" +
            truncated +
            "\n```\n\n</details>\n\n" +
            "---\n*PhotoGeoExplorer から自動生成されました。*");

        return new Uri($"{baseUrl}?title={title}&labels=bug&body={body}");
    }

    public static Uri BuildMailUri(string? logContent)
    {
        var version = ParseField(logContent, "App Version:") ?? string.Empty;
        var exType = ParseField(logContent, "Exception Type:") ?? "Unknown";
        var subject = Uri.EscapeDataString($"[Problem Report] v{version} {exType}");
        var body = Uri.EscapeDataString(LocalizationService.GetString("CrashReportDialog.MailBody"));
        return new Uri($"mailto:photogeoexplorer@outlook.com?subject={subject}&body={body}");
    }

    internal static string? ParseField(string? logContent, string fieldName)
    {
        if (string.IsNullOrEmpty(logContent))
        {
            return null;
        }

        var line = logContent.Split('\n').FirstOrDefault(line => line.StartsWith(fieldName, StringComparison.Ordinal));
        return line?[fieldName.Length..].Trim();
    }
}
