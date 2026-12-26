using System;
using System.Threading;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// 別プロセスから転送された起動の要求を、受け手（メインウィンドウ）へ渡す。
/// 受け手の準備ができる前に届いた要求は、最後の 1 件を控えておき、準備ができたときに渡す。
/// 要求は任意のスレッドから届く
/// </summary>
internal sealed class RedirectedActivationQueue
{
    private readonly Lock _lock = new();
    private Action<string?>? _receiver;
    private bool _hasPending;
    private string? _pendingFilePath;

    /// <param name="filePath">開くファイル。ファイルの指定が無い起動なら <see langword="null"/></param>
    /// <returns>受け手へ渡したら <see langword="true"/>、控えたら <see langword="false"/></returns>
    public bool Receive(string? filePath)
    {
        Action<string?> receiver;
        lock (_lock)
        {
            if (_receiver is null)
            {
                _hasPending = true;
                _pendingFilePath = filePath;
                return false;
            }

            receiver = _receiver;
        }

        receiver(filePath);
        return true;
    }

    /// <summary>
    /// 受け手を決め、控えていた要求があれば渡す。受け手の公開と控えの回収を分けると、その間に届いた要求を取りこぼす
    /// </summary>
    public void Connect(Action<string?> receiver)
    {
        ArgumentNullException.ThrowIfNull(receiver);
        bool hasPending;
        string? filePath;
        lock (_lock)
        {
            _receiver = receiver;
            hasPending = _hasPending;
            filePath = _pendingFilePath;
            _hasPending = false;
            _pendingFilePath = null;
        }

        if (hasPending)
        {
            receiver(filePath);
        }
    }
}
