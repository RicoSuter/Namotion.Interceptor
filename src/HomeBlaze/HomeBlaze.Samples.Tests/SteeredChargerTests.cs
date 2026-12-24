using HomeBlaze.Energy;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Samples.Tests.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace HomeBlaze.Samples.Tests;

/// <summary>A simulated charger that is steered as a load of an energy manager.</summary>
public class SteeredChargerTests
{
    private LoadChanges _saved = LoadChanges.None;

    [Fact]
    public async Task WhenTheChargerIsSteeredThroughADay_ThenItFollowsAndIsGivenBackAsItWas()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var charger = (await host.StartHouseAsync()).Chargers[HouseTestHost.DayCar];
        await charger.SetChargingCurrentLimitAsync(13, CancellationToken.None);
        var load = AddLoad(host);

        await ApplyAsync(host, load, LoadSetpoint.OfPower(6000m));

        // Act & Assert
        await ApplyAsync(host, load, LoadSetpoint.OfPower(6000m));
        Assert.Equal(5520m, charger.ChargingPower);
        await ApplyAsync(host, load, LoadSetpoint.Off);
        Assert.Equal(0m, charger.ChargingPower);
        // The lower current must be shown twice before the car starts.
        await ApplyAsync(host, load, LoadSetpoint.OfPower(4140m));
        await ApplyAsync(host, load, LoadSetpoint.OfPower(4140m));
        await ApplyAsync(host, load, LoadSetpoint.OfPower(4140m));
        Assert.Equal(4140m, charger.ChargingPower);
        await ApplyAsync(host, load, LoadSetpoint.Off);
        await ApplyAsync(host, load, LoadSetpoint.Normal);
        Assert.Equal((8970m, 13m, false), (charger.ChargingPower, charger.ChargingCurrentLimit, charger.IsPaused));
        await ApplyAsync(host, load, LoadSetpoint.Normal);
        await ApplyAsync(host, load, LoadSetpoint.Normal);
        Assert.Equal(LoadChanges.None, _saved);
    }

    [Fact]
    public async Task WhenThePausedChargerWasOffline_ThenItIsGivenBackWhenItIsBack()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var charger = (await host.StartHouseAsync()).Chargers[HouseTestHost.DayCar];
        var load = AddLoad(host);
        Assert.True(load.IsReady);
        await ApplyAsync(host, load, LoadSetpoint.Off);
        charger.TakeOffline();

        // Act
        var isReadyAtFirst = load.IsReady;
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(host, load, LoadSetpoint.Normal));
        await host.AdvanceAsync(TimeSpan.FromMinutes(3));
        var isReadyLater = load.IsReady;
        charger.BringOnline();
        await ApplyAsync(host, load, LoadSetpoint.Normal);
        var power = charger.ChargingPower;
        await ApplyAsync(host, load, LoadSetpoint.Normal);
        await ApplyAsync(host, load, LoadSetpoint.Normal);

        // Assert
        Assert.Equal((true, false, true), (isReadyAtFirst, isReadyLater, load.IsReady));
        Assert.Equal((11040m, LoadChanges.None), (power, _saved));
    }

    private static ISteeredLoad AddLoad(HouseTestHost host)
    {
        var manager = new EnergyManager(host.Resolver, host.Time, applicationLifetime: null, NullLogger<EnergyManager>.Instance)
        {
            Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = new ChargerLoad { ChargerPath = $"/House/Chargers[{HouseTestHost.DayCar}]" } }
        };
        host.Add("Energy", manager);
        return manager.Loads["Car"].FindLoad();
    }

    // With a reading that is new enough to show the result of the last command.
    private async Task ApplyAsync(HouseTestHost host, ISteeredLoad load, LoadSetpoint setpoint)
    {
        await host.AdvanceAsync(TimeSpan.FromMinutes(3));
        await load.ApplyAsync(setpoint, _saved, SaveAsync, CancellationToken.None);
    }

    private Task SaveAsync(LoadChanges changes, CancellationToken cancellationToken)
    {
        _saved = changes;
        return Task.CompletedTask;
    }
}
