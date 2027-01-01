using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.ExceptionServices;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Clients;
using HomeBlaze.Storage.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Parent;

namespace HomeBlaze.Installation;

public partial class HomeBlazeInstallation
{
    private readonly Lock _clientsLock = new();
    private Dictionary<string, HomeBlazeClient>? _pendingClients;

    // Filled under _clientsLock; the outermost holder stores them once it released the lock.
    private List<(ClientCircuit OpenCircuit, string Token)>? _tokensToStore;

    /// <summary>
    /// Whether the current thread holds the lock of the clients, for tests only.
    /// </summary>
    internal bool IsClientsLockHeldByCurrentThread => _clientsLock.IsHeldByCurrentThread;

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
        try
        {
            lock (_clientsLock)
            {
                ReconcileClientsUnderLock();
            }
        }
        finally
        {
            StoreQueuedClientTokens();
        }
    }

    private void ReconcileClientsUnderLock()
    {
        var openCircuits = _clientCircuitService.Circuits;
        var input = _pendingClients ?? Clients;
        _pendingClients = null;
        var nextClients = CreateNamedClients(input);
        var clientOfOpenCircuit = ResolveClients(openCircuits, nextClients);
        var nextCircuits = CreateCircuits(openCircuits);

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

        UpdateClientCircuits(nextClients, openCircuits, clientOfOpenCircuit, nextCircuits);

        if (!HasSameEntries(Circuits, nextCircuits))
        {
            Circuits = nextCircuits;
        }

        for (var index = 0; index < openCircuits.Length; index++)
        {
            var openCircuit = openCircuits[index];
            UpdateCircuit(openCircuit, nextCircuits[openCircuit.CircuitId], clientOfOpenCircuit[index], ref _tokensToStore);
        }

        ConnectedCircuitCount = openCircuits.Length;
    }

    /// <summary>
    /// Stores the queued tokens in their browsers, unless the current thread still holds the lock of the clients,
    /// whose outermost holder calls this after releasing it.
    /// </summary>
    private void StoreQueuedClientTokens()
    {
        // Outside the lock: the callback runs on the dispatcher of the circuit. The thread that queues a token calls
        // this after releasing the lock, so skipping on an unlocked null read loses no token.
        if (_clientsLock.IsHeldByCurrentThread || Volatile.Read(ref _tokensToStore) is null)
        {
            return;
        }

        List<(ClientCircuit OpenCircuit, string Token)>? tokensToStore;
        lock (_clientsLock)
        {
            tokensToStore = _tokensToStore;
            _tokensToStore = null;
        }

        if (tokensToStore is not null)
        {
            foreach (var (openCircuit, token) in tokensToStore)
            {
                _ = StoreClientTokenAsync(openCircuit, token);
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

        try
        {
            lock (_clientsLock)
            {
                var openCircuit = FindOpenCircuit(circuitId)
                    ?? throw new InvalidOperationException("This browser tab is not open.");

                var input = _pendingClients ?? Clients;
                Dictionary<string, HomeBlazeClient>? clientsByTokenHash = null;
                var client = ResolveClient(openCircuit, input, ref clientsByTokenHash);
                if (client is not null)
                {
                    client.Name = name;

                    // An unchanged name fires no name hook, so a client loaded without token gets it here.
                    client.IssueTokenIfMissing();
                }
                else
                {
                    // The name is set before the installation, so the name hook issues no token; it is issued explicitly.
                    client = new HomeBlazeClient { Name = name };
                    client.IssueTokenIfMissing();
                    _pendingClients = new Dictionary<string, HomeBlazeClient>(input) { [circuitId] = client };
                }

                ReconcileClientsUnderLock();
            }
        }
        finally
        {
            StoreQueuedClientTokens();
        }

        await WriteClientConfigurationAsync(cancellationToken);
    }

    /// <summary>
    /// Removes the client from <see cref="Clients"/> and saves the installation; its open circuits become anonymous.
    /// </summary>
    internal async Task ForgetClientAsync(HomeBlazeClient client, CancellationToken cancellationToken)
    {
        try
        {
            lock (_clientsLock)
            {
                ThrowIfNotPartOfInstallation(client);

                var clients = new Dictionary<string, HomeBlazeClient>(_pendingClients ?? Clients);
                clients.Remove(client.Id);
                _pendingClients = clients;
                ReconcileClientsUnderLock();
            }
        }
        finally
        {
            StoreQueuedClientTokens();
        }

        await WriteClientConfigurationAsync(cancellationToken);
    }

    internal Task<NotificationResult> SendNotificationAsync(HomeBlazeClient client, Notification notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        ArgumentException.ThrowIfNullOrWhiteSpace(notification.Message);

        ThrowIfNotPartOfInstallation(client);

        var openCircuits = _clientCircuitService.Circuits.Where(openCircuit => openCircuit.ClientId == client.Id).ToArray();
        return ShowNotificationAsync(openCircuits, client.Title, "client", notification, cancellationToken);
    }

    internal Task<NotificationResult> SendNotificationAsync(HomeBlazeCircuit circuit, Notification notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        ArgumentException.ThrowIfNullOrWhiteSpace(notification.Message);

        ThrowIfNotPartOfInstallation(circuit);

        ClientCircuit[] openCircuits = FindOpenCircuit(circuit.Id) is { } openCircuit ? [openCircuit] : [];
        return ShowNotificationAsync(openCircuits, circuit.Title, "circuit", notification, cancellationToken);
    }

    private async Task<NotificationResult> ShowNotificationAsync(
        ClientCircuit[] openCircuits, string? title, string kind, Notification notification, CancellationToken cancellationToken)
    {
        if (openCircuits.Length == 0)
        {
            throw new InvalidOperationException($"The {kind} '{title}' is not connected.");
        }

        var shownCount = 0;
        Exception? lastException = null;
        await Task.WhenAll(openCircuits.Select(async openCircuit =>
        {
            try
            {
                await openCircuit.Callbacks.ShowNotificationAsync(notification, cancellationToken);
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

    // The UI runs the operation for the viewer, so that naming requires what the operation requires.
    private RegisteredSubjectProperty? GetRenameMember(ClientCircuit openCircuit) =>
        Circuits.TryGetValue(openCircuit.CircuitId, out var circuit)
            ? circuit.TryGetMethodMember(nameof(HomeBlazeCircuit.RenameAsync))
            : null;

    private ClientCircuit? FindOpenCircuit(string circuitId)
    {
        foreach (var openCircuit in _clientCircuitService.Circuits)
        {
            if (openCircuit.CircuitId == circuitId)
            {
                return openCircuit;
            }
        }

        return null;
    }

    private async Task StoreClientTokenAsync(ClientCircuit openCircuit, string token)
    {
        try
        {
            await openCircuit.Callbacks.StoreClientTokenAsync(token);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Storing the token of the client {ClientId} in its browser failed", openCircuit.ClientId);
        }
    }

    /// <summary>
    /// Returns the named client of each open circuit, or null for an anonymous one.
    /// </summary>
    private static HomeBlazeClient?[] ResolveClients(ImmutableArray<ClientCircuit> openCircuits, Dictionary<string, HomeBlazeClient> clients)
    {
        Dictionary<string, HomeBlazeClient>? clientsByTokenHash = null;
        var resolved = new HomeBlazeClient?[openCircuits.Length];
        for (var index = 0; index < openCircuits.Length; index++)
        {
            resolved[index] = ResolveClient(openCircuits[index], clients, ref clientsByTokenHash);
        }

        return resolved;
    }

    /// <summary>
    /// Returns the named client whose token hash the browser of the open circuit stores, otherwise the named client
    /// keyed by the circuit id, otherwise null.
    /// </summary>
    private static HomeBlazeClient? ResolveClient(
        ClientCircuit openCircuit,
        Dictionary<string, HomeBlazeClient> clients,
        ref Dictionary<string, HomeBlazeClient>? clientsByTokenHash)
    {
        if (openCircuit.CookieTokenHash is { } cookieTokenHash)
        {
            clientsByTokenHash ??= CreateClientsByTokenHash(clients);
            if (clientsByTokenHash.TryGetValue(cookieTokenHash, out var client))
            {
                return client;
            }
        }

        // The tab that named a client belongs to it before its browser stores the token, so a naming that ran before,
        // also concurrently from another tab menu, finds the client it created.
        return clients.TryGetValue(openCircuit.CircuitId, out var named) && IsNamed(named) ? named : null;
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
