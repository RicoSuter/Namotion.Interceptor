using Xunit;

namespace Namotion.Devices.UniFi.Tests;

public class UniFiIntervalTests
{
    [Theory]
    [InlineData(0, UniFiConsole.DefaultPollingIntervalSeconds)]
    [InlineData(-10, UniFiConsole.DefaultPollingIntervalSeconds)]
    [InlineData(0.5, UniFiConsole.MinimumIntervalSeconds)]
    [InlineData(UniFiConsole.MinimumIntervalSeconds, UniFiConsole.MinimumIntervalSeconds)]
    [InlineData(60, 60)]
    [InlineData(UniFiConsole.MaximumIntervalSeconds, UniFiConsole.MaximumIntervalSeconds)]
    [InlineData(86400, UniFiConsole.MaximumIntervalSeconds)]
    [InlineData(0, UniFiConsole.DefaultRetryIntervalSeconds, UniFiConsole.DefaultRetryIntervalSeconds)]
    public void WhenAnIntervalIsConfigured_ThenItIsClampedOrFallsBackToTheDefault(
        double configuredSeconds, int expectedSeconds, int defaultSeconds = UniFiConsole.DefaultPollingIntervalSeconds)
    {
        // Act
        var effective = UniFiConsole.GetEffectiveInterval(TimeSpan.FromSeconds(configuredSeconds), defaultSeconds);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), effective);
    }
}
