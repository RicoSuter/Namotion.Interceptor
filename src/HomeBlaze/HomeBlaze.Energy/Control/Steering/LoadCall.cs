using HomeBlaze.Energy.Control.Saving;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Control.Steering;

/// <summary>
/// One call that brings a device to a setpoint. It runs in the background, so that a slow device never holds up the control or another device.
/// </summary>
internal sealed class LoadCall : IDisposable
{
    // Longer than a library needs that waits for a running request and then sends two commands.
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan CancellationTime = TimeSpan.FromSeconds(30);

    private readonly CancellationTokenSource _cancellation = new();
    private readonly ISteeredLoad _load;
    private readonly DeviceMemory _memory;
    private readonly TimeProvider _timeProvider;
    private readonly long _startedAt;
    private volatile bool _isAbandoned;
    private volatile bool _hasSavingFailed;

    /// <summary>
    /// Starts a call.
    /// </summary>
    /// <param name="load">The load, without another running call.</param>
    /// <param name="setpoint">The setpoint.</param>
    /// <param name="memory">Where the changes of the load are saved.</param>
    /// <param name="timeProvider">The clock.</param>
    public LoadCall(ISteeredLoad load, LoadSetpoint setpoint, DeviceMemory memory, TimeProvider timeProvider)
    {
        _load = load;
        _memory = memory;
        _timeProvider = timeProvider;
        _startedAt = timeProvider.GetTimestamp();
        Setpoint = setpoint;

        // On another thread, because a library can also block before its first await.
        Completion = Task.Run(RunAsync, CancellationToken.None);
    }

    /// <summary>
    /// The setpoint of the call.
    /// </summary>
    public LoadSetpoint Setpoint { get; }

    /// <summary>
    /// Completes with the result, never with an exception.
    /// </summary>
    public Task<LoadCallResult> Completion { get; }

    /// <summary>
    /// Gets the result when the call has ended, or null while it runs. A call that takes too long is canceled, and abandoned when it does not react. It then
    /// cannot save anything anymore.
    /// </summary>
    public LoadCallResult? FindResult()
    {
        if (Completion.IsCompletedSuccessfully)
        {
            return Completion.Result;
        }

        var elapsed = _timeProvider.GetElapsedTime(_startedAt);
        if (elapsed >= Timeout)
        {
            Cancel();
        }

        return elapsed >= Timeout + CancellationTime ? Abandon() : null;
    }

    /// <summary>
    /// Asks the call to end. What the library does then runs elsewhere, so that it cannot hold up the control.
    /// </summary>
    public void Cancel() => _ = _cancellation.CancelAsync();

    /// <summary>
    /// Gives up waiting for the call, so that another one can start.
    /// </summary>
    public LoadCallResult Abandon()
    {
        _isAbandoned = true;
        Cancel();
        return CreateResult(wasSent: true, new TimeoutException("The device does not answer."));
    }

    /// <summary>
    /// Ends the use of the call after its result was taken. An abandoned one can still run and use its token.
    /// </summary>
    public void Dispose() => _ = Completion.ContinueWith(_ => _cancellation.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    private async Task<LoadCallResult> RunAsync()
    {
        try
        {
            var wasSent = await _load.ApplyAsync(Setpoint, _memory.Current.GetChanges(), SaveAsync, _cancellation.Token).ConfigureAwait(false);
            return CreateResult(wasSent, error: null);
        }
        catch (Exception exception)
        {
            return CreateResult(wasSent: true, exception);
        }
    }

    // With the setpoint, because after a crash it is not known whether the command that follows was sent.
    private Task SaveAsync(LoadChanges changes, CancellationToken cancellationToken)
    {
        if (_isAbandoned)
        {
            throw new InvalidOperationException("The call took too long, so its changes do not count anymore.");
        }

        try
        {
            _memory.Update(saved => saved with
            {
                Changes = changes.Data,
                SetpointKind = Setpoint.Kind,
                SetpointPower = Setpoint.Power,
                SentAt = _timeProvider.GetUtcNow()
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _hasSavingFailed = true;
            throw;
        }

        return Task.CompletedTask;
    }

    private LoadCallResult CreateResult(bool wasSent, Exception? error) =>
        new(Setpoint, _timeProvider.GetUtcNow(), wasSent, error, IsSavingError: error is not null && _hasSavingFailed);
}
