using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Namotion.ZWave.Network;

/// <summary>
/// Interviews the active nodes: the listening and frequently listening nodes one at a time in node ID order, and each
/// sleeping node at once, its interview waiting for the node's wake-up. A node whose interview stopped because it was dead
/// is interviewed again once it is alive, and a reinterview replaces the node's run. Stops on disposal and when the network
/// stops.
/// </summary>
internal sealed class InterviewScheduler : IAsyncDisposable
{
    private readonly ZWaveNetwork _network;
    private readonly ZWaveController _controller;
    private readonly Channel<InterviewRun> _listening = Channel.CreateUnbounded<InterviewRun>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stopping;
    private readonly CancellationToken _stoppingToken;
    private readonly CancellationTokenRegistration _stoppingRegistration;
    private readonly Lazy<Task> _disposal;

    // Guards the fields below; never held while awaiting, and released before a run is canceled.
    private readonly Lock _lock = new();
    private readonly Dictionary<byte, InterviewRun> _runs = [];
    private readonly Dictionary<byte, List<TaskCompletionSource<ZWaveInterviewOutcome>>> _waiters = [];
    private readonly List<Task> _sleeping = [];
    private bool _isStopped;
    private Task _marking = Task.CompletedTask;

    private Task _listeningLoop = Task.CompletedTask;

    public InterviewScheduler(ZWaveNetwork network, ZWaveController controller)
    {
        _network = network;
        _controller = controller;
        _stopping = CancellationTokenSource.CreateLinkedTokenSource(network.Stopping);
        _stoppingToken = _stopping.Token;
        _stoppingRegistration = _stoppingToken.Register(FailWaiters);
        _disposal = new Lazy<Task>(DisposeCoreAsync);
    }

    /// <summary>
    /// Starts the interviews; call once. The own node and the nodes outside
    /// <see cref="ZWaveControllerOptions.ActiveNodeIds"/> are skipped.
    /// </summary>
    public void Start()
    {
        var nodes = _network.Nodes.Values.Where(_network.IsActive).OrderBy(node => node.Id).ToArray();
        lock (_lock)
        {
            // Queued before the interviews' first work items, so that their progress follows it.
            _marking = MarkScheduledAsync(nodes);
            foreach (var node in nodes)
            {
                Schedule(new InterviewRun(node, null, isReinterview: false, _stoppingToken));
            }
        }

        _listeningLoop = Task.Run(RunListeningLoopAsync, CancellationToken.None);
    }

    /// <summary>
    /// Interviews the active node again from the start, see <see cref="ZWaveNode.ReinterviewAsync"/>: its queued or running
    /// run is canceled, and the new run discards the node's facts once that run ended. A reinterview that has not discarded
    /// the facts yet is joined instead. The task completes when the node's outcome becomes
    /// <see cref="ZWaveInterviewOutcome.Complete"/> or <see cref="ZWaveInterviewOutcome.GivenUp"/>, and faults when the
    /// scheduler stops first.
    /// </summary>
    public Task<ZWaveInterviewOutcome> ReinterviewAsync(ZWaveNode node, CancellationToken cancellationToken)
    {
        var waiter = new TaskCompletionSource<ZWaveInterviewOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenSource? replaced = null;
        lock (_lock)
        {
            if (_isStopped || _stoppingToken.IsCancellationRequested)
            {
                return Task.FromException<ZWaveInterviewOutcome>(_network.CreateStoppedException());
            }

            var latest = _runs.GetValueOrDefault(node.Id);
            if (latest is { IsReinterview: true, HasBegun: false, HasEnded: false })
            {
                latest.Waiters.Add(waiter);
            }
            else
            {
                var run = new InterviewRun(node, latest, isReinterview: true, _stoppingToken);
                run.Waiters.Add(waiter);
                replaced = latest?.RequestCancel();

                // Queued before the run's first work item, so that a node that gave up or is dead shows the queued run.
                _marking = Task.WhenAll(_marking, MarkScheduledAsync([node]));
                Schedule(run);
            }
        }

        replaced?.Cancel();
        return waiter.Task.WaitAsync(cancellationToken);
    }

    /// <summary>On the dispatch loop: a node whose interview stopped because it was dead is interviewed again once alive.</summary>
    public void OnNodeStatusChanged(ZWaveNode node, ZWaveNodeStatus status)
    {
        if (status == ZWaveNodeStatus.Alive && node.State.InterviewProgress == InterviewProgress.Dead)
        {
            Requeue(node);
        }
    }

    /// <summary>On the dispatch loop: completes the waits of the node's reinterviews once it is complete or given up.</summary>
    public void OnInterviewOutcomeChanged(ZWaveNode node, ZWaveInterviewOutcome outcome)
    {
        if (outcome is not (ZWaveInterviewOutcome.Complete or ZWaveInterviewOutcome.GivenUp))
        {
            return;
        }

        List<TaskCompletionSource<ZWaveInterviewOutcome>>? waiters;
        lock (_lock)
        {
            _waiters.Remove(node.Id, out waiters);
        }

        foreach (var waiter in waiters ?? [])
        {
            waiter.TrySetResult(outcome);
        }
    }

    // Under the lock. A sleeping node's run starts at once: it runs until its first await, which queues the work item that
    // keeps the node awake, so a wake-up that arrives later cannot send the node back to sleep before its interview holds it.
    private void Schedule(InterviewRun run)
    {
        _runs[run.Node.Id] = run;
        if (run.Node.ProtocolInfo.CanSleep)
        {
            _sleeping.RemoveAll(task => task.IsCompleted);
            _sleeping.Add(ExecuteAsync(run));
        }
        else
        {
            _listening.Writer.TryWrite(run);
        }
    }

    // Never throws. A complete node stays complete until a reinterview's run begins, so its progress is left as it is.
    private async Task MarkScheduledAsync(ZWaveNode[] nodes)
    {
        try
        {
            await _network.InvokeAsync(() =>
            {
                foreach (var node in nodes)
                {
                    if (node.InterviewStage < ZWaveInterviewStage.Complete)
                    {
                        SetProgress(node, InterviewProgress.Scheduled);
                    }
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
            await foreach (var run in _listening.Reader.ReadAllAsync(_stoppingToken).ConfigureAwait(false))
            {
                await ExecuteAsync(run).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_stoppingToken.IsCancellationRequested)
        {
            // Disposed or disconnected: the next connection interviews again.
        }
    }

    // Never throws. A run whose previous run did not end yet waits for it.
    private async Task ExecuteAsync(InterviewRun run)
    {
        try
        {
            await run.Previous.ConfigureAwait(false);
            run.Token.ThrowIfCancellationRequested();
            if (run.IsReinterview)
            {
                await _network.InvokeAsync(() => Begin(run)).ConfigureAwait(false);
            }

            var result = await new NodeInterview(_network, _controller, run.Node).RunAsync(run.Token).ConfigureAwait(false);
            await _network.InvokeAsync(() => OnInterviewEnded(run, result)).ConfigureAwait(false);
        }
        catch (Exception exception) when (run.Token.IsCancellationRequested || _network.IsStoppedException(exception))
        {
            // Disposed or disconnected, so the next connection interviews again, or replaced by a reinterview, which starts
            // once this run ended.
        }
        catch (Exception exception)
        {
            _network.Logger.TryLog(LogLevel.Error, exception, "The interview of node {NodeId} failed unexpectedly.", run.Node.Id);
            await GiveUpAsync(run).ConfigureAwait(false);
        }
        finally
        {
            lock (_lock)
            {
                run.End();
            }

            run.CompleteEnded();
        }
    }

    // On the dispatch loop, once the node's previous run ended, so that no earlier result is applied afterwards. The progress
    // is set before the stage change is raised, as the outcome derived from the lowered stage and the progress of the
    // previous run would be wrong.
    private void Begin(InterviewRun run)
    {
        var node = run.Node;
        lock (_lock)
        {
            run.HasBegun = true;
            if (!_waiters.TryGetValue(node.Id, out var waiters))
            {
                _waiters[node.Id] = waiters = [];
            }

            waiters.AddRange(run.Waiters);
        }

        var previousStage = node.InterviewStage;
        InterviewReset.Apply(node);
        node.State = node.State with { InterviewProgress = InterviewProgress.Scheduled };
        _network.Logger.TryLog(LogLevel.Information, null, "Node {NodeId} is interviewed again from the start.", node.Id);
        if (previousStage > ZWaveInterviewStage.ProtocolInfo)
        {
            // Raises the outcome change after the stage change.
            _controller.OnInterviewStageChanged(new ZWaveInterviewStageChangedEventArgs(node, ZWaveInterviewStage.ProtocolInfo));
        }

        _controller.UpdateInterviewOutcome(node);
    }

    // Never throws. After an unexpected failure no other result follows, so the node is given up, which also completes the
    // waits of its reinterviews.
    private async Task GiveUpAsync(InterviewRun run)
    {
        try
        {
            await _network.InvokeAsync(() => OnInterviewEnded(run, InterviewResult.GaveUp)).ConfigureAwait(false);
        }
        catch (Exception exception) when (_network.IsStoppedException(exception))
        {
            // Disposed or disconnected: the waits fail with the stopped exception.
        }
    }

    // On the dispatch loop. A node that became alive since its interview found it dead is interviewed again at once, as the
    // status change that would requeue it is already past. The result of a run that a reinterview replaced meanwhile is
    // dropped, as the node's interview is queued again.
    private void OnInterviewEnded(InterviewRun run, InterviewResult result)
    {
        var node = run.Node;
        lock (_lock)
        {
            run.Result = result;
            if (_runs.GetValueOrDefault(node.Id) != run)
            {
                return;
            }
        }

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

    // On the dispatch loop. Only a node that cannot sleep is ever dead, so it goes to the listening queue. A reinterview
    // queued meanwhile is the node's latest run without a dead result, and serves instead.
    private void Requeue(ZWaveNode node)
    {
        lock (_lock)
        {
            var latest = _runs.GetValueOrDefault(node.Id);
            if (_isStopped || latest?.Result != InterviewResult.Dead)
            {
                return;
            }

            Schedule(new InterviewRun(node, latest, isReinterview: false, _stoppingToken));
        }

        SetProgress(node, InterviewProgress.Scheduled);
    }

    // On the dispatch loop.
    private void SetProgress(ZWaveNode node, InterviewProgress progress)
    {
        node.State = node.State with { InterviewProgress = progress };
        _controller.UpdateInterviewOutcome(node);
    }

    // When the scheduler stops: no run is scheduled any more, and every wait of a reinterview fails.
    private void FailWaiters()
    {
        List<TaskCompletionSource<ZWaveInterviewOutcome>> waiters;
        lock (_lock)
        {
            _isStopped = true;
            waiters = [.. _waiters.Values.SelectMany(list => list), .. _runs.Values.SelectMany(run => run.Waiters)];
            _waiters.Clear();
        }

        foreach (var waiter in waiters)
        {
            waiter.TrySetException(_network.CreateStoppedException());
        }
    }

    /// <summary>Cancels the interviews and waits until they ended. Every call returns once they ended.</summary>
    public ValueTask DisposeAsync() => new(_disposal.Value);

    private async Task DisposeCoreAsync()
    {
        _listening.Writer.TryComplete();
        await _stopping.CancelAsync().ConfigureAwait(false);
        await _listeningLoop.ConfigureAwait(false);
        Task[] sleeping;
        Task marking;
        lock (_lock)
        {
            _isStopped = true;
            sleeping = [.. _sleeping];
            marking = _marking;
        }

        await Task.WhenAll(sleeping).ConfigureAwait(false);
        await marking.ConfigureAwait(false);
        await _stoppingRegistration.DisposeAsync().ConfigureAwait(false);
        _stopping.Dispose();
    }
}
