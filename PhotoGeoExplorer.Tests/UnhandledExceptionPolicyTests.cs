using System.Runtime.InteropServices;
using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.Tests;

public sealed class UnhandledExceptionPolicyTests
{
    [Theory]
    [InlineData(typeof(InvalidOperationException), true, nameof(UnhandledExceptionDecision.Continue))]
    [InlineData(typeof(COMException), true, nameof(UnhandledExceptionDecision.Continue))]
    [InlineData(typeof(IOException), true, nameof(UnhandledExceptionDecision.Continue))]
    [InlineData(typeof(InvalidOperationException), false, nameof(UnhandledExceptionDecision.Terminate))]
    [InlineData(typeof(OperationCanceledException), true, nameof(UnhandledExceptionDecision.Ignore))]
    [InlineData(typeof(TaskCanceledException), false, nameof(UnhandledExceptionDecision.Ignore))]
    [InlineData(typeof(OutOfMemoryException), true, nameof(UnhandledExceptionDecision.Terminate))]
    [InlineData(typeof(AccessViolationException), true, nameof(UnhandledExceptionDecision.Terminate))]
    [InlineData(typeof(SEHException), true, nameof(UnhandledExceptionDecision.Terminate))]
    public void DecideDependsOnTheExceptionAndTheWindow(Type exceptionType, bool isWindowShown, string expected)
    {
        var exception = Assert.IsAssignableFrom<Exception>(Activator.CreateInstance(exceptionType));
        var policy = new UnhandledExceptionPolicy(new ManualTimestampProvider());

        Assert.Equal(expected, policy.Decide(exception, isWindowShown).ToString());
    }

    [Fact]
    public void RepeatedExceptionsInAShortTimeTerminate()
    {
        var policy = new UnhandledExceptionPolicy(new ManualTimestampProvider());

        for (var i = 0; i < UnhandledExceptionPolicy.MaxExceptionsInWindow; i++)
        {
            Assert.Equal(UnhandledExceptionDecision.Continue, policy.Decide(new InvalidOperationException(), true));
        }

        Assert.Equal(UnhandledExceptionDecision.Terminate, policy.Decide(new InvalidOperationException(), true));
    }

    [Fact]
    public void ExceptionsSpreadOverTimeKeepTheAppRunning()
    {
        var time = new ManualTimestampProvider();
        var policy = new UnhandledExceptionPolicy(time);

        for (var i = 0; i < UnhandledExceptionPolicy.MaxExceptionsInWindow * 4; i++)
        {
            Assert.Equal(UnhandledExceptionDecision.Continue, policy.Decide(new InvalidOperationException(), true));
            time.Advance(UnhandledExceptionPolicy.RepeatWindow / 4);
        }
    }

    [Fact]
    public void CancellationsAreNotCountedAsRepeats()
    {
        var policy = new UnhandledExceptionPolicy(new ManualTimestampProvider());

        for (var i = 0; i < UnhandledExceptionPolicy.MaxExceptionsInWindow * 2; i++)
        {
            policy.Decide(new OperationCanceledException(), true);
        }

        Assert.Equal(UnhandledExceptionDecision.Continue, policy.Decide(new InvalidOperationException(), true));
    }
}
