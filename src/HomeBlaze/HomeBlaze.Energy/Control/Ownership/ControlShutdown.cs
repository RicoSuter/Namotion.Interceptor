namespace HomeBlaze.Energy.Control.Ownership;

/// <summary>
/// Ends the control of all energy managers of a graph before the host stops its devices. Thread-safe.
/// </summary>
internal sealed class ControlShutdown
{
    private readonly Lock _lock = new();
    private readonly Dictionary<CancellationTokenSource, Task> _runs = [];
    private bool _isStopping;

    /// <summary>
    /// Runs the control of a manager until it is canceled or the host stops.
    /// </summary>
    /// <param name="run">The control. It gets a token that ends it, and completes when its devices were given back.</param>
    /// <param name="cancellationToken">Ends the control of this manager.</param>
    public async Task RunAsync(Func<CancellationToken, Task> run, CancellationToken cancellationToken)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            if (_isStopping)
            {
                return;
            }

            _runs.Add(cancellation, completion.Task);
        }

        try
        {
            await run(cancellation.Token).ConfigureAwait(false);
        }
        finally
        {
            lock (_lock)
            {
                _runs.Remove(cancellation);
            }

            completion.SetResult();
        }
    }

    /// <summary>
    /// Ends the control of all managers and blocks until they have given their devices back. No control starts again.
    /// </summary>
    /// <param name="timeout">How long it blocks at most.</param>
    public void Stop(TimeSpan timeout)
    {
        Task[] runs;
        lock (_lock)
        {
            (runs, _isStopping) = ([.. _runs.Values], true);
            foreach (var cancellation in _runs.Keys)
            {
                // Inside the lock, because it is disposed after its run was removed. The callbacks run elsewhere.
                _ = cancellation.CancelAsync();
            }
        }

        Task.WaitAll(runs, timeout);
    }
}
