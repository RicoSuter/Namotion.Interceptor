using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Samples.Charging;

/// <summary>
/// The state of a simulated charger and of the car at its cable. Immutable, every change returns the new state.
/// </summary>
/// <param name="MaximumCurrent">The configured maximum current per phase in A.</param>
internal sealed record ChargerState(int MaximumCurrent)
{
    /// <summary>
    /// When the car was plugged in, null without a car.
    /// </summary>
    public DateTimeOffset? PluggedInAt { get; private init; }

    /// <summary>
    /// Whether charging is paused. A pause ends with the car that it was meant for.
    /// </summary>
    public bool IsPaused { get; init; }

    /// <summary>
    /// Whether nobody can reach the charger. Its car does not notice it.
    /// </summary>
    public bool IsOffline { get; init; }

    /// <summary>
    /// The car, which wants nothing when none is plugged in.
    /// </summary>
    public VehicleModel Car { get; init; }

    /// <summary>
    /// The last report of the car, null before the first one.
    /// </summary>
    public CarReport? LastReport { get; init; }

    /// <summary>
    /// The energy in Wh that all cars have got.
    /// </summary>
    public decimal ChargedEnergy { get; init; }

    /// <summary>
    /// Whether a car is plugged in.
    /// </summary>
    public bool IsPluggedIn => PluggedInAt is not null;

    /// <summary>
    /// Whether a car is plugged in that gets and wants energy.
    /// </summary>
    public bool WantsToCharge => IsPluggedIn && !IsPaused && Car.RemainingEnergy > 0m;

    /// <summary>
    /// The charge level of the car from 0 to 1, null without one.
    /// </summary>
    /// <param name="options">The properties of the car.</param>
    public decimal? GetChargeLevel(ChargerOptions options) => IsPluggedIn ? options.GetCarLevel(Car.RemainingEnergy) : null;

    /// <summary>
    /// Lets the car report its present state. On the way it already has the level that it comes home with.
    /// </summary>
    /// <param name="options">The properties of the car.</param>
    /// <param name="time">The time in the house.</param>
    public ChargerState Report(ChargerOptions options, DateTimeOffset time) =>
        this with { LastReport = new CarReport(time, GetChargeLevel(options) ?? options.GetCarLevel(options.DailyEnergy), IsPluggedIn, WantsToCharge) };

    /// <summary>
    /// Plugs in a car.
    /// </summary>
    /// <param name="time">The time.</param>
    /// <param name="wantedEnergy">The energy in Wh that the car wants until it is full.</param>
    /// <param name="maximumPower">The most the car takes in W.</param>
    public ChargerState PlugIn(DateTimeOffset time, decimal wantedEnergy, decimal maximumPower) =>
        this with { PluggedInAt = time, IsPaused = false, Car = new VehicleModel(wantedEnergy, maximumPower) };

    /// <summary>
    /// Unplugs the car.
    /// </summary>
    public ChargerState Unplug() => this with { PluggedInAt = null, IsPaused = false, Car = default };
}
