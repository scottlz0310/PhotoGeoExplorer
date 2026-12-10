namespace PhotoGeoExplorer.Models;

/// <summary>
/// 道路名の候補に使う名前の言語。UI の言語に合わせる
/// </summary>
internal enum RoadNameLanguage
{
    /// <summary>日本語（<c>name:ja</c> → <c>name</c>）</summary>
    Japanese,

    /// <summary>英語（<c>name:en</c> → ローマ字表記の <c>name:latin</c> → <c>name</c>）。地図の地名と同じ順</summary>
    English
}
