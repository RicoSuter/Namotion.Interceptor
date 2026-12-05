using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Network;

namespace Namotion.ZWave.Tests.Network;

public class ReportWaiterTests
{
    private static readonly SwitchBinaryReport Report = new() { CurrentValue = SwitchBinaryCurrentValue.On };

    [Fact]
    public async Task WhenTheReportMatches_ThenTheWaiterCompletesWithIt()
    {
        // Arrange
        var waiter = ReportWaiter.Create<SwitchBinaryReport>(1, null, new SwitchBinaryGet());

        // Act
        var completed = waiter.TryComplete(Received(Report, 1));

        // Assert
        Assert.True(completed);
        Assert.Same(Report, await waiter.Report.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public void WhenTheReportComesFromAnotherEndpoint_ThenTheWaiterKeepsWaiting()
    {
        // Arrange
        var waiter = ReportWaiter.Create<SwitchBinaryReport>(1, null, new SwitchBinaryGet());

        // Act
        var completed = waiter.TryComplete(Received(Report, 2));

        // Assert
        Assert.False(completed);
        Assert.False(waiter.Report.IsCompleted);
    }

    [Fact]
    public void WhenAnotherCommandOfTheCommandClassArrives_ThenTheWaiterKeepsWaiting()
    {
        // Arrange
        var waiter = ReportWaiter.Create<SwitchBinaryReport>(0, null, new SwitchBinaryGet());

        // Act
        var completed = waiter.TryComplete(Received(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }, 0));

        // Assert
        Assert.False(completed);
        Assert.False(waiter.Report.IsCompleted);
    }

    [Fact]
    public void WhenAnUnknownCommandWithTheSameIdsArrives_ThenTheWaiterKeepsWaiting()
    {
        // Arrange
        var waiter = ReportWaiter.Create<SwitchBinaryReport>(0, null, new SwitchBinaryGet());
        var malformed = new UnknownCommand(ZWaveCommandClassId.SwitchBinary, SwitchBinaryReport.CommandId, ReadOnlyMemory<byte>.Empty, UnknownCommandReason.Malformed);

        // Act
        var completed = waiter.TryComplete(Received(malformed, 0));

        // Assert
        Assert.False(completed);
        Assert.False(waiter.Report.IsCompleted);
    }

    [Fact]
    public void WhenThePredicateRejectsTheReport_ThenTheWaiterKeepsWaiting()
    {
        // Arrange
        var waiter = ReportWaiter.Create<SwitchBinaryReport>(0, report => report.CurrentValue == SwitchBinaryCurrentValue.Off, new SwitchBinaryGet());

        // Act
        var completed = waiter.TryComplete(Received(Report, 0));

        // Assert
        Assert.False(completed);
        Assert.False(waiter.Report.IsCompleted);
    }

    [Fact]
    public async Task WhenThePredicateThrows_ThenTheWaiterFailsWithItsException()
    {
        // Arrange
        var waiter = ReportWaiter.Create<SwitchBinaryReport>(0, _ => throw new InvalidOperationException("The predicate failed."), new SwitchBinaryGet());

        // Act
        var completed = waiter.TryComplete(Received(Report, 0));

        // Assert
        Assert.True(completed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => waiter.Report.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenASecondMatchingReportArrives_ThenTheWaiterKeepsTheFirst()
    {
        // Arrange
        var waiter = ReportWaiter.Create<SwitchBinaryReport>(0, null, new SwitchBinaryGet());
        waiter.TryComplete(Received(Report, 0));

        // Act
        var completed = waiter.TryComplete(Received(new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off }, 0));

        // Assert
        Assert.False(completed);
        Assert.Same(Report, await waiter.Report.WaitAsync(TestTimeouts.Default));
    }

    private static ZWaveReceivedCommand Received(IZWaveCommand command, byte endpoint) =>
        new(command, endpoint, ZWaveEncapsulationLayers.None, null);
}
