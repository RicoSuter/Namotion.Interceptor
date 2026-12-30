namespace HomeBlaze.Services.Clients;

/// <summary>
/// The client circuit of the Blazor circuit, registered as a scoped service and set once the circuit is interactive.
/// </summary>
public sealed class CurrentClientCircuit
{
    /// <summary>
    /// The client circuit of this Blazor circuit, or null before the circuit is interactive and after it closed.
    /// </summary>
    public ClientCircuit? Circuit { get; set; }
}
