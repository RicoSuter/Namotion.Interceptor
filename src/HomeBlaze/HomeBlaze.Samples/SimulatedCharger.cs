using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Abstractions.Networking;
using HomeBlaze.Abstractions.Sensors;
using HomeBlaze.Samples.Charging;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Samples;

/// <summary>
/// A charger of a <see cref="SimulatedHouse"/> with a car that arrives and leaves every day. It charges with its maximum current, or with its share of
/// the cable when several chargers have a common one, until the car is full. It can be taken offline to try out failures.
/// </summary>
[DisplayName("Simulated charger")]
[SubjectIcon("EvStation")]
[ExcludeFromCreation]
[InterceptorSubject]
public partial class SimulatedCharger :
    IVehicleCharger,
    IVehicleChargerCurrentLimitState,
    IVehicleChargerCurrentLimitController,
    IConnectionState,
    IPowerSensor,
    IConfigurable,
    ITitleProvider,
    IIconProvider
{
    /// <summary>The lowest current per phase in A, as that of most real chargers.</summary>
    internal const int MinimumCurrent = 6;

    private const decimal WattHoursPerKilowattHour = 1000m;
    private const string DefaultCarName = "Car";

    // Not intercepted: an intercepted property holding the house would attach it as a child of its own child.
    private volatile ChargerConnection? _connection;

    /// <summary>
    /// Creates a charger with 11 kW for a car that is at home at night.
    /// </summary>
    public SimulatedCharger()
    {
        Name = string.Empty;
        Phases = 3;
        InstallationCurrent = 16;
        CarCapacity = 60m;
        DailyEnergy = 12m;
        ArrivalTime = new TimeOnly(18, 0);
        DepartureTime = new TimeOnly(7, 0);
        CarName = string.Empty;
        CarReportInterval = TimeSpan.FromMinutes(1);
        Car = new SimulatedCar { Title = DefaultCarName };
    }

    /// <summary>
    /// The name of the charger.
    /// </summary>
    [Configuration]
    public partial string Name { get; set; }

    /// <summary>
    /// The number of phases, 1 or 3.
    /// </summary>
    [Configuration]
    public partial int Phases { get; set; }

    /// <summary>
    /// The most the installation allows per phase in A, from 6 to 32.
    /// </summary>
    [Configuration]
    public partial int InstallationCurrent { get; set; }

    /// <summary>
    /// The energy in kWh that fits into the car.
    /// </summary>
    [Configuration]
    public partial decimal CarCapacity { get; set; }

    /// <summary>
    /// The energy in kWh that the car wants when it arrives, at most its capacity.
    /// </summary>
    [Configuration]
    public partial decimal DailyEnergy { get; set; }

    /// <summary>
    /// The local time at which the car arrives and is plugged in.
    /// </summary>
    [Configuration]
    public partial TimeOnly ArrivalTime { get; set; }

    /// <summary>
    /// The local time at which the car leaves, on the next day when it is before the arrival.
    /// </summary>
    [Configuration]
    public partial TimeOnly DepartureTime { get; set; }

    /// <summary>
    /// Once in this many days the car already leaves 4 hours after its arrival, or 0 for never.
    /// </summary>
    [Configuration]
    public partial int DaysBetweenEarlyDepartures { get; set; }

    /// <summary>
    /// The name of the car.
    /// </summary>
    [Configuration]
    public partial string CarName { get; set; }

    /// <summary>
    /// How often the car reports its charge level, from 1 minute to 1 day. Counted from midnight on, so a car with 8 hours reports at 00:00, 08:00 and 16:00.
    /// </summary>
    [Configuration]
    public partial TimeSpan CarReportInterval { get; set; }

    /// <summary>
    /// The car that arrives every day, as its app shows it.
    /// </summary>
    [State(Position = 105)]
    public partial SimulatedCar Car { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => string.IsNullOrWhiteSpace(Name) ? null : Name;

    /// <inheritdoc />
    public string? IconName => "EvStation";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => this switch
    {
        { IsOffline: true } => "Error",
        { IsCharging: true } => "Success",
        _ => null
    };

    /// <inheritdoc />
    public partial bool? IsPluggedIn { get; internal set; }

    /// <inheritdoc />
    public partial bool? IsCharging { get; internal set; }

    /// <inheritdoc />
    /// <remarks>A pause ends when the car is unplugged.</remarks>
    public partial bool? IsPaused { get; internal set; }

    /// <inheritdoc />
    public partial VehicleChargerControlStatus? ControlStatus { get; internal set; }

    /// <inheritdoc />
    public partial bool? IsWaitingForPower { get; internal set; }

    /// <summary>
    /// Whether the charger is offline, so that its values stay the last known ones and its commands fail.
    /// </summary>
    [State("Offline", IsDiscrete = true, Position = 104)]
    public partial bool IsOffline { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public bool IsConnected => !IsOffline;

    /// <inheritdoc />
    public partial decimal? ChargeLevel { get; internal set; }

    /// <inheritdoc />
    public partial decimal? ChargingPower { get; internal set; }

    /// <inheritdoc />
    public partial decimal? MaximumChargingPower { get; internal set; }

    /// <inheritdoc />
    public partial int? ChargingPhases { get; internal set; }

    /// <inheritdoc />
    public partial decimal? ChargingCurrentLimit { get; internal set; }

    /// <inheritdoc />
    public partial decimal? MaximumChargingCurrentLimit { get; internal set; }

    /// <inheritdoc />
    [Derived]
    [State(IsHistorized = false)]
    public decimal? MinimumChargingCurrentLimit => MinimumCurrent;

    /// <inheritdoc />
    [State(Position = 912, IsHistorized = false)]
    public partial DateTimeOffset? LastUpdated { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public decimal? Power => ChargingPower;

    /// <inheritdoc />
    public partial decimal? TotalConsumedEnergy { get; internal set; }

    [Derived]
    [PropertyAttribute(nameof(PlugIn), KnownAttributes.IsEnabled)]
    public bool PlugIn_IsEnabled => IsConnected && IsPluggedIn == false;

    [Derived]
    [PropertyAttribute(nameof(Unplug), KnownAttributes.IsEnabled)]
    public bool Unplug_IsEnabled => IsConnected && IsPluggedIn == true;

    [Derived]
    [PropertyAttribute("PauseCharging", KnownAttributes.IsEnabled)]
    public bool PauseCharging_IsEnabled => IsConnected && IsPluggedIn == true && IsPaused == false;

    [Derived]
    [PropertyAttribute("ResumeCharging", KnownAttributes.IsEnabled)]
    public bool ResumeCharging_IsEnabled => IsConnected && IsPaused == true;

    [Derived]
    [PropertyAttribute(nameof(TakeOffline), KnownAttributes.IsEnabled)]
    public bool TakeOffline_IsEnabled => !IsOffline;

    [Derived]
    [PropertyAttribute(nameof(BringOnline), KnownAttributes.IsEnabled)]
    public bool BringOnline_IsEnabled => IsOffline;

    /// <summary>
    /// Plugs in a car now. It stays until <see cref="Unplug"/> or the next <see cref="DepartureTime"/>, and the car that arrives every day does not
    /// replace it.
    /// </summary>
    /// <param name="wantedEnergy">The energy in kWh that the car wants, above 0 and at most its capacity.</param>
    /// <exception cref="ArgumentOutOfRangeException">The energy does not fit into the car.</exception>
    /// <exception cref="InvalidOperationException">A car is already plugged in, or the house is not running.</exception>
    [Operation(Title = "Plug In Car", Description = "Plugs in a car that wants this energy in kWh", Icon = "ElectricalServices", Position = 1)]
    [Category("Car")]
    public void PlugIn(decimal wantedEnergy) => Change((charger, state, time) =>
    {
        ThrowIfPluggedIn(state, isExpected: false);
        if (wantedEnergy <= 0m || wantedEnergy * WattHoursPerKilowattHour > charger.CarCapacity)
        {
            throw new ArgumentOutOfRangeException(nameof(wantedEnergy), wantedEnergy, "The energy must be above 0 and fit into the car.");
        }

        return state.PlugIn(time, wantedEnergy * WattHoursPerKilowattHour, charger.MaximumPower);
    });

    /// <summary>
    /// Unplugs the car now. The next one comes at the <see cref="ArrivalTime"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">No car is plugged in, or the house is not running.</exception>
    [Operation(Title = "Unplug Car", Icon = "PowerOff", Position = 2)]
    [Category("Car")]
    public void Unplug() => Change((_, state, _) =>
    {
        ThrowIfPluggedIn(state, isExpected: true);
        return state.Unplug();
    });

    /// <summary>
    /// Takes the charger offline. Its values stay the last known ones and its commands fail until <see cref="BringOnline"/>, its car goes on charging.
    /// </summary>
    /// <exception cref="InvalidOperationException">The house is not running.</exception>
    [Operation(
        Title = "Take Offline", Description = "The values stay the last known ones and commands fail until the charger is back online", Icon = "CloudOff", Position = 6)]
    public void TakeOffline() => Change((_, state, _) => state with { IsOffline = true });

    /// <summary>
    /// Brings the charger back online.
    /// </summary>
    /// <exception cref="InvalidOperationException">The house is not running.</exception>
    [Operation(Title = "Bring Online", Icon = "CloudDone", Position = 7)]
    public void BringOnline() => Change((_, state, _) => state with { IsOffline = false });

    /// <inheritdoc />
    [Operation(Title = "Pause Charging", Icon = "Pause", Position = 3)]
    public Task PauseChargingAsync(CancellationToken cancellationToken) => SetPausedAsync(true, cancellationToken);

    /// <inheritdoc />
    [Operation(Title = "Resume Charging", Icon = "PlayArrow", Position = 4)]
    public Task ResumeChargingAsync(CancellationToken cancellationToken) => SetPausedAsync(false, cancellationToken);

    /// <inheritdoc />
    [Operation(Title = "Set Charging Current Limit", Icon = "Speed", Position = 5)]
    public Task SetChargingCurrentLimitAsync(decimal amperes, CancellationToken cancellationToken) => ChangeAsync(
        (charger, state, _) => amperes >= MinimumCurrent && amperes <= charger.InstallationCurrent && amperes == decimal.Truncate(amperes)
            ? state with { MaximumCurrent = (int)amperes }
            : throw new ArgumentOutOfRangeException(
                nameof(amperes), amperes,
                $"The current must be whole amperes from {MinimumCurrent} to {charger.InstallationCurrent} A."),
        cancellationToken);

    /// <inheritdoc />
    /// <remarks>The house applies the configuration with its next update.</remarks>
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Connects the charger to the house that simulates it.
    /// </summary>
    internal void Connect(ChargerConnection connection) => _connection = connection;

    /// <summary>
    /// Shows the state of the charger.
    /// </summary>
    /// <param name="options">The options of the charger.</param>
    /// <param name="state">The state.</param>
    /// <param name="power">The power in W that the car draws.</param>
    /// <param name="now">The real current time, not the one of the house.</param>
    internal void Apply(ChargerOptions options, ChargerState state, decimal power, DateTimeOffset now)
    {
        IsOffline = state.IsOffline;
        if (state.IsOffline)
        {
            // A real charger that cannot be asked keeps its last values as well.
            return;
        }

        IsPluggedIn = state.IsPluggedIn;
        IsPaused = state.IsPaused;
        ControlStatus = VehicleChargerControlStatus.Available;
        IsWaitingForPower = state.WantsToCharge && power == 0m;
        IsCharging = power > 0m;
        ChargeLevel = state.GetChargeLevel(options) is { } level ? decimal.Round(level, 3) : null;
        ChargingPower = power;
        ChargingPhases = state.IsPluggedIn ? options.Phases : null;
        MaximumChargingPower = options.MaximumPower;
        ChargingCurrentLimit = Math.Min(state.MaximumCurrent, options.InstallationCurrent);
        MaximumChargingCurrentLimit = options.InstallationCurrent;
        TotalConsumedEnergy = decimal.Round(state.ChargedEnergy);
        LastUpdated = now;
    }

    partial void OnCarNameChanged(string newValue) => Car?.Title = string.IsNullOrWhiteSpace(newValue) ? DefaultCarName : newValue;

    private Task SetPausedAsync(bool isPaused, CancellationToken cancellationToken) => ChangeAsync(
        (_, state, _) =>
        {
            ThrowIfPluggedIn(state, isExpected: true);
            return state with { IsPaused = isPaused };
        },
        cancellationToken);

    // A command of the charger, which needs a connection to it. A car can be plugged in and unplugged without one.
    private Task ChangeAsync(ChargerChange change, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        try
        {
            Change((options, state, time) => state.IsOffline
                ? throw new InvalidOperationException("The charger is offline.")
                : change(options, state, time));
            return Task.CompletedTask;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            return Task.FromException(exception);
        }
    }

    private void Change(ChargerChange change) =>
        (_connection ?? throw new InvalidOperationException("The charger belongs to no simulated house.")).Change(change);

    private static void ThrowIfPluggedIn(ChargerState state, bool isExpected)
    {
        if (state.IsPluggedIn != isExpected)
        {
            throw new InvalidOperationException(isExpected ? "No car is plugged in." : "A car is already plugged in.");
        }
    }
}
