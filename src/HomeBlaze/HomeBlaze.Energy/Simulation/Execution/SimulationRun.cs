using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Accumulation;
using HomeBlaze.Energy.Simulation.Execution.RealManager;
using HomeBlaze.Energy.Simulation.Recording;

namespace HomeBlaze.Energy.Simulation.Execution;

/// <summary>
/// One run of a simulation over a timeline. All variants take exactly the same steps.
/// </summary>
internal sealed class SimulationRun
{
    // After a longer gap, the surplus before it says nothing about the time in between.
    private static readonly TimeSpan MaximumGap = TimeSpan.FromMinutes(3);

    private readonly SimulationOptions _options;
    private readonly SimulationState _start;
    private readonly HouseTimeline _timeline;
    private readonly RecordedVariant _real;
    private readonly SimulatedVariant _withoutManager;
    private readonly SimulatedVariant _withManager;
    private readonly ImmutableArray<SessionAccumulator> _sessions;
    private readonly VehicleFactory _vehicles;
    private readonly SessionTracker[] _trackers;
    private readonly ResultsRecorder _recorder;
    private readonly ManagerTracker _manager;

    // Kept, because a run has up to a million steps.
    private readonly LoadReasonKind?[] _realReasons;
    private readonly LoadReasonKind?[] _simulatedReasons;

    // Null before the first covered step of this run. A longer gap before it does not matter, because no car was plugged in then.
    private DateTimeOffset? _coveredUntil;

    public SimulationRun(SimulationOptions options, SimulationState state, HouseTimeline timeline)
    {
        _options = options;
        _start = state;
        _timeline = timeline;
        _real = new RecordedVariant(timeline, options.Battery, state.Variants[(int)SimulationVariant.Real]);
        _withoutManager = new SimulatedVariant(
            options, hasManager: false, state.Variants[(int)SimulationVariant.WithoutManager]);
        _withManager = new SimulatedVariant(
            options, hasManager: true, state.Variants[(int)SimulationVariant.WithManager]);

        _sessions = [.. timeline.Sessions.Select(session => new SessionAccumulator(session))];
        _vehicles = new VehicleFactory(
            timeline, [.. state.Sessions.Concat(_sessions).Select(session => session.Session)], state.StartTime);
        _trackers = [.. options.Loads.Select((load, index) => new SessionTracker(
            _sessions.Where(session => session.Session.LoadId == load.Charger.Id), load.Charger.ReportingDelay, timeline.Step, state.Chargers[index]))];
        _recorder = new ResultsRecorder(options, _trackers, state);
        _manager = new ManagerTracker(options, timeline, state.Manager);
        (_realReasons, _simulatedReasons) = (new LoadReasonKind?[options.Loads.Length], new LoadReasonKind?[options.Loads.Length]);
    }

    public SimulationUpdate Execute(CancellationToken cancellationToken)
    {
        SimulationState? checkpoint = null;
        for (var index = 0; index <= _timeline.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // The order matters: what ends now still belongs to the day and the state before.
            var now = _timeline.From + index * _timeline.Step;
            EndSessions(now);
            if (now == _timeline.ContinueFrom)
            {
                checkpoint = CreateCheckpoint(now);
            }

            if (index < _timeline.Count)
            {
                _recorder.StartStep(now);
                StartSessions(now);
                RunStep(index, now);
            }
        }

        AddMissingEnergyOfOpenSessions();
        var end = _timeline.From + _timeline.Count * _timeline.Step;
        var results = ResultsCalculator.Calculate(
            _options, _start.StartTime, end, _recorder.Days, [.. _start.Sessions, .. _sessions], _recorder.CreateProfiles()) with
        {
            ActivePeriods = [.. _manager.Periods]
        };

        return new SimulationUpdate(checkpoint!, results, _withManager.GetLoadStatus(), GetOpenSessions());
    }

    // No car is plugged in now, so there is nothing to keep about cars.
    private SimulationState CreateCheckpoint(DateTimeOffset now) => new(_start, now)
    {
        Variants = [_real.State, _withoutManager.State, _withManager.State],
        Chargers = [.. _trackers.Select(tracker => tracker.State)],
        Days = _recorder.GetDaySnapshot(),
        Sessions = [.. _start.Sessions, .. _sessions.Where(session => session.Session.PluggedInAt < now)],
        Profiles = _recorder.ProfileState,
        Manager = _manager.State
    };

    private ImmutableArray<OpenSession> GetOpenSessions() =>
    [
        .. _trackers.Index()
            .Where(tracker => tracker.Item.Current is not null)
            .Select(tracker => (Load: _options.Loads[tracker.Index], tracker.Item.Current!.Session))
            .Select(open => new OpenSession(open.Load, open.Session, _vehicles.GetUnpluggedAt(open.Session)))
    ];

    private void EndSessions(DateTimeOffset now)
    {
        for (var index = 0; index < _trackers.Length; index++)
        {
            if (_trackers[index].EndSession(now) is { } session)
            {
                AddMissingEnergy(index, session);
                _withoutManager.Unplug(index);
                _withManager.Unplug(index);
            }
        }
    }

    private void StartSessions(DateTimeOffset now)
    {
        for (var index = 0; index < _trackers.Length; index++)
        {
            if (_trackers[index].StartSession(now) is { Session: var session } started)
            {
                var load = _options.Loads[index].WithPhases(session.Phases);
                started.Vehicle = _vehicles.FindVehicle(load, session);
                var model = _vehicles.Create(load, session, started.Vehicle);
                _withoutManager.PlugIn(index, load, model, observer: null, session.PluggedInAt);
                _withManager.PlugIn(
                    index, load, model, _vehicles.CreateObserver(_options.Loads[index], load, session, started.Vehicle), session.PluggedInAt);
            }
        }
    }

    // After the checkpoint, because what these cars lack can still change.
    private void AddMissingEnergyOfOpenSessions()
    {
        for (var index = 0; index < _trackers.Length; index++)
        {
            if (_trackers[index].Current is { } session)
            {
                AddMissingEnergy(index, session);
            }
        }
    }

    private void AddMissingEnergy(int loadIndex, SessionAccumulator session)
    {
        _recorder.AddMissingEnergy(SimulationVariant.WithoutManager, loadIndex, session, _withoutManager.GetMissingEnergy(loadIndex));
        _recorder.AddMissingEnergy(SimulationVariant.WithManager, loadIndex, session, _withManager.GetMissingEnergy(loadIndex));
    }

    private void RunStep(int index, DateTimeOffset now)
    {
        var isCovered = _timeline.TryGetStep(index, out var recorded);
        _manager.Step(index, now, isCovered);
        if (!isCovered)
        {
            _recorder.AddUncoveredTime(_timeline.Step);
            _real.SkipStep();
            return;
        }

        if (now - _coveredUntil > MaximumGap)
        {
            _withManager.ForgetSurplus();
        }

        var step = new CoveredStep(now, _timeline.Step, _options.Tariff.GetPrice(now), recorded.BaseLoad);
        var flows = _real.Step(index, recorded, out var batteryChange);
        _recorder.AddCoveredTime(step, flows.LoadPower, _timeline.GetNegativePower(index), _manager);
        _recorder.AddStep(SimulationVariant.Real, step, flows, _real.Powers, batteryChange, GetRealReasons(index));
        _recorder.AddReplay(step, _real.Replay(recorded, flows.LoadPower, _timeline.Step, out batteryChange), batteryChange);

        flows = _withoutManager.Step(now, recorded, _timeline.Step, default, out batteryChange);
        _recorder.AddStep(SimulationVariant.WithoutManager, step, flows, _withoutManager.Powers, batteryChange, reasons: default);

        flows = _withManager.Step(
            now, recorded, _timeline.Step, new ManagerStep(_manager.Modes, _manager.IsActive, _real.Powers), out batteryChange);
        _recorder.AddStep(SimulationVariant.WithManager, step, flows, _withManager.Powers, batteryChange, GetReasonsWithManager());
        _coveredUntil = now + _timeline.Step;
    }

    // Those of the real manager, also of another one that steered the charger. Null while a load ran by itself.
    private ReadOnlySpan<LoadReasonKind?> GetRealReasons(int index)
    {
        for (var loadIndex = 0; loadIndex < _realReasons.Length; loadIndex++)
        {
            var isSteered = _manager.IsActive || _manager.IsSteeredByOther[loadIndex];
            _realReasons[loadIndex] = isSteered ? _timeline.GetReason(loadIndex, index) : null;
        }

        return _realReasons;
    }

    // A car that charges as the real one does so for the reason of the real manager.
    private ReadOnlySpan<LoadReasonKind?> GetReasonsWithManager()
    {
        for (var loadIndex = 0; loadIndex < _simulatedReasons.Length; loadIndex++)
        {
            _simulatedReasons[loadIndex] = _withManager.IsFollowing(loadIndex) ? _realReasons[loadIndex] : _withManager.Decisions[loadIndex].Reason.Kind;
        }

        return _simulatedReasons;
    }
}
