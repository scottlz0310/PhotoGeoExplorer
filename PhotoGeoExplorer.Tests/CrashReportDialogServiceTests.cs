using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using PhotoGeoExplorer.Services;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class CrashReportDialogServiceTests : IDisposable
{
    private const string Log = "App Version: 2.2.1.0\nTimestamp: 2026-12-26\nException Type: System.IO.IOException";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "pge-crash-dialog-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDialog _dialog = new();
    private readonly FakeShellLauncher _shell = new();
    private readonly List<(string Message, InfoBarSeverity Severity)> _notifications = [];

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task ClosingTheDialogDoesNothing()
    {
        await CreateService(Log).ShowCrashReportDialogAsync().ConfigureAwait(true);

        Assert.Equal(CrashReportMessage.BuildSummaryLines(Log), _dialog.SummaryLines);
        Assert.Empty(_shell.Calls);
    }

    [Theory]
    [InlineData(Log)]
    [InlineData(null)]
    public async Task GitHubChoiceOpensThePrefilledIssue(string? log)
    {
        _dialog.Choice = CrashReportChoice.GitHubIssue;

        await CreateService(log).ShowCrashReportDialogAsync().ConfigureAwait(true);

        Assert.Equal([$"uri {CrashReportMessage.BuildGitHubIssueUri(log).OriginalString}"], _shell.Calls);
    }

    [Theory]
    [InlineData(Log)]
    [InlineData(null)]
    public async Task MailChoiceCopiesTheLogBeforeOpeningTheMail(string? log)
    {
        _dialog.Choice = CrashReportChoice.Mail;

        await CreateService(log).ShowCrashReportDialogAsync().ConfigureAwait(true);

        Assert.Equal(
            [
                $"copy {log ?? LocalizationService.GetString("CrashReportDialog.NoLog")}",
                $"uri {CrashReportMessage.BuildMailUri(log).OriginalString}"
            ],
            _shell.Calls);
    }

    [Fact]
    public async Task DialogWorksWithoutACrashReportService()
    {
        _dialog.Choice = CrashReportChoice.GitHubIssue;
        var service = new CrashReportDialogService(_dialog, () => null, () => _root, Notify, _shell);

        await service.ShowCrashReportDialogAsync().ConfigureAwait(true);

        Assert.Empty(_dialog.SummaryLines!);
        Assert.Equal([$"uri {CrashReportMessage.BuildGitHubIssueUri(null).OriginalString}"], _shell.Calls);
    }

    [Fact]
    public async Task FolderLinkCreatesAndOpensTheCrashReportsFolder()
    {
        _dialog.OpensFolder = true;

        await CreateService(Log).ShowCrashReportDialogAsync().ConfigureAwait(true);

        Assert.True(Directory.Exists(_root));
        Assert.Equal([$"folder {_root}"], _shell.Calls);
        Assert.Empty(_notifications);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task FolderLinkDoesNothingWithoutAPath(string? path)
    {
        _dialog.OpensFolder = true;
        var service = new CrashReportDialogService(_dialog, () => null, () => path, Notify, _shell);

        await service.ShowCrashReportDialogAsync().ConfigureAwait(true);

        Assert.Empty(_shell.Calls);
        Assert.Empty(_notifications);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(ArgumentException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task FailureToOpenTheFolderIsNotified(Type? exceptionType)
    {
        _dialog.OpensFolder = true;
        _shell.OpensFolder = false;
        _shell.FolderFailure = exceptionType is null ? null : (Exception)Activator.CreateInstance(exceptionType, "test")!;

        await CreateService(Log).ShowCrashReportDialogAsync().ConfigureAwait(true);

        Assert.Equal([(LocalizationService.GetString("Message.FailedOpenLogFolder"), InfoBarSeverity.Error)], _notifications);
    }

    [Fact]
    public async Task OpenLogFolderOpensTheFolderOfTheAppLog()
    {
        await CreateService(Log).OpenLogFolderAsync().ConfigureAwait(true);

        Assert.Equal([$"folder {Path.GetDirectoryName(AppLog.LogFilePath)}"], _shell.Calls);
    }

    private CrashReportDialogService CreateService(string? log)
        => new(_dialog, () => new FakeCrashReportService(log), () => _root, Notify, _shell);

    private void Notify(string message, InfoBarSeverity severity) => _notifications.Add((message, severity));

    private sealed class FakeDialog : ICrashReportDialog
    {
        public CrashReportChoice Choice { get; set; }

        public bool OpensFolder { get; set; }

        public IReadOnlyList<string>? SummaryLines { get; private set; }

        public async Task<CrashReportChoice> ChooseReportAsync(IReadOnlyList<string> summaryLines, Func<Task> openFolderAsync)
        {
            SummaryLines = summaryLines;
            if (OpensFolder)
            {
                await openFolderAsync().ConfigureAwait(true);
            }

            return Choice;
        }
    }

    private sealed class FakeShellLauncher : IShellLauncher
    {
        public List<string> Calls { get; } = [];

        public bool OpensFolder { get; set; } = true;

        public Exception? FolderFailure { get; set; }

        public Task<bool> OpenFolderAsync(string folderPath)
        {
            Calls.Add($"folder {folderPath}");
            return FolderFailure is null ? Task.FromResult(OpensFolder) : Task.FromException<bool>(FolderFailure);
        }

        public Task<bool> OpenUriAsync(Uri uri)
        {
            Calls.Add($"uri {uri.OriginalString}");
            return Task.FromResult(true);
        }

        public void ShowInExplorer(string itemPath) => throw new NotSupportedException();

        public void CopyText(string text) => Calls.Add($"copy {text}");
    }

    private sealed class FakeCrashReportService(string? log) : ICrashReportService
    {
        public bool PreviouslyTerminatedAbnormally => false;

        public bool HasReportableCrash => false;

        public string CrashReportsDirectoryPath => string.Empty;

        public void RecordStartup()
        {
        }

        public void RecordNormalExit()
        {
        }

        public void WriteCrashLog(Exception? exception)
        {
        }

        public string? GetLatestCrashLogContent() => log;
    }
}
