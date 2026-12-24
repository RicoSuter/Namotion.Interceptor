using HomeBlaze.Abstractions.Devices.Vehicles;
using HomeBlaze.Energy.Control.Ownership;
using HomeBlaze.Energy.Control.Saving;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Chargers;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Loads.Vehicles.Levels;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Site.Reading;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Energy.Control.Sessions;

/// <summary>
/// Follows one charger and the car at it: whether it is a new one, its plug, the energy it gets and its charge level.
/// </summary>
internal sealed class ChargerSession
{
    private static readonly TimeSpan SaveInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan WaitingSaveInterval = TimeSpan.FromMinutes(1);

    private readonly ControlStore _store;
    private readonly string? _kind;
    private readonly string? _serialNumber;
    private readonly KnownChargers _others;
    private readonly DateTimeOffset? _followedBefore;
    private readonly ILogger _logger;
    private readonly NewChargerWait _wait;
    private readonly PlugMonitor _plug;
    private readonly ChargedEnergy _energy;
    private string? _vehicleName;
    private VehicleLevelState _state;
    private DateTimeOffset _savedAt = DateTimeOffset.MinValue;
    private decimal _savedPower;
    private bool _hasVehicles;
    private DateTimeOffset? _knownSince;
    private bool _isReplacement;
    private bool _hasForgotten;
    private bool _wasNormal;

    /// <summary>
    /// Continues with what is saved about the charger.
    /// </summary>
    /// <param name="store">Where it is kept over a restart.</param>
    /// <param name="key">The key of the charger.</param>
    /// <param name="wasReplaced">Whether the charger was followed before since the start of the manager, so that another one can have been at its place.</param>
    /// <param name="others">The other known chargers. While one is missing, this one can be that one with a mistyped serial number.</param>
    /// <param name="logger">The logger of the manager.</param>
    public ChargerSession(ControlStore store, string key, bool wasReplaced, KnownChargers others, ILogger logger)
    {
        _logger = logger;
        _store = store;
        _others = others;
        (_kind, _serialNumber, DevicePath) = DeviceIdentity.ParseKey(key);
        var saved = store.FindCharger(key);
        saved ??= new SavedCharger { DevicePath = DevicePath };
        (_knownSince, _isReplacement, _followedBefore) = (saved.KnownSince, saved.IsReplacement, saved.FollowedAt);
        _wait = new NewChargerWait(saved.WaitingSince, saved.FollowedAt, wasReplaced);
        _plug = new PlugMonitor(saved.PluggedInAt, saved.UnpluggedAt);
        _energy = new ChargedEnergy(saved.Energy);
        _vehicleName = saved.VehicleName;
        _state = saved.State ?? new VehicleLevelState();
        PossiblePower = _savedPower = saved.PossiblePower;
    }

    /// <summary>
    /// The canonical path of the charger.
    /// </summary>
    public string DevicePath { get; set; }

    /// <summary>
    /// The charge level of the car from 0 to 1, or null when it is not known.
    /// </summary>
    public decimal? Level { get; private set; }

    /// <summary>
    /// Whether the car needs full power now, because it is below its minimum level.
    /// </summary>
    public bool RequestsFastPower { get; private set; }

    /// <summary>
    /// The most in W that the car could draw when it was last known.
    /// </summary>
    public decimal PossiblePower { get; private set; }

    /// <summary>
    /// Whether a car was unplugged since the last call of <see cref="Follow"/>.
    /// </summary>
    public bool WasUnplugged { get; private set; }

    /// <summary>
    /// Whether the unplugged car was charged in mode Normal. A mode that the owner has chosen after the first reading without it is for the next car.
    /// </summary>
    public bool WasUnpluggedInModeNormal => WasUnplugged && _wasNormal;

    /// <summary>
    /// Whether a car was plugged in since the last call of <see cref="Follow"/>.
    /// </summary>
    public bool WasPluggedIn { get; private set; }

    /// <summary>
    /// Until when the charger is left alone, because its serial number was not known before, or null.
    /// </summary>
    public DateTimeOffset? WaitingUntil => _wait.Until;

    /// <summary>
    /// Takes what the charger and its car report now.
    /// </summary>
    public void Follow(DateTimeOffset now, ChargerLoad load, LoadMeasurement measurement)
    {
        var isNumberChanged = FollowNumber(now, load);
        var wasEmpty = _plug.PluggedInAt is null;
        var wasSeenUnplugged = _plug.IsSeenUnplugged;
        WasUnplugged = _plug.Follow(load.IsPluggedIn, measurement.ReadAt);
        _wasNormal = wasSeenUnplugged ? _wasNormal : load.Mode == FlexibleLoadMode.Normal;
        WasPluggedIn = wasEmpty && _plug.PluggedInAt is not null;
        _energy.Add(now, measurement.Power ?? 0m);
        _hasVehicles = load.Vehicles.Count > 0;
        FollowLevel(load);
        var hasEvent = isNumberChanged || WasUnplugged || WasPluggedIn;
        var interval = WaitingUntil is null ? SaveInterval : WaitingSaveInterval;
        if (hasEvent || now - _savedAt >= interval || now < _savedAt)
        {
            Save(now);
        }
    }

    /// <summary>
    /// Takes the most in W that the car can draw now. More than before is saved at once, because the charger can be out of reach after a crash.
    /// </summary>
    public void FollowPossiblePower(decimal power, DateTimeOffset now)
    {
        PossiblePower = power;
        if (power > _savedPower)
        {
            Save(now);
        }
    }

    // Only a charger with a number is known, and only after it has answered to it. Returns whether this must be saved.
    private bool FollowNumber(DateTimeOffset now, ChargerLoad load)
    {
        var hasAnswered = load.FindCharger() is { } charger && ChargerReading.Read(charger).HasAnswered;
        _wait.Follow(hasAnswered, now);
        if (!hasAnswered || _serialNumber is null)
        {
            return false;
        }

        ForgetReplacements();
        var isNew = _knownSince is null;
        _knownSince ??= now;
        return (isNew || _wait.Since is not null) && FollowWait(isNew, now);
    }

    private bool FollowWait(bool isNew, DateTimeOffset now)
    {
        if (!_others.FindMissing().Any())
        {
            _wait.End();
            _isReplacement = false;
            return true;
        }

        if (isNew)
        {
            _wait.Begin(now);
            _isReplacement = true;
        }

        return isNew;
    }

    // Once, when it is back. An error is only logged, because the others then just do not wait the next time.
    private void ForgetReplacements()
    {
        if (_hasForgotten || _followedBefore is not { } followedBefore)
        {
            return;
        }

        _hasForgotten = true;
        try
        {
            _others.ForgetReplacements(DevicePath, followedBefore);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "What is known about the chargers that were at the place of {Device} cannot be deleted.", DevicePath);
        }
    }

    // Which car it is and its level come from the same estimate as on the page, which prefers what is recorded.
    private void FollowLevel(ChargerLoad load)
    {
        if (WasUnplugged)
        {
            // The next one can be another car.
            (_vehicleName, _state) = (null, new VehicleLevelState());
        }

        var energy = new ChargedEnergy(_energy.Points);
        var followed = load.VehicleTracker.Follow(new FollowedSession
        {
            VehicleName = _vehicleName,
            State = _state,
            PluggedInAt = _plug.PluggedInAt,
            UnpluggedAt = _plug.UnpluggedAt,
            GetChargedEnergySince = energy.GetSince
        });
        (_vehicleName, _state) = (followed.VehicleName, followed.State);
        (Level, RequestsFastPower) = (load.VehicleStatus?.Level, load.VehicleTracker.RequestsFastPower);
    }

    /// <summary>
    /// Saves what is known, if the level of a car is used or the charger has a serial number. An error is only logged, because it is tried again.
    /// </summary>
    public void Save(DateTimeOffset now)
    {
        if (!_hasVehicles && _knownSince is null)
        {
            return;
        }

        (_savedAt, _savedPower) = (now, PossiblePower);
        try
        {
            _store.Save(new SavedCharger
            {
                DevicePath = DevicePath,
                DeviceKind = _kind,
                SerialNumber = _serialNumber,
                KnownSince = _knownSince,
                IsReplacement = _isReplacement,
                WaitingSince = _wait.Since,
                FollowedAt = _wait.FollowedAt,
                VehicleName = _vehicleName,
                State = _state,
                PluggedInAt = _plug.PluggedInAt,
                UnpluggedAt = _plug.UnpluggedAt,
                PossiblePower = PossiblePower,
                Energy = _energy.Points
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "What is known about the charger {Device} and its car cannot be saved.", DevicePath);
        }
    }
}
