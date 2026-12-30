using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;

namespace Namotion.ZWave.SerialApi;

/// <summary>
/// The queued transactions of the driver in the three lanes of <see cref="TransactionLane"/>: the send loop takes every
/// immediate transaction before the normal ones, and those before the diagnostic ones, in their order within each lane, as
/// zwave-js does for its immediate priority. Any thread writes; only the send loop takes, and Fail and disposal drain what
/// the send loop has not taken yet.
/// </summary>
internal sealed class TransactionQueue
{
    private readonly Channel<SerialApiTransaction> _queued = Channel.CreateUnbounded<SerialApiTransaction>();

    // Read and written only by the send loop, which moves the queued transactions into them before it takes the next one.
    private readonly Queue<SerialApiTransaction> _immediate = new();
    private readonly Queue<SerialApiTransaction> _normal = new();
    private readonly Queue<SerialApiTransaction> _diagnostic = new();

    /// <summary>Queues a transaction; returns false once the queue was completed.</summary>
    public bool TryWrite(SerialApiTransaction transaction) => _queued.Writer.TryWrite(transaction);

    /// <summary>Rejects further transactions; the send loop still takes the ones queued before.</summary>
    public void Complete() => _queued.Writer.TryComplete();

    /// <summary>Takes a queued transaction that the send loop has not moved into a lane yet.</summary>
    public bool TryTakeQueued([MaybeNullWhen(false)] out SerialApiTransaction transaction) => _queued.Reader.TryRead(out transaction);

    /// <summary>
    /// On the send loop: takes the next transaction, the immediate ones first; returns null once the queue was completed and
    /// is empty.
    /// </summary>
    public async ValueTask<SerialApiTransaction?> TakeNextAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            while (_queued.Reader.TryRead(out var queued))
            {
                var lane = queued.Lane switch
                {
                    TransactionLane.Immediate => _immediate,
                    TransactionLane.Diagnostic => _diagnostic,
                    _ => _normal
                };
                lane.Enqueue(queued);
            }

            if (TryTakeFromLanes(out var next))
            {
                return next;
            }

            if (!await _queued.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }
        }
    }

    /// <summary>On the send loop: takes a transaction it moved into a lane, so that it fails them when it ends.</summary>
    public bool TryTakeFromLanes([MaybeNullWhen(false)] out SerialApiTransaction transaction) =>
        _immediate.TryDequeue(out transaction) || _normal.TryDequeue(out transaction) || _diagnostic.TryDequeue(out transaction);
}
