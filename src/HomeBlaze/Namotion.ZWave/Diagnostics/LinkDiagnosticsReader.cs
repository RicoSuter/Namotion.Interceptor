using System.Runtime.InteropServices;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Diagnostics;

/// <summary>
/// Reads the routes (GetPriorityRoute) and neighbors (GetRoutingInfo) of the nodes from the controller's memory, one
/// request at a time in the driver's diagnostic lane, so nothing is sent to the nodes. The requests of a node that waits
/// for its read are merged, and the nodes are read in the order of their first request. A function the controller does
/// not list is skipped; one that times out, is refused or answers something invalid is not sent again in this connection.
/// </summary>
internal sealed class LinkDiagnosticsReader
{
    private readonly ZWaveNetwork _network;
    private readonly Lock _lock = new();
    private readonly Channel<ZWaveNode> _order = Channel.CreateUnbounded<ZWaveNode>(new UnboundedChannelOptions { SingleReader = true });

    // The reads that wait per node, under the lock; a node is in the order channel exactly while it is in here. Keyed by the
    // node, not its ID, so that a request of a new node with a removed node's ID is never read into the removed node.
    private readonly Dictionary<ZWaveNode, PendingReads> _pending = [];

    // Read and written only by the worker once Start started it.
    private bool _readsRoutes;
    private bool _readsNeighbors;

    // Set under the lock once the worker ended; a request from then on releases its waiter at once with it.
    private ReadOutcome? _stopOutcome;
    private volatile Task _worker = Task.CompletedTask;

    public LinkDiagnosticsReader(ZWaveNetwork network)
    {
        _network = network;
        var capabilities = network.Info.SerialApiCapabilities;
        _readsRoutes = capabilities.Supports(FunctionId.GetPriorityRoute);
        _readsNeighbors = capabilities.Supports(FunctionId.GetRoutingInfo);
    }

    /// <summary>Completes once the worker ended, which it does when the network stopped; never faults.</summary>
    public Task Completion => _worker;

    /// <summary>
    /// Logs a function the controller does not list, requests the route and the neighbors of every node but the controller's
    /// own, in node ID order, and starts the worker; call once, after the nodes were initialized.
    /// </summary>
    public void Start()
    {
        if (!_readsRoutes)
        {
            _network.Logger.TryLog(LogLevel.Information, null, "The Z-Wave controller does not list GetPriorityRoute (0x92), so routes are not read in this connection.");
        }

        if (!_readsNeighbors)
        {
            _network.Logger.TryLog(LogLevel.Information, null, "The Z-Wave controller does not list GetRoutingInfo (0x80), so neighbors are not read in this connection.");
        }

        foreach (var node in _network.Nodes.Values.OrderBy(node => node.Id))
        {
            if (node.Id != _network.OwnNodeId)
            {
                RequestAll(node);
            }
        }

        _worker = Task.Run(RunAsync, CancellationToken.None);
    }

    /// <summary>Requests a read of the node's route; merged into a read of the node that waits already.</summary>
    public void RequestRoute(ZWaveNode node) => Request(node, LinkReads.Route, waiter: null);

    /// <summary>Requests a read of the node's route and neighbors; merged into a read of the node that waits already.</summary>
    public void RequestAll(ZWaveNode node) => Request(node, LinkReads.All, waiter: null);

    /// <summary>
    /// Reads the node's route and neighbors; completes when both were read or skipped, with true when at least one of them
    /// was read and false when both were skipped. Canceling stops waiting, the reads still run.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="InvalidOperationException">The reads of this connection stopped after an unexpected error.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public async Task<bool> ReadAsync(ZWaveNode node, CancellationToken cancellationToken)
    {
        var waiter = new TaskCompletionSource<ReadOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        Request(node, LinkReads.All, waiter);
        var outcome = await waiter.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (outcome is ReadOutcome.Read or ReadOutcome.Skipped)
        {
            return outcome == ReadOutcome.Read;
        }

        if (outcome == ReadOutcome.Failed && !_network.Stopping.IsCancellationRequested)
        {
            throw new InvalidOperationException("The Z-Wave link diagnostics reads stopped after an unexpected error, which was logged; they are not read again in this connection.");
        }

        throw _network.CreateStoppedException();
    }

    private void Request(ZWaveNode node, LinkReads reads, TaskCompletionSource<ReadOutcome>? waiter)
    {
        lock (_lock)
        {
            if (_stopOutcome is { } stopOutcome)
            {
                waiter?.TrySetResult(stopOutcome);
                return;
            }

            ref var pending = ref CollectionsMarshal.GetValueRefOrAddDefault(_pending, node, out var exists);
            pending.Reads |= reads;
            if (waiter is not null)
            {
                (pending.Waiters ??= []).Add(waiter);
            }

            if (!exists)
            {
                _order.Writer.TryWrite(node);
            }
        }
    }

    private async Task RunAsync()
    {
        var stopping = _network.Stopping;
        var outcome = ReadOutcome.Stopped;
        try
        {
            while (await _order.Reader.WaitToReadAsync(stopping).ConfigureAwait(false))
            {
                while (_order.Reader.TryRead(out var node))
                {
                    await ProcessAsync(node, stopping).ConfigureAwait(false);
                }
            }
        }
        catch (Exception exception) when (_network.IsStoppedException(exception))
        {
            // The network stopped; the waiters are released below.
        }
        catch (Exception exception)
        {
            _network.Logger.TryLog(LogLevel.Error, exception, "Reading the Z-Wave link diagnostics failed unexpectedly; they are not read in this connection.");
            outcome = ReadOutcome.Failed;
        }
        finally
        {
            List<PendingReads> left;
            lock (_lock)
            {
                _stopOutcome = outcome;
                left = [.. _pending.Values];
                _pending.Clear();
            }

            foreach (var pending in left)
            {
                Complete(pending.Waiters, outcome);
            }
        }
    }

    // Takes the node's pending reads, runs them and releases their waiters, also when the reads throw: they are no longer
    // in the pending reads, which the worker releases when it ends.
    private async Task ProcessAsync(ZWaveNode node, CancellationToken stopping)
    {
        PendingReads pending;
        lock (_lock)
        {
            _pending.Remove(node, out pending);
        }

        var outcome = ReadOutcome.Failed;
        try
        {
            var hasRead = await ReadPendingAsync(node, pending.Reads, stopping).ConfigureAwait(false);
            if (hasRead && pending.Waiters is not null)
            {
                // Runs after the coalesced LinkStatisticsChanged the reads queued, so that a waiter sees its handlers' work.
                await _network.InvokeAsync(static () => { }).ConfigureAwait(false);
            }

            outcome = hasRead ? ReadOutcome.Read : ReadOutcome.Skipped;
        }
        catch (Exception exception) when (_network.IsStoppedException(exception))
        {
            outcome = ReadOutcome.Stopped;
            throw;
        }
        finally
        {
            Complete(pending.Waiters, outcome);
        }
    }

    // Returns whether at least one of the reads was taken into the node's statistics. Throws when the network stopped, and
    // otherwise only for an unexpected error.
    private async Task<bool> ReadPendingAsync(ZWaveNode node, LinkReads reads, CancellationToken stopping)
    {
        var hasRead = false;
        if ((reads & LinkReads.Route) != 0 && _readsRoutes)
        {
            hasRead = await ReadRouteAsync(node, stopping).ConfigureAwait(false);
        }

        if ((reads & LinkReads.Neighbors) != 0 && _readsNeighbors)
        {
            hasRead |= await ReadNeighborsAsync(node, stopping).ConfigureAwait(false);
        }

        return hasRead;
    }

    // Returns false when the function was disabled instead.
    private async Task<bool> ReadRouteAsync(ZWaveNode node, CancellationToken stopping)
    {
        var payload = await TrySendAsync(FunctionId.GetPriorityRoute, LinkDiagnosticsFrames.GetPriorityRouteRequest(node.Id), stopping).ConfigureAwait(false);
        if (payload is null)
        {
            return false;
        }

        if (!LinkDiagnosticsFrames.TryParsePriorityRoute(payload, node.Id, out var route))
        {
            Disable(FunctionId.GetPriorityRoute, null);
            return false;
        }

        var time = _network.Options.TimeProvider.GetUtcNow();
        var link = node.Link!;
        await _network.InvokeAsync(() => link.OnRouteRead(route, time)).ConfigureAwait(false);
        return true;
    }

    // Returns false when the function was disabled instead.
    private async Task<bool> ReadNeighborsAsync(ZWaveNode node, CancellationToken stopping)
    {
        var payload = await TrySendAsync(FunctionId.GetRoutingInfo, LinkDiagnosticsFrames.GetRoutingInfoRequest(node.Id), stopping).ConfigureAwait(false);
        if (payload is null)
        {
            return false;
        }

        if (!LinkDiagnosticsFrames.TryParseNeighbors(payload, out var neighbors))
        {
            Disable(FunctionId.GetRoutingInfo, null);
            return false;
        }

        var time = _network.Options.TimeProvider.GetUtcNow();
        var link = node.Link!;
        await _network.InvokeAsync(() => link.OnNeighborsRead(neighbors, time)).ConfigureAwait(false);
        return true;
    }

    // Returns null, and disables the function, when the controller did not answer in time or refused the request.
    private async Task<byte[]?> TrySendAsync(byte function, byte[] request, CancellationToken stopping)
    {
        try
        {
            return (await _network.Driver.SendDiagnosticRequestAsync(function, request, stopping).ConfigureAwait(false)).Payload;
        }
        catch (Exception exception) when (exception is ZWaveTimeoutException or ZWaveControllerException)
        {
            Disable(function, exception);
            return null;
        }
    }

    private void Disable(byte function, Exception? exception)
    {
        if (function == FunctionId.GetPriorityRoute)
        {
            _readsRoutes = false;
            _network.Logger.TryLog(LogLevel.Information, exception, "The Z-Wave controller did not answer GetPriorityRoute (0x92) in time, refused it or answered something invalid, so routes are not read in this connection.");
        }
        else
        {
            _readsNeighbors = false;
            _network.Logger.TryLog(LogLevel.Information, exception, "The Z-Wave controller did not answer GetRoutingInfo (0x80) in time, refused it or answered something invalid, so neighbors are not read in this connection.");
        }
    }

    private static void Complete(List<TaskCompletionSource<ReadOutcome>>? waiters, ReadOutcome outcome)
    {
        if (waiters is null)
        {
            return;
        }

        foreach (var waiter in waiters)
        {
            waiter.TrySetResult(outcome);
        }
    }

    [Flags]
    private enum LinkReads : byte
    {
        Route = 1,
        Neighbors = 2,
        All = Route | Neighbors
    }

    // How a waiter completes: at least one read was done, both were skipped, the network stopped, or the reads stopped
    // after an unexpected error.
    private enum ReadOutcome : byte
    {
        Read,
        Skipped,
        Stopped,
        Failed
    }

    private struct PendingReads
    {
        public LinkReads Reads;
        public List<TaskCompletionSource<ReadOutcome>>? Waiters;
    }
}
