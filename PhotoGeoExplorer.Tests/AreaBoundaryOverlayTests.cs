using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class AreaBoundaryOverlayTests : IDisposable
{
    private static readonly GeoPoint Photo = new(43.06, 141.35);

    private readonly FakeMapSurface _surface = new() { View = View(15) };
    private readonly FakeAreaBoundaryProvider _provider = new();
    private readonly FakeResolver _resolver = new();

    public void Dispose() => _surface.Dispose();

    private static MapViewState View(double zoom, double centerX = 0)
        => new(true, centerX, 0, WebMercator.ResolutionFromLogicalZoom(zoom), 800, 600);

    private AreaBoundaryOverlay CreateAttached(bool enabled = true)
    {
        var overlay = new AreaBoundaryOverlay(_provider, _resolver) { IsEnabled = enabled };
        overlay.Attach(_surface);
        return overlay;
    }

    private void MoveTo(MapViewState view)
    {
        _surface.View = view;
        _surface.RaiseViewChanged();
    }

    [Theory]
    // オフのとき・ズームが小さいときは、データも読まない
    [InlineData(false, 15, false)]
    [InlineData(true, 13, false)]
    [InlineData(true, 15, true)]
    public void BoundariesAreLoadedOnlyWhenTheyAreShown(bool enabled, double zoom, bool shown)
    {
        _surface.View = View(zoom);

        var overlay = CreateAttached(enabled);

        Assert.Equal(shown, overlay.IsVisible);
        Assert.Equal(shown ? 1 : 0, _provider.Requests.Count);
    }

    [Fact]
    public void SmallMovesReuseTheLoadedBoundaries()
    {
        CreateAttached();
        var layer = _surface.AreaBoundaries;

        MoveTo(View(15, centerX: 100));
        Assert.Single(_provider.Requests);
        Assert.Same(layer, _surface.AreaBoundaries);

        MoveTo(View(15, centerX: 1_000_000));
        Assert.Equal(2, _provider.Requests.Count);
        Assert.NotSame(layer, _surface.AreaBoundaries);
    }

    [Fact]
    public async Task WhileLoadingThePreviousBoundariesStayAndOnlyTheLatestViewIsLoadedNext()
    {
        CreateAttached();
        var layer = _surface.AreaBoundaries;
        var pending = new TaskCompletionSource<IReadOnlyList<AreaBoundary>>();
        _provider.Respond = () => pending.Task;

        MoveTo(View(15, centerX: 1_000_000));
        MoveTo(View(15, centerX: 2_000_000));
        MoveTo(View(15, centerX: 3_000_000));
        Assert.Equal(2, _provider.Requests.Count);
        Assert.Same(layer, _surface.AreaBoundaries);

        var last = new TaskCompletionSource<IReadOnlyList<AreaBoundary>>();
        _provider.Respond = () => last.Task;
        pending.SetResult([new AreaBoundary("stale", [])]);
        await WaitUntilAsync(() => _provider.Requests.Count == 3).ConfigureAwait(true);
        Assert.True(_provider.Requests[2].Extent.Contains(GeoExtent.FromView(_surface.View)));

        last.SetResult([new AreaBoundary("latest", [])]);
        await WaitUntilAsync(() => _surface.AreaBoundaries?.Boundaries[0].KeyCode == "latest").ConfigureAwait(true);
        Assert.Equal(3, _provider.Requests.Count);
    }

    [Fact]
    public void ZoomingOutHidesAndZoomingBackShowsWithoutReloading()
    {
        var overlay = CreateAttached();
        var changes = new List<bool>();
        overlay.VisibilityChanged += (_, _) => changes.Add(overlay.IsVisible);

        MoveTo(View(13));
        MoveTo(View(15));

        Assert.Equal([false, true], changes);
        Assert.Single(_provider.Requests);
    }

    [Fact]
    public void ThePhotoAreaIsHighlightedUntilThePhotoIsDeselected()
    {
        var overlay = CreateAttached();

        overlay.SetPhotoLocation(Photo);
        Assert.Equal(FakeResolver.KeyCode, _surface.AreaBoundaries!.HighlightedKeyCode);

        overlay.SetPhotoLocation(null);
        Assert.Null(_surface.AreaBoundaries!.HighlightedKeyCode);
    }

    [Fact]
    public void TheHighlightIsResolvedWhenTheBoundariesAreTurnedOn()
    {
        var overlay = CreateAttached(enabled: false);
        overlay.SetPhotoLocation(Photo);
        Assert.Equal(0, _resolver.Count);

        overlay.IsEnabled = true;

        Assert.Equal(FakeResolver.KeyCode, _surface.AreaBoundaries!.HighlightedKeyCode);
    }

    [Fact]
    public void WaterAreasAreNotHighlighted()
    {
        _resolver.IsWater = true;
        var overlay = CreateAttached();

        overlay.SetPhotoLocation(Photo);

        Assert.Null(_surface.AreaBoundaries!.HighlightedKeyCode);
    }

    [Fact]
    public void ChangedAreaDataIsReloaded()
    {
        CreateAttached();
        _provider.Respond = static () => Task.FromResult<IReadOnlyList<AreaBoundary>>([]);

        _provider.RaiseInvalidated();

        Assert.Equal(2, _provider.Requests.Count);
        Assert.Null(_surface.AreaBoundaries);
    }

    [Fact]
    public async Task BoundariesLoadedFromReplacedDataAreDiscarded()
    {
        var stale = new TaskCompletionSource<IReadOnlyList<AreaBoundary>>();
        _provider.Respond = () => stale.Task;
        CreateAttached();

        _provider.RaiseInvalidated();
        _provider.Respond = static () => Task.FromResult<IReadOnlyList<AreaBoundary>>([new AreaBoundary("new", [])]);
        stale.SetResult([new AreaBoundary("old", [])]);

        await WaitUntilAsync(() => _surface.AreaBoundaries is not null).ConfigureAwait(true);
        Assert.Equal("new", _surface.AreaBoundaries!.Boundaries[0].KeyCode);
    }

    [Fact]
    public void AFailedLoadShowsNothingAndIsNotRepeatedForTheSameView()
    {
        _provider.Respond = static () => Task.FromException<IReadOnlyList<AreaBoundary>>(new IOException("broken"));

        CreateAttached();
        _surface.RaiseViewChanged();

        Assert.Null(_surface.AreaBoundaries);
        Assert.Single(_provider.Requests);
    }

    [Fact]
    public async Task DetachingIgnoresTheLoadInProgress()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<AreaBoundary>>();
        _provider.Respond = () => pending.Task;
        var overlay = CreateAttached();

        overlay.Detach();
        pending.SetResult([new AreaBoundary("late", [])]);
        await Task.Yield();

        Assert.Null(_surface.AreaBoundaries);
        Assert.Equal(0, _surface.SubscriberCount);
        Assert.False(_provider.HasSubscribers);
    }

    [Theory]
    [InlineData(15, true)]
    [InlineData(13, false)]
    public async Task TheLoaderForImagesLoadsTheViewOfTheImage(double zoom, bool loads)
    {
        var overlay = CreateAttached();
        overlay.SetPhotoLocation(Photo);
        _provider.Requests.Clear();
        var view = View(zoom, centerX: 5_000_000);

        var layer = await overlay.CreateLoader()!(view, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(loads, layer is not null);
        Assert.Equal(loads ? FakeResolver.KeyCode : null, layer?.HighlightedKeyCode);
        Assert.Equal(loads ? [GeoExtent.FromView(view)] : [], _provider.Requests.ConvertAll(request => request.Extent));
    }

    [Fact]
    public async Task TheLoaderForImagesWaitsForTheHighlightOfThePhotoSelectedWhenItWasCreated()
    {
        var pending = new TaskCompletionSource<string>();
        _resolver.Respond = latitude => latitude == Photo.Latitude ? pending.Task : Task.FromResult("other");
        var overlay = CreateAttached();
        overlay.SetPhotoLocation(Photo);
        var load = overlay.CreateLoader()!;

        var layer = load(View(15), CancellationToken.None);
        overlay.SetPhotoLocation(new GeoPoint(35, 135));
        Assert.False(layer.IsCompleted);
        pending.SetResult("photo");

        Assert.Equal("photo", (await layer.ConfigureAwait(true))!.HighlightedKeyCode);
        Assert.Equal("photo", (await load(View(15), CancellationToken.None).ConfigureAwait(true))!.HighlightedKeyCode);
        Assert.Equal("other", _surface.AreaBoundaries!.HighlightedKeyCode);
    }

    [Fact]
    public async Task ImagesHaveNoBoundariesWhenTurnedOffOrWithoutData()
    {
        Assert.Null(CreateAttached(enabled: false).CreateLoader());

        _provider.Respond = static () => Task.FromResult<IReadOnlyList<AreaBoundary>>([]);
        Assert.Null(await CreateAttached().CreateLoader()!(View(15), CancellationToken.None).ConfigureAwait(true));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10).ConfigureAwait(true);
        }

        Assert.True(condition());
    }

    private sealed class FakeResolver : IAreaNameResolver
    {
        internal const string KeyCode = "01101";

        public event EventHandler? ResultsInvalidated
        {
            add { }
            remove { }
        }

        internal int Count { get; private set; }

        internal bool IsWater { get; set; }

        /// <summary>緯度に対する小地域のコード。既定は、すぐに <see cref="KeyCode"/> を返す</summary>
        internal Func<double, Task<string>> Respond { get; set; } = static _ => Task.FromResult(KeyCode);

        public async Task<AreaName?> ResolveAsync(double latitude, double longitude, CancellationToken cancellationToken)
        {
            Count++;
            var keyCode = await Respond(latitude).ConfigureAwait(false);
            return new AreaName(keyCode, "北海道", "札幌市", "町", false, 2020, IsWater);
        }
    }
}
