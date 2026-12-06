using PhotoGeoExplorer.Panes.Map.MapsuiAdapter;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// このプロセスが使う地図の描画エンジン。サービス（表示面・背景の生成）と画面（表示用のコントロール）が、同じエンジンを使うための 1 か所。
/// </summary>
internal static class MapEngines
{
    internal static IMapEngine Current { get; } = new MapsuiMapEngine();
}
