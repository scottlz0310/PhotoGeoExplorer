using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.State;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public class MapImageSaveViewModelTests
{
    [Fact]
    public void CanSaveIsNotifiedWhenItsConditionsChange()
    {
        var isMapInitialized = false;
        var viewModel = Create(new WorkspaceState(), new RecordingMapImageService(), [], () => isMapInitialized);
        var observed = new List<bool>();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MapImageSaveViewModel.CanSave))
            {
                observed.Add(viewModel.CanSave);
            }
        };

        viewModel.UpdateState(hasValidViewport: true, isTileLoading: false);
        isMapInitialized = true;
        viewModel.NotifyMapInitializedChanged();
        viewModel.UpdateState(hasValidViewport: true, isTileLoading: true);
        viewModel.UpdateState(hasValidViewport: true, isTileLoading: true);
        viewModel.UpdateState(hasValidViewport: true, isTileLoading: false);
        viewModel.Stop();

        Assert.Equal([false, true, false, true, false], observed);
    }

    [Fact]
    public async Task SaveAsyncDoesNothingWhenTheMapCannotBeSaved()
    {
        var map = CreateReady();
        map.ViewModel.UpdateState(hasValidViewport: true, isTileLoading: true);

        await map.ViewModel.SaveAsync(
            (_, _) => throw new InvalidOperationException("The dialog must not open."),
            (_, _) => throw new InvalidOperationException("The picker must not run.")).ConfigureAwait(true);

        Assert.Empty(map.Exporters);
        Assert.False(map.ViewModel.IsSaving);
    }

    [Fact]
    public async Task SaveAsyncSavesOnceAndPublishesDestination()
    {
        // Arrange
        var map = CreateReady(Path.GetTempPath());
        var closeDialog = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pickerCallCount = 0;
        string? notification = null;
        InfoBarSeverity? severity = null;
        map.WorkspaceState.NotificationRequested += (_, args) =>
        {
            notification = args.Message;
            severity = args.Severity;
        };

        var firstSave = map.ViewModel.SaveAsync(
            async (export, _) =>
            {
                await MapImageExportPreview.ShowAsync(export).ConfigureAwait(true);
                return await closeDialog.Task.ConfigureAwait(true);
            },
            (options, _) =>
            {
                pickerCallCount++;
                Assert.Equal(Path.GetTempPath(), options.SuggestedStartFolder);
                Assert.Equal("map.png", options.SuggestedFileName);
                return Task.FromResult<string?>(@"C:\Exports\map.png");
            });
        var duplicateSave = map.ViewModel.SaveAsync(
            (_, _) => throw new InvalidOperationException("The duplicate dialog must not open."),
            (_, _) => throw new InvalidOperationException("The duplicate picker must not run."));

        Assert.True(map.ViewModel.IsSaving);
        Assert.False(map.ViewModel.CanSave);
        await duplicateSave.ConfigureAwait(true);
        closeDialog.SetResult(true);
        await firstSave.ConfigureAwait(true);

        Assert.Equal(1, pickerCallCount);
        Assert.Equal(@"C:\Exports\map.png", map.ImageService.SavedFilePath);
        Assert.Contains(@"C:\Exports\map.png", notification, StringComparison.Ordinal);
        Assert.Equal(InfoBarSeverity.Success, severity);
        Assert.False(map.ViewModel.IsSaving);
        Assert.True(map.ViewModel.CanSave);
        Assert.Equal(1, Assert.Single(map.Exporters).DisposeCount);
        map.ViewModel.Stop();
    }

    [Fact]
    public async Task SaveAsyncStartsFromTheLastConfirmedFolderAndIgnoresCancellation()
    {
        // Arrange
        var sourceFolder = Directory.CreateTempSubdirectory("pge-map-source-");
        var exportFolder = Directory.CreateTempSubdirectory("pge-map-export-");
        var map = CreateReady(sourceFolder.FullName);
        var startFolders = new List<string>();
        string? pickerResult = Path.Combine(exportFolder.FullName, "map.png");

        Task<string?> PickAsync(MapImageSavePickerOptions options, CancellationToken cancellationToken)
        {
            startFolders.Add(options.SuggestedStartFolder);
            return Task.FromResult(pickerResult);
        }

        try
        {
            // Act
            await map.ViewModel.SaveAsync(AcceptAsync, PickAsync).ConfigureAwait(true);
            pickerResult = null;
            await map.ViewModel.SaveAsync(AcceptAsync, PickAsync).ConfigureAwait(true);
            exportFolder.Delete(recursive: true);
            await map.ViewModel.SaveAsync(AcceptAsync, PickAsync).ConfigureAwait(true);

            // Assert
            Assert.Equal(
                [sourceFolder.FullName, exportFolder.FullName, sourceFolder.FullName],
                startFolders);
        }
        finally
        {
            map.ViewModel.Stop();
            sourceFolder.Delete(recursive: true);
            if (exportFolder.Exists)
            {
                exportFolder.Delete(recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("dialog-closed")]
    [InlineData("picker-closed")]
    [InlineData("stopped-in-dialog")]
    [InlineData("stopped-in-picker")]
    public async Task SaveAsyncTreatsClosingAndCancellationAsInformational(string cancellation)
    {
        // Arrange
        var map = CreateReady();
        InfoBarSeverity? severity = null;
        map.WorkspaceState.NotificationRequested += (_, args) => severity = args.Severity;

        async Task WaitForCancellationAsync(CancellationToken cancellationToken)
        {
            map.ViewModel.Stop();
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(true);
        }

        await map.ViewModel.SaveAsync(
            async (export, cancellationToken) =>
            {
                if (cancellation == "stopped-in-dialog")
                {
                    await WaitForCancellationAsync(cancellationToken).ConfigureAwait(true);
                }

                await MapImageExportPreview.ShowAsync(export).ConfigureAwait(true);
                return cancellation != "dialog-closed";
            },
            async (_, cancellationToken) =>
            {
                if (cancellation == "stopped-in-picker")
                {
                    await WaitForCancellationAsync(cancellationToken).ConfigureAwait(true);
                }

                return null;
            }).ConfigureAwait(true);

        Assert.Equal(InfoBarSeverity.Informational, severity);
        Assert.Null(map.ImageService.SavedFilePath);
        Assert.Equal(1, Assert.Single(map.Exporters).DisposeCount);
        map.ViewModel.Stop();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveAsyncPublishesFailureAndRethrowsOriginalException(bool failDuringSave)
    {
        // Arrange
        var map = CreateReady();
        var expectedException = failDuringSave
            ? new IOException("destination is not writable")
            : (Exception)new InvalidOperationException("the dialog could not be shown");
        map.ImageService.SaveFailure = failDuringSave ? expectedException : null;
        string? notification = null;
        InfoBarSeverity? severity = null;
        map.WorkspaceState.NotificationRequested += (_, args) =>
        {
            notification = args.Message;
            severity = args.Severity;
        };

        var actualException = await Assert.ThrowsAnyAsync<Exception>(
            () => map.ViewModel.SaveAsync(
                async (export, cancellationToken) => failDuringSave
                    ? await AcceptAsync(export, cancellationToken).ConfigureAwait(true)
                    : throw expectedException,
                (_, _) => Task.FromResult<string?>(@"C:\Exports\map.png"))).ConfigureAwait(true);

        Assert.Same(expectedException, actualException);
        Assert.Contains(expectedException.Message, notification, StringComparison.Ordinal);
        Assert.Equal(InfoBarSeverity.Error, severity);
        Assert.False(map.ViewModel.IsSaving);
        Assert.Equal(1, Assert.Single(map.Exporters).DisposeCount);
        map.ViewModel.Stop();
    }

    private static async Task<bool> AcceptAsync(MapImageExportViewModel export, CancellationToken cancellationToken)
    {
        await MapImageExportPreview.ShowAsync(export).ConfigureAwait(true);
        return true;
    }

    private sealed record ReadyMapImage(
        MapImageSaveViewModel ViewModel,
        WorkspaceState WorkspaceState,
        RecordingMapImageService ImageService,
        List<FakeMapImageExporter> Exporters);

    private static ReadyMapImage CreateReady(string? currentFolderPath = null)
    {
        var workspaceState = new WorkspaceState { CurrentFolderPath = currentFolderPath };
        var imageService = new RecordingMapImageService();
        var exporters = new List<FakeMapImageExporter>();
        var viewModel = Create(workspaceState, imageService, exporters, static () => true);
        viewModel.UpdateState(hasValidViewport: true, isTileLoading: false);
        return new ReadyMapImage(viewModel, workspaceState, imageService, exporters);
    }

    private static MapImageSaveViewModel Create(
        WorkspaceState workspaceState,
        RecordingMapImageService imageService,
        List<FakeMapImageExporter> exporters,
        Func<bool> isMapInitialized)
        => new(
            imageService,
            workspaceState,
            isMapInitialized,
            static () => new MapImageExportSource(
                [new MapImageBackgroundChoice("background", new MapBackgroundRequest(MapTileSourceType.OpenStreetMap, "test"))],
                MapTileSourceType.OpenStreetMap,
                new MapViewState(true, 0, 0, WebMercator.ResolutionFromLogicalZoom(10), 400, 300),
                PixelDensity: 1,
                Markers: []),
            () =>
            {
                var exporter = new FakeMapImageExporter();
                exporters.Add(exporter);
                return exporter;
            });
}
