using System;
using System.Threading.Tasks;
using System.Windows.Input;
using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.ViewModels;

/// <summary>
/// 非同期の処理を 1 つずつ実行するコマンドの共通部分。
/// 実行の完了は任意のスレッドで起こるため、<see cref="CanExecuteChanged"/> は <see cref="IUiDispatcher"/> を通して知らせる
/// </summary>
internal abstract class RelayCommandBase : ICommand
{
    private readonly IUiDispatcher _uiDispatcher;
    private bool _isExecuting;

    protected RelayCommandBase(IUiDispatcher? uiDispatcher)
    {
        _uiDispatcher = uiDispatcher ?? new UiDispatcher();
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter)
    {
        return !_isExecuting && CanExecuteCore(parameter);
    }

    public async void Execute(object? parameter)
    {
        if (_isExecuting)
        {
            return;
        }

        _isExecuting = true;
        RaiseCanExecuteChanged();
        try
        {
            await ExecuteCoreAsync(parameter).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            AppLog.Info("RelayCommand execution canceled.");
        }
        catch (Exception ex)
        {
            AppLog.Error("RelayCommand execution failed.", ex);
            throw;
        }
        finally
        {
            _isExecuting = false;
            NotifyCanExecuteChangedOnUiThread();
        }
    }

    public void RaiseCanExecuteChanged()
    {
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }

    protected abstract bool CanExecuteCore(object? parameter);

    protected abstract Task ExecuteCoreAsync(object? parameter);

    private void NotifyCanExecuteChangedOnUiThread()
    {
        if (_uiDispatcher.IsAvailable)
        {
            _uiDispatcher.TryEnqueue(RaiseCanExecuteChanged);
        }
        else
        {
            RaiseCanExecuteChanged();
        }
    }
}

/// <summary>
/// シンプルな RelayCommand 実装
/// </summary>
internal sealed class RelayCommand : RelayCommandBase
{
    private readonly Func<Task> _execute;
    private readonly Func<bool>? _canExecute;

    public RelayCommand(Func<Task> execute, Func<bool>? canExecute = null, IUiDispatcher? uiDispatcher = null)
        : base(uiDispatcher)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    protected override bool CanExecuteCore(object? parameter) => _canExecute?.Invoke() ?? true;

    protected override Task ExecuteCoreAsync(object? parameter) => _execute();
}

/// <summary>
/// パラメータ付き RelayCommand 実装
/// </summary>
internal sealed class RelayCommand<T> : RelayCommandBase
{
    private readonly Func<T?, Task> _execute;
    private readonly Func<T?, bool>? _canExecute;

    public RelayCommand(Func<T?, Task> execute, Func<T?, bool>? canExecute = null, IUiDispatcher? uiDispatcher = null)
        : base(uiDispatcher)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    protected override bool CanExecuteCore(object? parameter) => _canExecute?.Invoke((T?)parameter) ?? true;

    protected override Task ExecuteCoreAsync(object? parameter) => _execute((T?)parameter);
}
