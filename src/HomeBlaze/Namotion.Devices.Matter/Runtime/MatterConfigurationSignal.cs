namespace Namotion.Devices.Matter.Runtime;

/// <summary>
/// Signals that the configuration of a controller was applied, so that a retry wait or a configuration error ends
/// early. Signals that come before the waiter consumes them count as one.
/// </summary>
internal sealed class MatterConfigurationSignal
{
    // Not disposed: a SemaphoreSlim only needs disposal once its wait handle was used, and this one is only awaited, so
    // a save that still runs after the controller was disposed can release it.
    private readonly SemaphoreSlim _signal = new(0, 1);

    /// <summary>Signals a change.</summary>
    public void Release()
    {
        try
        {
            _signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // A change is already signaled and not yet consumed, which covers this one.
        }
    }

    /// <summary>Consumes a pending signal, because what the waiter reads now covers it.</summary>
    public void Consume() => _signal.Wait(0, CancellationToken.None);

    /// <summary>Waits for the delay, a signal or stopping, whichever comes first.</summary>
    /// <param name="delay">The longest wait, or null to wait only for a signal or stopping.</param>
    /// <param name="stoppingToken">The token that stops the waiter; canceling it ends the wait without an exception.</param>
    public async Task WaitAsync(TimeSpan? delay, CancellationToken stoppingToken)
    {
        try
        {
            if (delay is { } timeout)
            {
                await _signal.WaitAsync(timeout, stoppingToken);
            }
            else
            {
                await _signal.WaitAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping: the caller checks the token.
        }
    }
}
