using System.Runtime.ExceptionServices;
using System.Threading.Tasks.Dataflow;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace Namotion.Interceptor.Hosting;

[RunsAfter(typeof(ContextInheritanceHandler))]
internal class HostedServiceHandler : IHostedLifecycleService, ILifecycleHandler, IDisposable
{
    private ILogger? _logger;

    private Task? _executeTask;
    private CancellationTokenSource? _stoppingCts;

    private readonly Func<ILogger?> _loggerResolver;
    private readonly BufferBlock<(HostedServiceStartDeferral? StartDeferral, Task Ready, Func<CancellationToken, Task> Execute)> _actions = new();
    private readonly Dictionary<IHostedService, CancellationTokenSource> _deferredStarts = [];
    private bool _isStopping;
    private bool IsStopping => _isStopping || _stoppingCts?.IsCancellationRequested == true;
    private readonly HashSet<IHostedService> _hostedServices = [];
    private IHostedService[]? _stopSnapshot;
    private IHostedLifecycleService? _runningStartService;
    private Task? _runningStart;
    private Task? _chainedStopping;
    private readonly AsyncLocal<HostedServiceStartDeferral?> _startDeferral = new();

    internal HostedServiceStartDeferral DeferStarts() => new(_startDeferral);

    public HostedServiceHandler(Func<ILogger?> loggerResolver)
    {
        _loggerResolver = loggerResolver;
    }

    public void HandleLifecycleChange(SubjectLifecycleChange change)
    {
        _logger ??= _loggerResolver();

        if (change.IsContextAttach)
        {
            if (change.Subject is IHostedService hostedService)
            {
                AttachHostedService(hostedService, change.Subject.Context);
            }

            foreach (var hostedService2 in change.Subject.GetAttachedHostedServices())
            {
                AttachHostedService(hostedService2, change.Subject.Context);
            }
        }
        else if (change.IsContextDetach)
        {
            if (change.Subject is IHostedService hostedService)
            {
                DetachHostedService(hostedService);
            }

            foreach (var attachedHostedService in change.Subject.GetAttachedHostedServices())
            {
                // Stopped by this handler rather than one looked up through the subject's context:
                // ContextInheritanceHandler runs first and may already have removed the fallback
                // contexts that lookup goes through.
                if (InterceptorHostingExtensions.RemoveAttachedHostedService(change.Subject, attachedHostedService))
                {
                    DetachHostedService(attachedHostedService);
                }
            }
        }
    }

    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_executeTask is not null)
        {
            return _executeTask.IsCompleted ? _executeTask : Task.CompletedTask;
        }
        
        _stoppingCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _executeTask = ExecuteAsync(_stoppingCts.Token);
        return _executeTask.IsCompleted ? _executeTask : Task.CompletedTask;
    }

    private async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The long-lived action loop must not inherit the start deferral in which the host was started.
        _startDeferral.Value = null;
        _logger ??= _loggerResolver();

        var pending = new List<(HostedServiceStartDeferral? StartDeferral, Task Ready, Func<CancellationToken, Task> Execute)>();
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var readyIndex = pending.FindIndex(action => action.StartDeferral?.IsReady == true || action.Ready.IsCompleted);
                    if (readyIndex >= 0)
                    {
                        // A start deferral may release while the scan is in progress. Recheck earlier
                        // entries so starts released together retain attachment order.
                        if (readyIndex > 0)
                        {
                            readyIndex = pending.FindIndex(action => action.StartDeferral?.IsReady == true || action.Ready.IsCompleted);
                        }
                        var action = pending[readyIndex];
                        pending.RemoveAt(readyIndex);
                        await action.Execute(stoppingToken);
                    }
                    else if (pending.Count == 0)
                    {
                        var action = await _actions.ReceiveAsync(stoppingToken);
                        if (action.StartDeferral?.IsReady == true || action.Ready.IsCompleted)
                        {
                            await action.Execute(stoppingToken);
                        }
                        else
                        {
                            pending.Add(action);
                        }
                    }
                    else if (_actions.TryReceive(out var action))
                    {
                        pending.Add(action);
                    }
                    else
                    {
                        // Start deferral readiness must not occupy the consumer: unrelated starts and stops
                        // can be queued while configuration waits for those services.
                        using var wakeCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                        await Task.WhenAny(pending.Select(action => action.Ready)
                            .Append(_actions.OutputAvailableAsync(wakeCancellation.Token)));
                        await wakeCancellation.CancelAsync();
                    }
                }
                catch (Exception exception)
                {
                    if (exception is not OperationCanceledException)
                    {
                        _logger?.LogError(exception, "Failed to execute hosted service action.");
                    }
                }
            }
        }
        finally
        {
            lock (_hostedServices)
            {
                _isStopping = true;
            }
            while (_actions.TryReceive(out var action))
            {
                pending.Add(action);
            }

            foreach (var action in pending)
            {
                // Cancel starts, but still stop detached services omitted from the shutdown snapshot.
                await action.Execute(new CancellationToken(true));
            }
        }
    }

    public async Task StoppingAsync(CancellationToken cancellationToken)
    {
        if (_executeTask == null)
        {
            return;
        }

        IHostedService[] services;
        IHostedLifecycleService? runningStartService = null;
        Task? runningStart = null;
        lock (_hostedServices)
        {
            // A repeated host stop finds the snapshot of the first one and runs no hook again.
            if (_stopSnapshot is not null)
            {
                return;
            }

            // Refuses attaches and detaches without canceling _stoppingCts: BackgroundService.StartAsync
            // links the start token into ExecuteAsync, so canceling it here would stop every service
            // before its StoppingAsync.
            _isStopping = true;
            services = _stopSnapshot = [.. _hostedServices];
            if (_runningStartService is not null && _hostedServices.Contains(_runningStartService))
            {
                runningStartService = _runningStartService;
                runningStart = _runningStart;
            }
        }

        if (runningStartService is not null)
        {
            // Not awaited here: the start may wait for its token, which StopAsync cancels before it awaits this chain.
            var chainedStopping = RunLifecycleHookAsync(runningStartService, runningStart,
                nameof(IHostedLifecycleService.StoppingAsync), static (service, token) => service.StoppingAsync(token),
                cancellationToken);
            lock (_hostedServices)
            {
                _chainedStopping = chainedStopping;
            }
        }

        await RunLifecycleHooksAsync(services, runningStartService,
            nameof(IHostedLifecycleService.StoppingAsync), static (service, token) => service.StoppingAsync(token),
            cancellationToken);
    }

    public async Task StoppedAsync(CancellationToken cancellationToken)
    {
        IHostedService[]? services;
        lock (_hostedServices)
        {
            // Swapped rather than cleared, so a repeated host stop finds a snapshot and runs no hook again.
            services = _stopSnapshot;
            if (services is not null)
            {
                _stopSnapshot = [];
            }
        }

        if (services is not null)
        {
            await RunLifecycleHooksAsync(services, null,
                nameof(IHostedLifecycleService.StoppedAsync), static (service, token) => service.StoppedAsync(token),
                cancellationToken);
        }
    }

    /// <summary>
    /// Runs <paramref name="hook"/> of every lifecycle service in <paramref name="services"/> except
    /// <paramref name="excludedService"/> concurrently, and returns once all completed or
    /// <paramref name="cancellationToken"/> is canceled.
    /// </summary>
    private async Task RunLifecycleHooksAsync(
        IHostedService[] services, IHostedService? excludedService,
        string hookName, Func<IHostedLifecycleService, CancellationToken, Task> hook, CancellationToken cancellationToken)
    {
        List<Task>? hooks = null;
        foreach (var service in services)
        {
            if (service is IHostedLifecycleService lifecycleService && !ReferenceEquals(service, excludedService))
            {
                (hooks ??= []).Add(RunLifecycleHookAsync(lifecycleService, null, hookName, hook, cancellationToken));
            }
        }

        if (hooks is not null)
        {
            await Task.WhenAll(hooks)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    // Logs its own failure, so a hook abandoned at the token still logs a later fault.
    private async Task RunLifecycleHookAsync(
        IHostedLifecycleService service, Task? precedingStart,
        string hookName, Func<IHostedLifecycleService, CancellationToken, Task> hook, CancellationToken cancellationToken)
    {
        try
        {
            if (precedingStart is not null)
            {
                await precedingStart;

                // Past the token StopAsync no longer waits for this hook and may already have stopped the service.
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
            }

            await hook(service, cancellationToken);
        }
        catch (Exception exception)
        {
            if (!IsCanceledBy(exception, cancellationToken))
            {
                _logger?.LogError(exception, "Failed to run {Hook} of hosted service {Service}.", hookName, service.ToString());
            }
        }
    }

    // A cancellation that the token did not cause, such as a client timeout, is a failure.
    private static bool IsCanceledBy(Exception exception, CancellationToken cancellationToken)
        => exception is OperationCanceledException && cancellationToken.IsCancellationRequested;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_executeTask == null)
        {
            return;
        }

        lock (_hostedServices)
        {
            _isStopping = true;
        }

        try
        {
            if (_stoppingCts is not null)
            {
                await _stoppingCts.CancelAsync();
            }
            
            IHostedService[] started;
            Task? chainedStopping;
            lock (_hostedServices)
            {
                // Include deferred services: shutdown owns their cleanup once detach is refused.
                // StoppingAsync's snapshot still holds, since attaches and detaches are refused from then on.
                started = _hostedServices.Count > 0 ? (_stopSnapshot ??= [.. _hostedServices]) : [];
                chainedStopping = _chainedStopping;
                _chainedStopping = null;

                _hostedServices.Clear();
            }

            // Awaited after the cancellation above has ended the start it waits for, and before any service stops.
            if (chainedStopping is not null)
            {
                await chainedStopping
                    .WaitAsync(cancellationToken)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            // Async methods run synchronously until their first await; invoke them outside the lock.
            await Task.WhenAll(started.Select(async hostedService =>
            {
                try
                {
                    _logger?.LogInformation("Stopping hosted service {Service}.", hostedService.ToString());
                    await hostedService.StopAsync(cancellationToken);
                }
                catch (Exception exception)
                {
                    if (exception is not OperationCanceledException)
                    {
                        _logger?.LogError(exception, "Failed to stop hosted service {Service}.", hostedService.ToString());
                    }
                }
            }));
        }
        finally
        {
            await _executeTask
                .WaitAsync(cancellationToken)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
    
    internal void AttachHostedService(IHostedService hostedService, IInterceptorSubjectContext context)
    {
        lock (_hostedServices)
        {
            if (!IsStopping && _hostedServices.Add(hostedService))
            {
                // Starting is queued, not inline, so the service is NOT running when this returns.
                // Anything that treats "the graph has finished starting" as a completion point would
                // otherwise reach it while this start is still on its way in - concretely, a source
                // attached here would not yet have registered with its SourceMonitor, and a
                // synchronization wait would complete against a tree that is not synchronized.
                // Startup completion is deferred HERE, synchronously, rather than inside the queued
                // action, so there is no window between the attach and the deferral in which
                // completion can fire.
                // They are released once the start has actually run (see PostStartService).
                //
                // A nested attach composes: a service that attaches children during its own
                // StartAsync defers completion for them before its own deferral is released, so the count never
                // reaches zero in between.
                PostStartService(hostedService, null, DeferStartupCompletion(context));
            }
        }
    }

    /// <summary>
    /// Defers startup completion on every startup completion reachable from <paramref name="context"/>.
    /// </summary>
    /// <remarks>
    /// Empty for an application that configures no startup completion (no source monitoring, for
    /// example), which is the common case and costs one empty-array check per attach.
    /// </remarks>
    private static IDisposable[] DeferStartupCompletion(IInterceptorSubjectContext context)
    {
        var startupCompletions = context.GetServices<IStartupCompletion>();
        if (startupCompletions.IsEmpty)
        {
            return [];
        }

        var completionDeferrals = new IDisposable[startupCompletions.Length];
        for (var index = 0; index < startupCompletions.Length; index++)
        {
            completionDeferrals[index] = startupCompletions[index].Defer();
        }

        return completionDeferrals;
    }

    internal void DetachHostedService(IHostedService hostedService)
    {
        lock (_hostedServices)
        {
            // Shutdown owns the stop once cancellation begins, including during its callbacks.
            if (!IsStopping && _hostedServices.Remove(hostedService))
            {
                PostStopService(hostedService, null);
            }
        }
    }

    internal async Task AttachHostedServiceAsync(
        IHostedService hostedService, IInterceptorSubjectContext context, CancellationToken cancellationToken)
    {
        // Inline caller continuations could block the action loop.
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_hostedServices)
        {
            if (IsStopping)
            {
                tcs.TrySetCanceled();
            }
            else if (_hostedServices.Add(hostedService))
            {
                // Deferred here too, even though this overload's caller awaits the start: the caller
                // being blocked does not block the startup-completion gate, so without a deferral
                // ApplicationStarted can fire, drop the count to zero and let a wait complete
                // vacuously while this start is still sitting in the queue.
                PostStartService(hostedService, tcs, DeferStartupCompletion(context));
            }
            else
            {
                tcs.TrySetResult(); // Already attached
            }
        }

        await tcs.Task.WaitAsync(cancellationToken);
    }
    
    internal async Task DetachHostedServiceAsync(IHostedService hostedService, CancellationToken cancellationToken)
    {
        // See AttachHostedServiceAsync for why the continuations must not run inline.
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_hostedServices)
        {
            if (IsStopping)
            {
                tcs.TrySetCanceled();
            }
            else if (_hostedServices.Remove(hostedService))
            {
                PostStopService(hostedService, tcs);
            }
            else
            {
                tcs.TrySetResult(); // Already removed
            }
        }

        await tcs.Task.WaitAsync(cancellationToken);
    }

    private void PostStartService(
        IHostedService hostedService, TaskCompletionSource? tcs, IDisposable[]? completionDeferrals = null)
    {
        // The action loop has a different execution flow from the code constructing the subject.
        var startDeferral = _startDeferral.Value;
        var cancellation = startDeferral is null ? null : new CancellationTokenSource();
        if (cancellation is not null)
        {
            _deferredStarts.Add(hostedService, cancellation);
        }
        var readiness = startDeferral?.WaitAsync(cancellation!.Token) ?? Task.CompletedTask;
        _actions.Post((startDeferral, readiness, async token =>
        {
            var lifecycleService = hostedService as IHostedLifecycleService;
            TaskCompletionSource? runningStart = null;
            try
            {
                token.ThrowIfCancellationRequested();
                if (cancellation is not null)
                {
                    await readiness.ConfigureAwait(false);
                }

                lock (_hostedServices)
                {
                    token.ThrowIfCancellationRequested();
                    if (cancellation is not null)
                    {
                        cancellation.Token.ThrowIfCancellationRequested();
                        RemoveDeferredStart(hostedService, cancellation);
                    }

                    // Checked and recorded in one critical section, so the stopping phase either refuses this
                    // start or finds it running and chains the service's StoppingAsync after it.
                    if (IsStopping)
                    {
                        throw new OperationCanceledException();
                    }

                    if (lifecycleService is not null)
                    {
                        // Asynchronous continuations, so a chained StoppingAsync never runs on the action loop.
                        runningStart = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        _runningStartService = lifecycleService;
                        _runningStart = runningStart.Task;
                    }
                }

                _logger?.LogInformation("Starting attached hosted service {Service}.", hostedService.ToString());
                if (lifecycleService is not null)
                {
                    await lifecycleService.StartingAsync(token);
                    await hostedService.StartAsync(token);
                    await lifecycleService.StartedAsync(token);
                }
                else
                {
                    await hostedService.StartAsync(token);
                }

                tcs?.TrySetResult();
            }
            catch (OperationCanceledException exception)
            {
                tcs?.TrySetCanceled(exception.CancellationToken);
            }
            catch (Exception ex)
            {
                if (tcs is null)
                {
                    _logger?.LogError(ex, "Failed to start attached hosted service {Service}.", hostedService.ToString());
                }
                else
                {
                    tcs.TrySetException(ex);
                }
            }
            finally
            {
                if (runningStart is not null)
                {
                    lock (_hostedServices)
                    {
                        _runningStartService = null;
                        _runningStart = null;
                    }

                    runningStart.SetResult();
                }

                if (cancellation is not null)
                {
                    lock (_hostedServices)
                    {
                        // Serialize disposal with detach cancellation and startup admission.
                        RemoveDeferredStart(hostedService, cancellation);
                        cancellation.Cancel();
                        cancellation.Dispose();
                    }
                }
                // In a finally, so a start that throws or is cancelled releases its deferrals too.
                // Leaking a deferral would block every synchronization wait on the tree forever - a
                // hang rather than a wrong answer, which is the safer direction, but still a hang.
                if (completionDeferrals is not null)
                {
                    foreach (var completionDeferral in completionDeferrals)
                    {
                        try
                        {
                            completionDeferral.Dispose();
                        }
                        catch (Exception releaseException)
                        {
                            // One deferral throwing must not strand the others: a leaked deferral blocks
                            // every wait on that tree forever. Logged rather than swallowed, since
                            // this used to surface through the action loop.
                            _logger?.LogError(
                                releaseException, "Releasing a completion deferral threw and was ignored.");
                        }
                    }
                }
            }
        }));
    }

    // Caller holds _hostedServices. Preserve any newer start installed by a detach and reattach.
    private void RemoveDeferredStart(IHostedService hostedService, CancellationTokenSource cancellation)
    {
        if (_deferredStarts.TryGetValue(hostedService, out var current) && ReferenceEquals(current, cancellation))
        {
            _deferredStarts.Remove(hostedService);
        }
    }

    private void PostStopService(IHostedService hostedService, TaskCompletionSource? tcs)
    {
        if (_deferredStarts.Remove(hostedService, out var deferredStart))
        {
            deferredStart.Cancel();
        }

        if (IsStopping)
        {
            tcs?.TrySetCanceled();
            return;
        }

        _actions.Post((null, Task.CompletedTask, async token =>
        {
            try
            {
                // Cancellation skips the legacy delay, but must still reach the detached service's stop.
                await Task.Delay(50, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

                _logger?.LogInformation("Stopping detached hosted service {Service}.", hostedService.ToString());
                if (hostedService is IHostedLifecycleService lifecycleService)
                {
                    await StopLifecycleServiceAsync(lifecycleService, token);
                }
                else
                {
                    await hostedService.StopAsync(token);
                }

                tcs?.TrySetResult();
            }
            catch (OperationCanceledException exception)
            {
                tcs?.TrySetCanceled(exception.CancellationToken);
            }
            catch (Exception ex)
            {
                if (tcs is null)
                {
                    _logger?.LogError(ex, "Failed to stop detached hosted service {Service}.", hostedService.ToString());
                }
                else
                {
                    tcs.TrySetException(ex);
                }
            }
        }));
    }

    /// <summary>
    /// Runs all three stop phases; throws the first exception and logs the others.
    /// </summary>
    private async Task StopLifecycleServiceAsync(IHostedLifecycleService service, CancellationToken cancellationToken)
    {
        Exception? firstException = null;
        try
        {
            await service.StoppingAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            firstException = exception;
        }

        try
        {
            await service.StopAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            firstException = KeepFirstException(firstException, exception, service, cancellationToken);
        }

        try
        {
            await service.StoppedAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            firstException = KeepFirstException(firstException, exception, service, cancellationToken);
        }

        if (firstException is not null)
        {
            ExceptionDispatchInfo.Throw(firstException);
        }
    }

    private Exception KeepFirstException(
        Exception? firstException, Exception exception, IHostedService service, CancellationToken cancellationToken)
    {
        if (firstException is null)
        {
            return exception;
        }

        if (!IsCanceledBy(exception, cancellationToken))
        {
            _logger?.LogError(exception, "Failed to stop detached hosted service {Service}.", service.ToString());
        }

        return firstException;
    }

    public void Dispose()
    {
        lock (_hostedServices)
        {
            _isStopping = true;
        }
        _stoppingCts?.Cancel();
    }
}
