using System;
using PhotoGeoExplorer.Panes.Map.MapsuiAdapter;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// このプロセスが使う地図の描画エンジン。サービス（表示面・背景の生成）と画面（表示用のコントロール）が、同じエンジンを使うための 1 か所。
/// </summary>
/// <remarks>
/// 既定は Mapsui。自前（Skia）のエンジンは開発中のため、環境変数 <see cref="EngineVariable"/> を <c>skia</c> にしたときだけ使う（#389）。
/// Mapsui を撤去して切り替えを終えたら、この選択ごと削除する。
/// </remarks>
internal static class MapEngines
{
    /// <summary>自前（Skia）のエンジンへ切り替える開発用の環境変数。<c>skia</c> のときだけ有効。</summary>
    internal const string EngineVariable = "PHOTO_GEO_EXPLORER_MAP_ENGINE";

    internal static IMapEngine Current { get; } = Resolve();

    /// <summary>環境変数から、使うエンジンを決める。未設定・<c>skia</c> 以外の値は Mapsui。</summary>
    internal static IMapEngine Resolve(Func<string, string?>? getEnvironmentVariable = null)
        => string.Equals((getEnvironmentVariable ?? Environment.GetEnvironmentVariable)(EngineVariable), "skia", StringComparison.OrdinalIgnoreCase)
            ? new SkiaMapEngine()
            : new MapsuiMapEngine();
}
