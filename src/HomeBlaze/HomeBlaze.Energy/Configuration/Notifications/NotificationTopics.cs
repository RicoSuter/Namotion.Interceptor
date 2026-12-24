namespace HomeBlaze.Energy.Configuration.Notifications;

/// <summary>
/// What an energy manager sends messages about while it controls the loads.
/// </summary>
[Flags]
public enum NotificationTopics
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>Something that the owner should look at, such as a meter or a charger that does not answer, or a car that does not charge.</summary>
    Problems = 1,

    /// <summary>A load that gets less than it could, because a circuit has no room or somebody has changed the limit of its device.</summary>
    Throttling = 2,

    /// <summary>A car that was plugged in or unplugged, or that somebody has paused at its charger.</summary>
    Sessions = 4
}
