using System;
using System.Collections.Generic;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// 字地名の境界を描く（#476）。背景の上、扇形とピンの下に描く。
/// </summary>
/// <remarks>
/// パスは境界が替わったときだけ作り、移動・拡大は座標変換だけで描く。線は 1 物理ピクセル（太さ 0）にする。
/// 太い線は輪郭の計算が重く、市街地の z14 で 1 回 20 ms を超えて操作に追従できない（太さ 0 なら約 4 ms。札幌、1920×1000 での計測）。
/// </remarks>
internal sealed class SkiaAreaBoundaryRenderer : IDisposable
{
    private const float HighlightWidth = 3;

    // 隣り合う区画が共有する線は 2 回描かれるため、線は不透明にする
    private readonly SKPaint _linePaint = new() { Color = new SKColor(150, 40, 140), IsStroke = true, IsAntialias = true, StrokeWidth = 0 };
    private readonly SKPaint _highlightPaint = new() { Color = new SKColor(150, 40, 140), IsStroke = true, IsAntialias = true, StrokeJoin = SKStrokeJoin.Round };
    private readonly SKPaint _highlightFillPaint = new() { Color = new SKColor(200, 60, 190, 48), IsAntialias = true };
    private readonly List<(string KeyCode, SKPath Path)> _paths = [];
    private IReadOnlyList<AreaBoundary>? _source;
    private WorldPoint _origin;

    /// <summary>
    /// 境界を描く。キャンバスは論理ピクセルの座標系に拡大済みであること。
    /// </summary>
    internal void Draw(SKCanvas canvas, MapViewState view, AreaBoundaryLayer? layer)
    {
        ArgumentNullException.ThrowIfNull(canvas);

        if (!ReferenceEquals(_source, layer?.Boundaries))
        {
            RebuildPaths(layer?.Boundaries);
        }

        if (layer is null || !view.HasSize)
        {
            return;
        }

        var (x, y) = MapViewProjection.ToScreen(view, _origin);
        var scale = (float)(1 / view.Resolution);
        canvas.Save();
        canvas.Translate((float)x, (float)y);
        canvas.RotateDegrees((float)-view.Bearing);
        canvas.Scale(scale);
        foreach (var (_, path) in _paths)
        {
            canvas.DrawPath(path, _linePaint);
        }

        if (layer.HighlightedKeyCode is { } highlighted)
        {
            _highlightPaint.StrokeWidth = HighlightWidth / scale;
            foreach (var (keyCode, path) in _paths)
            {
                if (string.Equals(keyCode, highlighted, StringComparison.Ordinal))
                {
                    canvas.DrawPath(path, _highlightFillPaint);
                    canvas.DrawPath(path, _highlightPaint);
                }
            }
        }

        canvas.Restore();
    }

    public void Dispose()
    {
        RebuildPaths(null);
        _linePaint.Dispose();
        _highlightPaint.Dispose();
        _highlightFillPaint.Dispose();
    }

    // Web メルカトルの値は float では粗いので、最初の点を原点にした差で持つ
    private void RebuildPaths(IReadOnlyList<AreaBoundary>? boundaries)
    {
        foreach (var (_, path) in _paths)
        {
            path.Dispose();
        }

        _paths.Clear();
        _source = boundaries;
        if (boundaries is not { Count: > 0 })
        {
            return;
        }

        _origin = boundaries[0].Rings[0][0];
        foreach (var boundary in boundaries)
        {
            using var builder = new SKPathBuilder { FillType = SKPathFillType.EvenOdd };
            foreach (var ring in boundary.Rings)
            {
                var points = new SKPoint[ring.Count];
                for (var i = 0; i < points.Length; i++)
                {
                    points[i] = new SKPoint((float)(ring[i].X - _origin.X), (float)(_origin.Y - ring[i].Y));
                }

                builder.AddPoly(points, close: true);
            }

            _paths.Add((boundary.KeyCode, builder.Detach()));
        }
    }
}
