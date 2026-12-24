using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Site.Reading.Values;
using HomeBlaze.Energy.Tests.Testing.Graph;
using HomeBlaze.Energy.Tests.Testing.Live;

namespace HomeBlaze.Energy.Tests.Site.Reading;

/// <summary>
/// How long a value counts after its device last reported it.
/// </summary>
public class LiveValueAgeTests
{
    private readonly PolledDevice _device = new();
    private readonly TestMeter _meter = new();

    [Fact]
    public async Task WhenAValueIsThreeMinutesOld_ThenItStillCounts()
    {
        // Arrange
        await using var site = CreateSite("/Meter/Power");
        site.Write(() => _meter.Power = 500m);

        // Act
        site.Advance(LiveValue.StaleTimeout);
        var atTheLimit = site.ReadSite();
        site.Advance(TimeSpan.FromSeconds(1));
        var later = site.ReadSite();

        // Assert
        Assert.Equal(500m, atTheLimit.Reading?.GridPower);
        Assert.Null(later.Reading);
    }

    [Fact]
    public async Task WhenTheDeviceAboveTheValueWasUpdated_ThenAnUnchangedValueStaysKnown()
    {
        // Arrange: a value that stays the same is not written again.
        await using var site = CreateSite("/Device/Meter/Power");
        site.Write(() => _device.Meter.Power = 500m);

        // Act
        var updated = site.ReadSiteFor(TimeSpan.FromHours(1), () => _device.LastUpdated = site.Now);
        var silent = site.ReadSiteFor(TimeSpan.FromMinutes(3.5));

        // Assert
        Assert.Equal(500m, updated.Reading?.GridPower);
        Assert.Null(silent.Reading);
    }

    [Fact]
    public async Task WhenAValueIsWrittenWithoutAnUpdateOfTheDevice_ThenItIsNew()
    {
        // Arrange: such as the status that a device reads right after a command.
        await using var site = CreateSite("/Device/Meter/Power");
        _device.LastUpdated = site.Now;
        site.Advance(TimeSpan.FromMinutes(10));

        // Act
        site.Write(() => _device.Meter.Power = 500m);
        var result = site.ReadSite();

        // Assert
        Assert.Equal(500m, result.Reading?.GridPower);
    }

    [Fact]
    public async Task WhenTheDeviceAboveTheValueIsDisconnected_ThenANewValueIsMissing()
    {
        // Arrange
        await using var site = CreateSite("/Device/Meter/Power");
        site.Write(() =>
        {
            _device.Meter.Power = 500m;
            _device.LastUpdated = site.Now;
            _device.IsConnected = false;
        });

        // Act
        var result = site.ReadSite();

        // Assert
        Assert.Equal(["Grid meter 1 ('/Device/Meter/Power') is offline."], result.Missing.Select(input => input.Message));
    }

    [Fact]
    public async Task WhenTheClockOfTheDeviceIsAhead_ThenItsValuesStillGetOld()
    {
        // Arrange
        await using var site = CreateSite("/Meter/Power");
        site.Write(() => _meter.Power = 500m, at: site.Now.AddHours(2));

        // Act
        var atFirst = site.ReadSite();
        var later = site.ReadSiteFor(TimeSpan.FromMinutes(3.5));

        // Assert
        Assert.Equal(500m, atFirst.Reading?.GridPower);
        Assert.Null(later.Reading);
    }

    [Fact]
    public async Task WhenTheClockOfTheDeviceIsBehind_ThenTheProblemSaysSo()
    {
        // Arrange
        await using var site = CreateSite("/Device/Meter/Power");

        // Act
        var behind = site.ReadSiteFor(TimeSpan.FromMinutes(5), () => site.Write(() => _device.Meter.Power = site.Now.Minute, at: site.Now.AddMinutes(-10)));
        var silent = site.ReadSiteFor(TimeSpan.FromMinutes(3.5));

        // Assert
        Assert.Equal(
            "Grid meter 1 ('/Device/Meter/Power') is reported with times that are more than 3 minutes old, so the clock of its device seems to be behind.",
            behind.Missing.Single().Message);
        Assert.DoesNotContain("clock", silent.Missing.Single().Message);
    }

    [Fact]
    public async Task WhenADeviceGetsSilent_ThenItsClockIsNotBlamed()
    {
        // Arrange: each report is first seen a moment later.
        await using var site = CreateSite("/Device/Meter/Power");
        site.ReadSiteFor(TimeSpan.FromMinutes(5), () => site.Write(() =>
        {
            _device.Meter.Power = site.Now.Minute;
            _device.LastUpdated = site.Now.AddSeconds(-25);
        }, at: site.Now.AddSeconds(-25)));

        // Act
        var result = site.ReadSiteFor(TimeSpan.FromMinutes(3));

        // Assert
        Assert.Equal("Grid meter 1 ('/Device/Meter/Power') has reported nothing for more than 3 minutes.", result.Missing.Single().Message);
    }

    [Fact]
    public async Task WhenTheClockIsSetBack_ThenAnOldValueStillGetsOld()
    {
        // Arrange
        await using var site = CreateSite("/Meter/Power");
        site.Write(() => _meter.Power = 500m);
        site.ReadSite();

        // Act
        site.SetClockBack(TimeSpan.FromHours(1));
        var result = site.ReadSiteFor(TimeSpan.FromMinutes(3.5));

        // Assert
        Assert.Null(result.Reading);
    }

    private LiveSite CreateSite(string path)
    {
        var site = new LiveSite(("Device", _device), ("Meter", _meter));
        site.Manager.Site = new EnergySite { GridMeters = [new PowerMeterReference { Path = path }] };
        return site;
    }
}
