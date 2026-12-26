using System;
using System.Threading.Tasks;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// フォルダーや URI を既定のアプリで開く処理と、クリップボードへの書き込みを OS に頼む窓口
/// </summary>
internal interface IShellLauncher
{
    /// <returns>開けたら <see langword="true"/></returns>
    Task<bool> OpenFolderAsync(string folderPath);

    /// <returns>開けたら <see langword="true"/></returns>
    Task<bool> OpenUriAsync(Uri uri);

    /// <summary>
    /// 項目のあるフォルダーをエクスプローラーで開き、その項目を選ぶ
    /// </summary>
    void ShowInExplorer(string itemPath);

    void CopyText(string text);
}
