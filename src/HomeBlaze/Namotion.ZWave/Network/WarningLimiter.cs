using Microsoft.Extensions.Logging;

namespace Namotion.ZWave.Network;

/// <summary>Lets one Warning per interval through; the caller logs the others at Debug. Thread-safe.</summary>
internal sealed class WarningLimiter(TimeProvider timeProvider, TimeSpan interval)
{
    /// <summary>The interval of the network's limiters.</summary>
    public static readonly TimeSpan OneMinute = TimeSpan.FromMinutes(1);

    private readonly long _intervalTicks = (long)(interval.TotalSeconds * timeProvider.TimestampFrequency);
    private long _nextWarning = long.MinValue;

    /// <summary>Returns true when a Warning may be logged now, and then refuses until the interval passed.</summary>
    public bool TryTake()
    {
        var now = timeProvider.GetTimestamp();
        var next = Interlocked.Read(ref _nextWarning);
        return now >= next && Interlocked.CompareExchange(ref _nextWarning, now + _intervalTicks, next) == next;
    }

    /// <summary>Returns <see cref="LogLevel.Warning"/> when <see cref="TryTake"/> lets one through, otherwise <see cref="LogLevel.Debug"/>.</summary>
    public LogLevel TakeLevel() => TryTake() ? LogLevel.Warning : LogLevel.Debug;
}
