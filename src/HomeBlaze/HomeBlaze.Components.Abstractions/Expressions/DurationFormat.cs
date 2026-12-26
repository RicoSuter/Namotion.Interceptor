using System.Globalization;
using System.Text;

namespace HomeBlaze.Components.Abstractions.Expressions;

/// <summary>
/// Writes durations as automation expressions and the operation dialog read them, such as <c>20s</c>, <c>10m</c> or
/// <c>1h30m</c>: the units <c>d</c>, <c>h</c>, <c>m</c>, <c>s</c> and <c>ms</c> from the largest to the smallest.
/// </summary>
public static class DurationFormat
{
    private static readonly (ulong Ticks, string Suffix)[] Units =
    [
        (TimeSpan.TicksPerDay, "d"),
        (TimeSpan.TicksPerHour, "h"),
        (TimeSpan.TicksPerMinute, "m"),
        (TimeSpan.TicksPerSecond, "s"),
        (TimeSpan.TicksPerMillisecond, "ms")
    ];

    /// <summary>
    /// Formats the duration with its units, such as <c>1h30m</c>; a part below a millisecond is a fraction of the
    /// milliseconds, such as <c>1.5ms</c>, and zero is <c>0s</c>.
    /// </summary>
    public static string Format(TimeSpan duration)
    {
        var ticks = duration.Ticks;
        if (ticks < 0)
        {
            // Unsigned, since the magnitude of long.MinValue is beyond long.MaxValue.
            return "-" + FormatTicks((ulong)-(ticks + 1) + 1);
        }

        return FormatTicks((ulong)ticks);
    }

    private static string FormatTicks(ulong ticks)
    {
        var builder = new StringBuilder();
        var rest = ticks;
        foreach (var (unitTicks, suffix) in Units)
        {
            var count = rest / unitTicks;
            rest -= count * unitTicks;
            if (unitTicks == TimeSpan.TicksPerMillisecond && rest > 0)
            {
                builder.Append(count.ToString(CultureInfo.InvariantCulture)).Append('.')
                    .Append(rest.ToString("D4", CultureInfo.InvariantCulture).TrimEnd('0')).Append(suffix);
            }
            else if (count > 0)
            {
                builder.Append(count.ToString(CultureInfo.InvariantCulture)).Append(suffix);
            }
        }

        return builder.Length > 0 ? builder.ToString() : "0s";
    }
}
