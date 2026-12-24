using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Surplus;
using HomeBlaze.Energy.Tests.Testing.Graph;
using HomeBlaze.Energy.Tests.Testing.Live;

namespace HomeBlaze.Energy.Tests.Site.Reading;

/// <summary>
/// What becomes of the values of grid meters and batteries.
/// </summary>
public class SiteReaderTests
{
    private readonly TestMeter _first = new();
    private readonly TestMeter _second = new();

    [Fact]
    public async Task WhenThereAreSeveralMetersAndBatteries_ThenTheyAreAddedWithTheirSigns()
    {
        // Arrange
        await using var site = CreateSite();
        site.Manager.Site = new EnergySite
        {
            GridMeters = [new PowerMeterReference { Path = "/First/Power" }, new PowerMeterReference { Path = "/Second/Power", IsInverted = true }],
            Batteries =
            [
                new BatteryReference { PowerPath = "/First/BatteryPower", LevelPath = "/First/BatteryLevel", Capacity = 10m },
                new BatteryReference { PowerPath = "/Second/BatteryPower", LevelPath = "/Second/BatteryLevel", Capacity = 30m, IsInverted = true }
            ]
        };
        site.Write(() =>
        {
            (_first.Power, _second.Power) = (-2000m, 500m);
            (_first.BatteryPower, _first.BatteryLevel) = (1000m, 0.2m);
            (_second.BatteryPower, _second.BatteryLevel) = (3000m, 0.6m);
        });

        // Act
        var result = site.ReadSite();

        // Assert
        Assert.Equal(new SiteReading(-2500m, -2000m, 0.5m), result.Reading);
        Assert.Empty(result.Missing);
    }

    [Fact]
    public async Task WhenThereIsNoBattery_ThenTheReadingHasNone()
    {
        // Arrange
        await using var site = CreateSite();
        site.Write(() => _first.Power = -2000m);

        // Act
        var result = site.ReadSite();

        // Assert
        Assert.Equal(new SiteReading(-2000m, null, null), result.Reading);
    }

    [Fact]
    public async Task WhenAProductionMeterHasNoValue_ThenTheSiteIsStillKnown()
    {
        // Arrange: the surplus is what the grid meter and the battery say, the simulation alone needs the production.
        await using var site = CreateSite();
        site.Manager.Site.ProductionMeters = [new PowerMeterReference { Path = "/Second/Power" }];
        site.Write(() => _first.Power = -2000m);

        // Act
        var result = site.ReadSite();

        // Assert
        Assert.NotNull(result.Reading);
    }

    [Fact]
    public async Task WhenOneMeterOfTwoIsSilent_ThenOnlyThatOneIsMissing()
    {
        // Arrange
        await using var site = CreateSite();
        site.Manager.Site.GridMeters = [new PowerMeterReference { Path = "/First/Power" }, new PowerMeterReference { Path = "/Second/Power" }];
        site.Write(() => (_first.Power, _second.Power) = (-2000m, 500m));
        site.Advance(TimeSpan.FromMinutes(3.5));
        site.Write(() => _first.Power = -2100m);

        // Act
        var result = site.ReadSite();

        // Assert
        Assert.Null(result.Reading);
        Assert.Equal(["Grid meter 2 ('/Second/Power') has not changed for more than 3 minutes, and its device does not say when it was last read."], result.Missing.Select(input => input.Message));
    }

    [Fact]
    public async Task WhenSeveralInputsAreMissing_ThenEachIsNamedWithItsProblem()
    {
        // Arrange
        await using var site = CreateSite();
        site.Add("Third", new PolledDevice { IsConnected = false });
        site.Manager.Site = new EnergySite
        {
            GridMeters =
            [
                new PowerMeterReference { Path = "/First/Power" },
                new PowerMeterReference { Path = "/Nowhere/Power" },
                new PowerMeterReference { Path = "/First/Name" },
                new PowerMeterReference { Path = "/First/PowerInKilowatts" },
                new PowerMeterReference { Path = "/Third/Meter/Power" }
            ],
            Batteries = [new BatteryReference { PowerPath = "/Second/BatteryPower", LevelPath = "/Second/BatteryLevel", Capacity = 10m }]
        };
        site.Write(() =>
        {
            (_first.Name, _first.PowerInKilowatts) = ("Meter", 2m);
            (_second.BatteryPower, _second.BatteryLevel) = (0m, 55m);
        });

        // Act
        var result = site.ReadSite();

        // Assert
        Assert.Equal(
            [
                "Grid meter 1 ('/First/Power') reports no power.",
                "Grid meter 2 ('/Nowhere/Power') was not found.",
                "Grid meter 3 ('/First/Name') leads to no number.",
                "Grid meter 4 ('/First/PowerInKilowatts') has the unit Kilowatt instead of Watt.",
                "Grid meter 5 ('/Third/Meter/Power') is offline.",
                "Battery 1 ('/Second/BatteryLevel') reports a level that is not from 0 to 1."
            ],
            result.Missing.Select(input => input.Message));
    }

    [Fact]
    public async Task WhenTheLevelIsMissing_ThenTheKnownPowerDoesNotHelp()
    {
        // Arrange
        await using var site = CreateSiteWithBattery();
        site.Write(() => (_first.Power, _first.BatteryPower) = (0m, -1000m));

        // Act
        var result = site.ReadSite();

        // Assert
        Assert.Null(result.Reading);
        Assert.Equal(["Battery 1 ('/First/BatteryLevel') reports no level."], result.Missing.Select(input => input.Message));
    }

    [Fact]
    public async Task WhenTheBatteryReportsNoPowerAtTheSameLevel_ThenItIsIdle()
    {
        // Arrange
        await using var site = CreateSiteWithBattery();
        site.Write(() => (_first.BatteryPower, _first.BatteryLevel) = (-1000m, 0.99m));
        site.ReadSite();

        // Act
        var result = site.ReadSiteFor(TimeSpan.FromHours(1), () => site.Write(() =>
        {
            _first.Power = site.Now.Minute;
            (_first.BatteryPower, _first.BatteryLevel) = (null, site.Now.Second == 0 ? 0.99m : 1m);
        }));

        // Assert
        Assert.Equal(0m, result.Reading!.BatteryPower);
    }

    [Fact]
    public async Task WhenTheLevelChangesWithoutAPower_ThenThePowerIsMissingUntilItIsKnown()
    {
        // Arrange
        await using var site = CreateSiteWithBattery();
        site.Write(() => (_first.Power, _first.BatteryPower, _first.BatteryLevel) = (0m, 1000m, 0.5m));
        site.ReadSite();
        site.Write(() => (_first.BatteryPower, _first.BatteryLevel) = (null, 0.48m));

        // Act
        var changed = site.ReadSite();
        site.Write(() => _first.BatteryLevel = 0.5m);
        var backAtTheOldLevel = site.ReadSite();
        site.Write(() => _first.BatteryPower = 500m);
        var known = site.ReadSite();

        // Assert
        Assert.Equal(["Battery 1 ('/First/BatteryPower') reports no power although its level has changed."], changed.Missing.Select(input => input.Message));
        Assert.Null(backAtTheOldLevel.Reading);
        Assert.Equal(500m, known.Reading!.BatteryPower);
    }

    [Fact]
    public async Task WhenTheManagerStartsWhileTheBatteryIsIdle_ThenItIsIdleUntilItsLevelChanges()
    {
        // Arrange: the level appears later than the rest, as while the devices still load.
        await using var site = CreateSiteWithBattery();
        site.Write(() => _first.Power = -3000m);
        var withoutLevel = site.ReadSite();

        // Act
        site.Write(() => _first.BatteryLevel = 1m);
        var idle = site.ReadSite();
        site.Write(() => _first.BatteryLevel = 0.98m);
        var changed = site.ReadSite();

        // Assert
        Assert.Null(withoutLevel.Reading);
        Assert.Equal(new SiteReading(-3000m, 0m, 1m), idle.Reading);
        Assert.Null(changed.Reading);
    }

    [Fact]
    public async Task WhenThePowerOfTheBatteryIsOutdated_ThenItIsNotIdle()
    {
        // Arrange: it may still discharge with the last power.
        var battery = new TestMeter();
        await using var site = new LiveSite(("First", _first), ("Battery", battery));
        site.Manager.Site = CreateSettings("/Battery/BatteryPower");
        site.Write(() => (_first.BatteryLevel, battery.BatteryPower) = (0.5m, 3000m));

        // Act
        var result = site.ReadSiteFor(TimeSpan.FromMinutes(4), () => site.Write(() =>
        {
            _first.Power = site.Now.Minute;
            _first.BatteryLevel = site.Now.Second == 0 ? 0.5m : 0.505m;
        }));

        // Assert
        Assert.Equal(["Battery 1 ('/Battery/BatteryPower') has not changed for more than 3 minutes, and its device does not say when it was last read."], result.Missing.Select(input => input.Message));
    }

    private LiveSite CreateSite()
    {
        var site = new LiveSite(("First", _first), ("Second", _second));
        site.Manager.Site = new EnergySite { GridMeters = [new PowerMeterReference { Path = "/First/Power" }] };
        return site;
    }

    private LiveSite CreateSiteWithBattery()
    {
        var site = CreateSite();
        site.Manager.Site = CreateSettings("/First/BatteryPower");
        return site;
    }

    private static EnergySite CreateSettings(string batteryPowerPath) => new()
    {
        GridMeters = [new PowerMeterReference { Path = "/First/Power" }],
        Batteries = [new BatteryReference { PowerPath = batteryPowerPath, LevelPath = "/First/BatteryLevel", Capacity = 10m }]
    };
}
