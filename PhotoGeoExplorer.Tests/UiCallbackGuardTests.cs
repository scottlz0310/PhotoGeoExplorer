using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.Tests;

public sealed class UiCallbackGuardTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RunSwallowsTheExceptionOnlyWhenItIsHandled(bool handled)
    {
        var expected = new InvalidOperationException("boom");
        var received = new List<Exception>();

        var actual = Record.Exception(() => UiCallbackGuard.Run(() => throw expected, Handler(received, handled)));

        Assert.Same(handled ? null : expected, actual);
        Assert.Same(expected, Assert.Single(received));
    }

    [Fact]
    public void RunDoesNotCallTheHandlerWhenTheCallbackSucceeds()
    {
        var received = new List<Exception>();
        var calls = 0;

        UiCallbackGuard.Run(() => calls++, Handler(received, true));

        Assert.Equal(1, calls);
        Assert.Empty(received);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void PostPassesTheExceptionToTheHandler(bool handled, bool useCopy)
    {
        var inner = new QueueingSynchronizationContext();
        var received = new List<Exception>();
        SynchronizationContext context = new GuardedSynchronizationContext(inner, Handler(received, handled));
        if (useCopy)
        {
            context = context.CreateCopy();
        }

        var expected = new InvalidOperationException("boom");
        context.Post(state => throw (Exception)state!, expected);

        Assert.Empty(received);
        Assert.Same(handled ? null : expected, Record.Exception(inner.RunAll));
        Assert.Same(expected, Assert.Single(received));
    }

    [Fact]
    public void PostRunsTheCallbackWithItsState()
    {
        var inner = new QueueingSynchronizationContext();
        var received = new List<Exception>();
        var states = new List<object?>();

        new GuardedSynchronizationContext(inner, Handler(received, true)).Post(states.Add, "state");
        inner.RunAll();

        Assert.Equal(["state"], states);
        Assert.Empty(received);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExceptionThatEscapesAsyncVoidIsHandled(bool throwAfterAwait)
    {
        var inner = new QueueingSynchronizationContext();
        var received = new List<Exception>();
        var expected = new InvalidOperationException("boom");
        var gate = new TaskCompletionSource();

        async void EventHandler()
        {
            if (throwAfterAwait)
            {
                await gate.Task.ConfigureAwait(true);
            }

            throw expected;
        }

        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new GuardedSynchronizationContext(inner, Handler(received, true)));
            EventHandler();
            gate.SetResult();
            inner.RunAll();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        Assert.Same(expected, Assert.Single(received));
    }

    [Fact]
    public void RunUsesTheHandlerSetAtStartup()
    {
        var expected = new InvalidOperationException("boom");
        var received = new List<Exception>();

        UiCallbackGuard.Initialize(Handler(received, true));
        UiCallbackGuard.Run(() => throw expected);

        Assert.Same(expected, Assert.Single(received));
    }

    [Fact]
    public void SendLetsTheExceptionReturnToTheCaller()
    {
        var expected = new InvalidOperationException("boom");
        var received = new List<Exception>();
        var context = new GuardedSynchronizationContext(new SynchronizationContext(), Handler(received, true));

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() => context.Send(_ => throw expected, null)));
        Assert.Empty(received);
    }

    [Fact]
    public void GuardedSynchronizationContextRequiresItsDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new GuardedSynchronizationContext(null!, _ => true));
        Assert.Throws<ArgumentNullException>(() => new GuardedSynchronizationContext(new SynchronizationContext(), null!));
    }

    private static Func<Exception, bool> Handler(List<Exception> received, bool handled)
        => exception =>
        {
            received.Add(exception);
            return handled;
        };

    private sealed class QueueingSynchronizationContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();

        public override void Post(SendOrPostCallback d, object? state) => _queue.Enqueue((d, state));

        public override SynchronizationContext CreateCopy() => this;

        public void RunAll()
        {
            while (_queue.TryDequeue(out var item))
            {
                item.Callback(item.State);
            }
        }
    }
}
