using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// 問題レポートのダイアログで選ばれた操作（GitHub Issue・メール・フォルダーを開く）を実行する
/// </summary>
internal sealed class CrashReportDialogService
{
    private readonly ICrashReportDialog _dialog;
    private readonly Func<ICrashReportService?> _getCrashReportService;
    private readonly Func<string?> _getCrashReportsDirectoryPath;
    private readonly Action<string, InfoBarSeverity> _showNotification;
    private readonly IShellLauncher _shellLauncher;

    public CrashReportDialogService(
        ICrashReportDialog dialog,
        Func<ICrashReportService?> getCrashReportService,
        Func<string?> getCrashReportsDirectoryPath,
        Action<string, InfoBarSeverity> showNotification,
        IShellLauncher? shellLauncher = null)
    {
        _dialog = dialog ?? throw new ArgumentNullException(nameof(dialog));
        _getCrashReportService = getCrashReportService ?? throw new ArgumentNullException(nameof(getCrashReportService));
        _getCrashReportsDirectoryPath = getCrashReportsDirectoryPath ?? throw new ArgumentNullException(nameof(getCrashReportsDirectoryPath));
        _showNotification = showNotification ?? throw new ArgumentNullException(nameof(showNotification));
        _shellLauncher = shellLauncher ?? new ShellLauncher();
    }

    public async Task ShowCrashReportDialogAsync()
    {
        var logContent = _getCrashReportService()?.GetLatestCrashLogContent();
        var choice = await _dialog.ChooseReportAsync(
            CrashReportMessage.BuildSummaryLines(logContent),
            () => OpenFolderAsync(_getCrashReportsDirectoryPath())).ConfigureAwait(true);

        switch (choice)
        {
            case CrashReportChoice.GitHubIssue:
                await _shellLauncher.OpenUriAsync(CrashReportMessage.BuildGitHubIssueUri(logContent)).ConfigureAwait(true);
                break;
            case CrashReportChoice.Mail:
                _shellLauncher.CopyText(logContent ?? LocalizationService.GetString("CrashReportDialog.NoLog"));
                await _shellLauncher.OpenUriAsync(CrashReportMessage.BuildMailUri(logContent)).ConfigureAwait(true);
                break;
        }
    }

    public Task OpenLogFolderAsync() => OpenFolderAsync(Path.GetDirectoryName(AppLog.LogFilePath));

    private async Task OpenFolderAsync(string? folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            AppLog.Error("The folder to open is not set.");
            return;
        }

        try
        {
            Directory.CreateDirectory(folderPath);
            if (await _shellLauncher.OpenFolderAsync(folderPath).ConfigureAwait(true))
            {
                AppLog.Info($"Opened folder: {folderPath}");
                return;
            }

            AppLog.Error($"Failed to launch folder: {folderPath}");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or ArgumentException or InvalidOperationException)
        {
            AppLog.Error($"Failed to open folder: {folderPath}", ex);
        }

        _showNotification(LocalizationService.GetString("Message.FailedOpenLogFolder"), InfoBarSeverity.Error);
    }
}
