using System.IO;
using SkiaSharp;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// ラスタのタイルの画像を、最後の画素まで復号する。画面表示と保存画像で、同じ基準（途中で切れた画像は壊れているとみなす）にする。
/// </summary>
internal static class TileImageDecoder
{
    /// <summary>
    /// 復号した画素を返す。最後の画素まで復号できない（途中で切れている・壊れている）ときは <see langword="null"/>。
    /// </summary>
    /// <remarks>
    /// <see cref="SKImage.FromEncodedData(SKData)"/> は遅延復号で、ヘッダーだけ読める途中で切れた PNG でも寸法つきの画像を返しうる。
    /// そのため、<see cref="SKCodec.GetPixels(SKImageInfo, System.IntPtr)"/> が完全な成功（<see cref="SKCodecResult.Success"/>）を返すことまで確認する。
    /// </remarks>
    internal static SKBitmap? Decode(byte[] data)
    {
        using var stream = new MemoryStream(data, writable: false);
        using var codec = SKCodec.Create(stream, out var codecResult);
        if (codecResult != SKCodecResult.Success || codec.Info.Width <= 0 || codec.Info.Height <= 0)
        {
            return null;
        }

        var decodeInfo = new SKImageInfo(
            codec.Info.Width,
            codec.Info.Height,
            SKColorType.Rgba8888,
            SKAlphaType.Premul);
        var bitmap = new SKBitmap(decodeInfo);
        if (codec.GetPixels(decodeInfo, bitmap.GetPixels()) == SKCodecResult.Success)
        {
            return bitmap;
        }

        bitmap.Dispose();
        return null;
    }
}
