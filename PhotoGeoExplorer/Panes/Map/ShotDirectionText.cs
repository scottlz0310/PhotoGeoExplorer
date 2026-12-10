using System;
using PhotoGeoExplorer.Models;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>撮影方向の表示文字列の組み立て。</summary>
internal static class ShotDirectionText
{
    /// <summary>基準に応じた書式のリソースキー。引数は丸めた度数。</summary>
    internal static string ResourceKey(ShotDirectionReference reference) => reference switch
    {
        ShotDirectionReference.TrueNorth => "Flyout.ShotDirection.TrueNorth",
        ShotDirectionReference.MagneticNorth => "Flyout.ShotDirection.MagneticNorth",
        _ => "Flyout.ShotDirection.Unknown"
    };

    /// <summary>整数の度数にする。四捨五入で 360 になる値は 0 にする。</summary>
    internal static int RoundDegrees(double degrees) => (int)Math.Round(degrees, MidpointRounding.AwayFromZero) % 360;
}
