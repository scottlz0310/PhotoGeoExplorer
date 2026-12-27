using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class SkiaRasterBackgroundTests
{
    private static readonly SKColor Missing = new(0xE8, 0xE8, 0xE8);

    // 階層 0 のタイル 1 枚（256 画素）が、ちょうど画面いっぱいになる視点
    private static readonly MapViewState WholeWorld = new(true, 0, 0, WebMercator.ZoomZeroResolution, 256, 256);

    internal static byte[] SolidPng(SKColor color, int size = 256)
    {
        using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(color);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + 5_000;
        while (!condition())
        {
            Assert.True(Environment.TickCount64 < deadline, "Timed out waiting for the condition.");
            await Task.Delay(5).ConfigureAwait(true);
        }
    }

    private sealed class Owned : IDisposable
    {
        internal bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    // 取得が同期的に完了する背景。Draw の中でタイルが手元に加わる
    private static SkiaRasterBackground CreateImmediate(
        Func<TileKey, byte[]?> tile,
        List<TileKey>? fetched = null,
        List<(TileKey Key, Exception Exception)>? failures = null,
        IDisposable? owned = null)
        => new(
            MapTileSourceType.OpenStreetMap,
            "OSM",
            minLevel: 0,
            maxLevel: 19,
            maxConcurrent: 2,
            (key, _) =>
            {
                fetched?.Add(key);
                return Task.FromResult(tile(key));
            },
            (key, exception) => failures?.Add((key, exception)),
            owned);

    private static SKBitmap Render(SkiaRasterBackground background, MapViewState view, double density)
    {
        var bitmap = new SKBitmap((int)(view.WidthDip * density), (int)(view.HeightDip * density));
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale((float)density);
        background.Draw(canvas, view, density);
        background.OnFramePainted();
        return bitmap;
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    public void DrawsTheTileOnceItHasBeenFetched(double density)
    {
        var red = SolidPng(SKColors.Red);
        using var background = CreateImmediate(_ => red);

        // 初回は、タイルが無いので下地だけ。取得はこの描画の中で完了する
        using var first = Render(background, WholeWorld, density);
        using var second = Render(background, WholeWorld, density);

        var center = (int)(128 * density);
        Assert.Equal(Missing, first.GetPixel(center, center));
        Assert.Equal(SKColors.Red, second.GetPixel(center, center));
        Assert.Equal(SKColors.Red, second.GetPixel(1, 1));
    }

    [Fact]
    public void RequestsTheTilesTheViewNeeds()
    {
        var fetched = new List<TileKey>();
        using var background = CreateImmediate(_ => SolidPng(SKColors.Red), fetched);

        using var bitmap = Render(background, WholeWorld, 1.0);

        Assert.Equal([new TileKey(0, 0, 0)], fetched);
    }

    [Fact]
    public void DoesNotRequestTilesWhilePinchingAndRequestsThemAfterwards()
    {
        var fetched = new List<TileKey>();
        using var background = CreateImmediate(_ => SolidPng(SKColors.Red), fetched);
        var raised = 0;
        background.FrameRendered += (_, _) => raised++;
        using var bitmap = new SKBitmap(256, 256);
        using var canvas = new SKCanvas(bitmap);

        background.Draw(canvas, WholeWorld, 1.0, new MapZooming(Destination: null));
        background.OnFramePainted();

        Assert.Empty(fetched);
        Assert.False(background.IsBusy);
        Assert.Equal(0, raised);

        background.Draw(canvas, WholeWorld, 1.0);

        Assert.Equal([new TileKey(0, 0, 0)], fetched);
    }

    [Fact]
    public void DrawsTheTilesAtHandWhileZooming()
    {
        using var background = CreateImmediate(_ => SolidPng(SKColors.Red));
        using var first = Render(background, WholeWorld, 1.0);
        using var bitmap = new SKBitmap(256, 256);
        using var canvas = new SKCanvas(bitmap);

        background.Draw(canvas, WholeWorld with { Resolution = WholeWorld.Resolution / 2 }, 1.0, new MapZooming(Destination: null));

        Assert.Equal(SKColors.Red, bitmap.GetPixel(128, 128));
    }

    // 中心が画素の途中でも、等倍のタイルは補間されない（1 px の縞が、白と黒のまま描かれる）
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.3)]
    [InlineData(0.5)]
    [InlineData(0.77)]
    public void DrawsTilesAtTheirOwnPixelsWhenTheCenterIsBetweenPixels(double offsetPixels)
    {
        using var background = CreateImmediate(_ => StripedPng(), []);
        var view = WholeWorld with
        {
            CenterX = offsetPixels * WholeWorld.Resolution,
            CenterY = offsetPixels * WholeWorld.Resolution
        };
        using var bitmap = new SKBitmap(256, 256);
        using var canvas = new SKCanvas(bitmap);

        background.Draw(canvas, view, 1.0);
        background.Draw(canvas, view, 1.0);

        var colors = Enumerable.Range(64, 128).Select(x => bitmap.GetPixel(x, 128)).Distinct().Order(Comparer<SKColor>.Create((a, b) => a.Red.CompareTo(b.Red)));
        Assert.Equal([SKColors.Black, SKColors.White], colors);
    }

    private static byte[] StripedPng()
    {
        using var bitmap = new SKBitmap(256, 256);
        for (var x = 0; x < 256; x++)
        {
            for (var y = 0; y < 256; y++)
            {
                bitmap.SetPixel(x, y, x % 2 == 0 ? SKColors.Black : SKColors.White);
            }
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Fact]
    public void RequestsOnlyTheDestinationTilesWhileTheWheelZooms()
    {
        var fetched = new List<TileKey>();
        using var background = CreateImmediate(_ => SolidPng(SKColors.Red), fetched);
        var halfway = WholeWorld with { Resolution = WholeWorld.Resolution / 2 };
        using var bitmap = new SKBitmap(256, 256);
        using var canvas = new SKCanvas(bitmap);

        // 途中の視点は階層 1、行き先は階層 0。要求するのは行き先のタイルだけで、届いたものは途中の描画の代わりになる
        background.Draw(canvas, halfway, 1.0, new MapZooming(WholeWorld));
        background.Draw(canvas, halfway, 1.0, new MapZooming(WholeWorld));

        Assert.Equal([new TileKey(0, 0, 0)], fetched);
        Assert.Equal(SKColors.Red, bitmap.GetPixel(128, 128));
    }

    // 90 度から 0 度へ戻す途中の 45 度では、両端の向きでは見えないタイルが隅に見える
    [Fact]
    public void WhileTurningRequestsTheTilesOfBothTheCurrentAndTheDestinationBearing()
    {
        var fetched = new List<TileKey>();
        using var background = CreateImmediate(_ => SolidPng(SKColors.Red), fetched);
        var destination = new MapViewState(true, 0, 0, WebMercator.ZoomZeroResolution / 1024, 1024, 1024);
        var halfway = destination with { Bearing = 45 };
        using var bitmap = new SKBitmap(1024, 1024);
        using var canvas = new SKCanvas(bitmap);

        background.Draw(canvas, halfway, 1.0, new MapZooming(destination));

        var planner = new RasterTilePlanner(0, 19);
        var atHalfway = planner.Plan(halfway, _ => false).Requests;
        var atDestination = planner.Plan(destination, _ => false).Requests;
        Assert.NotEmpty(atHalfway.Except(atDestination));
        Assert.Equal(atHalfway.Union(atDestination).ToHashSet(), fetched.ToHashSet());
        Assert.Equal(fetched.Count, fetched.Distinct().Count());
    }

    [Fact]
    public void RaisesFrameRenderedOnlyForTheFirstCompletePaintOfAView()
    {
        using var background = CreateImmediate(_ => SolidPng(SKColors.Red));
        var raised = 0;
        background.FrameRendered += (_, _) => raised++;

        using var first = Render(background, WholeWorld, 1.0);
        Assert.Equal(0, raised);

        using var second = Render(background, WholeWorld, 1.0);
        Assert.Equal(1, raised);

        // 同じ視点の描き直しでは、通知しない
        using var third = Render(background, WholeWorld, 1.0);
        Assert.Equal(1, raised);

        // 視点が変われば、完成したフレームをもう一度知らせる
        using var moved = Render(background, WholeWorld with { CenterX = 1_000 }, 1.0);
        Assert.Equal(2, raised);
    }

    [Fact]
    public void DoesNotRaiseFrameRenderedWhileATileIsMissing()
    {
        // 配信元が提供しないタイル（null）は、何度描いても揃わない
        using var background = CreateImmediate(_ => null);
        var raised = 0;
        background.FrameRendered += (_, _) => raised++;

        using var first = Render(background, WholeWorld, 1.0);
        using var second = Render(background, WholeWorld, 1.0);

        Assert.Equal(0, raised);
    }

    [Fact]
    public void ReportsAFailedFetchAndKeepsTheBackgroundUsable()
    {
        var failures = new List<(TileKey Key, Exception Exception)>();
        using var background = new SkiaRasterBackground(
            MapTileSourceType.OpenStreetMap,
            "OSM",
            0,
            19,
            2,
            (_, _) => Task.FromException<byte[]?>(new IOException("network")),
            (key, exception) => failures.Add((key, exception)));
        var raised = 0;
        background.FrameRendered += (_, _) => raised++;

        using var bitmap = Render(background, WholeWorld, 1.0);

        var failure = Assert.Single(failures);
        Assert.Equal(new TileKey(0, 0, 0), failure.Key);
        Assert.IsType<IOException>(failure.Exception);
        Assert.Equal(Missing, bitmap.GetPixel(128, 128));
        Assert.Equal(0, raised);
        Assert.False(background.IsBusy);
    }

    [Fact]
    public void ReportsABrokenImageAsAFailure()
    {
        var failures = new List<(TileKey Key, Exception Exception)>();
        var broken = SolidPng(SKColors.Red)[..40];
        using var background = CreateImmediate(_ => broken, failures: failures);

        using var bitmap = Render(background, WholeWorld, 1.0);

        Assert.IsType<InvalidDataException>(Assert.Single(failures).Exception);
    }

    [Fact]
    public void CountsTheFailedTilesWhileStillReportingThem()
    {
        var failures = new List<(TileKey Key, Exception Exception)>();
        var broken = SolidPng(SKColors.Red)[..40];
        using var background = CreateImmediate(_ => broken, failures: failures);
        Assert.Equal(0, background.FailureCount);

        using var bitmap = Render(background, WholeWorld, 1.0);

        Assert.Equal(1, background.FailureCount);
        Assert.Single(failures);
    }

    [Fact]
    public void RaisesInvalidatedWhenATileArrives()
    {
        using var background = CreateImmediate(_ => SolidPng(SKColors.Red));
        var invalidated = 0;
        background.Invalidated += (_, _) => invalidated++;

        using var bitmap = Render(background, WholeWorld, 1.0);

        Assert.Equal(1, invalidated);
    }

    [Fact]
    public void RaisesBusyChangedWhileTilesAreBeingFetched()
    {
        var pending = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var background = new SkiaRasterBackground(
            MapTileSourceType.OpenStreetMap,
            "OSM",
            0,
            19,
            2,
            (_, _) => pending.Task,
            (_, _) => { });
        var changes = new List<bool>();
        background.BusyChanged += (_, _) => changes.Add(background.IsBusy);

        using var bitmap = Render(background, WholeWorld, 1.0);
        Assert.True(background.IsBusy);
        Assert.Equal([true], changes);

        // 取得の完了は別スレッドで続く。完了を待ってから確かめる
        using var loaded = new ManualResetEventSlim();
        background.Invalidated += (_, _) => loaded.Set();
        pending.SetResult(SolidPng(SKColors.Red));

        Assert.True(loaded.Wait(TimeSpan.FromSeconds(10)));
        Assert.True(SpinWait.SpinUntil(() => changes.Count == 2, TimeSpan.FromSeconds(10)));
        Assert.Equal([true, false], changes);
        Assert.False(background.IsBusy);
    }

    [Fact]
    public void ExposesItsSourceAndAttribution()
    {
        using var background = CreateImmediate(_ => null);

        Assert.Equal(MapTileSourceType.OpenStreetMap, background.SourceType);
        Assert.Equal("OSM", background.AttributionText);
    }

    [Fact]
    public void DisposeReleasesTheOwnedResourcesAndStopsDrawing()
    {
        using var owned = new Owned();
        var background = CreateImmediate(_ => null, owned: owned);

        background.Dispose();
        background.Dispose();

        Assert.True(owned.Disposed);
        using var bitmap = new SKBitmap(256, 256);
        using var canvas = new SKCanvas(bitmap);
        Assert.Throws<ObjectDisposedException>(() => background.Draw(canvas, WholeWorld, 1.0));
    }

    // 取得が使う資源は、取り消した取得がすべて終わるまで破棄しない
    [Fact]
    public async Task DisposeKeepsTheOwnedResourcesUntilTheCanceledFetchesFinish()
    {
        using var owned = new Owned();
        var pending = new List<TaskCompletionSource<byte[]?>>();
        var tokens = new List<CancellationToken>();
        var failures = new List<TileKey>();
        using var background = new SkiaRasterBackground(
            MapTileSourceType.OpenStreetMap,
            "OSM",
            minLevel: 1,
            maxLevel: 19,
            maxConcurrent: 2,
            (_, cancellationToken) =>
            {
                var completion = new TaskCompletionSource<byte[]?>();
                pending.Add(completion);
                tokens.Add(cancellationToken);
                return completion.Task;
            },
            (key, _) => failures.Add(key),
            owned);
        using (Render(background, new MapViewState(true, 0, 0, WebMercator.ZoomZeroResolution / 2, 200, 200), 1.0))
        {
            Assert.Equal(2, pending.Count);
        }

        background.Dispose();

        Assert.All(tokens, token => Assert.True(token.IsCancellationRequested));
        Assert.False(owned.Disposed);

        pending[0].SetCanceled(tokens[0]);
        Assert.False(owned.Disposed);

        pending[1].SetCanceled(tokens[1]);
        await WaitForAsync(() => owned.Disposed).ConfigureAwait(true);
        Assert.False(background.IsBusy);
        Assert.Empty(failures);
    }

    // 階層 1 の 4 枚（左上から赤・緑・青・黄）は、東を上にすると反時計回りに 1 つずつずれて見える
    [Theory]
    [InlineData(0, 0xFFFF0000, 0xFF00FF00, 0xFF0000FF, 0xFFFFFF00)]
    [InlineData(90, 0xFF00FF00, 0xFFFFFF00, 0xFFFF0000, 0xFF0000FF)]
    public void TheTilesTurnWithTheMap(double bearing, uint topLeft, uint topRight, uint bottomLeft, uint bottomRight)
    {
        SKColor[] colors = [new(0xFFFF0000), new(0xFF00FF00), new(0xFF0000FF), new(0xFFFFFF00)];
        using var background = CreateImmediate(key => SolidPng(colors[(key.Y * 2) + key.X]));
        var view = new MapViewState(true, 0, 0, WebMercator.ZoomZeroResolution / 2, 200, 200, bearing);
        using var first = Render(background, view, 1.0);
        using var bitmap = Render(background, view, 1.0);

        Assert.Equal(new SKColor(topLeft), bitmap.GetPixel(50, 50));
        Assert.Equal(new SKColor(topRight), bitmap.GetPixel(150, 50));
        Assert.Equal(new SKColor(bottomLeft), bitmap.GetPixel(50, 150));
        Assert.Equal(new SKColor(bottomRight), bitmap.GetPixel(150, 150));
    }

    // 傾けても、画面の隅とタイルの継ぎ目に下地が見えない
    [Theory]
    [InlineData(17, 1.0)]
    [InlineData(45, 1.5)]
    [InlineData(200, 1.25)]
    public void ATurnedMapHasNoGaps(double bearing, double density)
    {
        var red = SolidPng(SKColors.Red);
        using var background = CreateImmediate(_ => red);
        var view = new MapViewState(true, 1234, 5678, WebMercator.ZoomZeroResolution / 40, 500, 300, bearing);
        using var first = Render(background, view, density);
        using var bitmap = Render(background, view, density);

        Assert.All(bitmap.Pixels, pixel => Assert.Equal(SKColors.Red, pixel));
    }

    // 見下ろす地図でも、画面の隅・タイルの継ぎ目・並列に描く帯の境目に、下地が見えない。
    // 欠けるかどうかは視点と帯の数（CPU の数）で変わり、欠ける視点は 100 に数個なので、多くの視点で確かめる
    [Fact]
    public void ATiltedMapHasNoGaps()
    {
        var red = SolidPng(SKColors.Red);
        double[] densities = [1.0, 1.25, 1.5, 2.0];
        double[] pitches = [5, 15, 30, 45];
        for (var i = 0; i < 160; i++)
        {
            using var background = CreateImmediate(_ => red);
            var view = new MapViewState(
                true, 1234 + (i * 5381), 5678 - (i * 7919), WebMercator.ZoomZeroResolution / (32 + (i % 32)), 500, 300, i % 3 == 0 ? 0 : i * 37 % 360, pitches[i % 4]);
            var density = densities[i / 4 % 4];
            using var first = Render(background, view, density);
            using var bitmap = Render(background, view, density);

            var gaps = bitmap.Pixels.Count(static pixel => pixel != SKColors.Red);
            Assert.True(gaps == 0, $"{gaps} px: {view}, {density}");
        }
    }

    // 階層 1 の 4 枚の境目は、傾けても中心を通り、左右の境目は投影どおりの位置に出る
    [Fact]
    public void TheTilesTiltWithTheMap()
    {
        SKColor[] colors = [new(0xFFFF0000), new(0xFF00FF00), new(0xFF0000FF), new(0xFFFFFF00)];
        using var background = CreateImmediate(key => SolidPng(colors[(key.Y * 2) + key.X]));
        var view = new MapViewState(true, 0, 0, WebMercator.ZoomZeroResolution / 2, 200, 200, 30, 45);
        using var first = Render(background, view, 1.0);
        using var bitmap = Render(background, view, 1.0);

        foreach (var (east, north, color) in new[] { (-40, 40, 0), (40, 40, 1), (-40, -40, 2), (40, -40, 3) })
        {
            var (x, y) = MapViewProjection.ToScreen(view, new WorldPoint(east * view.Resolution, north * view.Resolution));
            Assert.Equal(colors[color], bitmap.GetPixel((int)x, (int)y));
        }
    }
}
