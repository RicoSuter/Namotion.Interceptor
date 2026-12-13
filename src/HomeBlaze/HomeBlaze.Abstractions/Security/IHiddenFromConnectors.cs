namespace HomeBlaze.Abstractions.Security;

/// <summary>
/// Marks a subject that connectors which expose the graph to the network, such as the OPC UA server, never expose: they
/// expose none of its members, neither for reading nor for writing, and so nothing below it either.
/// </summary>
public interface IHiddenFromConnectors;
