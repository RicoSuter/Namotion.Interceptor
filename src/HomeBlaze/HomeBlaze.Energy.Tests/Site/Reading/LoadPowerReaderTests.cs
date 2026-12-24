using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Site.Reading;
using HomeBlaze.Energy.Tests.Testing.Graph;
using HomeBlaze.Energy.Tests.Testing.Live;

namespace HomeBlaze.Energy.Tests.Site.Reading;

/// <summary>
/// The power of a load for the allocation and for the surplus, also while its reading is older than the last command.
/// </summary>
public class LoadPowerReaderTests
{
    // 30 s until the command takes effect and the reporting delay.
    private static readonly TimeSpan LongestSettling = TimeSpan.FromMinutes(3.5);

    // The reporting delay and 1 min.
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromMinutes(4);

    private readonly PolledCharger _charger = new();

    [Fact]
    public async Task WhenThereWasNoCommand_ThenTheMeasuredPowerCounts()
    {
        // Arrange
        await using var site = CreateSite();
        Report(site, 5000m);

        // Act
        var reading = site.ReadLoad();

        // Assert
        Assert.Equal(new LoadPowerReading(5000m, 5000m, site.Now, null, null), reading);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(29, false)]
    [InlineData(30, true)]
    public async Task WhenTheReadingIsNotThirtySecondsNewerThanTheCommand_ThenTheLoadSettles(int reportedAfter, bool isSettled)
    {
        // Arrange
        await using var site = CreateSite();
        site.Advance(TimeSpan.FromMinutes(1));
        var command = new LoadCommand(LoadSetpoint.OfPower(8280m), site.Now - TimeSpan.FromSeconds(reportedAfter));
        Report(site, 5000m);

        // Act
        site.Advance(TimeSpan.FromSeconds(45));
        var reading = site.ReadLoad(command);

        // Assert
        Assert.Equal(
            isSettled
                ? new LoadPowerReading(5000m, 5000m, command.SentAt + TimeSpan.FromSeconds(30), null, null) { RunsOnSurplus = true }
                : new LoadPowerReading(null, 5000m, null, command.SentAt + LongestSettling, null) { RunsOnSurplus = true },
            reading);
    }

    [Theory]
    [InlineData(4140, 6900, true)]
    [InlineData(4140, 6950, true)]
    [InlineData(4140, 4200, false)]
    [InlineData(4140, 5500, false)]
    [InlineData(6900, 6900, false)]
    [InlineData(0, 6900, true)]
    public async Task WhenALaterReadingStillShowsThePowerFromBeforeTheCommand_ThenTheLoadSettlesUntilTheReportingDelayIsOver(
        int setpoint, int shown, bool isOld)
    {
        // Arrange
        await using var site = CreateSite();
        Report(site, 6900m);
        site.ReadLoad();
        var command = new LoadCommand(setpoint == 0 ? LoadSetpoint.Off : LoadSetpoint.OfPower(setpoint), site.Now);

        // Act
        site.Advance(TimeSpan.FromMinutes(3));
        Report(site, shown);
        var reading = site.ReadLoad(command);

        // Assert
        Assert.Equal(isOld ? (null, command.SentAt + LongestSettling) : ((decimal?)shown, null), (reading.Power, reading.SettlingUntil));

        // Act: then the device just does not follow.
        site.Advance(TimeSpan.FromSeconds(30));
        Report(site, shown);

        // Assert
        Assert.Equal(shown, site.ReadLoad(command).Power);
    }

    [Theory]
    [InlineData(9660, true)]
    [InlineData(9400, true)]
    [InlineData(6900, true)]
    [InlineData(4140, false)]
    [InlineData(5500, false)]
    public async Task WhenAReadingShowsWhatTheCommandBeforeTheLastOneHasAskedFor_ThenItIsOldAsWell(int shown, bool isOld)
    {
        // Arrange: no reading has shown the first command yet.
        await using var site = CreateSite();
        Report(site, 6900m);
        site.ReadLoad();
        var former = new LoadCommand(LoadSetpoint.OfPower(9660m), site.Now);
        site.Advance(TimeSpan.FromMinutes(1));
        Report(site, 6900m);
        site.ReadLoad(former);

        // Act: also while the call runs, when its time is always the present one.
        site.ReadLoad(new LoadCommand(LoadSetpoint.OfPower(4140m), site.Now));
        site.Advance(TimeSpan.FromSeconds(30));
        var command = new LoadCommand(LoadSetpoint.OfPower(4140m), site.Now);
        site.ReadLoad(command);
        site.Advance(TimeSpan.FromMinutes(3));
        Report(site, shown);
        var reading = site.ReadLoad(command);

        // Assert
        Assert.Equal(isOld ? null : shown, reading.Power);
    }

    [Theory]
    [InlineData(8280, 200, 200)]
    [InlineData(4140, 7000, 4140)]
    [InlineData(0, 7000, 0)]
    public async Task WhenTheLoadDrawsLessThanItGets_ThenTheSmallerOneCountsMeanwhile(int setpoint, int measuredDraw, int expectedCounted)
    {
        // Arrange
        await using var site = CreateSite();
        Report(site, 9000m);
        var command = new LoadCommand(setpoint == 0 ? LoadSetpoint.Off : LoadSetpoint.OfPower(setpoint), site.Now);

        // Act
        var reading = site.ReadLoad(command, measuredDraw);

        // Assert
        Assert.Equal(new LoadPowerReading(null, expectedCounted, null, site.Now + LongestSettling, null) { RunsOnSurplus = setpoint > 0 }, reading);
    }

    [Fact]
    public async Task WhenTheLoadWasHandedBackLast_ThenItCountsWithNothingUntilItsReading()
    {
        // Arrange: what it draws by itself is unknown, and too much would invent surplus.
        await using var site = CreateSite();
        Report(site, 5000m);

        // Act
        var reading = site.ReadLoad(new LoadCommand(LoadSetpoint.Normal, site.Now));

        // Assert
        Assert.Equal(new LoadPowerReading(null, 0m, null, site.Now + LongestSettling, null), reading);
    }

    [Fact]
    public async Task WhenTheAnswerOfAPollWasRequestedTooEarly_ThenTheTimeOfTheAnswerDoesNotCount()
    {
        // Arrange: requested 28 s after the command, and the answer takes 7 s.
        await using var site = CreateSite();
        var command = new LoadCommand(LoadSetpoint.OfPower(8280m), site.Now);
        site.Advance(TimeSpan.FromSeconds(35));
        site.Write(() =>
        {
            _charger.ChargingPower = 5000m;
            _charger.LastUpdated = command.SentAt + TimeSpan.FromSeconds(28);
        });

        // Act
        var reading = site.ReadLoad(command);

        // Assert
        Assert.Equal(command.SentAt + LongestSettling, reading.SettlingUntil);
    }

    [Theory]
    [InlineData(11040, 4140)]
    [InlineData(4140, 11040)]
    public async Task WhenNoPollFollowsACommandInTime_ThenItsOldReadingInventsNoSurplus(int powerBefore, int setpoint)
    {
        // Arrange: one poll after the command is lost.
        await using var site = CreateSite();
        Report(site, powerBefore);
        site.Advance(TimeSpan.FromSeconds(20));
        var command = new LoadCommand(LoadSetpoint.OfPower(setpoint), site.Now);

        // Act
        site.Advance(LongestSettling - TimeSpan.FromSeconds(1));
        var before = site.ReadLoad(command);
        site.Advance(TimeSpan.FromSeconds(1));
        var after = site.ReadLoad(command);

        // Assert: the other loads do not wait longer.
        Assert.NotNull(before.SettlingUntil);
        Assert.Equal(new LoadPowerReading(null, 4140m, null, null, null) { RunsOnSurplus = true }, after);
    }

    [Fact]
    public async Task WhenAChargerIsPolledSeldom_ThenItsReportingDelayDecidesHowLongItsPowerCounts()
    {
        // Arrange
        await using var site = CreateSite();
        site.SetLoad(new ChargerLoad { ChargerPath = "/Car", ReportingDelay = TimeSpan.FromMinutes(10) });
        Report(site, 5000m);

        // Act
        site.Advance(TimeSpan.FromMinutes(11));
        var atTheLimit = site.ReadLoad();
        site.Advance(TimeSpan.FromSeconds(1));
        var later = site.ReadLoad();

        // Assert
        Assert.Equal(5000m, atTheLimit.Power);
        Assert.Equal("Load 'Car' ('/Car') has reported nothing for more than 11 minutes.", later.Missing?.Message);
    }

    [Fact]
    public async Task WhenNoReadingFollowsACommand_ThenThePowerIsMissingAfterTheTimeout()
    {
        // Arrange
        await using var site = CreateSite();
        Report(site, 5000m);
        site.ReadLoad();
        var command = new LoadCommand(LoadSetpoint.OfPower(8280m), site.Now);

        // Act
        site.Advance(LoadTimeout);
        var atTheLimit = site.ReadLoad(command);
        site.Advance(TimeSpan.FromSeconds(1));
        var later = site.ReadLoad(command);

        // Assert
        Assert.Null(atTheLimit.Missing);
        Assert.Null(later.Power);
        Assert.Equal("Load 'Car' ('/Car') has reported nothing for more than 4 minutes.", later.Missing?.Message);
    }

    [Fact]
    public async Task WhenTheChargerIsOffline_ThenItsPowerIsMissingAfterTheTimeout()
    {
        // Arrange
        await using var site = CreateSite();
        Report(site, 5000m);
        site.ReadLoad();
        _charger.IsConnected = false;

        // Act
        site.Advance(LoadTimeout);
        var atTheLimit = site.ReadLoad(new LoadCommand(LoadSetpoint.OfPower(8280m), site.Now.AddHours(-1)));
        site.Advance(TimeSpan.FromSeconds(1));
        var later = site.ReadLoad();

        // Assert
        Assert.Equal(new LoadPowerReading(null, 8280m, null, null, null) { RunsOnSurplus = true }, atTheLimit);
        Assert.Equal("Load 'Car' ('/Car') is offline.", later.Missing?.Message);
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Optimize, true)]
    [InlineData(FlexibleLoadMode.Fast, false)]
    [InlineData(FlexibleLoadMode.Normal, false)]
    public async Task WhenALoadIsNotInModeOptimize_ThenItDoesNotRunOnSurplus(FlexibleLoadMode mode, bool runsOnSurplus)
    {
        // Arrange
        await using var site = CreateSite();
        site.Manager.Loads["Car"].Mode = mode;
        Report(site, 5000m);

        // Act
        var reading = site.ReadLoad(new LoadCommand(LoadSetpoint.OfPower(8280m), site.Now));

        // Assert
        Assert.Equal(runsOnSurplus, reading.RunsOnSurplus);
    }

    [Fact]
    public async Task WhenThePowerWasNeverKnown_ThenItIsMissingAtOnce()
    {
        // Arrange
        await using var site = CreateSite();

        // Act
        var reading = site.ReadLoad();

        // Assert
        Assert.Equal((null, 0m), (reading.Power, reading.CountedPower));
        Assert.Equal("Load 'Car' ('/Car') reports no power.", reading.Missing?.Message);
    }

    [Fact]
    public async Task WhenTheChargerWaitsInAQueue_ThenItDoesNotLookLikeAFullCar()
    {
        // Arrange
        await using var site = CreateSite();
        Report(site, 0m);
        _charger.IsWaitingForPower = true;

        // Act: also right after a command it draws nothing, so its setpoint would invent surplus.
        var reading = site.ReadLoad(new LoadCommand(LoadSetpoint.OfPower(8280m), site.Now));

        // Assert
        Assert.Equal(new LoadPowerReading(null, 0m, null, null, null) { RunsOnSurplus = true }, reading);
    }

    [Fact]
    public async Task WhenTheClockWasSetBackAfterACommand_ThenTheReadingCounts()
    {
        // Arrange: otherwise no reading would count until the clock is where it was.
        await using var site = CreateSite();
        var command = new LoadCommand(LoadSetpoint.OfPower(8280m), site.Now);
        site.SetClockBack(TimeSpan.FromHours(1));
        Report(site, 5000m);

        // Act
        var reading = site.ReadLoad(command);

        // Assert
        Assert.Equal(5000m, reading.Power);
    }

    [Fact]
    public async Task WhenTheClockOfTheChargerIsAhead_ThenAnOldReadingIsNotNewerThanTheCommand()
    {
        // Arrange
        await using var site = CreateSite();
        site.Write(() => _charger.ChargingPower = 5000m, at: site.Now.AddHours(1));
        site.ReadLoad();

        // Act
        var reading = site.ReadLoad(new LoadCommand(LoadSetpoint.OfPower(8280m), site.Now));

        // Assert
        Assert.Equal(new LoadPowerReading(null, 5000m, null, site.Now + LongestSettling, null) { RunsOnSurplus = true }, reading);
    }

    [Theory]
    [InlineData("/Nowhere", "was not found")]
    [InlineData("/Grid", "leads to no vehicle charger")]
    public async Task WhenThePathLeadsToNoCharger_ThenItsPowerIsMissing(string path, string problem)
    {
        // Arrange
        await using var site = new LiveSite();
        site.SetLoad(new ChargerLoad { ChargerPath = path });

        // Act
        var reading = site.ReadLoad();

        // Assert
        Assert.Equal($"Load 'Car' ('{path}') {problem}.", reading.Missing?.Message);
    }

    private LiveSite CreateSite()
    {
        var site = new LiveSite(("Car", _charger));
        site.SetLoad(new ChargerLoad { ChargerPath = "/Car" });
        return site;
    }

    private void Report(LiveSite site, decimal power) => site.Write(() =>
    {
        _charger.ChargingPower = power;
        _charger.LastUpdated = site.Now;
    });
}
