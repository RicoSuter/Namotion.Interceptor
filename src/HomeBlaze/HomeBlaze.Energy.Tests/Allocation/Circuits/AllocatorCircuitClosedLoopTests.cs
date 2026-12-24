using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Allocation.Circuits;

/// <summary>
/// How loads behave over hours when the other consumers of their circuit change all the time.
/// </summary>
public class AllocatorCircuitClosedLoopTests
{
    /// <summary>The power of the other consumers in W at which the minimums of both loads just fit 16 A.</summary>
    private const int PowerAtTheLimit = 2760;

    [Theory]
    [InlineData(1, 1, 4)]
    [InlineData(2, 1, 4)]
    [InlineData(1, 5, 30)]
    [InlineData(2, 5, 30)]
    public void WhenTheOtherConsumersFluctuateAroundTheLimit_ThenTheSecondLoadRarelySwitches(int seed, int longestCycles, int maximumSwitches)
    {
        // Arrange
        var random = new Random(seed);
        var power = 0;
        var cyclesLeft = 0;
        var simulation = new PlantSimulation(CreateLoad("A"), CreateLoad("B"))
        {
            GetCircuits = () =>
            {
                if (cyclesLeft-- <= 0)
                {
                    power = PowerAtTheLimit + random.Next(-500, 500);
                    cyclesLeft = random.Next(0, longestCycles);
                }

                return [new CircuitInput("Wallboxes", Parent: null, MaximumPower: null, MaximumCurrent: 16m, IsEnforcedByDevices: false, power)];
            }
        };

        // Act
        simulation.RunUntil(10 * 60, surplus: 20000m);

        // Assert
        Assert.Equal(1, CountSwitches(simulation, 0));
        Assert.InRange(CountSwitches(simulation, 1), 0, maximumSwitches);
    }

    private static PlantLoad CreateLoad(string id) =>
        new(AllocationScenario.CreateLoad(id) with { Circuit = "Wallboxes" }, (setpoint, _) => setpoint);

    private static int CountSwitches(PlantSimulation simulation, int load)
    {
        var isRunning = simulation.Cycles.Select(cycle => cycle.Setpoints[load] > 0).Prepend(false).ToArray();
        return isRunning.Zip(isRunning.Skip(1)).Count(pair => pair.First != pair.Second);
    }
}
