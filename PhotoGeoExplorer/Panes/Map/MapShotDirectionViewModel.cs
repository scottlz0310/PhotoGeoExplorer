using System;
using System.Threading.Tasks;
using System.Windows.Input;
using Microsoft.UI.Xaml;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.ViewModels;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 選んでいる 1 枚の撮影方向を、画面の上にする操作の ViewModel（#477）。扇形のクリックと地図の右上のボタンが、同じコマンドを使う。
/// </summary>
/// <remarks>
/// 撮影方向がすでに上を向いていれば、北を上に戻す。前に押したかどうかは覚えず、地図の向きだけで決める。
/// </remarks>
internal sealed class MapShotDirectionViewModel : BindableBase, IDisposable
{
    /// <summary>撮影方向が上を向いているとみなす差（度）。</summary>
    internal const double AlignedToleranceDegrees = 1;

    /// <summary>ダブルクリックで、回してすぐ戻ることがないよう、続けて押しても受け付けない時間。Windows の既定のダブルクリックの間隔と同じ。</summary>
    internal static readonly TimeSpan RepeatGuard = TimeSpan.FromMilliseconds(500);

    private readonly IMapViewController _controller;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly Func<IMapSurface?> _getSurface;
    private readonly TimeProvider _timeProvider;
    private ShotDirection? _direction;
    private bool _isAligned;
    private long? _lastToggle;

    internal MapShotDirectionViewModel(
        IMapViewController controller,
        IUiDispatcher uiDispatcher,
        Func<IMapSurface?> getSurface,
        TimeProvider? timeProvider = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        _getSurface = getSurface ?? throw new ArgumentNullException(nameof(getSurface));
        _timeProvider = timeProvider ?? TimeProvider.System;
        ToggleCommand = new RelayCommand(() =>
        {
            Toggle();
            return Task.CompletedTask;
        });
        _controller.StatusChanged += OnStatusChanged;
    }

    /// <summary>選んでいる 1 枚の撮影方向。1 枚だけを選んでいないとき、撮影方向や位置がないときは <see langword="null"/>。</summary>
    internal ShotDirection? Direction
    {
        get => _direction;
        set
        {
            if (SetProperty(ref _direction, value))
            {
                // 別の写真に移ったら、前の写真で押した時刻は関係ない
                _lastToggle = null;
                OnPropertyChanged(nameof(Visibility));
                UpdateAligned();
            }
        }
    }

    public Visibility Visibility => _direction is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>押すと何が起きるか。</summary>
    public string ActionText => LocalizationService.GetString(_isAligned ? "MapShotDirection.NorthUp" : "MapShotDirection.DirectionUp");

    public ICommand ToggleCommand { get; }

    public void Dispose() => _controller.StatusChanged -= OnStatusChanged;

    private void Toggle()
    {
        if (_direction is not { } direction
            || _getSurface() is not { } surface
            || (_lastToggle is { } last && _timeProvider.GetElapsedTime(last) < RepeatGuard))
        {
            return;
        }

        _lastToggle = _timeProvider.GetTimestamp();
        surface.TurnTo(IsAligned(surface, direction) ? 0 : direction.Degrees);
    }

    // 回っている途中は、回り終わる向きで決める
    private static bool IsAligned(IMapSurface surface, ShotDirection direction)
        => MapViewProjection.BearingDistance(surface.TargetBearing, direction.Degrees) <= AlignedToleranceDegrees;

    // 状態の通知は任意のスレッドから届く。UI スレッドで最新の向きを読む
    private void OnStatusChanged(object? sender, MapViewStatus status)
    {
        if (!_uiDispatcher.TryEnqueue(UpdateAligned))
        {
            UpdateAligned();
        }
    }

    private void UpdateAligned()
        => SetProperty(
            ref _isAligned,
            _direction is { } direction && _getSurface() is { } surface && IsAligned(surface, direction),
            nameof(ActionText));
}
