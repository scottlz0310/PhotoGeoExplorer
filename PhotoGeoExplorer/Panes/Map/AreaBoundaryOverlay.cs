using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 視点の変化に合わせて字地名の境界を取得し、表示面へ渡す（#476）。通信はせず、導入済みの地域データだけを使う。
/// UI スレッドから使う。
/// </summary>
internal sealed class AreaBoundaryOverlay
{
    private readonly IAreaBoundaryProvider? _provider;
    private readonly IAreaNameResolver? _areaNameResolver;
    private IMapSurface? _surface;
    private (AreaBoundaryQuery Query, IReadOnlyList<AreaBoundary> Boundaries)? _loaded;
    private GeoPoint? _photoLocation;
    private string? _highlightedKeyCode;
    private bool _isEnabled;
    private bool _isLoading;
    private bool _detached;

    // 地域データの変更と、写真の選び直しで、進行中の取得・判定の結果を捨てるための世代
    private int _dataGeneration;
    private int _highlightGeneration;

    internal AreaBoundaryOverlay(IAreaBoundaryProvider? provider, IAreaNameResolver? areaNameResolver)
    {
        _provider = provider;
        _areaNameResolver = areaNameResolver;
        if (provider is not null)
        {
            provider.Invalidated += OnDataInvalidated;
        }
    }

    /// <summary>境界を重ねているかどうか（<see cref="IsVisible"/>）が変わったとき</summary>
    internal event EventHandler? VisibilityChanged;

    /// <summary>いま境界を重ねているかどうか。オンでも、ズームが小さい・データがない場所では重ねない</summary>
    internal bool IsVisible => _surface?.AreaBoundaries is not null;

    /// <summary>境界の表示の切り替え</summary>
    internal bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled == value)
            {
                return;
            }

            _isEnabled = value;
            UpdateHighlight();
            Refresh();
        }
    }

    internal void Attach(IMapSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);

        _surface = surface;
        surface.ViewChanged += OnViewChanged;
        Refresh();
    }

    /// <summary>強調する小地域を決める撮影位置を設定する。写真を 1 枚だけ選んでいるとき以外は <see langword="null"/></summary>
    internal void SetPhotoLocation(GeoPoint? location)
    {
        _photoLocation = location;
        UpdateHighlight();
        Refresh();
    }

    /// <summary>
    /// 地図画像の保存で使う取得処理。保存する範囲は表示中の範囲と違うことがあるため、そのつど取得する
    /// </summary>
    /// <returns>表示がオフなら <see langword="null"/></returns>
    internal AreaBoundaryLoader? CreateLoader()
    {
        if (!_isEnabled || _provider is not { } provider)
        {
            return null;
        }

        // 画面の強調の判定は終わっていないことがあり、後で別の写真に変わることもある。いまの写真の位置で判定し、結果を待つ
        var photoLocation = _photoLocation;
        return async (view, cancellationToken) =>
        {
            if (!AreaBoundaryQuery.IsVisibleAt(view))
            {
                return null;
            }

            var query = AreaBoundaryQuery.For(view);
            var boundaries = await provider.GetBoundariesAsync(GeoExtent.FromView(view), query.Tolerance, cancellationToken).ConfigureAwait(false);
            if (boundaries.Count == 0)
            {
                return null;
            }

            var highlighted = photoLocation is { } location && _areaNameResolver is { } resolver
                ? await ResolveKeyCodeAsync(resolver, location, cancellationToken).ConfigureAwait(false)
                : null;
            return new AreaBoundaryLayer(boundaries, highlighted);
        };
    }

    /// <summary>地図を閉じるときに呼ぶ。進行中の取得は待たず、結果を捨てる</summary>
    internal void Detach()
    {
        _detached = true;
        if (_provider is not null)
        {
            _provider.Invalidated -= OnDataInvalidated;
        }

        if (_surface is not null)
        {
            _surface.ViewChanged -= OnViewChanged;
            _surface = null;
        }
    }

    private void OnViewChanged(object? sender, EventArgs e) => Refresh();

    private void OnDataInvalidated(object? sender, EventArgs e)
    {
        _dataGeneration++;
        _loaded = null;
        UpdateHighlight();
        Refresh();
    }

    private void Refresh()
    {
        if (_surface is not { } surface)
        {
            return;
        }

        if (!_isEnabled || _provider is null || !AreaBoundaryQuery.IsVisibleAt(surface.View))
        {
            Publish(surface, null);
            return;
        }

        // 取り直す間は、前の境界を表示したままにする（移動・拡大のたびに消えないように）
        if (_loaded is { } loaded)
        {
            Publish(surface, loaded.Boundaries.Count == 0 ? null : loaded.Boundaries);
        }

        if (!_isLoading && _loaded?.Query.Covers(surface.View) != true)
        {
            Observe(LoadAsync(_provider, AreaBoundaryQuery.For(surface.View)));
        }
    }

    // 取得は 1 件ずつ行い、終わった時点の視点で足りなければ取り直す。移動のたびに取り消すと、動かし続ける間は表示が追いつかない
    private async Task LoadAsync(IAreaBoundaryProvider provider, AreaBoundaryQuery query)
    {
        var generation = _dataGeneration;
        IReadOnlyList<AreaBoundary> boundaries;
        _isLoading = true;
        try
        {
            boundaries = await provider.GetBoundariesAsync(query.Extent, query.Tolerance, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 同じ範囲で失敗を繰り返さないよう、境界がないものとして扱う
            AppLog.Error("Failed to load the area boundaries.", ex);
            boundaries = [];
        }
        finally
        {
            _isLoading = false;
        }

        if (generation == _dataGeneration)
        {
            _loaded = (query, boundaries);
        }

        Refresh();
    }

    private void UpdateHighlight()
    {
        var generation = ++_highlightGeneration;
        _highlightedKeyCode = null;
        if (!_detached && _isEnabled && _photoLocation is { } location && _areaNameResolver is { } resolver)
        {
            Observe(ResolveHighlightAsync(resolver, location, generation));
        }
    }

    private async Task ResolveHighlightAsync(IAreaNameResolver resolver, GeoPoint location, int generation)
    {
        var keyCode = await ResolveKeyCodeAsync(resolver, location, CancellationToken.None).ConfigureAwait(true);
        if (generation == _highlightGeneration && keyCode is not null)
        {
            _highlightedKeyCode = keyCode;
            Refresh();
        }
    }

    // 地図の見出しの字地名と同じ判定を使い、強調する小地域を一致させる
    private static async Task<string?> ResolveKeyCodeAsync(IAreaNameResolver resolver, GeoPoint location, CancellationToken cancellationToken)
    {
        try
        {
            var areaName = await resolver.ResolveAsync(location.Latitude, location.Longitude, cancellationToken).ConfigureAwait(false);
            return areaName is { IsWater: false } ? areaName.KeyCode : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Failed to resolve the area to highlight.", ex);
            return null;
        }
    }

    private void Publish(IMapSurface surface, IReadOnlyList<AreaBoundary>? boundaries)
    {
        var current = surface.AreaBoundaries;
        if (ReferenceEquals(current?.Boundaries, boundaries)
            && (boundaries is null || current?.HighlightedKeyCode == _highlightedKeyCode))
        {
            return;
        }

        surface.AreaBoundaries = boundaries is null ? null : new AreaBoundaryLayer(boundaries, _highlightedKeyCode);
        if ((current is null) != (boundaries is null))
        {
            VisibilityChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // 待つ側がいない処理。想定外の例外は、観測されないタスクの例外としてアプリを落とさないよう、ログに残す
    private static void Observe(Task task)
        => _ = task.ContinueWith(
            static failed => AppLog.Error("The area boundary overlay failed unexpectedly.", failed.Exception),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
}
