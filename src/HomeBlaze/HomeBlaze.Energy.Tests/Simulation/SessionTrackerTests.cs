using HomeBlaze.Energy.Results.Accumulation;
using HomeBlaze.Energy.Simulation.Execution;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Tariffs;

namespace HomeBlaze.Energy.Tests.Simulation;

/// <summary>
/// Recorded power that a charger reports up to 2 min late, or before the plug in, with steps of 30 s.
/// </summary>
public class SessionTrackerTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 15, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void WhenTheNextCarArrivesSoon_ThenLatePowerStaysInTheLastSessionAlsoAcrossACheckpoint()
    {
        // Arrange: the first car leaves after step 4, and its power is reported until step 7. The second one arrives after step 9, and its
        // power is reported from step 8 on, so both belong to the 4 steps before its plug in.
        var first = CreateSession(0, 4);
        var second = CreateSession(10, null);
        var tracker = CreateTracker(ChargerState.Empty, first);
        tracker.StartSession(At(0));
        AddSteps(tracker, 0, 4);
        tracker.EndSession(At(4));
        AddSteps(tracker, 4, 5);

        // Act: a checkpoint after step 5, from which the steps that are already counted come again.
        var continued = CreateTracker(tracker.State, second);
        AddSteps(tracker, 5, 8);
        AddSteps(continued, 5, 10);
        continued.StartSession(At(10));
        AddSteps(continued, 10, 12);

        // Assert
        Assert.Equal(8 * 100m, GetEnergy(first));
        Assert.Equal(4 * 100m, GetEnergy(second));
    }

    private static SessionAccumulator CreateSession(int pluggedIn, int? unplugged) =>
        new(new ChargingSession("Car", At(pluggedIn), unplugged is { } step ? At(step) : null, 0m, 0m, null, null, 1m));

    private static SessionTracker CreateTracker(ChargerState state, params SessionAccumulator[] sessions) =>
        new(sessions, TimeSpan.FromMinutes(2), TimeSpan.FromSeconds(30), state);

    private static void AddSteps(SessionTracker tracker, int from, int to)
    {
        for (var step = from; step < to; step++)
        {
            tracker.AddStep(SimulationVariant.Real, new LoadStep(
                At(step), TimeSpan.FromSeconds(30), 12000m, new EnergySplit(100m, 0m, 0m), new EnergyPrice(0.3m, 0.1m)));
        }
    }

    private static decimal GetEnergy(SessionAccumulator session) =>
        session[SimulationVariant.Real].CreateResult(averageImportPrice: 0.3m, openUntil: null, vehicle: null).Energy.Total;

    private static DateTimeOffset At(int step) => Start + step * TimeSpan.FromSeconds(30);
}
