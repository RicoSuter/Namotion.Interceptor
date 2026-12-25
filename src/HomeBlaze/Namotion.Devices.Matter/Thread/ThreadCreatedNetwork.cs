namespace Namotion.Devices.Matter.Thread;

/// <summary>
/// Remembers the network HomeBlaze created on the border router, in memory, until it was seen turned on once, so that a
/// later check turns on a network whose turning on failed or was interrupted. A network someone else turned off stays
/// off. Only the checks of one connection at a time use it, and they run one after another.
/// </summary>
internal sealed class ThreadCreatedNetwork
{
    // Set once the border router accepted the dataset; the extended PAN ID only once a check read the dataset back,
    // because the border router chooses it.
    private bool _isCreated;
    private string? _extendedPanId;

    /// <summary>Remembers that the border router accepted a network HomeBlaze created.</summary>
    public void OnCreated()
    {
        _isCreated = true;
        _extendedPanId = null;
    }

    /// <summary>
    /// Gets whether a dataset of the border router belongs to the network HomeBlaze created and has not seen turned on.
    /// The first dataset read after the creation is that network; a dataset of another network forgets it, because the
    /// border router no longer has it.
    /// </summary>
    public bool IsCreated(ThreadDataset dataset)
    {
        if (!_isCreated)
        {
            return false;
        }

        _extendedPanId ??= dataset.ExtendedPanId;
        if (string.Equals(_extendedPanId, dataset.ExtendedPanId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        Forget();
        return false;
    }

    /// <summary>Forgets the network, once it was seen turned on.</summary>
    public void Forget()
    {
        _isCreated = false;
        _extendedPanId = null;
    }
}
