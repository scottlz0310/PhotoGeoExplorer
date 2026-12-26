using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using PhotoGeoExplorer.Security;

namespace PhotoGeoExplorer.Services;

internal sealed class CrashReportService : ICrashReportService
{
    private const int MaxCrashLogCount = 20;

    private static readonly string DefaultAppDataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PhotoGeoExplorer");

    private readonly TimeProvider _timeProvider;
    private readonly string _appDataDirectory;
    private readonly string _lockFilePath;
    private readonly string _crashReportsDir;
    private readonly string _crashMarkerPath;

    public CrashReportService()
        : this(DefaultAppDataDirectory)
    {
    }

    internal CrashReportService(string appDataDirectory, TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _appDataDirectory = appDataDirectory ?? throw new ArgumentNullException(nameof(appDataDirectory));
        _lockFilePath = Path.Combine(_appDataDirectory, "running.lock");
        _crashReportsDir = Path.Combine(_appDataDirectory, "CrashReports");
        _crashMarkerPath = Path.Combine(_appDataDirectory, "crash.marker");
    }

    public bool PreviouslyTerminatedAbnormally { get; private set; }

    public bool HasReportableCrash { get; private set; }

    public string CrashReportsDirectoryPath => _crashReportsDir;

    public void RecordStartup()
    {
        var hasCrashMarker = File.Exists(_crashMarkerPath);
        PreviouslyTerminatedAbnormally = File.Exists(_lockFilePath) || hasCrashMarker;
        HasReportableCrash = hasCrashMarker;
        TryDeleteFile(_crashMarkerPath);
        TryCreateLockFile();
    }

    public void RecordNormalExit()
    {
        // crash.marker が存在する場合は running.lock を残し、次回起動時のバナーを保証する。
        // crash.marker はファイルシステムで永続化されるため、WriteCrashLog を呼んだインスタンスと
        // RecordNormalExit を呼ぶインスタンスが異なっていても確実に機能する。
        if (File.Exists(_crashMarkerPath))
        {
            return;
        }

        TryDeleteFile(_lockFilePath);
    }

    public void WriteCrashLog(Exception? exception)
    {
        TryWriteMarkerFile();
        try
        {
            Directory.CreateDirectory(_crashReportsDir);
            var timestamp = _timeProvider.GetLocalNow();

            var version = typeof(CrashReportService).Assembly.GetName().Version?.ToString() ?? "unknown";
            var osVersion = Environment.OSVersion.ToString();

            var builder = new StringBuilder();
            builder.AppendLine("PhotoGeoExplorer Crash Report");
            builder.AppendLine(CultureInfo.InvariantCulture, $"Timestamp: {timestamp:yyyy-MM-dd HH:mm:ss zzz}");
            builder.AppendLine(CultureInfo.InvariantCulture, $"App Version: {version}");
            builder.AppendLine(CultureInfo.InvariantCulture, $"OS Version: {osVersion}");
            builder.AppendLine(CultureInfo.InvariantCulture, $"Exception Type: {exception?.GetType().FullName ?? "Unknown"}");
            builder.AppendLine(CultureInfo.InvariantCulture, $"Exception Message: {MaskSensitiveData(exception?.Message ?? "Unknown")}");
            builder.AppendLine("Stack Trace:");
            builder.Append(MaskSensitiveData(exception?.ToString() ?? "No stack trace"));

            WriteNewCrashLogFile(timestamp, builder.ToString());
            PruneOldCrashLogs();
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
        catch (ArgumentException) { }
        catch (NotSupportedException) { }
        catch (System.Security.SecurityException) { }
    }

    public string? GetLatestCrashLogContent()
    {
        try
        {
            if (!Directory.Exists(_crashReportsDir))
                return null;
            var latest = Directory.GetFiles(_crashReportsDir, "crash_*.log")
                .OrderByDescending(f => f, StringComparer.Ordinal)
                .FirstOrDefault();
            if (latest is null)
                return null;
            return File.ReadAllText(latest, Encoding.UTF8);
        }
        catch (UnauthorizedAccessException) { return null; }
        catch (IOException) { return null; }
        catch (ArgumentException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    internal static string MaskSensitiveData(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        // Windows パス（ドライブレター付き）をマスク
        text = Regex.Replace(
            text,
            @"[A-Za-z]:\\[^\s,'""\r\n]+",
            "<path:masked>",
            RegexOptions.None,
            TimeSpan.FromSeconds(1));

        // UNC パス
        text = Regex.Replace(
            text,
            @"\\\\[^\s,'""\r\n]+",
            "<unc:masked>",
            RegexOptions.None,
            TimeSpan.FromSeconds(1));

        return LogSanitizer.MaskSecrets(text);
    }

    // アプリを続けると同じ秒に複数件を記録し得るため、既存のログを上書きしない名前で保存する（#514）。
    // 秒までの旧形式と混在しても、名前の序数順が時系列順になる。
    private void WriteNewCrashLogFile(DateTimeOffset timestamp, string content)
    {
        using var stream = CreateNewCrashLogFile(timestamp);
        using var writer = new StreamWriter(stream, Encoding.UTF8);
        writer.Write(content);
    }

    private FileStream CreateNewCrashLogFile(DateTimeOffset timestamp)
    {
        while (true)
        {
            var filePath = Path.Combine(_crashReportsDir, $"crash_{timestamp:yyyyMMddHHmmssfffffff}.log");
            try
            {
                return new FileStream(filePath, FileMode.CreateNew, FileAccess.Write);
            }
            catch (IOException) when (File.Exists(filePath))
            {
                timestamp = timestamp.AddTicks(1);
            }
        }
    }

    private void PruneOldCrashLogs()
    {
        try
        {
            var files = Directory.GetFiles(_crashReportsDir, "crash_*.log")
                .OrderByDescending(f => f, StringComparer.Ordinal)
                .Skip(MaxCrashLogCount)
                .ToList();

            foreach (var file in files)
            {
                File.Delete(file);
            }
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
        catch (ArgumentException) { }
        catch (NotSupportedException) { }
    }

    private void TryCreateLockFile()
    {
        try
        {
            Directory.CreateDirectory(_appDataDirectory);
            File.WriteAllText(_lockFilePath, DateTimeOffset.Now.ToString("O"));
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
        catch (ArgumentException) { }
        catch (NotSupportedException) { }
    }

    private void TryWriteMarkerFile()
    {
        try
        {
            Directory.CreateDirectory(_appDataDirectory);
            File.WriteAllText(_crashMarkerPath, DateTimeOffset.Now.ToString("O"));
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
        catch (ArgumentException) { }
        catch (NotSupportedException) { }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
        catch (ArgumentException) { }
        catch (NotSupportedException) { }
    }
}
