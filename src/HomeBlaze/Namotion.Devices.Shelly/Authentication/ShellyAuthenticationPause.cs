using System.Net;

namespace Namotion.Devices.Shelly.Authentication;

/// <summary>
/// The pause after the device refused authentication. After a rejected password it takes 30 seconds, then 5 minutes, and
/// each time it ends, a single request, the probe, finds out for all whether the password works now. After a 429 it
/// starts with 5 seconds and doubles up to 5 minutes.
/// </summary>
/// <remarks>
/// Firmware 2.0.0 delays every client from the 11th failure within 10 minutes. HTTP causes at most 7 in that time (2 with
/// reused nonces and 3 answers before the first rejection, then 2 probes) and the WebSocket at most 3.
/// </remarks>
internal sealed class ShellyAuthenticationPause(TimeProvider timeProvider)
{
    private static readonly TimeSpan ThrottledDuration = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RejectedDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaximumDuration = TimeSpan.FromMinutes(5);

    private readonly Lock _lock = new();
    private ShellyAuthenticationException? _refusal;
    private long _startTimestamp;
    private TimeSpan _duration;
    private int _refusalCount;

    /// <summary>Gets the remaining time, or zero outside of a pause.</summary>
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

    /// <summary>Gets a value indicating whether the password was rejected and no probe has succeeded since, also after the pause.</summary>
    public bool IsRejected
    {
        get
        {
            lock (_lock)
            {
                return IsRejection(_refusal);
            }
        }
    }

    /// <summary>
    /// Asks to send a request.
    /// </summary>
    /// <param name="isCommand">A command is also sent while the device only throttles: that adds no failure, and a moving
    /// cover must stay stoppable.</param>
    /// <param name="isProbe">Whether the request is the probe. It must be passed on when its outcome is reported.</param>
    /// <returns>The exception to throw instead of sending the request, or <c>null</c>.</returns>
    public ShellyAuthenticationException? TryEnter(bool isCommand, out bool isProbe)
    {
        lock (_lock)
        {
            isProbe = false;
            if (_refusal is null)
                return null;

            if (GetRemaining() > TimeSpan.Zero)
                return isCommand && _refusal.IsThrottled ? null : CopyRefusal(_refusal);

            if (IsRejection(_refusal))
            {
                // Holds back the other requests while the probe runs, and when it fails without an outcome.
                isProbe = true;
                _startTimestamp = timeProvider.GetTimestamp();
                _duration = RejectedDuration;
            }

            return null;
        }
    }

    /// <summary>
    /// Throws when the password was rejected since the request entered. The probe must not call it.
    /// </summary>
    public void ThrowIfRejected()
    {
        lock (_lock)
        {
            if (_refusal is { } refusal && IsRejection(refusal))
                throw CopyRefusal(refusal);
        }
    }

    /// <summary>
    /// Starts a pause. It does not extend a running one, except that a rejected password outranks throttling and the
    /// refusal of the probe starts the next one.
    /// </summary>
    /// <returns>The exception to throw.</returns>
    public ShellyAuthenticationException Start(
        string message, bool isProbe, HttpStatusCode statusCode = HttpStatusCode.Unauthorized)
    {
        var refusal = new ShellyAuthenticationException(message, statusCode);
        lock (_lock)
        {
            var isRejected = IsRejection(_refusal);
            var isCovered = isRejected ? !isProbe : refusal.IsThrottled && GetRemaining() > TimeSpan.Zero;
            if (isCovered)
                return refusal;

            _duration = GetDuration(refusal.IsThrottled);
            _startTimestamp = timeProvider.GetTimestamp();
            _refusalCount++;

            // A throttled probe says nothing about the password, so it stays rejected.
            if (!isRejected || !refusal.IsThrottled)
                _refusal = refusal;

            return refusal;
        }
    }

    /// <summary>
    /// Reports that the device accepted a request. Only the probe ends a rejection: any other request can have been
    /// answered before the password was rejected.
    /// </summary>
    public void ReportAccepted(bool isProbe)
    {
        lock (_lock)
        {
            if (isProbe)
                _refusal = null;

            if (!IsRejection(_refusal))
                _refusalCount = 0;
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _refusal = null;
            _refusalCount = 0;
        }
    }

    private static bool IsRejection(ShellyAuthenticationException? refusal) => refusal is { IsThrottled: false };

    // A thrown exception is not thrown again, since that would change its stack trace.
    private static ShellyAuthenticationException CopyRefusal(ShellyAuthenticationException refusal) =>
        new(refusal.Message, refusal.StatusCode!.Value);

    private TimeSpan GetDuration(bool isThrottled)
    {
        if (!isThrottled)
            return _refusalCount == 0 ? RejectedDuration : MaximumDuration;

        var duration = ThrottledDuration * Math.Pow(2, Math.Min(_refusalCount, 6));
        return duration < MaximumDuration ? duration : MaximumDuration;
    }

    private TimeSpan GetRemaining()
    {
        if (_refusal is null)
            return TimeSpan.Zero;

        var remaining = _duration - timeProvider.GetElapsedTime(_startTimestamp);
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }
}
