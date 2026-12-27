using System;
using Windows.System;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>地図の向きと傾きを、ボタンやキー 1 回で変える量と、キーの割り当て（#475、#502）。</summary>
internal static class MapOrientationKeys
{
    /// <summary>1 回で変える向きと傾き（度）。</summary>
    internal const double StepDegrees = 15;

    /// <summary>Shift と矢印キーで、向きか傾きを変える。</summary>
    /// <returns>割り当てのあるキーで、地図があるとき true</returns>
    internal static bool TryApply(IMapSurface? surface, VirtualKey key, bool isShiftDown)
    {
        if (!isShiftDown || surface is null)
        {
            return false;
        }

        switch (key)
        {
            case VirtualKey.Left:
                surface.TurnBy(-StepDegrees);
                return true;
            case VirtualKey.Right:
                surface.TurnBy(StepDegrees);
                return true;
            case VirtualKey.Up:
                surface.TiltBy(StepDegrees);
                return true;
            case VirtualKey.Down:
                surface.TiltBy(-StepDegrees);
                return true;
            default:
                return false;
        }
    }
}
