namespace HomeBlaze.Energy.Loads.Chargers;

/// <summary>
/// How a charger can be steered.
/// </summary>
/// <param name="AvailableCurrent">The most current that the installation allows per phase in A, or null when unknown.</param>
/// <param name="CanExceedOwner">Whether the charger can get more current than its owner has set at it.</param>
/// <param name="KeepsPauseOfOwner">Whether a car that somebody else has paused stays paused, so that only its limit changes.</param>
/// <param name="ReportingDelay">How old the state in a reading of the charger can be.</param>
/// <param name="TimeProvider">The clock.</param>
internal sealed record ChargerCommandLimits(
    int? AvailableCurrent, bool CanExceedOwner, bool KeepsPauseOfOwner, TimeSpan ReportingDelay, TimeProvider TimeProvider);
