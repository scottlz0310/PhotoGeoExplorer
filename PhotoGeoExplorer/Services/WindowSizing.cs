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

    /// <summary>物理サイズを、表示倍率に依らない論理サイズにする</summary>
    internal static SizeInt32 ToLogicalSize(int physicalWidth, int physicalHeight, double rasterizationScale)
    {
        if (!double.IsFinite(rasterizationScale) || rasterizationScale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rasterizationScale), rasterizationScale, "The scale must be a positive number.");
        }

        return new SizeInt32(
            (int)Math.Round(physicalWidth / rasterizationScale),
            (int)Math.Round(physicalHeight / rasterizationScale));
    }

    /// <summary>
    /// <c>GetWindowPlacement</c> の「作業領域の座標」を画面座標にする。タスクバーが上や左にあるモニターでは、その分だけずれている
    /// </summary>
    internal static PointInt32 ToScreenPosition(int workspaceX, int workspaceY, RectInt32 monitor, RectInt32 workArea)
        => new(workspaceX + (workArea.X - monitor.X), workspaceY + (workArea.Y - monitor.Y));

    /// <summary>
    /// 保存した配置を、移動先のモニターの倍率で物理座標の矩形にし、作業領域に収める。
    /// 保存した位置の窓がそのモニターにかからないときは <see langword="null"/>
    /// </summary>
    internal static RectInt32? ToRestoreBounds(WindowPlacement placement, double rasterizationScale, RectInt32 monitor, RectInt32 workArea)
    {
        ArgumentNullException.ThrowIfNull(placement);

        var size = ToPhysicalSize(placement.LogicalWidth, placement.LogicalHeight, rasterizationScale, workArea);
        // かかっているかは、作業領域に合わせて縮める前の大きさで判定する
        var width = (long)Math.Round(placement.LogicalWidth * rasterizationScale);
        var height = (long)Math.Round(placement.LogicalHeight * rasterizationScale);
        var overlaps = placement.X < (long)monitor.X + monitor.Width && placement.X + width > monitor.X
            && placement.Y < (long)monitor.Y + monitor.Height && placement.Y + height > monitor.Y;
        return overlaps ? FitInside(new RectInt32(placement.X, placement.Y, size.Width, size.Height), workArea) : null;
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
        var dpi = GetDpi(appWindow);
        var workArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        var size = ToPhysicalSize(logicalWidth, logicalHeight, dpi / StandardDpi, workArea);
        var position = appWindow.Position;
        appWindow.MoveAndResize(FitInside(new RectInt32(position.X, position.Y, size.Width, size.Height), workArea));
    }

    /// <summary>
    /// 保存した配置に戻す。保存した位置がどのモニターにもかからないときは、位置は戻さず既定の位置で開く
    /// </summary>
    /// <remarks>
    /// 移動先のモニターは、窓を動かす前に保存した位置から決める。動かしてから窓のあるモニターを調べると、
    /// 起動時の大きい窓が隣のモニターへ多くかかり、そちらへ寄せてしまう
    /// </remarks>
    [ExcludeFromCodeCoverage]
    internal static void Restore(Window window, WindowPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(placement);

        var saved = new RectInt32(placement.X, placement.Y, placement.LogicalWidth, placement.LogicalHeight);
        var display = DisplayArea.GetFromRect(saved, DisplayAreaFallback.Nearest);
        if (ToRestoreBounds(placement, GetMonitorDpi(display) / StandardDpi, display.OuterBounds, display.WorkArea) is { } bounds)
        {
            window.AppWindow.MoveAndResize(bounds);
            // 倍率の違うモニターへ移ると、OS の倍率の変更の通知で大きさが換算し直されるので、移った後にもう一度指定する
            window.AppWindow.MoveAndResize(bounds);
        }
        else
        {
            Resize(window, placement.LogicalWidth, placement.LogicalHeight);
        }

        if (placement.IsMaximized && window.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Maximize();
        }
    }

    /// <summary>
    /// 現在の窓の配置。最大化・最小化している場合も、元に戻したときの位置と大きさを返す
    /// </summary>
    [ExcludeFromCodeCoverage]
    internal static WindowPlacement Capture(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        var appWindow = window.AppWindow;
        var state = new NativeWindowPlacement { Length = Marshal.SizeOf<NativeWindowPlacement>() };
        if (!GetWindowPlacement(Win32Interop.GetWindowFromWindowId(appWindow.Id), ref state))
        {
            throw new InvalidOperationException($"The window placement could not be read (error {Marshal.GetLastWin32Error()}).");
        }

        var normal = state.NormalPosition;
        var bounds = new RectInt32(normal.Left, normal.Top, normal.Right - normal.Left, normal.Bottom - normal.Top);
        var display = DisplayArea.GetFromRect(bounds, DisplayAreaFallback.Nearest);
        var position = ToScreenPosition(bounds.X, bounds.Y, display.OuterBounds, display.WorkArea);
        var size = ToLogicalSize(bounds.Width, bounds.Height, GetMonitorDpi(display) / StandardDpi);
        var isMaximized = state.ShowCommand == ShowMaximized
            || (state.ShowCommand == ShowMinimized && (state.Flags & RestoreToMaximized) != 0);
        return new WindowPlacement(position.X, position.Y, size.Width, size.Height, isMaximized);
    }

    private const double StandardDpi = 96.0;
    private const int ShowMinimized = 2;
    private const int ShowMaximized = 3;
    private const int RestoreToMaximized = 2;

    [ExcludeFromCodeCoverage]
    private static uint GetDpi(AppWindow appWindow)
    {
        var dpi = GetDpiForWindow(Win32Interop.GetWindowFromWindowId(appWindow.Id));
        return dpi != 0 ? dpi : throw new InvalidOperationException("The display scale of the window could not be read.");
    }

    [ExcludeFromCodeCoverage]
    private static uint GetMonitorDpi(DisplayArea display)
    {
        const int EffectiveDpi = 0;
        var result = GetDpiForMonitor(Win32Interop.GetMonitorFromDisplayId(display.DisplayId), EffectiveDpi, out var dpi, out _);
        return result == 0 && dpi != 0
            ? dpi
            : throw new InvalidOperationException($"The display scale of the monitor could not be read (0x{result:X8}).");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeWindowPlacement
    {
        public int Length;
        public int Flags;
        public int ShowCommand;
        public int MinPositionX;
        public int MinPositionY;
        public int MaxPositionX;
        public int MaxPositionY;
        public NativeRect NormalPosition;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowPlacement(IntPtr hwnd, ref NativeWindowPlacement placement);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);
}
