using System;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.Services.PanZoom;
using Windows.Foundation;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 右ボタンのドラッグで地図を回す操作の状態。ポインターのイベントは View が受けて、位置だけをここへ渡す（#475）。
/// </summary>
internal sealed class MapRotationDrag
{
    private readonly Func<IMapSurface?> _surface;
    private Point? _last;
    private bool _isRotating;

    internal MapRotationDrag(Func<IMapSurface?> surface)
    {
        _surface = surface ?? throw new ArgumentNullException(nameof(surface));
    }

    /// <summary>右ボタンが押されている間か。</summary>
    internal bool IsActive => _last is not null;

    internal void Begin(Point position)
    {
        _last = position;
        _isRotating = false;
    }

    /// <summary>ポインターが動いた。クリックの手ぶれでは回さない。</summary>
    internal void Move(Point position)
    {
        if (_last is not { } last
            || (!_isRotating && MapPaneSelectionHelper.IsPointerMovementWithinThreshold(last, position)))
        {
            return;
        }

        _last = position;
        if (!_isRotating)
        {
            // しきい値までの動きは捨てて、地図が跳ばないようにする
            _isRotating = true;
            return;
        }

        if (_surface() is { View: { HasSize: true } view } surface)
        {
            var rotation = MapViewGesture.RotationFromDrag(view, new PanZoomPoint(last.X, last.Y), new PanZoomPoint(position.X, position.Y));
            surface.ApplyGesture(new PanZoomPoint(view.WidthDip / 2, view.HeightDip / 2), 1, 0, 0, rotation);
        }
    }

    /// <summary>ボタンを離したか、ポインターを失った。</summary>
    internal void End()
    {
        _last = null;
        if (_isRotating)
        {
            _isRotating = false;
            _surface()?.CompleteGesture();
        }
    }
}
