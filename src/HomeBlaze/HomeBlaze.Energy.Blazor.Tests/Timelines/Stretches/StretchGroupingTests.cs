using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Timelines;
using HomeBlaze.Energy.Blazor.Timelines.Stretches;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Blazor.Tests.Timelines.Stretches;

public class StretchGroupingTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 15, 8, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(null, LoadReasonKind.OnSurplus, 2)]
    [InlineData(LoadReasonKind.OnSurplus, null, 2)]
    [InlineData(LoadReasonKind.OnSurplus, LoadReasonKind.OnSurplus, 1)]
    [InlineData(null, null, 1)]
    public void WhenTheManagerIsSwitchedWhileACarChargesWithTheSamePower_ThenTheStretchesAreDividedInBothDirections(
        LoadReasonKind? first, LoadReasonKind? second, int expectedCount)
    {
        // Arrange
        var periods = new[] { CreatePeriod(hour: 0, first), CreatePeriod(hour: 2, second) };

        // Act
        var groups = StretchGrouping.Create(periods, _ => (null, TimelineSource.Real, StretchKind.Charging), StretchDetail.Timeline);

        // Assert
        Assert.Equal(expectedCount, groups.Count);
    }

    private static LoadPeriod CreatePeriod(int hour, LoadReasonKind? reason) => new(
        Start.AddHours(hour), Start.AddHours(hour + 2), reason, MinimumPower: 7000m, MaximumPower: 7000m, new EnergySplit(14_000m, 0m, 0m), PvCost: 0m, GridCost: 0m);
}
