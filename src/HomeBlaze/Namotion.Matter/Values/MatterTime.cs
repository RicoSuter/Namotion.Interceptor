namespace Namotion.Matter.Values;

/// <summary>
/// Converts the Matter time types. matterjs-server sends and takes <c>epoch-s</c> and <c>epoch-us</c> as counted from
/// the Matter epoch, 2000-01-01T00:00:00Z, and <c>posix-ms</c> as counted from the Unix epoch. A field the specification
/// defines as local time counts <c>epoch-s</c> or <c>epoch-us</c> from 2000-01-01T00:00:00 of the node's wall clock,
/// which maps to a <see cref="DateTime"/> of kind <see cref="DateTimeKind.Unspecified"/>.
/// </summary>
internal static class MatterTime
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

    /// <exception cref="FormatException">The time is outside <see cref="DateTimeOffset"/>.</exception>
    public static DateTimeOffset FromEpochSeconds(long seconds)
        => seconds is >= MinEpochSeconds and <= MaxEpochSeconds
            ? MatterEpoch.AddTicks(seconds * TimeSpan.TicksPerSecond)
            : throw new FormatException($"{seconds} seconds is outside the supported time range.");

    /// <exception cref="FormatException">The time is outside <see cref="DateTimeOffset"/>.</exception>
    public static DateTimeOffset FromEpochMicroseconds(long microseconds)
        => microseconds is >= MinEpochMicroseconds and <= MaxEpochMicroseconds
            ? MatterEpoch.AddTicks(microseconds * TimeSpan.TicksPerMicrosecond)
            : throw new FormatException($"{microseconds} microseconds is outside the supported time range.");

    /// <exception cref="FormatException">The time is outside <see cref="DateTimeOffset"/>.</exception>
    public static DateTimeOffset FromPosixMilliseconds(long milliseconds)
        => milliseconds is >= MinUnixMilliseconds and <= MaxUnixMilliseconds
            ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds)
            : throw new FormatException($"{milliseconds} milliseconds is outside the supported time range.");

    /// <exception cref="FormatException">The time is outside <see cref="DateTime"/>.</exception>
    public static DateTime FromLocalEpochSeconds(long seconds)
        => seconds is >= MinEpochSeconds and <= MaxEpochSeconds
            ? new DateTime(MatterEpoch.Ticks + seconds * TimeSpan.TicksPerSecond, DateTimeKind.Unspecified)
            : throw new FormatException($"{seconds} seconds is outside the supported time range.");

    /// <exception cref="FormatException">The time is outside <see cref="DateTime"/>.</exception>
    public static DateTime FromLocalEpochMicroseconds(long microseconds)
        => microseconds is >= MinEpochMicroseconds and <= MaxEpochMicroseconds
            ? new DateTime(MatterEpoch.Ticks + microseconds * TimeSpan.TicksPerMicrosecond, DateTimeKind.Unspecified)
            : throw new FormatException($"{microseconds} microseconds is outside the supported time range.");

    public static long ToEpochSeconds(DateTimeOffset value) => value.ToUnixTimeSeconds() - MatterEpochUnixSeconds;

    public static long ToEpochMicroseconds(DateTimeOffset value) => (value.UtcTicks - MatterEpoch.UtcTicks) / TimeSpan.TicksPerMicrosecond;

    /// <summary>Converts a local wall-clock time, of kind <see cref="DateTimeKind.Unspecified"/> or <see cref="DateTimeKind.Local"/>, without time zone conversion.</summary>
    /// <exception cref="ArgumentException">The time is of kind <see cref="DateTimeKind.Utc"/>.</exception>
    public static long ToLocalEpochSeconds(DateTime value)
        => GetLocalTicks(value) / TimeSpan.TicksPerSecond - MatterEpoch.Ticks / TimeSpan.TicksPerSecond;

    /// <summary>Converts a local wall-clock time, of kind <see cref="DateTimeKind.Unspecified"/> or <see cref="DateTimeKind.Local"/>, without time zone conversion.</summary>
    /// <exception cref="ArgumentException">The time is of kind <see cref="DateTimeKind.Utc"/>.</exception>
    public static long ToLocalEpochMicroseconds(DateTime value)
        => GetLocalTicks(value) / TimeSpan.TicksPerMicrosecond - MatterEpoch.Ticks / TimeSpan.TicksPerMicrosecond;

    private static long GetLocalTicks(DateTime value)
        => value.Kind != DateTimeKind.Utc
            ? value.Ticks
            : throw new ArgumentException("The field is a local time, so a UTC time must be converted to the node's local time first.", nameof(value));
}
