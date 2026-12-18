using Namotion.Interceptor.Connectors.Diagnostics;
using Namotion.Interceptor.Testing;

namespace Namotion.Interceptor.Connectors.Tests.Diagnostics;

public class ConnectorDiagnosticsChangedTests
{
    private readonly ConnectorMetrics _metrics = new();
    private readonly ConnectorDiagnostics _diagnostics;

    public ConnectorDiagnosticsChangedTests()
    {
        _diagnostics = new ConnectorDiagnostics(_metrics);
    }

    [Fact]
    public void WhenLivenessChanges_ThenTheHandlerReadsTheNewValue()
    {
        // Arrange
        var observed = new List<bool?>();
        _diagnostics.Changed += () => observed.Add(_diagnostics.IsOperational);

        // Act
        _metrics.MarkStarted();
        _metrics.MarkOperational();
        _metrics.MarkNotOperational();
        _metrics.MarkOperational();
        _metrics.MarkStopped();

        // Assert
        Assert.Equal([null, true, false, true, false], observed);
    }

    [Fact]
    public void WhenLivenessIsReportedAgainUnchanged_ThenNothingIsRaised()
    {
        // Arrange
        _metrics.MarkStarted();
        _metrics.MarkNotOperational();
        var signalCount = 0;
        _diagnostics.Changed += () => signalCount++;

        // Act: stopping only latches the value that is already false, and the stop then rejects the last report.
        _metrics.MarkNotOperational();
        _metrics.MarkStopped();
        _metrics.MarkOperational();

        // Assert
        Assert.Equal(0, signalCount);
    }

    [Fact]
    public void WhenAnErrorIsReported_ThenTheHandlerReadsIt()
    {
        // Arrange
        var observed = new List<Exception?>();
        _diagnostics.Changed += () => observed.Add(_diagnostics.LastError);
        var error = new InvalidOperationException("Test");

        // Act
        _metrics.ReportError(error);
        _metrics.MarkStarted();

        // Assert
        Assert.Equal([error, null], observed);
    }

    [Fact]
    public void WhenLivenessChanges_ThenTheHandlerIsCalledOnThatThread()
    {
        // Arrange
        int? handlerThreadId = null;
        _diagnostics.Changed += () => handlerThreadId = Environment.CurrentManagedThreadId;

        // Act
        _metrics.MarkOperational();

        // Assert
        Assert.Equal(Environment.CurrentManagedThreadId, handlerThreadId);
    }

    [Fact]
    public void WhenAHandlerThrows_ThenTheConnectorAndTheOtherHandlersAreNotAffected()
    {
        // Arrange
        var signalCount = 0;
        _diagnostics.Changed += () => throw new InvalidOperationException("Test");
        _diagnostics.Changed += () => signalCount++;

        // Act
        _metrics.MarkOperational();

        // Assert
        Assert.Equal(1, signalCount);
        Assert.True(_diagnostics.IsOperational);
        Assert.Null(_diagnostics.LastError);
    }

    [Fact]
    public void WhenAHandlerIsRemoved_ThenItIsNotCalledAnymore()
    {
        // Arrange
        var signalCount = 0;
        void OnChanged() => signalCount++;
        _diagnostics.Changed += OnChanged;
        _metrics.MarkOperational();

        // Act
        _diagnostics.Changed -= OnChanged;
        _metrics.MarkNotOperational();

        // Assert
        Assert.Equal(1, signalCount);
    }

    [Fact]
    public async Task WhenAHandlerIsRunning_ThenAnotherThreadCanReportLiveness()
    {
        // Arrange: the first handler call stays inside the handler until the test releases it.
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _diagnostics.Changed += () =>
        {
            if (entered.TrySetResult())
            {
                release.Task.Wait(TestTimeouts.Default);
            }
        };
        var first = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(_metrics.MarkOperational);
        await entered.Task.WaitAsync(TestTimeouts.Default);

        // Act
        var second = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(_metrics.MarkNotOperational);

        // Assert
        await second.WaitAsync(TestTimeouts.Default / 2);
        Assert.False(_diagnostics.IsOperational);
        release.SetResult();
        await first.WaitAsync(TestTimeouts.Default);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenAnErrorIsReported_ThenTheSignalAllocatesNothing(bool hasHandler)
    {
        // Arrange
        if (hasHandler)
        {
            _diagnostics.Changed += static () => { };
        }

        var error = new InvalidOperationException("Test");

        // Act: the best of several rounds, because the runtime may allocate once, for example while it recompiles.
        var allocatedBytes = long.MaxValue;
        for (var round = 0; round < 10; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++)
            {
                _metrics.ReportError(error);
            }

            allocatedBytes = Math.Min(allocatedBytes, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        // Assert
        Assert.Equal(0, allocatedBytes);
    }
}
