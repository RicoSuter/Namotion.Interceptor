namespace HomeBlaze.Services.Clients;

/// <summary>
/// An open circuit, one browser tab, that renders the application.
/// </summary>
public sealed class ClientCircuit
{
    // One reference, so a reader never sees the id of one assignment with the name of another.
    private volatile Assignment? _assignment;
    private volatile string? _cookieTokenHash;

    internal ClientCircuit(string circuitId, string? cookieTokenHash, DateTimeOffset connectedAt, ClientRequestDetails requestDetails, IClientCircuitCallbacks callbacks)
    {
        CircuitId = circuitId;
        _cookieTokenHash = cookieTokenHash;
        ConnectedAt = connectedAt;
        IpAddress = requestDetails.IpAddress;
        UserAgent = requestDetails.UserAgent;
        Callbacks = callbacks;
    }

    /// <summary>
    /// The random id of this circuit, which is the client id while the client is anonymous.
    /// </summary>
    public string CircuitId { get; }

    /// <summary>
    /// The hash of the client token that the browser stores, never the token itself, or null when it stores none.
    /// </summary>
    public string? CookieTokenHash
    {
        get => _cookieTokenHash;
        set => _cookieTokenHash = value;
    }

    /// <summary>
    /// When the circuit connected.
    /// </summary>
    public DateTimeOffset ConnectedAt { get; }

    /// <summary>
    /// The remote IP address of the request that opened the circuit, or null when unknown.
    /// </summary>
    public string? IpAddress { get; }

    /// <summary>
    /// The user agent of the browser, cleaned and cut by <see cref="ClientRequestDetails"/>, or null when unknown.
    /// </summary>
    public string? UserAgent { get; }

    /// <summary>
    /// What the installation can do in the browser tab of this circuit.
    /// </summary>
    public IClientCircuitCallbacks Callbacks { get; }

    /// <summary>
    /// The id of the client this circuit belongs to, or null until the installation assigned it.
    /// </summary>
    public string? ClientId => _assignment?.ClientId;

    /// <summary>
    /// The name of the client this circuit belongs to, empty for an anonymous client, or null until assigned.
    /// </summary>
    public string? ClientName => _assignment?.ClientName;

    /// <summary>
    /// Sets the client this circuit belongs to, replacing both its id and name at once.
    /// </summary>
    public void Assign(string clientId, string clientName) => _assignment = new Assignment(clientId, clientName);

    private sealed record Assignment(string ClientId, string ClientName);
}
