using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.ViewModels;

namespace PhotoGeoExplorer.Tests;

/// <summary>
/// どの写真にも同じ撮影位置を返す <see cref="IMapPaneService"/>
/// </summary>
internal sealed class WorkspaceSelectionMapPaneService : IMapPaneService
{
    /// <summary>撮影位置がない写真のパス</summary>
    public string? PathWithoutLocation { get; init; }

    public ShotDirection? ShotDirection { get; init; }

    private readonly TaskCompletionSource<bool> _loadCalled = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int LoadPhotoMetadataCallCount { get; private set; }

    public Task LoadCalled => _loadCalled.Task;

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
        LoadPhotoMetadataCallCount++;
        _loadCalled.TrySetResult(true);
        var metadataItems = items
            .Select(item => (item, (PhotoMetadata?)(item.FilePath == PathWithoutLocation
                ? new PhotoMetadata(DateTimeOffset.UtcNow, null, null, latitude: null, longitude: null)
                : new PhotoMetadata(
                    DateTimeOffset.UtcNow,
                    null,
                    null,
                    latitude: 35.681236,
                    longitude: 139.767125,
                    shotDirection: ShotDirection))))
            .ToArray();
        return Task.FromResult<IReadOnlyList<(PhotoListItem Item, PhotoMetadata? Metadata)>>(metadataItems);
    }

    public string GetTileCacheRootDirectory()
    {
        return Path.GetTempPath();
    }

    public string GetPinImagePath(PhotoMetadata metadata)
        => Path.Combine(Path.GetTempPath(), "red_pin.png");

    public bool FileExistsAtPath(string path)
        => false;
}
