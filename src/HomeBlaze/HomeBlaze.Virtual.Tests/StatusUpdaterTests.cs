using HomeBlaze.Virtual.Runtime;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Virtual.Tests;

public class StatusUpdaterTests
{
    [Fact]
    public async Task WhenAnInputChangesDuringAnUpdate_ThenTheUpdateRunsAgain()
    {
        // Arrange
        var input = 0;
        var written = -1;
        var firstRun = 1;
        using var firstRunStarted = new ManualResetEventSlim();
        using var inputChanged = new ManualResetEventSlim();
        var updater = new StatusUpdater(() =>
        {
            var read = Volatile.Read(ref input);
            if (Interlocked.Exchange(ref firstRun, 0) == 1)
            {
                // The input changes, and its writer asks for an update, after this run has read it and before it writes.
                firstRunStarted.Set();
                Assert.True(inputChanged.Wait(TestTimeouts.Default));
            }

            Volatile.Write(ref written, read);
        });

        // Act
        var firstInvoke = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(updater.Invoke);
        Assert.True(firstRunStarted.Wait(TestTimeouts.Default));
        Volatile.Write(ref input, 1);
        updater.Invoke();
        inputChanged.Set();
        await firstInvoke;

        // Assert
        Assert.Equal(1, Volatile.Read(ref written));
    }

    [Fact]
    public void WhenNothingChangesDuringAnUpdate_ThenTheUpdateRunsOnce()
    {
        // Arrange
        var runs = 0;
        var updater = new StatusUpdater(() => runs++);

        // Act
        updater.Invoke();

        // Assert
        Assert.Equal(1, runs);
    }
}
