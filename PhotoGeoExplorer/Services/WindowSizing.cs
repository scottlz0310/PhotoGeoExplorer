using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// 窓の大きさを、表示倍率に依らない論理サイズ（DIP）で決める。
/// </summary>
/// <remarks>
/// <see cref="AppWindow.Resize"/> は物理ピクセルを取るため、論理サイズをそのまま渡すと、
/// 倍率が高いほど窓が小さく見える（150% で 1200×800 は 800×533 DIP）。
/// </remarks>
internal static class WindowSizing
{
    /// <summary>
    /// 論理サイズに表示倍率を掛けた物理サイズ。作業領域（タスクバーを除く画面）に収まらない分は縮める
    /// </summary>
    internal static SizeInt32 ToPhysicalSize(int logicalWidth, int logicalHeight, double rasterizationScale, RectInt32 workArea)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(logicalWidth, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(logicalHeight, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(workArea.Width, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(workArea.Height, 0);
        if (!double.IsFinite(rasterizationScale) || rasterizationScale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rasterizationScale), rasterizationScale, "The scale must be a positive number.");
        }

        return new SizeInt32(
            Math.Min((int)Math.Round(logicalWidth * rasterizationScale), workArea.Width),
            Math.Min((int)Math.Round(logicalHeight * rasterizationScale), workArea.Height));
    }

    /// <summary>
    /// 窓を、窓のあるモニターの倍率で換算した論理サイズにする
    /// </summary>
    /// <remarks>
    /// 倍率は <c>GetDpiForWindow</c> で読む。<c>XamlRoot</c> は、最初の Activated の時点ではまだ使えない（#427）。
    /// </remarks>
    [ExcludeFromCodeCoverage]
    internal static void Resize(Window window, int logicalWidth, int logicalHeight)
    {
        ArgumentNullException.ThrowIfNull(window);

        var appWindow = window.AppWindow;
        var dpi = GetDpiForWindow(Win32Interop.GetWindowFromWindowId(appWindow.Id));
        if (dpi == 0)
        {
            throw new InvalidOperationException("The display scale of the window could not be read.");
        }

        var workArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        appWindow.Resize(ToPhysicalSize(logicalWidth, logicalHeight, dpi / StandardDpi, workArea));
    }

    private const double StandardDpi = 96.0;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
