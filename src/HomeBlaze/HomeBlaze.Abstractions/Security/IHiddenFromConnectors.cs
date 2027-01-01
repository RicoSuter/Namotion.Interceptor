namespace HomeBlaze.Abstractions.Security;

/// <summary>
/// Marks a subject that connectors which expose the graph to the network never expose: they expose none of its members,
/// neither for reading nor for writing, and so nothing below it either. Bindings of virtual subjects also refuse to write its members.
/// </summary>
/// <remarks>
/// The OPC UA server honors it. A future server that exposes the graph to the network, such as an MQTT or WebSocket
/// server, must honor it too. MCP does not use it; the authorization policy governs what MCP clients reach.
/// </remarks>
public interface IHiddenFromConnectors;
