using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Surplus;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Simulation;

public class SimulationEngineTests
{
    [Fact]
    public void When60DaysAreSimulated_ThenTheEnergyOfBothHousesBalances()
    {
        // Arrange
        var random = new Random(5);
        var house = new ConstructedHouse(60 * 24, chargerCount: 2).ShareCircuit(16m, isEnforcedByDevices: true);
        var consumedEnergy = 0m;
        for (var hour = 0; hour < 60 * 24; hour++)
        {
            var baseLoad = random.Next(200, 2000);
            consumedEnergy += baseLoad;
            house.SetBaseLoad(hour, hour + 1, baseLoad).SetPv(hour, hour + 1, hour % 24 is > 6 and < 19 ? random.Next(0, 12000) : 0);
        }

        for (var day = 0; day < 59; day++)
        {
            house.AddSession(1, day * 24 + 8, day * 24 + 18, random.Next(5000, 40000)).AddSession(2, day * 24 + 12, day * 24 + 30, random.Next(5000, 40000));
        }

        house.Configure(battery: new BatteryOptions(14000m, 0.1m, 5000m, 5000m, RoundTripEfficiency: 1m));

        // Act
        var results = house.Run().Results;

        // Assert: what comes from grid and sun goes into the base load, the cars and the lossless battery.
        Assert.Equal((60, 118), (results.Days.Length, results.Sessions.Length));
        Assert.All([results.WithoutManager, results.WithManager], totals => Assert.Equal(
            totals.ImportedEnergy - totals.ExportedEnergy + totals.PvEnergy,
            consumedEnergy + totals.Loads.Sum(load => load.Energy.Total) + totals.BatteryChange,
            3));
        Assert.True(results.WithManager.SelfConsumption > results.WithoutManager.SelfConsumption);
        Assert.True(results.Saving > 0m);
    }

    [Theory]
    [InlineData(230)]
    [InlineData(240)]
    public void WhenACarHasAnotherNumberOfPhases_ThenItGetsTheSameCurrentsAtTheVoltageOfTheHouse(int voltage)
    {
        // Arrange
        var load = SimulatedLoad.Create(CreateCharger("Car"), phases: 3, maximumCurrent: 16m, voltage);

        // Act
        var onePhase = load.WithPhases(1);

        // Assert
        Assert.Equal(SimulatedLoad.Create(CreateCharger("Car"), phases: 1, maximumCurrent: 16m, voltage), onePhase);
        Assert.Equal(load, onePhase.WithPhases(3));
    }

    [Fact]
    public void WhenAChargerIsCreated_ThenItOffersWholeAmperesFromSix()
    {
        // Act
        var threePhases = SimulatedLoad.Create(CreateCharger("Car"), phases: 3, maximumCurrent: 16m, EnergySite.DefaultVoltage);
        var onePhase = SimulatedLoad.Create(CreateCharger("Car"), phases: 1, maximumCurrent: 32m, EnergySite.DefaultVoltage);

        // Assert
        Assert.Equal((4140m, 11040m, 690m), (threePhases.PowerModel.MinimumPower, threePhases.PowerModel.MaximumPower, threePhases.Options.ChangeThreshold));
        Assert.Equal(6900m, threePhases.PowerModel.RoundDown(7589m));
        Assert.Equal((1380m, 7360m, 230m), (onePhase.PowerModel.MinimumPower, onePhase.PowerModel.MaximumPower, onePhase.Options.ChangeThreshold));
        Assert.Throws<ArgumentOutOfRangeException>(() => SimulatedLoad.Create(CreateCharger("Car"), phases: 3, maximumCurrent: 5m, EnergySite.DefaultVoltage));
        Assert.Throws<ArgumentOutOfRangeException>(() => SimulatedLoad.Create(CreateCharger("Car"), phases: 2, maximumCurrent: 16m, EnergySite.DefaultVoltage));
    }

    [Fact]
    public void WhenTheOptionsAreInvalid_ThenTheEngineThrowsAtOnce()
    {
        // Arrange
        var options = new ConstructedHouse(1).Options;
        var circuit = new CircuitInput("Chargers", Parent: "Unknown", MaximumPower: null, MaximumCurrent: 16m, IsEnforcedByDevices: true, UnmanagedPower: 0m);

        // Act & Assert
        Assert.Throws<ArgumentException>(() => new SimulationEngine(options with { Loads = [options.Loads[0], options.Loads[0]] }));
        Assert.Throws<ArgumentException>(() => new SimulationEngine(options with { Loads = [options.Loads[0] with { Circuit = "Unknown" }] }));
        Assert.Throws<ArgumentException>(() => new SimulationEngine(options with { Circuits = [circuit] }));
    }

    [Fact]
    public void WhenARequiredOptionIsMissing_ThenThrows()
    {
        // Arrange
        var options = new ConstructedHouse(1).Options;

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new SimulationOptions(null!, null, [], [], options.Tariff, options.TimeZone));
        Assert.Throws<ArgumentNullException>(() => new SimulationOptions(options.Site, null, [], [], null!, options.TimeZone));
        Assert.Throws<ArgumentNullException>(() => new SimulationOptions(options.Site, null, [], [], options.Tariff, null!));
        Assert.Throws<ArgumentNullException>(() => options with { Tariff = null! });
        Assert.Throws<ArgumentNullException>(() => options with { TimeZone = null! });
    }

    [Theory]
    [InlineData(0.2, 1, "BufferLevel 0.2")]
    [InlineData(0.1, 1, "BufferLevel 0.1")]
    [InlineData(1, 0.2, "BufferStartLevel 0.2")]
    [InlineData(0.5, 0.15, "BufferStartLevel 0.15")]
    public void WhenABufferLevelIsNotAboveTheReserve_ThenThrowsWithBothValues(double bufferLevel, double bufferStartLevel, string expected)
    {
        // Arrange: at its reserve the battery gives nothing, so the loads would run from the grid.
        var house = new ConstructedHouse(1);
        var site = new SiteOptions { BufferLevel = (decimal)bufferLevel, BufferStartLevel = (decimal)bufferStartLevel };

        // Act
        var exception = Assert.Throws<ArgumentException>(() => house.Configure(site, CreateBattery(reserveLevel: 0.2m)));

        // Assert
        Assert.Contains(expected, exception.Message);
        Assert.Contains("reserve level 0.2", exception.Message);
    }

    [Fact]
    public void WhenTheBufferLevelsAreOffOrAboveTheReserve_ThenTheOptionsAreValid()
    {
        // Arrange
        var house = new ConstructedHouse(1);
        var site = new SiteOptions { BufferLevel = 0.21m, BufferStartLevel = 0.5m };

        // Act & Assert
        Assert.Equal(site, house.Configure(site, CreateBattery(reserveLevel: 0.2m)).Options.Site);
        Assert.NotNull(house.Configure(new SiteOptions(), CreateBattery(reserveLevel: 1m)).Options);
        Assert.NotNull(new ConstructedHouse(1).Configure(new SiteOptions { BufferLevel = 0m }).Options);
    }

    [Fact]
    public void WhenTheTimelineDoesNotFit_ThenThrows()
    {
        // Arrange
        var house = new ConstructedHouse(2, chargerCount: 2).AddSession(2, 0, 1, 1000m);
        var engine = new SimulationEngine(house.Options);
        var engineWithOneLoad = new SimulationEngine(house.Options with { Loads = [house.Options.Loads[0]] });
        var engineWithOtherOrder = new SimulationEngine(house.Options with { Loads = [house.Options.Loads[1], house.Options.Loads[0]] });
        var timeline = house.CreateTimeline();

        // Act & Assert
        Assert.Throws<ArgumentException>(() => engine.Run(engine.Start(house.At(1)), timeline));
        Assert.Throws<ArgumentException>(() => engineWithOneLoad.Run(engineWithOneLoad.Start(house.Start), timeline));
        Assert.Throws<ArgumentException>(() => engineWithOtherOrder.Run(engineWithOtherOrder.Start(house.Start), timeline));
    }

    private static BatteryOptions CreateBattery(decimal reserveLevel) => new(10000m, reserveLevel, 5000m, 5000m, 0.9m);

    private static RecordedCharger CreateCharger(string id) => new(id, "/Power", "/IsPluggedIn", TimeSpan.Zero);

    [Fact]
    public void WhenARunIsCanceled_ThenItEnds()
    {
        // Arrange
        var house = new ConstructedHouse(1);
        var engine = new SimulationEngine(house.Options);

        // Act & Assert
        Assert.Throws<OperationCanceledException>(
            () => engine.Run(engine.Start(house.Start), house.CreateTimeline(), new CancellationToken(canceled: true)));
    }
}
