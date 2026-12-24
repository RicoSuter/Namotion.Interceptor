using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Site.Reading;
using HomeBlaze.Energy.Tests.Testing.Graph;
using HomeBlaze.Energy.Tests.Testing.Live;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Energy.Tests.Site.Reading;

/// <summary>
/// A grid meter whose device still reports, but always the same power.
/// </summary>
public class FrozenMeterTests
{
    private const string Problem = "Grid meter 1 ('/Grid/Meter/Power') does not react to a change of 4.1 kW, so it seems to stand still.";

    private const string SteadyProblem =
        "Grid meter 1 ('/Grid/Meter/Power') shows exactly the same value for more than 10 minutes, so it seems to stand still.";

    private readonly PolledDevice _grid = new();
    private readonly PolledDevice _battery = new();

    [Theory]
    [InlineData(5000, 900, false)]
    [InlineData(5000, 4001, true)]
    [InlineData(5000, 4000, false)]
    [InlineData(0, 1000, false)]
    public async Task WhenTheGridPowerStaysWhileALoadChanges_ThenItIsMissingFromOneKilowattOn(int powerBefore, int powerAfter, bool isKnown)
    {
        // Arrange
        await using var site = CreateSite();
        Read(site, powerBefore, minutes: 3);

        // Act
        var result = Read(site, powerAfter, minutes: 2);

        // Assert
        Assert.Equal(isKnown, result.Reading is not null);
    }

    [Fact]
    public async Task WhenTheGridPowerStaysWhileALoadChanges_ThenItIsMissingUntilItChangesAgain()
    {
        // Arrange
        await using var site = CreateSite();
        Read(site, 0m, minutes: 3);

        // Act: the load goes back, a battery changes, and the device is offline for a moment.
        var soon = Read(site, 4140m, minutes: 0.5);
        var frozen = Read(site, 4140m, minutes: 1);
        site.Write(() => _battery.Meter.BatteryPower = 1000m);
        var withBattery = Read(site, 0m, minutes: 3);
        _grid.IsConnected = false;
        Read(site, 0m, minutes: 0.5);
        _grid.IsConnected = true;
        var backOnline = Read(site, 0m, minutes: 0.5);
        site.Write(() => _grid.Meter.Power = -2400m);
        var changed = Read(site, 0m, minutes: 3);

        // Assert
        Assert.NotNull(soon.Reading);
        Assert.Equal(Problem, frozen.Missing.Single().Message);
        Assert.Equal(Problem, withBattery.Missing.Single().Message);
        Assert.Equal(Problem, backOnline.Missing.Single().Message);
        Assert.NotNull(changed.Reading);
    }

    [Fact]
    public async Task WhenTheBatteryBalancesTheChange_ThenTheGridPowerMayStay()
    {
        // Arrange
        await using var site = CreateSite();
        Read(site, 0m, minutes: 3);

        // Act
        site.Write(() => _battery.Meter.BatteryPower = 4140m);
        var result = Read(site, 4140m, minutes: 10);

        // Assert
        Assert.NotNull(result.Reading);
    }

    [Fact]
    public async Task WhenTheGridPowerChangedBeforeTheReadingOfTheLoad_ThenItIsNotFrozen()
    {
        // Arrange: the grid shows the load at once, its own reading follows later.
        await using var site = CreateSite();
        Read(site, 0m, minutes: 3);
        site.Write(() => _grid.Meter.Power = 1640m);
        Read(site, null, minutes: 1.5);

        // Act
        var result = Read(site, 4140m, minutes: 10);

        // Assert
        Assert.NotNull(result.Reading);
    }

    [Fact]
    public async Task WhenTheFirstReadingAfterTheGridPowerIsStillTheOldOne_ThenItIsNotFrozen()
    {
        // Arrange: the cloud of the charger shows the start of the car later than the grid meter.
        await using var site = CreateSite();
        Read(site, 0m, minutes: 3);
        site.Write(() => _grid.Meter.Power = 1640m);
        Read(site, 0m, minutes: 1);

        // Act
        var result = Read(site, 4140m, minutes: 10);

        // Assert
        Assert.NotNull(result.Reading);
    }

    [Fact]
    public async Task WhenTheClockIsSetBackAfterAChangeOfAMeter_ThenALaterChangeOfTheLoadIsStillNoticed()
    {
        // Arrange
        await using var site = CreateSite();
        Read(site, 0m, minutes: 90);
        site.Write(() => _battery.Meter.BatteryPower = 1000m);
        Read(site, 0m, minutes: 0.5);

        // Act
        site.SetClockBack(TimeSpan.FromHours(1));
        Read(site, 0m, minutes: 2);
        var result = Read(site, 4140m, minutes: 2);

        // Assert
        Assert.Equal(Problem, result.Missing[0].Message);
    }

    [Theory]
    [InlineData(230)]
    [InlineData(690)]
    public async Task WhenTheLoadCreepsUp_ThenTheSumOfItsStepsCounts(int step)
    {
        // Arrange
        await using var site = CreateSite();
        Read(site, 5520m, minutes: 3);

        // Act
        var results = Enumerable.Range(1, 5).Select(count => Read(site, 5520m + count * step, minutes: 1.5)).ToArray();

        // Assert
        Assert.NotNull(results[0].Reading);
        Assert.Equal(step == 230, results[3].Reading is not null);
        Assert.Contains("does not react to a change of", results[4].Missing.Single().Message);
    }

    [Theory]
    [InlineData(-2500, null, 10)]
    [InlineData(0, null, 10)]
    [InlineData(-2500, 0, 15)]
    [InlineData(0, 0, 15)]
    [InlineData(-300, -1000, 10)]
    [InlineData(300, 1000, 10)]
    [InlineData(-299, -1000, null)]
    [InlineData(299, 1000, null)]
    [InlineData(-250, 120, 15)]
    [InlineData(-250, -120, 15)]
    [InlineData(-250, 121, null)]
    [InlineData(-2500, 120, 15)]
    [InlineData(-2500, 121, 10)]
    public async Task WhenTheGridPowerStaysWhileALoadRunsOnSurplus_ThenItIsMissingAfterAWhile(int gridPower, int? batteryPower, int? expectedMinutes)
    {
        // Arrange
        await using var site = CreateSite(hasBattery: batteryPower is not null);
        site.Write(() => (_grid.Meter.Power, _battery.Meter.BatteryPower) = (gridPower, batteryPower));

        // Act
        var minutes = ReadUntilMissing(site, maximumMinutes: 120, out var result);

        // Assert: it is first seen 30 s after the start.
        Assert.Equal(expectedMinutes + 0.5, minutes);
        Assert.Equal(expectedMinutes is null ? null : SteadyProblem, result.Missing.SingleOrDefault()?.Message);
    }

    [Theory]
    [InlineData(90, 90, 15)]
    [InlineData(90, 0, 15)]
    [InlineData(-90, 90, 15)]
    [InlineData(90, 1000, null)]
    [InlineData(1000, -1000, null)]
    public async Task WhenThereAreTwoBatteries_ThenEachOneRestsOrWorksByItself(int firstPower, int secondPower, int? expectedMinutes)
    {
        // Arrange
        await using var site = CreateSite();
        site.Manager.Site.Batteries =
        [
            .. site.Manager.Site.Batteries,
            new BatteryReference { PowerPath = "/Second/Meter/BatteryPower", LevelPath = "/Battery/Meter/BatteryLevel", Capacity = 10m }
        ];
        var second = new PolledDevice();
        site.Add("Second", second);
        site.Write(() => (_grid.Meter.Power, _battery.Meter.BatteryPower, second.Meter.BatteryPower) = (-250m, firstPower, secondPower));

        // Act
        var minutes = ReadUntilMissing(site, maximumMinutes: 60, out _, () => second.LastUpdated = site.Now);

        // Assert
        Assert.Equal(expectedMinutes + 0.5, minutes);
    }

    [Fact]
    public async Task WhenNoLoadRunsOnSurplus_ThenTheGridPowerMayStay()
    {
        // Arrange
        await using var site = CreateSite(hasBattery: false);

        // Act
        var before = Read(site, 4140m, minutes: 60);
        var minutes = ReadUntilMissing(site, maximumMinutes: 60, out _);

        // Assert: only the time since the load runs on surplus counts.
        Assert.NotNull(before.Reading);
        Assert.Equal(10.0, minutes);
    }

    [Fact]
    public async Task WhenTheBatteryStopsToWorkNearZero_ThenTheTimeBeginsThen()
    {
        // Arrange
        await using var site = CreateSite();
        site.Write(() => (_grid.Meter.Power, _battery.Meter.BatteryPower) = (10m, 1000m));
        Read(site, 4140m, minutes: 60, runsOnSurplus: true);
        site.Write(() => _battery.Meter.BatteryPower = 0m);

        // Act
        var minutes = ReadUntilMissing(site, maximumMinutes: 60, out _);

        // Assert
        Assert.Equal(15.0, minutes);
    }

    [Fact]
    public async Task WhenARestingBatteryReportsSomeWatts_ThenAChangeOfTheLoadIsStillNoticed()
    {
        // Arrange
        await using var site = CreateSite();
        Read(site, 0m, minutes: 3);

        // Act
        SiteReadingResult? result = null;
        for (var cycle = 0; cycle < 4; cycle++)
        {
            site.Write(() => _battery.Meter.BatteryPower = 90m + cycle);
            result = Read(site, 4140m, minutes: 0.5);
        }

        // Assert
        Assert.Equal(Problem, result?.Missing.Single().Message);
    }

    [Fact]
    public async Task WhenTheGridPowerStoodStill_ThenItIsMissingUntilItChanges()
    {
        // Arrange
        await using var site = CreateSite(hasBattery: false);
        ReadUntilMissing(site, maximumMinutes: 60, out _);

        // Act: the loads are given back.
        var givenBack = Read(site, 11040m, minutes: 20);
        site.Write(() => _grid.Meter.Power = -2499m);
        var changed = Read(site, 11040m, minutes: 5);

        // Assert
        Assert.Equal(SteadyProblem, givenBack.Missing.Single().Message);
        Assert.NotNull(changed.Reading);
    }

    [Fact]
    public async Task WhenOnlyTheLastWattChangesEveryNineMinutes_ThenTheMeterIsHealthy()
    {
        // Arrange
        await using var site = CreateSite(hasBattery: false);

        // Act & Assert
        for (var change = 0; change < 20; change++)
        {
            site.Write(() => _grid.Meter.Power = -2500m - change % 2);
            Assert.NotNull(Read(site, 4140m, minutes: 9, runsOnSurplus: true).Reading);
        }
    }

    [Fact]
    public async Task WhenTheGridPowerIsBackAtTheSameValueInEveryCycle_ThenTheMeterIsHealthy()
    {
        // Arrange
        await using var site = CreateSite(hasBattery: false);

        // Act: it changes and goes back between two cycles.
        var minutes = ReadUntilMissing(site, maximumMinutes: 60, out _, () => (_grid.Meter.Power, _grid.Meter.Power) = (-2600m, -2500m));

        // Assert
        Assert.Null(minutes);
    }

    [Fact]
    public async Task WhenTheDeviceGetsSilentWhileItsPowerStays_ThenTheSilenceIsTheProblem()
    {
        // Arrange
        await using var site = CreateSite(hasBattery: false);
        Read(site, 4140m, minutes: 9, runsOnSurplus: true);

        // Act
        site.Advance(TimeSpan.FromMinutes(5));
        var result = site.ReadSite(("Car", CreateReading(site, 4140m, runsOnSurplus: true)));

        // Assert
        Assert.Contains("has reported nothing", result.Missing.Single().Message);
    }

    [Fact]
    public async Task WhenTheClockIsSetBack_ThenTheMeterIsStillNoticed()
    {
        // Arrange
        await using var site = CreateSite(hasBattery: false);
        Read(site, 4140m, minutes: 90);
        Read(site, 4140m, minutes: 5, runsOnSurplus: true);

        // Act
        site.SetClockBack(TimeSpan.FromHours(1));
        var minutes = ReadUntilMissing(site, maximumMinutes: 60, out _);

        // Assert
        Assert.Equal(10.5, minutes);
    }

    [Fact]
    public async Task WhenACalculatedPowerStaysWhileOneOfItsSourcesChanges_ThenItStandsStill()
    {
        // Arrange: something else of the device changes all the time.
        await using var site = CreateSite(hasBattery: false);
        site.AddVirtual("Virtual", new Dictionary<string, VirtualProperty>
        {
            ["Power"] = new()
            {
                Expression = "/Grid/Meter/Power + 0 * /Grid/Meter/BatteryPower",
                DataType = VirtualDataType.Number,
                State = new VirtualState { Unit = StateUnit.Watt }
            }
        });
        site.Manager.Site.GridMeters[0].Path = "/Virtual/Power";

        // Act
        var minutes = ReadUntilMissing(site, maximumMinutes: 60, out _, () => _grid.Meter.BatteryPower = site.Now.Second + site.Now.Minute);

        // Assert
        Assert.Equal(10.5, minutes);
    }

    [Fact]
    public async Task WhenOneCarTakesOverFromAnother_ThenTheGridPowerMayStay()
    {
        // Arrange: without any noise, the grid power is the same before and after, whenever the chargers are polled.
        foreach (var (firstOffset, secondOffset, changedAt) in Offsets)
        {
            // Act
            var result = await RunTwoCarsAsync(firstOffset, secondOffset, time => (time < changedAt ? 4140m : 0m, time < changedAt ? 0m : 4140m));

            // Assert
            Assert.True(result.Reading is not null, $"{firstOffset}, {secondOffset}, {changedAt}: {result.Missing.FirstOrDefault()?.Message}");
        }
    }

    [Fact]
    public async Task WhenTwoCarsChangeTogether_ThenTheirSumCounts()
    {
        // Arrange: each of them alone changes by less than 1 kW.
        foreach (var (firstOffset, secondOffset, changedAt) in Offsets.Where(offset => offset.ChangedAt >= 240))
        {
            // Act
            var result = await RunTwoCarsAsync(firstOffset, secondOffset, time => time < changedAt ? (4140m, 4140m) : (4830m, 4830m));

            // Assert
            Assert.Contains("does not react to a change of 1.4 kW", result.Missing.Single().Message);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenAnotherLoadIsMissing_ThenTheMeterIsStillNoticed(bool wasKnown)
    {
        // Arrange
        await using var site = CreateSite();
        var missing = new LoadPowerReading(null, 0m, null, null, new MissingInput("Load 'Other'", "/Other", "is offline"));
        ReadTwo(1380m, wasKnown ? CreateReading(site, 0m) : missing, minutes: 3);

        // Act
        var result = ReadTwo(5520m, missing, minutes: 3);

        // Assert
        Assert.Equal(Problem, result.Missing.Single().Message);

        SiteReadingResult ReadTwo(decimal power, LoadPowerReading other, double minutes) => ReadFor(
            site, minutes, () => [("Car", CreateReading(site, power)), ("Other", other.Power is null ? other : CreateReading(site, 0m))]);
    }

    /// <summary>Two offsets of the polls and the time of a change in seconds.</summary>
    private static IEnumerable<(int First, int Second, int ChangedAt)> Offsets =>
        from first in new[] { 0, 30, 60, 90 }
        from second in new[] { 0, 30, 60, 90 }
        from changedAt in Enumerable.Range(0, 11)
        select (first, second, changedAt * 30 + 15);

    /// <summary>Reads two cars that are polled every 2 min for 10 min, while the grid power has stayed the same since the start.</summary>
    private async Task<SiteReadingResult> RunTwoCarsAsync(int firstOffset, int secondOffset, Func<int, (decimal First, decimal Second)> getPowers)
    {
        await using var site = CreateSite();
        (_grid.LastUpdated, _battery.LastUpdated) = (site.Now, site.Now);
        var (first, second) = (CreateReading(site, getPowers(0).First), CreateReading(site, getPowers(0).Second));
        var time = 0;
        return ReadFor(site, minutes: 10, () =>
        {
            time += 30;
            first = time % 120 == firstOffset ? CreateReading(site, getPowers(time).First) : first;
            second = time % 120 == secondOffset ? CreateReading(site, getPowers(time).Second) : second;
            return [("First", first), ("Second", second)];
        });
    }

    /// <summary>Reads until the site is missing while a load runs on surplus, and returns the minutes, or null when it never is.</summary>
    private double? ReadUntilMissing(LiveSite site, double maximumMinutes, out SiteReadingResult result, Action? change = null)
    {
        var minutes = 0d;
        do
        {
            site.Write(() => change?.Invoke());
            result = Read(site, 4140m, minutes: 0.5, runsOnSurplus: true);
            minutes += 0.5;
        }
        while (result.Reading is not null && minutes < maximumMinutes);

        return result.Reading is null ? minutes : null;
    }

    private LiveSite CreateSite(bool hasBattery = true)
    {
        var site = new LiveSite(("Grid", _grid), ("Battery", _battery));
        site.Manager.Site = new EnergySite
        {
            GridMeters = [new PowerMeterReference { Path = "/Grid/Meter/Power" }],
            Batteries = hasBattery
                ? [new BatteryReference { PowerPath = "/Battery/Meter/BatteryPower", LevelPath = "/Battery/Meter/BatteryLevel", Capacity = 10m }]
                : []
        };
        site.Write(() =>
        {
            _grid.Meter.Power = -2500m;
            (_battery.Meter.BatteryPower, _battery.Meter.BatteryLevel) = (0m, 0.6m);
        });
        site.Write(() => (_grid.LastUpdated, _battery.LastUpdated) = (site.Now, site.Now));
        return site;
    }

    /// <summary>Reads the site while both devices report and a load is read with a power, or is not known.</summary>
    private SiteReadingResult Read(LiveSite site, decimal? power, double minutes, bool runsOnSurplus = false) =>
        ReadFor(site, minutes, () => [("Car", CreateReading(site, power, runsOnSurplus))]);

    private SiteReadingResult ReadFor(LiveSite site, double minutes, Func<(string, LoadPowerReading)[]> readLoads)
    {
        SiteReadingResult? result = null;
        for (var cycle = 0; cycle < minutes * 2; cycle++)
        {
            site.Advance(TimeSpan.FromSeconds(30));
            (_grid.LastUpdated, _battery.LastUpdated) = (site.Now, site.Now);
            result = site.ReadSite(readLoads());
        }

        return result!;
    }

    private static LoadPowerReading CreateReading(LiveSite site, decimal? power, bool runsOnSurplus = false) =>
        new(power, power ?? 0m, power is null ? null : site.Now, null, null) { RunsOnSurplus = runsOnSurplus };
}
