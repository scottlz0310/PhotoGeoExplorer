using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PhotoGeoExplorer.Panes.Map.MapsuiAdapter;
using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.Panes.Map.Benchmark;

/// <summary>
/// 計測モードの起動（#389 順序 7）。<see cref="MapBenchmarkOptions.OutputVariable"/> があるときは、通常の画面の代わりに
/// 地図だけの窓を開き、<see cref="MapEngines.Current"/> のエンジンを測って、結果を書いて終了する。
/// </summary>
[ExcludeFromCodeCoverage(Justification = "実ウィンドウを開いて測る UI 配線。指定の解釈は MapBenchmarkOptions で確かめる。Mapsui を削除するときに削除する。")]
internal static class MapBenchmarkMode
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    internal static bool TryStart()
    {
        var options = MapBenchmarkOptions.FromEnvironment(Environment.GetEnvironmentVariable);
        if (options is null)
        {
            return false;
        }

        Start(options);
        return true;
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "窓の Loaded の処理が、測定の後に破棄する。")]
    private static void Start(MapBenchmarkOptions options)
    {
        Directory.CreateDirectory(options.OutputDirectory);
        var queue = DispatcherQueue.GetForCurrentThread();
        var requests = new HttpRequestCounter();
        var engine = MapEngines.Current;
        var surface = engine.CreateSurface();
        var view = engine.CreateView();
        var background = engine.CreateBackground(
            new MapBackgroundRequest(options.Background, UserAgentProvider.UserAgent, TryPostToUi: action => queue.TryEnqueue(() => action())),
            options.CacheDirectory);

        view.Surface = surface;
        view.Element.Width = options.Width;
        view.Element.Height = options.Height;
        view.Element.HorizontalAlignment = HorizontalAlignment.Left;
        view.Element.VerticalAlignment = VerticalAlignment.Top;
        var root = new Grid();
        root.Children.Add(view.Element);
        var window = new Window { Title = $"MapBenchmark {options.Label}", Content = root };
        WindowSizing.Resize(window, options.Width + 60, options.Height + 100);
        window.Activate();

        root.Loaded += async (_, _) =>
        {
            try
            {
                surface.PixelDensity = root.XamlRoot.RasterizationScale;
                surface.ReplaceBackground(background);
                await RunAsync(options, engine, surface, background, requests, root.XamlRoot.RasterizationScale).ConfigureAwait(true);
            }
#pragma warning disable CA1031 // 計測の失敗は、結果の代わりにファイルへ残して終了する
            catch (Exception ex)
#pragma warning restore CA1031
            {
                AppLog.Error("The map benchmark failed.", ex);
                await File.WriteAllTextAsync(Path.Combine(options.OutputDirectory, options.Label + ".error.txt"), ex.ToString()).ConfigureAwait(true);
            }
            finally
            {
                view.Surface = null;
                background.Dispose();
                surface.Dispose();
                requests.Dispose();
                Application.Current.Exit();
            }
        };
    }

    private static async Task RunAsync(
        MapBenchmarkOptions options,
        IMapEngine engine,
        IMapSurface surface,
        IMapBackground background,
        HttpRequestCounter requests,
        double rasterizationScale)
    {
        void CompleteGesture()
        {
            surface.CompleteGesture();

            // 実際の操作では、Mapsui の表示コントロールが操作の終了時にデータを取り直す
            (surface as MapsuiMapSurface)?.RefreshAfterGesture();
        }

        var pin = Path.Combine(AppContext.BaseDirectory, "Assets", "MapPins", "green_pin.png");
        using var runner = new MapBenchmarkRunner(surface, background, CompleteGesture, requests, pin);
        var results = await runner.RunAsync().ConfigureAwait(true);
        var report = new
        {
            options.Label,
            Engine = engine.GetType().Name,
            Background = options.Background.ToString(),
            options.Width,
            options.Height,
            RasterizationScale = rasterizationScale,
            TotalRequests = requests.Count,
            Results = results
        };
        await File.WriteAllTextAsync(
            Path.Combine(options.OutputDirectory, options.Label + ".json"),
            JsonSerializer.Serialize(report, JsonOptions)).ConfigureAwait(true);
    }
}
