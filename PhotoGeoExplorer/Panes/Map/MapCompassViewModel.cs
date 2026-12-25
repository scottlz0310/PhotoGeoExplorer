using System;
using System.Threading.Tasks;
using System.Windows.Input;
using Microsoft.UI.Xaml;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.ViewModels;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 地図が傾いている間だけ出す方位ボタンの ViewModel（#475）。針は北を指し、押すと北を上に戻す。
/// </summary>
internal sealed class MapCompassViewModel : BindableBase, IDisposable
{
    private readonly IMapViewController _controller;
    private readonly IUiDispatcher _uiDispatcher;
    private double _bearing;

    /// <param name="turnToNorth">北を上に戻す操作。UI スレッドで呼ばれる</param>
    internal MapCompassViewModel(IMapViewController controller, IUiDispatcher uiDispatcher, Action turnToNorth)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        ArgumentNullException.ThrowIfNull(turnToNorth);
        TurnToNorthCommand = new RelayCommand(() =>
        {
            turnToNorth();
            return Task.CompletedTask;
        });
        _controller.StatusChanged += OnStatusChanged;
        ApplyLatest();
    }

    /// <summary>北を指す針の角度（度。画面の上が 0、時計回り）。</summary>
    public double NeedleAngle => -_bearing;

    public Visibility Visibility => _bearing == 0 ? Visibility.Collapsed : Visibility.Visible;

    public ICommand TurnToNorthCommand { get; }

    public void Dispose() => _controller.StatusChanged -= OnStatusChanged;

    // 状態の通知は任意のスレッドから届き、順序も保証されない。UI スレッドで常に最新の状態を読む
    private void OnStatusChanged(object? sender, MapViewStatus status)
    {
        if (!_uiDispatcher.TryEnqueue(ApplyLatest))
        {
            ApplyLatest();
        }
    }

    private void ApplyLatest()
    {
        if (SetProperty(ref _bearing, _controller.CurrentStatus.Bearing, nameof(NeedleAngle)))
        {
            OnPropertyChanged(nameof(Visibility));
        }
    }
}
