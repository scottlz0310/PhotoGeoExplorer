// 生成した SKImage の所有権は、描画結果から背景へ渡る
#pragma warning disable CA2000
using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoMapStudio.Rendering;
using SkiaSharp;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class SkiaVectorBackgroundTests
{
    private const int Size = 100;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly SKColor Drawn = new(200, 30, 30);

    private static MapViewState View(double centerX = 0)
        => new(true, centerX, 0, 10, Size, Size);

    private static SkiaVectorBackground Create(FakeRenderer renderer, bool opaque = true)
        => new(renderer, static action => { action(); return true; }, MapTileSourceType.OpenFreeMapVector, "OpenFreeMap", opaque);

    private static SKBitmap Render(SkiaVectorBackground background, MapViewState view, double density = 1, MapZooming? zooming = null)
    {
        var bitmap = new SKBitmap((int)(view.WidthDip * density), (int)(view.HeightDip * density));
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale((float)density);
        background.Draw(canvas, view, density, zooming);
        return bitmap;
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "条件が満たされないまま待ち時間を超えた。");
            await Task.Delay(10).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(true, 255)]
    [InlineData(false, 0)]
    public void BeforeTheFirstImageTheOpaqueBackgroundIsWhiteAndTheOverlayIsTransparent(bool opaque, byte expectedAlpha)
    {
        // 描画が即座に終わると、最初の Draw の途中で画像が届くことがある
        using var renderer = new FakeRenderer { BlockNextCall = new TaskCompletionSource().Task };
        using var background = Create(renderer, opaque);

        using var bitmap = Render(background, View());

        Assert.Equal(expectedAlpha, bitmap.GetPixel(50, 50).Alpha);
        if (opaque)
        {
            Assert.Equal(SKColors.White, bitmap.GetPixel(50, 50));
        }
    }

    [Theory]
    [InlineData(1.0, 100)]
    [InlineData(1.5, 150)]
    public async Task TheFirstDrawRequestsTheViewInPhysicalPixelsAndTheArrivedImageIsDrawn(double density, int expectedPixels)
    {
        using var renderer = new FakeRenderer();
        using var background = Create(renderer);
        var invalidated = new SemaphoreSlim(0);
        background.Invalidated += (_, _) => invalidated.Release();

        using (Render(background, View(), density))
        {
        }

        var request = await renderer.NextRequestAsync().ConfigureAwait(true);
        Assert.Equal(expectedPixels, request.PixelWidth);
        Assert.Equal(expectedPixels, request.PixelHeight);
        Assert.Equal(density, request.PixelRatio);
        Assert.True(await invalidated.WaitAsync(Timeout).ConfigureAwait(true));

        using var bitmap = Render(background, View(), density);
        Assert.Equal(Drawn, bitmap.GetPixel(expectedPixels / 2, expectedPixels / 2));
    }

    // 回している間は対角線の大きさで描いて隅の欠けを防ぎ、止まったら画面の大きさで描き直す
    [Fact]
    public async Task WhileTurningTheImageCoversTheCornersAndTheFinalImageHasTheScreenSize()
    {
        using var renderer = new FakeRenderer();
        using var background = Create(renderer);
        var invalidated = new SemaphoreSlim(0);
        background.Invalidated += (_, _) => invalidated.Release();
        using (Render(background, View()))
        {
        }

        await renderer.NextRequestAsync().ConfigureAwait(true);
        Assert.True(await invalidated.WaitAsync(Timeout).ConfigureAwait(true));

        using (Render(background, View() with { Bearing = 45 }))
        {
        }

        var turning = await renderer.NextRequestAsync().ConfigureAwait(true);
        Assert.Equal((142, 142, 45.0), (turning.PixelWidth, turning.PixelHeight, turning.Bearing));
        Assert.True(await invalidated.WaitAsync(Timeout).ConfigureAwait(true));

        // 続けて回しても、描けている画像だけで隅まで埋まる
        using (var bitmap = Render(background, View() with { Bearing = 90 }))
        {
            Assert.Equal(Drawn, bitmap.GetPixel(1, 1));
            Assert.Equal(Drawn, bitmap.GetPixel(Size - 2, Size - 2));
        }

        await renderer.NextRequestAsync().ConfigureAwait(true);
        Assert.True(await invalidated.WaitAsync(Timeout).ConfigureAwait(true));
        using (Render(background, View() with { Bearing = 90 }))
        {
        }

        var settled = await renderer.NextRequestAsync().ConfigureAwait(true);
        Assert.Equal((Size, Size, 90.0), (settled.PixelWidth, settled.PixelHeight, settled.Bearing));
    }

    // 傾いた地図の描き直しは重いので、行き先が分かっていれば、途中の向きは描かずに行き先だけを広めに描く
    [Fact]
    public async Task WhileTiltingOnlyTheDestinationIsDrawnAndTheOldImageIsTilted()
    {
        using var renderer = new FakeRenderer();
        using var background = Create(renderer);
        var invalidated = new SemaphoreSlim(0);
        background.Invalidated += (_, _) => invalidated.Release();
        using (Render(background, View()))
        {
        }

        await renderer.NextRequestAsync().ConfigureAwait(true);
        Assert.True(await invalidated.WaitAsync(Timeout).ConfigureAwait(true));
        var destination = View() with { Pitch = 45 };
        using (var tilting = Render(background, View() with { Pitch = 20 }, zooming: new MapZooming(destination)))
        {
            // 真上から描いた画像を奥へ倒すと、上の隅は画像が足りず、下地が見える
            Assert.Equal(Drawn, tilting.GetPixel(Size / 2, Size / 2));
            Assert.Equal(SKColors.White, tilting.GetPixel(1, 1));
        }

        var request = await renderer.NextRequestAsync().ConfigureAwait(true);
        Assert.Equal((130, 130, 45.0), (request.PixelWidth, request.PixelHeight, request.Pitch));
        Assert.True(await invalidated.WaitAsync(Timeout).ConfigureAwait(true));

        using (var tilting = Render(background, View() with { Pitch = 40 }, zooming: new MapZooming(destination)))
        {
            Assert.All(tilting.Pixels, pixel => Assert.Equal(Drawn, pixel));
        }

        // 止まった後の描き直しで、画面の大きさの画像へ入れ替わる
        using (Render(background, destination))
        {
        }

        Assert.Equal(2, renderer.CallCount);
        using (Render(background, destination))
        {
        }

        Assert.Equal(Size, (await renderer.NextRequestAsync().ConfigureAwait(true)).PixelWidth);
    }

    // 回転の途中で、描けた画像の反映などのために同じ向きのまま描き直しても、画面の大きさへ戻さない。戻すと、続きを回したときに隅が欠ける
    [Fact]
    public async Task RedrawingAtTheSameBearingKeepsTheCoveringSizeUntilTheOperationEnds()
    {
        using var renderer = new FakeRenderer();
        using var background = Create(renderer);
        using (Render(background, View()))
        {
        }

        await renderer.NextRequestAsync().ConfigureAwait(true);
        var turned = View() with { Bearing = 45 };
        using (Render(background, turned, zooming: new MapZooming(turned)))
        {
        }

        Assert.Equal(142, (await renderer.NextRequestAsync().ConfigureAwait(true)).PixelWidth);
        using (Render(background, turned, zooming: new MapZooming(turned)))
        {
        }

        using (Render(background, turned))
        {
        }

        Assert.Equal(Size, (await renderer.NextRequestAsync().ConfigureAwait(true)).PixelWidth);
        Assert.Equal(3, renderer.CallCount);
    }

    [Fact]
    public async Task DrawingTheSameViewAgainDoesNotRequestAnotherImage()
    {
        using var renderer = new FakeRenderer();
        using var background = Create(renderer);
        var invalidated = new SemaphoreSlim(0);
        background.Invalidated += (_, _) => invalidated.Release();

        using (Render(background, View()))
        {
        }

        Assert.True(await invalidated.WaitAsync(Timeout).ConfigureAwait(true));
        using (Render(background, View()))
        {
        }

        using (Render(background, View()))
        {
        }

        Assert.Equal(1, renderer.CallCount);
    }

    // 新しい画像が届くまでは、直前の画像を視点に合わせて動かして描く（中心を右へ半画面分動かすと、画像は左へ半画面ずれる）
    [Fact]
    public async Task UntilTheNewImageArrivesThePreviousImageFollowsTheView()
    {
        using var renderer = new FakeRenderer();
        using var background = Create(renderer);
        var invalidated = new SemaphoreSlim(0);
        background.Invalidated += (_, _) => invalidated.Release();
        using (Render(background, View()))
        {
        }

        Assert.True(await invalidated.WaitAsync(Timeout).ConfigureAwait(true));
        var gate = new TaskCompletionSource();
        renderer.BlockNextCall = gate.Task;

        using var bitmap = Render(background, View(centerX: 10 * Size / 2));

        Assert.Equal(Drawn, bitmap.GetPixel(25, 50));
        Assert.Equal(SKColors.White, bitmap.GetPixel(75, 50));
        gate.SetResult();
    }

    [Fact]
    public async Task FrameRenderedIsRaisedOnceWhenTheImageForTheCurrentViewIsPainted()
    {
        using var renderer = new FakeRenderer();
        using var background = Create(renderer);
        var invalidated = new SemaphoreSlim(0);
        background.Invalidated += (_, _) => invalidated.Release();
        var rendered = 0;
        background.FrameRendered += (_, _) => rendered++;
        using (Render(background, View()))
        {
        }

        background.OnFramePainted();
        Assert.Equal(0, rendered);

        Assert.True(await invalidated.WaitAsync(Timeout).ConfigureAwait(true));
        await WaitForAsync(() => !background.IsBusy).ConfigureAwait(true);
        using (Render(background, View()))
        {
        }

        background.OnFramePainted();
        background.OnFramePainted();

        Assert.Equal(1, rendered);
    }

    [Fact]
    public async Task FrameRenderedIsNotRaisedForAnImageOfAnotherView()
    {
        using var renderer = new FakeRenderer();
        using var background = Create(renderer);
        var invalidated = new SemaphoreSlim(0);
        background.Invalidated += (_, _) => invalidated.Release();
        var rendered = 0;
        background.FrameRendered += (_, _) => rendered++;
        using (Render(background, View()))
        {
        }

        Assert.True(await invalidated.WaitAsync(Timeout).ConfigureAwait(true));
        await WaitForAsync(() => !background.IsBusy).ConfigureAwait(true);
        var gate = new TaskCompletionSource();
        renderer.BlockNextCall = gate.Task;

        using (Render(background, View(centerX: 50)))
        {
        }

        background.OnFramePainted();

        Assert.Equal(0, rendered);
        gate.SetResult();
    }

    [Fact]
    public async Task IsBusyWhileAnImageIsBeingRenderedAndNotifiesTheChange()
    {
        using var renderer = new FakeRenderer();
        using var background = Create(renderer);
        var gate = new TaskCompletionSource();
        renderer.BlockNextCall = gate.Task;
        var notifications = 0;
        background.BusyChanged += (_, _) => Interlocked.Increment(ref notifications);

        using (Render(background, View()))
        {
        }

        Assert.True(background.IsBusy);
        gate.SetResult();
        await WaitForAsync(() => !background.IsBusy).ConfigureAwait(true);
        Assert.True(Volatile.Read(ref notifications) >= 2);
    }

    // 描画に失敗した視点は、反映の完了を通知しない。次の視点の描画は続く
    [Fact]
    public async Task AFailedRenderIsNotReportedAsRenderedAndLaterViewsAreStillDrawn()
    {
        using var renderer = new FakeRenderer { Failure = new InvalidOperationException("boom") };
        using var background = Create(renderer);
        var invalidated = new SemaphoreSlim(0);
        background.Invalidated += (_, _) => invalidated.Release();
        var rendered = 0;
        background.FrameRendered += (_, _) => rendered++;

        using (Render(background, View()))
        {
        }

        await renderer.NextRequestAsync().ConfigureAwait(true);
        await WaitForAsync(() => !background.IsBusy).ConfigureAwait(true);
        background.OnFramePainted();
        Assert.Equal(0, rendered);

        renderer.Failure = null;
        using (Render(background, View(centerX: 50)))
        {
        }

        Assert.True(await invalidated.WaitAsync(Timeout).ConfigureAwait(true));
        using var bitmap = Render(background, View(centerX: 50));
        Assert.Equal(Drawn, bitmap.GetPixel(50, 50));
    }

    // タイルが欠けた画像も表示し、欠けがなくなった後の画像へ置き換わる
    [Fact]
    public async Task AnImageWithMissingTilesIsShownAndLaterViewsAreStillDrawn()
    {
        using var renderer = new FakeRenderer { UnavailableTileCount = 1 };
        using var background = Create(renderer);
        var invalidated = new SemaphoreSlim(0);
        background.Invalidated += (_, _) => invalidated.Release();

        using (Render(background, View()))
        {
        }

        Assert.True(await invalidated.WaitAsync(Timeout).ConfigureAwait(true));
        using (var incomplete = Render(background, View()))
        {
            Assert.Equal(Drawn, incomplete.GetPixel(50, 50));
        }

        renderer.UnavailableTileCount = 0;
        using (Render(background, View(centerX: 50)))
        {
        }

        Assert.True(await invalidated.WaitAsync(Timeout).ConfigureAwait(true));
        Assert.Equal(2, renderer.CallCount);
    }

    [Fact]
    public void AnEmptyViewRequestsNothing()
    {
        using var renderer = new FakeRenderer();
        using var background = Create(renderer);

        using var bitmap = new SKBitmap(Size, Size);
        using var canvas = new SKCanvas(bitmap);
        background.Draw(canvas, new MapViewState(true, 0, 0, 10, 0, Size), 1);

        Assert.Equal(0, renderer.CallCount);
    }

    // 保存用の確定描画は、欠けた地図を許さず、表示中の描画（要求・描き直しの通知）には触らない
    [Theory]
    [InlineData(1.0, 100)]
    [InlineData(1.5, 150)]
    public async Task RenderCompleteAsyncDrawsTheViewWithoutAllowingMissingTilesAndLeavesTheDisplayAlone(double density, int expectedPixels)
    {
        using var renderer = new FakeRenderer();
        using var background = Create(renderer);
        var invalidated = 0;
        background.Invalidated += (_, _) => invalidated++;

        using var image = await background.RenderCompleteAsync(View(), density, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(expectedPixels, image.Width);
        Assert.Equal(expectedPixels, image.Height);
        var request = await renderer.NextRequestAsync().ConfigureAwait(true);
        Assert.False(request.AllowIncompleteMaps);
        Assert.Equal(density, request.PixelRatio);
        Assert.Equal(0, invalidated);
        Assert.False(background.IsBusy);
    }

    [Fact]
    public async Task RenderCompleteAsyncRejectsAViewThatCannotBeRendered()
    {
        using var renderer = new FakeRenderer();
        using var background = Create(renderer);

        await Assert.ThrowsAsync<ArgumentException>(
            async () => await background.RenderCompleteAsync(new MapViewState(true, 0, 0, 10, 0, Size), 1, CancellationToken.None).ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal(0, renderer.CallCount);
    }

    [Fact]
    public async Task RenderCompleteAsyncRejectsADisposedBackground()
    {
        var renderer = new FakeRenderer();
        var background = Create(renderer);
        background.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => background.RenderCompleteAsync(View(), 1, CancellationToken.None));
    }

    [Fact]
    public void DisposingDisposesTheRendererAndRejectsFurtherDrawing()
    {
        var renderer = new FakeRenderer();
        var background = Create(renderer);

        background.Dispose();
        background.Dispose();

        Assert.True(renderer.IsDisposed);
        using var bitmap = new SKBitmap(Size, Size);
        using var canvas = new SKCanvas(bitmap);
        Assert.Throws<ObjectDisposedException>(() => background.Draw(canvas, View(), 1));
    }

    // 新しい画像が届くまでは、直前の画像を地図と一緒に回して描く。横長の画像を 90 度回すと、画面の左右の端が空く
    [Fact]
    public async Task UntilTheNewImageArrivesThePreviousImageTurnsWithTheMap()
    {
        using var renderer = new FakeRenderer();
        using var background = Create(renderer);
        var invalidated = new SemaphoreSlim(0);
        background.Invalidated += (_, _) => invalidated.Release();
        var view = new MapViewState(true, 0, 0, 10, 200, 100);
        using (Render(background, view))
        {
        }

        Assert.True(await invalidated.WaitAsync(Timeout).ConfigureAwait(true));
        renderer.BlockNextCall = new TaskCompletionSource().Task;
        using var bitmap = Render(background, view with { Bearing = 90 });

        Assert.Equal(Drawn, bitmap.GetPixel(100, 5));
        Assert.Equal(Drawn, bitmap.GetPixel(60, 50));
        Assert.Equal(SKColors.White, bitmap.GetPixel(40, 50));
        Assert.Equal(SKColors.White, bitmap.GetPixel(160, 50));
    }

    private sealed class FakeRenderer : IVectorMapRenderer, IDisposable
    {
        private readonly BlockingCollection<VectorViewRequest> _requests = [];
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);

        public bool IsDisposed { get; private set; }

        public Task? BlockNextCall { get; set; }

        public Exception? Failure { get; set; }

        public int UnavailableTileCount { get; set; }

        public async Task<VectorViewResult> RenderViewAsync(VectorViewRequest request, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _callCount);
            var gate = BlockNextCall;
            if (gate is not null)
            {
                BlockNextCall = null;
            }

            _requests.Add(request, cancellationToken);
            if (gate is not null)
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            if (Failure is { } failure)
            {
                throw failure;
            }

            using var bitmap = new SKBitmap(request.PixelWidth, request.PixelHeight);
            bitmap.Erase(Drawn);
            return new VectorViewResult(SKImage.FromBitmap(bitmap), requestedTileCount: 1, UnavailableTileCount);
        }

        public Task<VectorViewRequest> NextRequestAsync()
            => Task.Run(() => _requests.TryTake(out var request, Timeout)
                ? request
                : throw new TimeoutException("描画が要求されないまま待ち時間を超えた。"));

        public void Dispose()
        {
            IsDisposed = true;
            _requests.Dispose();
        }
    }
}
