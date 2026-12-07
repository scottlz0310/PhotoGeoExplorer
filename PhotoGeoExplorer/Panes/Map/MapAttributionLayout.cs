using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 帰属表示の項目 1 件の位置。地図の右下の角からの距離で表す。
/// </summary>
/// <param name="LinkIndex"><see cref="MapBackgroundDescriptor.AttributionLinks"/> の添字</param>
/// <param name="Width">項目の幅（余白を含む）</param>
/// <param name="RightOffset">地図の右端から、項目の右端までの距離</param>
/// <param name="BottomOffset">地図の下端から、項目の下端までの距離</param>
internal readonly record struct MapAttributionPlacement(int LinkIndex, double Width, double RightOffset, double BottomOffset);

/// <summary>
/// 帰属表示の寸法（DIP）。地図に描く側と、地図に重ねる UI が帰属表示を避ける側で、同じ値を使う。
/// </summary>
internal static class MapAttributionLayout
{
    internal const double TextSize = 11;
    internal const double OuterMargin = 4;
    internal const double HorizontalPadding = 4;
    internal const double VerticalPadding = 2;

    /// <summary>
    /// 縦に積むときの、1 項目あたりの高さ（文字、上下の余白、項目の間隔）
    /// </summary>
    internal const double StackedLineHeight = TextSize + (2 * VerticalPadding) + 2;

    // 大きさは Mapbox 公式の帰属表示コントロール（88×23）に合わせる。ロゴの加工は認められていない。
    internal const double LogoWidth = 88;
    internal const double LogoHeight = 23;
    internal const double LogoMargin = 6;

    /// <summary>
    /// 地図の下端から、帰属表示（文言とロゴ）が使う高さ
    /// </summary>
    internal static double GetReservedHeight(MapBackgroundDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        var links = OuterMargin + (descriptor.AttributionRows.Count * StackedLineHeight);
        var logo = descriptor.ShowsMapboxLogo ? LogoHeight + (2 * LogoMargin) : 0;
        return Math.Max(links, logo);
    }

    /// <summary>
    /// 帰属表示の文言とロゴが、切れたり重なったりせずに収まる地図の大きさ（DIP）
    /// </summary>
    internal static (double Width, double Height) GetRequiredSize(MapBackgroundDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        var logoWidth = descriptor.ShowsMapboxLogo
            ? LogoWidth + (2 * LogoMargin)
            : 0;
        var width = logoWidth;
        var bottomOffset = OuterMargin;
        var linkIndex = descriptor.AttributionLinks.Count - 1;
        foreach (var rowLength in descriptor.AttributionRows.Reverse())
        {
            var rowWidth = 2 * OuterMargin;
            for (var item = 0; item < rowLength; item++, linkIndex--)
            {
                rowWidth += MeasureWidth(descriptor.AttributionLinks[linkIndex].Text);
            }

            // 左下のロゴと同じ高さにある行は、ロゴの右側に収める必要がある
            var besideLogo = bottomOffset < LogoMargin + LogoHeight;
            width = Math.Max(width, besideLogo ? rowWidth + logoWidth : rowWidth);
            bottomOffset += StackedLineHeight;
        }

        return (width, GetReservedHeight(descriptor));
    }

    /// <summary>
    /// 項目の高さ（文字と上下の余白）。行の間隔は <see cref="StackedLineHeight"/>。
    /// </summary>
    internal const double LinkHeight = TextSize + (2 * VerticalPadding);

    /// <summary>
    /// 項目を、下の行から、各行は右の項目から並べた位置。画面（Mapsui のウィジェット・自前の描画）が同じ配置を使う。
    /// </summary>
    /// <param name="descriptor">背景の定義</param>
    /// <param name="measureWidth">文言から項目の幅（余白を含む）を求める。既定は <see cref="MeasureWidth"/></param>
    internal static IReadOnlyList<MapAttributionPlacement> PlaceLinks(MapBackgroundDescriptor descriptor, Func<string, double>? measureWidth = null)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        measureWidth ??= MeasureWidth;
        var placements = new List<MapAttributionPlacement>(descriptor.AttributionLinks.Count);
        var bottomOffset = OuterMargin;
        var linkIndex = descriptor.AttributionLinks.Count - 1;
        foreach (var rowLength in descriptor.AttributionRows.Reverse())
        {
            var rightOffset = OuterMargin;
            for (var item = 0; item < rowLength; item++, linkIndex--)
            {
                var width = measureWidth(descriptor.AttributionLinks[linkIndex].Text);
                placements.Add(new MapAttributionPlacement(linkIndex, width, rightOffset, bottomOffset));
                rightOffset += width;
            }

            bottomOffset += StackedLineHeight;
        }

        return placements;
    }

    /// <summary>
    /// 項目が占める矩形を、表示面（左上が原点、論理ピクセル）上の座標で返す。
    /// </summary>
    internal static (double Left, double Top, double Right, double Bottom) GetLinkRect(MapAttributionPlacement placement, double viewWidth, double viewHeight)
    {
        var right = viewWidth - placement.RightOffset;
        var bottom = viewHeight - placement.BottomOffset;
        return (right - placement.Width, bottom - LinkHeight, right, bottom);
    }

    /// <summary>
    /// Mapbox のロゴが占める矩形を、表示面（左上が原点、論理ピクセル）上の座標で返す。左下の角に置く。
    /// </summary>
    internal static (double Left, double Top, double Right, double Bottom) GetLogoRect(double viewHeight)
        => (LogoMargin, viewHeight - LogoMargin - LogoHeight, LogoMargin + LogoWidth, viewHeight - LogoMargin);

    /// <summary>
    /// 文言から、項目の幅（左右の余白を含む）を求める。
    /// </summary>
    internal static double MeasureWidth(string text)
    {
        using var font = new SKFont(SKTypeface.Default, (float)TextSize);
        return Math.Ceiling(font.MeasureText(text)) + (HorizontalPadding * 2);
    }
}
