using System;
using System.IO;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;
using PhotoMapStudio.Rendering;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// ベクターで描く背景（OpenFreeMap の通常・道路名優先・航空写真に重ねる道路）の描画器を作る。
/// </summary>
internal static class VectorTileRendererFactory
{
    /// <summary>
    /// ベクターで描く部分のタイルの配信元。タイルのキャッシュの置き場も、この名前にする。
    /// 合成の背景と道路名優先の背景は、描き方だけが違うので、OpenFreeMap のタイルとキャッシュを共有する
    /// </summary>
    internal static MapTileSourceType GetVectorTileSource(MapTileSourceType type)
    {
        var descriptor = MapBackgroundCatalog.Get(type);
        return descriptor.Kind == MapBackgroundKind.Composite || descriptor.RoadNamePriority ? MapTileSourceType.OpenFreeMapVector : type;
    }

    /// <summary>
    /// 描画器を作る。合成の背景なら、背景を透明にして道路だけを描く。呼び出し側（背景）が破棄する。
    /// </summary>
    /// <param name="background">背景の生成要求</param>
    /// <param name="tileCacheRootDirectory">
    /// タイルのキャッシュのルート。ラスタと同じく、この下に背景ごとのディレクトリを置く（形式はラスタと別なので混ざらない）
    /// </param>
    internal static TileVectorMapRenderer Create(MapBackgroundRequest background, string tileCacheRootDirectory)
    {
        ArgumentNullException.ThrowIfNull(background);
        ArgumentException.ThrowIfNullOrWhiteSpace(tileCacheRootDirectory);

        var descriptor = MapBackgroundCatalog.Get(background.SourceType);
        var tileSource = GetVectorTileSource(background.SourceType);
        return new TileVectorMapRenderer(
            Path.Combine(tileCacheRootDirectory, tileSource.ToString()),
            background.UserAgent,
            sourceType: tileSource,
            roadOverlay: descriptor.Kind == MapBackgroundKind.Composite,
            roadNamePriority: descriptor.RoadNamePriority,
            labelLanguage: ResolveLabelLanguage(LocalizationService.GetString("MapLabelLanguage")));
    }

    /// <summary>
    /// 地名・道路名の言語。表示中の UI の文字列（<c>MapLabelLanguage</c>）から決めるので、言語の設定や
    /// 対応していない OS の言語でのフォールバックを含めて、画面の言語と一致する。日本語の UI 以外は英語にする
    /// </summary>
    internal static OpenMapTilesLabelLanguage ResolveLabelLanguage(string resourceValue)
        => string.Equals(resourceValue, "ja", StringComparison.Ordinal)
            ? OpenMapTilesLabelLanguage.Japanese
            : OpenMapTilesLabelLanguage.English;

    /// <summary>道路名の候補（地図の見出し・書き出し）の言語。地図の地名・道路名と同じ決め方にする</summary>
    internal static RoadNameLanguage ResolveRoadNameLanguage(string resourceValue)
        => ResolveLabelLanguage(resourceValue) == OpenMapTilesLabelLanguage.Japanese
            ? RoadNameLanguage.Japanese
            : RoadNameLanguage.English;
}
