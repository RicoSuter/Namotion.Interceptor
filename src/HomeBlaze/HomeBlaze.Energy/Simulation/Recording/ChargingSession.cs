using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Simulation.Recording.Vehicles;

namespace HomeBlaze.Energy.Simulation.Recording;

/// <summary>
/// The time a car was plugged in at a charger. Unplugged for less than 3 min continues the session. All times are starts or ends of steps.
/// </summary>
/// <param name="LoadId">The <see cref="RecordedCharger.Id"/> of the charger.</param>
/// <param name="PluggedInAt">When the car was plugged in, or the start of the time range when it already was.</param>
/// <param name="UnpluggedAt">
/// When the car was unplugged. Null while the session can still change: the car is plugged in at the end of the time range, or was
/// unplugged less than 3 min or less than the reporting delay of the charger before it.
/// </param>
/// <param name="Energy">Energy in Wh that was charged in the covered steps, 0 when the car was only plugged in.</param>
/// <param name="MaximumPower">
/// Power in W that the car draws at most: the highest average of 15 min of covered steps with at least 500 W, or the average of all of
/// them when they are fewer. Steps next to one without charging do not count, because the car can have charged in only a part of them. When
/// there are no others, it is the highest of them. Without any step with at least 500 W it is taken from all covered steps.
/// </param>
/// <param name="ChargingStartedAt">Start of the first covered step with at least 500 W, null without one.</param>
/// <param name="ChargingEndedAt">
/// End of the last covered step with at least 500 W, null without one and while the car still charges at the end of the time range.
/// </param>
/// <param name="CoveredShare">
/// Share from 0 to 1 of the covered steps between the plug in and the unplug or the end of the time range. Below 1, energy can be missing
/// in <paramref name="Energy"/>.
/// </param>
internal sealed record ChargingSession(
    string LoadId,
    DateTimeOffset PluggedInAt,
    DateTimeOffset? UnpluggedAt,
    decimal Energy,
    decimal MaximumPower,
    DateTimeOffset? ChargingStartedAt,
    DateTimeOffset? ChargingEndedAt,
    decimal CoveredShare)
{
    /// <summary>
    /// The number of phases, 1 or 3, that the charger reported for most of the steps with at least 500 W, or null when it reported none.
    /// </summary>
    public int? Phases { get; init; }

    /// <summary>
    /// Whether the car can draw no more than <see cref="MaximumPower"/>. False when the energy manager asked for so little whenever the car drew the
    /// most, that the car may be able to draw more.
    /// </summary>
    public bool IsMaximumPowerKnown { get; init; } = true;

    /// <summary>
    /// What the car reported, or null when the charger has no car or it is not clear which one it was.
    /// </summary>
    public SessionReadings? Readings { get; init; }

    /// <summary>
    /// What the charger delivered over the time, or null when the charger has no car.
    /// </summary>
    public RecordedEnergy? RecordedEnergy { get; init; }
}
