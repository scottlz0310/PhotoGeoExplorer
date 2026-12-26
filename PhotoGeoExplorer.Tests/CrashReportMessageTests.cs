using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.Tests;

public sealed class CrashReportMessageTests
{
    [Theory]
    [InlineData("App Version: 1.8.5\nTimestamp: 2024-01-01\nException Type: System.NullReferenceException", "Exception Type:", "System.NullReferenceException")]
    [InlineData("App Version: 1.8.5\nTimestamp: 2024-01-01", "Exception Type:", null)]
    [InlineData("", "Exception Type:", null)]
    [InlineData(null, "Exception Type:", null)]
    public void ParseFieldExtractsFieldValue(string? logContent, string fieldName, string? expected)
    {
        var result = CrashReportMessage.ParseField(logContent, fieldName);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void BuildGitHubIssueUriIncludesExceptionTypeInTitle()
    {
        var logContent = "App Version: 1.8.5\nException Type: System.NullReferenceException";

        var url = CrashReportMessage.BuildGitHubIssueUri(logContent).OriginalString;

        Assert.StartsWith("https://github.com/scottlz0310/PhotoGeoExplorer/issues/new", url, StringComparison.Ordinal);
        Assert.Contains(Uri.EscapeDataString("System.NullReferenceException"), url, StringComparison.Ordinal);
        Assert.Contains("labels=bug", url, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildGitHubIssueUriUsesUnknownWhenExceptionTypeMissing()
    {
        var url = CrashReportMessage.BuildGitHubIssueUri(null).OriginalString;

        Assert.Contains(Uri.EscapeDataString("[Problem] Unknown"), url, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildGitHubIssueUriTruncatesLongLogContent()
    {
        var logContent = new string('a', 3000);

        var url = CrashReportMessage.BuildGitHubIssueUri(logContent).OriginalString;

        Assert.Contains(Uri.EscapeDataString("...(truncated)"), url, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildMailUriUsesMailtoScheme()
    {
        var logContent = "App Version: 1.8.5\nException Type: System.NullReferenceException";

        var uri = CrashReportMessage.BuildMailUri(logContent);

        Assert.Equal("mailto", uri.Scheme);
        Assert.StartsWith("mailto:photogeoexplorer@outlook.com", uri.OriginalString, StringComparison.Ordinal);
        Assert.Contains(Uri.EscapeDataString("1.8.5"), uri.OriginalString, StringComparison.Ordinal);
        Assert.Contains(Uri.EscapeDataString("System.NullReferenceException"), uri.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildMailUriUsesUnknownWhenLogContentMissing()
    {
        var uri = CrashReportMessage.BuildMailUri(null);

        Assert.Contains(Uri.EscapeDataString("Unknown"), uri.OriginalString, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("App Version:\nOS Version: 10")]
    public void BuildSummaryLinesIsEmptyWithoutKnownFields(string? logContent)
        => Assert.Empty(CrashReportMessage.BuildSummaryLines(logContent));

    [Fact]
    public void BuildSummaryLinesShowsTheFieldsFoundInAFixedOrder()
    {
        var lines = CrashReportMessage.BuildSummaryLines("Exception Type: System.IO.IOException\r\nApp Version: 2.2.1.0\r\n");

        Assert.Equal(
            [
                $"{LocalizationService.GetString("CrashReportDialog.LabelVersion")} 2.2.1.0",
                $"{LocalizationService.GetString("CrashReportDialog.LabelException")} System.IO.IOException"
            ],
            lines);
    }
}
