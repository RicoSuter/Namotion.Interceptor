using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.ExceptionServices;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Services.Clients;
using HomeBlaze.Storage.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Tracking.Parent;

namespace HomeBlaze.Installation;

public partial class HomeBlazeInstallation
{
    private readonly Lock _clientsLock = new();
    private Dictionary<string, HomeBlazeClient>? _pendingClients;

    /// <summary>
    /// The named clients by id, which persist.
    /// </summary>
    [Configuration]
    public partial Dictionary<string, HomeBlazeClient> Clients { get; set; }

    /// <summary>
    /// The open circuits, so every open tab counts once.
    /// </summary>
    [State(Position = 440)]
    [Category("Runtime")]
    public partial int ConnectedCircuitCount { get; internal set; }

    // Set before Clients changes, so a client reachable through Clients always knows its installation and id.
    partial void OnClientsChanging(ref Dictionary<string, HomeBlazeClient> newValue, ref bool cancel)
    {
        newValue ??= new Dictionary<string, HomeBlazeClient>();
        foreach (var (id, client) in newValue)
        {
            client.Installation = this;
            client.Id = id;
        }

        // A reload assigns outside the lock, so a reconcile on another thread may read Clients before this write
        // lands and assign its result after it; the reconcile starts from this dictionary instead, so it keeps the loaded clients.
        if (!_clientsLock.IsHeldByCurrentThread)
        {
            lock (_clientsLock)
            {
                _pendingClients = newValue;
            }
        }
    }

    /// <summary>
    /// Brings <see cref="Circuits"/>, <see cref="Clients"/> and the circuits of each client in line with the open
    /// circuits: a circuit joins the named client whose token its browser stores, otherwise it is anonymous; a client
    /// without name is removed.
    /// </summary>
    internal void ReconcileClients()
    {
        List<(ClientCircuit Connection, string Token)>? tokensToStore = null;
        lock (_clientsLock)
        {
            var connections = _clientCircuitService.Circuits;
            var input = _pendingClients ?? Clients;
            _pendingClients = null;
            var nextClients = CreateNamedClients(input);
            var clients = ResolveClients(connections, nextClients);
            var nextCircuits = CreateCircuits(connections);

            // Change observers of these writes run synchronously under the lock and must not block on another thread that reconciles.
            // Replacing a dictionary attaches and detaches subjects, so it is replaced only when an entry changed.
            // Circuits owns the circuits, so it adds a circuit before a client refers to it and drops it after the clients did.
            if (HasAddedEntries(Circuits, nextCircuits))
            {
                Circuits = CreateUnion(Circuits, nextCircuits);
            }

            if (!HasSameEntries(Clients, nextClients))
            {
                Clients = nextClients;
            }

            UpdateClientCircuits(nextClients, connections, clients, nextCircuits);

            if (!HasSameEntries(Circuits, nextCircuits))
            {
                Circuits = nextCircuits;
            }

            for (var index = 0; index < connections.Length; index++)
            {
                var connection = connections[index];
                UpdateCircuit(connection, nextCircuits[connection.CircuitId], clients[index], ref tokensToStore);
            }

            ConnectedCircuitCount = connections.Length;
        }

        // Outside the lock: the callback runs on the dispatcher of the circuit.
        if (tokensToStore is not null)
        {
            foreach (var (connection, token) in tokensToStore)
            {
                _ = StoreClientTokenAsync(connection, token);
            }
        }
    }

    /// <summary>
    /// Names the browser of the open circuit: renames its named client, or creates a named client keyed by the circuit id.
    /// </summary>
    internal async Task NameCircuitAsync(string circuitId, string name, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        name = name.Trim();

        lock (_clientsLock)
        {
            var connection = FindConnection(circuitId)
                ?? throw new InvalidOperationException("This browser is not known to the installation yet.");

            // A naming that ran before this one, also concurrently from another tab menu, already created the client.
            var input = _pendingClients ?? Clients;
            Dictionary<string, HomeBlazeClient>? clientsByTokenHash = null;
            var client = ResolveClient(connection, input, ref clientsByTokenHash);
            if (client is not null || input.TryGetValue(circuitId, out client))
            {
                client.Name = name;
            }
            else
            {
                // The name is set before the installation, so the name hook issues no token; it is issued explicitly.
                client = new HomeBlazeClient { Name = name };
                client.Id = circuitId;
                client.Installation = this;
                client.UpdateToken();

                _pendingClients = null;
                Clients = new Dictionary<string, HomeBlazeClient>(input) { [circuitId] = client };
            }

            ReconcileClients();
        }

        await WriteClientConfigurationAsync(cancellationToken);
    }

    /// <summary>
    /// Removes the client from <see cref="Clients"/> and saves the installation; its open circuits become anonymous.
    /// </summary>
    internal async Task ForgetClientAsync(HomeBlazeClient client, CancellationToken cancellationToken)
    {
        lock (_clientsLock)
        {
            ThrowIfNotPartOfInstallation(client);

            var clients = new Dictionary<string, HomeBlazeClient>(_pendingClients ?? Clients);
            clients.Remove(client.Id);
            _pendingClients = null;
            Clients = clients;
            ReconcileClients();
        }

        await WriteClientConfigurationAsync(cancellationToken);
    }

    internal Task<NotificationResult> SendNotificationAsync(HomeBlazeClient client, Notification notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        ArgumentException.ThrowIfNullOrWhiteSpace(notification.Message);

        ThrowIfNotPartOfInstallation(client);

        var circuits = _clientCircuitService.Circuits.Where(circuit => circuit.ClientId == client.Id).ToArray();
        return ShowNotificationAsync(circuits, client.Title, "client", notification, cancellationToken);
    }

    internal Task<NotificationResult> SendNotificationAsync(HomeBlazeCircuit circuit, Notification notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        ArgumentException.ThrowIfNullOrWhiteSpace(notification.Message);

        ThrowIfNotPartOfInstallation(circuit);

        var circuits = _clientCircuitService.Circuits.Where(open => open.CircuitId == circuit.Id).ToArray();
        return ShowNotificationAsync(circuits, circuit.Title, "circuit", notification, cancellationToken);
    }

    private async Task<NotificationResult> ShowNotificationAsync(
        ClientCircuit[] circuits, string? title, string kind, Notification notification, CancellationToken cancellationToken)
    {
        if (circuits.Length == 0)
        {
            throw new InvalidOperationException($"The {kind} '{title}' is not connected.");
        }

        var shownCount = 0;
        Exception? lastException = null;
        await Task.WhenAll(circuits.Select(async circuit =>
        {
            try
            {
                await circuit.Callbacks.ShowNotificationAsync(notification, cancellationToken);
                Interlocked.Increment(ref shownCount);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Interlocked.Exchange(ref lastException, exception);
                _logger.LogWarning(exception, "Showing a notification in a tab of the {Kind} {Title} failed", kind, title);
            }
        }));

        if (shownCount == 0)
        {
            ExceptionDispatchInfo.Capture(lastException!).Throw();
        }

        return new NotificationResult { Id = Guid.NewGuid().ToString("N") };
    }

    /// <summary>
    /// Throws an <see cref="InvalidOperationException"/> unless the client is the one in <see cref="Clients"/> under its id.
    /// </summary>
    internal void ThrowIfNotPartOfInstallation(HomeBlazeClient client)
    {
        // Read from the committed Clients, so a client that a reload replaced or removed cannot act anymore.
        if (!Clients.TryGetValue(client.Id, out var current) || !ReferenceEquals(current, client))
        {
            throw new InvalidOperationException($"The client '{client.Title}' is not part of the installation.");
        }
    }

    internal async Task WriteClientConfigurationAsync(CancellationToken cancellationToken)
    {
        var configurationWriter = this.TryGetFirstParent<IConfigurationWriter>();
        if (configurationWriter is null || !await configurationWriter.WriteConfigurationAsync(this, cancellationToken))
        {
            _logger.LogWarning("The client names of the installation were not saved and will be lost on restart");
        }
    }

    private void OnClientCircuitsChanged()
    {
        // Runs inside Connect of a circuit that is initializing, which must not fail because of the installation.
        try
        {
            ReconcileClients();
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Updating the clients of the installation failed");
        }
    }

    private Task RenameCircuitAsync(ClientCircuit circuit, string name, CancellationToken cancellationToken) =>
        NameCircuitAsync(circuit.CircuitId, name, cancellationToken);

    private ClientCircuit? FindConnection(string circuitId)
    {
        foreach (var connection in _clientCircuitService.Circuits)
        {
            if (connection.CircuitId == circuitId)
            {
                return connection;
            }
        }

        return null;
    }

    private async Task StoreClientTokenAsync(ClientCircuit circuit, string token)
    {
        try
        {
            await circuit.Callbacks.StoreClientTokenAsync(token);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Storing the token of the client {ClientId} in its browser failed", circuit.ClientId);
        }
    }

    /// <summary>
    /// Returns the named client of each connection, or null for an anonymous connection.
    /// </summary>
    private static HomeBlazeClient?[] ResolveClients(ImmutableArray<ClientCircuit> connections, Dictionary<string, HomeBlazeClient> clients)
    {
        Dictionary<string, HomeBlazeClient>? clientsByTokenHash = null;
        var resolved = new HomeBlazeClient?[connections.Length];
        for (var index = 0; index < connections.Length; index++)
        {
            resolved[index] = ResolveClient(connections[index], clients, ref clientsByTokenHash);
        }

        return resolved;
    }

    /// <summary>
    /// Returns the named client whose token hash the browser of the connection stores, otherwise the named client
    /// keyed by the circuit id of the connection, otherwise null.
    /// </summary>
    private static HomeBlazeClient? ResolveClient(
        ClientCircuit connection,
        Dictionary<string, HomeBlazeClient> clients,
        ref Dictionary<string, HomeBlazeClient>? clientsByTokenHash)
    {
        if (connection.CookieTokenHash is { } cookieTokenHash)
        {
            clientsByTokenHash ??= CreateClientsByTokenHash(clients);
            if (clientsByTokenHash.TryGetValue(cookieTokenHash, out var client))
            {
                return client;
            }
        }

        // The tab that named a client belongs to it before its browser stores the token.
        return clients.TryGetValue(connection.CircuitId, out var named) && IsNamed(named) ? named : null;
    }

    private static Dictionary<string, HomeBlazeClient> CreateClientsByTokenHash(Dictionary<string, HomeBlazeClient> clients)
    {
        var clientsByTokenHash = new Dictionary<string, HomeBlazeClient>();
        foreach (var client in clients.Values)
        {
            if (IsNamed(client) && client.TokenHash is { } tokenHash)
            {
                clientsByTokenHash.TryAdd(tokenHash, client);
            }
        }

        return clientsByTokenHash;
    }

    private static Dictionary<string, HomeBlazeClient> CreateNamedClients(Dictionary<string, HomeBlazeClient> clients)
    {
        var namedClients = new Dictionary<string, HomeBlazeClient>(clients.Count);
        foreach (var (id, client) in clients)
        {
            if (IsNamed(client))
            {
                namedClients[id] = client;
            }
        }

        return namedClients;
    }

    private static bool IsNamed(HomeBlazeClient client) => !string.IsNullOrWhiteSpace(client.Name);

    private static bool HasAddedEntries<TValue>(Dictionary<string, TValue> current, Dictionary<string, TValue> next)
        where TValue : class
    {
        foreach (var (id, value) in next)
        {
            if (!current.TryGetValue(id, out var existing) || !ReferenceEquals(existing, value))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasSameEntries<TValue>(Dictionary<string, TValue> current, Dictionary<string, TValue> next)
        where TValue : class =>
        current.Count == next.Count && !HasAddedEntries(current, next);
}
