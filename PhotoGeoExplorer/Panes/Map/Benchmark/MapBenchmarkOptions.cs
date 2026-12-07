using System;
using System.Globalization;
using System.IO;
using PhotoGeoExplorer.Models;

namespace PhotoGeoExplorer.Panes.Map.Benchmark;

/// <summary>
/// 地図の描画エンジンの計測モード（#389 順序 7）の指定。環境変数で与える。Mapsui を削除するときに、このモードごと削除する。
/// </summary>
/// <param name="OutputDirectory">結果（JSON）を書くディレクトリ</param>
/// <param name="CacheDirectory">タイルのキャッシュのルート。空のディレクトリなら未取得の状態、前回のものなら取得済みの状態になる</param>
/// <param name="Background">背景の種類。アクセストークンが要るものは指定できない</param>
/// <param name="Width">描画面の幅（論理ピクセル）</param>
/// <param name="Height">描画面の高さ（論理ピクセル）</param>
/// <param name="Label">結果のファイル名</param>
internal sealed record MapBenchmarkOptions(
    string OutputDirectory,
    string CacheDirectory,
    MapTileSourceType Background,
    int Width,
    int Height,
    string Label)
{
    internal const string OutputVariable = "PHOTO_GEO_EXPLORER_MAP_BENCHMARK";
    internal const string BackgroundVariable = "PHOTO_GEO_EXPLORER_MAP_BENCHMARK_BACKGROUND";
    internal const string SizeVariable = "PHOTO_GEO_EXPLORER_MAP_BENCHMARK_SIZE";
    internal const string CacheVariable = "PHOTO_GEO_EXPLORER_MAP_BENCHMARK_CACHE";
    internal const string LabelVariable = "PHOTO_GEO_EXPLORER_MAP_BENCHMARK_LABEL";

    /// <summary>
    /// 環境変数を読む。<see cref="OutputVariable"/> がなければ計測モードではない（<see langword="null"/>）。
    /// 指定が誤っているときは、既定値で測らずに例外にする。
    /// </summary>
    internal static MapBenchmarkOptions? FromEnvironment(Func<string, string?> getEnvironmentVariable)
    {
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);

        var output = getEnvironmentVariable(OutputVariable);
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        var background = ParseBackground(getEnvironmentVariable(BackgroundVariable));
        var (width, height) = ParseSize(getEnvironmentVariable(SizeVariable));
        var cache = getEnvironmentVariable(CacheVariable);
        var label = getEnvironmentVariable(LabelVariable);
        return new MapBenchmarkOptions(
            output,
            string.IsNullOrWhiteSpace(cache) ? Path.Combine(output, "cache") : cache,
            background,
            width,
            height,
            string.IsNullOrWhiteSpace(label) ? background.ToString() : label);
    }

    private static MapTileSourceType ParseBackground(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return MapTileSourceType.OpenStreetMap;
        }

        if (!Enum.TryParse<MapTileSourceType>(value, ignoreCase: true, out var type)
            || !Enum.IsDefined(type)
            || MapBackgroundCatalog.Get(type).RequiresMapboxAccessToken)
        {
            throw new ArgumentException($"{BackgroundVariable} is not a measurable background: {value}", nameof(value));
        }

        return type;
    }

    private static (int Width, int Height) ParseSize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return (800, 600);
        }

        var parts = value.Split('x');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var width)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var height)
            || width <= 0
            || height <= 0)
        {
            throw new ArgumentException($"{SizeVariable} must be like 800x600: {value}", nameof(value));
        }

        return (width, height);
    }
}
