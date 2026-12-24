using HomeBlaze.History.Abstractions;

namespace HomeBlaze.Energy.Blazor.Texts;

/// <summary>The days of an installation, which have 23 or 25 hours when the clock changes.</summary>
internal static class LocalDay
{
    /// <summary>Gets when a day starts in a time zone, which is later than midnight when the clock skips it.</summary>
    public static DateTimeOffset GetStart(DateOnly date, TimeZoneInfo timeZone) =>
        BucketAlignment.LocalTimeToInstant(date.ToDateTime(TimeOnly.MinValue), timeZone);
}
