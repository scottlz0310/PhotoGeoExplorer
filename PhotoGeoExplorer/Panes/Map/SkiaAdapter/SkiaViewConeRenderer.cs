using System;
using System.Collections.Generic;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// 撮影方向と画角を示す扇形を、撮影位置から描く（#477）。撮影距離は分からないため、画面上の固定の大きさにする。見下ろす地図では、地面に寝かせてつぶす。
/// キャンバスは論理ピクセルの座標系に拡大済みであること。ピンの下に描く。
/// </summary>
internal static class SkiaViewConeRenderer
{
    private const float Radius = (float)ViewConeHitTester.Radius;

    private static readonly SKColor CenterFill = new(32, 128, 255, 150);
    private static readonly SKColor EdgeFill = new(32, 128, 255, 40);
    private static readonly SKColor Halo = new(255, 255, 255, 200);
    private static readonly SKColor Outline = new(24, 96, 200, 220);

    internal static void Draw(SKCanvas canvas, MapViewState view, IReadOnlyList<MapMarker> markers)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(markers);

        if (!view.HasSize)
        {
            return;
        }

        foreach (var marker in markers)
        {
            if (!marker.ShowsViewCone || marker.Metadata.ShotDirection is not { } direction)
            {
                continue;
            }

            var (x, y) = MapViewProjection.ToScreen(view, new GeoPoint(marker.Latitude, marker.Longitude));
            if (x < -Radius || y < -Radius || x > view.WidthDip + Radius || y > view.HeightDip + Radius)
            {
                continue;
            }

            var (shear, scaleY) = MapViewProjection.GroundTiltAt(view, x, y);
            canvas.Save();
            canvas.Concat(new SKMatrix(1, (float)shear, (float)x, 0, (float)scaleY, (float)y, 0, 0, 1));
            DrawSector(canvas, SKPoint.Empty, (float)(direction.Degrees - view.Bearing), (float)direction.HorizontalFieldOfViewDegrees);
            canvas.Restore();
        }
    }

    private static void DrawSector(SKCanvas canvas, SKPoint center, float screenAngle, float fieldOfView)
    {
        var bounds = new SKRect(center.X - Radius, center.Y - Radius, center.X + Radius, center.Y + Radius);
        using var builder = new SKPathBuilder();
        builder.MoveTo(center);
        // Skia の角度は画面の右が 0 度で時計回り。screenAngle は画面の上が 0 度
        builder.ArcTo(bounds, screenAngle - 90 - (fieldOfView / 2), fieldOfView, forceMoveTo: false);
        builder.Close();
        using var path = builder.Detach();

        using var shader = SKShader.CreateRadialGradient(center, Radius, [CenterFill, EdgeFill], SKShaderTileMode.Clamp);
        using var fill = new SKPaint { Shader = shader, IsAntialias = true };
        using var halo = new SKPaint { Color = Halo, IsStroke = true, IsAntialias = true, StrokeWidth = 3, StrokeJoin = SKStrokeJoin.Round };
        using var outline = new SKPaint { Color = Outline, IsStroke = true, IsAntialias = true, StrokeWidth = 1.5f, StrokeJoin = SKStrokeJoin.Round };

        canvas.DrawPath(path, fill);
        canvas.DrawPath(path, halo);
        canvas.DrawPath(path, outline);
    }
}
