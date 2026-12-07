using System;
using System.Collections.Generic;
using System.IO;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class SkiaAttributionRendererTests : IDisposable
{
    private const int Size = 600;

    private static readonly MapViewState View = new(true, 0, 0, 1, Size, Size);

    private readonly string _directory = Directory.CreateTempSubdirectory("pge-attribution-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string WriteLogo(string name = "logo.svg")
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 80 20\"><rect width=\"80\" height=\"20\" fill=\"#FF0000\"/></svg>");
        return path;
    }

    private static SKBitmap Paint(SkiaAttributionRenderer renderer, MapBackgroundDescriptor descriptor, MapViewState? view = null)
    {
        var bitmap = new SKBitmap(Size, Size, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);
        renderer.Draw(canvas, view ?? View, descriptor);
        return bitmap;
    }

    private static bool IsUntouched(SKBitmap bitmap, int left, int top, int right, int bottom)
    {
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                if (bitmap.GetPixel(x, y) != SKColors.Black)
                {
                    return false;
                }
            }
        }

        return true;
    }

    [Fact]
    public void EachItemIsDrawnOnALightBackingAtItsPlacement()
    {
        using var renderer = new SkiaAttributionRenderer(WriteLogo(), (_, _) => { });
        var descriptor = MapBackgroundCatalog.Get(MapTileSourceType.OpenStreetMap);
        using var bitmap = Paint(renderer, descriptor);

        foreach (var placement in MapAttributionLayout.PlaceLinks(descriptor))
        {
            var (left, top, right, bottom) = MapAttributionLayout.GetLinkRect(placement, Size, Size);
            // 余白の角は、文字ではなく白い下地（不透明度 200/255）が見える
            var corner = bitmap.GetPixel((int)left, (int)top);
            Assert.InRange(corner.Red, 190, 210);
            Assert.Equal(corner.Red, corner.Green);
            // 項目の外は描かない
            Assert.Equal(SKColors.Black, bitmap.GetPixel((int)left - 2, (int)top - 2));
            Assert.Equal(SKColors.Black, bitmap.GetPixel((int)right + 1, (int)bottom + 1));
        }
    }

    [Fact]
    public void TheTextIsDrawnInDarkInkOverTheBacking()
    {
        using var renderer = new SkiaAttributionRenderer(WriteLogo(), (_, _) => { });
        var descriptor = MapBackgroundCatalog.Get(MapTileSourceType.OpenStreetMap);
        using var bitmap = Paint(renderer, descriptor);
        var placement = MapAttributionLayout.PlaceLinks(descriptor)[0];
        var (left, top, right, bottom) = MapAttributionLayout.GetLinkRect(placement, Size, Size);

        var darkPixels = 0;
        for (var y = (int)top; y < (int)bottom; y++)
        {
            for (var x = (int)left; x < (int)right; x++)
            {
                if (bitmap.GetPixel(x, y).Red < 120)
                {
                    darkPixels++;
                }
            }
        }

        Assert.True(darkPixels > 20, $"dark pixels: {darkPixels}");
    }

    [Fact]
    public void TheMapboxLogoIsDrawnInTheBottomLeftCornerWithItsAspectRatioKept()
    {
        using var renderer = new SkiaAttributionRenderer(WriteLogo(), (_, _) => { });
        var descriptor = MapBackgroundCatalog.Get(MapTileSourceType.MapboxSatellite);
        using var bitmap = Paint(renderer, descriptor);
        var (left, top, right, bottom) = MapAttributionLayout.GetLogoRect(Size);

        // 80×20 の絵は、88×23 の枠の幅（88）へ収まり、高さ 22 で上下に 0.5 ずつ余る
        Assert.Equal(SKColors.Red, bitmap.GetPixel((int)left + 2, (int)((top + bottom) / 2)));
        Assert.Equal(SKColors.Red, bitmap.GetPixel((int)right - 3, (int)((top + bottom) / 2)));
        Assert.Equal(SKColors.Black, bitmap.GetPixel((int)right + 2, (int)((top + bottom) / 2)));
        Assert.Equal(SKColors.Black, bitmap.GetPixel((int)left - 2, (int)((top + bottom) / 2)));
    }

    [Fact]
    public void NoLogoIsDrawnForABackgroundThatDoesNotRequireIt()
    {
        var reports = new List<string>();
        using var renderer = new SkiaAttributionRenderer(WriteLogo(), (path, _) => reports.Add(path));
        using var bitmap = Paint(renderer, MapBackgroundCatalog.Get(MapTileSourceType.OpenStreetMap));
        var (left, top, right, bottom) = MapAttributionLayout.GetLogoRect(Size);

        Assert.True(IsUntouched(bitmap, (int)left, (int)top, (int)right, (int)bottom));
        Assert.Empty(reports);
    }

    [Fact]
    public void AnUnreadableLogoIsReportedOnceAndTheTextIsStillDrawn()
    {
        var missing = Path.Combine(_directory, "missing.svg");
        var reports = new List<string>();
        using var renderer = new SkiaAttributionRenderer(missing, (path, _) => reports.Add(path));
        var descriptor = MapBackgroundCatalog.Get(MapTileSourceType.MapboxSatellite);

        using var first = Paint(renderer, descriptor);
        using var second = Paint(renderer, descriptor);

        Assert.Equal([missing], reports);
        var placement = MapAttributionLayout.PlaceLinks(descriptor)[0];
        var (left, top, _, _) = MapAttributionLayout.GetLinkRect(placement, Size, Size);
        Assert.NotEqual(SKColors.Black, first.GetPixel((int)left, (int)top));
    }

    [Fact]
    public void ABrokenLogoIsReported()
    {
        var path = Path.Combine(_directory, "broken.svg");
        File.WriteAllText(path, "not an svg");
        var reports = new List<string>();
        using var renderer = new SkiaAttributionRenderer(path, (p, _) => reports.Add(p));

        using var bitmap = Paint(renderer, MapBackgroundCatalog.Get(MapTileSourceType.MapboxSatellite));

        Assert.Equal([path], reports);
    }

    [Fact]
    public void NothingIsDrawnBeforeTheSizeIsKnown()
    {
        using var renderer = new SkiaAttributionRenderer(WriteLogo(), (_, _) => { });
        using var bitmap = Paint(renderer, MapBackgroundCatalog.Get(MapTileSourceType.MapboxSatellite), View with { HasSize = false });

        Assert.True(IsUntouched(bitmap, 0, 0, Size, Size));
    }

    [Fact]
    public void DrawingAfterDisposeThrows()
    {
        var renderer = new SkiaAttributionRenderer(WriteLogo(), (_, _) => { });
        renderer.Dispose();
        renderer.Dispose();
        using var bitmap = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(bitmap);

        Assert.Throws<ObjectDisposedException>(() => renderer.Draw(canvas, View, MapBackgroundCatalog.Get(MapTileSourceType.OpenStreetMap)));
    }
}
