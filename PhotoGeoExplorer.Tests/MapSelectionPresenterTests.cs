using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.AreaNames;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.ViewModels;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapSelectionPresenterTests
{
    [Fact]
    public async Task ApplyAsyncThrowsWhenSelectedItemsIsNull()
    {
        // Arrange
        var map = new SelectedMap(new WorkspaceSelectionMapPaneService());

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentNullException>(
            async () => await map.Selection.ApplyAsync(null!).ConfigureAwait(true)).ConfigureAwait(true);
    }

    [Fact]
    public async Task ApplyAsyncRaisesStatusChangesOnCallerContextAfterCancelingPreviousUpdate()
    {
        // Arrange: 直前の更新が読み込み中で、キャンセル時に登録済みコールバックが走る状態にする
        var service = new PendingLoadMapPaneService();
        var map = new SelectedMap(service);

        var photo = new PhotoListItem(
            new PhotoItem(@"C:\Photos\selected.jpg", 1, DateTimeOffset.UtcNow, isFolder: false),
            thumbnail: null);
        var folder = new PhotoListItem(
            new PhotoItem(@"C:\Photos\folder", 0, DateTimeOffset.UtcNow, isFolder: true),
            thumbnail: null);

        var statusThreadIds = new List<int>();
        map.Status.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MapStatusViewModel.Visibility))
            {
                lock (statusThreadIds)
                {
                    statusThreadIds.Add(Environment.CurrentManagedThreadId);
                }
            }
        };

        using var context = new SingleThreadSynchronizationContext();

        try
        {
            // Act
            var run = context.RunAsync(async () =>
            {
                var first = map.Selection.ApplyAsync(new[] { photo });
                await service.LoadStarted.ConfigureAwait(true);
                await map.Selection.ApplyAsync(new[] { folder }).ConfigureAwait(true);
                await first.ConfigureAwait(true);
            });

            await TestTasks.AssertCompletesWithinAsync(run, TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            await run.ConfigureAwait(true);

            // Assert: UI スレッド相当のスレッド以外で PropertyChanged が発火していないこと
            lock (statusThreadIds)
            {
                Assert.NotEmpty(statusThreadIds);
                Assert.All(statusThreadIds, id => Assert.Equal(context.ThreadId, id));
            }
        }
        finally
        {
            map.Release();
        }
    }

    [Theory]
    [InlineData(1, "35.681236, 139.767125")]
    [InlineData(2, "")]
    public async Task ApplyAsyncClearsPreviousLocationInfoBeforeMetadataLoadCompletes(
        int photoCount,
        string expectedCoordinatesAfterLoad)
    {
        // Arrange: 写真 A の撮影位置情報が出ている状態にする
        var service = new ControlledLoadMapPaneService();
        var map = new SelectedMap(service);
        var selection = Enumerable.Range(0, photoCount)
            .Select(index => CreateListItem($@"C:\Photos\next{index}.jpg", isFolder: false))
            .ToArray();

        try
        {
            var first = map.Selection.ApplyAsync(new[] { CreateListItem(@"C:\Photos\a.jpg", isFolder: false) });
            service.CompleteLoad(0, latitude: 43.468212, longitude: 142.482015);
            await first.ConfigureAwait(true);
            Assert.Equal("43.468212, 142.482015", map.LocationInfo.CoordinatesText);

            // Act: 次の選択のメタデータ読み込みを保留する
            var second = map.Selection.ApplyAsync(selection);
            await service.WaitForLoadAsync(1).ConfigureAwait(true);

            // Assert: 読み込みの完了を待たずに、写真 A の座標が消えている
            Assert.Equal(string.Empty, map.LocationInfo.CoordinatesText);
            Assert.Equal(Microsoft.UI.Xaml.Visibility.Collapsed, map.LocationInfo.CoordinatesVisibility);

            service.CompleteLoad(1, latitude: 35.681236, longitude: 139.767125);
            await second.ConfigureAwait(true);
            Assert.Equal(expectedCoordinatesAfterLoad, map.LocationInfo.CoordinatesText);
        }
        finally
        {
            map.Release();
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task ApplyAsyncDoesNotStartAreaDataAcquisitionForASelectionThatChangedWhileResolving(int nextSelectionCount)
    {
        // Arrange: 住所の解決を保留したまま、選択を解除（0 件）・複数選択（2 件）へ変える
        var service = new ControlledLoadMapPaneService();
        var resolver = new PendingAreaNameResolver();
        var detector = new RecordingNeedDetector();
        var acquisition = new AreaDataAcquisitionViewModel(detector, new UnusedDownloader(), (_, _) => Task.FromResult(AreaDataConsent.Decline), (_, _) => { }, null);
        var map = new SelectedMap(service, resolver, acquisition);

        try
        {
            var first = map.Selection.ApplyAsync(new[] { CreateListItem(@"C:\Photos\a.jpg", isFolder: false) });
            service.CompleteLoad(0, latitude: 35.0, longitude: 133.0);
            await resolver.Started.Task.ConfigureAwait(true);

            // Act
            var next = Enumerable.Range(0, nextSelectionCount)
                .Select(index => CreateListItem($@"C:\Photos\next{index}.jpg", isFolder: false))
                .ToArray();
            var second = map.Selection.ApplyAsync(next);
            if (nextSelectionCount > 0)
            {
                await service.WaitForLoadAsync(1).ConfigureAwait(true);
                service.CompleteLoad(1, latitude: 35.0, longitude: 133.0);
            }

            await second.ConfigureAwait(true);
            await first.ConfigureAwait(true);
            await Task.Delay(100).ConfigureAwait(true);

            // Assert: 古い選択のために、地域データの要否の確認（通信・確認ダイアログの入口）を始めていない
            Assert.Equal(0, detector.CallCount);
        }
        finally
        {
            map.Release();
        }
    }

    [Fact]
    public async Task ApplyAsyncStartsAreaDataAcquisitionForTheCurrentSingleSelection()
    {
        var service = new ControlledLoadMapPaneService();
        var resolver = new PendingAreaNameResolver();
        var detector = new RecordingNeedDetector();
        var acquisition = new AreaDataAcquisitionViewModel(detector, new UnusedDownloader(), (_, _) => Task.FromResult(AreaDataConsent.Decline), (_, _) => { }, null);
        var map = new SelectedMap(service, resolver, acquisition);

        try
        {
            var update = map.Selection.ApplyAsync(new[] { CreateListItem(@"C:\Photos\a.jpg", isFolder: false) });
            service.CompleteLoad(0, latitude: 35.0, longitude: 133.0);
            await resolver.Started.Task.ConfigureAwait(true);
            resolver.Complete();
            await update.ConfigureAwait(true);
            await detector.Called.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            Assert.Equal(1, detector.CallCount);
        }
        finally
        {
            map.Release();
        }
    }

    [Fact]
    public async Task ApplyAsyncIgnoresALoadThatFinishesAfterTheNextSelection()
    {
        // 取り消しても止まらない読み込みが、次の選択を反映した後に終わる
        var service = new ControlledLoadMapPaneService();
        var map = new SelectedMap(service);
        var surface = map.Surface;

        try
        {
            var first = map.Selection.ApplyAsync([CreateListItem(@"C:\Photos\a.jpg", isFolder: false)]);
            var second = map.Selection.ApplyAsync([CreateListItem(@"C:\Photos\b.jpg", isFolder: false)]);
            await service.WaitForLoadAsync(1).ConfigureAwait(true);
            service.CompleteLoad(1, latitude: 35.681236, longitude: 139.767125);
            await second.ConfigureAwait(true);

            service.CompleteLoad(0, latitude: 43.468212, longitude: 142.482015);
            await first.ConfigureAwait(true);

            Assert.Equal(@"C:\Photos\b.jpg", Assert.Single(surface.Markers).Item.FilePath);
            Assert.Equal("35.681236, 139.767125", map.LocationInfo.CoordinatesText);
        }
        finally
        {
            map.Release();
        }
    }

    [Theory]
    [InlineData(1, null, true)]
    [InlineData(2, null, false)]
    // 位置がある写真が 1 枚だけでも、複数を選んでいれば扇形は出さない
    [InlineData(2, @"C:\Photos\photo1.jpg", false)]
    public async Task OnlyASinglePhotoSelectionShowsTheViewCone(int photoCount, string? pathWithoutLocation, bool expected)
    {
        var map = new SelectedMap(new WorkspaceSelectionMapPaneService { PathWithoutLocation = pathWithoutLocation });
        var surface = map.Surface;
        var selection = Enumerable.Range(0, photoCount)
            .Select(index => CreateListItem($@"C:\Photos\photo{index}.jpg", isFolder: false))
            .ToArray();

        try
        {
            await map.Selection.ApplyAsync(selection).ConfigureAwait(true);

            Assert.NotEmpty(surface.Markers);
            Assert.All(surface.Markers, marker => Assert.Equal(expected, marker.ShowsViewCone));
        }
        finally
        {
            map.Release();
        }
    }

    [Theory]
    [InlineData(1, null, true)]
    [InlineData(2, null, false)]
    [InlineData(2, @"C:\Photos\photo1.jpg", false)]
    [InlineData(1, @"C:\Photos\photo0.jpg", false)]
    public async Task TheShotDirectionCanBeTurnedUpOnlyForASinglePhotoOnTheMap(int photoCount, string? pathWithoutLocation, bool expected)
    {
        var direction = new ShotDirection(30, ShotDirectionReference.TrueNorth, 60);
        var map = new SelectedMap(new WorkspaceSelectionMapPaneService { PathWithoutLocation = pathWithoutLocation, ShotDirection = direction });
        var surface = map.Surface;
        surface.SetSize(800, 600);
        var selection = Enumerable.Range(0, photoCount)
            .Select(index => CreateListItem($@"C:\Photos\photo{index}.jpg", isFolder: false))
            .ToArray();

        try
        {
            await map.Selection.ApplyAsync(selection).ConfigureAwait(true);
            Assert.Equal(expected ? direction : null, map.ShotDirection.Direction);

            // 選んだだけでは、地図は回らない
            Assert.Equal(0, surface.TargetBearing);
            map.ShotDirection.ToggleCommand.Execute(null);
            Assert.Equal(expected ? 30 : 0, surface.TargetBearing);

            await map.Selection.ApplyAsync([]).ConfigureAwait(true);
            Assert.Null(map.ShotDirection.Direction);
        }
        finally
        {
            map.Release();
        }
    }

    [Theory]
    [InlineData(1, 200)]
    [InlineData(2, 0)]
    public async Task ThePreviousShotDirectionCannotBeUsedWhileTheNextSelectionLoads(int nextPhotoCount, double expectedBearing)
    {
        var service = new ControlledLoadMapPaneService();
        var map = new SelectedMap(service);
        var surface = map.Surface;
        surface.SetSize(800, 600);
        var next = Enumerable.Range(0, nextPhotoCount)
            .Select(index => CreateListItem($@"C:\Photos\next{index}.jpg", isFolder: false))
            .ToArray();

        try
        {
            var first = map.Selection.ApplyAsync([CreateListItem(@"C:\Photos\a.jpg", isFolder: false)]);
            service.CompleteLoad(0, 35.0, 139.0, new ShotDirection(30, ShotDirectionReference.TrueNorth, 60));
            await first.ConfigureAwait(true);
            Assert.Equal(Microsoft.UI.Xaml.Visibility.Visible, map.ShotDirection.Visibility);

            // 次の選択のメタデータ読み込みを保留する
            var second = map.Selection.ApplyAsync(next);
            await service.WaitForLoadAsync(1).ConfigureAwait(true);

            Assert.Equal(Microsoft.UI.Xaml.Visibility.Collapsed, map.ShotDirection.Visibility);
            map.ShotDirection.ToggleCommand.Execute(null);
            Assert.Equal(0, surface.TargetBearing);

            service.CompleteLoad(1, 35.0, 139.0, new ShotDirection(200, ShotDirectionReference.TrueNorth, 60));
            await second.ConfigureAwait(true);
            map.ShotDirection.ToggleCommand.Execute(null);
            Assert.Equal(expectedBearing, surface.TargetBearing);
        }
        finally
        {
            map.Release();
        }
    }

    [Fact]
    public async Task SelectingAPhotoWithoutALocationShowsTheMissingLocationUntilALocatedPhotoIsSelected()
    {
        var map = new SelectedMap(new WorkspaceSelectionMapPaneService { PathWithoutLocation = "missing.jpg" });

        try
        {
            await map.Selection.ApplyAsync([CreateListItem("missing.jpg", isFolder: false)]).ConfigureAwait(true);
            Assert.Equal(Microsoft.UI.Xaml.Visibility.Visible, map.Status.Visibility);
            Assert.Equal(LocalizationService.GetString("MapStatus.LocationMissingTitle"), map.Status.Title);

            await map.Selection.ApplyAsync([CreateListItem("located.jpg", isFolder: false)]).ConfigureAwait(true);
            Assert.Equal(Microsoft.UI.Xaml.Visibility.Collapsed, map.Status.Visibility);
        }
        finally
        {
            map.Release();
        }
    }

    private static PhotoListItem CreateListItem(string path, bool isFolder)
        => new(new PhotoItem(path, isFolder ? 0 : 1, DateTimeOffset.UtcNow, isFolder), thumbnail: null);

    /// <summary>選択を反映する先の部品をそろえた、初期化済みの地図</summary>
    private sealed class SelectedMap
    {
        public SelectedMap(
            IMapPaneService service,
            IAreaNameResolver? areaNameResolver = null,
            AreaDataAcquisitionViewModel? areaDataAcquisition = null)
        {
            LocationInfo = new MapLocationInfoViewModel(areaNameResolver);
            ShotDirection = new MapShotDirectionViewModel(new MapViewController(), new UiDispatcher(), () => Surface);
            Selection = new MapSelectionPresenter(
                service,
                Status,
                LocationInfo,
                ShotDirection,
                new AreaBoundaryOverlay(provider: null, areaNameResolver),
                areaDataAcquisition ?? new AreaDataAcquisitionViewModel(),
                () => Surface,
                () => MapZoomLevelCatalog.Default);
        }

        public SkiaMapSurface Surface { get; } = new();

        public MapStatusViewModel Status { get; } = new();

        public MapLocationInfoViewModel LocationInfo { get; }

        public MapShotDirectionViewModel ShotDirection { get; }

        public MapSelectionPresenter Selection { get; }

        public void Release()
        {
            Selection.Cancel();
            LocationInfo.Clear();
            ShotDirection.Dispose();
            Surface.Dispose();
        }
    }

    private sealed class PendingLoadMapPaneService : IMapPaneService
    {
        private readonly TaskCompletionSource _loadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task LoadStarted => _loadStarted.Task;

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
            var completion = new TaskCompletionSource<IReadOnlyList<(PhotoListItem Item, PhotoMetadata? Metadata)>>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            // キャンセル時に CancelAsync が実行する登録済みコールバックを再現する
            cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
            _loadStarted.TrySetResult();
            return completion.Task;
        }

        public string GetTileCacheRootDirectory()
            => Path.GetTempPath();

        public string GetPinImagePath(PhotoMetadata metadata)
            => Path.Combine(Path.GetTempPath(), "red_pin.png");

        public bool FileExistsAtPath(string path)
            => false;
    }

    // メタデータ読み込みを呼び出しごとに保留し、テストから任意のタイミングで完了させる
    /// <summary>住所の解決を、Complete() まで（または取り消されるまで）保留する</summary>
    private sealed class PendingAreaNameResolver : IAreaNameResolver
    {
        private readonly TaskCompletionSource<AreaName?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public event EventHandler? ResultsInvalidated
        {
            add { }
            remove { }
        }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Complete() => _result.TrySetResult(null);

        public Task<AreaName?> ResolveAsync(double latitude, double longitude, CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            return _result.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class RecordingNeedDetector : IAreaDataNeedDetector
    {
        public int CallCount { get; private set; }

        public TaskCompletionSource Called { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IReadOnlyList<string>> FindMissingAsync(double latitude, double longitude, CancellationToken cancellationToken)
        {
            CallCount++;
            Called.TrySetResult();
            return Task.FromResult<IReadOnlyList<string>>([]);
        }
    }

    private sealed class UnusedDownloader : IAreaDataDownloader
    {
        public Task<AreaDataPackInfo> DownloadAsync(string prefectureCode, IProgress<long>? progress, CancellationToken cancellationToken)
            => throw new InvalidOperationException("must not download");
    }

    private sealed class ControlledLoadMapPaneService : IMapPaneService
    {
        private readonly object _gate = new();
        private readonly List<PendingLoad> _loads = new();

        public (IMapBackground Background, IMapSurface Surface) InitializeMap(MapBackgroundRequest background)
            => throw new NotSupportedException();

        public IMapImageExporter CreateImageExporter() => throw new NotSupportedException();

        public IMapBackground CreateBackground(MapBackgroundRequest background)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<(PhotoListItem Item, PhotoMetadata? Metadata)>> LoadPhotoMetadataAsync(
            IReadOnlyList<PhotoListItem> items,
            CancellationToken cancellationToken)
        {
            var load = GetLoad(GetNextIndex());
            load.Items = items;
            load.Started.TrySetResult();
            return load.Completion.Task;
        }

        public Task WaitForLoadAsync(int index) => GetLoad(index).Started.Task;

        public void CompleteLoad(int index, double latitude, double longitude, ShotDirection? shotDirection = null)
        {
            var load = GetLoad(index);
            var metadata = new PhotoMetadata(DateTimeOffset.UtcNow, null, null, latitude, longitude, shotDirection: shotDirection);
            load.Completion.TrySetResult(load.Items!.Select(item => (item, (PhotoMetadata?)metadata)).ToArray());
        }

        public string GetTileCacheRootDirectory()
            => Path.GetTempPath();

        public string GetPinImagePath(PhotoMetadata metadata)
            => Path.Combine(Path.GetTempPath(), "red_pin.png");

        public bool FileExistsAtPath(string path)
            => false;

        private int _started;

        private int GetNextIndex()
        {
            lock (_gate)
            {
                return _started++;
            }
        }

        private PendingLoad GetLoad(int index)
        {
            lock (_gate)
            {
                while (_loads.Count <= index)
                {
                    _loads.Add(new PendingLoad());
                }

                return _loads[index];
            }
        }

        private sealed class PendingLoad
        {
            public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public TaskCompletionSource<IReadOnlyList<(PhotoListItem Item, PhotoMetadata? Metadata)>> Completion { get; } =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            public IReadOnlyList<PhotoListItem>? Items { get; set; }
        }
    }
}
