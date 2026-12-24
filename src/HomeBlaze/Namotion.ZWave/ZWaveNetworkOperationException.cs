namespace Namotion.ZWave;

/// <summary>
/// An operation that adds or removes a node did not start, but its start may have reached the controller. Adding and
/// removing go on until the controller was stopped and its node list was read. The removal of a failed node, which can't be
/// stopped, goes on until the controller reported its result or the time for it passed. The
/// <see cref="ZWaveNetworkOperation.Completion"/> then says whether the network changed.
/// </summary>
public sealed class ZWaveNetworkOperationException : ZWaveException
{
    public ZWaveNetworkOperationException(ZWaveNetworkOperation operation, string message, Exception? innerException)
        : base(message, innerException!)
    {
        Operation = operation;
    }

    /// <summary>The operation, which still runs or just completed.</summary>
    public ZWaveNetworkOperation Operation { get; }
}
