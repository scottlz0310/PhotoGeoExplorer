using System;

namespace PhotoGeoExplorer.Panes.Map.SkiaAdapter;

/// <summary>
/// 再描画の要求を、画面の更新（フレーム）1 回につき 1 回にまとめる（#389 順序 7）。
/// 最初の要求はすぐに描き、次のフレームまでに届いた要求は、そのフレームで 1 回だけ描く。
/// </summary>
/// <remarks>
/// <c>SKXamlCanvas.Invalidate</c> は呼ぶたびに全面の描き直しを積む。タイルは 1 枚ごとに届くので、まとめないと
/// 1 フレームに何十回も描いて、操作が止まる。UI スレッドから使う。
/// </remarks>
internal sealed class FrameRepaintCoalescer
{
    private readonly Action _repaint;
    private readonly Action _startFrames;
    private readonly Action _stopFrames;
    private bool _waitingForFrame;
    private bool _pending;

    /// <param name="repaint">描き直しを求める</param>
    /// <param name="startFrames">フレームごとの <see cref="OnFrame"/> の呼び出しを始める</param>
    /// <param name="stopFrames">フレームごとの呼び出しをやめる</param>
    internal FrameRepaintCoalescer(Action repaint, Action startFrames, Action stopFrames)
    {
        _repaint = repaint ?? throw new ArgumentNullException(nameof(repaint));
        _startFrames = startFrames ?? throw new ArgumentNullException(nameof(startFrames));
        _stopFrames = stopFrames ?? throw new ArgumentNullException(nameof(stopFrames));
    }

    internal void Request()
    {
        if (_waitingForFrame)
        {
            _pending = true;
            return;
        }

        _waitingForFrame = true;
        _startFrames();
        _repaint();
    }

    internal void OnFrame()
    {
        if (!_waitingForFrame)
        {
            return;
        }

        if (_pending)
        {
            _pending = false;
            _repaint();
            return;
        }

        Stop();
    }

    /// <summary>積んだ要求を捨てて、フレームの呼び出しをやめる。</summary>
    internal void Cancel()
    {
        _pending = false;
        if (_waitingForFrame)
        {
            Stop();
        }
    }

    private void Stop()
    {
        _waitingForFrame = false;
        _stopFrames();
    }
}
