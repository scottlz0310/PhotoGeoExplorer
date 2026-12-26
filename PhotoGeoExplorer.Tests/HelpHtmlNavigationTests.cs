using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using PhotoGeoExplorer.Services;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class HelpHtmlNavigationTests
{
    private static readonly Uri LocalHelp = new("file:///C:/App/wwwroot/help/index.html");
    private static readonly Uri Site = new("https://example.com/");
    private static readonly Uri SiteHelp = new("https://example.com/help/index.html");

    private readonly FakeShellLauncher _shell = new();
    private readonly List<(string Message, InfoBarSeverity Severity)> _notifications = [];

    [Theory]
    [InlineData("https://example.com/privacy-policy", null)]
    [InlineData("HTTPS://EXAMPLE.COM/help/", null)]
    [InlineData("https://www.mapbox.com/pricing", "https://www.mapbox.com/pricing")]
    [InlineData("http://example.com/help/", "http://example.com/help/")]
    [InlineData("https://example.com:8443/help/", "https://example.com:8443/help/")]
    [InlineData("file:///C:/App/wwwroot/help/index.html", null)]
    [InlineData("mailto:someone@example.com", null)]
    [InlineData("about:blank", null)]
    [InlineData("#privacy", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void OnlyWebPagesOutsideTheHelpSiteOpenInTheBrowser(string? link, string? opened)
    {
        var navigation = CreateNavigation();
        navigation.Start(LocalHelp, Site);

        Assert.Equal(opened is not null, navigation.TryOpenInBrowser(link));
        AssertOpened(opened);
    }

    [Theory]
    [InlineData("https://example.com/help/index.html", "https://example.com/help/index.html")]
    [InlineData("https://other.example/privacy-policy", "https://example.com/privacy-policy")]
    public void EveryWebPageOpensInTheBrowserFromTheLocalHelp(string link, string opened)
    {
        var navigation = CreateNavigation();
        navigation.Start(LocalHelp, null);

        Assert.True(navigation.TryOpenInBrowser(link));
        AssertOpened(opened);
    }

    [Fact]
    public void PrivacyPolicyKeepsItsLinkWithoutAnExternalSite()
    {
        var navigation = CreateNavigation(externalSite: null);
        navigation.Start(LocalHelp, null);

        Assert.True(navigation.TryOpenInBrowser("https://other.example/privacy-policy"));
        AssertOpened("https://other.example/privacy-policy");
    }

    [Theory]
    [InlineData("https://example.com/help/", true, "https://example.com/help/", null)]
    [InlineData("https://www.mapbox.com/pricing", true, null, "https://www.mapbox.com/pricing")]
    [InlineData("file:///C:/other.html", false, null, null)]
    [InlineData(null, false, null, null)]
    public void NewWindowLinksStayInTheHelpWindowOrGoToTheBrowser(string? link, bool handled, string? inside, string? opened)
    {
        var navigation = CreateNavigation();
        navigation.Start(LocalHelp, Site);

        Assert.Equal(handled, navigation.TryHandleNewWindow(link, out var insideUri));
        Assert.Equal(inside, insideUri?.AbsoluteUri);
        AssertOpened(opened);
    }

    [Fact]
    public void FailureOfTheExternalPageFallsBackToTheLocalHelpOnce()
    {
        var navigation = CreateNavigation();
        navigation.Start(LocalHelp, Site);

        Assert.Equal(LocalHelp, navigation.GetFallbackAfterFailure(SiteHelp));
        Assert.Null(navigation.GetFallbackAfterFailure(SiteHelp));
        Assert.True(navigation.TryOpenInBrowser(SiteHelp.AbsoluteUri));
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void FailureWithoutAnotherPageDoesNotFallBack(bool hasLocalHelp, bool hasSite, bool hasFailedPage)
    {
        var navigation = CreateNavigation();
        navigation.Start(hasLocalHelp ? LocalHelp : null, hasSite ? Site : null);

        Assert.Null(navigation.GetFallbackAfterFailure(hasFailedPage ? SiteHelp : null));
    }

    [Fact]
    public void FailureOfTheLocalHelpDoesNotFallBackToItself()
    {
        var navigation = CreateNavigation();
        navigation.Start(LocalHelp, Site);

        Assert.Null(navigation.GetFallbackAfterFailure(LocalHelp));
    }

    [Fact]
    public void ResetForgetsTheSite()
    {
        var navigation = CreateNavigation();
        navigation.Start(LocalHelp, Site);

        navigation.Reset();

        Assert.Null(navigation.GetFallbackAfterFailure(SiteHelp));
        Assert.True(navigation.TryOpenInBrowser(SiteHelp.AbsoluteUri));
    }

    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(COMException))]
    [InlineData(typeof(ArgumentException))]
    public void FailureToOpenTheBrowserIsNotified(Type exceptionType)
    {
        _shell.Failure = (Exception)Activator.CreateInstance(exceptionType, "test")!;

        Assert.True(CreateNavigation().TryOpenInBrowser("https://www.mapbox.com/pricing"));

        Assert.Equal([(LocalizationService.GetString("Message.LaunchBrowserFailed"), InfoBarSeverity.Error)], _notifications);
    }

    private HelpHtmlNavigation CreateNavigation(string? externalSite = "https://example.com")
        => new(() => externalSite, (message, severity) => _notifications.Add((message, severity)), _shell);

    private void AssertOpened(string? expected)
    {
        Assert.Equal(expected is null ? [] : [expected], _shell.Opened);
        Assert.Empty(_notifications);
    }

    private sealed class FakeShellLauncher : IShellLauncher
    {
        public List<string> Opened { get; } = [];

        public Exception? Failure { get; set; }

        public Task<bool> OpenUriAsync(Uri uri)
        {
            Opened.Add(uri.AbsoluteUri);
            return Failure is null ? Task.FromResult(true) : Task.FromException<bool>(Failure);
        }

        public Task<bool> OpenFolderAsync(string folderPath) => throw new NotSupportedException();

        public void ShowInExplorer(string itemPath) => throw new NotSupportedException();

        public void CopyText(string text) => throw new NotSupportedException();
    }
}
