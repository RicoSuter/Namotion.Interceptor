using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Results.Accumulation;
using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Results.Profiles;

/// <summary>
/// Keeps the course of the last 31 days.
/// </summary>
/// <param name="loadIds">The identifiers of the loads.</param>
/// <param name="state">The state at the start.</param>
internal sealed class ProfileRecorder(ImmutableArray<string> loadIds, ProfileState state)
{
    private const int MaximumDays = 31;

    private readonly Queue<DayProfile> _finished = new(state.Finished);
    private DayProfileAccumulator? _current = state.Current?.Clone();

    /// <summary>
    /// The state to continue from. It does not change anymore.
    /// </summary>
    public ProfileState State => new([.. _finished], _current?.Clone());

    /// <summary>
    /// Starts a step of a local day, covered or not.
    /// </summary>
    public void StartStep(DateOnly date, DateTimeOffset now)
    {
        if (_current?.Date != date)
        {
            FinishDay();
            _current = new DayProfileAccumulator(date, now, loadIds);
        }

        _current.StartStep(now);
    }

    /// <inheritdoc cref="DayProfileAccumulator.AddStep"/>
    public void AddStep(SimulationVariant variant, decimal baseLoad, in HouseStep flows, ReadOnlySpan<decimal> powers) =>
        _current!.AddStep(variant, baseLoad, flows, powers);

    /// <inheritdoc cref="DayProfileAccumulator.AddLoadStep"/>
    public void AddLoadStep(
        SimulationVariant variant, int loadIndex, in LoadStep step, DateTimeOffset? pluggedInAt, LoadReasonKind? reason, bool isManagerActive) =>
        _current!.AddLoadStep(variant, loadIndex, step, pluggedInAt, reason, isManagerActive);

    /// <summary>
    /// Creates the profiles of the days until now, the last one only until then.
    /// </summary>
    public ImmutableArray<DayProfile> CreateProfiles() => _current is { } current ? [.. _finished, current.CreateProfile()] : [.. _finished];

    private void FinishDay()
    {
        if (_current is not { } finished)
        {
            return;
        }

        _finished.Enqueue(finished.CreateProfile());
        if (_finished.Count >= MaximumDays)
        {
            _finished.Dequeue();
        }
    }
}
