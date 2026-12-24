using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Control.Circuits;

namespace HomeBlaze.Energy.Tests.Control.Circuits;

public class CircuitGuardTests
{
    private const decimal Ampere = 690m;

    private static readonly ImmutableArray<CircuitInput> Circuits =
    [
        new("House", null, null, 25m, IsEnforcedByDevices: false, 0m),
        new("Cable", "House", null, 16m, IsEnforcedByDevices: false, 0m),
        new("Shared", "House", null, 16m, IsEnforcedByDevices: true, 0m)
    ];

    [Theory]
    [InlineData(16, 6, true)]
    [InlineData(10, 6, false)]
    [InlineData(10, 7, true)]
    public void WhenAnotherLoadCanStillDrawMore_ThenARiseWaitsUntilThereIsRoom(int otherPossible, int setpoint, bool mustWait)
    {
        // Act: the other one has already got a lower setpoint, but has not shown it.
        var waiting = CircuitGuard.FindWaiting(Circuits, [Create("Cable", otherPossible), Create("Cable", 0)], [6 * Ampere, setpoint * Ampere]);

        // Assert
        Assert.Equal([false, mustWait], waiting);
    }

    [Fact]
    public void WhenDevicesKeepTheLimit_ThenOnlyTheCircuitAboveCounts()
    {
        // Act
        var first = CircuitGuard.FindWaiting(Circuits, [Create("Shared", 16), Create("Shared", 0)], [6 * Ampere, 9 * Ampere]);
        var second = CircuitGuard.FindWaiting(Circuits, [Create("Shared", 16), Create("Shared", 0)], [6 * Ampere, 10 * Ampere]);

        // Assert
        Assert.Equal((false, true), (first[1], second[1]));
    }

    [Fact]
    public void WhenSeveralLoadsRise_ThenTheFirstOnesGetTheRoom()
    {
        // Act
        var waiting = CircuitGuard.FindWaiting(
            Circuits, [Create("Cable", 0), Create("Cable", 0), Create(null, 0)], [10 * Ampere, 7 * Ampere, 16 * Ampere]);

        // Assert
        Assert.Equal([false, true, false], waiting);
    }

    [Theory]
    [InlineData("Cable", 3, 1380, "Cable", 1380)]
    [InlineData("Cable", 1, 460, "Cable", 1380)]
    [InlineData("Shared", 3, 1380, "House", 1380)]
    public void WhenALoadDrawsMoreThanItsSetpoint_ThenTheNearestCircuitOfTheManagerCountsIt(string name, int phases, int power, string counted, int expected)
    {
        // Act
        var circuits = CircuitGuard.AddExcess(Circuits, [(name, phases, power), (null, 3, 5000m), (name, 3, 0m)]);

        // Assert
        Assert.Equal(expected, circuits.Single(circuit => circuit.Name == counted).UnmanagedPower);
        Assert.Equal(expected, circuits.Sum(circuit => circuit.UnmanagedPower));
    }

    private static CircuitLoad Create(string? circuit, int amperes) => new(circuit, 3, amperes * Ampere);
}
