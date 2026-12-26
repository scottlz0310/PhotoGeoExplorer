using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.FileBrowser;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.State;
using PhotoGeoExplorer.ViewModels;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class FileBrowserShellActionsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pge-shell-").FullName;
    private readonly FakeShellLauncher _shell = new();
    private readonly FileBrowserPaneViewModel _viewModel;
    private readonly FileBrowserShellActions _actions;

    public FileBrowserShellActionsTests()
    {
        _viewModel = new FileBrowserPaneViewModel(new FileBrowserPaneService(), new WorkspaceState(), folderWatcherService: NoOpFolderWatcherService.Shared);
        _actions = new FileBrowserShellActions(() => _viewModel, _shell);
    }

    public void Dispose()
    {
        _viewModel.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void SelectedItemIsShownInExplorer()
    {
        var folder = CreateItem("inner", isFolder: true);
        _viewModel.SelectedItem = folder;

        _actions.ShowSelectedItemInExplorer();

        Assert.Equal([$"show {folder.FilePath}"], _shell.Calls);
    }

    [Fact]
    public async Task CurrentFolderIsOpenedInExplorer()
    {
        await _viewModel.LoadFolderAsync(_root);

        await _actions.OpenCurrentFolderInExplorerAsync();

        Assert.Equal([$"folder {_root}"], _shell.Calls);
    }

    [Fact]
    public void PathsOfAllSelectedItemsAreCopiedLineByLine()
    {
        var first = CreateItem("a.jpg", isFolder: false);
        var second = CreateItem("b.jpg", isFolder: false);
        _viewModel.UpdateSelection([first, second]);

        _actions.CopySelectedPaths();

        Assert.Equal([$"copy {first.FilePath}{Environment.NewLine}{second.FilePath}"], _shell.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(COMException))]
    [InlineData(typeof(ArgumentException))]
    public async Task FailureToOpenGoogleMapsIsNotFatal(Type? failure)
    {
        await SelectPhotoWithLocationAsync();
        _shell.UriFailure = failure is null ? null : (Exception)Activator.CreateInstance(failure)!;

        await _actions.OpenSelectedLocationInGoogleMapsAsync();

        Assert.Equal(["uri https://www.google.com/maps?q=35.5,139.25"], _shell.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NothingIsLaunchedWithoutATarget(bool hasViewModel)
    {
        var actions = new FileBrowserShellActions(() => hasViewModel ? _viewModel : null, _shell);

        actions.ShowSelectedItemInExplorer();
        await actions.OpenCurrentFolderInExplorerAsync();
        actions.CopySelectedPaths();
        await actions.OpenSelectedLocationInGoogleMapsAsync();

        Assert.Empty(_shell.Calls);
    }

    private async Task SelectPhotoWithLocationAsync()
    {
        var item = CreateItem("a.jpg", isFolder: false);
        var profile = new ExifProfile();
        profile.SetValue(ExifTag.GPSLatitudeRef, "N");
        profile.SetValue(ExifTag.GPSLatitude, [new Rational(35, 1), new Rational(30, 1), new Rational(0, 1)]);
        profile.SetValue(ExifTag.GPSLongitudeRef, "E");
        profile.SetValue(ExifTag.GPSLongitude, [new Rational(139, 1), new Rational(15, 1), new Rational(0, 1)]);
        using (var image = new Image<Rgba32>(8, 8))
        {
            image.Metadata.ExifProfile = profile;
            await image.SaveAsync(item.FilePath).ConfigureAwait(true);
        }

        await _viewModel.Status.LoadMetadataAsync(item).ConfigureAwait(true);
    }

    private PhotoListItem CreateItem(string name, bool isFolder)
        => new(
            new PhotoItem(Path.Combine(_root, name), sizeBytes: 1, DateTimeOffset.UtcNow, isFolder, thumbnailPath: null, pixelWidth: null, pixelHeight: null),
            thumbnail: null,
            toolTipText: null,
            thumbnailKey: null);
}
