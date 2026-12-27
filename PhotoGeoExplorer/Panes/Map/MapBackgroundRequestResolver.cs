using System;
using System.Linq;
using System.Runtime.InteropServices;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 選ばれた背景と Mapbox のトークンの有無から、実際に表示する背景と、保存画像の背景の候補を決める
/// </summary>
internal sealed class MapBackgroundRequestResolver
{
    private readonly ISecretStore _secretStore;

    internal MapBackgroundRequestResolver(ISecretStore secretStore)
    {
        _secretStore = secretStore ?? throw new ArgumentNullException(nameof(secretStore));
    }

    /// <summary>
    /// 表示する背景の生成要求を決める。Mapbox の背景でもトークンがなければ、既定の背景で代替する
    /// </summary>
    /// <param name="requested">選ばれた背景</param>
    /// <param name="authenticationFailed">Mapbox の認証エラーの通知。任意のスレッドから呼ばれる</param>
    /// <param name="tryPostToUi">処理を UI スレッドへ渡す</param>
    /// <param name="notice">代替したときの注意書き。なければ空</param>
    internal MapBackgroundRequest Resolve(
        MapTileSourceType requested,
        Action authenticationFailed,
        Func<Action, bool> tryPostToUi,
        out string notice)
    {
        notice = string.Empty;
        if (!MapBackgroundCatalog.Get(requested).RequiresMapboxAccessToken)
        {
            return new MapBackgroundRequest(requested, UserAgentProvider.UserAgent, TryPostToUi: tryPostToUi);
        }

        var token = ReadMapboxAccessToken();
        if (token is null)
        {
            notice = LocalizationService.Format("MapStatus.MapboxTokenMissing", MapBackgroundCatalog.Default.DisplayName);
            return new MapBackgroundRequest(MapBackgroundCatalog.Default.Type, UserAgentProvider.UserAgent, TryPostToUi: tryPostToUi);
        }

        return new MapBackgroundRequest(requested, UserAgentProvider.UserAgent, token, authenticationFailed, tryPostToUi);
    }

    /// <summary>
    /// 保存画像の背景の候補。設定画面で選べる背景と、いま表示している背景（その要求をそのまま使う）
    /// </summary>
    internal MapImageBackgroundChoice[] CreateChoices(MapBackgroundRequest displayed, bool japanMapSourcesEnabled)
    {
        ArgumentNullException.ThrowIfNull(displayed);

        var token = ReadMapboxAccessToken();
        return MapBackgroundCatalog.All
            .Where(descriptor => descriptor.Type == displayed.SourceType
                || (MapBackgroundCatalog.IsListed(descriptor, japanMapSourcesEnabled)
                    && MapBackgroundCatalog.IsUsable(descriptor, token is not null)))
            .Select(descriptor => new MapImageBackgroundChoice(
                descriptor.DisplayName,
                descriptor.Type == displayed.SourceType
                    ? displayed
                    : new MapBackgroundRequest(
                        descriptor.Type,
                        UserAgentProvider.UserAgent,
                        descriptor.RequiresMapboxAccessToken ? token : null)))
            .ToArray();
    }

    private string? ReadMapboxAccessToken()
    {
        try
        {
            var token = _secretStore.Get(SecretKeys.MapboxAccessToken);
            return string.IsNullOrWhiteSpace(token) ? null : token;
        }
        catch (COMException ex)
        {
            AppLog.Error("Failed to read the Mapbox access token from the credential locker.", ex);
            return null;
        }
    }
}
