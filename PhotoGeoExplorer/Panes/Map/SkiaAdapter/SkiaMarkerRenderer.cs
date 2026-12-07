using System;
using System.Collections.Generic;
using System.IO;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// 写真マーカーを、視点に合わせてキャンバスへ描く（#389 順序 4）。ピン画像があればその画像、無い・読めないときは既定の印（円）で描く。
/// 寸法は <see cref="MarkerHitTester"/> のヒット判定と同じ。ピン画像は初めて描くときに読み込み、以後は使い回す。
/// </summary>
internal sealed class SkiaMarkerRenderer : IDisposable
{
    private const double FallbackExtent = (MarkerHitTester.FallbackDiameter / 2) + 1;

    private static readonly SKColor FallbackFill = new(32, 128, 255, 255);

    private readonly Dictionary<string, SKImage?> _pinImages = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, byte[]> _readFile;
    private readonly Action<string, Exception> _reportFailure;
    private readonly SKPaint _fallbackFillPaint = new() { Color = FallbackFill, IsAntialias = true };
    private readonly SKPaint _fallbackOutlinePaint = new() { Color = SKColors.White, IsStroke = true, IsAntialias = true, StrokeWidth = 2 };
    private bool _disposed;

    internal SkiaMarkerRenderer()
        : this(File.ReadAllBytes, static (path, exception) => AppLog.Error($"Failed to load the map pin image '{path}'. Using the default marker.", exception))
    {
    }

    internal SkiaMarkerRenderer(Func<string, byte[]> readFile, Action<string, Exception> reportFailure)
    {
        _readFile = readFile ?? throw new ArgumentNullException(nameof(readFile));
        _reportFailure = reportFailure ?? throw new ArgumentNullException(nameof(reportFailure));
    }

    /// <summary>ヒット判定に渡す対象。描く順のまま。</summary>
    internal static IReadOnlyList<MarkerHitTarget> ToHitTargets(IReadOnlyList<MapMarker> markers)
    {
        ArgumentNullException.ThrowIfNull(markers);

        var targets = new MarkerHitTarget[markers.Count];
        for (var i = 0; i < targets.Length; i++)
        {
            targets[i] = new MarkerHitTarget(
                new GeoPoint(markers[i].Latitude, markers[i].Longitude),
                IsPin: !string.IsNullOrWhiteSpace(markers[i].PinImagePath));
        }

        return targets;
    }

    /// <summary>
    /// マーカーを、先頭から順に重ねて描く。キャンバスは論理ピクセルの座標系に拡大済みであること。画面の外のマーカーは描かない。
    /// </summary>
    internal void Draw(SKCanvas canvas, MapViewState view, IReadOnlyList<MapMarker> markers)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(markers);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!view.HasSize)
        {
            return;
        }

        foreach (var marker in markers)
        {
            var (x, y) = MapViewProjection.ToScreen(view, new GeoPoint(marker.Latitude, marker.Longitude));
            // ピンは位置の上に伸びるが、既定の円は位置を中心にするため、上端は円の半径（と枠線の半幅）まで残す
            if (x < -MarkerHitTester.PinSize || y < -FallbackExtent || x > view.WidthDip + MarkerHitTester.PinSize || y > view.HeightDip + MarkerHitTester.PinSize)
            {
                continue;
            }

            var pin = GetPinImage(marker.PinImagePath);
            if (pin is null)
            {
                DrawFallback(canvas, (float)x, (float)y);
                continue;
            }

            var half = (float)(MarkerHitTester.PinSize / 2);
            canvas.DrawImage(
                pin,
                SKRect.Create((float)x - half, (float)y - (float)MarkerHitTester.PinSize, (float)MarkerHitTester.PinSize, (float)MarkerHitTester.PinSize),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var image in _pinImages.Values)
        {
            image?.Dispose();
        }

        _pinImages.Clear();
        _fallbackFillPaint.Dispose();
        _fallbackOutlinePaint.Dispose();
    }

    private void DrawFallback(SKCanvas canvas, float x, float y)
    {
        var radius = (float)(MarkerHitTester.FallbackDiameter / 2);
        canvas.DrawCircle(x, y, radius, _fallbackFillPaint);
        canvas.DrawCircle(x, y, radius, _fallbackOutlinePaint);
    }

    private SKImage? GetPinImage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        if (_pinImages.TryGetValue(path, out var cached))
        {
            return cached;
        }

        SKImage? image = null;
        try
        {
            image = SKImage.FromEncodedData(_readFile(path));
            if (image is null)
            {
                throw new InvalidDataException("The pin image could not be decoded.");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _reportFailure(path, exception);
        }

        // 失敗も覚えて、描くたびに読み直し・ログ出力をしない
        _pinImages[path] = image;
        return image;
    }
}
