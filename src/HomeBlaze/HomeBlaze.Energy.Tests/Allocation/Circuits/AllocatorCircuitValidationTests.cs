using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Surplus;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Allocation.Circuits;

/// <summary>
/// Invalid circuits throw when they are created, and an invalid tree of circuits in every cycle, also while no load of them runs.
/// </summary>
public class AllocatorCircuitValidationTests
{
    private static readonly CircuitInput ValidCircuit = new("Wallboxes", Parent: null, 11040m, 16m, IsEnforcedByDevices: false, 0m);

    public static TheoryData<string, int> InvalidCircuits => new()
    {
        { "'Wallboxes' is not unique", 0 },
        { "unknown parent 'House'", 1 },
        { "unknown parent 'wallboxes'", 2 },
        { "its own parent", 3 },
        { "its own parent", 4 },
        { "its own parent", 5 }
    };

    private static CircuitInput[] InvalidCircuitSet(int index) => index switch
    {
        0 => [ValidCircuit, ValidCircuit with { MaximumPower = 5000m }],
        1 => [ValidCircuit with { Parent = "House" }],
        2 => [ValidCircuit, ValidCircuit with { Name = "Pool", Parent = "wallboxes" }],
        3 => [ValidCircuit with { Parent = "Wallboxes" }],
        4 => [ValidCircuit, ValidCircuit with { Name = "A", Parent = "B" }, ValidCircuit with { Name = "B", Parent = "A" }],
        5 => [ValidCircuit with { Parent = "A" }, ValidCircuit with { Name = "A", Parent = "B" }, ValidCircuit with { Name = "B", Parent = "A" }],
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    [Theory]
    [MemberData(nameof(InvalidCircuits))]
    public void WhenACircuitIsInvalid_ThenThrows(string expectedMessage, int circuitSet)
    {
        // Arrange
        var circuits = InvalidCircuitSet(circuitSet);

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(() => Allocate([], [.. circuits]));
        Assert.Contains(expectedMessage, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Optimize)]
    [InlineData(FlexibleLoadMode.Off)]
    public void WhenTheCircuitOfALoadIsUnknown_ThenThrows(FlexibleLoadMode mode)
    {
        // Arrange
        var load = AllocationScenario.CreateLoad() with { Mode = mode, Circuit = "Garage" };

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(() => Allocate([load], [ValidCircuit]));
        Assert.Contains("unknown circuit 'Garage'", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1, 16, 0, nameof(CircuitInput.MaximumPower))]
    [InlineData(null, -1, 0, nameof(CircuitInput.MaximumCurrent))]
    [InlineData(11040, null, -1, nameof(CircuitInput.UnmanagedPower))]
    public void WhenALimitOrTheUnmanagedPowerIsNegative_ThenTheCircuitCannotBeCreated(int? power, int? current, int unmanaged, string expectedName)
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(expectedName, () => new CircuitInput("A", Parent: null, power, current, IsEnforcedByDevices: false, unmanaged));
        Assert.Throws<ArgumentOutOfRangeException>(
            expectedName, () => ValidCircuit with { MaximumPower = power, MaximumCurrent = current, UnmanagedPower = unmanaged });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-230)]
    public void WhenTheVoltageIsNotAboveZero_ThenTheCircuitCannotBeCreated(int voltage)
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(nameof(CircuitInput.PhaseVoltage), () => ValidCircuit with { PhaseVoltage = voltage });
    }

    private static void Allocate(ImmutableArray<LoadInput> loads, ImmutableArray<CircuitInput> circuits) =>
        Allocator.Allocate(AllocationScenario.StartTime, new SurplusResult(0m, BatteryRule.NoBattery), loads, circuits);
}
