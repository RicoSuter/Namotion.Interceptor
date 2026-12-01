using System.Net;

namespace Namotion.Devices.Shelly.Authentication;

/// <summary>
/// The pause after the device refused authentication. After a rejected password it takes 30 seconds, then 5 minutes, and
/// each time it ends, a single request, the probe, finds out for all whether the password works now. After a 429 it
/// starts with 5 seconds and doubles up to 5 minutes.
/// </summary>
/// <remarks>
/// Firmware 2.0.0 starts to delay requests at the 11th failure within 10 minutes. HTTP typically causes at most 7 in that
/// time (2 with idle nonces and 3 answers before the first rejection, then 2 probes) and the WebSocket at most 3. Answers
/// that get lost and nonces that were in use when the password changed can add to that. They are not limited, because on a
/// bad connection that would hold back a stop although the password is right.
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
    private int _rejectionCount;
    private int _throttlingCount;
    private bool _wasRejectionDismissed;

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

    /// <summary>
    /// Gets a new exception to throw when the password was rejected and no probe has succeeded since, also after the pause.
    /// </summary>
    public ShellyAuthenticationException? Rejection
    {
        get
        {
            lock (_lock)
            {
                return IsRejected ? CopyRefusal() : null;
            }
        }
    }

    private bool IsRejected => _refusal is { IsThrottled: false };

    /// <summary>
    /// Asks to send a request.
    /// </summary>
    /// <param name="kind">While the device only throttles, commands are sent as well: that adds no failure, and a moving
    /// cover must stay stoppable. Only a poll or a stop can be the probe: another command could start a movement, and
    /// nothing could stop it until the outcome of the probe is known.</param>
    /// <param name="isProbe">Whether the request is the probe. It must be passed on when its outcome is reported.</param>
    /// <returns>The exception to throw instead of sending the request, or <c>null</c>.</returns>
    public ShellyAuthenticationException? TryEnter(ShellyRequestKind kind, out bool isProbe)
    {
        lock (_lock)
        {
            var isPaused = GetRemaining() > TimeSpan.Zero;
            isProbe = IsRejected && !isPaused && kind != ShellyRequestKind.Command;
            if (isProbe)
            {
                // Holds back the other requests while the probe runs, and for a while when it gets no answer.
                _startTimestamp = timeProvider.GetTimestamp();
                _duration = RejectedDuration;
                return null;
            }

            var isRefused = IsRejected || (isPaused && kind == ShellyRequestKind.Poll);
            return isRefused ? CopyRefusal() : null;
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
            var isCovered = IsRejected ? !isProbe : refusal.IsThrottled && GetRemaining() > TimeSpan.Zero;
            if (isCovered)
                return refusal;

            _startTimestamp = timeProvider.GetTimestamp();
            if (refusal.IsThrottled)
            {
                _duration = TimeSpan.FromSeconds(Math.Min(
                    ThrottledDuration.TotalSeconds * Math.Pow(2, _throttlingCount++), MaximumDuration.TotalSeconds));
            }
            else
            {
                _duration = _rejectionCount++ == 0 ? RejectedDuration : MaximumDuration;
            }

            // A throttled probe says nothing about the password, so it stays rejected.
            if (!IsRejected || !refusal.IsThrottled)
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

            if (IsRejected)
                return;

            _rejectionCount = 0;
            _throttlingCount = 0;
            _wasRejectionDismissed = false;
        }
    }

    /// <summary>
    /// Ends the wait, so that the next poll or stop is the probe. The pauses do not become short again.
    /// </summary>
    public void RetryNow()
    {
        lock (_lock)
        {
            if (IsRejected)
                _duration = TimeSpan.Zero;
        }
    }

    /// <summary>
    /// Ends a rejection because the device reports that it needs no password. It does so once until a request is accepted,
    /// so that a wrong report cannot end every pause.
    /// </summary>
    public void DismissRejection()
    {
        lock (_lock)
        {
            if (!IsRejected || _wasRejectionDismissed)
                return;

            _refusal = null;
            _wasRejectionDismissed = true;
        }
    }

    /// <summary>
    /// Takes over the length of the next pause from the previous password of the same host, so that several wrong
    /// passwords in a row cause few failures.
    /// </summary>
    public void ContinueFrom(ShellyAuthenticationPause previous)
    {
        lock (previous._lock)
        {
            _rejectionCount = previous._rejectionCount;
        }
    }

    // A thrown exception is not thrown again, since that would change its stack trace.
    private ShellyAuthenticationException CopyRefusal() => new(_refusal!.Message, _refusal.StatusCode!.Value);

    private TimeSpan GetRemaining()
    {
        if (_refusal is null)
            return TimeSpan.Zero;

        var remaining = _duration - timeProvider.GetElapsedTime(_startTimestamp);
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }
}
