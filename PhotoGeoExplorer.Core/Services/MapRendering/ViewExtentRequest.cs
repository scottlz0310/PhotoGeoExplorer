using System.Diagnostics.CodeAnalysis;

namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// 表示範囲 1 枚分の描画要求。不変のスナップショットで、どのスレッドへ渡しても安全。
/// 地図の視点（<c>Viewport</c>）は描画の間に動くため、描画側は視点ではなく必ずこのスナップショットだけを見る。
/// </summary>
internal sealed class ViewExtentRequest
{
    private ViewExtentRequest(MapViewState view, double pixelDensity, string sourceKey)
    {
        View = view;
        PixelDensity = pixelDensity;
        SourceKey = sourceKey;
        Extent = GeoExtent.FromView(view);
        ImageWidth = (int)Math.Round(view.WidthDip * pixelDensity);
        ImageHeight = (int)Math.Round(view.HeightDip * pixelDensity);
    }

    /// <summary>描く視点。</summary>
    public MapViewState View { get; }

    public double CenterX => View.CenterX;

    public double CenterY => View.CenterY;

    /// <summary>表示解像度（m/論理ピクセル）。</summary>
    public double Resolution => View.Resolution;

    /// <summary>画面サイズ（論理ピクセル）。</summary>
    public double WidthDip => View.WidthDip;

    public double HeightDip => View.HeightDip;

    /// <summary>DPI 倍率（物理ピクセル／論理ピクセル）。</summary>
    public double PixelDensity { get; }

    /// <summary>
    /// 描画元とスタイルの識別子。値が違う要求どうしは互換でなく、片方の結果をもう片方の代わりに表示できない。
    /// </summary>
    public string SourceKey { get; }

    /// <summary>画像が覆う地理範囲を囲む矩形。地図が回っているときや傾いているときは、画像より広い。</summary>
    public GeoExtent Extent { get; }

    /// <summary>描く画像の物理ピクセル寸法。</summary>
    public int ImageWidth { get; }

    public int ImageHeight { get; }

    /// <summary>
    /// 描画可能な要求を作る。視点のサイズが未確定（0 や非数）のときは作らず false を返す。
    /// 表示面はサイズ確定前にも視点変更を通知し得るため、通知側で例外にしないよう作成の失敗を戻り値で表す。
    /// </summary>
    public static bool TryCreate(
        MapViewState view,
        double pixelDensity,
        string sourceKey,
        [NotNullWhen(true)] out ViewExtentRequest? request)
    {
        ArgumentNullException.ThrowIfNull(sourceKey);

        request = null;
        if (!view.HasSize
            || !double.IsFinite(view.CenterX)
            || !double.IsFinite(view.CenterY)
            || !double.IsFinite(view.Bearing)
            || !double.IsFinite(view.Pitch)
            || !IsPositive(view.Resolution)
            || !IsPositive(view.WidthDip)
            || !IsPositive(view.HeightDip)
            || !IsPositive(pixelDensity))
        {
            return false;
        }

        var candidate = new ViewExtentRequest(view, pixelDensity, sourceKey);
        if (candidate.ImageWidth <= 0 || candidate.ImageHeight <= 0)
        {
            return false;
        }

        request = candidate;
        return true;
    }

    /// <summary>描画元・スタイルが同じで、結果を互いの代わりに使えるか。</summary>
    public bool IsCompatibleWith(ViewExtentRequest other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return string.Equals(SourceKey, other.SourceKey, StringComparison.Ordinal);
    }

    /// <summary>描画元・視点（中心・解像度・画面サイズ・向き・傾き）・画素密度がすべて同じか。同じなら、同じ画像になる要求。</summary>
    public bool HasSameView(ViewExtentRequest other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return View == other.View
            && PixelDensity == other.PixelDensity
            && IsCompatibleWith(other);
    }

    private static bool IsPositive(double value) => double.IsFinite(value) && value > 0;
}
