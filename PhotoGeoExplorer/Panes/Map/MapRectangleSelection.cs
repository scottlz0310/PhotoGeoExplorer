using System;
using System.Collections.Generic;
using System.Linq;
using PhotoGeoExplorer.Services.MapRendering;
using Windows.Foundation;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 地図の上をドラッグして、囲んだ写真を選ぶ操作の状態。ポインターのイベントは View が受けて、位置だけをここへ渡す。
/// </summary>
internal sealed class MapRectangleSelection
{
    private readonly Func<IMapSurface?> _surface;
    private readonly Action<IReadOnlyList<string>> _select;
    private WorldPoint? _start;

    /// <param name="surface">いまの表示面</param>
    /// <param name="select">囲んだ写真のファイルパスを受け取る</param>
    internal MapRectangleSelection(Func<IMapSurface?> surface, Action<IReadOnlyList<string>> select)
    {
        _surface = surface ?? throw new ArgumentNullException(nameof(surface));
        _select = select ?? throw new ArgumentNullException(nameof(select));
    }

    /// <summary>囲み始める。囲んでいる間は地図を動かさない。</summary>
    /// <returns>始めたとき true。地図の準備ができていなければ false</returns>
    internal bool Begin(Point position)
    {
        if (_surface() is not { View: { HasSize: true } view } surface)
        {
            return false;
        }

        surface.LockPan();
        _start = MapViewProjection.ToWorld(view, position.X, position.Y);
        return true;
    }

    /// <summary>ポインターが動いた。</summary>
    /// <returns>枠を更新したとき true</returns>
    internal bool Move(Point position)
    {
        if (_start is not { } start || _surface() is not { View: { HasSize: true } view } surface)
        {
            return false;
        }

        surface.ShowSelectionRectangle(start, MapViewProjection.ToWorld(view, position.X, position.Y));
        return true;
    }

    /// <summary>ボタンを離した。囲んだ写真を選び、枠とパンの固定を外す。</summary>
    /// <returns>写真を選んだとき true。囲んでいなければ false</returns>
    internal bool Complete(Point position)
    {
        var start = _start;
        Cancel();
        if (start is not { } corner || _surface() is not { View: { HasSize: true } view } surface)
        {
            return false;
        }

        var photos = MapPaneSelectionHelper.SelectPhotosInRectangle(
            surface.Markers, view, corner, MapViewProjection.ToWorld(view, position.X, position.Y));
        _select(photos.Select(photo => photo.FilePath).Where(path => !string.IsNullOrWhiteSpace(path)).ToList());
        return true;
    }

    /// <summary>選ばずにやめて、枠とパンの固定を外す。</summary>
    internal void Cancel()
    {
        _start = null;
        var surface = _surface();
        surface?.ClearSelectionRectangle();
        surface?.RestorePan();
    }
}
