using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests.State;

public class StateWriteQueueTests
{
    [Fact]
    public void WhenAWriteThrows_ThenItIsLoggedAndTheNextOneIsApplied()
    {
        // Arrange
        var logger = new RecordingLogger();
        var queue = new StateWriteQueue(logger);
        var isNextApplied = false;
        queue.Enqueue(() => throw new InvalidOperationException("Write failed."));
        queue.Enqueue(() => isNextApplied = true);

        // Act
        queue.Drain();

        // Assert
        Assert.True(isNextApplied);
        Assert.Single(logger.Errors);
    }

    [Fact]
    public void WhenAWriteIsQueuedFromInsideAWrite_ThenItIsAppliedAfterIt()
    {
        // Arrange
        var queue = new StateWriteQueue(NullLogger.Instance);
        var steps = new List<string>();

        // Act
        queue.Post(() =>
        {
            steps.Add("outer starts");
            queue.Post(() => steps.Add("inner"));
            steps.Add("outer ends");
        });

        // Assert
        Assert.Equal(["outer starts", "outer ends", "inner"], steps);
    }

    [Fact]
    public async Task WhenADrainIsRunning_ThenAnotherThreadReturnsAtOnceAndItsWriteIsAppliedByThatDrain()
    {
        // Arrange
        var queue = new StateWriteQueue(NullLogger.Instance);
        var isStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondWriteThread = 0;
        var firstWriteThread = 0;
        var first = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => queue.Post(() =>
        {
            firstWriteThread = Environment.CurrentManagedThreadId;
            isStarted.SetResult();
            release.Task.GetAwaiter().GetResult();
        }), "first write");
        await isStarted.Task.WaitAsync(TestTimeouts.Default);

        // Act
        await DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => queue.Post(() => secondWriteThread = Environment.CurrentManagedThreadId), "second write")
            .WaitAsync(TestTimeouts.Default);
        var secondWriteThreadWhileFirstRuns = secondWriteThread;
        release.SetResult();
        await first.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(0, secondWriteThreadWhileFirstRuns);
        Assert.Equal(firstWriteThread, secondWriteThread);
    }

    [Fact]
    public void WhenTheDrainIsCheckedInAWriteAndOutsideOfIt_ThenOnlyTheWriteOnTheDrainingThreadPasses()
    {
        // Arrange
        var queue = new StateWriteQueue(NullLogger.Instance);
        Exception? inWrite = null;
        Exception? onAnotherThreadDuringWrite = null;

        // Act
        queue.Post(() =>
        {
            inWrite = Record.Exception(queue.ThrowIfNotDraining);
            onAnotherThreadDuringWrite = DedicatedThreadTestHelpers
                .RunOnDedicatedThreadAsync(() => Record.Exception(queue.ThrowIfNotDraining), "other thread")
                .WaitAsync(TestTimeouts.Default).GetAwaiter().GetResult();
        });
        var afterDrain = Record.Exception(queue.ThrowIfNotDraining);

        // Assert
        Assert.Null(inWrite);
        Assert.IsType<InvalidOperationException>(onAnotherThreadDuringWrite);
        Assert.IsType<InvalidOperationException>(afterDrain);
    }
}
