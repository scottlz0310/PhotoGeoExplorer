using PhotoGeoExplorer.Models;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 地図の描画エンジン。表示面・背景・表示用のコントロールは、同じエンジンが作ったものだけを組み合わせて使う（#389）。
/// </summary>
internal interface IMapEngine
{
    /// <summary>表示面を作る。呼び出し側が破棄する。</summary>
    IMapSurface CreateSurface();

    /// <summary>背景を作る。呼び出し側が破棄する。</summary>
    /// <param name="background">背景の生成要求</param>
    /// <param name="tileCacheRootDirectory">タイルのキャッシュのルート。背景ごとのディレクトリをこの下に置く</param>
    IMapBackground CreateBackground(MapBackgroundRequest background, string tileCacheRootDirectory);

    /// <summary>地図画像の保存（PNG）のためのエクスポーターを作る。表示中の地図と背景には触らない。呼び出し側が破棄する。</summary>
    /// <param name="tileCacheRootDirectory">タイルのキャッシュのルート。背景ごとのディレクトリをこの下に置く</param>
    IMapImageExporter CreateImageExporter(string tileCacheRootDirectory);

    /// <summary>表示用のコントロールを作る。</summary>
    IMapView CreateView();
}
