using System.Text.Json;

namespace PhotoGeoExplorer.Services;

/// <summary>
/// 終了時の窓の配置。位置は画面座標（物理ピクセル）、大きさは表示倍率に依らない論理サイズ（DIP）で持つ。
/// 最大化している場合の位置と大きさは、最大化を解いたときのもの
/// </summary>
internal sealed record WindowPlacement(int X, int Y, int LogicalWidth, int LogicalHeight, bool IsMaximized);

/// <summary>
/// 窓の配置を <c>%LocalAppData%\PhotoGeoExplorer\window-placement.json</c> に保存する。
/// 端末ごとの状態なので、エクスポート・インポートする設定とは分ける
/// </summary>
/// <remarks>
/// 窓を閉じる途中で書くため、読み書きは同期で行う（非同期の書き込みは、プロセスの終了に間に合わないことがある）
/// </remarks>
internal sealed class WindowPlacementStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _path;

    public WindowPlacementStore()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PhotoGeoExplorer",
            "window-placement.json"))
    {
    }

    internal WindowPlacementStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
    }

    /// <summary>保存した配置。まだ無いとき、読めないとき、大きさが正でないときは <see langword="null"/></summary>
    public WindowPlacement? Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return null;
            }

            var placement = JsonSerializer.Deserialize<WindowPlacement>(File.ReadAllText(_path), SerializerOptions);
            if (placement is { LogicalWidth: > 0, LogicalHeight: > 0 })
            {
                return placement;
            }

            AppLog.Error($"The saved window placement is invalid: {_path}");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.Error("Failed to load the window placement.", ex);
            return null;
        }
    }

    public void Save(WindowPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(placement);

        try
        {
            if (Path.GetDirectoryName(_path) is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(_path, JsonSerializer.Serialize(placement, SerializerOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Failed to save the window placement.", ex);
        }
    }
}
