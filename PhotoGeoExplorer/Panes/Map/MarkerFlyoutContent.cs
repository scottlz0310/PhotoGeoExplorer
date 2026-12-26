using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// マーカーを押したときの吹き出しに出す文字列。<see langword="null"/> の項目は出さない
/// </summary>
internal sealed record MarkerFlyoutContent(string TakenAt, string? Camera, string? ShotDirection, string FileName, string? Resolution)
{
    /// <param name="fileName">写真のファイル名</param>
    /// <param name="resolutionText">写真の解像度。まだ読めていなければ空</param>
    /// <param name="metadata">写真のメタデータ</param>
    public static MarkerFlyoutContent Create(string fileName, string? resolutionText, PhotoMetadata metadata)
    {
        return new MarkerFlyoutContent(
            metadata.TakenAtText ?? "-",
            NullIfBlank(metadata.CameraSummary),
            metadata.ShotDirection is { } direction
                ? LocalizationService.Format(ShotDirectionText.ResourceKey(direction.Reference), ShotDirectionText.RoundDegrees(direction.Degrees))
                : null,
            fileName,
            NullIfBlank(resolutionText));
    }

    private static string? NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
