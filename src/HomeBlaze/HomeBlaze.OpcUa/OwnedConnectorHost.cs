using HomeBlaze.Abstractions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.OpcUa;

/// <summary>
/// Runs the one connector a wrapper subject owns, for the duration of the wrapper's own run: it creates
/// and starts the instance when the wrapper starts enabled or is asked to start, and stops and disposes it
/// on a stop request, on a configuration edit and when the wrapper itself stops. It also serializes those
/// paths and the diagnostics updates, and reports the wrapper's status.
/// </summary>
internal sealed class OwnedConnectorHost<TService>
    where TService : class, IHostedService
{
    private const string NotRunningMessage = "Not running in a host, so nothing was started";

    private static readonly TimeSpan DefaultDiagnosticsSampleInterval = TimeSpan.FromSeconds(10);

    private readonly IConnectorOwner<TService> _owner;
    private readonly ILogger _logger;

    /// <summary>
    /// Wakes the run loop for a diagnostics round or a requested start. Never disposed, because an instance
    /// may still signal it while it is being disposed.
    /// </summary>
    private readonly SemaphoreSlim _diagnosticsUpdateRequested = new(0, 1);

    /// <summary>Cached, so that subscribing and unsubscribing allocate no delegate.</summary>
    private readonly Action _requestDiagnosticsUpdate;

    /// <summary>
    /// 1 while a diagnostics round wants <see cref="_gate"/>. Whoever holds the gate when a round finds it
    /// taken requests another round once it releases it, so a change signal that arrives during a start or
    /// a stop is not lost until the next sample.
    /// </summary>
    private int _diagnosticsUpdatePending;

    /// <summary>
    /// Serializes every path that starts, stops or reads the instance or writes the status, the wrapper's
    /// own stop included, so the status each one commits is never overwritten by one that started before
    /// it. A holder releases it promptly once the run is canceled or <see cref="_startInterrupt"/> is: each
    /// wait a start makes observes both, and a stop waits only for the instance's own stop.
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// Canceled when the wrapper's run stops, which ends a start in flight and is what a start reads to
    /// tell whether the wrapper is running at all. Replaced under <see cref="_gate"/> when a run starts,
    /// and null before the first one.
    /// </summary>
    private CancellationTokenSource? _run;

    /// <summary>The running instance, or null. Written only under <see cref="_gate"/>.</summary>
    private TService? _instance;

    /// <summary>
    /// Canceled and replaced by a stop request and a configuration edit before they wait for
    /// <see cref="_gate"/>, which ends every start requested before. A start therefore reads the token
    /// before it reads whether it is still wanted. Never disposed, as a start may still link to it.
    /// </summary>
    private CancellationTokenSource _startInterrupt = new();

    /// <summary>1 while the run loop is asked to start an instance.</summary>
    private int _startRequested;

    /// <summary>
    /// Holds startup completion open from the wrapper's start until the run loop has started the instance.
    /// </summary>
    private IDisposable[] _startupDeferrals = [];

    public OwnedConnectorHost(IConnectorOwner<TService> owner, ILogger logger)
    {
        _owner = owner;
        _logger = logger;
        _requestDiagnosticsUpdate = RequestDiagnosticsUpdate;
    }

    /// <summary>
    /// How often the diagnostics that raise no change signal, such as the throughput rates and the counts,
    /// are read. Set before the wrapper's run starts.
    /// </summary>
    public TimeSpan DiagnosticsSampleInterval { get; set; } = DefaultDiagnosticsSampleInterval;

    /// <summary>The running instance, or null. Test only.</summary>
    internal TService? Current => Volatile.Read(ref _instance);

    /// <summary>
    /// Begins the wrapper's run and, when the wrapper is enabled, requests the run loop to start the
    /// instance. Called from the wrapper's own StartAsync ahead of the base call, which schedules that loop.
    /// Returns without waiting for the start, so a stop of the wrapper is never queued behind it, while a
    /// startup completion wait still covers it.
    /// </summary>
    public async Task StartRunAsync(CancellationToken cancellationToken)
    {
        if (!await TryEnterGateAsync(cancellationToken))
        {
            return;
        }

        try
        {
            // A connector a start published after a stop past its deadline gave up on the gate.
            await StopInstanceAsync(CancellationToken.None);

            // Disposed here rather than in StopRunAsync, where a second stop's Cancel would throw.
            _run?.Dispose();
            Volatile.Write(ref _run, new CancellationTokenSource());

            ReleaseStartupDeferrals();
            if (_owner.IsEnabled)
            {
                _startupDeferrals = _owner.Context.GetServices<IStartupCompletion>()
                    .Select(completion => completion.Defer())
                    .ToArray();
                RequestStart();
            }
        }
        finally
        {
            ReleaseGate();
        }
    }

    /// <summary>
    /// The wrapper's own background loop, which starts the instance when asked to and publishes the running
    /// instance's diagnostics when the instance signals a change and otherwise every
    /// <see cref="DiagnosticsSampleInterval"/>.
    /// </summary>
    public async Task RunAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await TryStartRequestedAsync(stoppingToken);
                TryApplyDiagnostics();
                await _diagnosticsUpdateRequested.WaitAsync(DiagnosticsSampleInterval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// The wrapper's own stop: ends the run, runs <paramref name="stopExecution"/>, the base stop that
    /// waits for the run loop, then stops and disposes the instance and reports the wrapper stopped.
    /// </summary>
    public async Task StopRunAsync(Func<CancellationToken, Task> stopExecution, CancellationToken cancellationToken)
    {
        // Before the gate, so a start holding it abandons its waits and releases it.
        Volatile.Read(ref _run)?.Cancel();
        await stopExecution(cancellationToken);
        ReleaseStartupDeferrals();

        // Here rather than at the end of the run loop: a stop that lands before the loop was scheduled
        // cancels it without running it.
        if (!await TryEnterGateAsync(cancellationToken))
        {
            // Past the caller's deadline the holder is left to finish on its own: a start ends without an
            // instance once it sees the run canceled, and a stop ends stopped.
            return;
        }

        try
        {
            await StopInstanceAsync(cancellationToken);
            _owner.DropInstanceState();
            ReportStopped();
        }
        finally
        {
            ReleaseGate();
        }
    }

    /// <summary>
    /// Applies a configuration edit by ending a start in progress, stopping the instance and, while the
    /// wrapper is enabled and runs, requesting the run loop to start a new one from the edited configuration.
    /// </summary>
    /// <remarks>
    /// Never starts inline: a storage applies an edited file on its worker, and a start may have to write
    /// the configuration through that same worker.
    /// </remarks>
    public async Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        InterruptStarts();
        if (!await TryEnterGateAsync(cancellationToken))
        {
            // The interrupted start is still wanted.
            RequestStart();
            return;
        }

        try
        {
            await StopAndReportAsync(cancellationToken);

            // Read under the gate the stop above holds: a stop request that lands after this read then
            // ends the requested start, instead of being undone by it.
            if (_owner.IsEnabled && _run is { IsCancellationRequested: false })
            {
                RequestStart();
            }
        }
        finally
        {
            ReleaseGate();
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // Read before the gate, so a stop requested from here on ends this start.
        var interrupt = Volatile.Read(ref _startInterrupt).Token;
        if (!await TryEnterGateAsync(cancellationToken))
        {
            return;
        }

        try
        {
            await StartInstanceAsync(cancellationToken, interrupt);
        }
        finally
        {
            ReleaseGate();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        InterruptStarts();
        if (!await TryEnterGateAsync(cancellationToken))
        {
            return;
        }

        try
        {
            await StopAndReportAsync(cancellationToken);
        }
        finally
        {
            ReleaseGate();
        }
    }

    /// <summary>
    /// Stops the running instance, if any, and reports the wrapper stopped. Must be called with
    /// <see cref="_gate"/> held.
    /// </summary>
    private async Task StopAndReportAsync(CancellationToken cancellationToken)
    {
        if (_instance is not null)
        {
            CommitStatus(ServiceStatus.Stopping, message: null);
            await StopInstanceAsync(cancellationToken);
            _logger.LogInformation("{Service} stopped", _owner.LogName);
        }

        // Also with nothing running: a wrapper whose start failed sits at Error, and a stop is what
        // takes it out of there.
        _owner.DropInstanceState();
        ReportStopped();
    }

    /// <summary>Creates and starts an instance, unless one is running. Must be called with <see cref="_gate"/> held.</summary>
    private async Task StartInstanceAsync(CancellationToken cancellationToken, CancellationToken interrupt)
    {
        if (_instance is not null)
        {
            return;
        }

        if (_run is not { IsCancellationRequested: false } run)
        {
            CommitStatus(ServiceStatus.Error, NotRunningMessage);
            _logger.LogWarning(
                "{Service} for {Target} was not started: the subject is not running in a host.",
                _owner.LogName, _owner.LogTarget);
            return;
        }

        if (interrupt.IsCancellationRequested)
        {
            return;
        }

        CommitStatus(ServiceStatus.Starting, message: null);

        if (_owner.GetConfigurationError() is { } configurationError)
        {
            CommitStatus(ServiceStatus.Error, configurationError);
            return;
        }

        using var startCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, run.Token, interrupt);
        var instance = default(TService);
        try
        {
            if (await _owner.WaitUntilStartableAsync(startCancellation.Token) && !startCancellation.IsCancellationRequested)
            {
                instance = _owner.CreateInstance();
                _owner.GetDiagnostics(instance).Changed += _requestDiagnosticsUpdate;
                if (!startCancellation.IsCancellationRequested)
                {
                    // The run's token rather than the caller's: the instance links its own lifetime to it.
                    await instance.StartAsync(run.Token);
                }
            }
        }
        catch (OperationCanceledException) when (startCancellation.IsCancellationRequested)
        {
            // Abandoned below, like a start that sees the cancellation between two steps.
        }
        catch (Exception exception)
        {
            await AbandonStartAsync(instance, ServiceStatus.Error, exception.Message);
            _logger.LogError(exception, "Failed to start {Service} for {Target}", _owner.LogName, _owner.LogTarget);
            return;
        }

        if (instance is null || startCancellation.IsCancellationRequested)
        {
            // A start whose instance is published after the wrapper's stop began would outlive the run.
            await AbandonStartAsync(instance, ServiceStatus.Stopped, message: null);
            return;
        }

        Volatile.Write(ref _instance, instance);
        CommitStatus(ServiceStatus.Running, message: null);

        // After Running, because the status message follows the diagnostics only while Running.
        _owner.ApplyDiagnostics(instance);
        _logger.LogInformation("{Service} started for {Target}", _owner.LogName, _owner.LogTarget);
    }

    /// <summary>Performs a start requested with <see cref="RequestStart"/>. Never throws.</summary>
    private async Task TryStartRequestedAsync(CancellationToken stoppingToken)
    {
        if (Interlocked.Exchange(ref _startRequested, 0) == 0)
        {
            return;
        }

        var interrupt = Volatile.Read(ref _startInterrupt).Token;
        if (!await TryEnterGateAsync(stoppingToken))
        {
            return;
        }

        try
        {
            if (_owner.IsEnabled)
            {
                await StartInstanceAsync(stoppingToken, interrupt);
            }
        }
        catch (Exception exception)
        {
            // A failing status write; the loop has to survive it.
            _logger.LogError(exception, "Failed to start {Service} for {Target}", _owner.LogName, _owner.LogTarget);
        }
        finally
        {
            // An interrupted start that was requested again keeps startup completion open.
            if (Volatile.Read(ref _startRequested) == 0)
            {
                ReleaseStartupDeferrals();
            }

            ReleaseGate();
        }
    }

    private void RequestStart()
    {
        Interlocked.Exchange(ref _startRequested, 1);
        RequestDiagnosticsUpdate();
    }

    private void InterruptStarts()
    {
        Interlocked.Exchange(ref _startInterrupt, new CancellationTokenSource()).Cancel();
    }

    private void ReleaseStartupDeferrals()
    {
        foreach (var deferral in Interlocked.Exchange(ref _startupDeferrals, []))
        {
            deferral.Dispose();
        }
    }

    /// <summary>
    /// Stops and disposes an instance that was never published, drops what it published and reports
    /// <paramref name="status"/>.
    /// </summary>
    private async Task AbandonStartAsync(TService? instance, ServiceStatus status, string? message)
    {
        if (instance is not null)
        {
            await StopAndDisposeAsync(instance, CancellationToken.None);
        }

        _owner.DropInstanceState();
        CommitStatus(status, message);
        _owner.ResetDiagnostics();
    }

    /// <summary>Stops and disposes the running instance, if any. Must be called with <see cref="_gate"/> held.</summary>
    private async Task StopInstanceAsync(CancellationToken cancellationToken)
    {
        if (_instance is not { } instance)
        {
            return;
        }

        Volatile.Write(ref _instance, null);
        await StopAndDisposeAsync(instance, cancellationToken);
    }

    /// <summary>
    /// Stops and disposes <paramref name="instance"/>. A canceled token cuts the instance's own stop short;
    /// the dispose still runs. Never throws.
    /// </summary>
    private async Task StopAndDisposeAsync(TService instance, CancellationToken cancellationToken)
    {
        try
        {
            await instance.StopAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The caller's deadline, not a failure of the instance.
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to stop {Service}", _owner.LogName);
        }

        _owner.GetDiagnostics(instance).Changed -= _requestDiagnosticsUpdate;

        try
        {
            if (instance is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync();
            }
            else if (instance is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to dispose {Service}", _owner.LogName);
        }
    }

    private void ReportStopped()
    {
        CommitStatus(ServiceStatus.Stopped, message: null);
        _owner.ResetDiagnostics();
    }

    /// <summary>
    /// Publishes the running instance's diagnostics from the run loop. Leaves the round to the holder
    /// rather than waiting when a start or a stop holds the gate, so the loop never stands in the way of
    /// the stop that cancels it. Ungated, a round preempted after reading the instance would publish its
    /// numbers over the reset of a stop that completed meanwhile.
    /// </summary>
    private void TryApplyDiagnostics()
    {
        // Interlocked on both sides, as in ReleaseGate: a plain store here could be ordered after the
        // gate read below, and a holder releasing in between would then miss the round.
        Interlocked.Exchange(ref _diagnosticsUpdatePending, 1);
        if (!_gate.Wait(0))
        {
            return;
        }

        try
        {
            Volatile.Write(ref _diagnosticsUpdatePending, 0);
            if (_instance is { } instance)
            {
                _owner.ApplyDiagnostics(instance);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Releases <see cref="_gate"/>, and requests the diagnostics round that found it taken meanwhile.
    /// </summary>
    private void ReleaseGate()
    {
        _gate.Release();
        if (Interlocked.Exchange(ref _diagnosticsUpdatePending, 0) == 1)
        {
            RequestDiagnosticsUpdate();
        }
    }

    /// <summary>
    /// Wakes the run loop. Runs on whichever thread raised the change signal, so it must not block.
    /// </summary>
    private void RequestDiagnosticsUpdate()
    {
        if (_diagnosticsUpdateRequested.CurrentCount > 0)
        {
            return;
        }

        try
        {
            _diagnosticsUpdateRequested.Release();
        }
        catch (SemaphoreFullException)
        {
            // Requested by another signal since the check, and that request covers this one.
        }
    }

    private void CommitStatus(ServiceStatus status, string? message)
    {
        if (status is ServiceStatus.Error)
        {
            // Status first when moving to Error, message first when moving away from it, so an error's text
            // is never readable beside a status from before or after it.
            _owner.Status = status;
            _owner.StatusMessage = message;
        }
        else
        {
            _owner.StatusMessage = message;
            _owner.Status = status;
        }
    }

    /// <summary>
    /// Takes the gate. Returns false when the caller's token was canceled before it could, in which case
    /// the caller holds nothing, must not release it and must report nothing. A free gate is taken even
    /// with a canceled token, so a stop past its deadline still stops the instance when nothing is in the
    /// way.
    /// </summary>
    private async Task<bool> TryEnterGateAsync(CancellationToken cancellationToken)
    {
        if (_gate.Wait(0))
        {
            return true;
        }

        try
        {
            await _gate.WaitAsync(cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
