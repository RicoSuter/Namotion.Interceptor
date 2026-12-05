namespace Namotion.Matter;

/// <summary>
/// Converts the Matter time types. matterjs-server sends and takes <c>epoch-s</c> and <c>epoch-us</c> as counted from
/// the Matter epoch, 2000-01-01T00:00:00Z, and <c>posix-ms</c> as counted from the Unix epoch.
/// </summary>
public static class MatterTime
{
    private const long MatterEpochUnixSeconds = 946_684_800;

    // The times DateTimeOffset can represent, from 0001-01-01 to 9999-12-31, in seconds since each epoch.
    private const long MinUnixSeconds = -62_135_596_800;
    private const long MaxUnixSeconds = 253_402_300_799;
    private const long MinEpochSeconds = MinUnixSeconds - MatterEpochUnixSeconds;
    private const long MaxEpochSeconds = MaxUnixSeconds - MatterEpochUnixSeconds;
    private const long MinEpochMicroseconds = MinEpochSeconds * 1_000_000;
    private const long MaxEpochMicroseconds = MaxEpochSeconds * 1_000_000 + 999_999;
    private const long MinUnixMilliseconds = MinUnixSeconds * 1_000;
    private const long MaxUnixMilliseconds = MaxUnixSeconds * 1_000 + 999;

    private static readonly DateTimeOffset MatterEpoch = DateTimeOffset.FromUnixTimeSeconds(MatterEpochUnixSeconds);

    /// <summary>Converts seconds since the Matter epoch (<c>epoch-s</c>) to a time.</summary>
    /// <exception cref="FormatException">The time is outside <see cref="DateTimeOffset"/>.</exception>
    public static DateTimeOffset FromEpochSeconds(long seconds)
        => seconds is >= MinEpochSeconds and <= MaxEpochSeconds
            ? MatterEpoch.AddTicks(seconds * TimeSpan.TicksPerSecond)
            : throw new FormatException($"{seconds} seconds is outside the supported time range.");

    /// <summary>Converts microseconds since the Matter epoch (<c>epoch-us</c>) to a time.</summary>
    /// <exception cref="FormatException">The time is outside <see cref="DateTimeOffset"/>.</exception>
    public static DateTimeOffset FromEpochMicroseconds(long microseconds)
        => microseconds is >= MinEpochMicroseconds and <= MaxEpochMicroseconds
            ? MatterEpoch.AddTicks(microseconds * TimeSpan.TicksPerMicrosecond)
            : throw new FormatException($"{microseconds} microseconds is outside the supported time range.");

    /// <summary>Converts milliseconds since the Unix epoch (<c>posix-ms</c>) to a time.</summary>
    /// <exception cref="FormatException">The time is outside <see cref="DateTimeOffset"/>.</exception>
    public static DateTimeOffset FromPosixMilliseconds(long milliseconds)
        => milliseconds is >= MinUnixMilliseconds and <= MaxUnixMilliseconds
            ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds)
            : throw new FormatException($"{milliseconds} milliseconds is outside the supported time range.");

    /// <summary>Converts a time to seconds since the Matter epoch (<c>epoch-s</c>).</summary>
    public static long ToEpochSeconds(DateTimeOffset value) => value.ToUnixTimeSeconds() - MatterEpochUnixSeconds;

    /// <summary>Converts a time to microseconds since the Matter epoch (<c>epoch-us</c>).</summary>
    public static long ToEpochMicroseconds(DateTimeOffset value) => (value.UtcTicks - MatterEpoch.UtcTicks) / TimeSpan.TicksPerMicrosecond;
}
