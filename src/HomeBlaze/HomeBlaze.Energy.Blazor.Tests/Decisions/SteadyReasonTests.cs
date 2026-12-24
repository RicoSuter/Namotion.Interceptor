using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Decisions;
using HomeBlaze.Energy.Blazor.Tests.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Decisions;

public class SteadyReasonTests
{
    private static readonly TimeSpan StopDelay = TimeSpan.FromMinutes(5);

    [Theory]
    [InlineData(LoadReasonKind.StoppingSoon, 0, true)]
    [InlineData(LoadReasonKind.StoppingSoon, 30, true)]
    [InlineData(LoadReasonKind.StoppingSoon, 60, false)]
    [InlineData(LoadReasonKind.StoppingSoon, 300, false)]
    [InlineData(LoadReasonKind.KeptRunning, 0, false)]
    public void WhenALoadWouldStop_ThenOnlyTheFirstMinuteIsShort(LoadReasonKind kind, int seconds, bool expected)
    {
        // Arrange
        var reason = new LoadReason(kind, TestResults.Now.AddSeconds(-seconds) + StopDelay);

        // Act & Assert
        Assert.Equal(expected, SteadyReason.IsShortDeficit(reason, TestResults.Now, StopDelay));
    }
}
