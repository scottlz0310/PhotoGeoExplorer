using System;
using PhotoGeoExplorer.Panes.Map.MapsuiAdapter;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// このプロセスが使う地図の描画エンジン。サービス（表示面・背景の生成）と画面（表示用のコントロール）が、同じエンジンを使うための 1 か所。
/// </summary>
/// <remarks>
/// 既定は自前（Skia）。撤去前の比較と切り分けのため、環境変数 <see cref="EngineVariable"/> を <c>mapsui</c> にしたときだけ Mapsui を使う（#389）。
/// Mapsui を撤去するときに、この選択ごと削除する。
/// </remarks>
internal static class MapEngines
{
    /// <summary>撤去前の Mapsui へ戻す開発用の環境変数。<c>mapsui</c> のときだけ有効。</summary>
    internal const string EngineVariable = "PHOTO_GEO_EXPLORER_MAP_ENGINE";

    internal static IMapEngine Current { get; } = Resolve();

    /// <summary>環境変数から、使うエンジンを決める。未設定・<c>mapsui</c> 以外の値は自前（Skia）。</summary>
    internal static IMapEngine Resolve(Func<string, string?>? getEnvironmentVariable = null)
        => string.Equals((getEnvironmentVariable ?? Environment.GetEnvironmentVariable)(EngineVariable), "mapsui", StringComparison.OrdinalIgnoreCase)
            ? new MapsuiMapEngine()
            : new SkiaMapEngine();
}
