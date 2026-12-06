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
    /// 窓が作業領域からはみ出さないよう、大きさは変えずに位置だけを寄せる。窓は作業領域より大きくないこと
    /// </summary>
    /// <remarks>
    /// 窓の初期位置は OS が決める。倍率で物理サイズが大きくなると、その位置のままでは右端・下端がはみ出す。
    /// <see cref="DisplayArea.WorkArea"/> は、ドキュメントでは「DisplayArea の bounds 内のオフセット」と読めるが、
    /// 実機では <see cref="AppWindow.Position"/> と同じ画面座標だった（2 台構成の副モニターで、
    /// <c>OuterBounds</c> が (1920,3,1920,1080)、<c>WorkArea</c> が (1920,3,1920,1032)）。そのため換算なしで比べる（#427）。
    /// </remarks>
    internal static RectInt32 FitInside(RectInt32 bounds, RectInt32 workArea)
    {
        if (bounds.Width > workArea.Width || bounds.Height > workArea.Height)
        {
            throw new ArgumentException("The window must not be larger than the work area.", nameof(bounds));
        }

        return new RectInt32(
            Math.Clamp(bounds.X, workArea.X, workArea.X + workArea.Width - bounds.Width),
            Math.Clamp(bounds.Y, workArea.Y, workArea.Y + workArea.Height - bounds.Height),
            bounds.Width,
            bounds.Height);
    }

    /// <summary>
    /// 窓を、窓のあるモニターの倍率で換算した論理サイズにし、作業領域に収める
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
        var size = ToPhysicalSize(logicalWidth, logicalHeight, dpi / StandardDpi, workArea);
        var position = appWindow.Position;
        appWindow.MoveAndResize(FitInside(new RectInt32(position.X, position.Y, size.Width, size.Height), workArea));
    }

    private const double StandardDpi = 96.0;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
