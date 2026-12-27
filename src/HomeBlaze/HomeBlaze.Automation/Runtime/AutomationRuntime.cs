using HomeBlaze.Abstractions;
using HomeBlaze.Automation.Persistence;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;

namespace HomeBlaze.Automation.Runtime;

/// <summary>
/// The worker of one automation. Callbacks on writing threads only enqueue: property and graph changes from
/// <see cref="AutomationChangeReceiver"/> and ticks from <see cref="WakeTimer"/>. The worker processes one input at a time
/// with <see cref="AutomationEngine"/>, so no rule runs inside a property setter, and sets the timer after each input to
/// when the engine is due next. The worker first gets the data folder of the automation, which keeps its checkpoint.
/// </summary>
internal sealed class AutomationRuntime
{
    /// <summary>How long a stop waits for the worker to end before it abandons the worker.</summary>
    public static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(10);

    private readonly Automation _automation;
    private readonly ILogger _logger;
    private readonly AutomationStateKeeper _keeper;
    private readonly AutomationInputQueue _queue = new();
    private readonly AutomationEngine _engine;
    private readonly AutomationChangeReceiver _changes;
    private readonly GraphRoutes _routes;
    private int _isTickPending;
    private WakeTimer? _wakeTimer;

    /// <summary>Creates the worker of the automation, which keeps no checkpoint until it got the data folder.</summary>
    public AutomationRuntime(Automation automation, ILogger logger)
    {
        _automation = automation;
        _logger = logger;
        _keeper = new AutomationStateKeeper(new AutomationCheckpointStore(null));
        _changes = new AutomationChangeReceiver(_queue);
        _routes = new GraphRoutes(automation, _changes);
        _engine = new AutomationEngine(automation, _queue, _keeper, logger, _changes, _routes);
    }

    // White-box test hook: the graph routes of the stored resolutions.
    internal GraphRoutes Routes => _routes;

    // Keeps the token sources out of the automation, which is at the coupling limit of the analyzer.
    /// <summary>Runs the stop with a token that is canceled with <paramref name="cancellationToken"/> or after <see cref="StopTimeout"/>.</summary>
    public static async Task WaitForStopAsync(Func<CancellationToken, Task> stop, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(StopTimeout, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        await stop(linked.Token);
    }

    /// <summary>
    /// Abandons a worker that did not end when the automation stopped: from now on it changes neither the automation, its
    /// rules nor the checkpoint file, and the rules show that the automation stopped.
    /// </summary>
    public void Abandon()
    {
        _engine.Abandon();
        _keeper.Abandon();
    }

    /// <summary>Has the triggers that the next configuration subscribes handle the events received from now on; called before the configuration version changes.</summary>
    public void MarkConfigurationRequested() => _queue.MarkConfigurationRequested();

    public void RequestConfiguration() => _queue.TryEnqueue(ConfigurationChangedInput.Instance);

    /// <summary>The receiver of the property changes of the automation.</summary>
    internal AutomationChangeReceiver Changes => _changes;

    // White-box test hook: the engine of the rules.
    internal AutomationEngine Engine => _engine;

    /// <summary>Queues a reset; false when the queue is full or closed, or the reset continues a feedback chain beyond the limit.</summary>
    public bool RequestReset()
    {
        return _queue.TryEnqueue(new ResetStateInput(AutomationInputQueue.CausedChainDepth));
    }

    /// <summary>
    /// Completes once the worker processed every input queued so far and set its timer for them; the worker changes nothing
    /// after it completed a flush until it takes the next input.
    /// </summary>
    public Task FlushAsync()
    {
        var flush = FlushInput.Create();
        return _queue.EnqueueFlush(flush) ? flush.Completion.Task : Task.CompletedTask;
    }

    /// <summary>Refuses later inputs and completes the flushes still queued, since nothing is processed anymore.</summary>
    public void Close()
    {
        foreach (var input in _queue.Close())
        {
            if (input is FlushInput flush)
            {
                flush.Completion.TrySetResult();
            }
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var context = ((IInterceptorSubject)_automation).Context;
        using var registration = _changes.Register(_automation.ChangeDispatcher, context);
        try
        {
            await UseDataDirectoryAsync(cancellationToken);
            _engine.Start();
            RecordPathRoute();
            _routes.Publish();
            _engine.RefreshRuleStatuses();
            using var wakeTimer = new WakeTimer(_automation.TimeProvider, EnqueueTick);
            _wakeTimer = wakeTimer;
            ScheduleWake();
            while (!cancellationToken.IsCancellationRequested)
            {
                var input = await _queue.ReadAsync(cancellationToken);
                if (input is FlushInput flush)
                {
                    CompleteOrRequeue(flush);
                    continue;
                }

                await HandleAsync(input, cancellationToken);
                ScheduleWake();
            }
        }
        finally
        {
            try
            {
                _engine.End();
            }
            finally
            {
                Close();
            }
        }
    }

    private async Task HandleAsync(AutomationInput input, CancellationToken cancellationToken)
    {
        ClearPendingFlag(input);
        using var run = AutomationInputQueue.EnterRun(input.ChainDepth);
        try
        {
            _engine.ApplyConfigurationIfChanged();
            await RouteAsync(input, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _engine.ReportUnexpectedError(exception);
        }

        _routes.Publish();
        try
        {
            _engine.RefreshRuleStatuses();
        }
        catch (Exception exception)
        {
            _engine.ReportUnexpectedError(exception);
        }
    }

    private Task RouteAsync(AutomationInput input, CancellationToken cancellationToken)
    {
        switch (input)
        {
            case ResynchronizeInput resynchronize:
                return ResynchronizeAsync(resynchronize, cancellationToken);
            case ResetStateInput:
                _engine.ResetState();
                return Task.CompletedTask;
            case GraphChangedInput:
                RecordPathRoute();
                break;
        }

        return _engine.HandleAsync(input, cancellationToken);
    }

    // The runs that make up for inputs the full queue dropped continue the chain of those inputs, so that an overload does
    // not restart a chain at depth 0.
    private async Task ResynchronizeAsync(ResynchronizeInput input, CancellationToken cancellationToken)
    {
        var dropped = _queue.TakeDroppedInputs(input);
        if (dropped.HasGraphChange)
        {
            RecordPathRoute();
        }

        using var run = AutomationInputQueue.EnterRun(dropped.OverloadDepth);
        await _engine.ResynchronizeAsync(dropped, cancellationToken);
    }

    // A relative path resolves only while the automation is in the graph, which its own route does not record: the route
    // of the path of the automation does, so that a graph change that detaches or attaches it or an ancestor reaches it.
    private void RecordPathRoute()
    {
        _automation.PathResolver.GetPath(_automation, PathStyle.Canonical, _routes.BeginRoute());
        _routes.EndRoute(_routes.AutomationPath);
    }

    // Requested at every start rather than kept: the folder has one owner instance at a time, and this one may have been
    // detached since its last start.
    private async Task UseDataDirectoryAsync(CancellationToken cancellationToken)
    {
        var directory = await _automation.GetDataDirectoryAsync(cancellationToken);
        if (directory is null)
        {
            _logger.LogWarning("The automation {Automation} has no subject data folders in its context, so its state is not kept across restarts.", _automation.Title);
        }

        _keeper.UseStore(AutomationCheckpointStore.InDirectory(directory));
    }

    private void CompleteOrRequeue(FlushInput flush)
    {
        if (_queue.HasWork && _queue.EnqueueFlush(flush))
        {
            return;
        }

        flush.Completion.TrySetResult();
    }

    private void ClearPendingFlag(AutomationInput input)
    {
        // A full fence, as for the graph change: with a plain store, a timer that fires while the store is still buffered
        // finds the flag set and queues no tick, while this tick reads the clock from before the instant it was due.
        if (input is TickInput)
        {
            Interlocked.Exchange(ref _isTickPending, 0);
        }
        else if (input is GraphChangedInput)
        {
            _routes.BeginResolving();
            _changes.OnGraphChangeTaken();
        }
    }

    private void EnqueueTick()
    {
        if (Interlocked.Exchange(ref _isTickPending, 1) == 0 && !_queue.TryEnqueue(TickInput.Instance))
        {
            Volatile.Write(ref _isTickPending, 0);
        }
    }

    private void ScheduleWake()
    {
        var now = _automation.TimeProvider.GetUtcNow();
        _wakeTimer?.Schedule(_engine.GetNextDueAt(now), now);
    }
}
