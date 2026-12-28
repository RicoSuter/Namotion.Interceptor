using Microsoft.Extensions.Time.Testing;
using Namotion.ZWave.Network;

namespace Namotion.ZWave.Tests.Network;

public class WarningLimiterTests
{
    [Fact]
    public void WhenAWarningWasTakenWithinTheInterval_ThenTheNextIsRefusedUntilTheIntervalPassed()
    {
        // Arrange
        var time = new FakeTimeProvider();
        var limiter = new WarningLimiter(time, TimeSpan.FromMinutes(1));

        // Act
        var first = limiter.TryTake();
        var second = limiter.TryTake();
        time.Advance(TimeSpan.FromSeconds(59));
        var beforeInterval = limiter.TryTake();
        time.Advance(TimeSpan.FromSeconds(1));
        var afterInterval = limiter.TryTake();
        var afterTaken = limiter.TryTake();

        // Assert
        Assert.True(first);
        Assert.False(second);
        Assert.False(beforeInterval);
        Assert.True(afterInterval);
        Assert.False(afterTaken);
    }
}
