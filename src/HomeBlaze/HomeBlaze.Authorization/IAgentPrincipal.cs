namespace HomeBlaze.Authorization;

/// <summary>
/// An agent: a principal on which the system rules deny every action, so that no agent or MCP client reaches the chat,
/// memory or roles of an agent. Other principals, such as automations, are left to the roles.
/// </summary>
public interface IAgentPrincipal : IPrincipal;
