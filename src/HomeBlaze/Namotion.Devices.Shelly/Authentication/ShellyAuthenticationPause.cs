using System.Net;

namespace Namotion.Devices.Shelly.Authentication;

/// <summary>
/// The pause after the device refused authentication. It doubles with every refusal in a row up to 5 minutes, which
/// limits a channel to 5 attempts in any 10 minutes. HTTP and WebSocket together then stay below the 11 failures in
/// 10 minutes at which the device starts to delay every client.
/// </summary>
internal sealed class ShellyAuthenticationPause(TimeProvider timeProvider)
{
    private static readonly TimeSpan InitialDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaximumDuration = TimeSpan.FromMinutes(5);

    private readonly Lock _lock = new();
    private ShellyAuthenticationException? _refusal;
    private long _startTimestamp;
    private TimeSpan _duration;
    private int _refusalCount;

    /// <summary>
    /// Gets the remaining time, or zero outside of a pause.
    /// </summary>
    public TimeSpan Remaining
    {
        get
        {
            lock (_lock)
            {
                return GetRemaining();
            }
        }
    }

    /// <summary>
    /// Throws during a pause.
    /// </summary>
    /// <param name="isCommand">A command is still sent while the device only throttles: it adds no failure, and a moving
    /// cover must stay stoppable. A rejected password could only fail again.</param>
    public void ThrowIfActive(bool isCommand)
    {
        lock (_lock)
        {
            if (_refusal is { } refusal && GetRemaining() > TimeSpan.Zero &&
                !(isCommand && IsThrottling(refusal)))
            {
                throw new ShellyAuthenticationException(refusal.Message, refusal.StatusCode!.Value);
            }
        }
    }

    /// <summary>
    /// Starts a pause. Refusals of concurrent requests during a pause do not extend it, but a rejected password starts a
    /// new one while the device only throttles.
    /// </summary>
    /// <returns><paramref name="refusal"/>, to throw.</returns>
    public ShellyAuthenticationException Start(ShellyAuthenticationException refusal)
    {
        lock (_lock)
        {
            if (GetRemaining() == TimeSpan.Zero ||
                (IsThrottling(_refusal) && !IsThrottling(refusal)))
            {
                _duration = InitialDuration * Math.Pow(2, Math.Min(_refusalCount, 4));
                if (_duration > MaximumDuration)
                    _duration = MaximumDuration;

                _startTimestamp = timeProvider.GetTimestamp();
                _refusalCount++;
                _refusal = refusal;
            }

            return refusal;
        }
    }

    /// <summary>
    /// Lets the next pause be short again. It does not end a running one, which a later refusal can have started.
    /// </summary>
    public void ReportAccepted()
    {
        lock (_lock)
        {
            _refusalCount = 0;
        }
    }

    private static bool IsThrottling(ShellyAuthenticationException? refusal) =>
        refusal?.StatusCode == HttpStatusCode.TooManyRequests;

    private TimeSpan GetRemaining()
    {
        if (_refusal is null)
            return TimeSpan.Zero;

        var remaining = _duration - timeProvider.GetElapsedTime(_startTimestamp);
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }
}
