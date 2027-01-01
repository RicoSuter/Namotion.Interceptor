using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Tests.Network;

public class DispatchLoopTests
{
    [Fact]
    public async Task WhenAWorkItemIsQueuedBeforeTheLoopReadAFrameReceivedEarlier_ThenTheFrameIsHandledFirst()
    {
        // Arrange
        var frames = Channel.CreateUnbounded<DataFrame>();
        var forwarding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handled = new ConcurrentQueue<string>();
        using var loop = CreateLoop(new GatedFrameReader(frames.Reader, forwarding.Task), handled);

        // As a report the node sent before the callback of a transmission whose result queues the work item.
        frames.Writer.TryWrite(CreateFrame(0x01));

        // Act
        await loop.InvokeAsync(() => handled.Enqueue("work")).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new[] { "frame 1", "work" }, handled);
        await StopAsync(loop, frames, forwarding);
    }

    [Fact]
    public async Task WhenAFrameIsReceivedAfterAWorkItemWasQueued_ThenTheWorkItemRunsFirst()
    {
        // Arrange
        var frames = Channel.CreateUnbounded<DataFrame>();
        var forwarding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handled = new ConcurrentQueue<string>();
        using var loop = CreateLoop(new GatedFrameReader(frames.Reader, forwarding.Task), handled);
        frames.Writer.TryWrite(CreateFrame(0x01));
        var work = loop.InvokeAsync(() => handled.Enqueue("work"));

        // Act
        frames.Writer.TryWrite(CreateFrame(0x02));
        await work.WaitAsync(TestTimeouts.Default);
        forwarding.SetResult();
        await AsyncTestHelpers.WaitUntilAsync(() => handled.Count == 3);

        // Assert
        Assert.Equal(new[] { "frame 1", "work", "frame 2" }, handled);
        await StopAsync(loop, frames, forwarding);
    }

    [Fact]
    public async Task WhenTheFramesComplete_ThenTheLoopStopsOnlyOnceTheirSourceSettled()
    {
        // Arrange
        var frames = Channel.CreateUnbounded<DataFrame>();
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handled = new ConcurrentQueue<string>();
        using var loop = new DispatchLoop(frames.Reader, source.Task, frame => handled.Enqueue($"frame {frame.Function}"),
            () => new ObjectDisposedException("loop"), NullLogger.Instance);
        frames.Writer.TryWrite(CreateFrame(0x01));

        // Act
        frames.Writer.TryComplete();
        await AsyncTestHelpers.WaitUntilAsync(() => handled.Count == 1);
        await loop.InvokeAsync(() => handled.Enqueue("work")).WaitAsync(TestTimeouts.Default);
        source.SetResult();
        await loop.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new[] { "frame 1", "work" }, handled);
        Assert.True(loop.Stopping.IsCancellationRequested);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => loop.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenAPostedWorkItemThrows_ThenItIsLoggedAndTheNextWorkItemRuns()
    {
        // Arrange
        var frames = Channel.CreateUnbounded<DataFrame>();
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var logger = new RecordingLogger();
        using var loop = new DispatchLoop(frames.Reader, source.Task, _ => { }, () => new ObjectDisposedException("loop"), logger);
        var handled = new ConcurrentQueue<string>();

        // Act
        var isPosted = loop.TryPost(() => throw new InvalidOperationException("posted"));
        await loop.InvokeAsync(() => handled.Enqueue("work")).WaitAsync(TestTimeouts.Default);
        frames.Writer.TryComplete();
        source.SetResult();
        await loop.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(isPosted);
        Assert.Equal(new[] { "work" }, handled);
        var entry = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.IsType<InvalidOperationException>(entry.Exception);
        Assert.False(loop.TryPost(() => handled.Enqueue("too late")));
    }

    private static DispatchLoop CreateLoop(ChannelReader<DataFrame> frames, ConcurrentQueue<string> handled) =>
        new(frames, Task.CompletedTask, frame => handled.Enqueue($"frame {frame.Function}"), () => new ObjectDisposedException("loop"), NullLogger.Instance);

    private static DataFrame CreateFrame(byte function) => new(FrameType.Request, function, []);

    private static async Task StopAsync(DispatchLoop loop, Channel<DataFrame> frames, TaskCompletionSource forwarding)
    {
        forwarding.TrySetResult();
        frames.Writer.TryComplete();
        await loop.Completion.WaitAsync(TestTimeouts.Default, CancellationToken.None);
    }

    // Holds back the loop's own reads of the frames until the gate opens, as a forwarder that the thread pool did not run yet.
    private sealed class GatedFrameReader(ChannelReader<DataFrame> frames, Task gate) : ChannelReader<DataFrame>
    {
        public override Task Completion => frames.Completion;

        public override bool TryRead(out DataFrame item) => frames.TryRead(out item);

        public override async ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken = default)
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            return await frames.WaitToReadAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
