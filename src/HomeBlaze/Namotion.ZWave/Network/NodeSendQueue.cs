using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>
/// The requests of one node, written one at a time in their order, with the retries and status changes of SendData, the
/// wait for the report of a Get, the wait for a sleeping node's wake-up and Wake Up No More Information once the queue of
/// an awake node is idle.
/// </summary>
internal sealed class NodeSendQueue
{
    private const int NotAcceptedAttempts = 3;
    private static readonly TimeSpan NotAcceptedDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan JammedDelay = TimeSpan.FromMilliseconds(1000);
    private static readonly byte[] NoMoreInformation = new WakeUpNoMoreInformation().Encode(WakeUpNoMoreInformation.MinimumVersion);
    private static readonly byte[] Ping = [(byte)ZWaveCommandClassId.NoOperation];
    private static readonly Task<bool> CompletedTrue = Task.FromResult(true);

    // Queued to make an idle pump check again whether to send the node to sleep; skipped as it is completed.
    private static readonly PendingRequest Nudge = CreateNudge();

    private readonly ZWaveNetwork _network;
    private readonly ZWaveNode _node;
    private readonly ILogger _logger;
    private readonly CancellationToken _stopping;
    private readonly Channel<PendingRequest> _requests = Channel.CreateUnbounded<PendingRequest>(new UnboundedChannelOptions { SingleReader = true });
    private volatile Task _pump = Task.CompletedTask;

    // The waiter of the request in process; one at a time, as the queue processes one request at a time.
    private volatile ReportWaiter? _waiter;

    // The sequence of the last queued request, and of the last one queued before the node became dead, which the pump fails
    // without sending; the mark is set only on the dispatch loop, so it is ordered with the node's status changes.
    private long _lastSequence;
    private long _rejectThrough;

    // Completed unless the node is asleep; replaced and completed only on the dispatch loop. The pump decides from this task
    // alone, never from the status, so it cannot spin between a status change and the update of this task.
    private volatile TaskCompletionSource _wakeUp = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The acknowledged result of the pump's last attempt; the pump awaits the work item that reads it before its next attempt.
    private SendDataResult _acknowledged;

    // Applies _acknowledged; created once, and only when the node has link statistics.
    private readonly Action? _applyAcknowledged;

    public NodeSendQueue(ZWaveNetwork network, ZWaveNode node)
    {
        _network = network;
        _node = node;
        _logger = network.Logger;
        _stopping = network.Stopping;
        if (node.Status != ZWaveNodeStatus.Asleep)
        {
            _wakeUp.SetResult();
        }

        if (node.Link is not null)
        {
            _applyAcknowledged = () => _network.OnTransmitted(_node, _acknowledged);
        }
    }

    /// <summary>Completes when the pump ended and every request it held is completed.</summary>
    public Task Completion => _pump;

    /// <summary>Starts the pump; call once, after the node was published. Requests queued before wait for it.</summary>
    public void Start() => _pump = Task.Run(PumpAsync, CancellationToken.None);

    /// <summary>
    /// Queues an encoded command with up to <see cref="ZWaveControllerOptions.SendDataAttempts"/> attempts; completes when
    /// the node acknowledged it.
    /// </summary>
    public Task SendAsync(byte[] command, CancellationToken cancellationToken) =>
        EnqueueAsync(new PendingRequest(command, CommandEncoding.DefaultTransmitOptions, _network.Options.SendDataAttempts, cancellationToken));

    /// <summary>
    /// Sends No Operation with <paramref name="transmitOptions"/> and one attempt, and returns whether the node
    /// acknowledged it. Sent outside the queue, so that it never waits behind a request that waits for the wake-up or a
    /// report; its status change is still applied on the dispatch loop.
    /// </summary>
    public async Task<bool> PingAsync(byte transmitOptions, CancellationToken cancellationToken)
    {
        var ping = new PendingRequest(Ping, transmitOptions, 1, cancellationToken) { WaitsForWakeUp = false };
        await SendAndCompleteAsync(ping, isPumped: false).ConfigureAwait(false);
        try
        {
            await ping.Task.ConfigureAwait(false);
            return true;
        }
        catch (ZWaveTransmitException)
        {
            return false;
        }
    }

    /// <summary>
    /// Queues a Get like <see cref="SendAsync"/>; once the node acknowledged it, waits up to
    /// <see cref="ZWaveControllerOptions.ReportTimeout"/> for a <typeparamref name="TReport"/> of the endpoint for which
    /// <paramref name="predicate"/> holds, without writing the node's next request meanwhile. Completes with the report, or
    /// with null when it did not arrive and <paramref name="returnsNullOnTimeout"/> is set; otherwise that fails with
    /// <see cref="ZWaveTimeoutException"/>. Encoding errors are thrown before anything is queued.
    /// </summary>
    public Task<IZWaveCommand?> GetAsync<TReport>(ZWaveEndpoint endpoint, IZWaveCommand request, Func<TReport, bool>? predicate, bool returnsNullOnTimeout, CancellationToken cancellationToken)
        where TReport : class, IZWaveCommand<TReport>
    {
        var command = CommandEncoding.Encode(endpoint, request);
        return EnqueueAsync(new PendingRequest(command, CommandEncoding.DefaultTransmitOptions, _network.Options.SendDataAttempts, cancellationToken)
        {
            Waiter = ReportWaiter.Create(endpoint.Index, predicate, request),
            ReturnsNullOnTimeout = returnsNullOnTimeout
        });
    }

    /// <summary>On the dispatch loop: completes the waiting Get when the received command is its report.</summary>
    public void CompleteWaiter(ZWaveReceivedCommand received) => _waiter?.TryComplete(received);

    /// <summary>
    /// On the dispatch loop: the node's status changed, or an awake node sent another wake-up signal. Requests wait while it
    /// is asleep; once it is awake, an idle pump checks whether to send it back to sleep.
    /// </summary>
    public void OnStatusChanged(ZWaveNodeStatus status)
    {
        if (status == ZWaveNodeStatus.Asleep)
        {
            if (_wakeUp.Task.IsCompleted)
            {
                _wakeUp = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            return;
        }

        _wakeUp.TrySetResult();
        if (status == ZWaveNodeStatus.Awake)
        {
            _requests.Writer.TryWrite(Nudge);
        }
    }

    /// <summary>
    /// On the dispatch loop: the node is no longer kept awake (<see cref="NodeState.KeepAwakeCount"/> is 0), so an idle
    /// queue checks again whether to send it to sleep.
    /// </summary>
    public void OnKeepAwakeReleased() => _requests.Writer.TryWrite(Nudge);

    /// <summary>
    /// Completes once the node is not <see cref="ZWaveNodeStatus.Asleep"/>, at once when it is not.
    /// </summary>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    public async Task WaitUntilNotAsleepAsync(CancellationToken cancellationToken)
    {
        var wakeUp = _wakeUp.Task;
        if (wakeUp.IsCompleted)
        {
            return;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopping);
        try
        {
            await wakeUp.WaitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw _network.CreateStoppedException();
        }
    }

    /// <summary>
    /// On the dispatch loop: the node acknowledged no attempt of a command or ping and is presumed dead, so every request
    /// queued until now fails without being sent, as in zwave-js. Requests queued from here on are sent.
    /// </summary>
    public void RejectQueued() => Volatile.Write(ref _rejectThrough, Interlocked.Read(ref _lastSequence));

    // Once the queue was completed or the network stopped, the request fails with the network's stopped exception.
    private Task<IZWaveCommand?> EnqueueAsync(PendingRequest request)
    {
        request.Sequence = Interlocked.Increment(ref _lastSequence);
        if (!_requests.Writer.TryWrite(request))
        {
            request.Fail(_network.CreateStoppedException());
        }

        return request.Task;
    }

    /// <summary>Rejects new requests; the pump fails the queued ones once the network stopped.</summary>
    public void Complete() => _requests.Writer.TryComplete();

    private async Task PumpAsync()
    {
        try
        {
            while (true)
            {
                if (_requests.Reader.TryRead(out var request))
                {
                    await ProcessAsync(request).ConfigureAwait(false);
                    continue;
                }

                if (!await WaitForRequestAsync().ConfigureAwait(false))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // Stopped; the requests left are failed below.
        }
        finally
        {
            // Completed first, so that a request queued from here on fails in EnqueueAsync instead of staying unread.
            _requests.Writer.TryComplete();
            while (_requests.Reader.TryRead(out var request))
            {
                request.Fail(_network.CreateStoppedException());
            }
        }
    }

    // Returns false once the queue completed. While the queue is empty and the node should be sent to sleep, sends it to
    // sleep after the idle delay; a request or a nudge ends the wait.
    private async Task<bool> WaitForRequestAsync()
    {
        var next = _requests.Reader.WaitToReadAsync(_stopping).AsTask();
        while (!next.IsCompleted && ShouldSendToSleep())
        {
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(_stopping);
            var delay = Task.Delay(_network.Options.SendToSleepDelay, _network.Options.TimeProvider, idle.Token);
            if (await Task.WhenAny(next, delay).ConfigureAwait(false) != delay || delay.IsCanceled)
            {
                await idle.CancelAsync().ConfigureAwait(false);
                break;
            }

            // Checked again, as the node may have fallen asleep or been kept awake during the delay.
            if (ShouldSendToSleep())
            {
                await SendNoMoreInformationAsync().ConfigureAwait(false);
            }
        }

        return await next.ConfigureAwait(false);
    }

    // One snapshot of the root and the node per decision, the root first: a reinterview empties the root before it publishes
    // the node state that holds the previous wake-up interval, and an emptied root does not support Wake Up.
    private bool ShouldSendToSleep()
    {
        var root = _node.Endpoints[0].State;
        var state = _node.State;
        if (!state.ProtocolInfo.CanSleep || state.Status != ZWaveNodeStatus.Awake || state.KeepAwakeCount != 0 || !_network.IsActive(_node))
        {
            return false;
        }

        // As in zwave-js, only a node that supports Wake Up understands Wake Up No More Information.
        if (!root.Supported.ContainsKey(ZWaveCommandClassId.WakeUp))
        {
            _logger.TryLog(LogLevel.Debug, null, "Node {NodeId} does not support Wake Up, so it is not sent back to sleep.", _node.Id);
            return false;
        }

        if (state.HasManualWakeUpOnly(root))
        {
            _logger.TryLog(LogLevel.Debug, null, "Node {NodeId} wakes up manually only, so it is not sent back to sleep.", _node.Id);
            return false;
        }

        return true;
    }

    // One attempt; the node is asleep afterwards whatever the result, as zwave-js does, since it sleeps on its own after its
    // timeout anyway. Returns without a status change when the network stopped.
    private async Task SendNoMoreInformationAsync()
    {
        var before = _node.State;
        SendDataResult result = default;
        try
        {
            result = await _network.Driver.SendDataAsync(_node.Id, NoMoreInformation, CommandEncoding.DefaultTransmitOptions, _stopping).ConfigureAwait(false);
            if (!result.IsAccepted || result.TransmitStatus != ZWaveTransmitStatus.Ok)
            {
                _logger.TryLog(LogLevel.Debug, null, "Node {NodeId} did not receive Wake Up No More Information: {Reason}.",
                    _node.Id, result.IsAccepted ? result.TransmitStatus : "the controller did not accept it");
            }
        }
        catch (Exception exception) when (_network.IsStoppedException(exception))
        {
            return;
        }
        catch (Exception exception)
        {
            _logger.TryLog(_node.Warnings.TakeLevel(), exception, "Sending Wake Up No More Information to node {NodeId} failed.", _node.Id);
        }

        await UpdateStatusAsync(() => _network.OnSentToSleep(_node, before, result)).ConfigureAwait(false);
    }

    // Completes a queued request in every case and skips a completed one, such as a canceled request or a nudge; never throws.
    private async Task ProcessAsync(PendingRequest request)
    {
        if (request.IsCompleted)
        {
            return;
        }

        if (request.Sequence <= Volatile.Read(ref _rejectThrough))
        {
            request.Fail(new ZWaveTransmitException(
                ZWaveTransmitStatus.NoAck,
                $"Node {_node.Id} is presumed dead: it acknowledged no attempt of an earlier command or ping, so this command was not sent."));
            return;
        }

        try
        {
            await SendAndCompleteAsync(request, isPumped: true).ConfigureAwait(false);
        }
        finally
        {
            if (request.Waiter is not null)
            {
                _waiter = null;
            }
        }
    }

    // Sends the request with its retries, waits for the report of a Get and completes the request in every case; never throws.
    // Also runs outside the pump for a ping, which has no waiter and does not wait for the wake-up.
    private async Task SendAndCompleteAsync(PendingRequest request, bool isPumped)
    {
        try
        {
            await SendWithRetriesAsync(request, isPumped).ConfigureAwait(false);
            var report = request.Waiter is { } waiter && !request.IsCompleted
                ? await WaitForReportAsync(request, waiter).ConfigureAwait(false)
                : null;
            RequestRouteAfterFailure(request);
            request.Complete(report);
        }
        catch (OperationCanceledException) when (request.CancellationToken.IsCancellationRequested)
        {
            // The caller canceled; its task is already canceled. In flight, the driver still consumes the callback.
            RequestRouteAfterFailure(request);
        }
        catch (Exception exception)
        {
            RequestRouteAfterFailure(request);
            await FailAsync(request, exception).ConfigureAwait(false);
        }
    }

    // Before the request completes, so that a caller who awaited it finds the read requested.
    private void RequestRouteAfterFailure(PendingRequest request)
    {
        if (request.ReadsRouteAfterCompletion)
        {
            _network.Controller.LinkDiagnostics?.RequestRoute(_node);
        }
    }

    // A predicate that threw is a fault of the caller, so it wins over a transmission failure. Never throws.
    private async Task FailAsync(PendingRequest request, Exception exception)
    {
        if (request.Waiter is { } waiter)
        {
            // An empty work item runs after the frames read before the failure, such as a report that preceded the transmit
            // report, so their predicate ran.
            if (!waiter.Report.IsCompleted)
            {
                await UpdateStatusAsync(static () => { }).ConfigureAwait(false);
            }

            if (waiter.Report.Exception?.InnerException is { } predicateException)
            {
                request.Fail(predicateException);
                return;
            }
        }

        // The driver throws ObjectDisposedException once disposed, and a retry delay ends when the network stops.
        request.Fail(exception is ObjectDisposedException or OperationCanceledException ? _network.CreateStoppedException() : exception);
    }

    // Ends early when the caller cancels or the network stops, so that disposal never waits for a report.
    private async Task<IZWaveCommand?> WaitForReportAsync(PendingRequest request, ReportWaiter waiter)
    {
        var options = _network.Options;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(request.CancellationToken, _stopping);
        try
        {
            return await waiter.Report.WaitAsync(options.ReportTimeout, options.TimeProvider, linked.Token).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The report may have completed after the timer fired; it still answers the Get.
            if (waiter.Report.IsCompleted)
            {
                return await waiter.Report.ConfigureAwait(false);
            }

            return await OnReportTimeoutAsync(request, waiter, options).ConfigureAwait(false);
        }
    }

    private async Task<IZWaveCommand?> OnReportTimeoutAsync(PendingRequest request, ReportWaiter waiter, ZWaveControllerOptions options)
    {
        if (_node.Link is not null)
        {
            await UpdateStatusAsync(() => _node.Link?.OnResponseTimeout()).ConfigureAwait(false);
        }

        if (request.ReturnsNullOnTimeout)
        {
            return null;
        }

        throw new ZWaveTimeoutException($"Node {_node.Id} endpoint {waiter.Endpoint} did not answer {waiter.Description} within {options.ReportTimeout.TotalSeconds} s.");
    }

    // Returns once the node acknowledged the command, or when the caller canceled before the next attempt.
    private async Task SendWithRetriesAsync(PendingRequest request, bool isPumped)
    {
        var attempt = 0;
        var notAccepted = 0;
        while (!request.IsCompleted)
        {
            if (request.WaitsForWakeUp)
            {
                await WaitForWakeUpAsync(request).ConfigureAwait(false);
            }

            // Before each attempt, so that a report that arrives before the transmit report still counts; cleared while the
            // Get waits for a wake-up or after the controller did not accept it. Only a Get sets it, as a ping runs beside
            // the pump.
            if (request.Waiter is { } waiter)
            {
                _waiter = waiter;
            }

            // Captured per attempt, so that a status decided from this attempt is dropped when the node sent a frame meanwhile.
            var before = _node.State;
            var result = await _network.Driver.SendDataAsync(_node.Id, request.Command, request.TransmitOptions, request.CancellationToken).ConfigureAwait(false);
            if (!result.IsAccepted)
            {
                await HandleNotAcceptedAsync(++notAccepted, request).ConfigureAwait(false);
            }
            else if (result.TransmitStatus == ZWaveTransmitStatus.Ok)
            {
                // Awaited, so that the next request of this node sees the new status.
                if (_applyAcknowledged is null)
                {
                    await UpdateStatusAsync(() => _network.OnTransmitted(_node)).ConfigureAwait(false);
                }
                else if (isPumped)
                {
                    _acknowledged = result;
                    await UpdateStatusAsync(_applyAcknowledged).ConfigureAwait(false);
                }
                else
                {
                    await ApplyPingAcknowledgedAsync(result).ConfigureAwait(false);
                }

                return;
            }
            else if (await ApplyTransmitFailureAsync(result, attempt + 1, before, request).ConfigureAwait(false))
            {
                await HandleTransmitFailureAsync(result.TransmitStatus, ++attempt, request).ConfigureAwait(false);
            }
        }
    }

    // A ping runs beside the pump, so its result is captured instead of kept in the pump's field; a method of its own, so
    // that the closure is allocated only for a ping.
    private Task ApplyPingAcknowledgedAsync(SendDataResult result) => UpdateStatusAsync(() => _network.OnTransmitted(_node, result));

    // Waits while the node is asleep, bounded by the caller's token and the network's lifetime.
    private async Task WaitForWakeUpAsync(PendingRequest request)
    {
        var wakeUp = _wakeUp.Task;
        if (wakeUp.IsCompleted)
        {
            return;
        }

        // A report the node sends on its own while it sleeps must not answer a Get that was not written yet.
        _waiter = null;
        _logger.TryLog(LogLevel.Debug, null, "Node {NodeId} is asleep; its next command waits for its wake-up.", _node.Id);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(request.CancellationToken, _stopping);
        await wakeUp.WaitAsync(linked.Token).ConfigureAwait(false);
    }

    // Applies a failed attempt in one work item: a NoAck changes the node's status when it may mean that the node was
    // asleep, or on the last attempt, and the attempt is counted, on the last one also the command failure. A NoAck of a
    // node that can sleep and was asleep (it is asleep now, or it woke up since the attempt started) counts nowhere, also
    // for a ping. Returns false when such a request waits for the wake-up: it is then written again once the node is
    // awake. A node that only sent plain frames since stays awake and the attempt counts, so that a node that keeps
    // sending frames without acknowledging still exhausts its attempts.
    private Task<bool> ApplyTransmitFailureAsync(SendDataResult result, int attempt, NodeState before, PendingRequest request)
    {
        var isNoAck = result.TransmitStatus == ZWaveTransmitStatus.NoAck;
        var mayMissWhileAsleep = isNoAck && MayMissWhileAsleep(request);
        var isLastAttempt = attempt >= request.MaximumAttempts;
        var appliesNoAck = mayMissWhileAsleep || (isNoAck && isLastAttempt);
        if (!appliesNoAck && _node.Link is null)
        {
            return CompletedTrue;
        }

        // Awaited, while FrameHandler.PostTransmitted posts: the next attempt depends on whether the node was asleep, and
        // the request reads ReadsRouteAfterCompletion when it completes.
        return ApplyTransmitFailureOnDispatchLoopAsync(result, before, request, appliesNoAck, mayMissWhileAsleep, isLastAttempt);
    }

    // A method of its own, so that the closure is allocated only when the failed attempt is applied.
    private async Task<bool> ApplyTransmitFailureOnDispatchLoopAsync(
        SendDataResult result, NodeState before, PendingRequest request, bool appliesNoAck, bool mayMissWhileAsleep, bool isLastAttempt)
    {
        var wasAsleep = false;
        await UpdateStatusAsync(() =>
        {
            var missedWhileAsleep = appliesNoAck && _network.OnNotAcknowledged(_node, before);
            wasAsleep = missedWhileAsleep && mayMissWhileAsleep;
            if (!missedWhileAsleep)
            {
                OnTransmitFailed(request, result, isCommandFailure: isLastAttempt);
            }
        }).ConfigureAwait(false);
        return !wasAsleep;
    }

    // On the dispatch loop: counts a failed attempt, on the last one also the command failure. An attempt without a transmit
    // report, also from a controller that enabled them but sent one too short to read, reads the route after the request.
    private void OnTransmitFailed(PendingRequest request, SendDataResult result, bool isCommandFailure)
    {
        if (_node.Link is { } link)
        {
            link.OnTransmitted(result);
            if (result.Report is null)
            {
                request.ReadsRouteAfterCompletion = true;
            }

            if (isCommandFailure)
            {
                link.OnCommandFailed();
            }
        }
    }

    // Throws after the last attempt; otherwise waits before the next one.
    private async Task HandleNotAcceptedAsync(int notAccepted, PendingRequest request)
    {
        if (notAccepted >= NotAcceptedAttempts)
        {
            throw new ZWaveControllerException($"The Z-Wave controller did not accept SendData to node {_node.Id} in {NotAcceptedAttempts} attempts.");
        }

        // Nothing was transmitted, so a report during the delay must not answer the Get; the next attempt arms it again.
        if (request.Waiter is not null)
        {
            _waiter = null;
        }

        LogRetry("the controller did not accept it", notAccepted, NotAcceptedAttempts);
        await DelayAsync(NotAcceptedDelay, request).ConfigureAwait(false);
    }

    // Throws after the last attempt, whose status change ApplyTransmitFailureAsync applied; otherwise waits before a
    // jammed retry.
    private async Task HandleTransmitFailureAsync(ZWaveTransmitStatus status, int attempt, PendingRequest request)
    {
        if (attempt >= request.MaximumAttempts)
        {
            throw new ZWaveTransmitException(
                status,
                $"Node {_node.Id} did not receive the command: the controller reported {status} for attempt {attempt} of {request.MaximumAttempts}.");
        }

        LogRetry(status, attempt, request.MaximumAttempts);
        if (status == ZWaveTransmitStatus.Fail)
        {
            await DelayAsync(JammedDelay, request).ConfigureAwait(false);
        }
    }

    // Whether a NoAck to the request may mean that the node was asleep; ApplyTransmitFailureAsync then applies its status.
    private bool MayMissWhileAsleep(PendingRequest request) => request.WaitsForWakeUp && _node.ProtocolInfo.CanSleep;

    private static PendingRequest CreateNudge()
    {
        var nudge = new PendingRequest([], 0, 0, CancellationToken.None) { WaitsForWakeUp = false };
        nudge.Complete(null);
        return nudge;
    }

    private async Task UpdateStatusAsync(Action update)
    {
        try
        {
            await _network.InvokeAsync(update).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is ObjectDisposedException or ZWaveConnectionException)
        {
            // The network stopped, so no status is kept any more; the transmission's result still decides the request.
        }
    }

    // Ends early when the caller cancels or the network stops, so that disposal never waits for a retry delay.
    private async Task DelayAsync(TimeSpan delay, PendingRequest request)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(request.CancellationToken, _stopping);
        await Task.Delay(delay, _network.Options.TimeProvider, linked.Token).ConfigureAwait(false);
    }

    private void LogRetry(object reason, int attempt, int maximumAttempts)
    {
        _logger.TryLog(_node.Warnings.TakeLevel(), null, "Retrying a command to node {NodeId} after {Reason} (attempt {Attempt} of {MaximumAttempts}).", _node.Id, reason, attempt, maximumAttempts);
    }
}
