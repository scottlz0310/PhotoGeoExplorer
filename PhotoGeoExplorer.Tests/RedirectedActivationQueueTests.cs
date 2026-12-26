using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PhotoGeoExplorer.Services;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class RedirectedActivationQueueTests
{
    private readonly RedirectedActivationQueue _queue = new();
    private readonly List<string?> _received = [];

    [Theory]
    [InlineData(@"C:\Photos\a.jpg")]
    [InlineData(null)]
    public void ARequestIsPassedToTheReceiver(string? filePath)
    {
        _queue.Connect(_received.Add);
        Assert.Empty(_received);

        Assert.True(_queue.Receive(filePath));

        Assert.Equal([filePath], _received);
    }

    [Theory]
    [InlineData(@"C:\Photos\a.jpg")]
    [InlineData(null)]
    public void ARequestBeforeTheReceiverIsReadyIsPassedOnce(string? filePath)
    {
        Assert.False(_queue.Receive(filePath));

        _queue.Connect(_received.Add);
        _queue.Connect(_received.Add);

        Assert.Equal([filePath], _received);
    }

    [Fact]
    public void OnlyTheLastRequestIsKeptUntilTheReceiverIsReady()
    {
        _queue.Receive("first");
        _queue.Receive("last");

        _queue.Connect(_received.Add);

        Assert.Equal(["last"], _received);
    }

    // 受け手を決めるのと同時に届いても、どちらかの経路で必ず 1 回だけ渡る
    [Fact]
    public async Task ARequestArrivingWhileConnectingIsNeverLost()
    {
        for (var i = 0; i < 500; i++)
        {
            var queue = new RedirectedActivationQueue();
            var count = 0;
            using var start = new System.Threading.Barrier(2);
            var receive = Task.Run(() =>
            {
                start.SignalAndWait();
                queue.Receive("a");
            });
            var connect = Task.Run(() =>
            {
                start.SignalAndWait();
                queue.Connect(_ => System.Threading.Interlocked.Increment(ref count));
            });

            await Task.WhenAll(receive, connect);

            Assert.Equal(1, count);
        }
    }

    [Fact]
    public void TheReceiverIsRequired() => Assert.Throws<ArgumentNullException>(() => _queue.Connect(null!));
}
