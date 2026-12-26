using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.Services.PanZoom;
using SkiaSharp;
using SkiaSharp.Views.Windows;
using Windows.System;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// 自前の表示面（<see cref="SkiaMapSurface"/>）を、<c>SKXamlCanvas</c>（CPU 描画）で画面に出すコントロール（#389）。
/// 描く内容の判断は表示面と背景が持ち、ここは入力の中継・大きさと画素密度の伝達・描画の呼び出しだけを行う。
/// </summary>
/// <remarks>
/// 移動・拡大の入力は、画像プレビューと同じ <see cref="PanZoomInputAdapter"/> で受ける。慣性とホイールの補間は表示面が持ち、動いている間は描画の周期ごとに表示面へ時刻を進めさせる。マーカーは <see cref="SkiaMarkerRenderer"/>、帰属表示は <see cref="SkiaAttributionRenderer"/> で描き、タップは帰属表示・マーカーの順にヒット判定へ渡す。
/// </remarks>
[ExcludeFromCodeCoverage(Justification = "WinUI の SKXamlCanvas を包む UI 配線で、実ウィンドウが必要なため。テストできる判断は SkiaMapSurface に置いてある。")]
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "SKXamlCanvas は XAML の要素として、このコントロールの寿命と同じ。もう一方のエンジンの表示用コントロールと同じ扱い。")]
internal sealed class SkiaMapView : UserControl, IMapView
{
    private static readonly SKColor SelectionFill = new(0, 120, 215, 64);
    private static readonly SKColor SelectionOutline = new(0, 120, 215, 255);

    private readonly SKXamlCanvas _canvas = new();
    private readonly SKPaint _selectionFillPaint = new() { Color = SelectionFill, IsAntialias = true };
    private readonly SKPaint _selectionOutlinePaint = new() { Color = SelectionOutline, IsStroke = true, IsAntialias = true };
    private readonly SkiaAreaBoundaryRenderer _areaBoundaryRenderer = new();
    private readonly SkiaMarkerRenderer _markerRenderer = new();
    private readonly SkiaAttributionRenderer _attributionRenderer = new();
    private readonly FrameRepaintCoalescer _repaint;
    private SkiaMapSurface? _surface;
    private bool _animating;

    internal SkiaMapView()
    {
        // 自動操作（UI Automation）が地図を見つける識別子
        AutomationProperties.SetAutomationId(_canvas, "MapControl");
        Content = _canvas;
        _repaint = new FrameRepaintCoalescer(
            _canvas.Invalidate,
            () => CompositionTarget.Rendering += OnRepaintFrame,
            () => CompositionTarget.Rendering -= OnRepaintFrame);
        _canvas.PaintSurface += OnPaintSurface;
        _canvas.SizeChanged += OnCanvasSizeChanged;
        _canvas.Tapped += OnCanvasTapped;
        _ = new PanZoomInputAdapter(_canvas, new MapSurfaceInputTarget(() => _surface), useSystemInertia: false, acceptsRotation: true);
    }

    public event EventHandler<MapMarker>? MarkerClicked;

    public event EventHandler? MapStateChanged;

    public FrameworkElement Element => this;

    public FrameworkElement InputElement => _canvas;

    public IMapSurface? Surface
    {
        get => _surface;
        set
        {
            var surface = SkiaMapSurface.From(value);
            if (ReferenceEquals(_surface, surface))
            {
                return;
            }

            if (_surface is { } old)
            {
                old.ViewChanged -= OnSurfaceViewChanged;
                old.Invalidated -= OnSurfaceInvalidated;
                old.AnimationStarted -= OnSurfaceAnimationStarted;
                StopAnimating();
                _repaint.Cancel();
                old.AbandonPinch();
            }

            _surface = surface;
            if (surface is not null)
            {
                surface.ViewChanged += OnSurfaceViewChanged;
                surface.Invalidated += OnSurfaceInvalidated;
                surface.AnimationStarted += OnSurfaceAnimationStarted;
                surface.SetSize(_canvas.ActualWidth, _canvas.ActualHeight);
            }

            _canvas.Invalidate();
            MapStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnRepaintFrame(object? sender, object e) => _repaint.OnFrame();

    private void OnSurfaceViewChanged(object? sender, EventArgs e)
    {
        _repaint.Request();
        MapStateChanged?.Invoke(this, EventArgs.Empty);
    }

    // 慣性・補間の間は、描画の周期（画面の更新）ごとに、表示面の視点を進める。終わったら周期の購読をやめる
    private void OnSurfaceAnimationStarted(object? sender, EventArgs e)
    {
        if (_animating)
        {
            return;
        }

        _animating = true;
        CompositionTarget.Rendering += OnRendering;
    }

    private void OnRendering(object? sender, object e)
    {
        if (_surface?.AdvanceAnimation() != true)
        {
            StopAnimating();
        }
    }

    private void StopAnimating()
    {
        if (!_animating)
        {
            return;
        }

        _animating = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    // 背景の取得したタイルが加わった通知は、取得したスレッドから届く。描画の要求は UI スレッドで行う
    private void OnSurfaceInvalidated(object? sender, EventArgs e)
    {
        if (DispatcherQueue.HasThreadAccess)
        {
            InvalidateCanvas();
        }
        else
        {
            _ = DispatcherQueue.TryEnqueueGuarded(InvalidateCanvas);
        }
    }

    private void InvalidateCanvas()
    {
        _repaint.Request();
        MapStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnCanvasTapped(object sender, TappedRoutedEventArgs e)
    {
        if (_surface is not { } surface)
        {
            return;
        }

        var position = e.GetPosition(_canvas);

        // 帰属表示は地図の最前面にあるので、マーカーより先に判定する
        if (surface.Attribution is { } attribution
            && MapAttributionHitTester.FindUrl(attribution, surface.View, position.X, position.Y) is { } url)
        {
            _ = LaunchAttributionLinkAsync(url);
            return;
        }

        if (surface.FindMarkerAt(position.X, position.Y) is { } marker)
        {
            MarkerClicked?.Invoke(this, marker);
        }
    }

    private static async Task LaunchAttributionLinkAsync(string url)
    {
        try
        {
            _ = await Launcher.LaunchUriAsync(new Uri(url));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException
            or System.Runtime.InteropServices.COMException
            or UriFormatException)
        {
            AppLog.Error("Failed to launch the map attribution link.", ex);
        }
    }

    private void OnCanvasSizeChanged(object sender, SizeChangedEventArgs e)
        => _surface?.SetSize(e.NewSize.Width, e.NewSize.Height);

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        var surface = _surface;
        if (surface is null || _canvas.ActualWidth <= 0)
        {
            canvas.Clear();
            return;
        }

        // キャンバスは物理ピクセル。論理ピクセルの座標系へ拡大して、表示面と背景には画素密度の違いを意識させない
        var density = e.Info.Width / _canvas.ActualWidth;
        surface.PixelDensity = density;
        var view = surface.View;
        canvas.Save();
        canvas.Scale((float)density);
        if (surface.Background is { } background && view.HasSize)
        {
            background.Draw(canvas, view, density, surface.Zooming);
        }
        else
        {
            canvas.Clear();
        }

        _areaBoundaryRenderer.Draw(canvas, view, surface.AreaBoundaries);
        if (surface.ShowsViewCones)
        {
            SkiaViewConeRenderer.Draw(canvas, view, surface.Markers);
        }

        _markerRenderer.Draw(canvas, view, surface.Markers);
        DrawSelection(canvas, surface, view, density);
        if (surface.Attribution is { } attribution && view.HasSize)
        {
            _attributionRenderer.Draw(canvas, view, attribution);
        }

        canvas.Restore();
        surface.Background?.OnFramePainted();
    }

    private void DrawSelection(SKCanvas canvas, SkiaMapSurface surface, MapViewState view, double density)
    {
        if (surface.SelectionRectangle is not { } selection || !view.HasSize)
        {
            return;
        }

        var (x1, y1) = MapViewProjection.ToScreen(view, selection.Corner1);
        var (x2, y2) = MapViewProjection.ToScreen(view, selection.Corner2);
        var rect = SKRect.Create((float)Math.Min(x1, x2), (float)Math.Min(y1, y2), (float)Math.Abs(x1 - x2), (float)Math.Abs(y1 - y2));
        _selectionOutlinePaint.StrokeWidth = (float)(2 / density);
        canvas.DrawRect(rect, _selectionFillPaint);
        canvas.DrawRect(rect, _selectionOutlinePaint);
    }
}
