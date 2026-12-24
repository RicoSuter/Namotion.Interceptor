using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Surplus;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests;

/// <summary>
/// A day on which the surplus is calculated from the readings that the decisions cause: a battery that charges first, and two chargers in a
/// 16 A circuit that the devices protect, one with a full car and one with a car that arrives almost empty.
/// </summary>
public class SiteDayTests
{
    private const decimal CircuitPower = 11040m;

    private static readonly SiteOptions Options = new() { PriorityLevel = 0.4m, MaximumBatteryChargePower = 5000m };

    [Fact]
    public void WhenAFullAndAnArrivingCarShareACircuit_ThenTheDayGoesAsExpected()
    {
        // Arrange & Act
        var site = RunDay();

        // Assert: the battery charges first, then the full car is recognized and only holds its minimum.
        AssertCycle(site, 10, BatteryRule.ChargesFirst, (0m, LoadReasonKind.WaitingForSurplus), (0m, LoadReasonKind.NotReady));
        AssertCycle(site, 15, BatteryRule.SharesWithLoads, (0m, LoadReasonKind.StartingSoon), (0m, LoadReasonKind.NotReady));
        AssertCycle(site, 20, BatteryRule.SharesWithLoads, (4830m, LoadReasonKind.OnSurplus), (0m, LoadReasonKind.NotReady));
        AssertCycle(site, 60, BatteryRule.SharesWithLoads, (4140m, LoadReasonKind.DrawsLess), (0m, LoadReasonKind.NotReady));

        // The arriving car takes the whole circuit at once, also without surplus.
        AssertCycle(site, 60.5, BatteryRule.SharesWithLoads, (0m, LoadReasonKind.LimitedByCircuit), (11040m, LoadReasonKind.BelowMinimumLevel));
        AssertCycle(site, 80, BatteryRule.SharesWithLoads, (0m, LoadReasonKind.WaitingForSurplus), (11040m, LoadReasonKind.BelowMinimumLevel));

        // Then it gets the surplus, also when the full car starts again.
        AssertCycle(site, 80.5, BatteryRule.SharesWithLoads, (0m, LoadReasonKind.StartingSoon), (4830m, LoadReasonKind.OnSurplus));
        AssertCycle(site, 85.5, BatteryRule.SharesWithLoads, (4140m, LoadReasonKind.DrawsLess), (4830m, LoadReasonKind.OnSurplus));

        // With enough sun it gets the room in the circuit that the full car does not use.
        AssertCycle(site, 150, BatteryRule.SharesWithLoads, (4140m, LoadReasonKind.DrawsLess), (10350m, LoadReasonKind.LimitedByCircuit));

        AssertCycle(site, 182, BatteryRule.SharesWithLoads, (4140m, LoadReasonKind.StoppingSoon), (4140m, LoadReasonKind.StoppingSoon));
        AssertCycle(site, 200, BatteryRule.SharesWithLoads, (0m, LoadReasonKind.WaitingForSurplus), (0m, LoadReasonKind.WaitingForSurplus));
    }

    [Fact]
    public void WhenTheLoadsChangeOverTheDay_ThenTheyNeverChangeTheSurplusOrGetMoreThanIt()
    {
        // Arrange & Act
        var site = RunDay();

        // Assert
        Assert.All(site.Cycles, cycle =>
        {
            // Above the priority level, what the loads on surplus draw must not change the calculated surplus.
            if (cycle.Surplus.BatteryRule == BatteryRule.SharesWithLoads)
            {
                var otherPower = PlantSimulation.HousePower + cycle.Loads.Where(load => !load.FollowsSurplus).Sum(load => load.Power!.Value);
                Assert.True(cycle.Surplus.Surplus == cycle.Production - otherPower - Options.ResidualPower, $"The surplus is wrong.\n{cycle}");
            }

            // Only a load that is about to stop runs without surplus, at its minimum.
            var isStopping = cycle.Decisions.Any(decision => decision.Reason.Kind == LoadReasonKind.StoppingSoon);
            Assert.True(
                isStopping ? cycle.Decisions.All(decision => decision.Setpoint.Power <= 4140m) : cycle.PlannedPower <= Math.Max(cycle.Surplus.Surplus, 0m),
                $"More than the surplus is planned.\n{cycle}");
            Assert.True(cycle.Loads.Sum(load => load.Power!.Value) <= CircuitPower, $"The circuit is overloaded.\n{cycle}");
        });
    }

    private static PlantSimulation RunDay()
    {
        var circuit = new CircuitInput("Wallboxes", Parent: null, MaximumPower: null, MaximumCurrent: 16m, IsEnforcedByDevices: true, UnmanagedPower: 0m);
        var full = AllocationScenario.CreateLoad("Full") with { Circuit = circuit.Name };
        var arriving = AllocationScenario.CreateLoad("Arriving") with { Circuit = circuit.Name, Priority = 2, IsReady = false };
        var site = new PlantSimulation(
            new PlantLoad(full, (setpoint, _) => Math.Min(setpoint, 200m)),
            new PlantLoad(arriving, (setpoint, _) => setpoint))
        {
            Options = Options,
            BatteryLevel = 0.3m,
            GetCircuits = () => [circuit]
        };

        site.RunUntil(60, surplus: 5600m);
        site.Change(load => load with { IsReady = true, RequestsFastPower = true, FillLevel = 0.2m }, "Arriving");
        site.RunUntil(80, surplus: 5600m);
        site.Change(load => load with { RequestsFastPower = false, FillLevel = null }, "Arriving");
        site.RunUntil(120, surplus: 5600m);
        site.RunUntil(180, surplus: 13100m);
        site.RunUntil(200, surplus: 1600m);
        return site;
    }

    private static void AssertCycle(
        PlantSimulation site, double minutes, BatteryRule rule, (decimal Power, LoadReasonKind Reason) full, (decimal Power, LoadReasonKind Reason) arriving)
    {
        var cycle = site.At(minutes);
        var decisions = cycle.Decisions.Select(decision => (decision.Setpoint.Power, decision.Reason.Kind));
        Assert.True(cycle.Surplus.BatteryRule == rule && decisions.SequenceEqual([full, arriving]), $"{cycle}\n\n{site.Describe()}");
    }
}
