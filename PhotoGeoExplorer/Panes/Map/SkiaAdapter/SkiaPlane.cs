using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using PhotoGeoExplorer.Services.MapRendering;
using SkiaSharp;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>傾いた地図の地面を描く（#502）。行列の変換と、画素の変形の並列化。</summary>
/// <remarks>
/// 遠近のついた画像の描画は、画素ごとに割り算が要って CPU では遅い（1920×1000・150% で 1 回 44 ms）。
/// 描く先を横の帯に分けて並列に描き、できた画像を等倍で置く。
/// </remarks>
internal sealed class SkiaPlane : IDisposable
{
    private static readonly int BandCount = Math.Clamp(Environment.ProcessorCount, 1, 8);

    private readonly SKPaint _paint = new() { IsAntialias = false };
    private SKBitmap? _buffer;

    internal static SKMatrix ToMatrix(PlaneTransform transform) => new(
        (float)transform.M11, (float)transform.M12, (float)transform.M13,
        (float)transform.M21, (float)transform.M22, (float)transform.M23,
        (float)transform.M31, (float)transform.M32, (float)transform.M33);

    /// <summary>
    /// 表示面の全体を帯に分けて描き、<paramref name="canvas"/> へ重ねる。
    /// </summary>
    /// <param name="canvas">描く先。原点を左上に置き、論理ピクセルの座標系に拡大済みであること</param>
    /// <param name="view">視点。大きさだけを使う</param>
    /// <param name="pixelDensity">画素密度</param>
    /// <param name="draw">帯ごとに、複数のスレッドから同時に呼ばれる。渡すキャンバスは <paramref name="canvas"/> と同じ座標系で、描いたものは帯の中だけに残る</param>
    internal void Draw(SKCanvas canvas, MapViewState view, double pixelDensity, Action<SKCanvas> draw)
    {
        var width = (int)Math.Ceiling(view.WidthDip * pixelDensity);
        var height = (int)Math.Ceiling(view.HeightDip * pixelDensity);
        if (_buffer is null || _buffer.Width != width || _buffer.Height != height)
        {
            _buffer?.Dispose();
            _buffer = new SKBitmap(width, height);
        }

        var buffer = _buffer;
        ForEachBand(band =>
        {
            var top = height * band / BandCount;
            var bottom = height * (band + 1) / BandCount;
            if (bottom == top)
            {
                return;
            }

            using var target = new SKCanvas(buffer);
            target.ClipRect(new SKRect(0, top, width, bottom), SKClipOperation.Intersect, antialias: false);
            target.Clear(SKColors.Transparent);
            target.Scale((float)pixelDensity);
            draw(target);
        });

        canvas.Save();
        canvas.Scale((float)(1 / pixelDensity));
        canvas.DrawBitmap(buffer, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest), _paint);
        canvas.Restore();
    }

    // 呼び出し元のスレッドも帯を受け持ち、全部の帯が終わるまで戻らない。
    // UI スレッドで待つと（Parallel.For やイベントの待機）、待っている間に別の処理が割り込んで描画へ再入し得るので、割り込まれない待ち方をする
    private static void ForEachBand(Action<int> drawBand)
    {
        var next = -1;
        var finished = 0;
        Exception? failure = null;
        for (var i = 1; i < BandCount; i++)
        {
            ThreadPool.UnsafeQueueUserWorkItem(static run => run(), (Action)Run, preferLocal: false);
        }

        Run();
        var spin = default(SpinWait);
        while (Volatile.Read(ref finished) < BandCount)
        {
            spin.SpinOnce();
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Throw(failure);
        }

        void Run()
        {
            int band;
            while ((band = Interlocked.Increment(ref next)) < BandCount)
            {
                try
                {
                    drawBand(band);
                }
#pragma warning disable CA1031 // ほかのスレッドの例外は、呼び出し元のスレッドで投げ直す
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    Interlocked.CompareExchange(ref failure, ex, null);
                }
                finally
                {
                    Interlocked.Increment(ref finished);
                }
            }
        }
    }

    /// <summary>描画に使った領域を手放す。傾いていない間は使わない。</summary>
    internal void Release()
    {
        _buffer?.Dispose();
        _buffer = null;
    }

    public void Dispose()
    {
        Release();
        _paint.Dispose();
    }
}
