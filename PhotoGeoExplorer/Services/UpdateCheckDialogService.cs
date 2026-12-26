using System;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// 手動更新チェックを実行し、結果に応じたメッセージを表示する
/// </summary>
internal sealed class UpdateCheckDialogService
{
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(30);

    private readonly Func<string, string, Task> _showMessageDialogAsync;
    private readonly Func<Version?, CancellationToken, Task<UpdateCheckResult>> _checkForUpdatesAsync;

    public UpdateCheckDialogService(
        Func<string, string, Task> showMessageDialogAsync,
        Func<Version?, CancellationToken, Task<UpdateCheckResult>>? checkForUpdatesAsync = null)
    {
        _showMessageDialogAsync = showMessageDialogAsync ?? throw new ArgumentNullException(nameof(showMessageDialogAsync));
        _checkForUpdatesAsync = checkForUpdatesAsync ?? UpdateService.CheckForUpdatesAsync;
    }

    public async Task CheckForUpdatesAsync()
    {
        AppLog.Info("Manual update check triggered");
        var message = await GetResultMessageAsync().ConfigureAwait(true);
        await _showMessageDialogAsync(LocalizationService.GetString("Dialog.UpdateCheck.Title"), message).ConfigureAwait(true);
    }

    private async Task<string> GetResultMessageAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(CheckTimeout);
            var result = await _checkForUpdatesAsync(typeof(App).Assembly.GetName().Version, cts.Token).ConfigureAwait(true);

            if (result.IsUpdateAvailable)
            {
                return LocalizationService.Format("Dialog.UpdateCheck.UpdateAvailableDetail", result.LatestVersion?.ToString() ?? "Unknown");
            }

            if (result.IsSuccess)
            {
                return LocalizationService.GetString("Dialog.UpdateCheck.NoUpdateDetail");
            }

            AppLog.Error($"Update check failed: {result.ErrorMessage}");
        }
        catch (OperationCanceledException)
        {
            AppLog.Info("Update check was cancelled (timeout or user action)");
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            AppLog.Error("Failed to check for updates", ex);
        }

        return LocalizationService.GetString("Dialog.UpdateCheck.ErrorDetail");
    }
}
