using System.Globalization;
using HomeBlaze.Components.Abstractions.TimeZones;

namespace HomeBlaze.Cameras.Components.Images;

/// <summary>
/// A <see cref="CameraImageStatus"/> as text.
/// </summary>
/// <param name="Time">
/// The time of day of a picture of today, otherwise with the date, so that an old picture does not look like a new one. Null
/// without a known time.
/// </param>
/// <param name="IsToday">Whether <paramref name="Time"/> is only the time of day.</param>
/// <param name="Warning">Why there is no newer picture, with the time of the one that shows, or null without an error.</param>
internal readonly record struct CameraImageCaption(string? Time, bool IsToday, string? Warning)
{
    public static CameraImageCaption Create(CameraImageStatus status, ITimeZoneDisplay timeZone, TimeProvider timeProvider)
    {
        var (time, isToday) = FormatTime(status.CapturedAt, timeZone, timeProvider);
        var warning = status.Error is null || time is null ? status.Error : $"{status.Error} Time of the picture: {time}";
        return new CameraImageCaption(time, isToday, warning);
    }

    private static (string? Time, bool IsToday) FormatTime(DateTimeOffset? value, ITimeZoneDisplay timeZone, TimeProvider timeProvider)
    {
        if (value is not { } time)
        {
            return (null, false);
        }

        if (!timeZone.IsResolved)
        {
            return (timeZone.Placeholder, true);
        }

        var zoned = timeZone.ToZoned(time);
        var isToday = zoned.Date == timeZone.ToZoned(timeProvider.GetUtcNow()).Date;
        return (zoned.ToString(isToday ? "HH:mm" : "g", CultureInfo.CurrentCulture), isToday);
    }
}
