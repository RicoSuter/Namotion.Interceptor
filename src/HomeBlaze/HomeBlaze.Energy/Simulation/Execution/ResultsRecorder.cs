using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Results.Accumulation;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Simulation.Execution.RealManager;
using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Simulation.Execution;

/// <summary>
/// Adds the steps of all variants to their days and sessions.
/// </summary>
internal sealed class ResultsRecorder
{
    private readonly SimulationOptions _options;
    private readonly SessionTracker[] _trackers;
    private readonly List<DayAccumulator> _days;
    private readonly ProfileRecorder _profiles;
    private bool _isManagerActive;

    /// <param name="options">The options of the simulation.</param>
    /// <param name="trackers">The sessions per load.</param>
    /// <param name="state">The state at the start.</param>
    public ResultsRecorder(SimulationOptions options, SessionTracker[] trackers, SimulationState state)
    {
        _options = options;
        _trackers = trackers;
        _days = CopyDays(state.Days);
        _profiles = new ProfileRecorder([.. options.Loads.Select(load => load.Charger.Id)], state.Profiles);
    }

    /// <summary>
    /// The days until now.
    /// </summary>
    public IReadOnlyCollection<DayAccumulator> Days => _days;

    /// <summary>
    /// Creates a copy of the days that does not change anymore.
    /// </summary>
    public ImmutableArray<DayAccumulator> GetDaySnapshot() => [.. CopyDays(_days)];

    /// <inheritdoc cref="ProfileRecorder.State"/>
    public ProfileState ProfileState => _profiles.State;

    /// <inheritdoc cref="ProfileRecorder.CreateProfiles"/>
    public ImmutableArray<DayProfile> CreateProfiles() => _profiles.CreateProfiles();

    /// <summary>
    /// Starts a step, and its local day when it is a new one.
    /// </summary>
    public void StartStep(DateTimeOffset now)
    {
        var date = _options.GetLocalDate(now);
        if (_days.Count == 0 || _days[^1].Date != date)
        {
            _days.Add(new DayAccumulator(date, _trackers.Length));
        }

        _profiles.StartStep(date, now);
    }

    /// <inheritdoc cref="DayAccumulator.AddUncoveredTime"/>
    public void AddUncoveredTime(TimeSpan duration) => _days[^1].AddUncoveredTime(duration);

    /// <inheritdoc cref="DayAccumulator.AddCoveredTime"/>
    public void AddCoveredTime(in CoveredStep step, decimal consumedPower, (decimal PvPower, decimal BaseLoad) negativePower, ManagerTracker manager)
    {
        _isManagerActive = manager.IsActive;
        _days[^1].AddCoveredTime(step, consumedPower, negativePower);
        _days[^1].ManagerTime.Add(step.Duration, manager.IsActive, manager.IsOtherActive);
        for (var index = 0; index < _trackers.Length; index++)
        {
            _trackers[index].Current?.ManagerTime.Add(step.Duration, manager.IsActive, manager.IsSteeredByOther[index]);
        }
    }

    /// <summary>
    /// Adds a covered step of the replay of the real house.
    /// </summary>
    public void AddReplay(in CoveredStep step, in HouseStep flows, decimal batteryChange) => _days[^1].Replay.AddFlows(flows, step, batteryChange);

    /// <summary>
    /// Adds a covered step of a variant.
    /// </summary>
    /// <param name="variant">The variant.</param>
    /// <param name="step">The step.</param>
    /// <param name="flows">The flows of the house.</param>
    /// <param name="powers">Power in W per load.</param>
    /// <param name="batteryChange">Energy in Wh by which the stored energy of the battery changed.</param>
    /// <param name="reasons">Why the manager let each load charge or wait, null for one that ran by itself. Empty in a variant without a manager.</param>
    public void AddStep(
        SimulationVariant variant,
        in CoveredStep step,
        in HouseStep flows,
        ReadOnlySpan<decimal> powers,
        decimal batteryChange,
        ReadOnlySpan<LoadReasonKind?> reasons)
    {
        var totals = _days[^1][variant];
        totals.AddFlows(flows, step, batteryChange);
        _profiles.AddStep(variant, step.BaseLoad, flows, powers);

        var energy = LoadEnergy.Create(flows, step.BaseLoad);
        for (var index = 0; index < powers.Length; index++)
        {
            var loadStep = new LoadStep(step.Start, step.Duration, powers[index], energy.Share(powers[index], step.Duration), step.Price);
            totals.AddLoad(index, loadStep);

            var session = _trackers[index].Current;
            var levelBefore = session?.GetLevel(variant);
            _trackers[index].AddStep(variant, loadStep);
            loadStep = loadStep with { LevelBefore = levelBefore, LevelAfter = session?.GetLevel(variant) };
            _profiles.AddLoadStep(variant, index, loadStep, session?.Session.PluggedInAt, reasons.IsEmpty ? null : reasons[index], _isManagerActive);
        }
    }

    /// <summary>
    /// Sets the energy in Wh that the car of a session did not get. It counts on the current day, which is the last one on which the car was
    /// plugged in as long as the next day has not started.
    /// </summary>
    public void AddMissingEnergy(SimulationVariant variant, int loadIndex, SessionAccumulator session, decimal energy)
    {
        session[variant].MissingEnergy = energy;
        _days[^1][variant].AddMissingEnergy(loadIndex, energy);
    }

    // Only the last day goes on.
    private static List<DayAccumulator> CopyDays(IReadOnlyList<DayAccumulator> days) =>
        [.. days.Take(days.Count - 1), .. days.TakeLast(1).Select(day => day.Clone())];
}
