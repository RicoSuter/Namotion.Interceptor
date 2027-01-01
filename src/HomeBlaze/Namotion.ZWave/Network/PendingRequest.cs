using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>
/// A command waiting in a node's queue. Canceling its token completes it at once; the queue skips it when it is still queued.
/// </summary>
internal sealed class PendingRequest
{
    private readonly TaskCompletionSource<IZWaveCommand?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenRegistration _cancellationRegistration;

    public PendingRequest(byte[] command, byte transmitOptions, int maximumAttempts, CancellationToken cancellationToken)
    {
        Command = command;
        TransmitOptions = transmitOptions;
        MaximumAttempts = maximumAttempts;
        CancellationToken = cancellationToken;
        if (cancellationToken.CanBeCanceled)
        {
            _cancellationRegistration = cancellationToken.Register(
                static (state, token) => ((PendingRequest)state!)._result.TrySetCanceled(token), this);
        }
    }

    /// <summary>The encoded command, with its encapsulation.</summary>
    public byte[] Command { get; }

    public byte TransmitOptions { get; }

    /// <summary>How often the command is written when the node does not acknowledge it or the transmission fails.</summary>
    public int MaximumAttempts { get; }

    public CancellationToken CancellationToken { get; }

    /// <summary>The report a Get waits for after the node acknowledged it; null for a command without a report.</summary>
    public ReportWaiter? Waiter { get; init; }

    /// <summary>
    /// Whether the request waits while its node is asleep, and waits for the next wake-up when a node that can sleep does
    /// not acknowledge it; every request except a ping.
    /// </summary>
    public bool WaitsForWakeUp { get; init; } = true;

    /// <summary>The position of the request in its node's queue, counted from 1; set when it is queued.</summary>
    public long Sequence { get; set; }

    /// <summary>
    /// Whether a transmission attempt of the request failed, was counted in the link statistics and had no transmit report,
    /// so that the node's route is read once the request completes; set on the dispatch loop by the work item that the
    /// sender awaits.
    /// </summary>
    public bool ReadsRouteAfterCompletion { get; set; }

    /// <summary>Whether a Get whose report does not arrive in time completes with null instead of failing.</summary>
    public bool ReturnsNullOnTimeout { get; init; }

    /// <summary>Completes with the report of <see cref="Waiter"/>, or with null for a command without a report.</summary>
    public Task<IZWaveCommand?> Task => _result.Task;

    public bool IsCompleted => _result.Task.IsCompleted;

    public void Complete(IZWaveCommand? report)
    {
        _result.TrySetResult(report);
        _cancellationRegistration.Dispose();
    }

    public void Fail(Exception exception)
    {
        _result.TrySetException(exception);
        _cancellationRegistration.Dispose();
    }
}
