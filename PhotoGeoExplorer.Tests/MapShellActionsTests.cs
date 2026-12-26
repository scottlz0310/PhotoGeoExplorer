using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.State;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class MapShellActionsTests
{
    private static readonly PhotoMetadata Located = new(null, null, null, 35.5, 139.25);

    private readonly FakeShellLauncher _shell = new();
    private readonly List<(string Message, InfoBarSeverity Severity)> _notifications = [];
    private readonly MapPaneViewModel _viewModel;
    private readonly MapShellActions _actions;

    public MapShellActionsTests()
    {
        var workspace = new WorkspaceState();
        workspace.NotificationRequested += (_, args) => _notifications.Add((args.Message, args.Severity));
        _viewModel = new MapPaneViewModel(new MapPaneService(), workspace);
        _actions = new MapShellActions(() => _viewModel, _shell);
    }

    [Fact]
    public async Task CoordinatesInTheHeaderAreCopied()
    {
        await _viewModel.LocationInfo.SetLocationAsync(35.5, 139.25);
        var coordinates = _viewModel.LocationInfo.CoordinatesText;

        _actions.CopyCoordinates();

        Assert.NotEmpty(coordinates);
        Assert.Equal([$"copy {coordinates}"], _shell.Calls);
        Assert.Equal(($"{LocalizationService.GetString("Message.CoordinatesCopied")} {coordinates}", InfoBarSeverity.Success), Assert.Single(_notifications));
    }

    [Fact]
    public async Task FailureToCopyIsReported()
    {
        await _viewModel.LocationInfo.SetLocationAsync(35.5, 139.25);
        _shell.CopyFailure = Marshal.GetExceptionForHR(unchecked((int)0x800401D0));

        _actions.CopyCoordinates();

        Assert.Equal((LocalizationService.GetString("Message.CoordinatesCopyFailed"), InfoBarSeverity.Error), Assert.Single(_notifications));
    }

    [Fact]
    public async Task ThePhotoLocationIsOpenedInGoogleMaps()
    {
        await _actions.OpenInGoogleMapsAsync(Located);

        Assert.Equal(["uri https://www.google.com/maps?q=35.5,139.25"], _shell.Calls);
        Assert.Empty(_notifications);
    }

    [Theory]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(COMException))]
    [InlineData(typeof(ArgumentException))]
    public async Task FailureToOpenTheBrowserIsReported(Type failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        _shell.UriFailure = (Exception)Activator.CreateInstance(failure)!;

        await _actions.OpenInGoogleMapsAsync(Located);
        await new MapShellActions(() => null, _shell).OpenInGoogleMapsAsync(Located);

        Assert.Equal((LocalizationService.GetString("Message.LaunchBrowserFailed"), InfoBarSeverity.Error), Assert.Single(_notifications));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NothingIsLaunchedWithoutALocation(bool hasViewModel)
    {
        var actions = new MapShellActions(() => hasViewModel ? _viewModel : null, _shell);

        actions.CopyCoordinates();
        await actions.OpenInGoogleMapsAsync(null);

        Assert.Empty(_shell.Calls);
        Assert.Empty(_notifications);
    }

    [Fact]
    public void TheDependenciesAreRequired()
    {
        Assert.Throws<ArgumentNullException>(() => new MapShellActions(null!, _shell));
        Assert.Throws<ArgumentNullException>(() => new MapShellActions(() => _viewModel, null!));
    }
}
