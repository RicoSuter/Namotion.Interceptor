using System.Collections.Frozen;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Configuration.Notifications;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Chargers;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Control.Notifications;

/// <summary>
/// When an incident is worth a message, and when it is solved.
/// </summary>
internal static class IncidentRules
{
    private static readonly FrozenDictionary<ControlEventKind, IncidentKind> Kinds = new Dictionary<ControlEventKind, IncidentKind>
    {
        [ControlEventKind.ControlFailed] = IncidentKind.ControlFailed,
        [ControlEventKind.DataMissing] = IncidentKind.DataMissing,
        [ControlEventKind.DidNotStart] = IncidentKind.DidNotStart,
        [ControlEventKind.SwitchedOffByOthers] = IncidentKind.Paused,
        [ControlEventKind.CommandsRefused] = IncidentKind.Refused,
        [ControlEventKind.SavingFailed] = IncidentKind.SavingFailed,
        [ControlEventKind.LimitChangedByOthers] = IncidentKind.LimitChanged,
        [ControlEventKind.PluggedIn] = IncidentKind.PluggedIn,
        [ControlEventKind.Unplugged] = IncidentKind.Unplugged
    }.ToFrozenDictionary();

    // A router that starts again or a device that is updated needs some minutes.
    private static readonly TimeSpan UsualTime = TimeSpan.FromMinutes(10);

    // Clouds are often gone for some minutes.
    private static readonly TimeSpan UsualOutage = TimeSpan.FromMinutes(30);

    // A failed save is tried again after 10 minutes.
    private static readonly TimeSpan SavingTime = TimeSpan.FromMinutes(15);

    // The reason of the first decision can still change until the charge level of the car is known.
    private static readonly TimeSpan FirstDecisionTime = TimeSpan.FromMinutes(2);

    // After "The missing values are back", the owner believes that all is well.
    private static readonly TimeSpan LongTime = TimeSpan.FromHours(3);

    /// <summary>
    /// Finds the incident that an event begins, or null when it begins none.
    /// </summary>
    public static IncidentKind? FindKind(ControlEventKind kind) => Kinds.TryGetValue(kind, out var incidentKind) ? incidentKind : null;

    /// <summary>
    /// Gets the topic that an incident belongs to.
    /// </summary>
    public static NotificationTopics GetTopic(IncidentKind kind) => kind switch
    {
        IncidentKind.LimitChanged or IncidentKind.NoRoom => NotificationTopics.Throttling,

        // Usually it was the owner.
        IncidentKind.PluggedIn or IncidentKind.Unplugged or IncidentKind.Paused => NotificationTopics.Sessions,
        _ => NotificationTopics.Problems
    };

    /// <summary>
    /// Gets how long an incident has to last before the owner gets a message, because many end by themselves until then.
    /// </summary>
    public static TimeSpan GetDelay(IncidentKind kind) => kind switch
    {
        IncidentKind.ControlFailed or IncidentKind.DataMissing or IncidentKind.NoRoom => UsualTime,
        IncidentKind.Unreachable => UsualOutage,
        IncidentKind.SavingFailed => SavingTime,
        IncidentKind.PluggedIn => FirstDecisionTime,
        _ => TimeSpan.Zero
    };

    /// <summary>
    /// Whether an incident has lasted for so long that the owner must know, although there was a message about the same in the last 24 hours.
    /// </summary>
    public static bool IsLongProblem(IncidentKind kind, TimeSpan duration) => GetTopic(kind) == NotificationTopics.Problems && duration >= LongTime;

    /// <summary>
    /// Whether an incident goes on now.
    /// </summary>
    /// <param name="kind">The incident.</param>
    /// <param name="manager">The manager.</param>
    /// <param name="load">The load, or null for the whole manager.</param>
    public static bool IsOngoing(IncidentKind kind, EnergyManager manager, FlexibleLoadAdapter? load) => kind switch
    {
        IncidentKind.ControlFailed => manager.Control == ControlState.Error,
        IncidentKind.DataMissing => manager.Control == ControlState.DataMissing,
        IncidentKind.Unreachable => ChargerConnection.IsReachable(load, manager.TimeProvider.GetUtcNow()) == false,
        IncidentKind.NoRoom or IncidentKind.SavingFailed => !IsSolved(kind, manager, load),
        _ => IsLoadAffected(kind, load?.Control)
    };

    /// <summary>
    /// Whether an incident is solved now. Not the opposite of <see cref="IsOngoing"/>, because the control can also wait for something else.
    /// </summary>
    /// <inheritdoc cref="IsOngoing" path="/param"/>
    public static bool IsSolved(IncidentKind kind, EnergyManager manager, FlexibleLoadAdapter? load) => kind switch
    {
        IncidentKind.ControlFailed or IncidentKind.DataMissing => manager.Control == ControlState.Active,
        IncidentKind.Unreachable => ChargerConnection.IsReachable(load, manager.TimeProvider.GetUtcNow()) == true,
        IncidentKind.NoRoom => load?.ControlReason is not LoadReasonKind.LimitedByCircuit,
        IncidentKind.Refused => load?.Control == LoadControlState.Steering,
        IncidentKind.SavingFailed => IsSaved(load),
        _ => false
    };

    // In mode Normal there is nothing to save.
    private static bool IsSaved(FlexibleLoadAdapter? load) => load is { Control: LoadControlState.Steering } or { Mode: FlexibleLoadMode.Normal };

    private static bool IsLoadAffected(IncidentKind kind, LoadControlState? control) => kind switch
    {
        IncidentKind.Paused => control == LoadControlState.LeftToOwner,
        IncidentKind.Refused => control == LoadControlState.Refused,
        _ => true
    };
}
