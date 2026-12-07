using System;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// 地図のタイルを描く前の仮の背景（#389 順序 3 の途中）。海の色と、10 度ごとの緯線・経線だけを描く。
/// 視点の操作（移動・拡大・ホイール・画素密度）が自前の表示面で動くことを確かめるためのもので、ラスタ背景（次の PR）で置き換える。
/// </summary>
internal sealed class SkiaPlaceholderBackground : ISkiaMapBackground
{
    private const int GraticuleStepDegrees = 10;
    private const double MaxGraticuleLatitude = 80;

    private static readonly SKColor OceanColor = new(0xA3, 0xCC, 0xFF);
    private static readonly SKColor GraticuleColor = new(0x5A, 0x7D, 0xA8);

    private readonly SKPaint _graticulePaint = new() { Color = GraticuleColor, IsStroke = true, IsAntialias = true };

    internal SkiaPlaceholderBackground(MapTileSourceType sourceType, string attributionText)
    {
        SourceType = sourceType;
        AttributionText = attributionText ?? throw new ArgumentNullException(nameof(attributionText));
    }

    public MapTileSourceType SourceType { get; }

    public string AttributionText { get; }

    public bool IsBusy => false;

    // 待機する取得がないので、状態は変わらない
    public event EventHandler? BusyChanged
    {
        add { }
        remove { }
    }

    // 描く内容が変わらないので、描き直しを求めることはない
    public event EventHandler? Invalidated
    {
        add { }
        remove { }
    }

    public event EventHandler? FrameRendered;

    public void Draw(SKCanvas canvas, MapViewState view, double pixelDensity)
    {
        ArgumentNullException.ThrowIfNull(canvas);

        canvas.Clear(OceanColor);
        _graticulePaint.StrokeWidth = (float)(1 / pixelDensity);

        var halfWidth = view.WidthDip / 2;
        var halfHeight = view.HeightDip / 2;
        for (var longitude = -180; longitude <= 180; longitude += GraticuleStepDegrees)
        {
            var x = (float)(halfWidth + ((WebMercator.FromLongitude(longitude) - view.CenterX) / view.Resolution));
            canvas.DrawLine(x, 0, x, (float)view.HeightDip, _graticulePaint);
        }

        for (var latitude = -(int)MaxGraticuleLatitude; latitude <= MaxGraticuleLatitude; latitude += GraticuleStepDegrees)
        {
            var y = (float)(halfHeight - ((WebMercator.FromLatitude(latitude) - view.CenterY) / view.Resolution));
            canvas.DrawLine(0, y, (float)view.WidthDip, y, _graticulePaint);
        }
    }

    public void OnFramePainted() => FrameRendered?.Invoke(this, EventArgs.Empty);

    public void Dispose() => _graticulePaint.Dispose();
}
