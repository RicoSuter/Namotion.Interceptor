using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;

namespace HomeBlaze.Energy.Control.Notifications;

/// <summary>
/// Describes incidents for the owner: what has happened, what the energy manager does now and what he can do.
/// </summary>
internal static class IncidentTexts
{
    /// <summary>
    /// Creates the message about an incident: the sentences of the page, with the name of the wallbox.
    /// </summary>
    /// <param name="incident">The incident.</param>
    /// <param name="manager">The manager.</param>
    /// <param name="load">The load of the incident, or null for the whole manager.</param>
    /// <returns>The message, or null when something for it is not known yet.</returns>
    public static string? Create(Incident incident, EnergyManager manager, FlexibleLoadAdapter? load)
    {
        var name = incident.LoadName is { } loadName ? FindName(manager, loadName) : string.Empty;
        if (DescribeLoad(incident.Kind, load) is { } text)
        {
            return $"{name}: {text}";
        }

        return incident.Kind switch
        {
            IncidentKind.ControlFailed => manager.ControlNotices.FirstOrDefault(notice => notice.Kind is ControlNoticeKind.Error or ControlNoticeKind.InvalidConfiguration)?.Text
                ?? ControlTexts.LastingError(manager),
            IncidentKind.DataMissing => ControlTexts.SurplusUnknown(manager, incident.Details, isLasting: true),
            _ => DescribeWithTime(name, incident, manager, load)
        };
    }

    /// <summary>
    /// Creates the message about the end of an incident that the owner knows about, or null when there is none.
    /// </summary>
    public static string? CreateSolution(Incident incident, EnergyManager manager) => incident.Kind switch
    {
        IncidentKind.ControlFailed => "The problem is solved. The energy manager controls your wallboxes again.",
        IncidentKind.DataMissing => "The missing values are back. The energy manager controls your wallboxes again.",
        IncidentKind.Unreachable => $"{FindName(manager, incident.LoadName!)} can be reached again.",
        IncidentKind.SavingFailed => $"The energy manager controls {FindName(manager, incident.LoadName!)} again.",
        IncidentKind.Refused => $"{FindName(manager, incident.LoadName!)} accepts the commands of the energy manager again.",
        _ => null
    };

    private static string? DescribeLoad(IncidentKind kind, FlexibleLoadAdapter? load) => kind switch
    {
        IncidentKind.Paused => ControlTexts.LeftToOwner(load),
        IncidentKind.LimitChanged => ControlTexts.LimitChanged(load, power: null),
        IncidentKind.Refused => ControlTexts.Refused,
        IncidentKind.SavingFailed => ControlTexts.SavingFailed,
        IncidentKind.DidNotStart => ControlTexts.DidNotStart,
        _ => null
    };

    // These need what no page shows: when it has begun, the plan for the car, and whether another car takes the room.
    private static string? DescribeWithTime(string name, Incident incident, EnergyManager manager, FlexibleLoadAdapter? load)
    {
        var time = LocalTime.Format(incident.Time, manager.TimeProvider);
        return incident.Kind switch
        {
            IncidentKind.Unreachable => $"{name} cannot be reached since {time}, and a car was plugged in there. {ControlTexts.Unreachable} Please check its power and its "
                + "internet connection, and start the charging at the wallbox or in its app if the car needs energy.",
            IncidentKind.PluggedIn => $"A car was plugged in at {name} at {time}. {ChargingPlanText.Create(load)}",
            IncidentKind.NoRoom => DescribeFullCircuit(name, HasOtherCar(incident, manager), load),
            _ => SessionText.Create(name, incident, manager)
        };
    }

    private static string FindName(EnergyManager manager, string loadName) => LoadNames.Get(manager).GetValueOrDefault(loadName, loadName);

    private static bool HasOtherCar(Incident incident, EnergyManager manager) =>
        manager.Loads.Any(load => load.Key != incident.LoadName && load.Value is { IsPluggedIn: true, Circuit: not (null or "") });

    private static string DescribeFullCircuit(string name, bool hasOtherCar, FlexibleLoadAdapter? load) =>
        $"The shared cable has no room for more, so the car at {name} {(load?.RequestedPower > 0m ? "charges slower than it could" : "waits")}. "
        + (hasOtherCar
            ? "It gets more as soon as another car needs less. You do not have to do anything."
            : "It cannot get more. If the cable can carry more, change its limit in the energy manager.");
}
