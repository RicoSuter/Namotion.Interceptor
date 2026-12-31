namespace HomeBlaze.Services.Display;

/// <summary>
/// Writes a duration as a short label.
/// </summary>
public static class DurationFormatter
{
    /// <summary>
    /// Formats a duration in its largest unit up to days: seconds and minutes as whole numbers, hours and days with up to
    /// one decimal, for example "10s", "5m", "1.5h" or "2d".
    /// </summary>
    public static string Format(TimeSpan duration)
    {
        if (duration.TotalMinutes < 1) return $"{duration.TotalSeconds:0}s";
        if (duration.TotalHours < 1) return $"{duration.TotalMinutes:0}m";
        if (duration.TotalDays < 1) return $"{duration.TotalHours:0.#}h";
        return $"{duration.TotalDays:0.#}d";
    }
}
