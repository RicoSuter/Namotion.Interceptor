using System.Globalization;
using HomeBlaze.Components.Abstractions.TimeZones;

namespace HomeBlaze.Energy.Blazor.Texts;

/// <summary>
/// The short form of the times of the energy manager in the zone of the viewer, or the placeholder of the zone while it is not known. Days and
/// months have English names like the rest of the UI, whatever the culture of the server is.
/// </summary>
internal static class EnergyTime
{
    /// <summary>The time of day, with "summer time" or "winter time" in the hour that occurs twice when the clocks go back.</summary>
    public static string FormatTime(ITimeZoneDisplay timeZone, DateTimeOffset value)
    {
        if (timeZone.Zone is not { } zone)
        {
            return timeZone.Placeholder;
        }

        var local = timeZone.ToZoned(value);
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (!zone.IsAmbiguousTime(local))
        {
            return time;
        }

        return zone.GetUtcOffset(value) == zone.GetAmbiguousTimeOffsets(local).Max() ? $"{time} summer time" : $"{time} winter time";
    }

    /// <summary>The day, without its year.</summary>
    public static string FormatDay(ITimeZoneDisplay timeZone, DateTimeOffset value) =>
        timeZone.IsResolved ? FormatDay(DateOnly.FromDateTime(timeZone.ToZoned(value))) : timeZone.Placeholder;

    /// <inheritdoc cref="FormatDay(ITimeZoneDisplay, DateTimeOffset)"/>
    public static string FormatDay(DateOnly day) => day.ToString("ddd d MMM", CultureInfo.InvariantCulture);

    /// <summary>The day, with "Today" or "Yesterday" before it.</summary>
    public static string DescribeDay(ITimeZoneDisplay timeZone, DateTimeOffset value, DateTimeOffset now) => timeZone.IsResolved
        ? DescribeDay(DateOnly.FromDateTime(timeZone.ToZoned(value)), DateOnly.FromDateTime(timeZone.ToZoned(now)))
        : timeZone.Placeholder;

    /// <inheritdoc cref="DescribeDay(ITimeZoneDisplay, DateTimeOffset, DateTimeOffset)"/>
    public static string DescribeDay(DateOnly day, DateOnly today) => (today.DayNumber - day.DayNumber) switch
    {
        0 => $"Today, {FormatDay(day)}",
        1 => $"Yesterday, {FormatDay(day)}",
        _ => FormatDay(day)
    };

    /// <summary>The time of day, after the day when it is another one than the day of <paramref name="reference"/>.</summary>
    public static string FormatTimeNear(ITimeZoneDisplay timeZone, DateTimeOffset value, DateTimeOffset reference) =>
        !timeZone.IsResolved || timeZone.ToZoned(value).Date == timeZone.ToZoned(reference).Date
            ? FormatTime(timeZone, value)
            : $"{FormatDay(timeZone, value)} {FormatTime(timeZone, value)}";
}
