using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.Services.PanZoom;

namespace PhotoGeoExplorer.Panes.Map.Benchmark;

/// <summary>1 つの操作の測定値。</summary>
/// <param name="Location">場所</param>
/// <param name="Operation">操作</param>
/// <param name="Frames">操作中の描画間隔（ジャンプは操作がないので <see langword="null"/>）</param>
/// <param name="SharpMs">操作の後、最新の視点の画像が画面に出るまでの時間。時間切れは -1</param>
/// <param name="RequestsDuring">操作中に始まった HTTP リクエスト</param>
/// <param name="RequestsAfter">操作の後、画像が揃うまでに始まった HTTP リクエスト</param>
/// <param name="CpuMs">操作の開始から画像が揃うまでの、プロセスの CPU 時間</param>
/// <param name="TravelPixels">指を離した後に滑った距離（慣性の操作だけ）</param>
internal sealed record MapBenchmarkResult(
    string Location,
    string Operation,
    FrameStatistics? Frames,
    double SharpMs,
    long RequestsDuring,
    long RequestsAfter,
    double CpuMs,
    double? TravelPixels = null);

/// <summary>
/// 決まった台本で地図を操作し、描画間隔・画像が揃うまでの時間・HTTP リクエスト数を測る。
/// 操作は、利用者の入力と同じ表示面の経路（<see cref="IMapSurface.ApplyGesture"/>・<see cref="IMapSurface.CompleteGesture"/>・
/// <see cref="IMapSurface.ZoomByWheel"/>）で与える。UI スレッドで実行する。
/// </summary>
[ExcludeFromCodeCoverage(Justification = "実ウィンドウの描画周期と、実際のタイルの取得を測る台本。Mapsui を削除するときに削除する。")]
internal sealed class MapBenchmarkRunner : IDisposable
{
    private const int ContinuousFrames = 150;
    private const int SharpTimeoutMs = 30_000;
    private const int MarkerCount = 100;
    private static readonly (string Name, GeoPoint Point)[] Locations =
    [
        ("sapporo-odori", new GeoPoint(43.0606, 141.3469)),
        ("sapporo-okadama", new GeoPoint(43.1180, 141.3900))
    ];

    private readonly IMapSurface _surface;
    private readonly IMapBackground _background;
    private readonly Action _completeGesture;
    private readonly HttpRequestCounter _requests;
    private readonly string _pinImagePath;
    private readonly List<MapBenchmarkResult> _results = [];
    private TaskCompletionSource? _nextFrame;
    private List<double>? _intervals;
    private long _lastFrameAt;
    private long _viewChangedAt;
    private long _renderedAt;

    internal MapBenchmarkRunner(
        IMapSurface surface,
        IMapBackground background,
        Action completeGesture,
        HttpRequestCounter requests,
        string pinImagePath)
    {
        _surface = surface;
        _background = background;
        _completeGesture = completeGesture;
        _requests = requests;
        _pinImagePath = pinImagePath;
        _surface.ViewChanged += OnViewChanged;
        _background.FrameRendered += OnFrameRendered;
        CompositionTarget.Rendering += OnRendering;
    }

    public void Dispose()
    {
        CompositionTarget.Rendering -= OnRendering;
        _background.FrameRendered -= OnFrameRendered;
        _surface.ViewChanged -= OnViewChanged;
    }

    internal async Task<IReadOnlyList<MapBenchmarkResult>> RunAsync()
    {
        await WaitFramesAsync(20).ConfigureAwait(true);
        if (!_surface.View.HasSize)
        {
            throw new InvalidOperationException("The map surface has no size.");
        }

        foreach (var (name, point) in Locations)
        {
            _surface.ShowMarkers(CreateMarkers(point));
            await JumpAsync(name, point).ConfigureAwait(true);
            await DragAsync(name, point).ConfigureAwait(true);
            await PinchAsync(name, point).ConfigureAwait(true);
            await WheelAsync(name, point).ConfigureAwait(true);
            await FlingAsync(name, point).ConfigureAwait(true);
        }

        return _results;
    }

    private async Task JumpAsync(string location, GeoPoint point)
    {
        await MoveToAsync(point, 10).ConfigureAwait(true);
        var requests = _requests.Count;
        var cpu = CpuTime();
        SetView(point, 17);
        var sharp = await WaitSharpAsync().ConfigureAwait(true);
        _results.Add(new MapBenchmarkResult(location, "jump-z10-z17", null, sharp, 0, _requests.Count - requests, ElapsedCpu(cpu)));
    }

    // 1 フレームに 6 px（約 360 px/s。慣性の下限より遅い）で、150 フレーム引っ張る
    private Task DragAsync(string location, GeoPoint point)
        => MeasureAsync(location, "drag-z17", point, 17, async () =>
        {
            await DragPointerAsync(ContinuousFrames, -6).ConfigureAwait(true);
            _completeGesture();
        });

    // z15 から z19 まで、中心を基準に少しずつ拡大する（ピンチ）
    private Task PinchAsync(string location, GeoPoint point)
        => MeasureAsync(location, "pinch-z15-z19", point, 15, async () =>
        {
            var factor = Math.Pow(2, 4.0 / ContinuousFrames);
            for (var i = 0; i < ContinuousFrames; i++)
            {
                _surface.ApplyGesture(Center(), factor, 0, 0);
                await NextFrameAsync().ConfigureAwait(true);
            }

            _completeGesture();
        });

    // 拡大に 4 ノッチ、縮小に 4 ノッチ。ノッチは約 200 ms おきで、前の補間の途中に重ねる
    private Task WheelAsync(string location, GeoPoint point)
        => MeasureAsync(location, "wheel-z15-z19-z15", point, 15, async () =>
        {
            foreach (var delta in new[] { 120, -120 })
            {
                for (var notch = 0; notch < 4; notch++)
                {
                    _surface.ZoomByWheel(delta, Center());
                    await WaitFramesAsync(12).ConfigureAwait(true);
                }

                await WaitFramesAsync(45).ConfigureAwait(true);
            }
        });

    // 1 フレームに 40 px（約 2400 px/s）で 8 フレーム引っ張って離し、滑り終わるまで測る
    private async Task FlingAsync(string location, GeoPoint point)
    {
        double travel = 0;
        await MeasureAsync(location, "fling-z17", point, 17, async () =>
        {
            await DragPointerAsync(8, -40).ConfigureAwait(true);
            var released = _surface.View;
            _completeGesture();
            await WaitFramesAsync(75).ConfigureAwait(true);
            travel = Math.Abs(_surface.View.CenterX - released.CenterX) / released.Resolution;
        }).ConfigureAwait(true);
        _results[^1] = _results[^1] with { TravelPixels = Math.Round(travel, 1) };
    }

    private async Task DragPointerAsync(int frames, double deltaX)
    {
        var pointer = Center();
        for (var i = 0; i < frames; i++)
        {
            _surface.ApplyGesture(pointer, 1, deltaX, 0);
            pointer = new PanZoomPoint(pointer.X + deltaX, pointer.Y);
            await NextFrameAsync().ConfigureAwait(true);
        }
    }

    private async Task MeasureAsync(string location, string operation, GeoPoint point, double zoom, Func<Task> act)
    {
        await MoveToAsync(point, zoom).ConfigureAwait(true);
        var requests = _requests.Count;
        var cpu = CpuTime();
        _intervals = [];
        _lastFrameAt = 0;
        await NextFrameAsync().ConfigureAwait(true);
        await act().ConfigureAwait(true);
        var frames = FrameStatistics.From(_intervals);
        _intervals = null;
        var during = _requests.Count - requests;
        var sharp = await WaitSharpAsync().ConfigureAwait(true);
        _results.Add(new MapBenchmarkResult(location, operation, frames, sharp, during, _requests.Count - requests - during, ElapsedCpu(cpu)));
    }

    private async Task MoveToAsync(GeoPoint point, double zoom)
    {
        SetView(point, zoom);
        await WaitSharpAsync().ConfigureAwait(true);
    }

    private void SetView(GeoPoint point, double zoom)
        => _surface.SetView(
            WebMercator.FromLongitude(point.Longitude),
            WebMercator.FromLatitude(point.Latitude),
            WebMercator.ResolutionFromLogicalZoom(zoom));

    private async Task<double> WaitSharpAsync()
    {
        var watch = Stopwatch.StartNew();
        for (var frames = 1; watch.ElapsedMilliseconds < SharpTimeoutMs; frames++)
        {
            await NextFrameAsync().ConfigureAwait(true);
            if (frames >= 4 && Interlocked.Read(ref _renderedAt) > Interlocked.Read(ref _viewChangedAt) && !_background.IsBusy)
            {
                return Math.Round(watch.Elapsed.TotalMilliseconds, 1);
            }
        }

        return -1;
    }

    private async Task WaitFramesAsync(int frames)
    {
        for (var i = 0; i < frames; i++)
        {
            await NextFrameAsync().ConfigureAwait(true);
        }
    }

    private Task NextFrameAsync()
    {
        _nextFrame ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return _nextFrame.Task;
    }

    private void OnRendering(object? sender, object e)
    {
        var now = Stopwatch.GetTimestamp();
        if (_intervals is not null && _lastFrameAt != 0)
        {
            _intervals.Add(Stopwatch.GetElapsedTime(_lastFrameAt, now).TotalMilliseconds);
        }

        _lastFrameAt = now;
        var waiting = _nextFrame;
        _nextFrame = null;
        waiting?.TrySetResult();
    }

    private void OnViewChanged(object? sender, EventArgs e) => Interlocked.Exchange(ref _viewChangedAt, Stopwatch.GetTimestamp());

    private void OnFrameRendered(object? sender, EventArgs e) => Interlocked.Exchange(ref _renderedAt, Stopwatch.GetTimestamp());

    private PanZoomPoint Center()
    {
        var view = _surface.View;
        return new PanZoomPoint(view.WidthDip / 2, view.HeightDip / 2);
    }

    // 地点の周りに格子状に置く。実際の写真と同じピン画像で、描画の負荷をそろえる
    private List<MapMarker> CreateMarkers(GeoPoint center)
        => [.. Enumerable.Range(0, MarkerCount).Select(i =>
        {
            var latitude = center.Latitude + (((i / 10) - 4.5) * 0.0004);
            var longitude = center.Longitude + (((i % 10) - 4.5) * 0.0006);
            var item = new PhotoItem(Path.Combine("benchmark", $"{i}.jpg"), 0, DateTimeOffset.UnixEpoch, isFolder: false);
            var metadata = new PhotoMetadata(takenAt: null, cameraMake: null, cameraModel: null, latitude, longitude);
            return new MapMarker(latitude, longitude, item, metadata, _pinImagePath);
        })];

    private static TimeSpan CpuTime()
    {
        using var process = Process.GetCurrentProcess();
        return process.TotalProcessorTime;
    }

    private static double ElapsedCpu(TimeSpan since) => Math.Round((CpuTime() - since).TotalMilliseconds, 0);
}
