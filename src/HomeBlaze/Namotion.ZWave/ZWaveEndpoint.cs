using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Network;

namespace Namotion.ZWave;

/// <summary>
/// The root device (index 0) or a Multi Channel endpoint of a node. The object stays the same while the node is in the
/// network; its command class sets are replaced, never changed.
/// </summary>
public sealed class ZWaveEndpoint
{
    private volatile EndpointState _state = EndpointState.Empty;

    internal ZWaveEndpoint(ZWaveNode node, byte index)
    {
        Node = node;
        Index = index;
    }

    public ZWaveNode Node { get; }

    /// <summary>The endpoint index: 0 for the root device, 1 to 127 for a Multi Channel endpoint.</summary>
    public byte Index { get; }

    /// <summary>
    /// The command classes the endpoint supports, with the version the node reported; 0 until the version was queried.
    /// </summary>
    public IReadOnlyDictionary<ZWaveCommandClassId, byte> SupportedCommandClasses => _state.Supported;

    /// <summary>The command classes the endpoint controls, with the version the node reported; 0 until queried.</summary>
    public IReadOnlyDictionary<ZWaveCommandClassId, byte> ControlledCommandClasses => _state.Controlled;

    /// <summary>Whether the endpoint supports the command class.</summary>
    public bool Supports(ZWaveCommandClassId commandClass) => _state.Supported.ContainsKey(commandClass);

    /// <summary>
    /// Sends a command to the endpoint in the version the endpoint reported for its command class (version 1 until the
    /// interview queried it) and completes when the node acknowledged it. The commands of one node are written in the
    /// order they were sent; a node that does not acknowledge gets up to <see cref="ZWaveControllerOptions.SendDataAttempts"/>
    /// attempts. Canceling a command that is still queued removes it; once written, the controller finishes it.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The command needs a later command class version than the endpoint supports, or a value does not fit its field; thrown before anything is queued.</exception>
    /// <exception cref="InvalidOperationException">The command's parameters are inconsistent, see <see cref="IZWaveCommand.EncodePayload"/>; thrown before anything is queued.</exception>
    /// <exception cref="ZWaveTransmitException">The node acknowledged no attempt, or the controller reported another transmission failure for the last attempt.</exception>
    /// <exception cref="ZWaveTimeoutException">The controller did not acknowledge, answer or report the transmission in time.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected the request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The controller was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public Task SendAsync(IZWaveCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return Node.SendQueue.SendAsync(CommandEncoding.Encode(this, command), cancellationToken);
    }

    /// <summary>The current snapshot; replaced only on the dispatch loop.</summary>
    internal EndpointState State
    {
        get => _state;
        set => _state = value;
    }
}
