using System.Runtime.InteropServices;

namespace PhotoGeoExplorer.Services;

internal static class SecretStoreExtensions
{
    /// <summary>
    /// 保存済みの Mapbox のアクセストークンを読む
    /// </summary>
    /// <param name="secretStore">読み取り元</param>
    /// <param name="token">使えるトークン。未保存、空白だけ、読み取りの失敗では <see langword="null"/></param>
    /// <returns>保存先を読めたか。失敗はログに残す</returns>
    internal static bool TryReadMapboxAccessToken(this ISecretStore secretStore, out string? token)
    {
        try
        {
            var stored = secretStore.Get(SecretKeys.MapboxAccessToken);
            token = string.IsNullOrWhiteSpace(stored) ? null : stored;
            return true;
        }
        catch (COMException ex)
        {
            AppLog.Error("Failed to read the Mapbox access token from the credential locker.", ex);
            token = null;
            return false;
        }
    }
}
