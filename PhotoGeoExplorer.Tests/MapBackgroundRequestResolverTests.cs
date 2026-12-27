using System;
using System.Linq;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public class MapBackgroundRequestResolverTests
{
    private const string Token = "pk.stored-token";
    private static readonly Action AuthenticationFailed = () => { };
    private static readonly Func<Action, bool> TryPostToUi = _ => true;

    [Fact]
    public void ConstructorThrowsWhenSecretStoreIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => new MapBackgroundRequestResolver(null!));
    }

    [Theory]
    [InlineData(MapTileSourceType.OpenStreetMap)]
    [InlineData(MapTileSourceType.OpenFreeMapVector)]
    [InlineData(MapTileSourceType.GsiPale)]
    internal void ResolveUsesTheRequestedBackgroundWithoutTheToken(MapTileSourceType requested)
    {
        var request = CreateResolver(Token).Resolve(requested, AuthenticationFailed, TryPostToUi, out var notice);

        Assert.Equal(new MapBackgroundRequest(requested, UserAgentProvider.UserAgent, TryPostToUi: TryPostToUi), request);
        Assert.Equal(string.Empty, notice);
    }

    [Theory]
    [InlineData(MapTileSourceType.MapboxSatellite)]
    [InlineData(MapTileSourceType.MapboxSatelliteRoads)]
    internal void ResolvePassesTheTokenAndTheFailureCallbackToMapbox(MapTileSourceType requested)
    {
        var request = CreateResolver(Token).Resolve(requested, AuthenticationFailed, TryPostToUi, out var notice);

        Assert.Equal(
            new MapBackgroundRequest(requested, UserAgentProvider.UserAgent, Token, AuthenticationFailed, TryPostToUi),
            request);
        Assert.Equal(string.Empty, notice);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("   ", false)]
    [InlineData(Token, true)]
    public void ResolveFallsBackToTheDefaultBackgroundWithoutAUsableToken(string? token, bool storeFails)
    {
        var request = CreateResolver(token, storeFails)
            .Resolve(MapTileSourceType.MapboxSatellite, AuthenticationFailed, TryPostToUi, out var notice);

        Assert.Equal(
            new MapBackgroundRequest(MapBackgroundCatalog.Default.Type, UserAgentProvider.UserAgent, TryPostToUi: TryPostToUi),
            request);
        Assert.Equal(
            LocalizationService.Format("MapStatus.MapboxTokenMissing", MapBackgroundCatalog.Default.DisplayName),
            notice);
    }

    [Theory]
    [InlineData(null, false, false)]
    [InlineData(Token, false, true)]
    [InlineData(Token, true, false)]
    public void CreateChoicesOffersMapboxOnlyWithAUsableToken(string? token, bool storeFails, bool expected)
    {
        var displayed = new MapBackgroundRequest(MapTileSourceType.OpenStreetMap, UserAgentProvider.UserAgent);

        var choices = CreateResolver(token, storeFails).CreateChoices(displayed, japanMapSourcesEnabled: false);

        var mapbox = choices.Where(choice => MapBackgroundCatalog.Get(choice.Request.SourceType).RequiresMapboxAccessToken).ToArray();
        Assert.Equal(expected, mapbox.Length > 0);
        Assert.All(mapbox, choice => Assert.Equal(Token, choice.Request.MapboxAccessToken));
        Assert.All(choices.Except(mapbox), choice => Assert.Null(choice.Request.MapboxAccessToken));
    }

    [Fact]
    public void CreateChoicesKeepsTheDisplayedRequestEvenWhenItIsNoLongerSelectable()
    {
        // 表示した後にトークンが消え、国内向けの背景が無効になっても、いまの表示は候補に残す
        var displayed = new MapBackgroundRequest(MapTileSourceType.MapboxSatellite, UserAgentProvider.UserAgent, Token);
        var japanese = new MapBackgroundRequest(MapTileSourceType.GsiPale, UserAgentProvider.UserAgent);
        var resolver = CreateResolver(token: null);

        Assert.Same(displayed, Assert.Single(
            resolver.CreateChoices(displayed, japanMapSourcesEnabled: false),
            choice => choice.Request.SourceType == displayed.SourceType).Request);
        Assert.Same(japanese, Assert.Single(
            resolver.CreateChoices(japanese, japanMapSourcesEnabled: false),
            choice => MapBackgroundCatalog.Get(choice.Request.SourceType).RequiresJapanMapSources).Request);
    }

    private static MapBackgroundRequestResolver CreateResolver(string? token, bool storeFails = false)
    {
        var secretStore = new InMemorySecretStore();
        if (token is not null)
        {
            secretStore.Set(SecretKeys.MapboxAccessToken, token);
        }

        if (storeFails)
        {
            secretStore.FailWithVaultError();
        }

        return new MapBackgroundRequestResolver(secretStore);
    }
}
