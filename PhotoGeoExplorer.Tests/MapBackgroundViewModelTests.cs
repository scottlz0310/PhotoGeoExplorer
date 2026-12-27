using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services;
using Xunit;

#pragma warning disable CA2000 // 背景は viewModel.Release で破棄される。表示面は描画の資源を作らない。

namespace PhotoGeoExplorer.Tests;

public sealed class MapBackgroundViewModelTests
{
    [Fact]
    public void SwitchTileSourceShowsTheNewBackgroundAndDisposesThePreviousOne()
    {
        var service = new FakeBackgroundMapPaneService();
        var surface = new SkiaMapSurface();
        var viewModel = Create(service, surface);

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
            viewModel.Release();
        }
    }

    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(NotSupportedException))]
    public void SwitchTileSourceKeepsTheDisplayedBackgroundWhenTheNewOneCannotBeCreated(Type exceptionType)
    {
        ArgumentNullException.ThrowIfNull(exceptionType);
        var service = new FakeBackgroundMapPaneService();
        var surface = new SkiaMapSurface();
        var viewController = new MapViewController();
        var viewModel = Create(service, surface, viewController: viewController);

        try
        {
            // 代替表示の注意書きが出ている状態から切り替える
            viewModel.SwitchTileSource(MapTileSourceType.MapboxSatellite);
            var displayed = Assert.Single(service.Created);
            var notice = viewModel.Notice;
            var status = viewController.CurrentStatus;
            Assert.NotEmpty(notice);

            service.CreateFailure = (Exception)Activator.CreateInstance(exceptionType, "test")!;
            viewModel.SwitchTileSource(MapTileSourceType.EsriWorldImagery);

            Assert.Same(displayed, surface.Background);
            Assert.Equal(0, displayed.DisposeCount);
            Assert.Equal(MapTileSourceType.MapboxSatellite, viewModel.CurrentTileSource);
            Assert.Equal(notice, viewModel.Notice);
            Assert.Equal(status, viewController.CurrentStatus);

            // 表示中の背景の通知は届き続ける
            displayed.SetBusy(true);
            Assert.True(viewModel.IsBusy);
        }
        finally
        {
            viewModel.Release();
        }
    }

    [Fact]
    public void SwitchTileSourceOnlyRecordsTheChoiceUntilTheMapIsReady()
    {
        var service = new FakeBackgroundMapPaneService();
        var viewModel = Create(service, surface: null);
        var switched = 0;
        viewModel.Switched += (_, _) => switched++;

        viewModel.SwitchTileSource(MapTileSourceType.EsriWorldImagery);

        Assert.Equal(MapTileSourceType.EsriWorldImagery, viewModel.CurrentTileSource);
        Assert.Empty(service.Requests);
        Assert.Null(viewModel.DisplayedRequest);
        Assert.Equal(0, switched);
    }

    [Fact]
    public void SwitchTileSourceRequestsTheSelectedSourceAndProvidesAWayToReachTheUiThread()
    {
        var service = new FakeBackgroundMapPaneService();
        var viewModel = Create(service, new SkiaMapSurface());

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
            viewModel.Release();
        }
    }

    [Fact]
    public void BackgroundBusyChangesAreForwardedOnlyFromTheCurrentBackground()
    {
        var service = new FakeBackgroundMapPaneService();
        var viewModel = Create(service, new SkiaMapSurface());
        var raised = 0;
        viewModel.BusyChanged += (_, _) => raised++;

        try
        {
            viewModel.SwitchTileSource(MapTileSourceType.OpenStreetMap);
            var first = service.Created[0];
            viewModel.SwitchTileSource(MapTileSourceType.EsriWorldImagery);
            var second = service.Created[1];

            first.SetBusy(true);
            Assert.Equal(0, raised);
            Assert.False(viewModel.IsBusy);

            second.SetBusy(true);
            Assert.Equal(1, raised);
            Assert.True(viewModel.IsBusy);
        }
        finally
        {
            viewModel.Release();
        }
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("   ", false)]
    [InlineData("pk.stored-token", true)]
    public void SwitchTileSourceFallsBackToTheDefaultBackgroundWhenMapboxTokenIsUnavailable(string? storedToken, bool storeFails)
    {
        // Arrange
        var secretStore = new InMemorySecretStore();
        if (storedToken is not null)
        {
            secretStore.Set(SecretKeys.MapboxAccessToken, storedToken);
        }

        if (storeFails)
        {
            secretStore.FailWithVaultError();
        }

        var viewModel = Create(new MapPaneService(), new SkiaMapSurface(), secretStore);

        try
        {
            // Act
            viewModel.SwitchTileSource(MapTileSourceType.MapboxSatellite);

            // Assert: 表示は既定の背景に落とすが、選択されている設定値は書き換えない
            Assert.Equal(MapTileSourceType.MapboxSatellite, viewModel.CurrentTileSource);
            Assert.DoesNotContain(MapAttribution.MapboxText, viewModel.AttributionText, StringComparison.Ordinal);
            Assert.Contains(MapBackgroundCatalog.Default.AttributionLinks[0].Text, viewModel.AttributionText, StringComparison.Ordinal);
            Assert.Equal(
                LocalizationService.Format("MapStatus.MapboxTokenMissing", MapBackgroundCatalog.Default.DisplayName),
                viewModel.Notice);
            Assert.Equal(Microsoft.UI.Xaml.Visibility.Visible, viewModel.NoticeVisibility);
        }
        finally
        {
            viewModel.Release();
        }
    }

    [Fact]
    public void SwitchTileSourceUsesMapboxWhenTokenIsStoredAndReportsAuthenticationFailure()
    {
        // Arrange
        var secretStore = new InMemorySecretStore();
        secretStore.Set(SecretKeys.MapboxAccessToken, "pk.stored-token");
        var engine = new RecordingMapEngine();
        var cacheRoot = Path.Combine(Path.GetTempPath(), "pge-map-vm-" + Guid.NewGuid().ToString("N"));
        var viewModel = Create(
            new MapPaneService(cacheRoot, new CrashReportService(), engine), new SkiaMapSurface(), secretStore);

        try
        {
            // Act
            viewModel.SwitchTileSource(MapTileSourceType.MapboxSatellite);

            // Assert
            var mapbox = Assert.Single(engine.Requests);
            Assert.Equal(MapTileSourceType.MapboxSatellite, mapbox.SourceType);
            Assert.Equal("pk.stored-token", mapbox.MapboxAccessToken);
            Assert.Equal(MapTileSourceType.MapboxSatellite, viewModel.CurrentTileSource);
            Assert.Equal(MapAttribution.MapboxText, viewModel.AttributionText);
            Assert.Equal(string.Empty, viewModel.Notice);
            Assert.Equal(Microsoft.UI.Xaml.Visibility.Collapsed, viewModel.NoticeVisibility);

            // Act: 認証エラー
            mapbox.AuthenticationFailed!();

            // Assert: 自動で他の背景へ切り替えず、注意書きだけ出す
            Assert.Equal(LocalizationService.GetString("MapStatus.MapboxAuthFailed"), viewModel.Notice);
            Assert.Single(engine.Requests);

            // Act: 別の背景へ切り替えた後に、古い背景から遅れて届いた通知
            viewModel.SwitchTileSource(MapTileSourceType.OpenStreetMap);
            mapbox.AuthenticationFailed!();

            // Assert
            Assert.Equal(string.Empty, viewModel.Notice);
            Assert.Equal(MapAttribution.OpenStreetMapText, viewModel.AttributionText);
        }
        finally
        {
            viewModel.Release();
            if (Directory.Exists(cacheRoot))
            {
                Directory.Delete(cacheRoot, recursive: true);
            }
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
        var viewModel = Create(
            service,
            new SkiaMapSurface(),
            secretStore,
            new UiDispatcher(action => { queue.Enqueue(action); return true; }));

        try
        {
            viewModel.SwitchTileSource(MapTileSourceType.MapboxSatellite);
            var mapbox = Assert.Single(service.Requests);

            await Task.Run(() => mapbox.AuthenticationFailed!()).ConfigureAwait(true);
            Assert.Equal(string.Empty, viewModel.Notice);

            if (switchesBeforeApplied)
            {
                viewModel.SwitchTileSource(MapTileSourceType.OpenStreetMap);
            }

            while (queue.TryDequeue(out var action))
            {
                action();
            }

            Assert.Equal(
                expectsNotice ? LocalizationService.GetString("MapStatus.MapboxAuthFailed") : string.Empty,
                viewModel.Notice);
        }
        finally
        {
            viewModel.Release();
        }
    }

    private static MapBackgroundViewModel Create(
        IMapPaneService service,
        SkiaMapSurface? surface,
        ISecretStore? secretStore = null,
        IUiDispatcher? uiDispatcher = null,
        MapViewController? viewController = null)
        => new(
            service,
            new MapBackgroundRequestResolver(secretStore ?? new InMemorySecretStore()),
            viewController ?? new MapViewController(),
            uiDispatcher ?? new UiDispatcher(),
            () => surface);

    // 実際のエンジンで背景を作りつつ、ViewModel が渡した生成要求を控える
    private sealed class RecordingMapEngine : IMapEngine
    {
        private readonly SkiaMapEngine _inner = new();

        public List<MapBackgroundRequest> Requests { get; } = [];

        public IMapSurface CreateSurface() => _inner.CreateSurface();

        public IMapBackground CreateBackground(MapBackgroundRequest background, string tileCacheRootDirectory)
        {
            Requests.Add(background);
            return _inner.CreateBackground(background, tileCacheRootDirectory);
        }

        public IMapImageExporter CreateImageExporter(string tileCacheRootDirectory) => _inner.CreateImageExporter(tileCacheRootDirectory);

        public IMapView CreateView() => _inner.CreateView();
    }
}
