using HomeBlaze.Abstractions.Devices.Energy;

namespace HomeBlaze.Energy.Loads.Chargers;

/// <summary>
/// Whether a car at a charger can be steered.
/// </summary>
/// <param name="IsReady">Whether it can be steered, or null when the charger does not report enough to tell.</param>
/// <param name="Reason">Why it cannot, or what keeps the car from charging, as a sentence for the user. Null only for a ready charger.</param>
internal sealed record ChargerReadiness(bool? IsReady, string? Reason)
{
    /// <summary>
    /// The readiness of a charger without the interfaces that control needs.
    /// </summary>
    public static ChargerReadiness NotSteerable { get; } =
        new(false, "The wallbox does not support control: it must report its state with the time and its maximum current, pause and resume, and accept a maximum current.");

    /// <summary>
    /// The readiness of a charger that is not in the graph.
    /// </summary>
    public static ChargerReadiness Missing { get; } = new(false, "The wallbox was not found.");

    /// <summary>
    /// The readiness of a charger whose serial number cannot be read, so that it can be another one.
    /// </summary>
    public static ChargerReadiness Unidentified { get; } =
        new(null, "HomeBlaze cannot read the serial number of the wallbox, so the energy manager leaves it alone. The log of HomeBlaze has the details.");

    /// <summary>
    /// Gets the readiness from what a charger reports.
    /// </summary>
    public static ChargerReadiness Get(ChargerReading reading) => reading.SerialNumberError is null ? GetIdentified(reading) : Unidentified;

    private static ChargerReadiness GetIdentified(ChargerReading reading) => reading switch
    {
        { IsConnected: false } or { IsPluggedIn: null } or { ControlStatus: null } => new(null, "The wallbox is offline or does not report its state."),
        { IsPluggedIn: false } => new(false, "No car is plugged in."),
        { ControlStatus: { } status } when GetObstacle(status) is { } obstacle => new(false, obstacle),
        { IsPaused: null } => new(null, "The wallbox does not report whether charging is paused."),
        { MaximumCurrent: null } => new(null, "The wallbox does not report its maximum current."),
        { IsWaitingForPower: true } => new(true, "The car waits because the installation has no power left for it."),
        _ => new(true, null)
    };

    private static string? GetObstacle(VehicleChargerControlStatus status) => status switch
    {
        VehicleChargerControlStatus.Available => null,
        VehicleChargerControlStatus.SelfControlled =>
            "The wallbox controls charging itself, for example with its own solar mode or a schedule. Turn that off to let the energy manager control it.",
        VehicleChargerControlStatus.Locked => "The wallbox is locked.",
        VehicleChargerControlStatus.Updating => "The wallbox installs an update.",
        _ => "The wallbox reports an error."
    };
}
