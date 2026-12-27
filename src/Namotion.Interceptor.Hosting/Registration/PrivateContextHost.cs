using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Hosting.Handler;
using Namotion.Interceptor.Tracking.Lifecycle;
using Namotion.Interceptor.Tracking;

namespace Namotion.Interceptor.Hosting.Registration;

/// <summary>
/// Runs one subject in a private context, with property tracking, lifecycle, a hosting handler
/// nothing else shares and whatever <see cref="IPrivateContextConfigurator.ConfigureContext"/> adds.
/// Stopping or disposing it stops and disposes what it started and detaches the subject from the
/// private context, so the subject and its children are plain data again.
/// </summary>
internal sealed class PrivateContextHost
{
    private readonly HostedServiceHandler _handler = new();
    private readonly ILogger? _logger;

    private IInterceptorSubject? _subject;
    private IInterceptorSubjectContext? _context;
    private TaskCompletionSource? _stop;

    internal PrivateContextHost(IServiceProvider serviceProvider)
    {
        _handler.SetServiceProvider(serviceProvider);
        _logger = serviceProvider.GetService<ILogger<HostedServiceHandler>>();
        if (_logger is not null)
        {
            _handler.SetLogger(_logger);
        }
    }

    /// <summary>
    /// Attaches <paramref name="subjectToAttach"/> to the private context when given, else uses the
    /// subject <see cref="Attach"/> attached. Then opens the handler and waits for the subject's own
    /// start when it is a hosted service, and for its activated service's start when it has one. On
    /// any failure, stops the host before rethrowing, so no half started subject is left behind. The token bounds that teardown as well, so a cancellation tears
    /// down without waiting for a start that is still running.
    /// </summary>
    internal async Task StartAsync(IInterceptorSubject? subjectToAttach, CancellationToken cancellationToken)
    {
        try
        {
            if (subjectToAttach is not null)
            {
                Attach(subjectToAttach);
            }

            var subject = _subject ?? throw new InvalidOperationException("No subject is attached to the private context host.");
            _handler.OpenGate();

            if (subject is IHostedService)
            {
                await _handler.WaitForStartAsync(subject, cancellationToken).ConfigureAwait(false);
            }

            await subject.ActivateHostedServiceAsync(_handler.ServiceProvider, _handler, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // The caller's token, so a stop that hangs cannot hold a host start past its own deadline,
            // and an already canceled one makes the drain give up at once rather than wait for a start
            // that has not returned. Bounded as a disposal is as well, because a host start without a
            // StartupTimeout passes a token that never cancels. The stop queued behind that start still
            // stops and disposes the instance once the start returns.
            using var teardown = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            teardown.CancelAfter(HostedServiceHandler.DisposeStopTimeout);
            try
            {
                await StopAsync(teardown.Token).ConfigureAwait(false);
            }
            catch (Exception teardownException)
            {
                // Reported rather than thrown: the start's exception is the one the caller acts on.
                _logger?.LogError(teardownException, "Stopping the private context host after a failed start threw.");
            }

            throw;
        }
    }

    /// <summary>
    /// Builds the private context and attaches the subject to it. Throws when the subject is already
    /// in a tracked graph, hosting or not: when its context reaches a lifecycle, or when a lifecycle
    /// elsewhere holds a reference to it. A second lifecycle over one subject double counts its
    /// references, and a second hosting handler claims its services.
    /// </summary>
    internal void Attach(IInterceptorSubject subject)
    {
        // The reference count catches a graph whose lifecycle the subject's own context does not reach,
        // because nothing there passed its context down.
        if (subject.GetReferenceCount() > 0 || !subject.Context.GetServices<LifecycleInterceptor>().IsEmpty)
        {
            throw new InvalidOperationException(
                $"Subject {subject} is already in a tracked graph, and a second lifecycle or hosting handler over one subject double counts its references and claims its services. Let a context with WithHostedServices() run it instead, or remove it from that graph before starting it here.");
        }

        // Assigned only past the check, so the teardown of a refused start leaves the other host's
        // subject alone.
        _subject = subject;

        // Complete before the subject joins: a lifecycle handler added afterwards never sees the
        // attach of the subjects already in the graph.
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking();

        (subject as IPrivateContextConfigurator)?.ConfigureContext(context);
        if (context.TryGetService<HostedServiceHandler>() is not null)
        {
            throw new InvalidOperationException(
                $"{nameof(IPrivateContextConfigurator.ConfigureContext)} of {subject} added hosting to the context it runs in alone, which already gets its own.");
        }

        context.AddService(_handler);
        _context = context;
        subject.Context.AddFallbackContext(context);
    }

    /// <summary>
    /// Runs the stopping phase of the handler, which calls <c>StoppingAsync</c> of every service it runs while every
    /// service still runs, unless the host is already stopping. <see cref="StopAsync"/> runs the rest.
    /// </summary>
    public Task StoppingAsync(CancellationToken cancellationToken)
        => Volatile.Read(ref _stop) is null ? _handler.StoppingAsync(cancellationToken) : Task.CompletedTask;

    /// <summary>
    /// Stops and disposes everything the host started, then detaches the subject from the private
    /// context. Later calls return the first call's task and ignore their token.
    /// </summary>
    /// <remarks>
    /// The token bounds the wait for the services to stop. Once it expires the task still completes
    /// successfully, and a service still stopping keeps running unobserved. Awaiting this from a hosted
    /// service's own stop path, or from the unwinding of its <c>ExecuteAsync</c>, waits on itself:
    /// docs/hosting.md#do-not-detach-from-your-own-stop-path.
    /// </remarks>
    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _stop) is { } existing)
        {
            return existing.Task;
        }

        var stop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _stop, stop, null) is { } winner)
        {
            return winner.Task;
        }

        // Published before the teardown runs, so a concurrent or re-entrant caller gets this same task
        // rather than starting a second teardown.
        _ = CompleteStopAsync(stop, cancellationToken);
        return stop.Task;
    }

    private async Task CompleteStopAsync(TaskCompletionSource stop, CancellationToken cancellationToken)
    {
        var core = StopCoreAsync(cancellationToken);
        await core.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        stop.SetFromTask(core);
    }

    private async Task StopCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            // The handler is one-shot: its drain is terminal, so a restart builds a new host.
            await _handler.StopAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (_context is not null)
            {
                _subject?.Context.RemoveFallbackContext(_context);
            }
        }
    }
}
