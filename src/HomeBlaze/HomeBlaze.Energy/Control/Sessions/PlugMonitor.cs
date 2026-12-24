namespace HomeBlaze.Energy.Control.Sessions;

/// <summary>
/// Follows the plug of a charger.
/// </summary>
/// <param name="pluggedInAt">When the car that is plugged in was plugged in, as far as it is known from before a restart.</param>
/// <param name="unpluggedAt">When a car was last unplugged, as far as it is known from before a restart.</param>
internal sealed class PlugMonitor(DateTimeOffset? pluggedInAt = null, DateTimeOffset? unpluggedAt = null)
{
    private DateTimeOffset? _seenUnpluggedAt;

    /// <summary>
    /// When the car was plugged in, or null while none is.
    /// </summary>
    public DateTimeOffset? PluggedInAt { get; private set; } = pluggedInAt;

    /// <summary>
    /// When a car was last unplugged, or null when that is not known.
    /// </summary>
    public DateTimeOffset? UnpluggedAt { get; private set; } = unpluggedAt;

    /// <summary>
    /// Whether the last known reading has shown that no car is there.
    /// </summary>
    public bool IsSeenUnplugged => _seenUnpluggedAt is not null;

    /// <summary>
    /// Takes the next reading.
    /// </summary>
    /// <param name="isPluggedIn">Whether a car is plugged in, or null when it is not known.</param>
    /// <param name="readAt">When the charger was asked, or null when it is not known.</param>
    /// <returns>Whether a car was unplugged since the last reading.</returns>
    public bool Follow(bool? isPluggedIn, DateTimeOffset? readAt)
    {
        if (isPluggedIn is null || readAt is not { } time)
        {
            return false;
        }

        if (isPluggedIn.Value)
        {
            _seenUnpluggedAt = null;
            PluggedInAt ??= time;
            return false;
        }

        // A second reading, because a cloud can show an old state once more. Its settings would be lost with a wrong one.
        _seenUnpluggedAt ??= time;
        if (PluggedInAt is null || time <= _seenUnpluggedAt)
        {
            return false;
        }

        (PluggedInAt, UnpluggedAt) = (null, _seenUnpluggedAt);
        return true;
    }
}
