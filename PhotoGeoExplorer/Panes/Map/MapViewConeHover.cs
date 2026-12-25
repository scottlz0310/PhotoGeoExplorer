using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 撮影方向の扇形にポインターを重ねたとき、カーソルを手の形にし、押すと何が起きるかを説明する（#477）。
/// 扇形は地図の中に描いた絵で、UI の要素ではないため、カーソルと説明を自分で切り替える。
/// </summary>
[ExcludeFromCodeCoverage(Justification = "カーソルとツールチップの UI 配線で、実ウィンドウが必要なため。扇形の判定は IMapSurface.HitsViewCone でテストする。")]
internal sealed class MapViewConeHover
{
    private static readonly TimeSpan ToolTipDelay = TimeSpan.FromMilliseconds(500);

    private readonly FrameworkElement _element;
    private readonly Func<double, double, bool> _hitsViewCone;
    private readonly Func<string> _getActionText;
    private readonly Action<InputCursor?> _setCursor;
    private readonly ToolTip _toolTip = new() { Placement = PlacementMode.Top };
    private readonly DispatcherTimer _timer = new() { Interval = ToolTipDelay };
    private readonly InputCursor _hand = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    private Point? _position;
    private bool _isOver;

    /// <param name="element">地図のポインタ入力を受ける要素</param>
    /// <param name="hitsViewCone">その位置を押すと、扇形のクリックになるか</param>
    /// <param name="getActionText">押すと何が起きるか</param>
    /// <param name="setCursor">カーソルを変える。null で既定に戻す</param>
    internal MapViewConeHover(
        FrameworkElement element,
        Func<double, double, bool> hitsViewCone,
        Func<string> getActionText,
        Action<InputCursor?> setCursor)
    {
        _element = element;
        _hitsViewCone = hitsViewCone;
        _getActionText = getActionText;
        _setCursor = setCursor;
        _element.PointerMoved += OnPointerMoved;
        _element.PointerPressed += (_, _) => Leave();
        _element.PointerExited += (_, _) => Leave();
        _element.Unloaded += (_, _) => Leave();
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            _toolTip.IsOpen = _isOver;
        };
    }

    /// <summary>地図や説明が変わったので、止まっているポインターの下を判定し直す。UI スレッドから呼ぶ。</summary>
    internal void Refresh()
    {
        var isOver = _position is { } position && _hitsViewCone(position.X, position.Y);
        if (isOver)
        {
            _toolTip.Content = _getActionText();
            if (!_toolTip.IsOpen)
            {
                // 既定では地図全体を基準に置かれ、扇形から離れる。ポインターのすぐ上に出す
                _toolTip.PlacementRect = new Rect(_position!.Value.X - 8, _position.Value.Y - 8, 16, 16);
            }
        }

        if (isOver == _isOver)
        {
            return;
        }

        _isOver = isOver;
        _setCursor(isOver ? _hand : null);
        _timer.Stop();
        if (isOver)
        {
            ToolTipService.SetToolTip(_element, _toolTip);
            _timer.Start();
        }
        else
        {
            _toolTip.IsOpen = false;
            ToolTipService.SetToolTip(_element, null);
        }
    }

    // 指には重ねる操作がない。ボタンを押している間は、移動・回転・矩形選択の途中
    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(_element);
        _position = e.Pointer.PointerDeviceType == PointerDeviceType.Touch || point.IsInContact ? null : point.Position;
        Refresh();
    }

    private void Leave()
    {
        _position = null;
        Refresh();
    }
}
