using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.Services.AreaNames;
using PhotoGeoExplorer.State;
using PhotoGeoExplorer.ViewModels;
using Xunit;

namespace PhotoGeoExplorer.Tests;

/// <summary>
/// MapPaneViewModel のテスト
/// </summary>
public class MapPaneViewModelTests
{
    [Fact]
    public void ConstructorThrowsWhenServiceIsNull()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new MapPaneViewModel(null!));
    }

    [Fact]
    public void ConstructorSetsTitle()
    {
        // Arrange & Act
        var viewModel = new MapPaneViewModel();

        // Assert
        Assert.Equal("Map", viewModel.Title);
    }

    [Fact]
    public void ConstructorThrowsWhenWorkspaceStateIsNull()
    {
        // Arrange
        var service = new MapPaneService();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new MapPaneViewModel(service, null!));
    }

    [Fact]
    public void InitialStateIsCorrect()
    {
        // Arrange & Act
        var viewModel = new MapPaneViewModel();

        // Assert
        Assert.False(viewModel.IsMapInitialized);
        Assert.Null(viewModel.Surface);
        Assert.Equal(AppSettings.DefaultMapTileSource, viewModel.Background.CurrentTileSource);
        Assert.Equal(14, viewModel.MapDefaultZoomLevel);
        Assert.False(viewModel.ImageSave.IsSaving);
        Assert.False(viewModel.ImageSave.CanSave);
        Assert.Equal(Microsoft.UI.Xaml.Visibility.Collapsed, viewModel.Status.Visibility);
    }

    [Theory]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, true, false, true)]
    public async Task CanSaveMapImageReflectsRequiredState(
        bool isMapInitialized,
        bool hasValidViewport,
        bool isTileLoading,
        bool expected)
    {
        // Arrange
        var viewModel = CreateViewModelWithoutDispatcher();
        if (isMapInitialized)
        {
            await viewModel.InitializeAsync().ConfigureAwait(true);
        }

        viewModel.ImageSave.UpdateState(hasValidViewport, isTileLoading);

        Assert.Equal(expected, viewModel.ImageSave.CanSave);
        viewModel.Cleanup();
    }

    [Fact]
    public async Task InitializeAsyncCompletesWithoutError()
    {
        // Arrange
        var viewModel = CreateViewModelWithoutDispatcher();

        // Act & Assert (テスト環境では UI スレッドがないため、初期化はスキップされる)
        await viewModel.InitializeAsync().ConfigureAwait(true);
        Assert.True(viewModel.IsMapInitialized);
    }

    [Fact]
    public void MapDefaultZoomLevelNormalizesInvalidValues()
    {
        // Arrange
        var viewModel = new MapPaneViewModel();

        // Act
        viewModel.MapDefaultZoomLevel = 15; // 無効な値（8, 10, 12, 14, 16, 18 のみ有効）

        // Assert
        Assert.Equal(14, viewModel.MapDefaultZoomLevel); // デフォルト値に戻る
    }

    [Fact]
    public void MapDefaultZoomLevelAcceptsValidValues()
    {
        // Arrange
        var viewModel = new MapPaneViewModel();

        // Act & Assert
        viewModel.MapDefaultZoomLevel = 8;
        Assert.Equal(8, viewModel.MapDefaultZoomLevel);

        viewModel.MapDefaultZoomLevel = 10;
        Assert.Equal(10, viewModel.MapDefaultZoomLevel);

        viewModel.MapDefaultZoomLevel = 12;
        Assert.Equal(12, viewModel.MapDefaultZoomLevel);

        viewModel.MapDefaultZoomLevel = 14;
        Assert.Equal(14, viewModel.MapDefaultZoomLevel);

        viewModel.MapDefaultZoomLevel = 16;
        Assert.Equal(16, viewModel.MapDefaultZoomLevel);

        viewModel.MapDefaultZoomLevel = 18;
        Assert.Equal(18, viewModel.MapDefaultZoomLevel);
    }

    [Fact]
    public async Task SaveMapImageAsyncStartsTheDialogFromTheDisplayedMap()
    {
        var map = CreateReadyMapImageViewModel();
        map.Surface.View = new MapViewState(true, 15000000, 4000000, WebMercator.ResolutionFromLogicalZoom(12), 640, 360);
        var marker = new MapMarker(
            35,
            139,
            new PhotoItem(@"C:\Photos\a.jpg", 0, DateTimeOffset.UnixEpoch, isFolder: false),
            new PhotoMetadata(null, null, null, 35, 139),
            PinImagePath: null);
        map.Surface.ShowMarker(marker, 12);
        map.ViewModel.UpdatePixelDensity(1.5);
        map.ViewModel.Background.SwitchTileSource(MapTileSourceType.EsriWorldImagery);

        await map.ViewModel.ImageSave.SaveAsync(
            async (export, _) =>
            {
                await export.PreviewTask.ConfigureAwait(true);
                return false;
            },
            (_, _) => throw new InvalidOperationException("The picker must not run.")).ConfigureAwait(true);

        var request = Assert.Single(Assert.Single(map.Service.Exporters).Rendered);
        Assert.Equal(MapTileSourceType.EsriWorldImagery, request.Background.SourceType);
        Assert.Equal((15000000d, 4000000d, 12d), (request.CenterX, request.CenterY, Math.Round(request.LogicalZoom, 6)));
        Assert.Equal((960, 540, 1.5), (request.PixelWidth, request.PixelHeight, request.PixelDensity));
        Assert.Same(marker, Assert.Single(request.Markers));
        map.ViewModel.Cleanup();
    }

    [Theory]
    [InlineData(false, null, MapTileSourceType.OpenStreetMap,
        new[] { 0, 1, 3, 8, 10 })]
    [InlineData(true, null, MapTileSourceType.GsiPale,
        new[] { 0, 1, 3, 4, 5, 6, 7, 8, 10 })]
    [InlineData(false, "test-token", MapTileSourceType.EsriWorldImagery,
        new[] { 0, 1, 2, 3, 8, 9, 10 })]
    [InlineData(true, "test-token", MapTileSourceType.MapboxSatellite,
        new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 })]
    [InlineData(false, "test-token", MapTileSourceType.MapboxSatelliteRoads,
        new[] { 0, 1, 2, 3, 8, 9, 10 })]
    internal async Task SaveMapImageAsyncOffersTheBackgroundsThatCanBeShown(
        bool japanMapSources, string? token, MapTileSourceType displayed, int[] expected)
    {
        var secrets = new InMemorySecretStore();
        if (token is not null)
        {
            secrets.Set(SecretKeys.MapboxAccessToken, token);
        }

        var map = CreateReadyMapImageViewModel(secretStore: secrets);
        map.ViewModel.IsJapanMapSourcesEnabled = () => japanMapSources;
        map.ViewModel.Background.SwitchTileSource(displayed);
        var types = expected.Select(value => (MapTileSourceType)value).ToArray();

        await map.ViewModel.ImageSave.SaveAsync(
            async (export, _) =>
            {
                Assert.Equal(types.Select(type => MapBackgroundCatalog.Get(type).DisplayName), export.BackgroundChoices);
                Assert.Equal(Array.IndexOf(types, displayed), export.BackgroundIndex);
                for (var i = 0; i < types.Length; i++)
                {
                    export.BackgroundIndex = i;
                    export.Retry();
                    await export.PreviewTask.ConfigureAwait(true);
                }

                return false;
            },
            (_, _) => throw new InvalidOperationException("The picker must not run.")).ConfigureAwait(true);

        var requests = Assert.Single(map.Service.Exporters).Rendered.Select(request => request.Background).ToArray();
        Assert.All(types, type => Assert.Contains(requests, request => request.SourceType == type));
        Assert.All(requests, request => Assert.Equal(
            request.SourceType is MapTileSourceType.MapboxSatellite or MapTileSourceType.MapboxSatelliteRoads ? token : null,
            request.MapboxAccessToken));
        Assert.Equal(displayed, map.ViewModel.Background.CurrentTileSource);
        map.ViewModel.Cleanup();
    }

    [Fact]
    public async Task SaveMapImageAsyncOffersTheFallbackWhenTheDisplayedBackgroundNeedsAMissingToken()
    {
        var map = CreateReadyMapImageViewModel();
        map.ViewModel.Background.SwitchTileSource(MapTileSourceType.MapboxSatellite);

        await map.ViewModel.ImageSave.SaveAsync(
            (export, _) =>
            {
                Assert.Equal(MapBackgroundCatalog.Default.DisplayName, export.BackgroundChoices[export.BackgroundIndex]);
                Assert.DoesNotContain(
                    MapBackgroundCatalog.Get(MapTileSourceType.MapboxSatellite).DisplayName, export.BackgroundChoices);
                return Task.FromResult(false);
            },
            (_, _) => throw new InvalidOperationException("The picker must not run.")).ConfigureAwait(true);

        map.ViewModel.Cleanup();
    }

    [Fact]
    public async Task CleanupCancelsTheSaveInProgress()
    {
        var map = CreateReadyMapImageViewModel();

        await map.ViewModel.ImageSave.SaveAsync(
            async (_, cancellationToken) =>
            {
                map.ViewModel.Cleanup();
                Assert.True(cancellationToken.IsCancellationRequested);
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(true);
                return true;
            },
            (_, _) => throw new InvalidOperationException("The picker must not run.")).ConfigureAwait(true);

        Assert.False(map.ViewModel.ImageSave.IsSaving);
        Assert.False(map.ViewModel.ImageSave.CanSave);
    }

    [Fact]
    public void CleanupDisposesResources()
    {
        // Arrange
        var viewModel = new MapPaneViewModel();

        // Act
        viewModel.Cleanup();

        // Assert
        Assert.Null(viewModel.Surface);
    }

    [Fact]
    public void FocusMarkerPhotoShowsTheResolutionThatArrivedAfterTheMarkerWasCreated()
    {
        var workspaceState = new WorkspaceState();
        var viewModel = new MapPaneViewModel(new MapPaneService(), workspaceState);
        var photo = new PhotoItem(@"C:\Photos\a.jpg", 1, DateTimeOffset.UnixEpoch, isFolder: false);
        var other = new PhotoListItem(new PhotoItem(@"C:\Photos\b.jpg", 1, DateTimeOffset.UnixEpoch, isFolder: false, pixelWidth: 10, pixelHeight: 20), thumbnail: null);
        var listItem = new PhotoListItem(photo, thumbnail: null, thumbnailKey: "key");
        workspaceState.SelectedPhotos = [other, listItem];
        var marker = new MapMarker(35.5, 139.25, photo, new PhotoMetadata(null, null, null, 35.5, 139.25), PinImagePath: null);
        Assert.Null(viewModel.FocusMarkerPhoto(marker).Resolution);

        Assert.True(listItem.UpdateThumbnail(null, "key", listItem.Generation, 1600, 1200));

        string? focused = null;
        workspaceState.PhotoFocusRequested += (_, args) =>
        {
            focused = args.FilePath;
            workspaceState.SelectedPhotos = [];
        };

        var content = viewModel.FocusMarkerPhoto(marker);
        Assert.Equal("a.jpg", content.FileName);
        Assert.Equal("1600 x 1200", content.Resolution);
        Assert.Equal(photo.FilePath, focused);
    }

    [Fact]
    public void FocusMarkerPhotoHidesTheResolutionOfAPhotoThatIsNoLongerSelected()
    {
        var viewModel = new MapPaneViewModel(new MapPaneService(), new WorkspaceState());
        var photo = new PhotoItem(@"C:\Photos\a.jpg", 1, DateTimeOffset.UnixEpoch, isFolder: false);
        var marker = new MapMarker(35.5, 139.25, photo, new PhotoMetadata(null, null, null, 35.5, 139.25), PinImagePath: null);

        Assert.Null(viewModel.FocusMarkerPhoto(marker).Resolution);
    }

    [Fact]
    public void RequestPhotoFocusPublishesWorkspaceEvent()
    {
        // Arrange
        var workspaceState = new WorkspaceState();
        var viewModel = new MapPaneViewModel(new MapPaneService(), workspaceState);
        string? requestedPath = null;
        workspaceState.PhotoFocusRequested += (_, args) => requestedPath = args.FilePath;

        // Act
        viewModel.RequestPhotoFocus(@"C:\Photos\focus.jpg");

        // Assert
        Assert.Equal(@"C:\Photos\focus.jpg", requestedPath);
    }

    [Fact]
    public void RequestPhotoSelectionPublishesWorkspaceEvent()
    {
        // Arrange
        var workspaceState = new WorkspaceState();
        var viewModel = new MapPaneViewModel(new MapPaneService(), workspaceState);
        IReadOnlyList<string>? requestedPaths = null;
        workspaceState.PhotoSelectionRequested += (_, args) => requestedPaths = args.FilePaths;
        var selection = new List<string> { @"C:\Photos\a.jpg", @"C:\Photos\b.jpg" };

        // Act
        viewModel.RequestPhotoSelection(selection);

        // Assert
        Assert.NotNull(requestedPaths);
        Assert.Equal(2, requestedPaths!.Count);
    }

    [Fact]
    public void RequestNotificationPublishesWorkspaceEvent()
    {
        // Arrange
        var workspaceState = new WorkspaceState();
        var viewModel = new MapPaneViewModel(new MapPaneService(), workspaceState);
        string? requestedMessage = null;
        InfoBarSeverity? requestedSeverity = null;
        workspaceState.NotificationRequested += (_, args) =>
        {
            requestedMessage = args.Message;
            requestedSeverity = args.Severity;
        };

        // Act
        viewModel.RequestNotification("error", InfoBarSeverity.Error);

        // Assert
        Assert.Equal("error", requestedMessage);
        Assert.Equal(InfoBarSeverity.Error, requestedSeverity);
    }

    [Fact]
    public async Task WorkspaceSelectedPhotosChangeTriggersMarkerUpdate()
    {
        // Arrange
        var workspaceState = new WorkspaceState();
        var service = new WorkspaceSelectionMapPaneService();
        var viewModel = new MapPaneViewModel(service, workspaceState);
#pragma warning disable CA2000 // ownership is transferred to viewModel and disposed via viewModel.Cleanup.
        SetMapInitializedForTest(viewModel);
#pragma warning restore CA2000 // ownership is transferred to viewModel and disposed via viewModel.Cleanup.

        var photo = new PhotoListItem(
            new PhotoItem(@"C:\Photos\selected.jpg", 1, DateTimeOffset.UtcNow, isFolder: false),
            thumbnail: null);

        try
        {
            // Act
            workspaceState.SelectedPhotos = new[] { photo };

            await TestTasks.AssertCompletesWithinAsync(service.LoadCalled, TestTasks.HangTimeout).ConfigureAwait(true);

            // Assert
            Assert.Equal(1, service.LoadPhotoMetadataCallCount);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Fact]
    public async Task UpdateMarkersFromSelectionAsyncDoesNotThrowWhenCleanupHappensDuringLoad()
    {
        // Arrange
        var service = new CleanupDuringLoadMapPaneService();
        var viewModel = new MapPaneViewModel(service);
#pragma warning disable CA2000 // ownership is transferred to viewModel and disposed via viewModel.Cleanup.
        SetMapInitializedForTest(viewModel);
#pragma warning restore CA2000 // ownership is transferred to viewModel and disposed via viewModel.Cleanup.

        var photo = new PhotoListItem(
            new PhotoItem(@"C:\Photos\selected.jpg", 1, DateTimeOffset.UtcNow, isFolder: false),
            thumbnail: null);

        // Act
        var updateTask = viewModel.Selection.ApplyAsync(new[] { photo });

        await TestTasks.AssertCompletesWithinAsync(service.LoadStarted, TestTasks.HangTimeout).ConfigureAwait(true);

        // await 中に Cleanup() を発生させ、_map/_surface を破棄・null 化する
        viewModel.Cleanup();
        service.CompleteLoad(new PhotoMetadata(DateTimeOffset.UtcNow, null, null, 35.681236, 139.767125));

        // Assert: 破棄済みの map/surface へアクセスせず例外なく完了すること
        await TestTasks.AssertCompletesWithinAsync(updateTask, TestTasks.HangTimeout).ConfigureAwait(true);
        await updateTask.ConfigureAwait(true);
    }

    [Fact]
    public async Task UpdateMarkersFromSelectionAsyncDoesNotUpdateDisposedLayerWhenCleanupHappensAfterLoadCompletes()
    {
        // Arrange
        MapPaneViewModel? viewModel = null;
        var service = new CleanupAfterLoadMapPaneService(() => viewModel!.Cleanup());
        viewModel = new MapPaneViewModel(service);
#pragma warning disable CA2000 // ownership is transferred to viewModel and disposed via viewModel.Cleanup.
        var surface = SetMapInitializedForTest(viewModel);
#pragma warning restore CA2000 // ownership is transferred to viewModel and disposed via viewModel.Cleanup.

        var photo = new PhotoListItem(
            new PhotoItem(@"C:\Photos\selected.jpg", 1, DateTimeOffset.UtcNow, isFolder: false),
            thumbnail: null);

        // Act: LoadPhotoMetadataAsync が結果を返す直前(Presenter 呼び出し前)に Cleanup() が走る
        await viewModel.Selection.ApplyAsync(new[] { photo }).ConfigureAwait(true);

        // Assert: 破棄済みの表示面へマーカーが書き込まれていない(no-op)こと
        Assert.Empty(surface.Markers);
        Assert.Null(viewModel.Surface);
    }

    [Theory]
    [InlineData("ja-JP")]
    [InlineData("en-US")]
    public void MapboxTokenMissingNoticeNamesTheBackgroundThatIsActuallyShown(string locale)
    {
        var path = Path.Combine(RepositoryPaths.FindRoot(), "PhotoGeoExplorer", "Strings", locale, "Resources.resw");
        var text = System.Xml.Linq.XDocument.Load(path).Root!
            .Elements("data")
            .Single(element => (string?)element.Attribute("name") == "MapStatus.MapboxTokenMissing")
            .Element("value")!.Value;

        Assert.Contains("{0}", text, StringComparison.Ordinal);
        Assert.DoesNotContain("OpenStreetMap", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(MapTileSourceType.GsiPhoto, null, 89)]
    [InlineData(MapTileSourceType.GsiPale, null, 38)]
    [InlineData(MapTileSourceType.MapboxSatellite, "pk.stored-token", 35)]
    // トークンがない Mapbox は代わりの背景を表示するため、その帰属表示の高さを避ける
    [InlineData(MapTileSourceType.MapboxSatellite, null, 21)]
    internal void SwitchTileSourceKeepsTheStatusPanelAboveTheDisplayedAttribution(
        MapTileSourceType sourceType, string? storedToken, double expectedBottom)
    {
        var secretStore = new InMemorySecretStore();
        if (storedToken is not null)
        {
            secretStore.Set(SecretKeys.MapboxAccessToken, storedToken);
        }

        var viewModel = CreateViewModelWithSecretStore(secretStore);
#pragma warning disable CA2000 // ownership is transferred to viewModel and disposed via viewModel.Cleanup.
        SetMapInitializedForTest(viewModel);
#pragma warning restore CA2000 // ownership is transferred to viewModel and disposed via viewModel.Cleanup.

        try
        {
            viewModel.Background.SwitchTileSource(sourceType);

            Assert.Equal(expectedBottom, viewModel.Status.PanelMargin.Bottom);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Theory]
    [InlineData(1, 0, "35.681236, 139.767125")]
    [InlineData(2, 0, "")]
    [InlineData(1, 1, "")]
    [InlineData(0, 1, "")]
    [InlineData(0, 0, "")]
    public async Task UpdateMarkersFromSelectionAsyncShowsLocationInfoOnlyForSingleSelection(
        int photoCount,
        int folderCount,
        string expectedCoordinates)
    {
        // Arrange: 直前に 1 枚選択して、撮影位置情報が出ている状態にする
        var viewModel = new MapPaneViewModel(new WorkspaceSelectionMapPaneService());
#pragma warning disable CA2000 // ownership is transferred to viewModel and disposed via viewModel.Cleanup.
        SetMapInitializedForTest(viewModel);
#pragma warning restore CA2000 // ownership is transferred to viewModel and disposed via viewModel.Cleanup.
        var selection = Enumerable.Range(0, photoCount)
            .Select(index => CreateListItem($@"C:\Photos\photo{index}.jpg", isFolder: false))
            .Concat(Enumerable.Range(0, folderCount)
                .Select(index => CreateListItem($@"C:\Photos\folder{index}", isFolder: true)))
            .ToArray();

        try
        {
            await viewModel.Selection.ApplyAsync(new[] { CreateListItem(@"C:\Photos\previous.jpg", isFolder: false) }).ConfigureAwait(true);
            Assert.Equal("35.681236, 139.767125", viewModel.LocationInfo.CoordinatesText);

            // Act
            await viewModel.Selection.ApplyAsync(selection).ConfigureAwait(true);

            // Assert
            Assert.Equal(expectedCoordinates, viewModel.LocationInfo.CoordinatesText);
        }
        finally
        {
            viewModel.Cleanup();
        }

        Assert.Equal(string.Empty, viewModel.LocationInfo.CoordinatesText);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheMapFollowsTheShotDirectionSetting(bool initiallyShown)
    {
        var service = new MapImageMapPaneService();
        var viewModel = new MapPaneViewModel(service, new WorkspaceState(), new RecordingMapImageService());
        viewModel.LocationInfo.DisplaySettings.ShowShotDirection = initiallyShown;

        try
        {
            viewModel.CompleteMapInitialization();
            Assert.Equal(initiallyShown, service.Surface.ShowsViewCones);

            viewModel.LocationInfo.DisplaySettings.ShowShotDirection = !initiallyShown;

            Assert.Equal(!initiallyShown, service.Surface.ShowsViewCones);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Fact]
    public void TheAreaBoundarySettingShowsTheBoundariesAndReservesRoomForTheirCredits()
    {
        var service = new MapImageMapPaneService();
        service.Surface.View = new MapViewState(true, 0, 0, WebMercator.ResolutionFromLogicalZoom(15), 800, 600);
        var viewModel = new MapPaneViewModel(
            service, new WorkspaceState(), new RecordingMapImageService(), areaBoundaryProvider: new FakeAreaBoundaryProvider());

        try
        {
            viewModel.CompleteMapInitialization();
            Assert.Null(service.Surface.AreaBoundaries);
            var margin = viewModel.Status.PanelMargin.Bottom;

            viewModel.LocationInfo.DisplaySettings.ShowAreaBoundaries = true;
            Assert.NotNull(service.Surface.AreaBoundaries);
            Assert.True(viewModel.Status.PanelMargin.Bottom > margin);

            viewModel.LocationInfo.DisplaySettings.ShowAreaBoundaries = false;
            Assert.Null(service.Surface.AreaBoundaries);
            Assert.Equal(margin, viewModel.Status.PanelMargin.Bottom);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Fact]
    public async Task TheSavedImageHighlightsTheAreaOfThePhotoSelectedWhenTheDialogOpened()
    {
        const double firstLatitude = 43;
        var pendingArea = new TaskCompletionSource<string>();
        var service = new MapImageMapPaneService
        {
            Latitudes = new Dictionary<string, double?> { ["first.jpg"] = firstLatitude, ["second.jpg"] = 35 }
        };
        service.Surface.View = new MapViewState(true, 0, 0, WebMercator.ResolutionFromLogicalZoom(15), 800, 600);
        var imageService = new RecordingMapImageService();
        var viewModel = new MapPaneViewModel(
            service,
            new WorkspaceState(),
            imageService,
            areaNameResolver: new KeyCodeResolver(latitude => latitude == firstLatitude ? pendingArea.Task : Task.FromResult("second")),
            areaBoundaryProvider: new FakeAreaBoundaryProvider());

        try
        {
            viewModel.CompleteMapInitialization();
            viewModel.ImageSave.UpdateState(hasValidViewport: true, isTileLoading: false);
            viewModel.LocationInfo.DisplaySettings.ShowAreaBoundaries = true;
            var firstSelection = viewModel.Selection.ApplyAsync([CreateListItem("first.jpg", isFolder: false)]);
            Assert.True(viewModel.ImageSave.CanSave);

            await viewModel.ImageSave.SaveAsync(
                async (export, _) =>
                {
                    // 判定が終わる前にダイアログを開き、開いている間に選択が変わる
                    var preview = MapImageExportPreview.ShowAsync(export);
                    await viewModel.Selection.ApplyAsync([CreateListItem("second.jpg", isFolder: false)]).ConfigureAwait(true);
                    Assert.False(preview.IsCompleted);
                    pendingArea.SetResult("first");
                    await preview.ConfigureAwait(true);
                    return true;
                },
                (_, _) => Task.FromResult<string?>(@"C:\Exports\map.png")).ConfigureAwait(true);
            await firstSelection.ConfigureAwait(true);

            // 保存するのはプレビューの画像そのもので、描画は 1 回だけ
            var rendered = Assert.Single(Assert.Single(service.Exporters).Rendered);
            Assert.Equal("first", rendered.AreaBoundaries!.HighlightedKeyCode);
            Assert.Equal(@"C:\Exports\map.png", imageService.SavedFilePath);
            Assert.Equal("second", service.Surface.AreaBoundaries!.HighlightedKeyCode);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    private static PhotoListItem CreateListItem(string path, bool isFolder)
        => new(new PhotoItem(path, isFolder ? 0 : 1, DateTimeOffset.UtcNow, isFolder), thumbnail: null);

    private static MapPaneViewModel CreateViewModelWithSecretStore(ISecretStore secretStore)
        => new(new MapPaneService(), new WorkspaceState(), new MapImageService(), secretStore);

    private static SkiaMapSurface SetMapInitializedForTest(MapPaneViewModel viewModel)
    {
        var surfaceField = typeof(MapPaneViewModel).GetField("_surface", BindingFlags.Instance | BindingFlags.NonPublic);
        var isMapInitializedField = typeof(MapPaneViewModel).GetField("_isMapInitialized", BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.NotNull(surfaceField);
        Assert.NotNull(isMapInitializedField);

#pragma warning disable CA2000 // ownership is transferred to viewModel and disposed via viewModel.Cleanup.
        var surface = new SkiaMapSurface();
#pragma warning restore CA2000 // ownership is transferred to viewModel and disposed via viewModel.Cleanup.

        surfaceField!.SetValue(viewModel, surface);
        isMapInitializedField!.SetValue(viewModel, true);
        return surface;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompleteMapInitializationShowsSelectPhotoStatusForSelectionPublishedBeforeTheMap(bool selectsFolder)
    {
        // Arrange: 起動時のフォルダー復元のように、地図が作られる前に選択が確定している
        var workspaceState = new WorkspaceState();
        var service = new MapImageMapPaneService();
        var viewModel = new MapPaneViewModel(
            service, workspaceState, new RecordingMapImageService(), new InMemorySecretStore());
        workspaceState.SelectedPhotos = selectsFolder
            ? [new PhotoListItem(new PhotoItem(@"C:\Photos\folder", 0, DateTimeOffset.UtcNow, isFolder: true), thumbnail: null)]
            : [];

        try
        {
            // Act
            viewModel.CompleteMapInitialization();

            // Assert
            Assert.True(viewModel.IsMapInitialized);
            Assert.Equal(Microsoft.UI.Xaml.Visibility.Visible, viewModel.Status.Visibility);
            Assert.Equal(LocalizationService.GetString("MapStatus.SelectPhotoTitle"), viewModel.Status.Title);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    [Theory]
    [InlineData(nameof(WorkspaceState.CurrentFolderPath), 0)]
    [InlineData(nameof(WorkspaceState.SelectedPhotos), 1)]
    public void MarkersAreUpdatedOnlyWhenTheSelectionChanges(string changedProperty, int expectedUpdates)
    {
        // Arrange
        var workspaceState = new WorkspaceState();
        var service = new MapImageMapPaneService();
        var viewModel = new MapPaneViewModel(
            service, workspaceState, new RecordingMapImageService(), new InMemorySecretStore());

        try
        {
            viewModel.CompleteMapInitialization();
            var before = service.Surface.ClearMarkersCount;

            // Act
            if (changedProperty == nameof(WorkspaceState.CurrentFolderPath))
            {
                workspaceState.CurrentFolderPath = @"C:\Photos";
            }
            else
            {
                workspaceState.SelectedPhotos = [];
            }

            // Assert: 選択が空のときの更新は、マーカーの消去として現れる
            Assert.Equal(expectedUpdates, service.Surface.ClearMarkersCount - before);
        }
        finally
        {
            viewModel.Cleanup();
        }
    }

    private sealed record ReadyMapImage(
        MapPaneViewModel ViewModel,
        MapImageMapPaneService Service,
        FakeMapSurface Surface);

    private static ReadyMapImage CreateReadyMapImageViewModel(InMemorySecretStore? secretStore = null)
    {
        var service = new MapImageMapPaneService();
        var viewModel = new MapPaneViewModel(
            service, new WorkspaceState(), new RecordingMapImageService(), secretStore ?? new InMemorySecretStore());
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(MapPaneViewModel).GetMethod("InitializeMapCore", flags)!.Invoke(viewModel, null);
        typeof(MapPaneViewModel).GetField("_isMapInitialized", flags)!.SetValue(viewModel, true);
        service.Surface.View = new MapViewState(true, 0, 0, WebMercator.ResolutionFromLogicalZoom(10), 400, 300);
        viewModel.ImageSave.UpdateState(hasValidViewport: true, isTileLoading: false);
        return new ReadyMapImage(viewModel, service, service.Surface);
    }

    private static MapPaneViewModel CreateViewModelWithoutDispatcher()
        => new(new MapPaneService(), new WorkspaceState(), new MapImageService());

    private sealed class MapImageMapPaneService : IMapPaneService
    {
        public FakeMapSurface Surface { get; } = new();

        public List<FakeMapImageExporter> Exporters { get; } = [];

        /// <summary>写真のパスごとの緯度。位置情報がない写真は null</summary>
        public Dictionary<string, double?> Latitudes { get; init; } = new Dictionary<string, double?>();

        public (IMapBackground Background, IMapSurface Surface) InitializeMap(MapBackgroundRequest background)
            => (CreateBackground(background), Surface);

        public IMapImageExporter CreateImageExporter()
        {
            var exporter = new FakeMapImageExporter();
            Exporters.Add(exporter);
            return exporter;
        }

        public IMapBackground CreateBackground(MapBackgroundRequest background)
            => new FakeSkiaBackground { SourceType = background.SourceType };

        public Task<IReadOnlyList<(PhotoListItem Item, PhotoMetadata? Metadata)>> LoadPhotoMetadataAsync(
            IReadOnlyList<PhotoListItem> items,
            CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<(PhotoListItem Item, PhotoMetadata? Metadata)>>(
                items.Select(item => (item, (PhotoMetadata?)new PhotoMetadata(
                    DateTimeOffset.UtcNow, null, null, Latitudes[item.FilePath], longitude: 140))).ToArray());

        public string GetTileCacheRootDirectory() => Path.GetTempPath();

        public string GetPinImagePath(PhotoMetadata metadata) => "pin.png";

        public bool FileExistsAtPath(string path) => false;
    }

    private sealed class KeyCodeResolver(Func<double, Task<string>> resolve) : IAreaNameResolver
    {
        public event EventHandler? ResultsInvalidated
        {
            add { }
            remove { }
        }

        public async Task<AreaName?> ResolveAsync(double latitude, double longitude, CancellationToken cancellationToken)
            => new(await resolve(latitude).WaitAsync(cancellationToken).ConfigureAwait(false), "北海道", "札幌市", "町", false, 2020, IsWater: false);
    }

    private sealed class CleanupDuringLoadMapPaneService : IMapPaneService
    {
        private readonly TaskCompletionSource _loadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<PhotoMetadata?> _loadCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task LoadStarted => _loadStarted.Task;

        public void CompleteLoad(PhotoMetadata? metadata) => _loadCompletion.TrySetResult(metadata);

        public (IMapBackground Background, IMapSurface Surface) InitializeMap(MapBackgroundRequest background)
        {
            throw new NotSupportedException();
        }

        public IMapImageExporter CreateImageExporter() => throw new NotSupportedException();

        public IMapBackground CreateBackground(MapBackgroundRequest background)
        {
            throw new NotSupportedException();
        }

        public async Task<IReadOnlyList<(PhotoListItem Item, PhotoMetadata? Metadata)>> LoadPhotoMetadataAsync(
            IReadOnlyList<PhotoListItem> items,
            CancellationToken cancellationToken)
        {
            _loadStarted.TrySetResult();
            var metadata = await _loadCompletion.Task.ConfigureAwait(false);
            return items.Select(item => (item, metadata)).ToArray();
        }

        public string GetTileCacheRootDirectory()
            => Path.GetTempPath();

        public string GetPinImagePath(PhotoMetadata metadata)
            => Path.Combine(Path.GetTempPath(), "red_pin.png");

        public bool FileExistsAtPath(string path)
            => false;
    }

    private sealed class CleanupAfterLoadMapPaneService : IMapPaneService
    {
        private readonly Action _onLoadCompleting;

        public CleanupAfterLoadMapPaneService(Action onLoadCompleting)
        {
            _onLoadCompleting = onLoadCompleting;
        }

        public (IMapBackground Background, IMapSurface Surface) InitializeMap(MapBackgroundRequest background)
        {
            throw new NotSupportedException();
        }

        public IMapImageExporter CreateImageExporter() => throw new NotSupportedException();

        public IMapBackground CreateBackground(MapBackgroundRequest background)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyList<(PhotoListItem Item, PhotoMetadata? Metadata)>> LoadPhotoMetadataAsync(
            IReadOnlyList<PhotoListItem> items,
            CancellationToken cancellationToken)
        {
            var metadata = new PhotoMetadata(DateTimeOffset.UtcNow, null, null, latitude: 35.681236, longitude: 139.767125);

            // LoadPhotoMetadataAsync が結果を返す直前(= ApplyAsync の
            // 続きの処理が実行される直前)に Cleanup() を発生させる
            _onLoadCompleting();

            var metadataItems = items
                .Select(item => (item, (PhotoMetadata?)metadata))
                .ToArray();
            return Task.FromResult<IReadOnlyList<(PhotoListItem Item, PhotoMetadata? Metadata)>>(metadataItems);
        }

        public string GetTileCacheRootDirectory()
            => Path.GetTempPath();

        public string GetPinImagePath(PhotoMetadata metadata)
            => Path.Combine(Path.GetTempPath(), "red_pin.png");

        public bool FileExistsAtPath(string path)
            => false;
    }
}
