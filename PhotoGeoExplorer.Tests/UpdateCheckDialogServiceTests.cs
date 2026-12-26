using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class UpdateCheckDialogServiceTests
{
    private static readonly Version Current = new(2, 2, 1, 0);

    [Theory]
    [InlineData("2.3.0.0", "2.3.0.0")]
    [InlineData(null, "Unknown")]
    public async Task AvailableUpdateShowsTheLatestVersion(string? latest, string shown)
    {
        var result = new UpdateCheckResult(Current, latest is null ? null : Version.Parse(latest), true, null, null, null);

        var dialogs = await CheckAsync((_, _) => Task.FromResult(result)).ConfigureAwait(true);

        AssertSingleDialog(LocalizationService.Format("Dialog.UpdateCheck.UpdateAvailableDetail", shown), dialogs);
    }

    [Theory]
    [InlineData(null, "Dialog.UpdateCheck.NoUpdateDetail")]
    [InlineData("Request failed.", "Dialog.UpdateCheck.ErrorDetail")]
    public async Task ResultWithoutAnUpdateShowsWhetherTheCheckSucceeded(string? errorMessage, string messageKey)
    {
        var result = new UpdateCheckResult(Current, null, false, null, null, errorMessage);

        var dialogs = await CheckAsync((_, _) => Task.FromResult(result)).ConfigureAwait(true);

        AssertSingleDialog(LocalizationService.GetString(messageKey), dialogs);
    }

    [Theory]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(ArgumentException))]
    public async Task ExceptionDuringTheCheckShowsTheFailure(Type exceptionType)
    {
        var exception = (Exception)Activator.CreateInstance(exceptionType, "test")!;

        var dialogs = await CheckAsync((_, _) => Task.FromException<UpdateCheckResult>(exception)).ConfigureAwait(true);

        AssertSingleDialog(LocalizationService.GetString("Dialog.UpdateCheck.ErrorDetail"), dialogs);
    }

    [Fact]
    public async Task CheckReceivesTheAppVersionAndATimeout()
    {
        Version? version = null;
        var canTimeOut = false;

        await CheckAsync((current, token) =>
        {
            version = current;
            canTimeOut = token.CanBeCanceled;
            return Task.FromResult(new UpdateCheckResult(Current, null, false, null, null, null));
        }).ConfigureAwait(true);

        Assert.Equal(typeof(App).Assembly.GetName().Version, version);
        Assert.True(canTimeOut);
    }

    private static async Task<List<(string Title, string Message)>> CheckAsync(
        Func<Version?, CancellationToken, Task<UpdateCheckResult>> checkForUpdatesAsync)
    {
        var dialogs = new List<(string Title, string Message)>();
        var service = new UpdateCheckDialogService(
            (title, message) =>
            {
                dialogs.Add((title, message));
                return Task.CompletedTask;
            },
            checkForUpdatesAsync);

        await service.CheckForUpdatesAsync().ConfigureAwait(true);
        return dialogs;
    }

    private static void AssertSingleDialog(string message, List<(string Title, string Message)> dialogs)
        => Assert.Equal([(LocalizationService.GetString("Dialog.UpdateCheck.Title"), message)], dialogs);
}
