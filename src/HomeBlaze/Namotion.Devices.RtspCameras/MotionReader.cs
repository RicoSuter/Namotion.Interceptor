using Microsoft.Extensions.Logging;
using Namotion.Devices.RtspCameras.Onvif;

namespace Namotion.Devices.RtspCameras;

/// <summary>
/// Asks a camera all the time whether it sees motion, for one configuration. A subscription that fails is started again.
/// </summary>
/// <param name="client">The client, which nothing else may use because it is not thread-safe, or null without a valid port.</param>
/// <param name="timeProvider">The clock.</param>
/// <param name="logger">Gets each new problem once.</param>
/// <param name="onChanged">
/// Called one call after the other after each answer: with whether there is motion, or with null and the problem when it is not
/// known. Can also be called right after <paramref name="stopping"/> is canceled.
/// </param>
/// <param name="stopping">Ends the running request and the subscription.</param>
internal sealed class MotionReader(
    OnvifClient? client, TimeProvider timeProvider, ILogger logger, Action<bool?, string?> onChanged, CancellationToken stopping)
{
    // A camera names its state at once, or not before it changes. So after a short first request it is known whether the
    // subscription works and there is motion, and motion that goes on is not reported as ended in between.
    private static readonly TimeSpan FirstWaitTime = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan WaitTime = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RenewAfter = OnvifMotionEvents.Lifetime - WaitTime - OnvifClient.AnswerTimeout;

    private static readonly TimeSpan RequestInterval = TimeSpan.FromSeconds(1); // For a camera that answers without waiting
    private static readonly TimeSpan ProvenAfter = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan UnsubscribeTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan RefusedLoginDelay = TimeSpan.FromMinutes(1); // Some cameras lock a login that fails too often
    private static readonly int[] RetrySeconds = [1, 2, 4, 8, 15];

    private int _failureCount; // Since a subscription has lasted for long enough
    private string? _loggedProblem; // Since then

    /// <summary>Starts the reading in the background, without the context of the caller, such as its transaction.</summary>
    public void Start() => ThreadPool.UnsafeQueueUserWorkItem(static reader => _ = reader.RunAsync(), this, preferLocal: false);

    private async Task RunAsync()
    {
        if (client is null)
        {
            Report(null, OnvifClient.InvalidPortMessage);
            return;
        }

        var events = new OnvifMotionEvents(client);
        while (!stopping.IsCancellationRequested)
        {
            var failure = await ReadAsync(events).ConfigureAwait(false);
            if (failure is not null)
            {
                ReportFailure(failure);
            }

            // Another request with a login that was just refused could lock it.
            var isLoginRefused = failure is { IsLoginRefused: true };
            if (!isLoginRefused)
            {
                isLoginRefused = await UnsubscribeAsync(events).ConfigureAwait(false);
            }

            if (failure is not null)
            {
                var delay = isLoginRefused ? RefusedLoginDelay : TimeSpan.FromSeconds(RetrySeconds[Math.Min(_failureCount++, RetrySeconds.Length - 1)]);
                await Task.Delay(delay, timeProvider, stopping).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    /// <summary>Reads with one subscription, and returns why it has failed, or null when the reading is stopped.</summary>
    private async Task<CameraException?> ReadAsync(OnvifMotionEvents events)
    {
        try
        {
            var subscribedAt = timeProvider.GetTimestamp();
            var renewedAt = subscribedAt;
            await events.SubscribeAsync(stopping).ConfigureAwait(false);

            var waitTime = FirstWaitTime;
            while (!stopping.IsCancellationRequested)
            {
                var askedAt = timeProvider.GetTimestamp();
                Report(await events.PullAsync(waitTime, stopping).ConfigureAwait(false), null);
                waitTime = WaitTime;

                if (timeProvider.GetElapsedTime(subscribedAt) >= ProvenAfter)
                {
                    _failureCount = 0;
                    _loggedProblem = null;
                }

                var rest = RequestInterval - timeProvider.GetElapsedTime(askedAt);
                if (rest > TimeSpan.Zero)
                {
                    await Task.Delay(rest, timeProvider, stopping).ConfigureAwait(false);
                }

                if (timeProvider.GetElapsedTime(renewedAt) >= RenewAfter)
                {
                    renewedAt = timeProvider.GetTimestamp();
                    await events.RenewAsync(stopping).ConfigureAwait(false);
                }
            }

            return null;
        }
        catch (Exception exception)
        {
            return stopping.IsCancellationRequested
                ? null
                : exception as CameraException ?? client!.CreateException("cannot report motion.", exception);
        }
    }

    /// <summary>
    /// Ends the subscription and returns whether the login was refused. No other failure matters, because a subscription that is
    /// not ended ends by itself.
    /// </summary>
    private async Task<bool> UnsubscribeAsync(OnvifMotionEvents events)
    {
        using var timeout = new CancellationTokenSource(UnsubscribeTimeout, timeProvider);
        try
        {
            await events.UnsubscribeAsync(timeout.Token).ConfigureAwait(false);
            return false;
        }
        catch (Exception exception)
        {
            return exception is CameraException { IsLoginRefused: true };
        }
    }

    private void ReportFailure(CameraException failure)
    {
        Report(null, failure.Message);
        if (failure.Message != _loggedProblem)
        {
            _loggedProblem = failure.Message;
            logger.LogWarning(failure, "{Message}", failure.Message);
        }
    }

    private void Report(bool? isMotion, string? problem)
    {
        try
        {
            onChanged(isMotion, problem);
        }
        catch (Exception exception)
        {
            // Somebody who is told about the state failed, which must not end the reading.
            logger.LogError(exception, "The state of the camera could not be updated.");
        }
    }
}
