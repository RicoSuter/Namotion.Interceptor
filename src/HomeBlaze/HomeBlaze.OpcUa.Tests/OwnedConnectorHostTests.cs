using HomeBlaze.Abstractions;
using HomeBlaze.OpcUa.Tests.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.OpcUa.Tests;

public class OwnedConnectorHostTests
{
    [Fact]
    public async Task WhenAStopIsRequestedWhileAnEditIsApplied_ThenTheConnectorStaysStopped()
    {
        // Arrange
        var owner = new FakeConnectorOwner();
        var host = new OwnedConnectorHost<FakeConnector>(owner, NullLogger.Instance);
        await host.StartRunAsync(CancellationToken.None);
        await host.StartAsync(CancellationToken.None);
        Assert.Equal(ServiceStatus.Running, owner.Status);

        // What the Stop operation of a wrapper does, right after the edit read that a start is wanted.
        var stop = Task.CompletedTask;
        owner.AfterNextEnabledRead(() =>
        {
            owner.Enabled = false;
            stop = host.StopAsync(CancellationToken.None);
        });

        // Act
        await host.ApplyConfigurationAsync(CancellationToken.None);
        await stop.WaitAsync(TestTimeouts.Default);

        // The loop performs the start that the edit requested before it first waits.
        using var stopping = new CancellationTokenSource();
        var pump = new ManualSynchronizationContext();
        var loop = pump.Start(() => host.RunAsync(stopping.Token));

        // Assert
        Assert.False(owner.Enabled);
        Assert.Null(host.Current);
        Assert.Equal(ServiceStatus.Stopped, owner.Status);

        await stopping.CancelAsync();
        pump.RunNext();
        await loop.WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenDiagnosticsChangeWhileAStartHoldsTheGate_ThenTheyArePublishedOnceItIsReleased()
    {
        // Arrange - a running wrapper without a connector, whose diagnostics are never sampled.
        var owner = new FakeConnectorOwner { Enabled = false };
        var host = new OwnedConnectorHost<FakeConnector>(owner, NullLogger.Instance)
        {
            DiagnosticsSampleInterval = TimeSpan.FromHours(1)
        };
        await host.StartRunAsync(CancellationToken.None);

        using var stopping = new CancellationTokenSource();
        var pump = new ManualSynchronizationContext();
        var loop = pump.Start(() => host.RunAsync(stopping.Token));

        // Holds the start in its own publish, which is the last thing it does with the gate.
        var publishing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePublish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.ApplyingDiagnostics = () =>
        {
            publishing.TrySetResult();
            releasePublish.Task.Wait(TestTimeouts.Default);
        };
        var start = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => host.StartAsync(CancellationToken.None));
        await publishing.Task.WaitAsync(TestTimeouts.Default);

        // Act - the signal wakes the loop, which finds the gate taken.
        host.Current!.Metrics.ReportError(new InvalidOperationException("Changed while the gate was held."));
        pump.RunNext();
        Assert.Equal(1, owner.AppliedDiagnosticsCount);

        releasePublish.SetResult();
        await start.WaitAsync(TestTimeouts.Default);
        pump.RunNext();

        // Assert
        Assert.Equal(2, owner.AppliedDiagnosticsCount);

        await stopping.CancelAsync();
        pump.RunNext();
        await loop.WaitAsync(TestTimeouts.Default);
    }
}
