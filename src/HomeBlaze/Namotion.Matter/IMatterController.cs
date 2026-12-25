using System.Threading.Channels;
using Namotion.Matter.Events;
using Namotion.Matter.Values;

namespace Namotion.Matter;

/// <summary>
/// A connection to a Matter controller. Requests can be sent concurrently. A failed request throws
/// <see cref="MatterException"/> and one without an answer in time <see cref="TimeoutException"/>. Once the connection
/// is lost, pending and later requests throw an exception whose <see cref="Exception.InnerException"/> is the error that
/// closed the connection; once the controller is disposed, they throw <see cref="ObjectDisposedException"/>. Canceling
/// a request's token stops waiting for the answer and throws <see cref="OperationCanceledException"/>. A send already
/// in progress is not interrupted: a request whose send is blocked, for example because the controller stopped
/// reading, throws <see cref="TimeoutException"/> and closes the connection once the send takes longer than the
/// request timeout, also when its token was canceled. A result the client cannot read throws
/// <see cref="MatterException"/> with the read error as <see cref="Exception.InnerException"/>. Group node IDs
/// (0xFFFFFFFFFFFF0000 and above) are not supported: a method taking a node ID throws
/// <see cref="ArgumentOutOfRangeException"/> for one.
/// </summary>
public interface IMatterController : IAsyncDisposable
{
    /// <summary>Gets the controller's current information.</summary>
    MatterServerInfo ServerInfo { get; }

    /// <summary>
    /// Gets the events in the order the controller observed them, after <see cref="StartListeningAsync"/>. The channel
    /// is unbounded, so the consumer must keep reading it. It completes with the error that closed the connection, or
    /// without an error when the controller is disposed.
    /// </summary>
    ChannelReader<MatterControllerEvent> Events { get; }

    /// <summary>
    /// Gets all commissioned nodes and starts delivering <see cref="Events"/>. It can be called once per connection; a
    /// call that fails closes the connection, and <see cref="Events"/> completes with the error that closed it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The method was already called on this connection.</exception>
    /// <exception cref="TimeoutException">The nodes did not arrive in time; the connection is closed.</exception>
    /// <exception cref="OperationCanceledException">The token was canceled; the connection is closed.</exception>
    /// <exception cref="MatterException">The controller answered with an error, or the nodes could not be read; the connection is closed.</exception>
    Task<IReadOnlyList<MatterNode>> StartListeningAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Requests a node's current attributes. The node arrives as <see cref="MatterNodeUpdatedEvent"/> in
    /// <see cref="Events"/> at the position the controller's answer arrived, ordered with the other events, before the
    /// returned task completes. A request that is canceled or times out may deliver no event, or still deliver it when
    /// the answer arrived meanwhile.
    /// </summary>
    /// <exception cref="InvalidOperationException"><see cref="StartListeningAsync"/> has not completed on this connection.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="nodeId"/> is the node ID of a group.</exception>
    /// <exception cref="TimeoutException">The answer did not arrive in time.</exception>
    /// <exception cref="OperationCanceledException">The token was canceled.</exception>
    /// <exception cref="MatterException">The controller answered with an error, such as for an unknown node, or the node could not be read.</exception>
    Task RefreshNodeAsync(ulong nodeId, CancellationToken cancellationToken = default);

    /// <summary>Writes an attribute.</summary>
    /// <exception cref="ArgumentException"><paramref name="value"/> is malformed, see <see cref="IMatterPayload.Write"/>.</exception>
    /// <exception cref="MatterException">The device rejected the write; <see cref="MatterException.Status"/> says why.</exception>
    Task WriteAttributeAsync(ulong nodeId, AttributePath path, IMatterPayload value, CancellationToken cancellationToken = default);

    /// <summary>Invokes a command.</summary>
    /// <param name="nodeId">The node ID.</param>
    /// <param name="path">The command path.</param>
    /// <param name="commandName">The command's name as the server spells it, in lower camel case.</param>
    /// <param name="payload">The command's fields, or null for a command without fields.</param>
    /// <param name="timedRequestTimeout">
    /// The timeout of a timed invoke, which some commands such as door lock commands require, from 1 to 65535
    /// milliseconds; fractions of a millisecond are dropped. Null sends the command without a timed request.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The command response, or null for a command without response.</returns>
    /// <exception cref="ArgumentException"><paramref name="payload"/> is malformed, see <see cref="IMatterPayload.Write"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timedRequestTimeout"/> is outside 1 to 65535 milliseconds.</exception>
    Task<MatterValue> InvokeAsync(
        ulong nodeId,
        CommandPath path,
        string commandName,
        IMatterPayload? payload = null,
        TimeSpan? timedRequestTimeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Commissions a device with a QR code payload or manual pairing code. The request has no timeout; canceling it
    /// stops waiting, and the node then still arrives as <see cref="MatterNodeAddedEvent"/> if commissioning succeeds.
    /// </summary>
    /// <param name="code">The QR code payload (<c>MT:...</c>) or manual pairing code.</param>
    /// <param name="networkOnly">Whether to find the device only on the IP network, without Bluetooth.</param>
    /// <param name="threadDatasetId">
    /// The ID of the stored Thread entry to send to a Thread device, or null for the default entry. The controller
    /// rejects an ID it does not have.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The commissioned node.</returns>
    /// <exception cref="ArgumentException"><paramref name="threadDatasetId"/> is empty or white space.</exception>
    Task<MatterNode> CommissionAsync(string code, bool networkOnly, string? threadDatasetId = null, CancellationToken cancellationToken = default);

    /// <summary>Decodes a QR code payload or manual pairing code without contacting a device.</summary>
    /// <returns>One payload per encoded device; a manual code encodes one.</returns>
    Task<IReadOnlyList<MatterOnboardingPayload>> ParseOnboardingPayloadAsync(string code, CancellationToken cancellationToken = default);

    /// <summary>Sets the Wi-Fi credentials sent to Wi-Fi devices during commissioning. The password is never returned.</summary>
    Task SetWifiCredentialsAsync(string ssid, string password, CancellationToken cancellationToken = default);

    /// <summary>Sets the Thread operational dataset, as hex TLV, sent to Thread devices during commissioning.</summary>
    /// <param name="dataset">The dataset.</param>
    /// <param name="id">
    /// The ID of the entry to store it in, which <see cref="CommissionAsync"/> can name, or null for the default entry.
    /// An entry with this ID is replaced.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentException"><paramref name="id"/> is empty or white space.</exception>
    Task SetThreadDatasetAsync(string dataset, string? id = null, CancellationToken cancellationToken = default);

    /// <summary>Gets the stored Thread networks without their keys, which are never returned.</summary>
    Task<IReadOnlyList<MatterThreadCredentialSummary>> GetThreadCredentialsAsync(CancellationToken cancellationToken = default);

    /// <summary>Decommissions and removes a node.</summary>
    Task RemoveNodeAsync(ulong nodeId, CancellationToken cancellationToken = default);
}
