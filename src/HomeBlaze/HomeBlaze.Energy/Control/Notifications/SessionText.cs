using System.Globalization;
using HomeBlaze.Energy.Results;

namespace HomeBlaze.Energy.Control.Notifications;

/// <summary>
/// Describes a charging session that has ended.
/// </summary>
internal static class SessionText
{
    // The control notices the end a bit later than the recording, at most by two polls of a slow charger.
    private static readonly TimeSpan MaximumDifference = TimeSpan.FromMinutes(10);

    // The results follow the present with the reporting delay. Without history they never come.
    private static readonly TimeSpan MaximumWait = TimeSpan.FromMinutes(20);

    /// <summary>
    /// Creates the message, or null as long as the results do not contain the session yet.
    /// </summary>
    /// <param name="name">The name of the charger.</param>
    /// <param name="incident">The end of the session.</param>
    /// <param name="manager">The manager with the results.</param>
    public static string? Create(string name, Incident incident, EnergyManager manager)
    {
        var endedAt = incident.Time;
        var session = manager.Comparison?.Sessions.LastOrDefault(session =>
            session.LoadId == incident.LoadName && session.UnpluggedAt is { } unpluggedAt && (unpluggedAt - endedAt).Duration() <= MaximumDifference);
        var text = $"The car at {name} was unplugged at {LocalTime.Format(endedAt, manager.TimeProvider)}.";
        if (session is { IsIncomplete: false })
        {
            return $"{text} {DescribeEnergy(session.Real)}";
        }

        return session is not null || manager.TimeProvider.GetUtcNow() - endedAt >= MaximumWait ? text : null;
    }

    private static string DescribeEnergy(SessionCharging charging)
    {
        var energy = charging.Energy.Total;
        return energy >= 100m
            ? string.Create(
                CultureInfo.CurrentCulture,
                $"It has charged {energy / 1000m:0.0} kWh, {charging.Energy.FromPv / energy * 100m:0} % of it directly from the sun.")
            : "It has not charged.";
    }
}
