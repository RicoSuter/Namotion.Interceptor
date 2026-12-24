using System.Collections.Immutable;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Site.Reading.Values;

namespace HomeBlaze.Energy.Loads.Chargers;

/// <summary>
/// The live side of a <see cref="ChargerLoad"/>: what its charger reports as a load, and how setpoints become commands.
/// </summary>
/// <param name="load">The load with the configuration.</param>
internal sealed class ChargerSteering(ChargerLoad load) : ISteeredLoad
{
    // Only an observation of the charger, what was changed at it is never kept here.
    private volatile KnownReadiness? _lastKnown;
    private readonly ChargerPowerModels _powerModels = new(load);

    /// <inheritdoc />
    public bool IsReady => GetStatus().IsReady;

    /// <inheritdoc />
    public string? StatusReason => GetStatus().Reason;

    /// <summary>
    /// The charge level that the charger itself knows, null for most.
    /// </summary>
    public decimal? FillLevel => load.FindCharger()?.ChargeLevel is >= 0m and <= 1m and var level ? level : null;

    /// <summary>
    /// Whether the charger reports now what is needed to steer it. Unlike <see cref="IsReady"/>, it is false at once when it is offline.
    /// </summary>
    public bool IsAnswering => GetReadiness(load.FindCharger()).IsReady is not null;

    /// <inheritdoc />
    public LoadControlStatus GetControlStatus(LoadChanges changes)
    {
        if (load.FindCharger() is not { } charger)
        {
            return new LoadControlStatus(PowerModel: null, IsSwitchedOffByOthers: false, IsLimitChangedByOthers: false, IsSwitchedOff: false);
        }

        // The serial number first, because the values are gone before another one shows.
        var serialNumber = ChargerReading.GetSerialNumber(charger);
        var reading = ChargerReading.Read(charger);
        var steered = Observe(changes, serialNumber, reading, out var observed);
        return new LoadControlStatus(
            _powerModels.Create(charger, steered?.OwnerCurrent ?? reading.MaximumCurrent),
            IsSwitchedOffByOthers: reading.IsPaused == true && steered?.Pause is null,
            IsLimitChangedByOthers: steered?.OwnerCurrentChangedAt is not null,
            IsSwitchedOff: steered?.IsPausedByManager(reading) == true)
        {
            ObservedChanges = observed,
            SerialNumberError = reading.SerialNumberError
        };
    }

    /// <summary>
    /// Gets what the car can draw while the charger is not steered, which is the limit of its owner and not <see cref="ChargerLoad.MaximumCurrent"/>. Null
    /// when it is not known.
    /// </summary>
    /// <param name="changes">The last saved changes of the charger, or <see cref="LoadChanges.None"/>.</param>
    public LoadPowerModel? GetOwnPowerModel(LoadChanges changes)
    {
        if (load.FindCharger() is not { } charger)
        {
            return null;
        }

        var serialNumber = ChargerReading.GetSerialNumber(charger);
        var reading = ChargerReading.Read(charger);
        var limits = load.UpdateLimits(charger);
        var ownCurrent = Observe(changes, serialNumber, reading, out _)?.OwnerCurrent ?? reading.MaximumCurrent ?? limits.MaximumCurrent;
        return ownCurrent is { } current ? _powerModels.Create(charger, limits, current) : null;
    }

    /// <inheritdoc />
    public async Task<bool> ApplyAsync(
        LoadSetpoint setpoint, LoadChanges changes, Func<LoadChanges, CancellationToken, Task> saveChangesAsync, CancellationToken cancellationToken)
    {
        if (setpoint.Kind == LoadSetpointKind.Normal && changes == LoadChanges.None)
        {
            return false;
        }

        var charger = load.FindCharger() ?? throw new InvalidOperationException(ChargerReadiness.Missing.Reason);
        if (!ChargerCommands.IsSteerable(charger))
        {
            throw new InvalidOperationException(ChargerReadiness.NotSteerable.Reason);
        }

        var limits = new ChargerCommandLimits(
            (int?)load.UpdateLimits(charger).MaximumCurrent, load.MaximumCurrent is not null, load.Mode == FlexibleLoadMode.Normal, load.ReportingDelay, load.TimeProvider);
        var commands = new ChargerCommands(charger, limits, changes, saveChangesAsync);
        await (setpoint.Kind switch
        {
            LoadSetpointKind.Normal => commands.RestoreAsync(cancellationToken),
            LoadSetpointKind.Off => commands.SwitchOffAsync(cancellationToken),
            LoadSetpointKind.Power => commands.ChargeAsync(_powerModels.GetCurrent(charger, setpoint.Power), cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(setpoint), setpoint.Kind, "Unknown setpoint.")
        }).ConfigureAwait(false);
        return commands.HasSent;
    }

    /// <summary>
    /// Takes what was observed from the instance that this one replaces.
    /// </summary>
    public void CopyStateFrom(ChargerSteering other)
    {
        _lastKnown = other._lastKnown;
        _powerModels.CopyStateFrom(other._powerModels);
    }

    // Damaged changes and those of another charger stay as they are until the next command, which tells the user about it.
    private ChargerChanges? Observe(LoadChanges changes, string? serialNumber, ChargerReading reading, out LoadChanges? observed)
    {
        var now = load.TimeProvider.GetUtcNow();
        var steered = ChargerChanges.Read(changes, serialNumber, now, out var problem);
        observed = null;
        if (steered?.BelongTo(serialNumber) != true)
        {
            return steered;
        }

        steered = steered.Observe(reading, load.ReportingDelay, now);
        observed = problem is null ? ChargerChanges.Write(steered) : null;
        return steered;
    }

    private (bool IsReady, string? Reason) GetStatus()
    {
        var charger = load.FindCharger();
        var readiness = GetReadiness(charger);

        // Not the wall clock, so that setting it does not matter.
        var timeProvider = load.TimeProvider;
        if (readiness.IsReady is { } isReady)
        {
            _lastKnown = new KnownReadiness(charger, isReady, timeProvider.GetTimestamp());
            return (isReady, readiness.Reason);
        }

        var timeout = LiveValue.GetLoadTimeout(load.ReportingDelay);
        return (_lastKnown is { IsReady: true } last && last.Charger == charger && timeProvider.GetElapsedTime(last.Timestamp) < timeout, readiness.Reason);
    }

    private static ChargerReadiness GetReadiness(IVehicleChargerState? charger) => charger switch
    {
        null => ChargerReadiness.Missing,
        _ when !ChargerCommands.IsSteerable(charger) => ChargerReadiness.NotSteerable,
        _ => ChargerReadiness.Get(ChargerReading.Read(charger))
    };

    // With the charger, because the load can get the path of another one.
    private sealed record KnownReadiness(IVehicleChargerState? Charger, bool IsReady, long Timestamp);
}
