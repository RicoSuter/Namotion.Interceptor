using System.Globalization;
using HomeBlaze.Cameras.Components.LiveVideo;
using HomeBlaze.Components.Abstractions.TimeZones;

namespace HomeBlaze.Cameras.Components.Images;

/// <summary>
/// A <see cref="CameraImageStatus"/> as text.
/// </summary>
/// <param name="Time">
/// The time of day of a picture of today, otherwise with the date, so that an old picture does not look like a new one. Null
/// without a known time and while live video plays.
/// </param>
/// <param name="IsToday">Whether <paramref name="Time"/> is only the time of day.</param>
/// <param name="Warning">
/// Why there is no newer picture or no live video, with the time of the picture that shows, or null without an error.
/// </param>
/// <param name="Note">Why pictures show in place of the live video, or null.</param>
internal readonly record struct CameraImageCaption(string? Time, bool IsToday, string? Warning, string? Note)
{
    public static CameraImageCaption Create(CameraImageStatus status, ITimeZoneDisplay timeZone, TimeProvider timeProvider)
    {
        if (status.Video?.State == CameraVideoState.Live)
        {
            return default;
        }

        var (time, isToday) = FormatTime(status.CapturedAt, timeZone, timeProvider);
        var error = GetError(status);
        var warning = error is null || time is null ? error : $"{error} Time of the picture: {time}";
        var note = status.Video?.State == CameraVideoState.Unsupported ? "This browser cannot play the live video, so it shows pictures." : null;
        return new CameraImageCaption(time, isToday, warning, note);
    }

    private static string? GetError(CameraImageStatus status) => status.Video?.State switch
    {
        CameraVideoState.Connecting => null,
        CameraVideoState.Error => $"{status.Video.Error} Retrying.",
        CameraVideoState.Gone => "The camera does not exist anymore.",
        _ => status.Error
    };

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
