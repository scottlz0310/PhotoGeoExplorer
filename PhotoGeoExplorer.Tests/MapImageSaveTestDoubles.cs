using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.Tests;

/// <summary>
/// 書き込まずに保存先を記録する <see cref="IMapImageService"/>
/// </summary>
internal sealed class RecordingMapImageService : IMapImageService
{
    public string? SavedFilePath { get; private set; }

    public Exception? SaveFailure { get; set; }

    public string CreateDefaultFileName(DateTimeOffset timestamp) => "map.png";

    public Task SavePngAsync(Stream pngStream, string filePath, CancellationToken cancellationToken)
    {
        if (SaveFailure is not null)
        {
            return Task.FromException(SaveFailure);
        }

        SavedFilePath = filePath;
        return Task.CompletedTask;
    }
}

internal static class MapImageExportPreview
{
    // ダイアログと同じく、プレビューが画面に出てから決定する
    public static async Task ShowAsync(MapImageExportViewModel export)
    {
        await export.PreviewTask.ConfigureAwait(true);
        export.NotifyPreviewShown(export.PreviewPng!);
    }
}
