namespace HomeBlaze.Energy.Simulation.Recording.Sources;

/// <summary>
/// A recorded vehicle charger. A negative delay throws an <see cref="ArgumentOutOfRangeException"/>.
/// </summary>
/// <param name="Id">Unique identifier of the charger, the <see cref="ChargingSession.LoadId"/> of its sessions.</param>
/// <param name="ChargingPowerPath">Path of the recorded charging power in W in the history.</param>
/// <param name="IsPluggedInPath">Path of the recorded plug state in the history.</param>
/// <param name="ReportingDelay">The longest time after which a change at the charger is recorded.</param>
internal sealed record RecordedCharger(string Id, string ChargingPowerPath, string IsPluggedInPath, TimeSpan ReportingDelay)
{
    /// <summary>
    /// The longest time after which a change at the charger is recorded.
    /// </summary>
    public TimeSpan ReportingDelay { get; } = ReportingDelay >= TimeSpan.Zero
        ? ReportingDelay
        : throw new ArgumentOutOfRangeException(nameof(ReportingDelay), ReportingDelay, "The delay must not be negative.");

    /// <summary>
    /// Path of the recorded number of phases that the car charges on in the history, or null when they are not used.
    /// </summary>
    public string? PhasesPath { get; init; }

    /// <summary>
    /// Where the history has what the energy manager has done with the charger, or null when this is not used.
    /// </summary>
    public RecordedLoadControl? Control { get; init; }
}
