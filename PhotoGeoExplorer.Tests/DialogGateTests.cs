using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Services;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class DialogGateTests
{
    [Fact]
    public async Task RunAsyncStartsTheNextOnlyAfterThePreviousFinishes()
    {
        using var gate = new DialogGate();
        var firstClosed = new TaskCompletionSource<int>();
        var secondStarted = false;

        var first = gate.RunAsync(() => firstClosed.Task, CancellationToken.None);
        var second = gate.RunAsync(
            () =>
            {
                secondStarted = true;
                return Task.FromResult(2);
            },
            CancellationToken.None);

        Assert.False(secondStarted);
        firstClosed.SetResult(1);
        Assert.Equal(1, await first.ConfigureAwait(true));
        Assert.Equal(2, await second.ConfigureAwait(true));
    }

    [Fact]
    public async Task RunAsyncLetsTheNextStartEvenWhenThePreviousFails()
    {
        using var gate = new DialogGate();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => gate.RunAsync<int>(() => throw new InvalidOperationException(), CancellationToken.None)).ConfigureAwait(true);

        Assert.Equal(1, await gate.RunAsync(() => Task.FromResult(1), CancellationToken.None).ConfigureAwait(true));
    }

    [Fact]
    public async Task CancelingAWaitDoesNotShowItAndDoesNotBlockTheOthers()
    {
        using var gate = new DialogGate();
        using var cts = new CancellationTokenSource();
        var firstClosed = new TaskCompletionSource<int>();
        var canceledStarted = false;

        var first = gate.RunAsync(() => firstClosed.Task, CancellationToken.None);
        var canceled = gate.RunAsync(
            () =>
            {
                canceledStarted = true;
                return Task.FromResult(2);
            },
            cts.Token);
        await cts.CancelAsync().ConfigureAwait(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled).ConfigureAwait(true);

        firstClosed.SetResult(1);
        await first.ConfigureAwait(true);
        Assert.Equal(3, await gate.RunAsync(() => Task.FromResult(3), CancellationToken.None).ConfigureAwait(true));
        Assert.False(canceledStarted);
    }

    [Fact]
    public async Task RunIfIdleAsyncSkipsWhileAnotherIsOpenAndRunsAfterItCloses()
    {
        using var gate = new DialogGate();
        var firstClosed = new TaskCompletionSource<int>();
        var first = gate.RunAsync(() => firstClosed.Task, CancellationToken.None);

        Assert.Equal(-1, await gate.RunIfIdleAsync(() => Task.FromResult(2), busyResult: -1).ConfigureAwait(true));

        firstClosed.SetResult(1);
        await first.ConfigureAwait(true);
        Assert.Equal(2, await gate.RunIfIdleAsync(() => Task.FromResult(2), busyResult: -1).ConfigureAwait(true));
        Assert.Equal(3, await gate.RunAsync(() => Task.FromResult(3), CancellationToken.None).ConfigureAwait(true));
    }

    /// <summary>
    /// <c>ContentDialog</c> を直接開くと、ほかのダイアログと重なったときにアプリが終了する（#510）。
    /// 表示は <c>ContentDialogHostExtensions</c> だけが行う
    /// </summary>
    [Fact]
    public void DialogsAreShownOnlyThroughTheHostExtensions()
    {
        var root = Path.Combine(RepositoryPaths.FindRoot(), "PhotoGeoExplorer");
        var direct = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(Path.GetRelativePath(root, path)))
            .Where(path => File.ReadAllText(path).Contains("dialog.ShowAsync(", StringComparison.OrdinalIgnoreCase))
            .Select(path => Path.GetFileName(path));

        Assert.Equal(["ContentDialogHostExtensions.cs"], direct);
    }

    private static bool IsBuildOutput(string relativePath)
        => relativePath.Split(Path.DirectorySeparatorChar)[0] is "bin" or "obj";
}
