using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Control.Circuits;
using HomeBlaze.Energy.Control.Ownership;
using HomeBlaze.Energy.Control.Sessions;
using HomeBlaze.Energy.Control.Setup;
using HomeBlaze.Energy.Control.Steering;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Site.Reading;

namespace HomeBlaze.Energy.Control;

/// <summary>
/// One device that a manager owns, from the moment it is configured or found in the saved files until it was given back.
/// </summary>
internal sealed class ManagedLoad
{
    private readonly TimeProvider _timeProvider;
    private readonly Action<ControlEvent> _report;
    private FlexibleLoadMode? _mode;
    private TimeSpan _changeInterval;
    private bool _wasSteerable;

    // The last one that was for another car, or null.
    private LoadCommand? _formerCommand;

    /// <summary>
    /// Creates a device that is neither controlled nor given back yet.
    /// </summary>
    /// <param name="controller">Sends what is asked of the device.</param>
    /// <param name="session">Follows the car at a charger.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="report">Takes what has happened.</param>
    public ManagedLoad(LoadController controller, ChargerSession session, TimeProvider timeProvider, Action<ControlEvent> report)
    {
        _timeProvider = timeProvider;
        _report = report;
        Controller = controller;
        Session = session;
        CircuitUse = new CircuitUse(this);
        Condition = new LoadCondition(controller, timeProvider, Report);
    }

    /// <summary>
    /// The key of the device.
    /// </summary>
    public string Key => Controller.Saved.Key;

    /// <summary>
    /// The canonical path of the device, as it was last known. The saved one can be older while it cannot be written.
    /// </summary>
    public string DevicePath => Setup?.DevicePath ?? Controller.Saved.DevicePath;

    /// <summary>
    /// Sends what is asked of the device.
    /// </summary>
    public LoadController Controller { get; }

    /// <summary>
    /// Follows the car at a charger.
    /// </summary>
    public ChargerSession Session { get; }

    /// <summary>
    /// Decides whether the load can be steered now.
    /// </summary>
    public LoadCondition Condition { get; }

    /// <summary>
    /// What the load can take from its circuits now.
    /// </summary>
    public CircuitUse CircuitUse { get; }

    /// <summary>
    /// Whether a car is plugged in, as far as it is known, or whether a load without a plug is ready.
    /// </summary>
    public bool HasSession { get; private set; } = true;

    /// <summary>
    /// The configured load, or null while the device is only given back.
    /// </summary>
    public ControlLoadSetup? Setup { get; private set; }

    /// <summary>
    /// The last reading, or null before the first one.
    /// </summary>
    public LoadPowerReading? Reading { get; private set; }

    /// <summary>
    /// What the device has reported last, or null before the first reading.
    /// </summary>
    public LoadMeasurement? Measurement { get; private set; }

    /// <summary>
    /// What the load can do now.
    /// </summary>
    public LoadControlStatus Status => Controller.Status;

    /// <summary>
    /// The state of the last decision.
    /// </summary>
    public LoadState Allocation { get; private set; } = new();

    /// <summary>
    /// Why the last decision was made, or null without one.
    /// </summary>
    public LoadReason? Reason { get; private set; }

    /// <summary>
    /// What is asked of the device, or null to leave it as it is.
    /// </summary>
    public LoadSetpoint? Setpoint { get; private set; }

    /// <summary>
    /// Whether the load does what its setting for missing data says.
    /// </summary>
    public bool IsDataMissing { get; private set; }

    /// <summary>
    /// Whether the load waits until its device has shown a lower limit.
    /// </summary>
    public bool IsStartWaiting => Setpoint is { Kind: LoadSetpointKind.Power } && Status.IsSwitchedOff;

    /// <summary>
    /// The number of phases of the load.
    /// </summary>
    public int Phases => Status.PowerModel?.Phases ?? 3;

    /// <summary>
    /// The name of the circuit of the load, or null.
    /// </summary>
    public string? Circuit => string.IsNullOrWhiteSpace(Setup?.Settings.Circuit) ? null : Setup.Settings.Circuit;

    /// <summary>
    /// What the manager does with the device.
    /// </summary>
    public LoadControlState State => LoadControlStateRule.GetState(this);

    /// <summary>
    /// Continues with the configuration of this cycle, before the device is read.
    /// </summary>
    /// <param name="setup">The load.</param>
    /// <param name="managerPath">The canonical path of the manager.</param>
    public void Configure(ControlLoadSetup setup, string? managerPath)
    {
        var isNew = Setup is null;
        Setup = setup;
        Session.DevicePath = setup.DevicePath;
        if (_mode != setup.Settings.Mode)
        {
            _mode = setup.Settings.Mode;
            Condition.ForgetRefusal();
        }

        Controller.Update(saved => saved with
        {
            DevicePath = setup.DevicePath,
            ManagerPath = managerPath,
            LoadName = setup.Name,
            ReportingDelay = setup.Settings.FindPower().ReportingDelay,
            IsKeptOff = _mode == FlexibleLoadMode.Off
        });

        if (isNew)
        {
            // Without a car, the first reading ends it again.
            HasSession = true;
            ContinueAllocation();
        }
    }

    /// <summary>
    /// Ends steering: the device gets back what its owner has set, or stays off.
    /// </summary>
    /// <param name="decision">What is done with the device.</param>
    /// <param name="forgetsFailures">Whether a device that has refused commands is tried again at once.</param>
    public void EndControl(HandBackDecision decision, bool forgetsFailures = true)
    {
        if (Setup is not null)
        {
            Session.Save(_timeProvider.GetUtcNow());
            if (forgetsFailures)
            {
                Condition.ForgetRefusal();
            }
        }

        var tracker = (Setup?.Settings as ChargerLoad)?.VehicleTracker;
        (Setup, Reason, IsDataMissing, _wasSteerable) = (null, null, false, false);
        if (decision != HandBackDecision.LeaveAlone)
        {
            Controller.Update(saved => saved with { IsKeptOff = decision == HandBackDecision.KeepOff });
        }

        Setpoint = decision == HandBackDecision.GiveBack ? LoadSetpoint.Normal : null;

        // Last, because it reads the device, whose library can throw.
        tracker?.EndFollowing();
    }

    /// <summary>
    /// Saves after the device was given back for a stop of the host that its car can draw its full power from now on, because no reading follows.
    /// </summary>
    public void SaveGivenBack()
    {
        if (HasSession && Controller.AppliedSetpoint is { Kind: LoadSetpointKind.Normal })
        {
            Session.FollowPossiblePower(Math.Max(Session.PossiblePower, SetpointPower.Get(LoadSetpoint.Normal, Status.PowerModel)), _timeProvider.GetUtcNow());
        }
    }

    /// <summary>
    /// Notes where the device is now.
    /// </summary>
    public void SetDevicePath(string path) => Controller.Update(saved => saved with { DevicePath = path });

    /// <summary>
    /// Takes the reading of this cycle.
    /// </summary>
    /// <param name="load">The load, or null while its device is missing.</param>
    /// <param name="reading">The power of the load.</param>
    /// <param name="measurement">What the device has reported last.</param>
    /// <param name="now">The current time.</param>
    public void Observe(ISteeredLoad? load, LoadPowerReading reading, LoadMeasurement measurement, DateTimeOffset now)
    {
        if (Measurement is { ReadAt: null } && measurement.ReadAt is not null)
        {
            Controller.ForgetFailures();
        }

        (Reading, Measurement) = (reading, measurement);
        if (load is not null)
        {
            Controller.Observe(load);
        }

        if (Setup is { } setup)
        {
            FollowSession(setup, measurement, now);
            Condition.Follow(setup, Status, reading, measurement, Setpoint, isLeftAlone: Session.WaitingUntil is not null);
            if (Condition.IsSteerable && !_wasSteerable && HasSession && Allocation.ReadySince is not null)
            {
                ContinueSteering();
            }

            _wasSteerable = Condition.IsSteerable;
        }

        // Also while the device is only given back, because it can be out of reach when it is controlled again.
        CircuitUse.Follow(measurement, Controller.IsCalling ? Controller.CurrentCommand : GetSessionCommand());
        Session.FollowPossiblePower(CircuitUse.Load.PossiblePower, now);
    }

    /// <summary>
    /// Creates the input of the allocation.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <param name="isSurplusMissing">Whether the surplus has not been known for some minutes.</param>
    /// <param name="isSurplusUncertain">Whether the surplus is not known now, so that everything stays as it is.</param>
    public LoadInput CreateInput(DateTimeOffset now, bool isSurplusMissing, bool isSurplusUncertain)
    {
        var (input, isDataMissing) = LoadInputFactory.Create(this, now, isSurplusMissing, isSurplusUncertain);
        _changeInterval = input.Options.ChangeInterval;
        IsDataMissing = isDataMissing && Condition.IsSteerable;
        return input;
    }

    /// <summary>
    /// Takes the decision of the allocation.
    /// </summary>
    /// <param name="decision">The decision.</param>
    /// <param name="mustWait">Whether the setpoint must not rise yet, because the circuit has no room before another device has followed.</param>
    /// <param name="now">The current time.</param>
    public void Decide(LoadDecision decision, bool mustWait, DateTimeOffset now)
    {
        if (!Condition.IsSteerable)
        {
            Reason = null;
            Setpoint = _mode == FlexibleLoadMode.Off ? null : LoadSetpoint.Normal;
            return;
        }

        // Without the surplus, the decision follows another mode, so its reason is not the one of the load.
        Reason = mustWait ? new LoadReason(LoadReasonKind.LimitedByCircuit) : decision.Reason;
        Reason = IsDataMissing ? null : Reason;
        Allocation = mustWait ? Allocation.WithSetpoint(CircuitUse.GetWaitingSetpoint(), now) : decision.State;
        Setpoint = Allocation.Setpoint.Kind == LoadSetpointKind.Power ? GetStartSetpoint(Allocation.Setpoint) : Allocation.Setpoint;
    }

    /// <summary>
    /// Sends what is asked of the device, if it is needed and not too early.
    /// </summary>
    /// <param name="load">The load, or null while its device is missing.</param>
    public void Act(ISteeredLoad? load)
    {
        if (Setpoint is { } setpoint)
        {
            Controller.Ask(load, setpoint, _changeInterval, Measurement?.ReadAt, hasSettled: Reading?.SettlingUntil is null);
        }
    }

    private void FollowSession(ControlLoadSetup setup, LoadMeasurement measurement, DateTimeOffset now)
    {
        // Without a plug, a load that is not ready starts again later.
        var hasSession = setup.Settings.IsPluggedIn ?? setup.Load.IsReady;
        if (setup.Settings is ChargerLoad charger)
        {
            Session.Follow(now, charger, measurement);
            if (Session.WasPluggedIn)
            {
                Report(ControlEventKind.PluggedIn);
            }

            if (Session.WasUnplugged)
            {
                Report(ControlEventKind.Unplugged);
            }

            // Offline, the car is most likely still there.
            hasSession = charger.IsPluggedIn ?? HasSession;
        }

        if (HasSession && !hasSession)
        {
            Allocation = new LoadState();
            Condition.EndSession();
            Controller.ForgetProblem();
            _formerCommand = Controller.LastCommand;
        }

        HasSession = hasSession;
    }

    private void ContinueSteering()
    {
        if (GetSessionCommand()?.Setpoint.Kind == LoadSetpointKind.Normal && Status.IsSwitchedOff && Allocation.Setpoint.Kind == LoadSetpointKind.Off)
        {
            // It could not be given back, for example while its cloud was down, so it is still off since then.
            Allocation = Allocation.WithoutSurplus();
        }
        else
        {
            ContinueAllocation();
        }
    }

    // The allocation must know what the device does, for example after a restart or after it was left to its owner.
    private void ContinueAllocation()
    {
        var command = GetSessionCommand();
        Allocation = Allocation with
        {
            Setpoint = command?.Setpoint ?? LoadSetpoint.Normal,
            SwitchedAt = command?.SentAt,
            ChangedAt = command?.SentAt,
            SurplusSince = null,
            DeficitSince = null
        };
    }

    private LoadCommand? GetSessionCommand() => Controller.LastCommand == _formerCommand ? null : Controller.LastCommand;

    // A device that is off must show each lower limit before it starts. With the minimum, it never has to wait for that twice.
    private LoadSetpoint? GetStartSetpoint(LoadSetpoint setpoint)
    {
        if (Condition.IsUncertain)
        {
            return null;
        }

        return Status is { IsSwitchedOff: true, PowerModel: { } model } ? LoadSetpoint.OfPower(Math.Min(model.MinimumPower, setpoint.Power)) : setpoint;
    }

    private void Report(ControlEventKind kind, string? message = null) => _report(new ControlEvent(kind, Setup?.Name, _timeProvider.GetUtcNow(), message));
}
