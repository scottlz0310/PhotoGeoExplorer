using System;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.Services.PanZoom;
using Windows.Foundation;
using Windows.System;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 地図の向きと傾きを変えるドラッグの状態。右ボタンは中心のまわりに回し（#475）、Shift と左ボタンは左右で回して上下で傾ける（#502）。
/// ポインターのイベントは View が受けて、位置とボタンだけをここへ渡す。
/// </summary>
internal sealed class MapRotationDrag
{
    // Shift と左ボタンのドラッグで、1 論理ピクセルあたりに変える角度（度）
    private const double OrbitDegreesPerDip = 0.25;

    private readonly Func<IMapSurface?> _surface;
    private Point? _last;
    private bool _isRotating;
    private bool _orbits;

    internal MapRotationDrag(Func<IMapSurface?> surface)
    {
        _surface = surface ?? throw new ArgumentNullException(nameof(surface));
    }

    /// <summary>向きや傾きを変えるボタンが押されている間か。</summary>
    internal bool IsActive => _last is not null;

    /// <summary>ボタンが押された。</summary>
    /// <returns>向きや傾きを変えるドラッグを始めたとき true</returns>
    internal bool TryBegin(Point position, bool isLeftButton, bool isRightButton, VirtualKeyModifiers modifiers)
    {
        if (!OrientationDrag.Starts(isLeftButton, isRightButton, modifiers))
        {
            return false;
        }

        _last = position;
        _isRotating = false;
        _orbits = !isRightButton;
        return true;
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
            if (_orbits)
            {
                surface.ApplyOrbit((position.X - last.X) * OrbitDegreesPerDip, (last.Y - position.Y) * OrbitDegreesPerDip);
                return;
            }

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
