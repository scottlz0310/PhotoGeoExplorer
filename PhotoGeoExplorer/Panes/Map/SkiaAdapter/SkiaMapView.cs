using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.Services.PanZoom;
using SkiaSharp;
using SkiaSharp.Views.Windows;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// 自前の表示面（<see cref="SkiaMapSurface"/>）を、<c>SKXamlCanvas</c>（CPU 描画）で画面に出すコントロール（#389）。
/// 描く内容の判断は表示面と背景が持ち、ここは入力の中継・大きさと画素密度の伝達・描画の呼び出しだけを行う。
/// </summary>
/// <remarks>
/// 移動・拡大の入力は、画像プレビューと同じ <see cref="PanZoomInputAdapter"/> で受ける。慣性は表示面が持つまで（順序 6）無い。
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
    private SkiaMapSurface? _surface;

    internal SkiaMapView()
    {
        // 自動操作（UI Automation）が地図を見つける識別子。Mapsui の表示用コントロールと同じ
        AutomationProperties.SetAutomationId(_canvas, "MapControl");
        Content = _canvas;
        _canvas.PaintSurface += OnPaintSurface;
        _canvas.SizeChanged += OnCanvasSizeChanged;
        _ = new PanZoomInputAdapter(_canvas, new MapSurfaceInputTarget(() => _surface), useSystemInertia: false);
    }

    // マーカーのヒット判定は #389 順序 4 で行う
#pragma warning disable CS0067
    public event EventHandler<MapMarker>? MarkerClicked;
#pragma warning restore CS0067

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
            }

            _surface = surface;
            if (surface is not null)
            {
                surface.ViewChanged += OnSurfaceViewChanged;
                surface.Invalidated += OnSurfaceInvalidated;
                surface.SetSize(_canvas.ActualWidth, _canvas.ActualHeight);
            }

            _canvas.Invalidate();
            MapStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnSurfaceViewChanged(object? sender, EventArgs e)
    {
        _canvas.Invalidate();
        MapStateChanged?.Invoke(this, EventArgs.Empty);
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
            _ = DispatcherQueue.TryEnqueue(InvalidateCanvas);
        }
    }

    private void InvalidateCanvas()
    {
        _canvas.Invalidate();
        MapStateChanged?.Invoke(this, EventArgs.Empty);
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
            background.Draw(canvas, view, density);
        }
        else
        {
            canvas.Clear();
        }

        DrawSelection(canvas, surface, view, density);
        canvas.Restore();
        surface.Background?.OnFramePainted();
    }

    private void DrawSelection(SKCanvas canvas, SkiaMapSurface surface, MapViewState view, double density)
    {
        if (surface.SelectionRectangle is not { } selection || !view.HasSize)
        {
            return;
        }

        float ToScreenX(double longitude) => (float)((view.WidthDip / 2) + ((WebMercator.FromLongitude(longitude) - view.CenterX) / view.Resolution));
        float ToScreenY(double latitude) => (float)((view.HeightDip / 2) - ((WebMercator.FromLatitude(latitude) - view.CenterY) / view.Resolution));

        var rect = SKRect.Create(
            Math.Min(ToScreenX(selection.Corner1.Longitude), ToScreenX(selection.Corner2.Longitude)),
            Math.Min(ToScreenY(selection.Corner1.Latitude), ToScreenY(selection.Corner2.Latitude)),
            Math.Abs(ToScreenX(selection.Corner1.Longitude) - ToScreenX(selection.Corner2.Longitude)),
            Math.Abs(ToScreenY(selection.Corner1.Latitude) - ToScreenY(selection.Corner2.Latitude)));
        _selectionOutlinePaint.StrokeWidth = (float)(2 / density);
        canvas.DrawRect(rect, _selectionFillPaint);
        canvas.DrawRect(rect, _selectionOutlinePaint);
    }
}
