using System;
using System.IO;
using System.Xml;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;
using Svg.Skia;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// 背景地図の帰属表示（項目ごとの文言と、Mapbox のロゴ）を、地図の右下・左下へ描く（#389 順序 5）。
/// 配置は <see cref="MapAttributionLayout"/> で、クリックの判定（<see cref="MapAttributionHitTester"/>）と同じ。
/// </summary>
internal sealed class SkiaAttributionRenderer : IDisposable
{
    private static readonly SKColor TextColor = new(32, 32, 32);
    private static readonly SKColor BackColor = new(255, 255, 255, 200);

    private readonly string _logoPath;
    private readonly Action<string, Exception> _reportFailure;
    private readonly SKFont _font = new(SKTypeface.Default, (float)MapAttributionLayout.TextSize);
    private readonly SKPaint _textPaint = new() { Color = TextColor, IsAntialias = true };
    private readonly SKPaint _backPaint = new() { Color = BackColor };
    private SKSvg? _logo;
    private bool _logoLoaded;
    private bool _disposed;

    internal SkiaAttributionRenderer()
        : this(MapAttribution.MapboxLogoPath, static (path, exception) => AppLog.Error($"Failed to load the map attribution logo '{path}'.", exception))
    {
    }

    /// <param name="logoPath">Mapbox のロゴ（SVG）のパス</param>
    /// <param name="reportFailure">ロゴを読めなかったときの通知（パス・原因）。1 回だけ呼ぶ</param>
    internal SkiaAttributionRenderer(string logoPath, Action<string, Exception> reportFailure)
    {
        _logoPath = logoPath ?? throw new ArgumentNullException(nameof(logoPath));
        _reportFailure = reportFailure ?? throw new ArgumentNullException(nameof(reportFailure));
    }

    /// <summary>
    /// 帰属表示を描く。キャンバスは論理ピクセルの座標系に拡大済みであること。
    /// </summary>
    internal void Draw(SKCanvas canvas, MapViewState view, MapBackgroundDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(descriptor);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!view.HasSize)
        {
            return;
        }

        foreach (var placement in MapAttributionLayout.PlaceLinks(descriptor))
        {
            var (left, top, right, bottom) = MapAttributionLayout.GetLinkRect(placement, view.WidthDip, view.HeightDip);
            canvas.DrawRect(SKRect.Create((float)left, (float)top, (float)(right - left), (float)(bottom - top)), _backPaint);
            var baseline = (float)top + (float)MapAttributionLayout.VerticalPadding - _font.Metrics.Ascent;
            canvas.DrawText(descriptor.AttributionLinks[placement.LinkIndex].Text, (float)(left + MapAttributionLayout.HorizontalPadding), baseline, SKTextAlign.Left, _font, _textPaint);
        }

        if (descriptor.ShowsMapboxLogo)
        {
            DrawLogo(canvas, view.HeightDip);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _logo?.Dispose();
        _font.Dispose();
        _textPaint.Dispose();
        _backPaint.Dispose();
    }

    private void DrawLogo(SKCanvas canvas, double viewHeight)
    {
        var logo = GetLogo();
        if (logo?.Picture is not { } picture)
        {
            return;
        }

        // ロゴは加工できない。縦横比を保ったまま、決められた枠（88×23）の幅へ収め、枠の中央へ置く
        var (left, top, right, bottom) = MapAttributionLayout.GetLogoRect(viewHeight);
        var bounds = picture.CullRect;
        var scale = (float)Math.Min((right - left) / bounds.Width, (bottom - top) / bounds.Height);
        var x = (float)left + ((float)(right - left) - (bounds.Width * scale)) / 2;
        var y = (float)top + ((float)(bottom - top) - (bounds.Height * scale)) / 2;
        canvas.Save();
        canvas.Translate(x - (bounds.Left * scale), y - (bounds.Top * scale));
        canvas.Scale(scale);
        canvas.DrawPicture(picture);
        canvas.Restore();
    }

    private SKSvg? GetLogo()
    {
        if (_logoLoaded)
        {
            return _logo;
        }

        // 失敗も覚えて、描くたびに読み直し・ログ出力をしない
        _logoLoaded = true;
        var svg = new SKSvg();
        try
        {
            if (svg.Load(_logoPath) is null)
            {
                throw new InvalidDataException("The attribution logo could not be parsed.");
            }

            _logo = svg;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or XmlException)
        {
            svg.Dispose();
            _reportFailure(_logoPath, exception);
        }

        return _logo;
    }
}
