using System.Globalization;

namespace HomeBlaze.Energy.Control.Notifications;

/// <summary>
/// Formats times for the owner, in the time zone of the installation and the culture of the server.
/// </summary>
internal static class LocalTime
{
    /// <summary>
    /// Formats the time of a day, such as "14:05".
    /// </summary>
    public static string Format(DateTimeOffset time, TimeProvider timeProvider) => Convert(time, timeProvider).ToString("t", CultureInfo.CurrentCulture);

    /// <summary>
    /// Formats a time in the past with its day when it is not today, such as "yesterday at 14:05".
    /// </summary>
    public static string FormatWithDay(DateTimeOffset time, TimeProvider timeProvider)
    {
        var (local, text) = (Convert(time, timeProvider), Format(time, timeProvider));
        return (timeProvider.GetLocalNow().Date - local.Date).Days switch
        {
            0 => text,
            1 => $"yesterday at {text}",
            _ => $"{local.ToString("M", CultureInfo.CurrentCulture)} at {text}"
        };
    }

    private static DateTimeOffset Convert(DateTimeOffset time, TimeProvider timeProvider) => TimeZoneInfo.ConvertTime(time, timeProvider.LocalTimeZone);
}
