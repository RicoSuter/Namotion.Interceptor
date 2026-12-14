using System.Collections.Immutable;
using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Services.Clients;

namespace HomeBlaze.Installation;

public partial class HomeBlazeInstallation
{
    /// <summary>
    /// The open circuits by id, one per browser tab, anonymous or of a named client.
    /// </summary>
    [State(Position = 441)]
    [Category("Runtime")]
    public partial Dictionary<string, HomeBlazeCircuit> Circuits { get; internal set; }

    /// <summary>
    /// Throws an <see cref="InvalidOperationException"/> unless the circuit is the one in <see cref="Circuits"/> under its id.
    /// </summary>
    internal void ThrowIfNotPartOfInstallation(HomeBlazeCircuit circuit)
    {
        // Read from the committed Circuits, so a circuit whose tab closed cannot act anymore.
        if (!Circuits.TryGetValue(circuit.Id, out var current) || !ReferenceEquals(current, circuit))
        {
            throw new InvalidOperationException($"The circuit '{circuit.Title}' is not part of the installation.");
        }
    }

    /// <summary>
    /// Keeps the existing circuit of each open connection and creates one for a new connection.
    /// </summary>
    private Dictionary<string, HomeBlazeCircuit> CreateCircuits(ImmutableArray<ClientCircuit> connections)
    {
        var currentCircuits = Circuits;
        var nextCircuits = new Dictionary<string, HomeBlazeCircuit>(connections.Length);
        foreach (var connection in connections)
        {
            if (!currentCircuits.TryGetValue(connection.CircuitId, out var circuit))
            {
                circuit = new HomeBlazeCircuit
                {
                    Id = connection.CircuitId,
                    ConnectedAt = connection.ConnectedAt,
                    IpAddress = connection.IpAddress,
                    UserAgent = connection.UserAgent,
                    Installation = this
                };
            }

            nextCircuits[connection.CircuitId] = circuit;
        }

        return nextCircuits;
    }

    /// <summary>
    /// Sets the circuits of each named client to its open circuits.
    /// </summary>
    private static void UpdateClientCircuits(
        Dictionary<string, HomeBlazeClient> clients,
        ImmutableArray<ClientCircuit> connections,
        HomeBlazeClient?[] clientOfConnection,
        Dictionary<string, HomeBlazeCircuit> circuits)
    {
        foreach (var client in clients.Values)
        {
            if (!HasSameCircuits(client, connections, clientOfConnection, circuits))
            {
                client.Circuits = CreateClientCircuits(client, connections, clientOfConnection, circuits);
            }
        }
    }

    private static Dictionary<string, HomeBlazeCircuit> CreateClientCircuits(
        HomeBlazeClient client,
        ImmutableArray<ClientCircuit> connections,
        HomeBlazeClient?[] clientOfConnection,
        Dictionary<string, HomeBlazeCircuit> circuits)
    {
        var clientCircuits = new Dictionary<string, HomeBlazeCircuit>();
        for (var index = 0; index < connections.Length; index++)
        {
            if (ReferenceEquals(clientOfConnection[index], client))
            {
                var circuitId = connections[index].CircuitId;
                clientCircuits[circuitId] = circuits[circuitId];
            }
        }

        return clientCircuits;
    }

    /// <summary>
    /// Returns whether the circuits of the client are exactly the circuits of the connections that belong to it.
    /// </summary>
    private static bool HasSameCircuits(
        HomeBlazeClient client,
        ImmutableArray<ClientCircuit> connections,
        HomeBlazeClient?[] clientOfConnection,
        Dictionary<string, HomeBlazeCircuit> circuits)
    {
        var currentCircuits = client.Circuits;
        var count = 0;
        for (var index = 0; index < connections.Length; index++)
        {
            if (!ReferenceEquals(clientOfConnection[index], client))
            {
                continue;
            }

            var circuitId = connections[index].CircuitId;
            if (!currentCircuits.TryGetValue(circuitId, out var current) || !ReferenceEquals(current, circuits[circuitId]))
            {
                return false;
            }

            count++;
        }

        return count == currentCircuits.Count;
    }

    /// <summary>
    /// Links the circuit and its connection to the named client of the connection, or to none, and queues the token
    /// of the client for a browser that does not store it yet.
    /// </summary>
    private static void UpdateCircuit(
        ClientCircuit connection,
        HomeBlazeCircuit circuit,
        HomeBlazeClient? client,
        ref List<(ClientCircuit Connection, string Token)>? tokensToStore)
    {
        circuit.SetClient(client);
        if (client is null)
        {
            // An anonymous tab keeps its own circuit id as client id, which no notification of a named client matches.
            connection.Assign(connection.CircuitId, string.Empty);
            return;
        }

        connection.Assign(client.Id, client.Name);
        if (client.LastConnected is not { } lastConnected || connection.ConnectedAt > lastConnected)
        {
            client.LastConnected = connection.ConnectedAt;
        }

        var tokenHash = client.TokenHash;
        var token = tokenHash is null ? null : client.GetIssuedToken(tokenHash);
        if (token is not null && connection.CookieTokenHash != tokenHash)
        {
            connection.CookieTokenHash = tokenHash;
            (tokensToStore ??= []).Add((connection, token));
        }
    }

    private static Dictionary<string, HomeBlazeCircuit> CreateUnion(
        Dictionary<string, HomeBlazeCircuit> currentCircuits,
        Dictionary<string, HomeBlazeCircuit> nextCircuits)
    {
        var allCircuits = new Dictionary<string, HomeBlazeCircuit>(currentCircuits);
        foreach (var (id, circuit) in nextCircuits)
        {
            allCircuits[id] = circuit;
        }

        return allCircuits;
    }
}
