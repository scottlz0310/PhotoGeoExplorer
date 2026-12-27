using System;
using System.Threading.Tasks;
using System.Windows.Input;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.ViewModels;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 地図の向きと傾きを変える円形のボタンの ViewModel（#475、#502）。中央の針は北を指し、押すと北を上に、真上からの向きへ戻す。
/// </summary>
internal sealed class MapCompassViewModel : BindableBase, IDisposable
{
    private readonly IMapViewController _controller;
    private readonly IUiDispatcher _uiDispatcher;
    private double _bearing;

    /// <param name="surface">いまの表示面。UI スレッドで呼ばれる</param>
    internal MapCompassViewModel(IMapViewController controller, IUiDispatcher uiDispatcher, Func<IMapSurface?> surface)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        ArgumentNullException.ThrowIfNull(surface);
        ResetCommand = Create(static map => map.ResetOrientation());
        TiltUpCommand = Create(static map => map.TiltBy(MapOrientationKeys.StepDegrees));
        TiltDownCommand = Create(static map => map.TiltBy(-MapOrientationKeys.StepDegrees));
        TurnLeftCommand = Create(static map => map.TurnBy(-MapOrientationKeys.StepDegrees));
        TurnRightCommand = Create(static map => map.TurnBy(MapOrientationKeys.StepDegrees));
        _controller.StatusChanged += OnStatusChanged;
        ApplyLatest();

        RelayCommand Create(Action<IMapSurface> action) => new(() =>
        {
            if (surface() is { } map)
            {
                action(map);
            }

            return Task.CompletedTask;
        });
    }

    /// <summary>北を指す針の角度（度。画面の上が 0、時計回り）。</summary>
    public double NeedleAngle => -_bearing;

    public ICommand ResetCommand { get; }

    public ICommand TiltUpCommand { get; }

    public ICommand TiltDownCommand { get; }

    public ICommand TurnLeftCommand { get; }

    public ICommand TurnRightCommand { get; }

    public void Dispose() => _controller.StatusChanged -= OnStatusChanged;

    // 状態の通知は任意のスレッドから届き、順序も保証されない。UI スレッドで常に最新の状態を読む
    private void OnStatusChanged(object? sender, MapViewStatus status)
    {
        if (!_uiDispatcher.TryEnqueue(ApplyLatest))
        {
            ApplyLatest();
        }
    }

    private void ApplyLatest() => SetProperty(ref _bearing, _controller.CurrentStatus.Bearing, nameof(NeedleAngle));
}
