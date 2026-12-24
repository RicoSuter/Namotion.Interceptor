using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>Whole days without any failure.</summary>
public class ControlDayTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(90, false)]
    [InlineData(90, true)]
    public async Task WhenTheSunIsSteady_ThenNoCommandIsSentAlsoBehindALateCloud(int lag, bool hasCable)
    {
        foreach (var production in new[] { 5350m, 6400m, 8150m, 11_300m })
        {
            // Arrange
            await using var house = new ControlledHouse("First", "Second") { Production = production };
            foreach (var name in house.Chargers.Keys)
            {
                house.Chargers[name].Lag = TimeSpan.FromSeconds(lag);
                house.GetLoad(name).ReportingDelay = TimeSpan.FromMinutes(3);
            }

            if (hasCable)
            {
                house.SetCable(16m);
            }

            await house.RunAsync(60);
            house.TakeCommands();

            // Act
            await house.RunAsync(60);

            // Assert
            Assert.Equal((production, string.Empty), (production, house.TakeCommands()));
        }
    }

    [Theory]
    [InlineData(1, 60)]
    [InlineData(1, 90)]
    [InlineData(1, 120)]
    [InlineData(2, 90)]
    public async Task WhenCloudsChangeThePowerBehindALateCloud_ThenItDoesNotSwing(int chargers, int lag)
    {
        // Arrange: clouds that change every 10 min.
        string[] names = chargers == 1 ? ["First"] : ["First", "Second"];
        await using var house = new ControlledHouse(names) { Production = 8000m };
        foreach (var name in names)
        {
            house.Chargers[name].Lag = TimeSpan.FromSeconds(lag);
            house.GetLoad(name).ReportingDelay = TimeSpan.FromMinutes(3);
        }

        var random = new Random(1);
        for (var hour = 0; hour < 8; hour++)
        {
            // Act
            house.TakeCommands();
            for (var change = 0; change < 6; change++)
            {
                house.Production = random.Next(3000, 13_000);
                await house.RunAsync(10);
            }

            // Assert: about two for each change and charger.
            Assert.InRange(house.Commands.Count, 0, 12 * chargers);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    public async Task WhenCloudsStopAndStartAFullCar_ThenTheOtherCarNeverGetsItsSetpoint(int lag)
    {
        // Arrange: the full car draws 100 W and comes first.
        await using var house = new ControlledHouse("Full", "Other");
        house.Chargers["Full"].Situation = house.Chargers["Full"].Situation with { MaximumCarPower = 100m };
        foreach (var name in house.Chargers.Keys)
        {
            house.Chargers[name].Lag = TimeSpan.FromSeconds(lag);
            house.SetLoad(name, load => (load.ReportingDelay, load.Priority) = (TimeSpan.FromMinutes(3), name == "Full" ? 1 : 2));
        }

        var requested = new List<decimal>();
        house.Stepped = () => requested.Add(house.GetLoad("Other").RequestedPower ?? 0m);

        // Act: twenty minutes with sun and ten without.
        for (var cloud = 0; cloud < 4; cloud++)
        {
            house.Production = 9000m;
            await house.RunAsync(20);
            house.Production = 1000m;
            await house.RunAsync(10);
        }

        // Assert: 400 W are for the house.
        Assert.Contains(requested, power => power > 0m);
        Assert.All(requested, power => Assert.InRange(power, 0m, 8500m));
        Assert.Contains(house.Commands, command => command is { Charger: "Full", Command: "Resume" });
    }

    [Theory]
    [InlineData(false, 45, 40, 1.5)]
    [InlineData(true, 200, 30, 4)]
    public async Task WhenTheSunShines_ThenTheCarsFollowItWithFewCommands(
        bool isCloudy, int maximumCommands, int minimumEnergy, double maximumImport)
    {
        // Arrange: both cars are plugged in all day and want more than there is.
        await using var house = new ControlledHouse("First", "Second");
        var random = new Random(1);
        var (clouds, import, charged) = (1d, 0m, 0m);
        house.Stepped = () =>
        {
            clouds = isCloudy && random.Next(10) == 0 ? random.NextDouble() : clouds;
            var power = house.Chargers.Values.Sum(charger => charger.Situation.Power);
            import += Math.Max(0m, ControlledHouse.HousePower + power - house.Production) / 120m;
            charged += power / 120m;
            house.Production = (decimal)(Math.Max(0, Math.Sin((house.Now.TimeOfDay.TotalHours - 6) / 12 * Math.PI)) * 15_000 * clouds);
        };

        // Act: the cars are paused in the first minutes.
        await house.RunAsync(30);
        (import, charged) = (0m, 0m);
        house.TakeCommands();
        await house.RunAsync(23 * 60);

        // Assert: the house alone needs 9.4 kWh, and about 5 kWh of it at night.
        Assert.InRange(house.Commands.Count, 8, maximumCommands);
        Assert.InRange(import / 1000m, 4m, 5m + (decimal)maximumImport);
        Assert.True(charged > minimumEnergy * 1000m, $"{charged} Wh");
        Assert.All(house.Chargers.Values, charger => Assert.True(charger.Situation.IsPaused));
    }

    [Fact]
    public async Task WhenACarIsBelowItsMinimumLevel_ThenItChargesAtOnceUntilItHasIt()
    {
        // Arrange: 20 % of 60 kWh, and 30 % are wanted. The car reports its level only once.
        await using var house = new ControlledHouse();
        var vehicle = new TestVehicle();
        house.Write(() =>
        {
            house.Host.Add("Vehicle", vehicle);
            vehicle.BatteryLevel = 0.2m;
        });
        house.Load.Vehicles = new Dictionary<string, VehicleConfiguration>
        {
            ["Car"] = new() { VehiclePath = "/Vehicle", Capacity = 60m, Efficiency = 1m }
        };

        // Act: 6 kWh with 11 kW are 33 min. The host is killed in between, which loses at most the last five.
        await house.RunAsync(15);
        Assert.Equal((11040m, false), (house.Charger.Situation.Power, house.Charger.Situation.IsPaused));
        house.Start();
        await house.RunUntilAsync(() => house.Charger.Situation.IsPaused, 60);

        // Assert
        Assert.InRange(house.Now.TimeOfDay.TotalMinutes, 38, 55);
        Assert.Equal(LoadControlState.Steering, house.Load.Control);
    }
}
