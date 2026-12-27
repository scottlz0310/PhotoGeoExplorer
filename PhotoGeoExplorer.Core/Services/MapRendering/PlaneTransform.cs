using System.Collections.Generic;

namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>平面から平面への射影変換（3 行 3 列。位置は列ベクトルで掛ける）。傾いた地図の地面や、そこへ置く画像の変形に使う。</summary>
internal readonly record struct PlaneTransform(
    double M11, double M12, double M13,
    double M21, double M22, double M23,
    double M31, double M32, double M33)
{
    // 奥行きがこれより小さい所は、カメラの後ろか、すぐ手前。画面に写る地面の奥行きは、傾きの上限でも 0.7 以上ある
    private const double MinDepth = 0.1;

    internal static PlaneTransform Translation(double x, double y) => new(1, 0, x, 0, 1, y, 0, 0, 1);

    internal static PlaneTransform Scaling(double scale) => new(scale, 0, 0, 0, scale, 0, 0, 0, 1);

    /// <summary><paramref name="right"/> を先に、<paramref name="left"/> を後に適用する変換。</summary>
    public static PlaneTransform operator *(PlaneTransform left, PlaneTransform right) => new(
        (left.M11 * right.M11) + (left.M12 * right.M21) + (left.M13 * right.M31),
        (left.M11 * right.M12) + (left.M12 * right.M22) + (left.M13 * right.M32),
        (left.M11 * right.M13) + (left.M12 * right.M23) + (left.M13 * right.M33),
        (left.M21 * right.M11) + (left.M22 * right.M21) + (left.M23 * right.M31),
        (left.M21 * right.M12) + (left.M22 * right.M22) + (left.M23 * right.M32),
        (left.M21 * right.M13) + (left.M22 * right.M23) + (left.M23 * right.M33),
        (left.M31 * right.M11) + (left.M32 * right.M21) + (left.M33 * right.M31),
        (left.M31 * right.M12) + (left.M32 * right.M22) + (left.M33 * right.M32),
        (left.M31 * right.M13) + (left.M32 * right.M23) + (left.M33 * right.M33));

    /// <summary>逆変換。右下の値が 1 になるように揃える。</summary>
    internal PlaneTransform Invert()
    {
        var a = (M22 * M33) - (M23 * M32);
        var b = (M23 * M31) - (M21 * M33);
        var c = (M21 * M32) - (M22 * M31);
        var scale = 1 / ((M11 * M22) - (M12 * M21));
        return new PlaneTransform(
            a * scale, ((M13 * M32) - (M12 * M33)) * scale, ((M12 * M23) - (M13 * M22)) * scale,
            b * scale, ((M11 * M33) - (M13 * M31)) * scale, ((M13 * M21) - (M11 * M23)) * scale,
            c * scale, ((M12 * M31) - (M11 * M32)) * scale, 1);
    }

    /// <summary>位置を変換する。奥行きが正でない位置は、カメラより後ろにあって写らない。</summary>
    internal (double X, double Y, double Depth) Map(double x, double y)
    {
        var depth = (M31 * x) + (M32 * y) + M33;
        return (((M11 * x) + (M12 * y) + M13) / depth, ((M21 * x) + (M22 * y) + M23) / depth, depth);
    }

    /// <summary>
    /// 閉じた輪を変換する。カメラの後ろへ回る部分は切り落とす（切り口は画面の外の遠くへ写る）。全体が後ろなら空。
    /// </summary>
    /// <remarks>
    /// 輪をそのまま Skia に変換させると、後ろへ出ていく輪と後ろから入ってくる輪が 1 つのパスにあるとき、両者をつないで関係のない所を塗る。
    /// </remarks>
    internal List<WorldPoint> MapRing(IReadOnlyList<WorldPoint> ring)
    {
        var mapped = new List<WorldPoint>(ring.Count);
        var previous = ring[^1];
        var previousDepth = DepthAt(previous);
        foreach (var current in ring)
        {
            var depth = DepthAt(current);
            if (previousDepth >= MinDepth != depth >= MinDepth)
            {
                var t = (previousDepth - MinDepth) / (previousDepth - depth);
                mapped.Add(MapPoint(previous.X + ((current.X - previous.X) * t), previous.Y + ((current.Y - previous.Y) * t)));
            }

            if (depth >= MinDepth)
            {
                mapped.Add(MapPoint(current.X, current.Y));
            }

            previous = current;
            previousDepth = depth;
        }

        return mapped;
    }

    private WorldPoint MapPoint(double x, double y)
    {
        var (mappedX, mappedY, _) = Map(x, y);
        return new WorldPoint(mappedX, mappedY);
    }

    private double DepthAt(WorldPoint point) => (M31 * point.X) + (M32 * point.Y) + M33;
}
