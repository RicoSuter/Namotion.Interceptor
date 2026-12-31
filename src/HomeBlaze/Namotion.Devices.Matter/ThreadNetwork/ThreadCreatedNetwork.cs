namespace Namotion.Devices.Matter.ThreadNetwork;

/// <summary>
/// Remembers the network HomeBlaze creates on a border router, in memory, until HomeBlaze has seen it turned on once, so
/// that a later check turns on a network whose turning on failed or was interrupted, also one whose creation answer was
/// lost. A network someone else created or turned off is never turned on. Only the checks of one connection at a time use
/// it, and they run one after another.
/// </summary>
internal sealed class ThreadCreatedNetwork
{
    private string? _borderRouterUrl;

    // The PAN ID requested for the network, set before the border router is asked to create it; the extended PAN ID only
    // once a dataset with that PAN ID was read back, because the border router chooses it.
    private ushort? _panId;
    private string? _extendedPanId;

    /// <summary>Forgets the network when the checks use another border router, which cannot have it.</summary>
    /// <param name="borderRouterUrl">The URL of the border router of the checks that start now.</param>
    public void UseBorderRouter(string? borderRouterUrl)
    {
        if (borderRouterUrl != _borderRouterUrl)
        {
            Forget();
            _borderRouterUrl = borderRouterUrl;
        }
    }

    /// <summary>Remembers a network before the border router is asked to create it, so that a lost answer still counts.</summary>
    public void OnCreating(ushort panId)
    {
        _panId = panId;
        _extendedPanId = null;
    }

    /// <summary>
    /// Gets whether a dataset of the border router is the network HomeBlaze created and has not seen turned on yet. The
    /// first such dataset must have the requested PAN ID and is then recognized by its extended PAN ID; any other dataset
    /// forgets the network, because the border router no longer has it.
    /// </summary>
    public bool TryMatch(ThreadDataset dataset)
    {
        if (_panId is not { } panId)
        {
            return false;
        }

        var isMatch = _extendedPanId is null
            ? dataset.PanId == panId
            : string.Equals(_extendedPanId, dataset.ExtendedPanId, StringComparison.OrdinalIgnoreCase);
        if (!isMatch)
        {
            Forget();
            return false;
        }

        _extendedPanId = dataset.ExtendedPanId;
        return true;
    }

    /// <summary>Forgets the network, once it was seen turned on or the border router did not create it.</summary>
    public void Forget()
    {
        _panId = null;
        _extendedPanId = null;
    }
}
