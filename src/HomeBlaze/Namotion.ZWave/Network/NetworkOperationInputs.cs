using System.Threading.Channels;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>What the loop of an operation waits for; handled one at a time in the order they were posted.</summary>
internal abstract record NetworkOperationInput;

/// <summary>A callback frame of adding or removing, posted on the dispatch loop.</summary>
internal sealed record FrameInput(DataFrame Frame) : NetworkOperationInput;

/// <summary>A request without a response got its ACK, or failed.</summary>
internal sealed record RequestCompletedInput(RequestClaim Claim, Exception? Failure) : NetworkOperationInput;

/// <summary>The caller canceled the start.</summary>
internal sealed record StartCanceledInput : NetworkOperationInput;

/// <summary>The caller asked to stop, which only counts while the window is open.</summary>
internal sealed record StopRequestedInput : NetworkOperationInput;

/// <summary>
/// A time limit that started at a timestamp of <see cref="ZWaveControllerOptions.TimeProvider"/>, and when it ends for users.
/// </summary>
internal sealed record OperationDeadline(long StartedAt, TimeSpan Limit, DateTimeOffset EndsAt)
{
    /// <summary>Returns the time left, zero once it passed.</summary>
    public TimeSpan GetRemaining(TimeProvider timeProvider)
    {
        var remaining = Limit - timeProvider.GetElapsedTime(StartedAt);
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }
}

/// <summary>The inputs of one operation. Any thread posts, and only the loop reads.</summary>
internal sealed class NetworkOperationInputs(TimeProvider timeProvider)
{
    private readonly Channel<NetworkOperationInput> _inputs = Channel.CreateUnbounded<NetworkOperationInput>();

    public void Post(NetworkOperationInput input) => _inputs.Writer.TryWrite(input);

    /// <summary>Returns an input that was posted but not read, if any.</summary>
    public bool TryRead(out NetworkOperationInput? input) => _inputs.Reader.TryRead(out input);

    /// <summary>Returns the next input, or null once the deadline passed; an input posted before it passed wins.</summary>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled, also with an input left.</exception>
    public async Task<NetworkOperationInput?> ReadAsync(OperationDeadline? deadline, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryRead(out var input))
            {
                return input;
            }

            var remaining = deadline?.GetRemaining(timeProvider) ?? Timeout.InfiniteTimeSpan;
            if (remaining == TimeSpan.Zero)
            {
                return null;
            }

            try
            {
                await _inputs.Reader.WaitToReadAsync(CancellationToken.None).AsTask().WaitAsync(remaining, timeProvider, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Read once more, as an input may have come with the timer.
            }
        }
    }
}
