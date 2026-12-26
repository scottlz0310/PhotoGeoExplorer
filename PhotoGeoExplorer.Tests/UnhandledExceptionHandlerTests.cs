using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.Tests;

public sealed class UnhandledExceptionHandlerTests
{
    private readonly RecordingCrashReportService _crashReports = new();
    private int _notifications;

    [Theory]
    [InlineData(typeof(InvalidOperationException), true, true, 1, 1, false)]
    [InlineData(typeof(OperationCanceledException), true, true, 0, 0, false)]
    [InlineData(typeof(InvalidOperationException), false, false, 1, 0, true)]
    [InlineData(typeof(OutOfMemoryException), true, false, 1, 0, true)]
    public void ExceptionsAreRecordedAndNotifiedAccordingToTheDecision(
        Type exceptionType, bool isWindowShown, bool continues, int crashLogs, int notifications, bool crashDetected)
    {
        var exception = Throw((Exception)Activator.CreateInstance(exceptionType)!);

        foreach (var fromXaml in new[] { false, true })
        {
            _crashReports.Written.Clear();
            _notifications = 0;
            var handler = CreateHandler(isWindowShown);

            var handled = fromXaml ? handler.TryHandleXamlException(exception) : handler.TryHandleCallbackException(exception);

            Assert.Equal(continues, handled);
            Assert.Equal(Enumerable.Repeat(exception, crashLogs), _crashReports.Written);
            Assert.Equal(notifications, _notifications);
            Assert.Equal(crashDetected, handler.CrashDetected);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void XamlExceptionsWithoutAStackTraceOnlyLeaveALog(bool hasException)
    {
        var handler = CreateHandler(isWindowShown: true);

        Assert.True(handler.TryHandleXamlException(hasException ? new InvalidOperationException("no stack trace") : null));

        Assert.Empty(_crashReports.Written);
        Assert.Equal(0, _notifications);
        Assert.False(handler.CrashDetected);
    }

    [Fact]
    public void RepeatedExceptionsStopTheApp()
    {
        var handler = CreateHandler(isWindowShown: true);
        var exception = Throw(new InvalidOperationException());

        for (var i = 0; i < UnhandledExceptionPolicy.MaxExceptionsInWindow; i++)
        {
            Assert.True(handler.TryHandleCallbackException(exception));
        }

        Assert.False(handler.TryHandleXamlException(exception));
        Assert.True(handler.CrashDetected);
        Assert.Equal(UnhandledExceptionPolicy.MaxExceptionsInWindow + 1, _crashReports.Written.Count);
        Assert.Equal(UnhandledExceptionPolicy.MaxExceptionsInWindow, _notifications);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReportCrashAlwaysRecordsTheException(bool hasException)
    {
        var handler = CreateHandler(isWindowShown: true);
        var exception = hasException ? new InvalidOperationException() : null;

        handler.ReportCrash(exception, "context");

        Assert.True(handler.CrashDetected);
        Assert.Same(exception, Assert.Single(_crashReports.Written));
        Assert.Equal(0, _notifications);
    }

    // StackTrace は投げたときに付く
    private static Exception Throw(Exception exception)
    {
        Action action = () => throw exception;
        return Record.Exception(action)!;
    }

    private UnhandledExceptionHandler CreateHandler(bool isWindowShown)
        => new(_crashReports, new UnhandledExceptionPolicy(new ManualTimestampProvider()), () => isWindowShown, () => _notifications++);

    private sealed class RecordingCrashReportService : ICrashReportService
    {
        public List<Exception?> Written { get; } = [];

        public bool PreviouslyTerminatedAbnormally => false;

        public bool HasReportableCrash => false;

        public string CrashReportsDirectoryPath => string.Empty;

        public void RecordStartup()
        {
        }

        public void RecordNormalExit()
        {
        }

        public void WriteCrashLog(Exception? exception) => Written.Add(exception);

        public string? GetLatestCrashLogContent() => null;
    }
}
