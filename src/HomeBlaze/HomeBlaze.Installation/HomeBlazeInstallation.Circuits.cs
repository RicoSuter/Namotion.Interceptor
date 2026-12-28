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
    [State(Position = 447)]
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
    /// Keeps the existing circuit of each open circuit and creates one for a new open circuit.
    /// </summary>
    private Dictionary<string, HomeBlazeCircuit> CreateCircuits(ImmutableArray<ClientCircuit> openCircuits)
    {
        var currentCircuits = Circuits;
        var nextCircuits = new Dictionary<string, HomeBlazeCircuit>(openCircuits.Length);
        foreach (var openCircuit in openCircuits)
        {
            if (!currentCircuits.TryGetValue(openCircuit.CircuitId, out var circuit))
            {
                circuit = new HomeBlazeCircuit
                {
                    Id = openCircuit.CircuitId,
                    ConnectedAt = openCircuit.ConnectedAt,
                    IpAddress = openCircuit.RequestDetails.IpAddress,
                    UserAgent = openCircuit.RequestDetails.UserAgent,
                    Installation = this
                };
            }

            nextCircuits[openCircuit.CircuitId] = circuit;
        }

        return nextCircuits;
    }

    /// <summary>
    /// Sets the circuits of each named client to its open circuits.
    /// </summary>
    private static void UpdateClientCircuits(
        Dictionary<string, HomeBlazeClient> clients,
        ImmutableArray<ClientCircuit> openCircuits,
        HomeBlazeClient?[] clientOfOpenCircuit,
        Dictionary<string, HomeBlazeCircuit> circuits)
    {
        foreach (var client in clients.Values)
        {
            if (!HasSameCircuits(client, openCircuits, clientOfOpenCircuit, circuits))
            {
                client.Circuits = CreateClientCircuits(client, openCircuits, clientOfOpenCircuit, circuits);
            }
        }
    }

    private static Dictionary<string, HomeBlazeCircuit> CreateClientCircuits(
        HomeBlazeClient client,
        ImmutableArray<ClientCircuit> openCircuits,
        HomeBlazeClient?[] clientOfOpenCircuit,
        Dictionary<string, HomeBlazeCircuit> circuits)
    {
        var clientCircuits = new Dictionary<string, HomeBlazeCircuit>();
        for (var index = 0; index < openCircuits.Length; index++)
        {
            if (ReferenceEquals(clientOfOpenCircuit[index], client))
            {
                var circuitId = openCircuits[index].CircuitId;
                clientCircuits[circuitId] = circuits[circuitId];
            }
        }

        return clientCircuits;
    }

    /// <summary>
    /// Returns whether the circuits of the client are exactly the circuits of the open circuits that belong to it.
    /// </summary>
    private static bool HasSameCircuits(
        HomeBlazeClient client,
        ImmutableArray<ClientCircuit> openCircuits,
        HomeBlazeClient?[] clientOfOpenCircuit,
        Dictionary<string, HomeBlazeCircuit> circuits)
    {
        var currentCircuits = client.Circuits;
        var count = 0;
        for (var index = 0; index < openCircuits.Length; index++)
        {
            if (!ReferenceEquals(clientOfOpenCircuit[index], client))
            {
                continue;
            }

            var circuitId = openCircuits[index].CircuitId;
            if (!currentCircuits.TryGetValue(circuitId, out var current) || !ReferenceEquals(current, circuits[circuitId]))
            {
                return false;
            }

            count++;
        }

        return count == currentCircuits.Count;
    }

    /// <summary>
    /// Links the circuit and its open circuit to the named client of the open circuit, or to none, and queues the
    /// token of the client for a browser that does not store it yet.
    /// </summary>
    private static void UpdateCircuit(
        ClientCircuit openCircuit,
        HomeBlazeCircuit circuit,
        HomeBlazeClient? client,
        ref List<(ClientCircuit OpenCircuit, string Token)>? tokensToStore)
    {
        circuit.SetClient(client);
        if (client is null)
        {
            // An anonymous tab keeps its own circuit id as client id, which no notification of a named client matches.
            openCircuit.Assign(openCircuit.CircuitId, string.Empty);
            return;
        }

        openCircuit.Assign(client.Id, client.Name);
        if (client.LastConnected is not { } lastConnected || openCircuit.ConnectedAt > lastConnected)
        {
            client.LastConnected = openCircuit.ConnectedAt;
        }

        var tokenHash = client.TokenHash;
        var token = tokenHash is null ? null : client.GetIssuedToken(tokenHash);
        if (token is not null && openCircuit.CookieTokenHash != tokenHash)
        {
            openCircuit.CookieTokenHash = tokenHash;
            (tokensToStore ??= []).Add((openCircuit, token));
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
