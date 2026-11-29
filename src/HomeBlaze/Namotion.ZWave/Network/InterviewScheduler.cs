using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Namotion.ZWave.Network;

/// <summary>
/// Interviews the active nodes: the listening and frequently listening nodes one at a time in node ID order, and each
/// sleeping node at once, its interview waiting for the node's wake-up. A node whose interview stopped because it was dead
/// is interviewed again once it is alive. Stops on disposal and when the network stops.
/// </summary>
internal sealed class InterviewScheduler : IAsyncDisposable
{
    private readonly ZWaveNetwork _network;
    private readonly ZWaveController _controller;
    private readonly Channel<ZWaveNode> _listening = Channel.CreateUnbounded<ZWaveNode>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stopping;
    private readonly CancellationToken _stoppingToken;
    private readonly List<Task> _sleeping = [];
    private readonly Lazy<Task> _disposal;
    private Task _listeningLoop = Task.CompletedTask;
    private Task _marking = Task.CompletedTask;

    public InterviewScheduler(ZWaveNetwork network, ZWaveController controller)
    {
        _network = network;
        _controller = controller;
        _stopping = CancellationTokenSource.CreateLinkedTokenSource(network.Stopping);
        _stoppingToken = _stopping.Token;
        _disposal = new Lazy<Task>(DisposeCoreAsync);
    }

    /// <summary>
    /// Starts the interviews; call once. The own node and the nodes outside
    /// <see cref="ZWaveControllerOptions.ActiveNodeIds"/> are skipped.
    /// </summary>
    public void Start()
    {
        var nodes = _network.Nodes.Values.Where(_network.IsActive).OrderBy(node => node.Id).ToArray();

        // Queued before the interviews' first work items, so that their progress follows it.
        _marking = MarkScheduledAsync(nodes);
        foreach (var node in nodes)
        {
            if (node.ProtocolInfo.CanSleep)
            {
                // Not through Task.Run: the interview queues its keep-awake before it first yields, so a wake-up that
                // arrives after this method returned cannot send the node back to sleep before its interview holds it.
                _sleeping.Add(InterviewAsync(node));
            }
            else
            {
                _listening.Writer.TryWrite(node);
            }
        }

        _listeningLoop = Task.Run(RunListeningLoopAsync, CancellationToken.None);
    }

    /// <summary>On the dispatch loop: a node whose interview stopped because it was dead is interviewed again once alive.</summary>
    public void OnNodeStatusChanged(ZWaveNode node, ZWaveNodeStatus status)
    {
        if (status == ZWaveNodeStatus.Alive && node.State.InterviewProgress == InterviewProgress.Dead)
        {
            Requeue(node);
        }
    }

    // Never throws.
    private async Task MarkScheduledAsync(ZWaveNode[] nodes)
    {
        try
        {
            await _network.InvokeAsync(() =>
            {
                foreach (var node in nodes)
                {
                    SetProgress(node, InterviewProgress.Scheduled);
                }
            }).ConfigureAwait(false);
        }
        catch (Exception exception) when (_network.IsStoppedException(exception))
        {
            // Disposed or disconnected: the next connection interviews again.
        }
    }

    private async Task RunListeningLoopAsync()
    {
        try
        {
            await foreach (var node in _listening.Reader.ReadAllAsync(_stoppingToken).ConfigureAwait(false))
            {
                await InterviewAsync(node).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_stoppingToken.IsCancellationRequested)
        {
            // Disposed or disconnected: the next connection interviews again.
        }
    }

    // Never throws.
    private async Task InterviewAsync(ZWaveNode node)
    {
        try
        {
            var result = await new NodeInterview(_network, _controller, node).RunAsync(_stoppingToken).ConfigureAwait(false);
            await _network.InvokeAsync(() => OnInterviewEnded(node, result)).ConfigureAwait(false);
        }
        catch (Exception exception) when (_stoppingToken.IsCancellationRequested || _network.IsStoppedException(exception))
        {
            // Disposed or disconnected: the next connection interviews again.
        }
        catch (Exception exception)
        {
            _network.Logger.TryLog(LogLevel.Error, exception, "The interview of node {NodeId} failed unexpectedly.", node.Id);
        }
    }

    // On the dispatch loop. A node that became alive since its interview found it dead is interviewed again at once, as the
    // status change that would requeue it is already past.
    private void OnInterviewEnded(ZWaveNode node, InterviewResult result)
    {
        if (result == InterviewResult.Dead && node.Status != ZWaveNodeStatus.Dead)
        {
            Requeue(node);
            return;
        }

        SetProgress(node, result switch
        {
            InterviewResult.Complete => InterviewProgress.Complete,
            InterviewResult.Dead => InterviewProgress.Dead,
            _ => InterviewProgress.GaveUp
        });
    }

    // On the dispatch loop. Only a node that cannot sleep is ever dead, so it goes to the listening queue.
    private void Requeue(ZWaveNode node)
    {
        SetProgress(node, InterviewProgress.Scheduled);
        _listening.Writer.TryWrite(node);
    }

    // On the dispatch loop.
    private void SetProgress(ZWaveNode node, InterviewProgress progress)
    {
        node.State = node.State with { InterviewProgress = progress };
        _controller.UpdateInterviewOutcome(node);
    }

    /// <summary>Cancels the interviews and waits until they ended. Every call returns once they ended.</summary>
    public ValueTask DisposeAsync() => new(_disposal.Value);

    private async Task DisposeCoreAsync()
    {
        _listening.Writer.TryComplete();
        await _stopping.CancelAsync().ConfigureAwait(false);
        await _listeningLoop.ConfigureAwait(false);
        await Task.WhenAll(_sleeping).ConfigureAwait(false);
        await _marking.ConfigureAwait(false);
        _stopping.Dispose();
    }
}
