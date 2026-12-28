using System.Collections.Frozen;

namespace HomeBlaze.Components.Abstractions.TimeZones;

/// <summary>
/// Resolves an IANA (or Windows) zone id to a <see cref="TimeZoneInfo"/>, never throwing.
/// </summary>
public static class TimeZoneResolver
{
    // A browser can report these zones by an old name, which some Linux hosts have only with the package tzdata-legacy.
    private static readonly FrozenDictionary<string, string> CurrentIds = new Dictionary<string, string>
    {
        ["Africa/Asmera"] = "Africa/Asmara",
        ["America/Buenos_Aires"] = "America/Argentina/Buenos_Aires",
        ["America/Catamarca"] = "America/Argentina/Catamarca",
        ["America/Cordoba"] = "America/Argentina/Cordoba",
        ["America/Godthab"] = "America/Nuuk",
        ["America/Indianapolis"] = "America/Indiana/Indianapolis",
        ["America/Jujuy"] = "America/Argentina/Jujuy",
        ["America/Louisville"] = "America/Kentucky/Louisville",
        ["America/Mendoza"] = "America/Argentina/Mendoza",
        ["Asia/Calcutta"] = "Asia/Kolkata",
        ["Asia/Katmandu"] = "Asia/Kathmandu",
        ["Asia/Rangoon"] = "Asia/Yangon",
        ["Asia/Saigon"] = "Asia/Ho_Chi_Minh",
        ["Atlantic/Faeroe"] = "Atlantic/Faroe",
        ["Europe/Kiev"] = "Europe/Kyiv",
        ["Pacific/Enderbury"] = "Pacific/Kanton",
        ["Pacific/Ponape"] = "Pacific/Pohnpei",
        ["Pacific/Truk"] = "Pacific/Chuuk"
    }.ToFrozenDictionary();

    /// <summary>
    /// Resolves the id to a zone. Tries the id directly, then the current name of a renamed zone, then an
    /// IANA to Windows mapping for Windows hosts, and finally falls back to UTC.
    /// </summary>
    public static TimeZoneInfo Resolve(string? zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return TimeZoneInfo.Utc;
        }

        if (TimeZoneInfo.TryFindSystemTimeZoneById(zoneId, out var zone) ||
            (CurrentIds.TryGetValue(zoneId, out var currentId) && TimeZoneInfo.TryFindSystemTimeZoneById(currentId, out zone)) ||
            (TimeZoneInfo.TryConvertIanaIdToWindowsId(zoneId, out var windowsId) && TimeZoneInfo.TryFindSystemTimeZoneById(windowsId, out zone)))
        {
            return zone;
        }

        return TimeZoneInfo.Utc;
    }
}
