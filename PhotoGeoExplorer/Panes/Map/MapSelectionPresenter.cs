using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.ViewModels;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 選択された写真を地図へ反映する（ピン、撮影方向、撮影位置情報、境界の強調、案内、地域データの取得の開始）。
/// 選択が続けて変わったときは、最後の選択だけを反映する
/// </summary>
internal sealed class MapSelectionPresenter
{
    private readonly IMapPaneService _service;
    private readonly MapMarkerPresenter _markerPresenter;
    private readonly MapStatusViewModel _status;
    private readonly MapLocationInfoViewModel _locationInfo;
    private readonly MapShotDirectionViewModel _shotDirection;
    private readonly AreaBoundaryOverlay _areaBoundaryOverlay;
    private readonly AreaDataAcquisitionViewModel _areaDataAcquisition;
    private readonly Func<IMapSurface?> _getSurface;
    private readonly Func<int> _getDefaultZoomLevel;
    private CancellationTokenSource? _updateCts;
    private int _generation;

    /// <param name="service">メタデータの読み込みと、ピン画像の解決</param>
    /// <param name="status">写真の未選択と位置情報なしの案内</param>
    /// <param name="locationInfo">撮影位置情報の表示</param>
    /// <param name="shotDirection">撮影方向を上にする操作</param>
    /// <param name="areaBoundaryOverlay">撮影位置の小地域の強調</param>
    /// <param name="areaDataAcquisition">地域データの取得の案内</param>
    /// <param name="getSurface">初期化済みの地図の表示面の取得。初期化前と後始末の後は <see langword="null"/></param>
    /// <param name="getDefaultZoomLevel">写真を 1 枚表示するときのズームレベルの取得</param>
    internal MapSelectionPresenter(
        IMapPaneService service,
        MapStatusViewModel status,
        MapLocationInfoViewModel locationInfo,
        MapShotDirectionViewModel shotDirection,
        AreaBoundaryOverlay areaBoundaryOverlay,
        AreaDataAcquisitionViewModel areaDataAcquisition,
        Func<IMapSurface?> getSurface,
        Func<int> getDefaultZoomLevel)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _markerPresenter = new MapMarkerPresenter(service);
        _status = status ?? throw new ArgumentNullException(nameof(status));
        _locationInfo = locationInfo ?? throw new ArgumentNullException(nameof(locationInfo));
        _shotDirection = shotDirection ?? throw new ArgumentNullException(nameof(shotDirection));
        _areaBoundaryOverlay = areaBoundaryOverlay ?? throw new ArgumentNullException(nameof(areaBoundaryOverlay));
        _areaDataAcquisition = areaDataAcquisition ?? throw new ArgumentNullException(nameof(areaDataAcquisition));
        _getSurface = getSurface ?? throw new ArgumentNullException(nameof(getSurface));
        _getDefaultZoomLevel = getDefaultZoomLevel ?? throw new ArgumentNullException(nameof(getDefaultZoomLevel));
    }

    /// <summary>
    /// 選択された写真の位置・撮影方向・撮影位置情報を地図へ反映する。UI スレッドから呼ぶ
    /// </summary>
    internal async Task ApplyAsync(IReadOnlyList<PhotoListItem> selectedItems)
    {
        ArgumentNullException.ThrowIfNull(selectedItems);

        if (_getSurface() is null)
        {
            return;
        }

        // Clear() が前の選択の解決を取り消すと、その待機側が先に再開し得る。世代は、その前に進めておく
        var generation = ++_generation;

        // 前の選択の撮影位置情報を、新しい選択のメタデータ読み込みを待つ前に消す。
        // 読み込み中に、前の写真の座標を表示・コピーしたり、前の写真の撮影方向へ回したりできる状態を残さない
        _locationInfo.Clear();
        _shotDirection.Direction = null;
        _areaBoundaryOverlay.SetPhotoLocation(null);

        // 既存の更新をキャンセル
        var previousCts = _updateCts;
        _updateCts = null;
        if (previousCts is not null)
        {
            // ConfigureAwait(false) にすると、登録済みコールバックの実行でスレッドプールへ移った後、
            // Status が UI スレッド外で PropertyChanged を発火して RPC_E_WRONG_THREAD になる (#277)
            await previousCts.CancelAsync().ConfigureAwait(true);
            previousCts.Dispose();
        }

        var imageItems = selectedItems.Where(item => !item.IsFolder).ToList();
        if (imageItems.Count == 0)
        {
            // await 中に後始末が走り、表示面が破棄されている可能性があるため、ここで取得し直す
            if (_getSurface() is { } surfaceAfterCancel)
            {
                MapMarkerPresenter.ClearMarkers(surfaceAfterCancel);
            }

            _status.ShowPhotoNotSelected();
            return;
        }

        // メタデータ読み込みが必要な場合（1件以上選択時）
        var cts = new CancellationTokenSource();
        _updateCts = cts;

        IReadOnlyList<(PhotoListItem Item, PhotoMetadata? Metadata)> metadataItems;
        try
        {
            metadataItems = await _service.LoadPhotoMetadataAsync(imageItems, cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (cts.IsCancellationRequested)
        {
            return;
        }

        var points = new List<(double Latitude, double Longitude, PhotoMetadata Metadata, PhotoItem Item)>();
        foreach (var (item, metadata) in metadataItems)
        {
            if (metadata is null || !TryGetValidLocation(metadata, out var latitude, out var longitude))
            {
                continue;
            }

            points.Add((latitude, longitude, metadata, item.Item));
        }

        // 撮影方向の扇形は、写真を 1 枚だけ選んでいるときに出す（位置がある写真が 1 枚になった複数選択では出さない）
        ApplyMarkers(points, isSinglePhoto: imageItems.Count == 1);

        // 撮影位置情報は単一選択の写真だけを対象にする。await 中に後始末が走った場合は設定しない
        if (selectedItems.Count == 1 && points.Count == 1 && _getSurface() is not null)
        {
            var selected = points[0];
            _areaBoundaryOverlay.SetPhotoLocation(new GeoPoint(selected.Latitude, selected.Longitude));
            var photo = new PhotoIdentity(selected.Item.FilePath, selected.Item.SizeBytes, selected.Metadata.TakenAt);
            await _locationInfo.SetLocationAsync(selected.Latitude, selected.Longitude, photo).ConfigureAwait(true);

            // 解決の待ち中に、選択の変更（解除・複数選択・別の写真）や後始末があった場合は、古い選択のために通信や確認を始めない
            if (generation != _generation || !ReferenceEquals(_updateCts, cts) || cts.IsCancellationRequested)
            {
                return;
            }

            // 確認ダイアログの応答や取得を待たない（選択の処理を止めない）。想定内の失敗は ViewModel が通知とログで報告する。
            // 想定外の例外は、観測されないタスクの例外としてアプリを落とさないよう、ここでログに残す
            _ = _areaDataAcquisition.OnLocationAsync(selected.Latitude, selected.Longitude).ContinueWith(
                task => AppLog.Error("The area data acquisition failed unexpectedly.", task.Exception),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted,
                TaskScheduler.Default);
        }
    }

    /// <summary>
    /// 進行中の反映を取り消す
    /// </summary>
    internal void Cancel()
    {
        _updateCts?.Cancel();
        _updateCts?.Dispose();
        _updateCts = null;
    }

    private void ApplyMarkers(
        List<(double Latitude, double Longitude, PhotoMetadata Metadata, PhotoItem Item)> points,
        bool isSinglePhoto)
    {
        // await 中に後始末が走り得るため、表示面は使う直前に取得し直す
        _shotDirection.Direction = isSinglePhoto && points.Count == 1 && _getSurface() is not null
            ? points[0].Metadata.ShotDirection
            : null;
        if (points.Count == 0)
        {
            if (_getSurface() is { } surfaceForClear)
            {
                MapMarkerPresenter.ClearMarkers(surfaceForClear);
            }

            _status.ShowLocationMissing();
            return;
        }

        if (points.Count == 1)
        {
            if (_getSurface() is not { } surfaceForSingle)
            {
                return;
            }

            var single = points[0];
            _markerPresenter.SetMarker(surfaceForSingle, single.Latitude, single.Longitude, single.Metadata, single.Item, _getDefaultZoomLevel(), showsViewCone: isSinglePhoto);
            _status.Hide();
            return;
        }

        if (_getSurface() is not { } surfaceForMulti)
        {
            return;
        }

        _markerPresenter.SetMarkers(surfaceForMulti, points);
        _status.Hide();
    }

    private static bool TryGetValidLocation(PhotoMetadata metadata, out double latitude, out double longitude)
    {
        latitude = 0;
        longitude = 0;
        if (!metadata.HasValidLocation
            || metadata.Latitude is not double lat
            || metadata.Longitude is not double lon)
        {
            return false;
        }

        latitude = lat;
        longitude = lon;
        return true;
    }
}
