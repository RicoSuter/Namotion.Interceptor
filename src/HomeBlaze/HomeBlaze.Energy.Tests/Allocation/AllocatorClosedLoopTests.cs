using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Allocation;

/// <summary>
/// How the allocation behaves when the loads react to their setpoints.
/// </summary>
public class AllocatorClosedLoopTests
{
    private static readonly LoadPowerModel OnePhaseModel = new ContinuousPowerModel(1380m, 3680m, 230m, 1);

    [Theory]
    [InlineData(7000, 0)]
    [InlineData(5000, 0)]
    [InlineData(7000, 1)]
    [InlineData(5000, 1)]
    public void WhenACloudPassesOverALoadThatDrawsLess_ThenTheOtherSettlesAgain(int laterDraw, double readingDelay)
    {
        // Arrange
        var plant = new PlantSimulation(
            new PlantLoad(CreateLoad("A", 1), (setpoint, time) => Math.Min(setpoint, time < TimeSpan.FromMinutes(30) ? 7000m : laterDraw)),
            new PlantLoad(CreateLoad("B", 2), (setpoint, _) => setpoint))
        {
            ReadingDelay = TimeSpan.FromMinutes(readingDelay)
        };
        plant.RunUntil(32, 14000m);

        // Act
        plant.RunUntil(34, 9000m);
        plant.RunUntil(104, 14000m);

        // Assert
        var settled = plant.After(44).ToArray();
        AssertAll(plant, settled, cycle => cycle.Setpoints[1] == (laterDraw == 7000 ? 6900m : 8970m));
        AssertAll(plant, settled, cycle => cycle.Powers[0] == laterDraw);
    }

    [Theory]
    [InlineData(0.93)]
    [InlineData(0.85)]
    [InlineData(0.8)]
    [InlineData(1.0 / 3.0)]
    public void WhenALoadDrawsAShareOfItsSetpoint_ThenItKeepsItsPower(double share)
    {
        // Arrange
        var plant = new PlantSimulation(new PlantLoad(CreateLoad("A", 1), (setpoint, _) => (decimal)share * setpoint));

        // Act
        plant.RunUntil(180, 10500m);

        // Assert
        AssertAll(plant, plant.After(10), cycle => cycle.Setpoints[0] == 10350m);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    public void WhenAFullCarRunsNextToAnotherLoad_ThenItGetsItsMinimumAndTheOtherNeverChanges(int otherPriority, double readingDelay)
    {
        // Arrange
        var plant = new PlantSimulation(
            new PlantLoad(CreateLoad("Full", 2), (setpoint, _) => Math.Min(setpoint, 200m)),
            new PlantLoad(CreateLoad("Other", otherPriority), (setpoint, _) => setpoint))
        {
            ReadingDelay = TimeSpan.FromMinutes(readingDelay)
        };

        // Act
        plant.RunUntil(190, 14000m);

        // Assert
        AssertAll(plant, plant.After(12), cycle => cycle.Setpoints is [4140m, 11040m]);
    }

    [Fact]
    public void WhenACarBecomesFull_ThenTheOtherGetsItsPowerStepByStep()
    {
        // Arrange
        var plant = new PlantSimulation(
            new PlantLoad(CreateLoad("A", 1), (setpoint, time) => Math.Min(setpoint, Math.Clamp(11040m - 360m * ((decimal)time.TotalMinutes - 30m), 200m, 11040m))),
            new PlantLoad(CreateLoad("B", 2), (setpoint, _) => setpoint));

        // Act
        plant.RunUntil(120, 12000m);

        // Assert
        var afterDetection = plant.After(48).ToArray();
        AssertAll(plant, afterDetection.Skip(1).Zip(afterDetection, (next, previous) => (next, previous))
            .Where(pair => pair.next.Setpoints[1] < pair.previous.Setpoints[1]).Select(pair => pair.next), _ => false);
        AssertAll(plant, plant.After(65), cycle => cycle.Setpoints is [4140m, 11040m]);
    }

    [Fact]
    public void WhenAFullCarResumes_ThenItGetsItsPriorityBackWithinMinutes()
    {
        // Arrange
        var plant = new PlantSimulation(
            new PlantLoad(CreateLoad("A", 1), (setpoint, time) => time.TotalMinutes is > 10 and < 70 ? Math.Min(setpoint, 200m) : setpoint),
            new PlantLoad(CreateLoad("B", 2), (setpoint, _) => setpoint));

        // Act
        plant.RunUntil(90, 8000m);

        // Assert
        AssertAll(plant, plant.After(22).Where(cycle => cycle.Time.TotalMinutes < 70), cycle => cycle.Setpoints is [4140m, 7590m]);
        AssertAll(plant, plant.After(76), cycle => cycle.Setpoints is [7590m, 0m]);
    }

    [Theory]
    [InlineData(500, 3000, 100, 690, 1.0)]
    [InlineData(500, 3000, 100, 690, 0.98)]
    [InlineData(1380, 3680, 230, 1610, 1.0)]
    [InlineData(1380, 3680, 230, 1610, 0.98)]
    [InlineData(300, 2000, 700, 700, 1.0)]
    [InlineData(300, 2000, 700, 700, 0.98)]
    public void WhenTheThresholdIsAboveTheMinimumOfAnIdleLoad_ThenItStillGetsAllThePowerItWantsLater(
        int minimumPower, int maximumPower, int resolution, int threshold, double share)
    {
        // Arrange
        var model = new ContinuousPowerModel(minimumPower, maximumPower, resolution, 1);
        var load = CreateLoad("A", 1) with { PowerModel = model, Options = new LoadOptions { ChangeThreshold = threshold } };
        var plant = new PlantSimulation(new PlantLoad(load, (setpoint, time) => time.TotalMinutes < 40 ? 10m : (decimal)share * setpoint));

        // Act
        plant.RunUntil(60, 6000m);

        // Assert
        AssertAll(plant, plant.After(12).Where(cycle => cycle.Time.TotalMinutes < 40), cycle => cycle.Setpoints[0] == model.MinimumPower);
        AssertAll(plant, plant.After(42), cycle => cycle.Setpoints[0] == model.MaximumPower);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void WhenAFullCarStartsForTheFirstTime_ThenItIsRecognizedBeforeTheOtherStops(double readingDelay)
    {
        // Arrange
        var plant = new PlantSimulation(
            new PlantLoad(CreateLoad("A", 1), (setpoint, _) => Math.Min(setpoint, 200m)),
            new PlantLoad(CreateLoad("B", 2) with { PowerModel = OnePhaseModel }, (setpoint, _) => setpoint))
        {
            ReadingDelay = TimeSpan.FromMinutes(readingDelay)
        };
        plant.RunUntil(59, 3000m);

        // Act
        plant.RunUntil(140, 5000m);

        // Assert
        AssertAll(plant, plant.After(10).Where(cycle => cycle.Time.TotalMinutes < 59), cycle => cycle.Setpoints[0] == 0m);
        AssertAll(plant, plant.After(10), cycle => cycle.Setpoints[1] > 0m);
        AssertAll(plant, plant.After(72), cycle => cycle.Setpoints is [4140m, 3680m]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void WhenACloudPassesEveryHour_ThenAFullCarCostsTheOtherOnlyItsFirstStart(int otherPriority)
    {
        // Arrange
        var full = new PlantLoad(CreateLoad("Full", 1), (setpoint, _) => Math.Min(setpoint, 200m));
        var other = new PlantLoad(CreateLoad("Other", otherPriority), (setpoint, _) => setpoint);
        var alone = new PlantSimulation(other);
        var together = new PlantSimulation(full, other);

        // Act
        foreach (var plant in new[] { alone, together })
        {
            for (var hour = 0; hour < 8; hour++)
            {
                plant.RunUntil(hour * 60 + 53, 5500m);
                plant.RunUntil(hour * 60 + 60, 0m);
            }
        }

        // Assert
        var (energyAlone, energyTogether) = (GetEnergy(alone, 0), GetEnergy(together, 1));
        Assert.True(energyTogether >= energyAlone - 0.9m, $"The other car gets {energyTogether:0.0} instead of {energyAlone:0.0} kWh.\n\n{together.Describe()}");
    }

    [Theory]
    [InlineData(0.85, 5520)]
    [InlineData(1.0 / 3.0, 10350)]
    public void WhenALoadThatDrawsAShareRunsNextToAnother_ThenBothSettle(double share, int expectedOther)
    {
        // Arrange
        var plant = new PlantSimulation(
            new PlantLoad(CreateLoad("A", 1), (setpoint, _) => (decimal)share * setpoint),
            new PlantLoad(CreateLoad("B", 2), (setpoint, _) => setpoint));

        // Act
        plant.RunUntil(120, 14000m);

        // Assert
        AssertAll(plant, plant.After(12), cycle => cycle.Setpoints[0] == 9660m && cycle.Setpoints[1] == expectedOther);
    }

    [Fact]
    public void WhenTheSitesAreRandom_ThenTheSetpointsSettleAndASuddenDrawIsCorrectedOnce()
    {
        var random = new Random(20260602);

        for (var index = 0; index < 200; index++)
        {
            // Arrange: at most one load draws a share of its setpoint, the other one draws up to a fixed power.
            var (demand, laterDemand, share) = (random.Next(0, 11000), random.Next(0, 11000), random.Next(30, 101) / 100m);
            var plant = new PlantSimulation(
                new PlantLoad(CreateLoad("A", random.Next(1, 4)), (setpoint, time) => Math.Min(setpoint, time.TotalMinutes < 60 ? demand : laterDemand)),
                new PlantLoad(CreateLoad("B", 2), (setpoint, _) => share * setpoint))
            {
                ReadingDelay = random.Next(0, 3) * AllocationScenario.ControlInterval
            };
            var surplus = random.Next(4000, 24000);

            // Act
            plant.RunUntil(120, surplus);

            // Assert
            var settledBefore = plant.After(45).Where(cycle => cycle.Time.TotalMinutes < 60).ToArray();
            var settledAfter = plant.After(105).ToArray();
            AssertAll(plant, settledBefore, cycle => cycle.Setpoints.SequenceEqual(settledBefore[0].Setpoints));
            AssertAll(plant, settledAfter, cycle => cycle.Setpoints.SequenceEqual(settledAfter[0].Setpoints));

            var afterTheChange = plant.After(60).ToArray();
            AssertAll(plant, afterTheChange.SkipWhile(cycle => !IsAboveSurplus(cycle)).SkipWhile(IsAboveSurplus), cycle => !IsAboveSurplus(cycle));
        }
    }

    /// <summary>What a load drew in kWh.</summary>
    private static decimal GetEnergy(PlantSimulation plant, int load) =>
        plant.Cycles.Sum(cycle => cycle.Powers[load]) * (decimal)AllocationScenario.ControlInterval.TotalHours / 1000m;

    /// <summary>Whether the loads draw more than the surplus although they run above their minimum.</summary>
    private static bool IsAboveSurplus(PlantCycle cycle) =>
        cycle.Powers.Sum() > Math.Max(cycle.Surplus.Surplus, cycle.Powers.Sum(power => Math.Min(power, AllocationScenario.ThreePhaseModel.MinimumPower)));

    private static LoadInput CreateLoad(string id, int priority) => AllocationScenario.CreateLoad(id) with { Priority = priority };

    private static void AssertAll(PlantSimulation plant, IEnumerable<PlantCycle> cycles, Func<PlantCycle, bool> condition)
    {
        if (cycles.FirstOrDefault(cycle => !condition(cycle)) is { } violation)
        {
            Assert.Fail($"{violation}\n\n{plant.Describe()}");
        }
    }
}
