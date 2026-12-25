namespace Namotion.Matter.Values;

/// <summary>
/// Converts the Matter time types. matterjs-server sends and takes <c>epoch-s</c> and <c>epoch-us</c> as counted from
/// the Matter epoch, 2000-01-01T00:00:00Z, and <c>posix-ms</c> as counted from the Unix epoch. A field the specification
/// defines as local time counts <c>epoch-s</c> or <c>epoch-us</c> from 2000-01-01T00:00:00 of the node's wall clock,
/// which maps to a <see cref="DateTime"/> of kind <see cref="DateTimeKind.Unspecified"/>. A duration of the
/// <c>elapsed-s</c> type maps to a <see cref="TimeSpan"/>. Writing throws for a value the wire type cannot hold, also for
/// a fraction of its unit, rather than rounding. The generated types in <c>Namotion.Matter.Clusters</c> and code generated
/// from the same model call these conversions.
/// </summary>
/// <remarks>The conversions to the wire take an optional parameter name, which their exceptions name instead of <c>value</c>.</remarks>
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

    /// <summary>Converts an <c>epoch-s</c> value, seconds since 2000-01-01T00:00:00Z.</summary>
    /// <exception cref="FormatException">The time is outside <see cref="DateTimeOffset"/>.</exception>
    public static DateTimeOffset FromEpochSeconds(long seconds)
        => seconds is >= MinEpochSeconds and <= MaxEpochSeconds
            ? MatterEpoch.AddTicks(seconds * TimeSpan.TicksPerSecond)
            : throw new FormatException($"{seconds} seconds is outside the supported time range.");

    /// <summary>Converts an <c>epoch-us</c> value, microseconds since 2000-01-01T00:00:00Z.</summary>
    /// <exception cref="FormatException">The time is outside <see cref="DateTimeOffset"/>.</exception>
    public static DateTimeOffset FromEpochMicroseconds(long microseconds)
        => microseconds is >= MinEpochMicroseconds and <= MaxEpochMicroseconds
            ? MatterEpoch.AddTicks(microseconds * TimeSpan.TicksPerMicrosecond)
            : throw new FormatException($"{microseconds} microseconds is outside the supported time range.");

    /// <summary>Converts a <c>posix-ms</c> value, milliseconds since 1970-01-01T00:00:00Z.</summary>
    /// <exception cref="FormatException">The time is outside <see cref="DateTimeOffset"/>.</exception>
    public static DateTimeOffset FromPosixMilliseconds(long milliseconds)
        => milliseconds is >= MinUnixMilliseconds and <= MaxUnixMilliseconds
            ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds)
            : throw new FormatException($"{milliseconds} milliseconds is outside the supported time range.");

    /// <summary>Converts a local <c>epoch-s</c> value, seconds since 2000-01-01T00:00:00 of the node's clock, to a time of kind <see cref="DateTimeKind.Unspecified"/>.</summary>
    /// <exception cref="FormatException">The time is outside <see cref="DateTime"/>.</exception>
    public static DateTime FromLocalEpochSeconds(long seconds)
        => seconds is >= MinEpochSeconds and <= MaxEpochSeconds
            ? new DateTime(MatterEpoch.Ticks + seconds * TimeSpan.TicksPerSecond, DateTimeKind.Unspecified)
            : throw new FormatException($"{seconds} seconds is outside the supported time range.");

    /// <summary>Converts a local <c>epoch-us</c> value, microseconds since 2000-01-01T00:00:00 of the node's clock, to a time of kind <see cref="DateTimeKind.Unspecified"/>.</summary>
    /// <exception cref="FormatException">The time is outside <see cref="DateTime"/>.</exception>
    public static DateTime FromLocalEpochMicroseconds(long microseconds)
        => microseconds is >= MinEpochMicroseconds and <= MaxEpochMicroseconds
            ? new DateTime(MatterEpoch.Ticks + microseconds * TimeSpan.TicksPerMicrosecond, DateTimeKind.Unspecified)
            : throw new FormatException($"{microseconds} microseconds is outside the supported time range.");

    /// <summary>Converts a time to <c>epoch-s</c>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The time is before 2000-01-01T00:00:00Z or after the <c>epoch-s</c> range, a 32-bit count of seconds.</exception>
    /// <exception cref="ArgumentException">The time has a fraction of a second.</exception>
    public static long ToEpochSeconds(DateTimeOffset value, string? parameterName = null)
        => ToWholeUnits(value.UtcTicks - MatterEpoch.UtcTicks, TimeSpan.TicksPerSecond, uint.MaxValue, "epoch-s", "second", value, parameterName ?? nameof(value));

    /// <summary>Converts a time to <c>epoch-us</c>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The time is before 2000-01-01T00:00:00Z.</exception>
    /// <exception cref="ArgumentException">The time has a fraction of a microsecond.</exception>
    public static long ToEpochMicroseconds(DateTimeOffset value, string? parameterName = null)
        => ToWholeUnits(value.UtcTicks - MatterEpoch.UtcTicks, TimeSpan.TicksPerMicrosecond, long.MaxValue, "epoch-us", "microsecond", value, parameterName ?? nameof(value));

    /// <summary>Converts a time to <c>posix-ms</c>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The time is before 1970-01-01T00:00:00Z.</exception>
    /// <exception cref="ArgumentException">The time has a fraction of a millisecond.</exception>
    public static long ToPosixMilliseconds(DateTimeOffset value, string? parameterName = null)
        => ToWholeUnits(value.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks, TimeSpan.TicksPerMillisecond, long.MaxValue, "posix-ms", "millisecond", value, parameterName ?? nameof(value));

    /// <summary>Converts a local time of the node, of kind <see cref="DateTimeKind.Unspecified"/>, without time zone conversion.</summary>
    /// <exception cref="ArgumentException">The time is not of kind <see cref="DateTimeKind.Unspecified"/>, or has a fraction of a second.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The time is before 2000-01-01T00:00:00 or after the <c>epoch-s</c> range, a 32-bit count of seconds.</exception>
    public static long ToLocalEpochSeconds(DateTime value, string? parameterName = null)
        => ToWholeUnits(GetLocalTicks(value, parameterName ?? nameof(value)) - MatterEpoch.Ticks, TimeSpan.TicksPerSecond, uint.MaxValue, "epoch-s", "second", value, parameterName ?? nameof(value));

    /// <summary>Converts a local time of the node, of kind <see cref="DateTimeKind.Unspecified"/>, without time zone conversion.</summary>
    /// <exception cref="ArgumentException">The time is not of kind <see cref="DateTimeKind.Unspecified"/>, or has a fraction of a microsecond.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The time is before 2000-01-01T00:00:00.</exception>
    public static long ToLocalEpochMicroseconds(DateTime value, string? parameterName = null)
        => ToWholeUnits(GetLocalTicks(value, parameterName ?? nameof(value)) - MatterEpoch.Ticks, TimeSpan.TicksPerMicrosecond, long.MaxValue, "epoch-us", "microsecond", value, parameterName ?? nameof(value));

    /// <summary>Converts an unsigned 32-bit count of seconds, such as an <c>elapsed-s</c> value.</summary>
    public static TimeSpan FromElapsedSeconds(uint seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>Converts a duration to a count of seconds between <paramref name="minSeconds"/> and <paramref name="maxSeconds"/>, the range of the field's integer type.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The duration is outside the range.</exception>
    /// <exception cref="ArgumentException">The duration has a fraction of a second.</exception>
    public static long ToSeconds(TimeSpan value, long minSeconds, long maxSeconds, string? parameterName = null)
    {
        if (value.Ticks < ToTicks(minSeconds) || value.Ticks > ToTicks(maxSeconds))
        {
            throw new ArgumentOutOfRangeException(parameterName ?? nameof(value), value, $"The duration is outside the range of {minSeconds} to {maxSeconds} seconds the field takes.");
        }

        return value.Ticks % TimeSpan.TicksPerSecond == 0
            ? value.Ticks / TimeSpan.TicksPerSecond
            : throw new ArgumentException($"The duration {value} has a fraction of a second, which the field cannot hold; round it to whole seconds first.", parameterName ?? nameof(value));
    }

    private static long ToTicks(long seconds) => seconds switch
    {
        > long.MaxValue / TimeSpan.TicksPerSecond => long.MaxValue,
        < long.MinValue / TimeSpan.TicksPerSecond => long.MinValue,
        _ => seconds * TimeSpan.TicksPerSecond
    };

    private static long GetLocalTicks(DateTime value, string parameterName)
        => value.Kind == DateTimeKind.Unspecified
            ? value.Ticks
            : throw new ArgumentException(
                $"The field is a local time of the node without a time zone, so it takes a DateTime of kind Unspecified, not {value.Kind}.", parameterName);

    private static long ToWholeUnits(long ticks, long ticksPerUnit, long maxUnits, string typeName, string unit, object actualValue, string parameterName)
    {
        if (ticks < 0 || ticks / ticksPerUnit > maxUnits || (ticks / ticksPerUnit == maxUnits && ticks % ticksPerUnit > 0))
        {
            throw new ArgumentOutOfRangeException(parameterName, actualValue, $"The time is outside the range of {typeName}, which counts from 0 to {maxUnits} whole {unit}s from its epoch.");
        }

        return ticks % ticksPerUnit == 0
            ? ticks / ticksPerUnit
            : throw new ArgumentException($"The time {actualValue} has a fraction of a {unit}, which {typeName} cannot hold; round it to whole {unit}s first.", parameterName);
    }
}
