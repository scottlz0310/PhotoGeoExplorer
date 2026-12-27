using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using PhotoGeoExplorer.ViewModels;

#pragma warning disable CA2000 // 作った背景と表示面は、受け取った側が破棄する。

namespace PhotoGeoExplorer.Tests;

/// <summary>
/// 作った背景と、受け取った生成要求を記録する <see cref="IMapPaneService"/>
/// </summary>
internal sealed class FakeBackgroundMapPaneService : IMapPaneService
{
    public List<FakeSkiaBackground> Created { get; } = [];

    public List<MapBackgroundRequest> Requests { get; } = [];

    public Exception? InitializeFailure { get; init; }

    public Exception? CreateFailure { get; set; }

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
        if (CreateFailure is not null)
        {
            throw CreateFailure;
        }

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
