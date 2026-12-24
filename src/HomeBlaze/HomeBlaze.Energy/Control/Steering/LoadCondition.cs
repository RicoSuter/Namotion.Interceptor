using HomeBlaze.Energy.Control.Setup;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Site.Reading;
using HomeBlaze.Energy.Loads;

namespace HomeBlaze.Energy.Control.Steering;

/// <summary>
/// Decides whether a load can be steered now, and notices what its owner should know.
/// </summary>
/// <param name="controller">Sends what is asked of the device.</param>
/// <param name="timeProvider">The clock.</param>
/// <param name="report">Takes what has happened, with the details for the user or null.</param>
internal sealed class LoadCondition(LoadController controller, TimeProvider timeProvider, Action<ControlEventKind, string?> report)
{
    private const int RefusedCallCount = 3;
    private static readonly TimeSpan RefusalTime = TimeSpan.FromHours(1);
    private static readonly TimeSpan SavingFailureTime = TimeSpan.FromMinutes(10);

    private readonly ExternalChangeDetector _externalChange = new();
    private readonly StartMonitor _start = new(timeProvider);
    private long? _refusedSince;
    private long? _savingFailedSince;
    private int _failures;
    private int _savingFailures;
    private int _refusals;
    private bool _couldFollow;
    private bool _isLimitChanged;

    /// <summary>
    /// Whether the load takes part in the allocation.
    /// </summary>
    public bool IsSteerable { get; private set; }

    /// <summary>
    /// Whether the load is left to its owner, who has switched it off.
    /// </summary>
    public bool IsLeftToOwner => _externalChange.IsLeftToOwner;

    /// <summary>
    /// Whether the owner may have switched off the load, so that it must not be switched on now.
    /// </summary>
    public bool IsUncertain => _externalChange.IsUncertain;

    /// <summary>
    /// Whether the load is given back for a while, because it has refused several commands.
    /// </summary>
    public bool IsRefused => _refusedSince is { } since && timeProvider.GetElapsedTime(since) < RefusalTime;

    /// <summary>
    /// Whether the load is given back for a while, because its state cannot be saved. Without it, the device could not be given back after a crash.
    /// </summary>
    public bool IsSavingFailing => _savingFailedSince is { } since && timeProvider.GetElapsedTime(since) < SavingFailureTime;

    /// <summary>
    /// Whether the device did not start in this session, so it stays on.
    /// </summary>
    public bool DidNotStart => _start.DidNotStart;

    /// <summary>
    /// Takes the reading of this cycle.
    /// </summary>
    /// <param name="setup">The load.</param>
    /// <param name="status">What the load can do now.</param>
    /// <param name="reading">The reading.</param>
    /// <param name="measurement">What the device has reported last.</param>
    /// <param name="asked">What was asked of the device in the last cycle, or null for nothing.</param>
    /// <param name="isLeftAlone">Whether the device must be left alone for a while, because it can be the wrong one.</param>
    public void Follow(
        ControlLoadSetup setup, LoadControlStatus status, LoadPowerReading reading, LoadMeasurement measurement, LoadSetpoint? asked, bool isLeftAlone)
    {
        var isReady = setup.Load.IsReady && status.PowerModel is not null && !isLeftAlone;
        FollowOwner(setup, status, measurement.ReadAt, isReady);
        FollowSaving();
        CountRefusals(setup);
        FollowRefusals(isReady && asked is { Kind: not LoadSetpointKind.Normal });

        var isWaitingForPower = reading.Power is null && measurement is { Power: not null, IsBeforeCommand: false };
        FollowStart(status, reading, isReady && !isWaitingForPower && asked is { Kind: LoadSetpointKind.Power });
        IsSteerable = isReady && !IsLeftToOwner && !IsRefused && !IsSavingFailing;
    }

    /// <summary>
    /// Forgets what belongs to the last session, for example because the car was unplugged.
    /// </summary>
    public void EndSession()
    {
        _start.Reset();
        (_refusedSince, _refusals) = (null, 0);
    }

    /// <summary>
    /// Tries again to steer a device that has refused commands, because its owner has changed the mode or the control has ended.
    /// </summary>
    public void ForgetRefusal()
    {
        (_refusedSince, _refusals) = (null, 0);
        controller.ForgetFailures();
    }

    private static decimal GetIdlePower(LoadPowerModel? model) => model switch
    {
        ContinuousPowerModel continuous => Math.Min(continuous.Resolution, continuous.MinimumPower / 2),
        _ => (model?.MinimumPower ?? 0m) / 2
    };

    private void FollowOwner(ControlLoadSetup setup, LoadControlStatus status, DateTimeOffset? readAt, bool isReady)
    {
        var wasLeftToOwner = IsLeftToOwner;
        var settings = setup.Settings;
        _externalChange.Follow(settings.ExternalChange, settings.Mode, isReady, status.IsSwitchedOffByOthers, readAt);
        if (IsLeftToOwner && !wasLeftToOwner)
        {
            report(ControlEventKind.SwitchedOffByOthers, null);
        }

        if (status.IsLimitChangedByOthers && !_isLimitChanged)
        {
            report(ControlEventKind.LimitChangedByOthers, null);
        }

        _isLimitChanged = status.IsLimitChangedByOthers;
    }

    private void FollowSaving()
    {
        if (controller.SavingFailures > _savingFailures)
        {
            _savingFailedSince = timeProvider.GetTimestamp();
            if (_savingFailures == 0)
            {
                report(ControlEventKind.SavingFailed, controller.Problem);
            }
        }
        else if (controller.SavingFailures == 0)
        {
            _savingFailedSince = null;
        }

        _savingFailures = controller.SavingFailures;
    }

    // A command to a device that cannot be reached is not refused by it. The libraries also refuse one themselves before the first answer. Some chargers
    // refuse any command without a car, which says nothing about the next one.
    private void CountRefusals(ControlLoadSetup setup)
    {
        var canFollow = setup.Load.IsAnswering && setup.Settings.IsPluggedIn != false;
        var failures = controller.Failures;
        if (failures == 0)
        {
            _refusals = 0;
        }
        else if (failures > _failures && canFollow && _couldFollow && controller.SavingFailures == 0)
        {
            _refusals++;
        }

        (_failures, _couldFollow) = (failures, canFollow);
    }

    private void FollowRefusals(bool isSteered)
    {
        if (IsRefused)
        {
            return;
        }

        _refusedSince = null;
        if (isSteered && _refusals >= RefusedCallCount)
        {
            _refusedSince = timeProvider.GetTimestamp();
            report(ControlEventKind.CommandsRefused, controller.Problem);
        }
    }

    private void FollowStart(LoadControlStatus status, LoadPowerReading reading, bool isAsked)
    {
        var didNotStart = DidNotStart;
        _start.Follow(status.IsSwitchedOff, isAsked, reading.Power, GetIdlePower(status.PowerModel));
        if (DidNotStart && !didNotStart)
        {
            report(ControlEventKind.DidNotStart, null);
        }
    }
}
