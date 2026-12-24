using HomeBlaze.Energy.Control.Sessions;

namespace HomeBlaze.Energy.Tests.Control.Sessions;

public class ChargedEnergyTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void WhenPowerIsAdded_ThenTheEnergySinceAnyTimeIsKnown()
    {
        // Arrange: 6 kW for an hour, then nothing for an hour.
        var energy = new ChargedEnergy([]);
        Add(energy, Start, 120, 6000m);
        Add(energy, Start.AddHours(1), 120, 0m);

        // Assert
        Assert.Equal(6000m, energy.GetSince(Start), 3);
        Assert.Equal(6000m, energy.GetSince(Start.AddDays(-1)), 3);
        Assert.Equal(3000m, energy.GetSince(Start.AddMinutes(30)), 3);
        Assert.Equal(0m, energy.GetSince(Start.AddHours(1).AddMinutes(1)), 3);
        Assert.Equal(0m, energy.GetSince(Start.AddDays(1)));
    }

    [Fact]
    public void WhenTheComputerSleeps_ThenNothingIsAssumedForThisTime()
    {
        // Arrange
        var energy = new ChargedEnergy([]);
        energy.Add(Start, 6000m);

        // Act
        energy.Add(Start.AddHours(1), 6000m);
        energy.Add(Start.AddHours(1).AddSeconds(30), 6000m);

        // Assert
        Assert.Equal(50m, energy.GetSince(Start), 3);
    }

    [Fact]
    public void WhenItIsContinued_ThenTheEnergyFromBeforeCounts()
    {
        // Arrange
        var before = new ChargedEnergy([]);
        Add(before, Start, 120, 6000m);

        // Act
        var energy = new ChargedEnergy(before.Points);
        Add(energy, Start.AddHours(2), 120, 6000m);

        // Assert
        Assert.Equal(12000m, energy.GetSince(Start), 3);
        Assert.Equal(6000m, energy.GetSince(Start.AddHours(2)), 3);
    }

    [Fact]
    public void WhenTheClockIsSetBack_ThenTheEnergyGoesOn()
    {
        // Arrange
        var energy = new ChargedEnergy([]);
        Add(energy, Start, 120, 6000m);

        // Act
        Add(energy, Start.AddMinutes(-30), 120, 6000m);

        // Assert
        Assert.Equal(6000m, energy.GetSince(Start.AddMinutes(-30)), 3);
    }

    private static void Add(ChargedEnergy energy, DateTimeOffset from, int steps, decimal power)
    {
        for (var step = 0; step <= steps; step++)
        {
            energy.Add(from.AddSeconds(30 * step), power);
        }
    }
}
