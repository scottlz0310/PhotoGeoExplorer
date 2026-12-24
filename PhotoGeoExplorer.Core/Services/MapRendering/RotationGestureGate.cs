namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>
/// 2 本指の操作の回転を、一定の角度を超えるまで通さない。拡大・縮小や移動のつもりの操作で、地図が傾かないようにする。
/// </summary>
internal sealed class RotationGestureGate
{
    /// <summary>回転を始めるまでに要る角度（度）。</summary>
    internal const double Threshold = 10;

    private double _total;
    private bool _open;

    /// <summary>
    /// 1 回分の回転（度）のうち、地図へ伝える分を返す。しきい値までの分は捨てるので、始まりで地図は跳ばない。
    /// </summary>
    internal double Filter(double degrees)
    {
        if (_open)
        {
            return degrees;
        }

        _total += degrees;
        if (Math.Abs(_total) <= Threshold)
        {
            return 0;
        }

        _open = true;
        return _total - (Math.Sign(_total) * Threshold);
    }

    /// <summary>操作が終わった。次の操作は、しきい値から数え直す。</summary>
    internal void Reset()
    {
        _total = 0;
        _open = false;
    }
}
