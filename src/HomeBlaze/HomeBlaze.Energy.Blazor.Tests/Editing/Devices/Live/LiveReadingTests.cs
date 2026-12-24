using HomeBlaze.Energy.Blazor.Tests.Testing;
using Namotion.Interceptor;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Devices.Live;

/// <summary>A value of a device that is offline or stands still must not be taken for what happens now.</summary>
public class LiveReadingTests
{
    private const string Path = "/Gateway/Meter/MeasuredPower";

    [Fact]
    public void WhenTheGatewayOfAMeterIsNotConnected_ThenItsValueIsNotTheOneOfNow()
    {
        // Arrange
        var (installation, gateway) = Create(power: 1200m);
        var before = installation.Values.Read(Path);

        // Act
        gateway.IsConnected = false;
        var after = installation.Values.Read(Path);

        // Assert
        Assert.Equal((1200m, true, null, true), (before.Value, before.IsConnected, before.OutdatedAge, before.IsPresent));
        Assert.Equal((1200m, false, null, false), (after.Value, after.IsConnected, after.OutdatedAge, after.IsPresent));
    }

    [Theory]
    [InlineData(10, null)]
    [InlineData(25, 25)]
    public void WhenAValueHasNotChangedForLong_ThenItIsOld(int minutes, int? outdatedMinutes)
    {
        // Arrange
        var (installation, _) = Create(power: 1200m);

        // Act
        installation.Time.Advance(TimeSpan.FromMinutes(minutes));
        var reading = installation.Values.Read(Path);

        // Assert
        Assert.Equal(outdatedMinutes is { } expected ? TimeSpan.FromMinutes(expected) : null, reading.OutdatedAge);
        Assert.Equal(outdatedMinutes is null, reading.IsPresent);
    }

    [Fact]
    public void WhenTheDeviceWasReadSince_ThenAnUnchangedValueIsNotOld()
    {
        // Arrange
        var (installation, gateway) = Create(power: 1200m);
        installation.Time.Advance(TimeSpan.FromHours(1));

        // Act
        gateway.LastUpdated = installation.Time.GetUtcNow().AddMinutes(-1);

        // Assert
        Assert.Null(installation.Values.Read(Path).OutdatedAge);
    }

    [Fact]
    public void WhenNothingFlowsForHours_ThenThisIsStillWhatHappensNow()
    {
        // Arrange: a solar value is 0 the whole night.
        var (installation, _) = Create(power: 0m);

        // Act
        installation.Time.Advance(TimeSpan.FromHours(8));
        var reading = installation.Values.Read(Path);

        // Assert
        Assert.Equal((TimeSpan.FromHours(8), true), (reading.OutdatedAge, reading.IsPresent));
    }

    private static (TestInstallation Installation, TestGateway Gateway) Create(decimal power)
    {
        var installation = new TestInstallation();
        using (SubjectChangeContext.WithChangedTimestamp(installation.Time.GetUtcNow()))
        {
            var gateway = new TestGateway { Meter = new TestMeter() };
            installation.Add("Gateway", gateway);
            gateway.Meter.MeasuredPower = power;
            return (installation, gateway);
        }
    }
}
