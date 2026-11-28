namespace Namotion.ZWave.Network;

/// <summary>
/// A command waiting in a node's queue. Canceling its token completes it at once; the queue skips it when it is still queued.
/// </summary>
internal sealed class PendingRequest
{
    private readonly TaskCompletionSource _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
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

    public Task Task => _result.Task;

    public bool IsCompleted => _result.Task.IsCompleted;

    public void Complete()
    {
        _result.TrySetResult();
        _cancellationRegistration.Dispose();
    }

    public void Fail(Exception exception)
    {
        _result.TrySetException(exception);
        _cancellationRegistration.Dispose();
    }
}
