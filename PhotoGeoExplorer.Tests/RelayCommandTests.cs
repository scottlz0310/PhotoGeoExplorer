using System;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.ViewModels;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public class RelayCommandTests
{
    [Fact]
    public async Task Execute_CanExecuteIsFalseDuringExecution()
    {
        var tcs = new TaskCompletionSource();
        var command = new RelayCommand(() => tcs.Task);

        command.Execute(null);
        await Task.Yield();

        Assert.False(command.CanExecute(null));

        var waitTask = WaitForCanExecuteChangedAsync(command);
        tcs.SetResult();
        await waitTask.ConfigureAwait(true);

        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public async Task Execute_SecondCallIsIgnoredDuringExecution()
    {
        var tcs = new TaskCompletionSource();
        var executionCount = 0;
        var command = new RelayCommand(() => { executionCount++; return tcs.Task; });

        command.Execute(null);
        await Task.Yield();

        command.Execute(null);
        command.Execute(null);

        Assert.Equal(1, executionCount);

        var waitTask = WaitForCanExecuteChangedAsync(command);
        tcs.SetResult();
        await waitTask.ConfigureAwait(true);
    }

    [Fact]
    public async Task Execute_CanReexecuteAfterCompletion()
    {
        var executionCount = 0;
        var command = new RelayCommand(() => { executionCount++; return Task.CompletedTask; });

        var waitTask1 = WaitForCanExecuteChangedAsync(command);
        command.Execute(null);
        await waitTask1.ConfigureAwait(true);

        var waitTask2 = WaitForCanExecuteChangedAsync(command);
        command.Execute(null);
        await waitTask2.ConfigureAwait(true);

        Assert.Equal(2, executionCount);
    }

    [Fact]
    public async Task Execute_RaisesCanExecuteChangedOnStartAndCompletion()
    {
        var tcs = new TaskCompletionSource();
        var command = new RelayCommand(() => tcs.Task);
        var changeCount = 0;
        command.CanExecuteChanged += (_, _) => changeCount++;

        command.Execute(null);
        await Task.Yield();

        Assert.Equal(1, changeCount);

        var waitTask = WaitForCanExecuteChangedAsync(command);
        tcs.SetResult();
        await waitTask.ConfigureAwait(true);

        Assert.Equal(2, changeCount);
    }

    [Fact]
    public void CanExecute_RespectsCanExecuteDelegate()
    {
        var allowed = false;
        var command = new RelayCommand(() => Task.CompletedTask, () => allowed);

        Assert.False(command.CanExecute(null));

        allowed = true;
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public async Task Execute_Generic_GuardsAgainstReentrance()
    {
        var tcs = new TaskCompletionSource();
        var executionCount = 0;
        var command = new RelayCommand<string>(_ => { executionCount++; return tcs.Task; });

        command.Execute("first");
        await Task.Yield();

        Assert.False(command.CanExecute("second"));
        command.Execute("second");
        Assert.Equal(1, executionCount);

        var waitTask = WaitForCanExecuteChangedAsync(command);
        tcs.SetResult();
        await waitTask.ConfigureAwait(true);

        Assert.True(command.CanExecute(null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Execute_CompletionIsNotifiedThroughTheUiDispatcher(bool generic)
    {
        var tcs = new TaskCompletionSource();
        var posted = new TaskCompletionSource<Action>();
        var dispatcher = new UiDispatcher(action => posted.TrySetResult(action));
        var command = CreateCommand(generic, () => tcs.Task, dispatcher);
        var changeCount = 0;
        command.CanExecuteChanged += (_, _) => changeCount++;

        command.Execute(null);
        Assert.Equal(1, changeCount);

        tcs.SetResult();
        var notify = await posted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);

        // キューが処理するまでは知らせない
        Assert.Equal(1, changeCount);
        notify();
        Assert.Equal(2, changeCount);
        Assert.True(command.CanExecute(null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Execute_CanRunAgainWhenTheUiThreadRejectsTheNotification(bool generic)
    {
        var executionCount = 0;
        var command = CreateCommand(generic, () => { executionCount++; return Task.CompletedTask; }, new UiDispatcher(static _ => false));

        command.Execute(null);
        command.Execute(null);

        Assert.Equal(2, executionCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Execute_CancellationIsNotAnError(bool generic)
    {
        var command = CreateCommand(generic, () => Task.FromCanceled(new CancellationToken(canceled: true)), uiDispatcher: null);

        command.Execute(null);

        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public void CanExecute_Generic_PassesTheParameter()
    {
        var command = new RelayCommand<string>(_ => Task.CompletedTask, parameter => parameter == "ok");

        Assert.True(command.CanExecute("ok"));
        Assert.False(command.CanExecute("other"));
    }

    private static RelayCommandBase CreateCommand(bool generic, Func<Task> execute, IUiDispatcher? uiDispatcher)
        => generic
            ? new RelayCommand<string>(_ => execute(), uiDispatcher: uiDispatcher)
            : new RelayCommand(execute, uiDispatcher: uiDispatcher);

    private static async Task WaitForCanExecuteChangedAsync(RelayCommandBase command, int timeoutMs = 5000)
    {
        var tcs = new TaskCompletionSource();
        void Handler(object? s, EventArgs e)
        {
            command.CanExecuteChanged -= Handler;
            tcs.TrySetResult();
        }

        command.CanExecuteChanged += Handler;
        await tcs.Task.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs)).ConfigureAwait(true);
        command.CanExecuteChanged -= Handler;
    }
}
