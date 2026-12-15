using System.Net.WebSockets;
using Microsoft.Extensions.Logging;
using Namotion.Matter;

namespace Namotion.Devices.Matter;

/// <summary>
/// Asks the Matter server for its Thread networks and passes the border router's dataset to it, in HomeBlaze's own
/// entry for that network (<see cref="ThreadDataset.EntryId"/>). It never writes the default entry or any other one.
/// The server never returns a dataset, and its summary names only the network, not its keys. So the dataset is sent
/// once per connection and whenever its hash changes, and the summary only tells that another client changed or
/// removed the entry.
/// </summary>
internal sealed class ThreadDatasetSync(ILogger logger)
{
    // Replaced as a whole, so commissioning on another thread reads a connection and an entry that belong together.
    private volatile SentDataset? _sent;

    /// <summary>Forgets what was sent.</summary>
    public void Reset() => _sent = null;

    /// <summary>Gets the ID of the entry that was passed to the server of this connection, or null for none.</summary>
    public string? GetEntryId(IMatterController connection) => _sent is { } sent && sent.Connection == connection ? sent.EntryId : null;

    /// <summary>
    /// Asks the server whether it has any Thread network, in its default or a named entry, also one of HomeBlaze. A
    /// network may be created only when the server has none and the session still has the connection that answered.
    /// A missing or lost connection gives no problem: the controller shows it itself.
    /// </summary>
    public static async Task<(bool CanCreate, string? Problem)> CheckHasNoNetworkAsync(MatterSession session, CancellationToken cancellationToken)
    {
        if (session.Connection is not { } connection)
        {
            return (false, null);
        }

        IReadOnlyList<MatterThreadCredentialSummary> credentials;
        try
        {
            credentials = await connection.GetThreadCredentialsAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            return (false, GetProblem(session, connection, exception, type =>
                $"The Matter server could not be asked for its Thread networks ({type}), so no new network was created."));
        }

        // The default entry is always listed. When the server cannot read its dataset, only the server information tells that it is set.
        if (connection.ServerInfo.ThreadCredentialsSet || credentials.Any(IsNetwork))
        {
            // Devices can be in a network the server knows, and the border router's data of it may only be lost.
            return (false,
                "The border router has no Thread network, but the Matter server has the dataset of one, so no new network was " +
                "created. Restore the border router's data or give it a network, see the Matter documentation.");
        }

        return (session.Connection == connection, null);
    }

    /// <summary>
    /// Stores the dataset in HomeBlaze's entry on the session's server unless the entry has it already.
    /// </summary>
    /// <returns>The problem, or null when it is stored or the connection is missing or lost.</returns>
    public async Task<string?> SendAsync(MatterSession session, ThreadDataset dataset, CancellationToken cancellationToken)
    {
        if (session.Connection is not { } connection)
        {
            return null;
        }

        var hash = dataset.ComputeHash();
        try
        {
            if (_sent is { } sent && sent.Connection == connection && sent.Hash == hash && await HasEntryAsync(connection, dataset, cancellationToken))
            {
                return null;
            }

            // Until the write succeeded, commissioning names no entry.
            _sent = null;
            await connection.SetThreadDatasetAsync(dataset.Hex, dataset.EntryId, cancellationToken);
            _sent = new SentDataset(connection, hash, dataset.EntryId);
            logger.LogInformation("Passed the dataset of the Thread network {NetworkName} to the Matter server as {EntryId}.", dataset.NetworkName, dataset.EntryId);
            return null;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            return GetProblem(session, connection, exception, type =>
                $"The dataset of the border router could not be passed to the Matter server ({type}).");
        }
    }

    private static bool IsNetwork(MatterThreadCredentialSummary entry)
        => entry.Id != MatterThreadCredentialSummary.DefaultId || entry.NetworkName is not null || entry.ExtendedPanId is not null;

    private static async Task<bool> HasEntryAsync(IMatterController connection, ThreadDataset dataset, CancellationToken cancellationToken)
    {
        var credentials = await connection.GetThreadCredentialsAsync(cancellationToken);
        var entry = credentials.FirstOrDefault(candidate => string.Equals(candidate.Id, dataset.EntryId, StringComparison.OrdinalIgnoreCase));

        // An extended PAN ID the server cannot read tells nothing, so it must not lead to a write on every check.
        return entry is not null &&
            (entry.ExtendedPanId is null || string.Equals(entry.ExtendedPanId, dataset.ExtendedPanId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Gets the problem of a failed request, or null when the connection was lost or closed. The problem names only the
    /// exception's type, because the server could quote the dataset in its message.
    /// </summary>
    private static string? GetProblem(
        MatterSession session, IMatterController connection, Exception exception, Func<string, string> createProblem)
        // A request fails with these two only once the connection is lost or closed, which ends the connection loop's
        // connection too. A rejected request is a MatterException and one without an answer a TimeoutException.
        => exception is WebSocketException or ObjectDisposedException || session.Connection != connection
            ? null
            : createProblem(exception.GetType().Name);

    private sealed record SentDataset(IMatterController Connection, string Hash, string EntryId);
}
