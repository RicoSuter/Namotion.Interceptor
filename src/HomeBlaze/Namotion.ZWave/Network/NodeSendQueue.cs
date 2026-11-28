using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>
/// The requests of one node, written one at a time in their order, with the retries and status changes of SendData and the
/// wait for the report of a Get.
/// </summary>
internal sealed class NodeSendQueue
{
    private const int NotAcceptedAttempts = 3;
    private static readonly TimeSpan NotAcceptedDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan JammedDelay = TimeSpan.FromMilliseconds(1000);

    private readonly ZWaveNetwork _network;
    private readonly ZWaveNode _node;
    private readonly ILogger _logger;
    private readonly Channel<PendingRequest> _requests = Channel.CreateUnbounded<PendingRequest>(new UnboundedChannelOptions { SingleReader = true });
    private volatile Task _pump = Task.CompletedTask;

    // The waiter of the request in process; one at a time, as the queue processes one request at a time.
    private volatile ReportWaiter? _waiter;

    public NodeSendQueue(ZWaveNetwork network, ZWaveNode node)
    {
        _network = network;
        _node = node;
        _logger = network.Logger;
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

    /// <summary>Queues No Operation with ACK only and one attempt, and returns whether the node acknowledged it.</summary>
    public async Task<bool> PingAsync(CancellationToken cancellationToken)
    {
        try
        {
            await EnqueueAsync(new PendingRequest([(byte)ZWaveCommandClassId.NoOperation], CommandEncoding.PingTransmitOptions, 1, cancellationToken)).ConfigureAwait(false);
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

    // Once the queue was completed or the network stopped, the request fails with the network's stopped exception.
    private Task<IZWaveCommand?> EnqueueAsync(PendingRequest request)
    {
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
        var stopping = _network.Stopping;
        try
        {
            await foreach (var request in _requests.Reader.ReadAllAsync(stopping).ConfigureAwait(false))
            {
                if (!request.IsCompleted)
                {
                    await ProcessAsync(request, stopping).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // Stopped; the requests left are failed below.
        }
        finally
        {
            // Completed first, so that a request queued from here on fails in EnqueueAsync instead of staying unread.
            _requests.Writer.TryComplete();
            var stopped = _network.CreateStoppedException();
            while (_requests.Reader.TryRead(out var request))
            {
                request.Fail(stopped);
            }
        }
    }

    // Completes the request in every case; it never throws.
    private async Task ProcessAsync(PendingRequest request, CancellationToken stopping)
    {
        // Before the first attempt, so that a report that arrives before the transmit report still counts.
        _waiter = request.Waiter;
        try
        {
            await SendWithRetriesAsync(request, stopping).ConfigureAwait(false);
            var report = request.Waiter is { } waiter && !request.IsCompleted
                ? await WaitForReportAsync(request, waiter, stopping).ConfigureAwait(false)
                : null;
            request.Complete(report);
        }
        catch (OperationCanceledException) when (request.CancellationToken.IsCancellationRequested)
        {
            // The caller canceled; its task is already canceled. In flight, the driver still consumes the callback.
        }
        catch (Exception exception)
        {
            // The driver throws ObjectDisposedException once disposed, and a retry delay ends when the network stops.
            request.Fail(exception is ObjectDisposedException or OperationCanceledException ? _network.CreateStoppedException() : exception);
        }
        finally
        {
            _waiter = null;
        }
    }

    // Ends early when the caller cancels or the network stops, so that disposal never waits for a report.
    private async Task<IZWaveCommand?> WaitForReportAsync(PendingRequest request, ReportWaiter waiter, CancellationToken stopping)
    {
        var options = _network.Options;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(request.CancellationToken, stopping);
        try
        {
            return await waiter.Report.WaitAsync(options.ReportTimeout, options.TimeProvider, linked.Token).ConfigureAwait(false);
        }
        catch (TimeoutException) when (!waiter.Report.IsCompleted)
        {
            if (request.ReturnsNullOnTimeout)
            {
                return null;
            }

            throw new ZWaveTimeoutException($"Node {_node.Id} endpoint {waiter.Endpoint} did not answer {waiter.Description} within {options.ReportTimeout.TotalSeconds} s.");
        }
    }

    // Returns once the node acknowledged the command, or when the caller canceled before the next attempt.
    private async Task SendWithRetriesAsync(PendingRequest request, CancellationToken stopping)
    {
        var attempt = 0;
        var notAccepted = 0;
        while (!request.IsCompleted)
        {
            // Captured per attempt, so that a status decided from this attempt is dropped when the node sent a frame meanwhile.
            var sequence = _node.State.ActivitySequence;
            var result = await _network.Driver.SendDataAsync(_node.Id, request.Command, request.TransmitOptions, request.CancellationToken).ConfigureAwait(false);
            if (!result.IsAccepted)
            {
                await HandleNotAcceptedAsync(++notAccepted, request.CancellationToken, stopping).ConfigureAwait(false);
            }
            else if (result.TransmitStatus == ZWaveTransmitStatus.Ok)
            {
                // Awaited, so that the next request of this node sees the new status.
                await UpdateStatusAsync(() => _network.OnTransmitted(_node)).ConfigureAwait(false);
                return;
            }
            else
            {
                await HandleTransmitFailureAsync(result.TransmitStatus, ++attempt, sequence, request, stopping).ConfigureAwait(false);
            }
        }
    }

    // Throws after the last attempt; otherwise waits before the next one.
    private async Task HandleNotAcceptedAsync(int notAccepted, CancellationToken cancellationToken, CancellationToken stopping)
    {
        if (notAccepted >= NotAcceptedAttempts)
        {
            throw new ZWaveControllerException($"The Z-Wave controller did not accept SendData to node {_node.Id} in {NotAcceptedAttempts} attempts.");
        }

        LogRetry("the controller did not accept it", notAccepted, NotAcceptedAttempts);
        await DelayAsync(NotAcceptedDelay, cancellationToken, stopping).ConfigureAwait(false);
    }

    // Throws after the last attempt, when a NoAck also changes the node's status; otherwise waits before a jammed retry.
    private async Task HandleTransmitFailureAsync(ZWaveTransmitStatus status, int attempt, long sequence, PendingRequest request, CancellationToken stopping)
    {
        if (attempt >= request.MaximumAttempts)
        {
            if (status == ZWaveTransmitStatus.NoAck)
            {
                await UpdateStatusAsync(() => _network.OnNotAcknowledged(_node, sequence)).ConfigureAwait(false);
            }

            throw new ZWaveTransmitException(
                status,
                $"Node {_node.Id} did not receive the command: the controller reported {status} for attempt {attempt} of {request.MaximumAttempts}.");
        }

        LogRetry(status, attempt, request.MaximumAttempts);
        if (status == ZWaveTransmitStatus.Fail)
        {
            await DelayAsync(JammedDelay, request.CancellationToken, stopping).ConfigureAwait(false);
        }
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
    private async Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken, CancellationToken stopping)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stopping);
        await Task.Delay(delay, _network.Options.TimeProvider, linked.Token).ConfigureAwait(false);
    }

    private void LogRetry(object reason, int attempt, int maximumAttempts)
    {
        var level = _node.Warnings.TryTake() ? LogLevel.Warning : LogLevel.Debug;
        _logger.TryLog(level, null, "Retrying a command to node {NodeId} after {Reason} (attempt {Attempt} of {MaximumAttempts}).", _node.Id, reason, attempt, maximumAttempts);
    }
}
