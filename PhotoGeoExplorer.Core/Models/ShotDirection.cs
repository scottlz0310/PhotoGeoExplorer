using System;

namespace PhotoGeoExplorer.Models;

/// <summary>撮影方向の基準（EXIF の GPSImgDirectionRef）。</summary>
internal enum ShotDirectionReference
{
    Unknown = 0,
    TrueNorth = 1,
    MagneticNorth = 2
}

/// <summary>
/// 撮影方向と画角。
/// </summary>
/// <param name="Degrees">北を 0 度とした時計回りの向き（0 以上 360 未満）。磁北基準の値は補正しない</param>
/// <param name="Reference">向きの基準</param>
/// <param name="HorizontalFieldOfViewDegrees">見えている画像の横方向の画角（度）</param>
internal sealed record ShotDirection(
    double Degrees,
    ShotDirectionReference Reference,
    double HorizontalFieldOfViewDegrees)
{
    /// <summary>焦点距離や画像の寸法が分からないときの画角（度）。</summary>
    internal const double DefaultFieldOfViewDegrees = 60;

    // 35 mm 判（36 x 24 mm）の対角線。35 mm 換算の焦点距離は対角の画角を基準にする
    private static readonly double FilmDiagonal = Math.Sqrt((36 * 36) + (24 * 24));

    /// <summary>
    /// 35 mm 換算の焦点距離と画像の寸法から、見えている画像の横方向の画角を返す。
    /// </summary>
    /// <param name="focalLength35">35 mm 換算の焦点距離（mm）</param>
    /// <param name="pixelWidth">保存されている画像の幅</param>
    /// <param name="pixelHeight">保存されている画像の高さ</param>
    /// <param name="orientation">EXIF の Orientation。5〜8 は表示で幅と高さが入れ替わる</param>
    internal static double HorizontalFieldOfView(int? focalLength35, int? pixelWidth, int? pixelHeight, int? orientation)
    {
        if (focalLength35 is not > 0 || pixelWidth is not > 0 || pixelHeight is not > 0)
        {
            return DefaultFieldOfViewDegrees;
        }

        var displayedWidth = orientation is >= 5 and <= 8 ? pixelHeight.Value : pixelWidth.Value;
        var diagonal = Math.Sqrt(((double)pixelWidth.Value * pixelWidth.Value) + ((double)pixelHeight.Value * pixelHeight.Value));
        var filmWidth = FilmDiagonal * displayedWidth / diagonal;
        return 2 * Math.Atan(filmWidth / (2.0 * focalLength35.Value)) * 180 / Math.PI;
    }
}
