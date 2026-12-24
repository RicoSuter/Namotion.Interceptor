using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Control.Notifications;
using HomeBlaze.Energy.Control.Ownership;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;

namespace HomeBlaze.Energy.Control;

/// <summary>
/// Runs the control of an energy manager from its start to its stop.
/// </summary>
/// <param name="manager">The manager.</param>
/// <param name="applicationLifetime">Tells when the host stops, or null without a host.</param>
/// <param name="logger">The logger of the manager.</param>
internal sealed class ControlWorker(EnergyManager manager, IHostApplicationLifetime? applicationLifetime, ILogger logger)
{
    // A container is killed 10 s after it was asked to stop.
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(8);

    private TaskCompletionSource _change = CreateSignal();

    /// <summary>
    /// Occurs when something has happened while the manager controls loads, on the thread of the control.
    /// </summary>
    public event Action<ControlEvent>? EventOccurred;

    /// <summary>
    /// Occurs after every step, when the state of the manager and its loads is published, on the thread of the control.
    /// </summary>
    public event Action? StepCompleted;

    /// <summary>
    /// Lets the next step begin at once, because something has changed.
    /// </summary>
    public void Notify() => Interlocked.Exchange(ref _change, CreateSignal()).TrySetResult();

    /// <summary>
    /// Runs a step at every interval and after every change, until it is canceled or the host begins to stop. Then it gives all devices back.
    /// </summary>
    /// <param name="cancellationToken">Ends the control, without an exception.</param>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var registry = ManagerRegistry.Get(manager.PathResolver);

        // The host waits for this callback before it stops the first service. It stops all of them at the same time, and a device that has stopped takes
        // no command anymore. Disposed after the run has completed, because this waits for a callback that itself waits for the run.
        await using var registration = (applicationLifetime?.ApplicationStopping ?? CancellationToken.None)
            .Register(() => registry.Shutdown.Stop(StopTimeout))
            .ConfigureAwait(false);
        await registry.Shutdown.RunAsync(token => RunAsync(registry, token), cancellationToken).ConfigureAwait(false);
    }

    private async Task RunAsync(ManagerRegistry registry, CancellationToken cancellationToken)
    {
        // Taken here, because a manager that was removed from the graph has no context anymore when it stops.
        var dataDirectory = ((IInterceptorSubject)manager).Context.TryGetService<IDataDirectoryProvider>()?.DataDirectory;
        var loop = new ControlLoop(manager, registry, dataDirectory, logger, controlEvent => EventOccurred?.Invoke(controlEvent));
        using var notifications = new ManagerNotifications(manager, logger);
        notifications.Follow(this);
        registry.OwnerStopped += Notify;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                // Taken before the step reads the configuration, so that no change is missed.
                var change = Volatile.Read(ref _change).Task;
                RunStep(loop);

                // Without a timer, so that a manager that only simulates does nothing here.
                var interval = loop.IsIdle ? Timeout.InfiniteTimeSpan : ControlLoop.Interval;
                await change.WaitAsync(interval, manager.TimeProvider, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
        finally
        {
            registry.OwnerStopped -= Notify;
            await StopAsync(loop).ConfigureAwait(false);
        }
    }

    private void RunStep(ControlLoop loop)
    {
        try
        {
            loop.Step();
            StepCompleted?.Invoke();
        }
        catch (Exception exception)
        {
            // The devices keep what they have until the next step.
            logger.LogError(exception, "A step of the control of the energy manager {Title} failed.", manager.Title);
        }
    }

    private async Task StopAsync(ControlLoop loop)
    {
        using var timeout = new CancellationTokenSource(StopTimeout, manager.TimeProvider);
        try
        {
            await loop.StopAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The energy manager {Title} could not give back its devices. The next start does it.", manager.Title);
        }
    }

    private static TaskCompletionSource CreateSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
