using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// マーカーを押したときの吹き出しに出す文字列。<see langword="null"/> の項目は出さない
/// </summary>
internal sealed record MarkerFlyoutContent(string TakenAt, string? Camera, string? ShotDirection, string FileName, string? Resolution)
{
    public static MarkerFlyoutContent Create(PhotoItem photo, PhotoMetadata metadata)
    {
        return new MarkerFlyoutContent(
            metadata.TakenAtText ?? "-",
            NullIfBlank(metadata.CameraSummary),
            metadata.ShotDirection is { } direction
                ? LocalizationService.Format(ShotDirectionText.ResourceKey(direction.Reference), ShotDirectionText.RoundDegrees(direction.Degrees))
                : null,
            photo.FileName,
            NullIfBlank(photo.ResolutionText));
    }

    private static string? NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
