using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Abstractions.Networking;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>
/// A charger of 16 A with a charging car behind a cloud that can be slow and unreliable. It is asked for its state with <see cref="Poll"/> and after each
/// accepted command.
/// </summary>
[InterceptorSubject]
public partial class SteerableCharger :
    IVehicleCharger, IVehicleChargerCurrentLimitState, IVehicleChargerCurrentLimitController, IConnectionState, IDeviceInfo
{
    private readonly TimeProvider _timeProvider;
    private readonly Queue<Action> _delayed = new();
    private readonly Dictionary<string, (List<(DateTimeOffset Time, ChargerSituation Situation)> Situations, ChargerSituation Shown)> _chargers = [];
    private List<(DateTimeOffset Time, ChargerSituation Situation)> _situations = [];
    private ChargerSituation _shown = new();

    public SteerableCharger(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
        ChargingPhases = 3;
        (MinimumChargingCurrentLimit, MaximumChargingCurrentLimit) = (6m, 16m);
        Situation = new ChargerSituation();
        Poll();
    }

    public partial bool IsConnected { get; set; }

    public partial DateTimeOffset? LastUpdated { get; set; }

    public partial bool? IsPluggedIn { get; set; }

    public partial bool? IsCharging { get; set; }

    public partial bool? IsPaused { get; set; }

    public partial VehicleChargerControlStatus? ControlStatus { get; set; }

    public partial bool? IsWaitingForPower { get; set; }

    public partial decimal? ChargingPower { get; set; }

    public partial decimal? MaximumChargingPower { get; set; }

    public partial decimal? ChargeLevel { get; set; }

    public partial int? ChargingPhases { get; set; }

    public partial decimal? ChargingCurrentLimit { get; set; }

    public partial decimal? MaximumChargingCurrentLimit { get; set; }

    public partial decimal? MinimumChargingCurrentLimit { get; set; }

    bool? IChargingState.IsPluggedIn => Read(nameof(IsPluggedIn), IsPluggedIn);

    decimal? IVehicleChargerState.ChargeLevel => Read(nameof(ChargeLevel), ChargeLevel);

    decimal? IVehicleChargerCurrentLimitState.ChargingCurrentLimit => Read(nameof(ChargingCurrentLimit), ChargingCurrentLimit);

    string? IDeviceInfo.SerialNumber
    {
        get
        {
            Identifying?.Invoke();
            return Read(nameof(SerialNumber), SerialNumber);
        }
    }

    public partial string? SerialNumber { get; set; }

    public string? Manufacturer => null;

    public string? Model => null;

    public string? ProductCode => null;

    public string? HardwareRevision => null;

    /// <summary>The real state, which the charger shows when it is asked.</summary>
    internal ChargerSituation Situation
    {
        get => _situations[^1].Situation;
        set => _situations.Add((_timeProvider.GetUtcNow(), value));
    }

    /// <summary>When the state that the charger shows was the real one.</summary>
    internal DateTimeOffset ShownTime { get; private set; }

    /// <summary>How old the states are that the cloud knows.</summary>
    internal TimeSpan Lag { get; set; }

    /// <summary>The property whose library throws when it is read, or null.</summary>
    internal string? FailingProperty { get; set; }

    /// <summary>What it throws then.</summary>
    internal Exception FailingError { get; set; } = new InvalidOperationException("Broken.");

    /// <summary>Whether the power is unknown although the charger answers.</summary>
    internal bool ReportsNoPower { get; set; }

    /// <summary>Whether the cloud can be reached.</summary>
    internal bool IsReachable { get; set; } = true;

    /// <summary>Whether the library shows 0 W instead of the last power while the cloud cannot be reached.</summary>
    internal bool ShowsZeroWhenUnreachable { get; set; }

    /// <summary>Whether a car that is not paused refuses to be resumed.</summary>
    internal bool RefusesNeedlessResume { get; set; }

    /// <summary>Decides what happens to a command.</summary>
    internal Func<string, CommandResult> Respond { get; set; } = _ => CommandResult.Accepted;

    /// <summary>How long the cloud needs for a command.</summary>
    internal Func<Task> Answer { get; set; } = () => Task.CompletedTask;

    /// <summary>Called before a library reads the serial number, which every call does before it saves or sends something.</summary>
    internal Action? Identifying { get; set; }

    /// <summary>Called with each command after it was sent.</summary>
    internal Action<string>? Sent { get; set; }

    /// <summary>The commands that were sent, such as <c>Pause</c>, <c>Resume</c> or <c>10 A</c>.</summary>
    internal List<string> Commands { get; } = [];

    public Task PauseChargingAsync(CancellationToken cancellationToken) =>
        ExecuteAsync("Pause", Situation.IsPluggedIn, situation => situation with { IsPaused = situation.IsPluggedIn });

    public Task ResumeChargingAsync(CancellationToken cancellationToken) =>
        ExecuteAsync("Resume", Situation.IsPluggedIn && (Situation.IsPaused || !RefusesNeedlessResume), situation => situation with { IsPaused = false });

    public Task SetChargingCurrentLimitAsync(decimal amperes, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(amperes, MinimumChargingCurrentLimit ?? 6m);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(amperes, MaximumChargingCurrentLimit ?? 32m);
        return ExecuteAsync($"{amperes} A", isPossible: true, situation => situation with { Current = (int)amperes });
    }

    /// <summary>
    /// Changes the serial number, so that another charger answers, which is the same one again for the same number. Nothing is known until the next
    /// <see cref="Poll"/>.
    /// </summary>
    internal void Replace(string serialNumber)
    {
        _chargers[SerialNumber ?? string.Empty] = (_situations, _shown);
        Forget();
        SerialNumber = serialNumber;
        (_situations, _shown) = _chargers.TryGetValue(serialNumber, out var known)
            ? known
            : ([(_timeProvider.GetUtcNow(), new ChargerSituation())], new ChargerSituation());
    }

    /// <summary>Forgets all values until the next <see cref="Poll"/>, as after a start of the host.</summary>
    internal void Forget() =>
        (LastUpdated, IsConnected, IsPluggedIn, IsPaused, IsCharging, ControlStatus, IsWaitingForPower, ChargingCurrentLimit, ChargingPower) =
            (null, false, null, null, null, null, null, null, null);

    /// <summary>Lets the delayed commands take effect.</summary>
    internal void RunDelayed()
    {
        while (_delayed.TryDequeue(out var command))
        {
            command();
        }
    }

    /// <summary>Asks the cloud for the state, or for the one that it has shown before once more.</summary>
    internal void Poll(bool showsLastOneAgain = false)
    {
        using var context = SubjectChangeContext.WithChangedTimestamp(_timeProvider.GetUtcNow());
        if (!IsReachable)
        {
            IsConnected = false;
            ChargingPower = ShowsZeroWhenUnreachable ? 0m : ChargingPower;
            return;
        }

        var now = _timeProvider.GetUtcNow();
        if (!showsLastOneAgain)
        {
            ShownTime = now - Lag;
            _shown = _situations.LastOrDefault(entry => entry.Time <= ShownTime, _situations[0]).Situation;
        }

        var isKnown = !_shown.IsOffline && _shown.Status is not (null or VehicleChargerControlStatus.Locked);
        IsConnected = !_shown.IsOffline;
        IsPluggedIn = _shown.IsOffline ? null : _shown.IsPluggedIn;
        IsPaused = isKnown ? _shown.IsPaused : null;
        IsCharging = isKnown && _shown is { IsPluggedIn: true, IsPaused: false, WantsPower: true };
        ControlStatus = _shown.IsOffline ? null : _shown.Status;
        IsWaitingForPower = _shown.IsOffline ? null : _shown.IsWaitingForPower;
        ChargingCurrentLimit = _shown.Current;
        ChargingPower = _shown.IsOffline || ReportsNoPower ? null : _shown.Power;
        LastUpdated = now;
    }

    private T Read<T>(string name, T value) => name == FailingProperty ? throw FailingError : value;

    // A later command never overtakes an earlier one.
    private async Task ExecuteAsync(string name, bool isPossible, Func<ChargerSituation, ChargerSituation> change)
    {
        var situations = _situations;
        var command = () => situations.Add((_timeProvider.GetUtcNow(), change(situations[^1].Situation)));
        await Answer();
        Commands.Add(name);
        var isAnswering = IsReachable && situations[^1].Situation is { IsOffline: false, Status: not VehicleChargerControlStatus.Locked };
        var result = isAnswering && isPossible ? Respond(name) : CommandResult.Failed;
        if (result == CommandResult.FailedButDelayed)
        {
            _delayed.Enqueue(command);
        }

        var isAccepted = result is CommandResult.Accepted or CommandResult.AcceptedButLost;
        if (isAccepted)
        {
            RunDelayed();
        }

        if (result == CommandResult.Accepted)
        {
            command();
        }

        Sent?.Invoke(name);
        if (isAccepted)
        {
            Poll();
        }

        if (!isAccepted)
        {
            throw new InvalidOperationException($"{name} failed.");
        }
    }
}
