namespace HomeBlaze.Authorization;

/// <summary>
/// An agent: a principal on whose members the system rules deny every action, so that no agent or MCP client reaches its
/// chat, memory or roles. Who reaches other principals, such as automations, is left to the roles.
/// </summary>
public interface IAgentPrincipal : IPrincipal;
