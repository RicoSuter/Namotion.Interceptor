using HomeBlaze.Energy.Configuration.Notifications;

namespace HomeBlaze.Energy.Results.Publishing;

/// <summary>
/// Tells in the status which configured recipients of messages do not exist. Otherwise it would only be noticed when a message is missing.
/// </summary>
/// <param name="manager">The manager.</param>
internal sealed class MissingRecipientsMessage(EnergyManager manager)
{
    // They can still be loading after a start.
    private static readonly TimeSpan MaximumWaitingTime = TimeSpan.FromMinutes(5);

    private DateTimeOffset? _missingSince;

    /// <summary>
    /// Gets the message, or null when all recipients are there.
    /// </summary>
    public string? Get(DateTimeOffset now)
    {
        var paths = NotificationRecipients.FindMissingPaths(manager);
        if (paths.Length == 0)
        {
            _missingSince = null;
            return null;
        }

        _missingSince ??= now;
        return now - _missingSince >= MaximumWaitingTime ? $"NotificationTargets: nobody at '{string.Join("', '", paths)}' can get messages." : null;
    }
}
