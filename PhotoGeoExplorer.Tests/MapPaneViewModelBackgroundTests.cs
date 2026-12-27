using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.State;
using PhotoGeoExplorer.ViewModels;
using Xunit;

#pragma warning disable CA2000 // 地図とレイヤーの所有権は viewModel に移り、viewModel.Cleanup で破棄される。

namespace PhotoGeoExplorer.Tests;

public sealed class MapPaneViewModelBackgroundTests
{
    [Fact]
    public void SwitchTileSourceShowsTheNewBackgroundAndDisposesThePreviousOne()
    {
        var service = new FakeBackgroundMapPaneService();
        var viewModel = CreateInitializedViewModel(service, new RecordingImageService(), out var surface);

        try
        {
            viewModel.SwitchTileSource(MapTileSourceType.OpenStreetMap);
            var first = Assert.Single(service.Created);
            Assert.Same(first, surface.Background);

            viewModel.SwitchTileSource(MapTileSourceType.EsriWorldImagery);
            var second = service.Created[1];

            Assert.Same(second, surface.Background);
            Assert.Equal(1, first.DisposeCount);
            Assert.Equal(0, second.DisposeCount);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Theory]
    [InlineData(MapTileSourceType.OpenStreetMap)]
    [InlineData(MapTileSourceType.EsriWorldImagery)]
    internal void BackgroundChosenBeforeInitializationIsTheOnlyOneRequestedOnFirstRender(MapTileSourceType saved)
    {
        var service = new FakeBackgroundMapPaneService();
        var viewModel = new MapPaneViewModel(service, new WorkspaceState(), new RecordingImageService(), new InMemorySecretStore());

        try
        {
            viewModel.SwitchTileSource(saved);
            typeof(MapPaneViewModel).GetMethod("InitializeMapCore", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(viewModel, null);

            // 既定の背景（OpenFreeMap）の取得は始まらない
            var request = Assert.Single(service.Requests);
            Assert.Equal(saved, request.SourceType);
            Assert.Equal(saved, viewModel.CurrentTileSource);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Fact]
    public void FirstRenderUsesTheDefaultBackgroundWhenNothingWasChosen()
    {
        var service = new FakeBackgroundMapPaneService();
        var viewModel = new MapPaneViewModel(service, new WorkspaceState(), new RecordingImageService(), new InMemorySecretStore());

        try
        {
            typeof(MapPaneViewModel).GetMethod("InitializeMapCore", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(viewModel, null);

            Assert.Equal(AppSettings.DefaultMapTileSource, Assert.Single(service.Requests).SourceType);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Fact]
    public void SwitchTileSourceRequestsTheSelectedSourceAndProvidesAWayToReachTheUiThread()
    {
        var service = new FakeBackgroundMapPaneService();
        var viewModel = CreateInitializedViewModel(service, new RecordingImageService(), out _);

        try
        {
            viewModel.SwitchTileSource(MapTileSourceType.OpenFreeMapVector);

            var request = Assert.Single(service.Requests);
            Assert.Equal(MapTileSourceType.OpenFreeMapVector, request.SourceType);
            Assert.Equal(MapTileSourceType.OpenFreeMapVector, viewModel.CurrentTileSource);
            // UI スレッドのディスパッチャーが無い環境では、渡せないことを false で返す（例外にしない）
            Assert.False(Assert.IsAssignableFrom<Func<Action, bool>>(request.TryPostToUi)(() => { }));
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Fact]
    public void PixelDensityChangeIsForwardedToTheSurface()
    {
        var service = new FakeBackgroundMapPaneService();
        var viewModel = CreateInitializedViewModel(service, new RecordingImageService(), out var surface);

        try
        {
            viewModel.UpdatePixelDensity(1.75);
            Assert.Equal(1.75, surface.PixelDensity);

            viewModel.UpdatePixelDensity(2.0);
            Assert.Equal(2.0, surface.PixelDensity);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    public void InvalidPixelDensityIsIgnored(double invalid)
    {
        var service = new FakeBackgroundMapPaneService();
        var viewModel = CreateInitializedViewModel(service, new RecordingImageService(), out var surface);

        try
        {
            viewModel.UpdatePixelDensity(invalid);

            // 既定の 1.0 のまま
            Assert.Equal(1.0, surface.PixelDensity);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Fact]
    public void BackgroundBusyChangesAreForwardedOnlyFromTheCurrentBackground()
    {
        var service = new FakeBackgroundMapPaneService();
        var viewModel = CreateInitializedViewModel(service, new RecordingImageService(), out _);
        var raised = 0;
        viewModel.BackgroundBusyChanged += (_, _) => raised++;

        try
        {
            viewModel.SwitchTileSource(MapTileSourceType.OpenStreetMap);
            var first = service.Created[0];
            viewModel.SwitchTileSource(MapTileSourceType.EsriWorldImagery);
            var second = service.Created[1];

            first.SetBusy(true);
            Assert.Equal(0, raised);
            Assert.False(viewModel.IsBackgroundBusy);

            second.SetBusy(true);
            Assert.Equal(1, raised);
            Assert.True(viewModel.IsBackgroundBusy);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Fact]
    public void CleanupDisposesTheBackground()
    {
        var service = new FakeBackgroundMapPaneService();
        var viewModel = CreateInitializedViewModel(service, new RecordingImageService(), out _);
        viewModel.SwitchTileSource(MapTileSourceType.OpenStreetMap);
        var background = Assert.Single(service.Created);

        viewModel.Cleanup();

        Assert.Equal(1, background.DisposeCount);
        Assert.False(viewModel.IsBackgroundBusy);
    }

    [Fact]
    public async Task ViewControllerTracksFrameRenderBusyTileSourceAndSetViewAsync()
    {
        var service = new FakeBackgroundMapPaneService();
        var dispatcher = new RecordingUiDispatcher();
        var viewModel = new MapPaneViewModel(
            service,
            new WorkspaceState(),
            new RecordingImageService(),
            new InMemorySecretStore(),
            uiDispatcher: dispatcher);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;

        try
        {
            typeof(MapPaneViewModel).GetMethod("InitializeMapCore", flags)!.Invoke(viewModel, null);
            typeof(MapPaneViewModel).GetField("_isMapInitialized", flags)!.SetValue(viewModel, true);
            var surface = (SkiaMapSurface)viewModel.Surface!;
            surface.SetSize(800, 600);
            var initialBackground = Assert.Single(service.Created);

            // Busy → 非Busy だけでは RenderedSeq は増えない
            initialBackground.SetBusy(true);
            Assert.True(viewModel.ViewController.CurrentStatus.IsBusy);
            initialBackground.SetBusy(false);
            Assert.False(viewModel.ViewController.CurrentStatus.IsBusy);
            Assert.Equal(0, viewModel.ViewController.CurrentStatus.RenderedSeq);

            // 表示用のコントロールは、描いた結果が画面へ出ると背景へ知らせる。そこで採番される
            surface.Background!.OnFramePainted();
            Assert.Equal(1, viewModel.ViewController.CurrentStatus.RenderedSeq);

            // SetViewAsync は注入した IUiDispatcher 経由で UI スレッド実行される
            var moveResult = await viewModel.ViewController.SetViewAsync(new MapViewTarget(43.768436, 142.362436, 17.5)).ConfigureAwait(true);
            Assert.True(moveResult.Succeeded);
            Assert.Equal(17, moveResult.Status.StyleZoom);
            Assert.Equal("z17.5", viewModel.ZoomIndicator.ZoomText);
            Assert.Equal(1, dispatcher.RunAsyncCount);
            Assert.True(dispatcher.TryEnqueueCount >= 1);

            viewModel.UpdatePixelDensity(1.5);
            Assert.Equal(1.5, viewModel.ViewController.CurrentStatus.PixelDensity);
            Assert.Equal(1200, viewModel.ViewController.CurrentStatus.ViewportSize.PhysicalWidth);
            Assert.NotNull(viewModel.ZoomIndicator.ZoomToolTip);

            viewModel.SwitchTileSource(MapTileSourceType.OpenFreeMapVector);
            Assert.Equal("OpenFreeMapVector", viewModel.ViewController.CurrentStatus.TileSource.Displayed);
            Assert.Equal("z17.5", viewModel.ZoomIndicator.ZoomText);
            Assert.NotNull(viewModel.ZoomIndicator.ZoomToolTip);
            var nextBackground = service.Created[1];
            surface.Background!.OnFramePainted();
            Assert.Equal(2, viewModel.ViewController.CurrentStatus.RenderedSeq);
            Assert.Equal(1, initialBackground.FramePaintedCount);
            Assert.Equal(1, nextBackground.FramePaintedCount);

            // 旧背景からの通知は無視される
            initialBackground.RaiseFrameRendered();
            Assert.Equal(2, viewModel.ViewController.CurrentStatus.RenderedSeq);
        }
        finally
        {
            viewModel.Cleanup();
        }

        Assert.False(viewModel.ViewController.CurrentStatus.HasValidViewport);
    }

    [Fact]
    public async Task InitializationRunsOnTheUiThreadAndCompletesAfterTheQueueRunsIt()
    {
        var service = new FakeBackgroundMapPaneService();
        var queue = new Queue<Action>();
        var viewModel = CreateViewModel(service, new UiDispatcher(action => { queue.Enqueue(action); return true; }));

        try
        {
            var initialization = viewModel.InitializeAsync();

            Assert.False(initialization.IsCompleted);
            Assert.Null(viewModel.Surface);
            Assert.Empty(service.Requests);

            RunAll(queue);
            await initialization.ConfigureAwait(true);

            Assert.True(viewModel.IsMapInitialized);
            Assert.NotNull(viewModel.Surface);
            Assert.Single(service.Requests);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(NotSupportedException))]
    public async Task InitializationFailureIsShownOnTheMap(Type exceptionType)
    {
        ArgumentNullException.ThrowIfNull(exceptionType);
        var service = new FakeBackgroundMapPaneService { InitializeFailure = (Exception)Activator.CreateInstance(exceptionType, "test")! };
        var viewModel = CreateViewModel(service, new UiDispatcher(action => { action(); return true; }));

        try
        {
            await viewModel.InitializeAsync().ConfigureAwait(true);

            Assert.False(viewModel.IsMapInitialized);
            Assert.Null(viewModel.Surface);
            Assert.Equal(LocalizationService.GetString("MapStatus.InitFailedTitle"), viewModel.Status.Title);
            Assert.Equal(Microsoft.UI.Xaml.Visibility.Visible, viewModel.Status.Visibility);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Fact]
    public async Task InitializationEndsWithoutAMapWhenTheUiThreadRejectsIt()
    {
        var service = new FakeBackgroundMapPaneService();
        var viewModel = CreateViewModel(service, new UiDispatcher(static _ => false));

        try
        {
            await viewModel.InitializeAsync().ConfigureAwait(true);

            Assert.False(viewModel.IsMapInitialized);
            Assert.Empty(service.Requests);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Fact]
    public async Task BackgroundReachesTheUiThreadThroughTheDispatcher()
    {
        var service = new FakeBackgroundMapPaneService();
        var accepts = true;
        var viewModel = CreateViewModel(service, new UiDispatcher(action =>
        {
            if (accepts)
            {
                action();
            }

            return accepts;
        }));

        try
        {
            await viewModel.InitializeAsync().ConfigureAwait(true);
            var tryPostToUi = Assert.Single(service.Requests).TryPostToUi!;
            var count = 0;

            Assert.True(tryPostToUi(() => count++));
            Assert.Equal(1, count);

            accepts = false;
            Assert.False(tryPostToUi(() => count++));
            Assert.Equal(1, count);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task MapboxAuthenticationFailureIsAppliedOnTheUiThreadOnlyForTheCurrentBackground(bool switchesBeforeApplied, bool expectsNotice)
    {
        var service = new FakeBackgroundMapPaneService();
        var secretStore = new InMemorySecretStore();
        secretStore.Set(SecretKeys.MapboxAccessToken, "pk.test");
        var queue = new Queue<Action>();
        var viewModel = CreateViewModel(service, new UiDispatcher(action => { queue.Enqueue(action); return true; }), secretStore);

        try
        {
            viewModel.SwitchTileSource(MapTileSourceType.MapboxSatellite);
            var initialization = viewModel.InitializeAsync();
            RunAll(queue);
            await initialization.ConfigureAwait(true);
            var mapbox = Assert.Single(service.Requests);

            await Task.Run(() => mapbox.AuthenticationFailed!()).ConfigureAwait(true);
            Assert.Equal(string.Empty, viewModel.BackgroundNotice);

            if (switchesBeforeApplied)
            {
                viewModel.SwitchTileSource(MapTileSourceType.OpenStreetMap);
            }

            RunAll(queue);
            Assert.Equal(
                expectsNotice ? LocalizationService.GetString("MapStatus.MapboxAuthFailed") : string.Empty,
                viewModel.BackgroundNotice);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    private static void RunAll(Queue<Action> queue)
    {
        while (queue.TryDequeue(out var action))
        {
            action();
        }
    }

    private static MapPaneViewModel CreateViewModel(
        FakeBackgroundMapPaneService service,
        IUiDispatcher uiDispatcher,
        ISecretStore? secretStore = null)
        => new(
            service,
            new WorkspaceState(),
            new RecordingImageService(),
            secretStore ?? new InMemorySecretStore(),
            uiDispatcher: uiDispatcher);

    private static MapPaneViewModel CreateInitializedViewModel(
        FakeBackgroundMapPaneService service,
        RecordingImageService imageService,
        out SkiaMapSurface surface)
    {
        var viewModel = new MapPaneViewModel(service, new WorkspaceState(), imageService, new InMemorySecretStore());
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        surface = new SkiaMapSurface();
        typeof(MapPaneViewModel).GetField("_surface", flags)!.SetValue(viewModel, surface);
        typeof(MapPaneViewModel).GetField("_isMapInitialized", flags)!.SetValue(viewModel, true);
        return viewModel;
    }

    private sealed class FakeBackgroundMapPaneService : IMapPaneService
    {
        public List<FakeSkiaBackground> Created { get; } = [];

        public List<MapBackgroundRequest> Requests { get; } = [];

        public Exception? InitializeFailure { get; init; }

        public (IMapBackground Background, IMapSurface Surface) InitializeMap(MapBackgroundRequest background)
        {
            if (InitializeFailure is not null)
            {
                throw InitializeFailure;
            }

            Requests.Add(background);
            var created = new FakeSkiaBackground();
            Created.Add(created);

            return (created, new SkiaMapSurface());
        }

        public IMapImageExporter CreateImageExporter() => throw new NotSupportedException();

        public IMapBackground CreateBackground(MapBackgroundRequest background)
        {
            Requests.Add(background);
            var created = new FakeSkiaBackground();
            Created.Add(created);
            return created;
        }

        public Task<IReadOnlyList<(PhotoListItem Item, PhotoMetadata? Metadata)>> LoadPhotoMetadataAsync(
            IReadOnlyList<PhotoListItem> items,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public string GetTileCacheRootDirectory() => Path.GetTempPath();

        public string GetPinImagePath(PhotoMetadata metadata) => throw new NotSupportedException();

        public bool FileExistsAtPath(string path) => false;
    }

    private sealed class RecordingImageService : IMapImageService
    {
        public string CreateDefaultFileName(DateTimeOffset timestamp) => "map.png";

        public Task SavePngAsync(Stream pngStream, string filePath, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class RecordingUiDispatcher : IUiDispatcher
    {
        public bool IsAvailable => true;

        public int RunAsyncCount { get; private set; }

        public int TryEnqueueCount { get; private set; }

        public Task RunAsync(Action action)
        {
            RunAsyncCount++;
            action();
            return Task.CompletedTask;
        }

        public Task<T> EnqueueAsync<T>(Func<Task<T>> asyncFunc) => asyncFunc();

        public bool TryEnqueue(Action action)
        {
            TryEnqueueCount++;
            action();
            return true;
        }

        public IUiDispatcherTimer? CreateTimer() => null;
    }
}
